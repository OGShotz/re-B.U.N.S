using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace ReBuns;

internal sealed class SharedPlayWindow : Window
{
    const string Page = "https://shared-play.rebuns.invalid/";
    readonly Engine _engine;
    readonly WebView2 _browser = new();
    Process _relay;
    bool _closed;

    public SharedPlayWindow(Engine engine)
    {
        _engine = engine;
        Title = "re-B.U.N.S — Shared Play (preview)";
        Width = 1080;
        Height = 760;
        MinWidth = 480;
        MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Content = _browser;
        Loaded += async (_, _) => await OpenAsync();
    }

    async Task OpenAsync()
    {
        try
        {
            var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "re-B.U.N.S", "SharedPlay");
            var env = await CoreWebView2Environment.CreateAsync(userDataFolder: data);
            if (_closed) return;
            await _browser.EnsureCoreWebView2Async(env);
            if (_closed) return;
            var web = _browser.CoreWebView2;
            using var resource = typeof(SharedPlayWindow).Assembly.GetManifestResourceStream("SharedPlay.html")
                ?? throw new InvalidOperationException("Shared Play page is missing.");
            using var buffer = new MemoryStream();
            resource.CopyTo(buffer);
            byte[] page = buffer.ToArray();
            web.AddWebResourceRequestedFilter(Page, CoreWebView2WebResourceContext.Document);
            web.WebResourceRequested += (_, e) =>
            {
                if (e.Request.Uri == Page)
                    e.Response = env.CreateWebResourceResponse(new MemoryStream(page, writable: false), 200, "OK",
                        "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store");
            };
            web.NavigationStarting += (_, e) => e.Cancel = e.Uri != Page;
            web.NewWindowRequested += (_, e) => e.Handled = true;
            web.ProcessFailed += (_, _) =>
            {
                _engine.ClearSharedInput();
                StopRelay();
            };
            web.Settings.AreHostObjectsAllowed = false;
            web.Settings.AreDevToolsEnabled = false;
            web.Settings.AreDefaultContextMenusEnabled = false;
            web.WebMessageReceived += ReceiveInput;
            web.Navigate(Page);
        }
        catch (Exception ex)
        {
            if (!_closed)
                MessageBox.Show(this, $"Shared Play could not open.\n\n{ex.Message}", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    async void ReceiveInput(object sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (_closed || e.Source != Page) return;
        string json = e.WebMessageAsJson;
        if (json == "\"startLocalRelay\"") { await StartRelayAsync(); return; }
        if (json == "\"stopLocalRelay\"") { StopRelay(); return; }
        if (json.Length > 200) return;
        if (json == "null") { _engine.ClearSharedInput(); return; }
        try
        {
            int[] values = JsonSerializer.Deserialize<int[]>(json);
            if (SharedPadInput.TryRead(values, Environment.TickCount64, out var input))
                _engine.ReceiveSharedInput(input);
        }
        catch (JsonException) { }
    }

    async Task StartRelayAsync()
    {
        StopRelay();
        using var resource = typeof(SharedPlayWindow).Assembly.GetManifestResourceStream("SharedPlayRelay.exe");
        JsonElement? configuration = null;
        try
        {
            if (resource != null)
            {
                using var buffer = new MemoryStream();
                await resource.CopyToAsync(buffer);
                if (_closed) return;
                byte[] bytes = buffer.ToArray();
                string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "re-B.U.N.S", "SharedPlay", "relay");
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, Convert.ToHexString(SHA256.HashData(bytes)) + ".exe");
                if (!File.Exists(path) || !SHA256.HashData(File.ReadAllBytes(path)).AsSpan().SequenceEqual(SHA256.HashData(bytes)))
                    await File.WriteAllBytesAsync(path, bytes);
                if (_closed) return;
                _relay = Process.Start(new ProcessStartInfo(path)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true
                }) ?? throw new InvalidOperationException("The local Shared Play relay could not start.");
                string line = await _relay.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(12));
                if (line != null)
                {
                    using var document = JsonDocument.Parse(line);
                    configuration = document.RootElement.Clone();
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
        if (configuration == null) StopRelay();
        if (!_closed)
            _browser.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { localRelay = configuration }));
    }

    void StopRelay()
    {
        var relay = _relay;
        _relay = null;
        if (relay == null) return;
        try { relay.StandardInput.Close(); }
        catch (IOException) { }
        relay.Dispose();
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        StopRelay();
        _engine.ClearSharedInput();
        _browser.Dispose();
        base.OnClosed(e);
    }
}

internal sealed record SharedPadInput(long ReceivedAt, uint Buttons, double LT, double RT, double LX, double LY, double RX, double RY)
{
    internal const int TimeoutMs = 180;
    static readonly PadTarget[] ButtonOrder =
    {
        PadTarget.A, PadTarget.B, PadTarget.X, PadTarget.Y, PadTarget.LB, PadTarget.RB,
        PadTarget.Back, PadTarget.Start, PadTarget.LS, PadTarget.RS,
        PadTarget.DUp, PadTarget.DDown, PadTarget.DLeft, PadTarget.DRight
    };

    internal static bool TryRead(int[] values, long now, out SharedPadInput state)
    {
        state = null;
        if (values == null || values.Length != 7 || values[0] < 0 || values[0] >= 1 << ButtonOrder.Length ||
            values[1] is < 0 or > 1000 || values[2] is < 0 or > 1000) return false;
        for (int i = 3; i < values.Length; i++)
            if (values[i] is < -1000 or > 1000) return false;
        uint buttons = 0;
        for (int i = 0; i < ButtonOrder.Length; i++)
            if ((values[0] & (1 << i)) != 0) buttons |= 1u << (int)ButtonOrder[i];
        state = new(now, buttons, values[1] / 1000.0, values[2] / 1000.0, values[3] / 1000.0,
            values[4] / 1000.0, values[5] / 1000.0, values[6] / 1000.0);
        return true;
    }

    internal void Merge(long now, ref uint buttons, ref double lt, ref double rt,
        ref double lx, ref double ly, ref double rx, ref double ry)
    {
        if (now - ReceivedAt >= TimeoutMs) return;
        buttons |= Buttons;
        lt = Math.Max(lt, LT);
        rt = Math.Max(rt, RT);
        // Compare whole sticks so two people can't accidentally combine axes on one stick.
        if (LX * LX + LY * LY > lx * lx + ly * ly) { lx = LX; ly = LY; }
        if (RX * RX + RY * RY > rx * rx + ry * ry) { rx = RX; ry = RY; }
    }
}
