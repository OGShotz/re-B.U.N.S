using System.Diagnostics;
using System.Windows.Forms;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;
using Nefarius.ViGEm.Client.Targets.DualShock4;

namespace ReBuns;

public static class InputNames
{
    public const int WheelUp = 0x1001, WheelDown = 0x1002, Max = 0x1100;

    public static int ToCode(string name)
    {
        switch (name)
        {
            case "Mouse1": return 1;
            case "Mouse2": return 2;
            case "Mouse3": return 4;
            case "Mouse4": return 5;
            case "Mouse5": return 6;
            case "WheelUp": return WheelUp;
            case "WheelDown": return WheelDown;
        }
        return Enum.TryParse<Keys>(name, true, out var k) ? (int)k & 0xFF : 0;
    }

    public static string ToName(int code) => code switch
    {
        1 => "Mouse1", 2 => "Mouse2", 4 => "Mouse3", 5 => "Mouse4", 6 => "Mouse5",
        WheelUp => "WheelUp", WheelDown => "WheelDown",
        13 => "Return",
        _ => ((Keys)code).ToString()
    };

    // Windows has two names for each punctuation key (Oem3 = Oemtilde, Oem1 = OemSemicolon ...): name them by key code
    static string OemSymbol(int code) => code switch
    {
        186 => ";", 187 => "=", 188 => ",", 189 => "-", 190 => ".", 191 => "/", 192 => "`",
        219 => "[", 220 => "\\", 221 => "]", 222 => "'", 226 => "\\", _ => null
    };

    /// <summary>True when two input names are the same physical key (e.g. "Oem3" and "Oemtilde").</summary>
    public static bool SameKey(string a, string b)
    {
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
        int ca = ToCode(a);
        return ca > 0 && ca == ToCode(b);
    }

    public static string Pretty(string name) =>
        name != null && name.StartsWith("Oem", StringComparison.OrdinalIgnoreCase) && OemSymbol(ToCode(name)) is { } sym ? sym : name switch
    {
        "Mouse1" => "L-Click", "Mouse2" => "R-Click", "Mouse3" => "M-Click",
        "Mouse4" => "Mouse 4", "Mouse5" => "Mouse 5", "WheelUp" => "Wheel ↑", "WheelDown" => "Wheel ↓",
        "LShiftKey" => "L-Shift", "RShiftKey" => "R-Shift", "LControlKey" => "L-Ctrl", "RControlKey" => "R-Ctrl",
        "LMenu" => "L-Alt", "RMenu" => "R-Alt", "Return" => "Enter", "Back" => "Backspace", "Oemcomma" => ",",
        "OemPeriod" => ".", "OemMinus" => "-", "Oemplus" => "=", "OemQuestion" => "/", "OemSemicolon" => ";",
        "OemQuotes" => "'", "OemOpenBrackets" => "[", "OemCloseBrackets" => "]", "OemPipe" => "\\", "Oemtilde" => "`",
        "Capital" => "Caps", "Escape" => "Esc", "LWin" => "Win", "RWin" => "R-Win",
        _ => name.StartsWith("D") && name.Length == 2 && char.IsDigit(name[1]) ? name[1..] : name
    };

    public static string ShortTarget(PadTarget t, ControllerType type = ControllerType.Xbox)
    {
        if (type == ControllerType.PlayStation)
        {
            return t switch
            {
                PadTarget.A => "✕",
                PadTarget.B => "○",
                PadTarget.X => "□",
                PadTarget.Y => "△",
                PadTarget.LB => "L1",
                PadTarget.RB => "R1",
                PadTarget.LT => "L2",
                PadTarget.RT => "R2",
                PadTarget.LS => "L3",
                PadTarget.RS => "R3",
                PadTarget.Back => "Share",
                PadTarget.Start => "Opt",
                PadTarget.Guide => "PS",
                PadTarget.LStickUp => "L3↑", PadTarget.LStickDown => "L3↓", PadTarget.LStickLeft => "L3←", PadTarget.LStickRight => "L3→",
                PadTarget.RStickUp => "R3↑", PadTarget.RStickDown => "R3↓", PadTarget.RStickLeft => "R3←", PadTarget.RStickRight => "R3→",
                PadTarget.DUp => "D↑", PadTarget.DDown => "D↓", PadTarget.DLeft => "D←", PadTarget.DRight => "D→",
                PadTarget.Focus => "L3+R3",
                _ => t.ToString()
            };
        }
        return t switch
        {
            PadTarget.LStickUp => "LS↑", PadTarget.LStickDown => "LS↓", PadTarget.LStickLeft => "LS←", PadTarget.LStickRight => "LS→",
            PadTarget.RStickUp => "RS↑", PadTarget.RStickDown => "RS↓", PadTarget.RStickLeft => "RS←", PadTarget.RStickRight => "RS→",
            PadTarget.DUp => "D↑", PadTarget.DDown => "D↓", PadTarget.DLeft => "D←", PadTarget.DRight => "D→",
            PadTarget.Focus => "L3+R3",
            _ => t.ToString()
        };
    }
}

public struct PadSnapshot
{
    public uint ButtonsMask;
    public byte LT, RT;
    public short LX, LY, RX, RY;

    public readonly bool Has(PadTarget t) => (ButtonsMask & (1u << (int)t)) != 0;

    public readonly string FormatButtons()
    {
        if (ButtonsMask == 0) return "—";
        var list = new List<string>(8);
        foreach (var t in Enum.GetValues<PadTarget>())
            if (t != PadTarget.None && Has(t)) list.Add(t.ToString());
        return string.Join(" + ", list);
    }
}

public sealed class Engine : IDisposable
{
    public bool Running { get; private set; }
    public bool Locked { get; private set; }
    public bool ProcessOk { get; private set; } = true;
    public bool Active => Running && Locked && ProcessOk;
    public string Error { get; private set; }
    public string ForegroundProcess { get; private set; } = "";
    public event Action StateChanged;
    /// <summary>Physical-pixel bounds of the monitor the mouse was locked to (set by SetLocked(true)).</summary>
    public System.Drawing.Rectangle LockedMonitorBounds { get; private set; }
    public volatile Action<string> Capture;

    Profile _profile;
    readonly object _lock = new();

    record struct CBind(int Code, Binding B);
    CBind[] _binds = Array.Empty<CBind>();
    bool[] _mapped = new bool[InputNames.Max];

    readonly bool[] _down = new bool[InputNames.Max];
    readonly bool[] _rawDown = new bool[InputNames.Max];
    readonly int[] _pressCount = new int[InputNames.Max];
    readonly int[] _tapCount = new int[InputNames.Max];
    readonly int[] _doubleTapCount = new int[InputNames.Max];
    readonly long[] _downTick = new long[InputNames.Max];
    readonly bool[] _isDoubleTapHold = new bool[InputNames.Max];
    readonly bool[] _swallowedDown = new bool[InputNames.Max];
    long _wheelUpUntil, _wheelDownUntil;
    int _accX, _accY;
    long _lastMoveTick;
    Native.POINT _anchor;
    Native.POINT _savedCursorPos;
    Native.POINT _centerPt;
    Native.POINT _lastPt;
    volatile bool _isResettingCursor;
    bool _aimSwitchedFromOnFoot;
    public string CurrentScenario { get; set; } = "On Foot";

    /// <summary>
    /// Set by the HUD check while a wanted level pauses minimap switching: F in the Vehicles scenario can only be
    /// "exit vehicle" (safes are cracked on foot), so it switches to On Foot.
    /// </summary>

    /// <summary>Switch scenario from outside the input hooks (e.g. HUD-based auto switching); thread-safe like the hotkeys.</summary>
    long _lastEnterExitMs;
    /// <summary>Tick count of the last F (Enter / Exit Vehicle) press while the pad is active, 0 if none.</summary>
    public long LastEnterExitMs => Volatile.Read(ref _lastEnterExitMs);

    public void SetScenario(string scenario)
    {
        if (string.Equals(CurrentScenario, scenario, StringComparison.OrdinalIgnoreCase)) return;
        _aimSwitchedFromOnFoot = false;
        CurrentScenario = scenario;
        StateChanged?.Invoke();
    }

    Thread _hookThread, _tickThread;
    uint _hookThreadId;
    IntPtr _kbHook, _msHook;
    readonly Native.HookProc _kbProc, _msProc;
    volatile bool _stop;

    ViGEmClient _client;
    IXbox360Controller _xboxPad;
    IDualShock4Controller _ds4Pad;
    public ControllerType ControllerType { get; set; } = ControllerType.Xbox;

    public PadSnapshot Snapshot;

    public bool IsRawDown(int code) => code > 0 && code < InputNames.Max && (_rawDown[code] || _down[code]);

    public Engine()
    {
        ReloadHotkeys();
        _kbProc = KbHook;
        _msProc = MsHook;
        _hookThread = new Thread(HookLoop) { IsBackground = true, Name = "re-B.U.N.S hooks", Priority = ThreadPriority.Highest };
        _hookThread.Start();
    }

    // Cached hotkey VK codes (0 = disabled)
    volatile int _hkOnFoot, _hkVehicles, _hkMelee, _hkAiming, _hkBicycle, _hkAircraft, _hkLock, _hkStop, _hkHold;
    volatile int _hkMap;
    readonly MapControls _mapControls = new();
    bool MapControlsOn => _mapControls.Active(Environment.TickCount64, AppSettings.Instance.AutoMapControls);
    internal void ObserveMap(bool visible)
    {
        if (Active && AppSettings.Instance.AutoMapControls) _mapControls.Observe(visible, Environment.TickCount64);
    }
    long _mapZoomInUntil, _mapZoomOutUntil;
    volatile bool _stickHold; // stick-hold key is down: the mouse places the stick and it stays there

    // ---- Weapon wheel number keys: 1-8 = Loadout slot (hold the wheel button, push the stick toward the slot, release) ----
    volatile int _wheelSlot = -1;   // slot being selected (0-7), -1 = none
    long _wheelStart;               // TickCount64 when its key was pressed
    /// <summary>Loadout wheel slot directions (degrees clockwise from up), measured on the game's wheel: 1 = top, clockwise.</summary>
    static readonly double[] WheelSlotDeg = { 0, 56, 90, 126, 180, 234, 270, 304 };
    // The stick only moves once the wheel is open (it opens partway into the hold); pushing it earlier turned the camera.
    const int WheelStickLeadMs = 300, WheelStickMinMs = 300, WheelStickAfterMs = 150;
    readonly int[] _hkWheel = new int[8]; // key codes for Loadout slots 1-8 (0 = none)
    volatile bool _hkLockWin, _hkLockTilde, _hkStopCtrlAlt;

    static int HotkeyCode(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return 0;
        int c = InputNames.ToCode(name);
        return c > 6 && c < 0x100 ? c : 0;
    }

    public void ReloadHotkeys()
    {
        var s = AppSettings.Instance;
        _hkOnFoot = HotkeyCode(s.HotkeyOnFoot);
        _hkVehicles = HotkeyCode(s.HotkeyVehicles);
        _hkMelee = HotkeyCode(s.HotkeyMelee);
        _hkAiming = HotkeyCode(s.HotkeyAiming);
        _hkBicycle = HotkeyCode(s.HotkeyBicycle);
        _hkAircraft = HotkeyCode(s.HotkeyAircraft);
        int map = HotkeyCode(s.HotkeyMap);
        if (map != _hkMap) _mapControls.Reset();
        _hkMap = map;
        _hkLock = HotkeyCode(s.HotkeyLock);
        _hkLockTilde = InputNames.SameKey(s.HotkeyLock, "Oemtilde");
        _hkLockWin = s.LockAlsoWindowsKey || _hkLock == 0x5B || _hkLock == 0x5C;
        _hkStop = HotkeyCode(s.HotkeyStop);
        _hkStopCtrlAlt = s.StopRequiresCtrlAlt;
        var wk = s.WeaponWheelSlotKeys ?? AppSettings.DefaultWheelKeys();
        for (int i = 0; i < _hkWheel.Length; i++) _hkWheel[i] = i < wk.Length ? HotkeyCode(wk[i]) : 0;
        // Stick hold also accepts the middle / side mouse buttons (it's used together with the mouse)
        int hold = string.IsNullOrWhiteSpace(s.HotkeyStickHold) ? 0 : InputNames.ToCode(s.HotkeyStickHold);
        _hkHold = hold is > 3 and < 0x100 ? hold : 0;
        if (_hkHold == 0) _stickHold = false;
    }

    public void SetProfile(Profile p)
    {
        lock (_lock)
        {
            _profile = p;
            var list = new List<CBind>();
            var mapped = new bool[InputNames.Max];
            foreach (var b in p.Bindings)
            {
                int c = InputNames.ToCode(b.Input);
                if (c <= 0 || b.Target == PadTarget.None || PadTargets.IsOverlayOnly(b.Target)) continue;
                list.Add(new CBind(c, b));
                mapped[c] = true;
            }
            _binds = list.ToArray();
            _mapped = mapped;
            _toggleState = new bool[_binds.Length];
            _lastPress = new int[_binds.Length];
            _lastTap = new int[_binds.Length];
            _lastDoubleTap = new int[_binds.Length];
            _pulseUntil = new long[_binds.Length];
            for (int i = 0; i < _binds.Length; i++)
            {
                int c = _binds[i].Code;
                _lastPress[i] = _pressCount[c];
                _lastTap[i] = _tapCount[c];
                _lastDoubleTap[i] = _doubleTapCount[c];
            }
        }
    }

    public bool Start()
    {
        if (Running) return true;
        try
        {
            _client ??= new ViGEmClient();
            if (ControllerType == ControllerType.PlayStation)
            {
                _ds4Pad = _client.CreateDualShock4Controller();
                _ds4Pad.AutoSubmitReport = false;
                _ds4Pad.Connect();
            }
            else
            {
                _xboxPad = _client.CreateXbox360Controller();
                _xboxPad.AutoSubmitReport = false;
                _xboxPad.Connect();
            }
            Error = null;
        }
        catch (Exception ex)
        {
            Error = "ViGEmBus driver not available: " + ex.Message;
            StateChanged?.Invoke();
            return false;
        }
        _stop = false;
        Running = true;
        SetLocked(true);
        _tickThread = new Thread(TickLoop) { IsBackground = true, Name = "re-B.U.N.S output", Priority = ThreadPriority.AboveNormal };
        _tickThread.Start();
        StateChanged?.Invoke();
        return true;
    }

    public void Stop()
    {
        if (!Running) return;
        _stop = true;
        _tickThread?.Join(500);
        SetLocked(false);
        Native.RestoreSystemCursors();
        Running = false;
        try { _xboxPad?.Disconnect(); } catch { }
        try { _ds4Pad?.Disconnect(); } catch { }
        _xboxPad = null;
        _ds4Pad = null;
        StateChanged?.Invoke();
    }

    public void ToggleLock() => SetLocked(!Locked);

    /// <summary>When set (the play.xbox window is open), the mouse lock uses this monitor instead of the one under the cursor.</summary>
    public System.Drawing.Rectangle? LockBoundsOverride { get; set; }

    /// <summary>Releases the mouse (Locked = false) so the user can interact with the desktop.</summary>
    public void Unlock() => SetLocked(false);

    void SetLocked(bool v)
    {
        if (v && !Running) v = false;
        if (Locked == v) return;
        if (v)
        {
            Native.GetCursorPos(out _savedCursorPos);
            // Physical pixels: the app is PerMonitorV2 DPI-aware, so Screen.Bounds & GetSystemMetrics
            // give exact physical coordinates on 125%/150% scaled and multi-monitor displays.
            int cx = 960, cy = 540;
            try
            {
                var screens = System.Windows.Forms.Screen.AllScreens;
                const int monIdx = -1; // always the active monitor (the monitor picker was removed)
                System.Drawing.Rectangle bounds;
                var play = LockBoundsOverride; // the play.xbox window's monitor while it is open
                if (play is { Width: > 0, Height: > 0 })
                    bounds = play.Value;
                else if (monIdx >= 0 && monIdx < screens.Length)
                    bounds = screens[monIdx].Bounds;
                else if (screens.Length > 0)
                    bounds = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(_savedCursorPos.X, _savedCursorPos.Y)).Bounds;
                else
                    bounds = new System.Drawing.Rectangle(0, 0, Native.GetSystemMetrics(0), Native.GetSystemMetrics(1));

                if (bounds.Width > 0 && bounds.Height > 0)
                {
                    LockedMonitorBounds = bounds;
                    cx = bounds.Left + bounds.Width / 2;
                    cy = bounds.Top + bounds.Height / 2;
                }
            }
            catch
            {
                int w = Native.GetSystemMetrics(0), h = Native.GetSystemMetrics(1);
                if (w > 0 && h > 0) { cx = w / 2; cy = h / 2; LockedMonitorBounds = new System.Drawing.Rectangle(0, 0, w, h); }
            }
            _centerPt = new Native.POINT { X = cx, Y = cy };
            _lastPt = _centerPt;
            _anchor = _centerPt;
            _isResettingCursor = true;
            Native.SetCursorPos(cx, cy);
        }
        else
        {
            Native.SetSystemCursorHidden(false);
            if (_savedCursorPos.X > 0 || _savedCursorPos.Y > 0)
                Native.SetCursorPos(_savedCursorPos.X, _savedCursorPos.Y);
        }
        Interlocked.Exchange(ref _accX, 0);
        Interlocked.Exchange(ref _accY, 0);
        Array.Clear(_down);
        Array.Clear(_isDoubleTapHold);
        _stickHold = false;
        _mapControls.Reset();
        Locked = v;
        Native.SetSystemCursorHidden(Active);
        StateChanged?.Invoke();
    }

    void RecordKeyDown(int code)
    {
        long now = Environment.TickCount64;
        if (!_down[code])
        {
            bool dbl = (now - _downTick[code]) <= 280;
            _downTick[code] = now;
            _down[code] = true;
            _pressCount[code]++;
            _isDoubleTapHold[code] = dbl;
            if (dbl) _doubleTapCount[code]++;
        }
    }

    void RecordKeyUp(int code)
    {
        long now = Environment.TickCount64;
        if (_down[code])
        {
            if (now - _downTick[code] <= 220)
                _tapCount[code]++;
        }
        _down[code] = false;
        _isDoubleTapHold[code] = false;
    }

    void HookLoop()
    {
        _hookThreadId = Native.GetCurrentThreadId();
        var mod = Native.GetModuleHandle(null);
        _kbHook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _kbProc, mod, 0);
        _msHook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, _msProc, mod, 0);
        SetupRawMouse(mod);
        while (Native.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0) Native.DispatchMessage(ref msg);
        Native.UnhookWindowsHookEx(_kbHook);
        Native.UnhookWindowsHookEx(_msHook);
        if (_rawWnd != IntPtr.Zero)
        {
            var rid = new[] { new Native.RAWINPUTDEVICE { usUsagePage = 1, usUsage = 2, dwFlags = Native.RIDEV_REMOVE, hwndTarget = IntPtr.Zero } };
            Native.RegisterRawInputDevices(rid, 1, (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.RAWINPUTDEVICE>());
            Native.DestroyWindow(_rawWnd);
        }
    }

    // ---- Raw Input mouse (optional): hardware counts instead of the hook's accelerated cursor position ----
    IntPtr _rawWnd;
    volatile bool _rawReady;
    Native.WndProcDelegate _rawWndProc;

    /// <summary>True when the Raw Input window is registered, so the "Use raw mouse input" setting can take effect.</summary>
    public bool RawMouseAvailable => _rawReady;

    void SetupRawMouse(IntPtr mod)
    {
        try
        {
            _rawWndProc = RawWndProc;
            var wc = new Native.WNDCLASSEX
            {
                cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.WNDCLASSEX>(),
                lpfnWndProc = System.Runtime.InteropServices.Marshal.GetFunctionPointerForDelegate(_rawWndProc),
                hInstance = mod,
                lpszClassName = "ReBunsRawMouse"
            };
            Native.RegisterClassEx(ref wc); // 0 when already registered; creating the window below still works
            _rawWnd = Native.CreateWindowEx(0, wc.lpszClassName, "", 0, 0, 0, 0, 0, Native.HWND_MESSAGE, IntPtr.Zero, mod, IntPtr.Zero);
            if (_rawWnd == IntPtr.Zero) return;
            // INPUTSINK: keep receiving while another window (the game or the stream window) has focus.
            var rid = new[] { new Native.RAWINPUTDEVICE { usUsagePage = 1, usUsage = 2, dwFlags = Native.RIDEV_INPUTSINK, hwndTarget = _rawWnd } };
            if (!Native.RegisterRawInputDevices(rid, 1, (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.RAWINPUTDEVICE>()))
            {
                Native.DestroyWindow(_rawWnd);
                _rawWnd = IntPtr.Zero;
                return;
            }
            _rawReady = true;
        }
        catch { _rawReady = false; }
    }

    unsafe IntPtr RawWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == Native.WM_INPUT && _rawReady && Active && AppSettings.Instance.RawMouseInput)
        {
            uint size = 0, hdr = (uint)sizeof(Native.RAWINPUTHEADER);
            if (Native.GetRawInputData(lParam, Native.RID_INPUT, IntPtr.Zero, ref size, hdr) == 0 && size is > 0 and <= 128)
            {
                byte* buf = stackalloc byte[(int)size];
                if (Native.GetRawInputData(lParam, Native.RID_INPUT, (IntPtr)buf, ref size, hdr) == size)
                {
                    var h = *(Native.RAWINPUTHEADER*)buf;
                    // hDevice 0 = injected by software (like the hook's injected check), relative moves only.
                    if (h.dwType == Native.RIM_TYPEMOUSE && h.hDevice != IntPtr.Zero)
                    {
                        var m = *(Native.RAWMOUSE*)(buf + hdr);
                        if ((m.usFlags & Native.MOUSE_MOVE_ABSOLUTE) == 0 && (m.lLastX != 0 || m.lLastY != 0))
                        {
                            Interlocked.Add(ref _accX, m.lLastX);
                            Interlocked.Add(ref _accY, m.lLastY);
                            Volatile.Write(ref _lastMoveTick, Environment.TickCount64);
                        }
                    }
                }
            }
        }
        return Native.DefWindowProc(hWnd, msg, wParam, lParam); // required for WM_INPUT cleanup
    }

    unsafe IntPtr KbHook(int n, IntPtr w, IntPtr l)
    {
        if (n < 0) return Native.CallNextHookEx(_kbHook, n, w, l);
        var k = *(Native.KBDLLHOOKSTRUCT*)l;
        if ((k.flags & Native.LLKHF_INJECTED) != 0) return Native.CallNextHookEx(_kbHook, n, w, l);
        int msg = (int)w;
        bool isDown = msg == Native.WM_KEYDOWN || msg == Native.WM_SYSKEYDOWN;
        int code = (int)k.vkCode & 0xFF;
        _rawDown[code] = isDown;
        // F = Enter / Exit Vehicle: the vehicle detector decides quickly in the seconds after it
        if (isDown && code == 0x46 && Running && Active) Volatile.Write(ref _lastEnterExitMs, Environment.TickCount64);

        if (isDown && Capture is { } cap)
        {
            Capture = null;
            _swallowedDown[code] = true;
            cap(InputNames.ToName(code));
            return (IntPtr)1;
        }

        // Ctrl + Alt + Delete (or Ctrl + Alt + Backspace) stops the virtual pad completely
        bool ctrlDown = _rawDown[0xA2] || _rawDown[0xA3] || _rawDown[0x11];
        bool altDown = _rawDown[0xA4] || _rawDown[0xA5] || _rawDown[0x12];
        if (Running && isDown && ctrlDown && altDown && code == 0x2E)
        {
            ThreadPool.QueueUserWorkItem(_ => Stop());
            return Native.CallNextHookEx(_kbHook, n, w, l);
        }
        int hkStop = _hkStop;
        if (Running && isDown && hkStop != 0 && code == hkStop)
        {
            if (_hkStopCtrlAlt)
            {
                if (ctrlDown && altDown)
                {
                    ThreadPool.QueueUserWorkItem(_ => Stop());
                    return Native.CallNextHookEx(_kbHook, n, w, l);
                }
            }
            else
            {
                _swallowedDown[code] = true;
                ThreadPool.QueueUserWorkItem(_ => Stop());
                return (IntPtr)1;
            }
        }

        // Configured lock key (default backtick; scanCode 0x29 is layout-independent) or Windows keys = Pause / Play virtual pad controls
        int hkLock = _hkLock;
        if (Running && ProcessOk && ((hkLock != 0 && code == hkLock) || (_hkLockTilde && k.scanCode == 0x29) ||
            (_hkLockWin && (code == 0x5B || code == 0x5C))))
        {
            const UnlockMode mode = UnlockMode.Toggle; // tap to lock / unlock (the Hold option was removed)
            if (isDown && !_winHeld)
            {
                _winHeld = true;
                if (mode == UnlockMode.Toggle) SetLocked(!Locked); else SetLocked(false);
            }
            else if (!isDown)
            {
                _winHeld = false;
                if (mode == UnlockMode.Hold) SetLocked(true);
            }
            return (IntPtr)1;
        }

        // Weapon wheel: top-row 1-8 pick a Loadout slot (takes priority over bindings on those keys)
        int wheelIdx = AppSettings.Instance.WeaponWheelKeys ? Array.IndexOf(_hkWheel, code) : -1;
        if (wheelIdx >= 0 && code != 0 && (Active || _swallowedDown[code]))
        {
            if (isDown)
            {
                if (!_swallowedDown[code] && Active) { Volatile.Write(ref _wheelStart, Environment.TickCount64); _wheelSlot = wheelIdx; }
                _swallowedDown[code] = true;
            }
            else _swallowedDown[code] = false;
            return (IntPtr)1;
        }

        if (_hkMap != 0 && code == _hkMap && (Active || _swallowedDown[code]))
        {
            if (Active && isDown && !_swallowedDown[code])
            {
                _mapControls.Toggle(Environment.TickCount64, AppSettings.Instance.AutoMapControls);
                Volatile.Write(ref _mapZoomInUntil, 0);
                Volatile.Write(ref _mapZoomOutUntil, 0);
            }
            _swallowedDown[code] = isDown;
            return (IntPtr)1;
        }

        // Stick hold (keyboard key variant)
        int hkHold = _hkHold;
        if (hkHold != 0 && code == hkHold && (Active || _stickHold || _swallowedDown[code]))
        {
            if (isDown) { _stickHold = Active; _swallowedDown[code] = true; }
            else { _stickHold = false; _swallowedDown[code] = false; }
            return (IntPtr)1;
        }

        // Quick Scenario Switcher hotkeys: F1 (On Foot), F2 (Vehicles), F3 (Melee), F4 (Aiming), F5 (Bicycle), F6 (Aircraft)
        if (Active && isDown)
        {
            if (code == _hkOnFoot) { _aimSwitchedFromOnFoot = false; CurrentScenario = "On Foot"; StateChanged?.Invoke(); return (IntPtr)1; }
            if (code == _hkVehicles) { _aimSwitchedFromOnFoot = false; CurrentScenario = "Land / Water Vehicles"; StateChanged?.Invoke(); return (IntPtr)1; }
            if (code == _hkMelee) { _aimSwitchedFromOnFoot = false; CurrentScenario = "Melee"; StateChanged?.Invoke(); return (IntPtr)1; }
            if (code == _hkAiming) { _aimSwitchedFromOnFoot = false; CurrentScenario = "Aiming"; StateChanged?.Invoke(); return (IntPtr)1; }
            if (code == _hkBicycle) { _aimSwitchedFromOnFoot = false; CurrentScenario = "Bicycle"; StateChanged?.Invoke(); return (IntPtr)1; }
            if (code == _hkAircraft) { _aimSwitchedFromOnFoot = false; CurrentScenario = "Aircraft"; StateChanged?.Invoke(); return (IntPtr)1; }

        }

        if (!isDown && _swallowedDown[code])
        {
            _swallowedDown[code] = false;
            RecordKeyUp(code);
            return (IntPtr)1;
        }

        if (Active)
        {
            bool mapped = _mapped[code];
            if (isDown)
            {
                if (mapped) RecordKeyDown(code);
                if (mapped) // unbound keys always reach the game (the "block unbound keys" option was removed)
                {
                    _swallowedDown[code] = true;
                    return (IntPtr)1;
                }
            }
        }
        return Native.CallNextHookEx(_kbHook, n, w, l);
    }
    bool _winHeld;

    unsafe IntPtr MsHook(int n, IntPtr w, IntPtr l)
    {
        if (n < 0) return Native.CallNextHookEx(_msHook, n, w, l);
        var m = *(Native.MSLLHOOKSTRUCT*)l;
        if ((m.flags & Native.LLMHF_INJECTED) != 0) return Native.CallNextHookEx(_msHook, n, w, l);
        int msg = (int)w;
        int code = 0; bool? down = null;
        switch (msg)
        {
            case Native.WM_LBUTTONDOWN: code = 1; down = true; break;
            case Native.WM_LBUTTONUP: code = 1; down = false; break;
            case Native.WM_RBUTTONDOWN: code = 2; down = true; break;
            case Native.WM_RBUTTONUP: code = 2; down = false; break;
            case Native.WM_MBUTTONDOWN: code = 4; down = true; break;
            case Native.WM_MBUTTONUP: code = 4; down = false; break;
            case Native.WM_XBUTTONDOWN: code = (m.mouseData >> 16) == 1 ? 5 : 6; down = true; break;
            case Native.WM_XBUTTONUP: code = (m.mouseData >> 16) == 1 ? 5 : 6; down = false; break;
            case Native.WM_MOUSEWHEEL: code = (short)(m.mouseData >> 16) > 0 ? InputNames.WheelUp : InputNames.WheelDown; down = true; break;
        }
        if (code is > 0 and < 0x100 && down.HasValue)
            _rawDown[code] = down.Value;

        if (down == true && code != 0 && Capture is { } cap)
        {
            Capture = null;
            if (code < 0x100) _swallowedDown[code] = true;
            cap(InputNames.ToName(code));
            return (IntPtr)1;
        }

        if (Active && MapControlsOn && msg == Native.WM_MOUSEWHEEL)
        {
            long until = Environment.TickCount64 + 100;
            Volatile.Write(ref _mapZoomInUntil, code == InputNames.WheelUp ? until : 0);
            Volatile.Write(ref _mapZoomOutUntil, code == InputNames.WheelDown ? until : 0);
            return (IntPtr)1;
        }

        // Stick hold (mouse button variant, e.g. Mouse 4)
        int hkHoldM = _hkHold;
        if (hkHoldM != 0 && code == hkHoldM && down.HasValue && (Active || _stickHold || _swallowedDown[code]))
        {
            if (down.Value) { _stickHold = Active; _swallowedDown[code] = true; }
            else { _stickHold = false; _swallowedDown[code] = false; }
            return (IntPtr)1;
        }

        if (down == false && _swallowedDown[code])
        {
            if (code == 2 && _aimSwitchedFromOnFoot)
            {
                _aimSwitchedFromOnFoot = false;
                CurrentScenario = "On Foot";
                StateChanged?.Invoke();
            }
            _swallowedDown[code] = false;
            RecordKeyUp(code);
            return (IntPtr)1;
        }

        if (!Active) return Native.CallNextHookEx(_msHook, n, w, l);

        if (code == 2 && down == true && AppSettings.Instance.AutoSwitchAimOnRightClick &&
            CurrentScenario.Equals("On Foot", StringComparison.OrdinalIgnoreCase))
        {
            _aimSwitchedFromOnFoot = true;
            CurrentScenario = "Aiming";
            StateChanged?.Invoke();
        }

        if (msg == Native.WM_MOUSEMOVE)
        {
            if (_isResettingCursor && m.pt.X == _centerPt.X && m.pt.Y == _centerPt.Y)
            {
                _isResettingCursor = false;
                _lastPt = m.pt;
                return (IntPtr)1;
            }
            _isResettingCursor = false;

            int dx = m.pt.X - _centerPt.X;
            int dy = m.pt.Y - _centerPt.Y;
            // Raw mode: Raw Input supplies the counts (RawWndProc); the hook just keeps the cursor parked.
            bool useRaw = _rawReady && AppSettings.Instance.RawMouseInput;
            if (!useRaw && (dx != 0 || dy != 0))
            {
                Interlocked.Add(ref _accX, dx);
                Interlocked.Add(ref _accY, dy);
                Volatile.Write(ref _lastMoveTick, Environment.TickCount64);
            }
            return (IntPtr)1;
        }
        if (code != 0 && down == true && _mapped[code])
        {
            long now = Environment.TickCount64;
            if (code == InputNames.WheelUp) { _wheelUpUntil = now + 70; _pressCount[code]++; }
            else if (code == InputNames.WheelDown) { _wheelDownUntil = now + 70; _pressCount[code]++; }
            else { RecordKeyDown(code); _swallowedDown[code] = true; }
            return (IntPtr)1;
        }
        return Native.CallNextHookEx(_msHook, n, w, l);
    }

    bool[] _toggleState = Array.Empty<bool>();
    int[] _lastPress = Array.Empty<int>();
    int[] _lastTap = Array.Empty<int>();
    int[] _lastDoubleTap = Array.Empty<int>();
    long[] _pulseUntil = Array.Empty<long>();

    void TickLoop()
    {
        Native.timeBeginPeriod(1);
        var sw = Stopwatch.StartNew();
        double last = 0, vx = 0, vy = 0;
        var mouseVel = new MouseVelocity();
        bool wasPanning = false;
        double hx = 0, hy = 0; bool holding = false; // stick-hold position (unit circle)
        double fcx = 0, fcy = 0;                      // flick carry: turn owed beyond full stick (stick-units x ms)
        double steerX = 0, gasRt = 0;                 // eased steering / gas for the driving-feel settings
        var turnSignals = new TurnSignals();
        long nextProcCheck = 0;
        try
        {
            while (!_stop)
            {
                Thread.Sleep(1);
                double now = sw.Elapsed.TotalMilliseconds;
                double dt = Math.Max(0.25, now - last);
                last = now;
                long tick = Environment.TickCount64;

                if (tick >= nextProcCheck) { nextProcCheck = tick + 250; CheckProcess(); }

                Profile p; CBind[] binds;
                lock (_lock) { p = _profile; binds = _binds; }
                if (p == null) continue;

                uint btnMask = 0;
                double lt = 0, rt = 0, lx = 0, ly = 0, rx = 0, ry = 0;

                bool active = Active;
                _down[InputNames.WheelUp] = _rawDown[InputNames.WheelUp] = tick < _wheelUpUntil;
                _down[InputNames.WheelDown] = _rawDown[InputNames.WheelDown] = tick < _wheelDownUntil;

                if (active)
                {
                    var overridden = ScenarioOverrides(binds, CurrentScenario);
                    for (int i = 0; i < binds.Length; i++)
                    {
                        var (code, b) = binds[i];
                        bool isGlobal = string.IsNullOrEmpty(b.Scenario) || b.Scenario.Equals("All", StringComparison.OrdinalIgnoreCase);
                        // A key bound in the current scenario (e.g. W = gas in Vehicles) overrides its "All"
                        // binding (W = walk), instead of pressing both controller inputs at once.
                        if ((isGlobal && overridden[code]) ||
                            !string.IsNullOrEmpty(b.Scenario) &&
                            !b.Scenario.Equals("All", StringComparison.OrdinalIgnoreCase) &&
                            !b.Scenario.Equals(CurrentScenario, StringComparison.OrdinalIgnoreCase))
                        {
                            // Keep inactive-scenario binds in sync so pressing F1-F4 doesn't replay
                            // presses that happened while that scenario was off (phantom taps/toggles).
                            _lastPress[i] = _pressCount[code];
                            _lastTap[i] = _tapCount[code];
                            _lastDoubleTap[i] = _doubleTapCount[code];
                            continue;
                        }

                        bool newEdge = false;
                        bool heldSignal = false;

                        switch (b.Activator)
                        {
                            case KeyActivator.Regular:
                                heldSignal = _down[code];
                                if (_pressCount[code] != _lastPress[i]) { _lastPress[i] = _pressCount[code]; newEdge = true; }
                                break;
                            case KeyActivator.SingleTap:
                                if (_tapCount[code] != _lastTap[i]) { _lastTap[i] = _tapCount[code]; newEdge = true; }
                                break;
                            case KeyActivator.LongHold:
                                heldSignal = _down[code] && (tick - _downTick[code]) >= 260;
                                if (heldSignal && _pressCount[code] != _lastPress[i]) { _lastPress[i] = _pressCount[code]; newEdge = true; }
                                break;
                            case KeyActivator.DoubleTap:
                                heldSignal = _down[code] && _isDoubleTapHold[code];
                                if (_doubleTapCount[code] != _lastDoubleTap[i]) { _lastDoubleTap[i] = _doubleTapCount[code]; newEdge = true; }
                                break;
                        }

                        bool on = false;
                        switch (b.Mode)
                        {
                            case BindMode.Hold:
                                if (b.Activator == KeyActivator.SingleTap && newEdge) _pulseUntil[i] = tick + 90;
                                else if (b.Activator == KeyActivator.DoubleTap && newEdge) _pulseUntil[i] = tick + 140;
                                on = heldSignal || tick < _pulseUntil[i];
                                break;
                            case BindMode.TapPulse:
                                if (newEdge) _pulseUntil[i] = tick + (long)Math.Clamp(AppSettings.Instance.TapPulseMs, 20, 600);
                                on = tick < _pulseUntil[i];
                                break;
                            case BindMode.HoldPulse:
                                if (newEdge) _pulseUntil[i] = tick + 650;
                                on = tick < _pulseUntil[i];
                                break;
                            case BindMode.Toggle:
                                if (newEdge) _toggleState[i] = !_toggleState[i];
                                on = _toggleState[i];
                                break;
                            case BindMode.Turbo:
                                on = heldSignal && (tick / Math.Max(10, b.TurboMs)) % 2 == 0;
                                break;
                        }

                        if (!on) continue;
                        double a = Math.Clamp(b.Amount, 0, 100) / 100.0;
                        switch (b.Target)
                        {
                            case PadTarget.LT: lt = Math.Max(lt, a); break;
                            case PadTarget.RT: rt = Math.Max(rt, a); break;
                            case PadTarget.LStickUp: ly += a; break;
                            case PadTarget.LStickDown: ly -= a; break;
                            case PadTarget.LStickLeft: lx -= a; break;
                            case PadTarget.LStickRight: lx += a; break;
                            case PadTarget.RStickUp: ry += a; break;
                            case PadTarget.RStickDown: ry -= a; break;
                            case PadTarget.RStickLeft: rx -= a; break;
                            case PadTarget.RStickRight: rx += a; break;
                            case PadTarget.Focus: btnMask |= (1u << (int)PadTarget.LS) | (1u << (int)PadTarget.RS); break;
                            default: btnMask |= 1u << (int)b.Target; break;
                        }
                    }
                    // Driving feel: ease the steering and the gas in land / water vehicles (instant when the settings are 0).
                    var ds = AppSettings.Instance;
                    bool driving = CurrentScenario.Equals("Land / Water Vehicles", StringComparison.OrdinalIgnoreCase);
                    if (driving && ds.AutoTurnSignals)
                        btnMask |= turnSignals.Step(tick, p.SchemeId == GtaLayoutId.LeftHanded ? rx : lx, btnMask);
                    else
                        turnSignals = default;
                    double dtc = Math.Min(dt, 50);
                    if (driving && (ds.SteerRampMs > 0 || ds.SteerCenterMs > 0))
                    {
                        double target = Math.Clamp(lx, -1, 1);
                        if (target != 0 && ds.SteerRampMs > 0) steerX = MoveToward(steerX, target, dtc / ds.SteerRampMs);
                        else if (target == 0 && ds.SteerCenterMs > 0) steerX = MoveToward(steerX, 0, dtc / ds.SteerCenterMs);
                        else steerX = target;
                        lx = steerX;
                    }
                    else steerX = lx;
                    if (driving && ds.ThrottleRampMs > 0 && rt > gasRt) gasRt = MoveToward(gasRt, rt, dtc / ds.ThrottleRampMs);
                    else gasRt = rt;
                    rt = gasRt;
                    Circle(ref lx, ref ly);
                    Circle(ref rx, ref ry);
                }
                else { steerX = 0; gasRt = 0; turnSignals = default; }

                int dx = Interlocked.Exchange(ref _accX, 0), dy = Interlocked.Exchange(ref _accY, 0);
                var ms = p.Mouse;
                bool panning = active && MapControlsOn;
                var mouseStick = panning ? MouseStick.Left : ms.Stick;
                if (panning != wasPanning)
                {
                    mouseVel.Reset();
                    fcx = fcy = 0;
                    holding = false;
                    wasPanning = panning;
                }
                if (panning)
                {
                    if (tick < Volatile.Read(ref _mapZoomInUntil)) rt = 1;
                    if (tick < Volatile.Read(ref _mapZoomOutUntil)) lt = 1;
                }
                if (active && !panning && ms.Stick != MouseStick.None && _stickHold)
                {
                    // Stick hold: the mouse moves the stick like a thumb and it STAYS there (no spring back to centre).
                    // Hold down -> stays fully down (hotwiring); move in circles -> the stick rotates along its edge
                    // (key cloner). Released -> back to centre and normal mouse look.
                    if (!holding) { holding = true; hx = hy = 0; vx = vy = 0; fcx = fcy = 0; mouseVel.Reset(); }
                    double gy = ms.InvertY ? dy : -dy;
                    hx += dx / StickHoldCounts; hy += gy / StickHoldCounts;
                    Circle(ref hx, ref hy);
                    if (ms.Stick == MouseStick.Right) { rx = Math.Clamp(rx + hx, -1, 1); ry = Math.Clamp(ry + hy, -1, 1); Circle(ref rx, ref ry); }
                    else { lx = Math.Clamp(lx + hx, -1, 1); ly = Math.Clamp(ly + hy, -1, 1); Circle(ref lx, ref ly); }
                }
                else if (active && mouseStick != MouseStick.None)
                {
                    if (holding) { holding = false; hx = hy = 0; }
                    // Mouse speed over a short rolling window (see MouseVelocity): low lag, no coasting after the
                    // mouse stops, and the turn stays proportional to the distance moved.
                    (vx, vy) = mouseVel.Step(now, dx, dy, ms.SmoothingMs);

                    double ix = vx * ms.SensitivityX / 60.0, iy = -vy * ms.SensitivityY / 60.0;
                    if (!panning && ms.InvertY) iy = -iy;
                    double mag = Math.Sqrt(ix * ix + iy * iy);
                    // Turn intent u along (dx, dy): may exceed full stick (1) on fast flicks.
                    double u = mag > 0.003 ? Math.Pow(mag, Math.Max(0.1, ms.Curve)) : 0;
                    double ux = mag > 0.003 ? ix / mag * u : 0, uy = mag > 0.003 ? iy / mag * u : 0;
                    double carryMax = panning ? 0 : Math.Clamp(ms.FlickCarryMs, 0, 1000);
                    if (carryMax <= 0) { fcx = fcy = 0; }
                    else
                    {
                        // Flick carry: the part of a flick beyond full stick is owed and paid out while the request is below
                        // full, so a fast flick still turns as far as the mouse moved (the game caps turn speed at full stick).
                        double fc = Math.Sqrt(fcx * fcx + fcy * fcy);
                        if (fc > 0 && u > 0.05 && (ux * fcx + uy * fcy) / (u * fc) < -0.3) { fcx = fcy = 0; fc = 0; } // reversed: cancel
                        if (u > 1)
                        {
                            fcx += (ux - ux / u) * dt; fcy += (uy - uy / u) * dt;
                            ux /= u; uy /= u; u = 1;
                            fc = Math.Sqrt(fcx * fcx + fcy * fcy);
                            if (fc > carryMax) { fcx *= carryMax / fc; fcy *= carryMax / fc; }
                        }
                        else if (fc > 0)
                        {
                            double take = Math.Min(1 - u, fc / Math.Max(dt, 0.25)); // stick units this tick
                            double px = fcx / fc * take, py = fcy / fc * take;
                            ux += px; uy += py;
                            fcx -= px * dt; fcy -= py * dt;
                            if (fcx * fcx + fcy * fcy < 1e-6) fcx = fcy = 0;
                            u = Math.Sqrt(ux * ux + uy * uy);
                            if (u > 1) { ux /= u; uy /= u; u = 1; }
                        }
                    }
                    if (u > 0.003)
                    {
                        double c = Math.Min(1, u);
                        double ad = Math.Clamp(ms.AntiDeadzone, 0, 95) / 100.0;
                        double outMag = Math.Min(1, ad + (1 - ad) * c);
                        double ox = ux / u * outMag, oy = uy / u * outMag;
                        if (mouseStick == MouseStick.Right)
                        {
                            rx = Math.Clamp(rx + ox, -1, 1);
                            ry = Math.Clamp(ry + oy, -1, 1);
                        }
                        else
                        {
                            lx = Math.Clamp(lx + ox, -1, 1);
                            ly = Math.Clamp(ly + oy, -1, 1);
                        }
                    }
                }
                else { vx = vy = 0; fcx = fcy = 0; mouseVel.Reset(); }

                // Recoil compensation: pull the look stick down while firing (aiming / on foot only).
                double recoil = Math.Clamp(AppSettings.Instance.RecoilPull, 0, 60) / 100.0;
                if (active && !panning && recoil > 0 && rt > 0.3 && ms.Stick != MouseStick.None &&
                    (CurrentScenario.Equals("Aiming", StringComparison.OrdinalIgnoreCase) || CurrentScenario.Equals("On Foot", StringComparison.OrdinalIgnoreCase)))
                {
                    if (ms.Stick == MouseStick.Right) ry = Math.Clamp(ry - recoil, -1, 1); else ly = Math.Clamp(ly - recoil, -1, 1);
                }

                // Weapon wheel slot pick: wheel button held for WeaponWheelHoldMs; the look stick (the one the mouse drives)
                // pointed at the slot from shortly after the press until just after the button is released.
                int ws = _wheelSlot;
                if (ws >= 0)
                {
                    long el = tick - Volatile.Read(ref _wheelStart);
                    int hold = Math.Clamp(AppSettings.Instance.WeaponWheelHoldMs, 300, 2000);
                    if (!active || el >= hold + WheelStickAfterMs) Interlocked.CompareExchange(ref _wheelSlot, -1, ws);
                    else
                    {
                        var wheelBtn = p.SchemeId == GtaLayoutId.LeftHanded ? PadTarget.RB : PadTarget.LB;
                        if (el < hold) btnMask |= 1u << (int)wheelBtn;
                        if (el >= Math.Max(WheelStickMinMs, hold - WheelStickLeadMs))
                        {
                            double a = WheelSlotDeg[ws] * Math.PI / 180;
                            if (p.Mouse.Stick == MouseStick.Left) { lx = Math.Sin(a); ly = Math.Cos(a); }
                            else { rx = Math.Sin(a); ry = Math.Cos(a); }
                        }
                    }
                }

                Submit(btnMask, lt, rt, lx, ly, rx, ry);
            }
        }
        finally
        {
            Submit(0, 0, 0, 0, 0, 0, 0);
            Native.timeEndPeriod(1);
        }
    }

    internal struct TurnSignals
    {
        const int TurnHoldMs = 75;
        const int StraightHoldMs = 650;
        const int MinimumSignalMs = 2200;
        const int TapMs = 90;
        const int ReleaseGapMs = 50;
        const uint Left = 1u << (int)PadTarget.DLeft;
        const uint Right = 1u << (int)PadTarget.DRight;
        const uint DPad = Left | Right | (1u << (int)PadTarget.DUp) | (1u << (int)PadTarget.DDown);

        int _direction;
        int _signalled;
        int _activeSignal;
        long _directionSince;
        long _earliestCancel;
        long _tapUntil;
        uint _tap;

        internal uint Step(long tick, double steering, uint buttons)
        {
            int direction = steering <= -0.5 ? -1 : steering >= 0.5 ? 1 : 0;
            if (_direction == 0 && tick - _directionSince >= StraightHoldMs)
                _signalled = 0;
            if (direction != _direction)
            {
                _direction = direction;
                _directionSince = tick;
            }

            long held = tick - _directionSince;
            if ((buttons & DPad) != 0)
            {
                if (direction != 0) _signalled = direction;
                if ((buttons & (Left | Right)) != 0 || tick < _tapUntil)
                    _activeSignal = 0;
                _tapUntil = tick;
                return 0;
            }

            if (tick < _tapUntil) return _tap;
            if (_tapUntil != 0 && tick < _tapUntil + ReleaseGapMs) return 0;

            bool newTurn = direction != 0 && direction != _signalled && held >= TurnHoldMs;
            if (_activeSignal != 0)
            {
                bool oppositeTurn = newTurn && direction != _activeSignal;
                bool straightAgain = direction == 0 && held >= StraightHoldMs && tick >= _earliestCancel;
                if (!oppositeTurn && !straightAgain) return 0;
                int previous = _activeSignal;
                _activeSignal = 0;
                return Tap(tick, previous);
            }

            if (newTurn)
            {
                _signalled = direction;
                _activeSignal = direction;
                _earliestCancel = tick + MinimumSignalMs;
                return Tap(tick, direction);
            }

            return 0;
        }

        uint Tap(long tick, int direction)
        {
            _tap = direction < 0 ? Left : Right;
            _tapUntil = tick + TapMs;
            return _tap;
        }
    }

    CBind[] _ovBinds;
    string _ovScenario;
    bool[] _ovCodes = new bool[InputNames.Max];

    /// <summary>Codes that have at least one binding specific to <paramref name="scenario"/> (cached per binds/scenario).</summary>
    bool[] ScenarioOverrides(CBind[] binds, string scenario)
    {
        if (ReferenceEquals(binds, _ovBinds) && string.Equals(scenario, _ovScenario, StringComparison.OrdinalIgnoreCase))
            return _ovCodes;
        var codes = new bool[InputNames.Max];
        foreach (var (code, b) in binds)
            if (!string.IsNullOrEmpty(b.Scenario) && b.Scenario.Equals(scenario, StringComparison.OrdinalIgnoreCase))
                codes[code] = true;
        _ovCodes = codes; _ovBinds = binds; _ovScenario = scenario;
        return codes;
    }

    /// <summary>Mouse counts (pixels of raw movement) for a full stick deflection while the stick-hold key is held.</summary>
    const double StickHoldCounts = 150;

    static double MoveToward(double cur, double target, double step) => cur < target ? Math.Min(target, cur + step) : Math.Max(target, cur - step);

    static void Circle(ref double x, ref double y)
    {
        double m = Math.Sqrt(x * x + y * y);
        if (m > 1) { x /= m; y /= m; }
    }

    static short Ax(double v) => (short)Math.Clamp(Math.Round(v * 32767), -32768, 32767);

    PadSnapshot _lastSent;
    bool _hasSent;
    void Submit(uint btnMask, double lt, double rt, double lx, double ly, double rx, double ry)
    {
        var s = new PadSnapshot
        {
            ButtonsMask = btnMask,
            LT = (byte)Math.Round(Math.Clamp(lt, 0, 1) * 255), RT = (byte)Math.Round(Math.Clamp(rt, 0, 1) * 255),
            LX = Ax(lx), LY = Ax(ly), RX = Ax(rx), RY = Ax(ry)
        };
        Snapshot = s;
        if (_xboxPad == null && _ds4Pad == null) return;
        if (_hasSent && s.ButtonsMask == _lastSent.ButtonsMask && s.LT == _lastSent.LT && s.RT == _lastSent.RT &&
            s.LX == _lastSent.LX && s.LY == _lastSent.LY && s.RX == _lastSent.RX && s.RY == _lastSent.RY) return;
        _lastSent = s;
        _hasSent = true;
        try
        {
            if (_ds4Pad != null)
            {
                void DsBtn(DualShock4Button b, PadTarget t) => _ds4Pad.SetButtonState(b, s.Has(t));
                DsBtn(DualShock4Button.Cross, PadTarget.A);
                DsBtn(DualShock4Button.Circle, PadTarget.B);
                DsBtn(DualShock4Button.Square, PadTarget.X);
                DsBtn(DualShock4Button.Triangle, PadTarget.Y);
                DsBtn(DualShock4Button.ShoulderLeft, PadTarget.LB);
                DsBtn(DualShock4Button.ShoulderRight, PadTarget.RB);
                DsBtn(DualShock4Button.TriggerLeft, PadTarget.LT);
                DsBtn(DualShock4Button.TriggerRight, PadTarget.RT);
                DsBtn(DualShock4Button.ThumbLeft, PadTarget.LS);
                DsBtn(DualShock4Button.ThumbRight, PadTarget.RS);
                DsBtn(DualShock4Button.Share, PadTarget.Back);
                DsBtn(DualShock4Button.Options, PadTarget.Start);

                byte spec = 0;
                if (s.Has(PadTarget.Guide)) spec |= 1; // PS Button
                if (s.Has(PadTarget.Back)) spec |= 2;  // Touchpad click
                _ds4Pad.SetSpecialButtonsFull(spec);

                bool dUp = s.Has(PadTarget.DUp), dDown = s.Has(PadTarget.DDown);
                bool dLeft = s.Has(PadTarget.DLeft), dRight = s.Has(PadTarget.DRight);
                DualShock4DPadDirection dir = DualShock4DPadDirection.None;
                if (dUp && dRight) dir = DualShock4DPadDirection.Northeast;
                else if (dUp && dLeft) dir = DualShock4DPadDirection.Northwest;
                else if (dDown && dRight) dir = DualShock4DPadDirection.Southeast;
                else if (dDown && dLeft) dir = DualShock4DPadDirection.Southwest;
                else if (dUp) dir = DualShock4DPadDirection.North;
                else if (dDown) dir = DualShock4DPadDirection.South;
                else if (dLeft) dir = DualShock4DPadDirection.West;
                else if (dRight) dir = DualShock4DPadDirection.East;
                _ds4Pad.SetDPadDirection(dir);

                _ds4Pad.SetSliderValue(DualShock4Slider.LeftTrigger, s.LT);
                _ds4Pad.SetSliderValue(DualShock4Slider.RightTrigger, s.RT);

                byte dsLx = (byte)Math.Clamp((s.LX + 32768) / 257, 0, 255);
                byte dsLy = (byte)Math.Clamp((-s.LY + 32768) / 257, 0, 255);
                byte dsRx = (byte)Math.Clamp((s.RX + 32768) / 257, 0, 255);
                byte dsRy = (byte)Math.Clamp((-s.RY + 32768) / 257, 0, 255);
                _ds4Pad.SetAxisValue(DualShock4Axis.LeftThumbX, dsLx);
                _ds4Pad.SetAxisValue(DualShock4Axis.LeftThumbY, dsLy);
                _ds4Pad.SetAxisValue(DualShock4Axis.RightThumbX, dsRx);
                _ds4Pad.SetAxisValue(DualShock4Axis.RightThumbY, dsRy);
                _ds4Pad.SubmitReport();
            }
            else if (_xboxPad != null)
            {
                void Btn(Xbox360Button b, PadTarget t) => _xboxPad.SetButtonState(b, s.Has(t));
                Btn(Xbox360Button.A, PadTarget.A); Btn(Xbox360Button.B, PadTarget.B);
                Btn(Xbox360Button.X, PadTarget.X); Btn(Xbox360Button.Y, PadTarget.Y);
                Btn(Xbox360Button.LeftShoulder, PadTarget.LB); Btn(Xbox360Button.RightShoulder, PadTarget.RB);
                Btn(Xbox360Button.Back, PadTarget.Back); Btn(Xbox360Button.Start, PadTarget.Start);
                Btn(Xbox360Button.Guide, PadTarget.Guide);
                Btn(Xbox360Button.LeftThumb, PadTarget.LS); Btn(Xbox360Button.RightThumb, PadTarget.RS);
                Btn(Xbox360Button.Up, PadTarget.DUp); Btn(Xbox360Button.Down, PadTarget.DDown);
                Btn(Xbox360Button.Left, PadTarget.DLeft); Btn(Xbox360Button.Right, PadTarget.DRight);
                _xboxPad.SetSliderValue(Xbox360Slider.LeftTrigger, s.LT);
                _xboxPad.SetSliderValue(Xbox360Slider.RightTrigger, s.RT);
                _xboxPad.SetAxisValue(Xbox360Axis.LeftThumbX, s.LX);
                _xboxPad.SetAxisValue(Xbox360Axis.LeftThumbY, s.LY);
                _xboxPad.SetAxisValue(Xbox360Axis.RightThumbX, s.RX);
                _xboxPad.SetAxisValue(Xbox360Axis.RightThumbY, s.RY);
                _xboxPad.SubmitReport();
            }
        }
        catch { }
    }

    void CheckProcess()
    {
        var p = _profile;
        string name = "";

        // Detect actual Ctrl+Alt+Delete Secure Desktop (Winlogon) — NOT transient fg == IntPtr.Zero when closing/switching apps!
        if (Running)
        {
            IntPtr hDesk = Native.OpenInputDesktop(0, false, 0x0001); // DESKTOP_READOBJECTS
            if (hDesk == IntPtr.Zero)
            {
                int err = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
                if (err == 5) // ERROR_ACCESS_DENIED => Secure Desktop (Ctrl+Alt+Delete)
                {
                    ThreadPool.QueueUserWorkItem(_ => Stop());
                    return;
                }
            }
            else
            {
                Native.CloseDesktop(hDesk);
            }
        }

        IntPtr fg = Native.GetForegroundWindow();
        if (fg != IntPtr.Zero)
        {
            try
            {
                Native.GetWindowThreadProcessId(fg, out var pid);
                using var proc = Process.GetProcessById((int)pid);
                name = proc.ProcessName + ".exe";
            }
            catch { }
        }
        ForegroundProcess = name;
        // Remapping is always active while locked, whatever app is in front (the old "only when a game app is
        // focused" option was removed; saved profiles that had it on are ignored).
        bool ok = true;
        if (ok != ProcessOk)
        {
            ProcessOk = ok;
            if (!ok) Array.Clear(_down);
            Native.SetSystemCursorHidden(Active);
            StateChanged?.Invoke();
        }
    }

    public void Dispose()
    {
        Stop();
        Native.RestoreSystemCursors();
        if (_hookThreadId != 0) Native.PostThreadMessage(_hookThreadId, Native.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _client?.Dispose();
    }
}
