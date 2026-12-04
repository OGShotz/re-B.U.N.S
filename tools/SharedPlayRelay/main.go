package main

import (
	"context"
	"crypto/rand"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net"
	"os"
	"sync"
	"time"

	"github.com/huin/goupnp/dcps/internetgateway1"
	"github.com/huin/goupnp/dcps/internetgateway2"
	"github.com/pion/turn/v4"
)

const realm = "rebuns-shared-play"
const leaseSeconds = 600
const mappingName = "re-B.U.N.S Shared Play"

type gateway interface {
	GetExternalIPAddressCtx(context.Context) (string, error)
	AddPortMappingCtx(context.Context, string, uint16, string, uint16, string, bool, string, uint32) error
	DeletePortMappingCtx(context.Context, string, uint16, string) error
}

type relayPool struct {
	mu      sync.Mutex
	public  net.IP
	sockets []*net.UDPConn
	next    int
}

func (p *relayPool) Validate() error { return nil }

func (p *relayPool) AllocatePacketConn(_ string, requestedPort int) (net.PacketConn, net.Addr, error) {
	p.mu.Lock()
	defer p.mu.Unlock()
	if requestedPort != 0 || p.next == len(p.sockets) {
		return nil, nil, errors.New("no matching Shared Play relay socket")
	}
	conn := p.sockets[p.next]
	p.next++
	return conn, &net.UDPAddr{IP: p.public, Port: conn.LocalAddr().(*net.UDPAddr).Port}, nil
}

func (p *relayPool) AllocateConn(string, int) (net.Conn, net.Addr, error) {
	return nil, nil, errors.New("Shared Play relays UDP")
}

func (p *relayPool) close() {
	for _, conn := range p.sockets {
		_ = conn.Close()
	}
}

func publicIPv4(ip net.IP) bool {
	v4 := ip.To4()
	return v4 != nil && ip.IsGlobalUnicast() && !ip.IsPrivate() &&
		!(v4[0] == 100 && v4[1]&0xc0 == 64)
}

func localIPv4() (net.IP, error) {
	conn, err := net.Dial("udp4", "1.1.1.1:53")
	if err != nil {
		return nil, err
	}
	defer conn.Close()
	return conn.LocalAddr().(*net.UDPAddr).IP, nil
}

func discover(ctx context.Context) ([]gateway, error) {
	v2, _, err2 := internetgateway2.NewWANIPConnection2ClientsCtx(ctx)
	v1, _, err1 := internetgateway1.NewWANIPConnection1ClientsCtx(ctx)
	clients := make([]gateway, 0, len(v2)+len(v1))
	for _, client := range v2 {
		clients = append(clients, client)
	}
	for _, client := range v1 {
		clients = append(clients, client)
	}
	return clients, errors.Join(err1, err2)
}

func mapPorts(ctx context.Context, router gateway, lan net.IP, pool *relayPool) ([]uint16, error) {
	var ports []uint16
	for _, socket := range pool.sockets {
		port := uint16(socket.LocalAddr().(*net.UDPAddr).Port)
		if err := router.AddPortMappingCtx(ctx, "", port, "UDP", port, lan.String(), true, mappingName, leaseSeconds); err != nil {
			return ports, err
		}
		ports = append(ports, port)
	}
	return ports, nil
}

func unmap(router gateway, ports []uint16) {
	ctx, cancel := context.WithTimeout(context.Background(), 2*time.Second)
	defer cancel()
	for _, port := range ports {
		_ = router.DeletePortMappingCtx(ctx, "", port, "UDP")
	}
}

func run(done <-chan struct{}) error {
	lan, err := localIPv4()
	if err != nil {
		return err
	}
	pool := &relayPool{public: lan}
	defer pool.close()
	for len(pool.sockets) < 3 {
		conn, err := net.ListenUDP("udp4", &net.UDPAddr{IP: lan})
		if err != nil {
			return err
		}
		pool.sockets = append(pool.sockets, conn)
	}

	ctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
	defer cancel()
	clients, _ := discover(ctx)
	var active gateway
	for _, router := range clients {
		external, err := router.GetExternalIPAddressCtx(ctx)
		ip := net.ParseIP(external)
		if err != nil || !publicIPv4(ip) {
			continue
		}
		ports, err := mapPorts(ctx, router, lan, pool)
		if err != nil {
			unmap(router, ports)
			continue
		}
		defer unmap(router, ports)
		pool.public, active = ip, router
		break
	}

	listener, err := net.ListenUDP("udp4", &net.UDPAddr{IP: lan})
	if err != nil {
		return err
	}
	defer listener.Close()
	var secret [24]byte
	if _, err := rand.Read(secret[:]); err != nil {
		return err
	}
	const username = "host"
	password := hex.EncodeToString(secret[:])
	key := turn.GenerateAuthKey(username, realm, password)
	server, err := turn.NewServer(turn.ServerConfig{
		Realm: realm,
		AuthHandler: func(user, requestedRealm string, source net.Addr) ([]byte, bool) {
			addr, ok := source.(*net.UDPAddr)
			return key, ok && addr.IP.Equal(lan) && user == username && requestedRealm == realm
		},
		PacketConnConfigs: []turn.PacketConnConfig{{
			PacketConn: listener, RelayAddressGenerator: pool,
			PermissionHandler: func(_ net.Addr, peer net.IP) bool {
				if active != nil {
					return publicIPv4(peer) && !peer.Equal(pool.public)
				}
				return peer.IsGlobalUnicast() && peer.To4() != nil && !peer.Equal(lan)
			},
		}},
	})
	if err != nil {
		return err
	}
	defer server.Close()
	if err := json.NewEncoder(os.Stdout).Encode(map[string]any{
		"urls": "turn:" + listener.LocalAddr().String(), "username": username,
		"credential": password, "internet": active != nil,
	}); err != nil {
		return err
	}

	ticker := time.NewTicker(4 * time.Minute)
	defer ticker.Stop()
	for {
		select {
		case <-done:
			return nil
		case <-ticker.C:
			if active != nil {
				ctx, cancel := context.WithTimeout(context.Background(), 4*time.Second)
				_, _ = mapPorts(ctx, active, lan, pool)
				cancel()
			}
		}
	}
}

func main() {
	done := make(chan struct{})
	go func() {
		_, _ = io.Copy(io.Discard, os.Stdin)
		close(done)
	}()
	if err := run(done); err != nil {
		fmt.Fprintln(os.Stderr, err)
		os.Exit(1)
	}
}
