using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Cv = OpenCvSharp;
using Drw = System.Drawing;

namespace ReBuns;

// ============================================================================================
// Button Prompt Overlay: detects the game's on-screen controller prompts (A / RB / LT ...) by
// template matching and draws the user's mapped keyboard / mouse key on top of them.
// ============================================================================================

static class PromptLog
{
    static readonly string LogPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "re-B.U.N.S", "crash.log");

    public static void Write(string what, Exception ex = null)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.AppendAllText(LogPath, $"{DateTime.Now}: [PromptOverlay] {what}{(ex != null ? "\n" + ex : "")}\n");
        }
        catch { }
    }
}

static class OvNative
{
    public delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);

    public const int GWL_EXSTYLE = -20;
    public const long WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x08000000;
    public const uint SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;
    public static readonly IntPtr HWND_TOPMOST = new(-1);

    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc fn, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out Native.RECT r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll")] public static extern int GetWindowTextLength(IntPtr h);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtr(IntPtr h, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern IntPtr SetWindowLongPtr(IntPtr h, int index, IntPtr value);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetWindowDisplayAffinity(IntPtr h, uint affinity);
    public const uint WDA_EXCLUDEFROMCAPTURE = 0x11, WDA_NONE = 0; // EXCLUDEFROMCAPTURE (Windows 10 2004+): left out of screen captures
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out Native.RECT r, int size);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool QueryFullProcessImageName(IntPtr h, uint flags, StringBuilder sb, ref uint size);

    /// <summary>Places a window at a physical-pixel rectangle, topmost, without activating it.</summary>
    public static void SetTopmostPx(IntPtr hwnd, Drw.Rectangle r) =>
        SetWindowPos(hwnd, HWND_TOPMOST, r.X, r.Y, r.Width, r.Height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
}

/// <summary>
/// High-resolution waitable timer (Windows 10 1803+): sleeps accurate to ~0.5 ms instead of rounding up to the
/// default 15.6 ms timer tick like a plain Wait(ms).
/// </summary>
sealed class HiResTimer : WaitHandle
{
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern IntPtr CreateWaitableTimerExW(IntPtr attrs, string name, uint flags, uint access);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetWaitableTimer(IntPtr h, ref long due, int period, IntPtr completion, IntPtr arg, bool resume);
    const uint CREATE_WAITABLE_TIMER_HIGH_RESOLUTION = 0x2, TIMER_ALL_ACCESS = 0x1F0003;

    HiResTimer(IntPtr h) { SafeWaitHandle = new Microsoft.Win32.SafeHandles.SafeWaitHandle(h, ownsHandle: true); }

    public static HiResTimer TryCreate()
    {
        var h = CreateWaitableTimerExW(IntPtr.Zero, null, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS);
        return h == IntPtr.Zero ? null : new HiResTimer(h);
    }

    /// <summary>Sleeps <paramref name="ms"/> milliseconds, or until <paramref name="cancel"/> is set.</summary>
    public void Wait(int ms, WaitHandle cancel)
    {
        long due = -(long)ms * 10000; // relative, 100 ns units
        if (!SetWaitableTimer(SafeWaitHandle.DangerousGetHandle(), ref due, 0, IntPtr.Zero, IntPtr.Zero, false)) { cancel.WaitOne(ms); return; }
        WaitAny(new[] { this, cancel });
    }
}

/// <summary>Top-level window enumeration helpers (physical-pixel rects via DWM extended frame bounds).</summary>
static class WinInfo
{
    const int DWMWA_EXTENDED_FRAME_BOUNDS = 9, DWMWA_CLOAKED = 14;

    static string ExeOf(uint pid, Dictionary<uint, string> cache)
    {
        if (cache.TryGetValue(pid, out var cached)) return cached;
        string name = "";
        IntPtr h = OvNative.OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (h != IntPtr.Zero)
        {
            try
            {
                var sb = new StringBuilder(520);
                uint n = (uint)sb.Capacity;
                if (OvNative.QueryFullProcessImageName(h, 0, sb, ref n)) name = Path.GetFileName(sb.ToString());
            }
            finally { OvNative.CloseHandle(h); }
        }
        cache[pid] = name;
        return name;
    }

    static bool Cloaked(IntPtr h) => OvNative.DwmGetWindowAttribute(h, DWMWA_CLOAKED, out int v, 4) == 0 && v != 0;

    static Drw.Rectangle RectOf(IntPtr h)
    {
        Native.RECT r;
        if (OvNative.DwmGetWindowAttribute(h, DWMWA_EXTENDED_FRAME_BOUNDS, out r, Marshal.SizeOf<Native.RECT>()) != 0 &&
            !OvNative.GetWindowRect(h, out r))
            return Drw.Rectangle.Empty;
        return Drw.Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
    }

    static bool SameExe(string actual, string wanted)
    {
        wanted = wanted.Trim();
        return string.Equals(actual, wanted, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(actual, wanted + ".exe", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The app's visible, non-minimized top-level window (physical pixels): the largest one whose title contains
    /// <paramref name="titleHint"/> (e.g. "xbox" for the browser tab on play.xbox.com), else the largest one.
    /// </summary>
    public static Drw.Rectangle FindTarget(string exe, string titleHint, out IntPtr hwnd)
    {
        var cache = new Dictionary<uint, string>();
        var best = Drw.Rectangle.Empty; IntPtr bestH = IntPtr.Zero;
        long bestArea = 0; bool bestHinted = false;
        bool useHint = !string.IsNullOrWhiteSpace(titleHint);
        OvNative.EnumProc cb = (h, _) =>
        {
            if (!OvNative.IsWindowVisible(h) || OvNative.IsIconic(h)) return true;
            Native.GetWindowThreadProcessId(h, out var pid);
            if (!SameExe(ExeOf(pid, cache), exe) || Cloaked(h)) return true;
            var r = RectOf(h);
            if (r.Width < 64 || r.Height < 64) return true;
            bool hinted = useHint && TitleOf(h).Contains(titleHint, StringComparison.OrdinalIgnoreCase);
            long area = (long)r.Width * r.Height;
            if ((hinted && !bestHinted) || (hinted == bestHinted && area > bestArea)) { bestArea = area; best = r; bestH = h; bestHinted = hinted; }
            return true;
        };
        OvNative.EnumWindows(cb, IntPtr.Zero);
        GC.KeepAlive(cb);
        hwnd = bestH;
        return best;
    }

    static string TitleOf(IntPtr h)
    {
        int len = OvNative.GetWindowTextLength(h);
        if (len <= 0) return "";
        var sb = new StringBuilder(len + 1);
        OvNative.GetWindowText(h, sb, sb.Capacity);
        return sb.ToString();
    }

    /// <summary>Every visible titled top-level app window (browsers: one entry per browser window).</summary>
    public static List<(string Exe, string Title)> ListWindows()
    {
        var cache = new Dictionary<uint, string>();
        var list = new List<(string Exe, string Title)>();
        uint self = (uint)Environment.ProcessId;
        OvNative.EnumProc cb = (h, _) =>
        {
            if (!OvNative.IsWindowVisible(h)) return true;
            if (h != RemotePlay.Handle && (OvNative.GetWindowLongPtr(h, OvNative.GWL_EXSTYLE).ToInt64() & OvNative.WS_EX_TOOLWINDOW) != 0) return true;
            Native.GetWindowThreadProcessId(h, out var pid);
            if ((pid == self && h != PlayWindow.Handle) || Cloaked(h)) return true;
            string title = TitleOf(h);
            if (title.Length == 0 && h == RemotePlay.Handle) title = "PS Remote Play";
            if (title.Length == 0) return true;
            string exe = ExeOf(pid, cache);
            if (exe.Length == 0) return true;
            list.Add((exe, title));
            return true;
        };
        OvNative.EnumWindows(cb, IntPtr.Zero);
        GC.KeepAlive(cb);
        return list;
    }

    /// <summary>Distinct processes that currently own a visible titled top-level window (first title wins).</summary>
    public static List<(string Exe, string Title)> ListTitled()
    {
        var cache = new Dictionary<uint, string>();
        var list = new List<(string Exe, string Title)>();
        uint self = (uint)Environment.ProcessId;
        OvNative.EnumProc cb = (h, _) =>
        {
            if (!OvNative.IsWindowVisible(h)) return true;
            int len = OvNative.GetWindowTextLength(h);
            if (len <= 0) return true;
            if ((OvNative.GetWindowLongPtr(h, OvNative.GWL_EXSTYLE).ToInt64() & OvNative.WS_EX_TOOLWINDOW) != 0) return true;
            Native.GetWindowThreadProcessId(h, out var pid);
            if (pid == self || Cloaked(h)) return true;
            string exe = ExeOf(pid, cache);
            if (exe.Length == 0 || list.Any(x => string.Equals(x.Exe, exe, StringComparison.OrdinalIgnoreCase))) return true;
            var sb = new StringBuilder(len + 1);
            OvNative.GetWindowText(h, sb, sb.Capacity);
            list.Add((exe, sb.ToString()));
            return true;
        };
        OvNative.EnumWindows(cb, IntPtr.Zero);
        GC.KeepAlive(cb);
        return list;
    }
}

// ------------------------------------------------------------------------------------------
// Taught icon storage: %AppData%\re-B.U.N.S\PromptIcons\icons.json + PNG crops
// ------------------------------------------------------------------------------------------
public sealed class PromptIcon
{
    public string File { get; set; } = "";
    public PadTarget Target { get; set; }
    public int TeachTargetHeight { get; set; }
}

public sealed class PromptIconStore
{
    public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "re-B.U.N.S", "PromptIcons");
    static string JsonPath => Path.Combine(Dir, "icons.json");

    readonly object _lock = new();
    readonly List<PromptIcon> _icons = new();
    public event Action Changed;

    public PromptIconStore()
    {
        try
        {
            if (System.IO.File.Exists(JsonPath))
                _icons = JsonSerializer.Deserialize<List<PromptIcon>>(System.IO.File.ReadAllText(JsonPath)) ?? new();
        }
        catch (Exception ex) { PromptLog.Write("Failed to read icons.json", ex); }
    }

    /// <summary>Bump when the icons in re-B.U.N.S/PromptIcons change so existing installs get the new set.</summary>
    public const int BundledVersion = 7;
    const int BundledTeachHeight = 2160; // the built-in icons were cut from a 3840x2160 capture

    /// <summary>
    /// Installs the built-in icons (embedded "PromptIcons/*.png", named gta6menu_&lt;PadTarget&gt;.png) into the icon
    /// folder once per BundledVersion. Overwrites only the built-in files; icons the user taught are untouched.
    /// </summary>
    public void InstallBundled()
    {
        var settings = AppSettings.Instance;
        if (settings.BundledIconsVersion >= BundledVersion) return;
        var asm = typeof(PromptIconStore).Assembly;
        int installed = 0;
        try
        {
            Directory.CreateDirectory(Dir);
            var bundled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var res in asm.GetManifestResourceNames().Where(n => n.StartsWith("PromptIcons/", StringComparison.Ordinal) && n.EndsWith(".png", StringComparison.OrdinalIgnoreCase)))
            {
                string file = res["PromptIcons/".Length..];
                bundled.Add(file);
                string name = Path.GetFileNameWithoutExtension(file);
                int us = name.LastIndexOf('_');
                if (us < 0 || !Enum.TryParse<PadTarget>(name[(us + 1)..], out var target) || target == PadTarget.None) continue;
                using (var src = asm.GetManifestResourceStream(res))
                using (var dst = System.IO.File.Create(Path.Combine(Dir, file)))
                    src!.CopyTo(dst);
                lock (_lock)
                {
                    if (!_icons.Any(i => string.Equals(i.File, file, StringComparison.OrdinalIgnoreCase)))
                        _icons.Add(new PromptIcon { File = file, Target = target, TeachTargetHeight = BundledTeachHeight });
                }
                installed++;
            }
            // Built-in icons dropped from the set (e.g. the PS5 touchpad) are removed from existing installs too.
            lock (_lock)
            {
                foreach (var old in _icons.Where(i => IsBuiltIn(i.File) && !bundled.Contains(i.File)).ToList())
                {
                    _icons.Remove(old);
                    try { System.IO.File.Delete(Path.Combine(Dir, old.File)); } catch { }
                    PromptLog.Write($"Removed retired built-in icon {old.File}");
                }
            }
            lock (_lock) SaveJson();
            settings.BundledIconsVersion = BundledVersion;
            settings.Save();
            PromptLog.Write($"Installed {installed} built-in prompt icons (set v{BundledVersion}).");
        }
        catch (Exception ex) { PromptLog.Write("Installing built-in prompt icons failed", ex); }
        if (installed > 0) Changed?.Invoke();
    }

    public int Count { get { lock (_lock) return _icons.Count(i => IsBuiltIn(i.File)); } }
    /// <summary>Built-in icons only (icons taught by older versions are no longer used).</summary>
    public PromptIcon[] Snapshot() { lock (_lock) return _icons.Where(i => IsBuiltIn(i.File)).ToArray(); }

    /// <summary>
    /// Only the icons for the selected controller: the game shows one glyph family at a time, and matching both let a
    /// PS5 icon win on an Xbox prompt (e.g. Y labelled with another button's key). Motion and combined zoom icons are shared.
    /// </summary>
    public PromptIcon[] Snapshot(ControllerType type)
    {
        bool ps = type == ControllerType.PlayStation;
        return Snapshot().Where(i => IsPs(i.File) == ps || i.Target == PadTarget.DUpDown ||
            i.File.StartsWith("gta6menu_RStick", StringComparison.OrdinalIgnoreCase)).ToArray();
    }
    static bool IsPs(string file) => file.StartsWith("gta6menu_ps_", StringComparison.OrdinalIgnoreCase);
    static bool IsBuiltIn(string file) => file.StartsWith("gta6menu_", StringComparison.OrdinalIgnoreCase);
    public static string PathOf(PromptIcon i) => Path.Combine(Dir, i.File);

    void SaveJson()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            System.IO.File.WriteAllText(JsonPath, JsonSerializer.Serialize(_icons, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) { PromptLog.Write("Failed to write icons.json", ex); }
    }

}

// ------------------------------------------------------------------------------------------
// Detector
// ------------------------------------------------------------------------------------------
public enum OverlayState { Off, NotLocked, NoIcons, NoTarget, Scanning, Error }

/// <summary>A shown label. Cx/Cy: sub-pixel icon centre (target-relative px); Stamp: capture time (Stopwatch ticks).</summary>
public readonly record struct PromptHit(PadTarget Target, Drw.Rectangle Rect, double Cx, double Cy, long Stamp);

/// <summary>What the overlay should show: hits are relative to <see cref="TargetRect"/> (physical pixels).</summary>
public sealed record PromptSnapshot(Drw.Rectangle TargetRect, PromptHit[] Hits, string Scenario);

public sealed class PromptDetector : IDisposable
{
    const double BrightThreshold = 187; // gray level (0-255) a prompt glyph must exceed to be a candidate
    const double KeepMargin = 0.08; // score margin that keeps an already-shown label alive
    const int BudgetMs = 200, HoldMs = 450,  MaxHitsPerTemplate = 3, MaxCandidates = 100;
    const double ScanScale = 0.5;
    const int TrackIntervalMs = 16; // fast tracking of shown labels between full scans (~60/s)
    const int MaxTracked = 6, JumpFactor = 4; // a button's label may jump up to 4 icon-sizes between full scans

    sealed class Tpl
    {
        public PromptIcon Icon;
        public Cv.Mat Full;      // grayscale, as taught
        public Cv.Mat Mask;      // 255 = icon pixel, 0 = transparent (from the PNG's alpha); null = whole crop
        public bool Red;        // A taught red prompt can match another red prompt.
        public Cv.Mat Scaled;    // scaled for the current target height (and the 0.5 scan scale)
        public Cv.Mat ScaledMask;
        public Cv.Mat Result = new();
        // Bright-blob signature, measured on the template at scan scale (0.5) exactly like a frame is processed:
        // bounding box of its largest bright blob. Lets one template match an icon of ANY on-screen size.
        public Cv.Rect Blob;
        public readonly Dictionary<int, STpl> ByScale = new(); // key = round(scale * ScaleSteps), at scan scale
        public readonly Dictionary<int, STpl> FullByScale = new(); // same keys, full resolution
    }

    /// <summary>A template resized for matching, with its mask (null = no transparency). Owned by its Tpl.</summary>
    sealed class STpl
    {
        public Cv.Mat Img, Mask;
        public bool FullRes; // true: sized for the full-resolution frame; false: for the 0.5 scan scale
        public bool Alive => Img != null && !Img.IsDisposed;
    }

    sealed class Track
    {
        public PadTarget Target;
        public Drw.Rectangle Rect;      // whole-pixel box (size + search window)
        public double Cx, Cy;           // sub-pixel icon centre
        public long Last;               // TickCount64 when last confirmed (hold timer)
        public long Stamp;              // Stopwatch ticks of the capture that produced Cx/Cy
        public long Followed;           // TickCount64 of the last successful follow step
        public long FailSince;          // TickCount64 the follower started missing it (0 = found last time / confirmed by a scan)
        public Tpl Tpl;
        public STpl S;                  // template at the size currently matched
        public STpl[] Sizes;            // S and one size step either side (full-res), for growing/shrinking prompts
    }

    static void Place(Track tr, Drw.Rectangle r, long stamp)
    {
        tr.Rect = r; tr.Cx = r.X + r.Width / 2.0; tr.Cy = r.Y + r.Height / 2.0; tr.Stamp = stamp;
    }

    readonly object _sync = new(); // guards _tracks, templates/buffers disposal, _target and publishing (scan + follow threads)
    Thread _followThread;

    readonly Engine _engine;
    readonly PromptIconStore _store;
    readonly Action<PromptSnapshot> _publish;
    readonly Thread _thread;
    readonly ManualResetEventSlim _stopEvt = new(false);
    // The follower lost a label: wake the scan thread now instead of waiting out the rest of its 200 ms slot
    readonly AutoResetEvent _kick = new(false);
    long _lastKick;
    void KickScan()
    {
        long now = Environment.TickCount64;
        if (now - _lastKick < 40) return; // a scan takes longer than this anyway: no storm of back-to-back scans
        _lastKick = now;
        try { _kick.Set(); } catch (ObjectDisposedException) { }
    }
    volatile bool _stop, _reload = true;
    ControllerType _tplType; // icon family the loaded templates are for

    // Capture buffers (reused between scans)
    Drw.Bitmap _bmp;
    Drw.Graphics _gfx;
    readonly Cv.Mat _gray = new(), _small = new(), _bin = new(), _res = new();
    readonly Cv.Mat _scanColor = new();
    readonly Cv.Mat _kernel = Cv.Cv2.GetStructuringElement(Cv.MorphShapes.Rect, new Cv.Size(5, 5));
    readonly Cv.Mat _kernel3 = Cv.Cv2.GetStructuringElement(Cv.MorphShapes.Rect, new Cv.Size(3, 3));
    readonly Cv.Mat _binOpen = new();
    readonly List<Cv.Rect> _boxes = new();

    List<Tpl> _tpls = new();
    int _tplHeight = -1;
    readonly List<Track> _tracks = new();
    int _lastSig;
    bool _published;

    Drw.Rectangle _target;
    string _targetDesc = "";
    long _nextResolve;

    int _failures;
    string _error;
    long _winStart;
    int _winScans;

    public OverlayState State { get; private set; } = OverlayState.Off;
    public double AvgScanMs { get; private set; }
    public double ScansPerSec { get; private set; }
    public double CaptureMs { get; private set; }
    /// <summary>Label follower: time to re-find all labels in a frame, and age of the frame when the labels were published (status line).</summary>
    public double FollowMs { get; private set; }
    public double LabelDelayMs { get; private set; }
    public double MatchMs { get; private set; }
    public int IconCount => _store.Count;

    public PromptDetector(Engine engine, PromptIconStore store, Action<PromptSnapshot> publish)
    {
        _engine = engine; _store = store; _publish = publish;
        _store.Changed += () => _reload = true;
        _thread = new Thread(Run) { IsBackground = true, Name = "re-B.U.N.S prompt detector", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
        // Following shown labels runs on its own thread so full scans (30-80 ms) never pause it.
        _followThread = new Thread(FollowLoop) { IsBackground = true, Name = "re-B.U.N.S prompt follower", Priority = ThreadPriority.Highest };
        _followThread.Start();
    }

    public string StatusText()
    {
        switch (State)
        {
            case OverlayState.Off: return "Off";
            case OverlayState.NotLocked: return "Waiting — pad not locked";
            case OverlayState.NoIcons: return "No prompt icons";
            case OverlayState.NoTarget: return $"Waiting — {AppSettings.Instance.OverlayTargetProcess} window not found (minimized?)";
            case OverlayState.Error: return $"Error: {_error} (see crash.log)";
            default:
                return string.Create(CultureInfo.InvariantCulture,
                    $"Scanning {_targetDesc}{(WindowCaptureActive ? " (window capture)" : "")}: {ScansPerSec:0.#} scans/s, {AvgScanMs:0.#} ms per scan (capture {CaptureMs:0.#} ms · match {MatchMs:0.#} ms), {IconCount} icons; labels follow in {FollowMs:0.#} ms, {LabelDelayMs:0.#} ms behind the picture, drawn {PromptOverlayWindow.ShownAgeMs:0.#} ms after it");
        }
    }

    /// <summary>Resolves the capture target now. Falls back to the monitor under the cursor if the pad never locked.</summary>
    public bool TryResolveTarget(out Drw.Rectangle rect, out string desc) => TryResolveTarget(out rect, out desc, out _);

    bool TryResolveTarget(out Drw.Rectangle rect, out string desc, out IntPtr hwnd)
    {
        string proc = AppSettings.Instance.OverlayTargetProcess;
        hwnd = IntPtr.Zero;
        // the built-in play.xbox window (or the PS Remote Play window) wins while it is open: read its own pixels
        var play = PlayWindow.Handle;
        bool ps = false;
        if (play == IntPtr.Zero) { play = RemotePlay.Handle; ps = play != IntPtr.Zero; }
        if (play != IntPtr.Zero && OvNative.IsWindowVisible(play) && !OvNative.IsIconic(play) && OvNative.GetWindowRect(play, out var pr))
        {
            rect = new Drw.Rectangle(pr.Left, pr.Top, pr.Right - pr.Left, pr.Bottom - pr.Top);
            hwnd = play;
            desc = ps ? "PS Remote Play window" : "play.xbox window";
            return rect.Width >= 64 && rect.Height >= 64;
        }
        if (string.IsNullOrWhiteSpace(proc))
        {
            rect = _engine.LockedMonitorBounds;
            if (rect.Width <= 0 || rect.Height <= 0)
                rect = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).Bounds;
            desc = "locked screen";
        }
        else
        {
            rect = WinInfo.FindTarget(proc, AppSettings.Instance.OverlayTargetTitle, out hwnd);
            desc = proc;
        }
        return rect.Width >= 64 && rect.Height >= 64;
    }

    // ---- Window capture (an app window target): only that window's own pixels, never other windows on top ----
    WindowCapture _wcap;   // created/replaced/disposed by the scan thread; read by the follow thread
    long _wcapRetryAt, _borderRecheckAt;

    /// <summary>Window capture is running but Windows still draws its yellow border (not allowed in Settings).</summary>
    public bool WindowCaptureHasBorder { get { var w = Volatile.Read(ref _wcap); return w != null && !w.Closed && !w.Borderless; } }

    /// <summary>True while the detector reads the target window's own content (our overlay can't confuse it).</summary>
    public bool WindowCaptureActive { get { var w = Volatile.Read(ref _wcap); return w != null && !w.Closed && w.FrameId > 0; } }

    /// <summary>Scan thread: keep a window capture on <paramref name="hwnd"/> (zero = screen target: none).</summary>
    void SyncWindowCapture(IntPtr hwnd)
    {
        var cur = _wcap;
        if (cur != null && cur.Hwnd == hwnd && !cur.Closed)
        {
            // Yellow border on: once the user allows borderless capture in Windows Settings, restart without it.
            if (cur.Borderless || Environment.TickCount64 < _borderRecheckAt) return;
            _borderRecheckAt = Environment.TickCount64 + 5000;
            if (!WindowCapture.BorderlessAllowed()) return;
        }
        if (cur != null) { Volatile.Write(ref _wcap, null); cur.Dispose(); _wcSeenReset = true; }
        if (hwnd == IntPtr.Zero || Environment.TickCount64 < _wcapRetryAt) return;
        var wc = WindowCapture.TryCreate(hwnd);
        if (wc == null) { _wcapRetryAt = Environment.TickCount64 + 10000; PromptLog.Write("Window capture unavailable; using screen capture"); return; }
        Volatile.Write(ref _wcap, wc);
    }

    OverlayState Evaluate()
    {
        if (!AppSettings.Instance.OverlayEnabled) return OverlayState.Off;
        if (!_engine.Running || !_engine.Locked) return OverlayState.NotLocked;
        if (_store.Count == 0) return OverlayState.NoIcons;
        return OverlayState.Scanning;
    }

    void Run()
    {
        var sw = Stopwatch.StartNew();
        while (!_stop)
        {
            Perf.SampleThread("scan");
            try
            {
                var st = Evaluate();
                if (st != OverlayState.Scanning)
                {
                    State = st;
                    bool hud = HudWanted;
                    Idle(keepCapture: hud);
                    if (hud) HudOnlyStep(); else _vc?.Reset();
                    _stopEvt.Wait(200);
                    continue;
                }

                long t0 = sw.ElapsedTicks;
                long now = Environment.TickCount64;
                if (now >= _nextResolve || _target.IsEmpty)
                {
                    TryResolveTarget(out var tgt, out var desc, out var hwnd);
                    lock (_sync) { _target = tgt; _targetDesc = desc; }
                    SyncWindowCapture(tgt.Width >= 64 ? hwnd : IntPtr.Zero);
                    _nextResolve = now + 1000; // re-resolve ~1/s, not per frame
                }
                if (_target.Width < 64 || _target.Height < 64)
                {
                    State = OverlayState.NoTarget;
                    Idle();
                    _stopEvt.Wait(250);
                    continue;
                }

                if (_engine.ControllerType != _tplType) _reload = true; // Xbox / PlayStation switched: other icon set
                if (_reload) { _reload = false; lock (_sync) LoadTemplates(); }
                ScanOnce(now);
                _failures = 0;
                _error = null;
                State = OverlayState.Scanning;

                double ms = (sw.ElapsedTicks - t0) * 1000.0 / Stopwatch.Frequency;
                if (ms > 150 && Environment.TickCount64 - _lastScanSpikeLog > 2000)
                {
                    _lastScanSpikeLog = Environment.TickCount64;
                    PromptLog.Write(string.Create(CultureInfo.InvariantCulture, $"Slow scan: {ms:0} ms (capture {CaptureMs:0} · match {MatchMs:0} · picture check {HudMs:0}), {IconCount} icons"));
                }
                AvgScanMs = AvgScanMs == 0 ? ms : AvgScanMs * 0.9 + ms * 0.1;
                _winScans++;
                long el = Environment.TickCount64 - _winStart;
                if (el >= 1000)
                {
                    ScansPerSec = _winScans * 1000.0 / el;
                    _winScans = 0; _winStart = Environment.TickCount64;
                }
                long nextFull = t0 + (long)((BudgetMs) * Stopwatch.Frequency / 1000.0);
                long rest = (nextFull - sw.ElapsedTicks) * 1000 / Stopwatch.Frequency;
                if (rest > 0) WaitHandle.WaitAny(new[] { _stopEvt.WaitHandle, (WaitHandle)_kick }, (int)rest);
            }
            catch (Exception ex)
            {
                _failures++;
                _error = ex.Message;
                if (_failures <= 3 || _failures % 50 == 0) PromptLog.Write($"Scan failed ({_failures}x)", ex);
                if (_failures >= 3) State = OverlayState.Error;
                if (_failures % 3 == 0) lock (_sync) DisposeBuffers(); // rebuild capture buffers after repeated failures
                _stopEvt.Wait((int)Math.Min(2000, 250 * _failures));
            }
        }
    }

    /// <summary>Prompt overlay off but HUD switching on: capture the game frame and check the HUD only (~5/s).</summary>
    void HudOnlyStep()
    {
        try
        {
            long now = Environment.TickCount64;
            if (now >= _nextResolve || _target.IsEmpty)
            {
                TryResolveTarget(out var tgt, out var desc, out var hwnd);
                lock (_sync) { _target = tgt; _targetDesc = desc; }
                SyncWindowCapture(tgt.Width >= 64 ? hwnd : IntPtr.Zero);
                _nextResolve = now + 1000;
            }
            if (_target.Width < 64 || _target.Height < 64) return;
            if (CaptureFrame(_target, color: false)) CheckHud();
        }
        catch (Exception ex) { PromptLog.Write("HUD-only capture failed", ex); }
    }

    /// <summary>Hide the overlay (once) and forget tracks while the detector is not scanning.</summary>
    void Idle(bool keepCapture = false)
    {
        lock (_sync) IdleLocked(keepCapture);
    }

    void IdleLocked(bool keepCapture = false)
    {
        _tracks.Clear();
        _winScans = 0; _winStart = Environment.TickCount64; ScansPerSec = 0; AvgScanMs = 0; CaptureMs = 0; MatchMs = 0;
        if (_published)
        {
            _published = false; _lastSig = 0;
            _publish(new PromptSnapshot(Drw.Rectangle.Empty, Array.Empty<PromptHit>(), ""));
        }
        if (keepCapture) return; // HUD switching still reads the game frame
        if (_bmp != null) DisposeBuffers(); // free capture memory while idle
        if (_wcap != null) { var w = _wcap; Volatile.Write(ref _wcap, null); w.Dispose(); }
    }

    void DisposeBuffers()
    {
        _gfx?.Dispose(); _gfx = null;
        _bmp?.Dispose(); _bmp = null;
        DisposeTemplates(scaledOnly: true);
        _tplHeight = -1;
    }

    void DisposeTemplates(bool scaledOnly)
    {
        foreach (var t in _tpls)
        {
            t.Scaled?.Dispose(); t.Scaled = null;
            t.ScaledMask?.Dispose(); t.ScaledMask = null;
            foreach (var st in t.ByScale.Values.Concat(t.FullByScale.Values)) { st?.Img?.Dispose(); st?.Mask?.Dispose(); }
            t.ByScale.Clear(); t.FullByScale.Clear();
            if (!scaledOnly) { t.Full?.Dispose(); t.Mask?.Dispose(); t.Result?.Dispose(); }
        }
        if (!scaledOnly) _tpls = new();
    }

    void LoadTemplates()
    {
        _tracks.Clear(); // tracks reference templates that are about to be disposed
        DisposeTemplates(scaledOnly: false);
        var list = new List<Tpl>();
        _tplType = _engine.ControllerType;
        foreach (var icon in _store.Snapshot(_tplType))
        {
            try
            {
                var bytes = File.ReadAllBytes(PromptIconStore.PathOf(icon));
                using var raw = Cv.Cv2.ImDecode(bytes, Cv.ImreadModes.Unchanged);
                if (raw.Empty() || raw.Width < 4 || raw.Height < 4) continue;
                var m = new Cv.Mat();
                Cv.Mat mask = null;
                if (raw.Channels() == 4)
                {
                    // Transparent background (e.g. icons cut out of the game's controls screen): match icon pixels only.
                    Cv.Cv2.CvtColor(raw, m, Cv.ColorConversionCodes.BGRA2GRAY);
                    using var alpha = raw.ExtractChannel(3);
                    mask = new Cv.Mat();
                    Cv.Cv2.Threshold(alpha, mask, 127, 255, Cv.ThresholdTypes.Binary);
                    if (Cv.Cv2.CountNonZero(mask) == mask.Width * mask.Height) { mask.Dispose(); mask = null; } // fully opaque
                }
                else if (raw.Channels() == 3) Cv.Cv2.CvtColor(raw, m, Cv.ColorConversionCodes.BGR2GRAY);
                else raw.CopyTo(m);
                Cv.Scalar sdm;
                if (mask != null) Cv.Cv2.MeanStdDev(m, out _, out sdm, mask); else Cv.Cv2.MeanStdDev(m, out _, out sdm);
                if (sdm.Val0 < 1.0) { m.Dispose(); mask?.Dispose(); continue; } // flat template cannot be matched with normalized correlation
                list.Add(new Tpl
                {
                    Icon = icon, Full = m, Mask = mask,
                    Red = IsRedBadge(raw, new Cv.Rect(0, 0, raw.Width, raw.Height), ignoreTransparent: true)
                });
            }
            catch (Exception ex) { PromptLog.Write($"Failed to load icon {icon.File}", ex); }
        }
        _tpls = list;
        _tplHeight = -1;
        _blobThr = -1;
    }

    void BuildScaledTemplates(int targetH)
    {
        foreach (var t in _tpls)
        {
            t.Scaled?.Dispose(); t.Scaled = null; // tracks re-check Scaled before use
            double sc = ScanScale * (t.Icon.TeachTargetHeight > 0 ? (double)targetH / t.Icon.TeachTargetHeight : 1.0);
            int w = (int)Math.Round(t.Full.Width * sc), h = (int)Math.Round(t.Full.Height * sc);
            if (w < 6 || h < 6) continue;
            var m = new Cv.Mat();
            Cv.Cv2.Resize(t.Full, m, new Cv.Size(w, h), 0, 0, sc < 1 ? Cv.InterpolationFlags.Area : Cv.InterpolationFlags.Linear);
            t.Scaled = m;
            t.ScaledMask?.Dispose(); t.ScaledMask = t.Mask == null ? null : ResizeMask(t.Mask, w, h);
        }
        _tplHeight = targetH;
    }

    readonly record struct Hit(Tpl Tpl, Drw.Rectangle Rect, double Score, STpl S, int Q = -1);
    readonly List<Hit> _hits = new(), _kept = new();
    enum CandidateSource { Dilated, Raw, ZoomArm }
    readonly List<(Cv.Rect Box, double Dist, CandidateSource Source)> _cands = new();
    bool _loggedCandCap;

    static bool Fits(Cv.Mat tpl, int bw, int bh) =>
        bw >= 0.5 * tpl.Width && bw <= 1.6 * tpl.Width && bh >= 0.5 * tpl.Height && bh <= 1.6 * tpl.Height;

    /// <summary>Full game frame of target <paramref name="r"/> into _gray (window capture when running, else GDI). False = no frame.</summary>
    bool CaptureFrame(Drw.Rectangle r, bool color = true)
    {
        int w = r.Width, h = r.Height;
        var wc = Volatile.Read(ref _wcap);
        if (wc != null && !wc.Closed && wc.FrameId > 0)
        {
            // The target window's own content (other windows and our overlay on top are not in it)
            if (!wc.Grab(new Drw.Rectangle(0, 0, w, h), _gray, -1, 0, out _, out _, color ? _scanColor : null)) return false;
            return _gray.Width == w && _gray.Height == h; // window being resized: the next scan catches up
        }
        if (_bmp == null || _bmp.Width != w || _bmp.Height != h)
        {
            _gfx?.Dispose(); _bmp?.Dispose();
            _bmp = new Drw.Bitmap(w, h, Drw.Imaging.PixelFormat.Format32bppRgb);
            _gfx = Drw.Graphics.FromImage(_bmp);
        }
        // Screen-DC copy (no CAPTUREBLT: our own layered overlay is not captured; hardware video is).
        _gfx.CopyFromScreen(r.X, r.Y, 0, 0, new Drw.Size(w, h), Drw.CopyPixelOperation.SourceCopy);
        var data = _bmp.LockBits(new Drw.Rectangle(0, 0, w, h), Drw.Imaging.ImageLockMode.ReadOnly, Drw.Imaging.PixelFormat.Format32bppRgb);
        try
        {
            using var src = Cv.Mat.FromPixelData(h, w, Cv.MatType.CV_8UC4, data.Scan0, data.Stride);
            Cv.Cv2.CvtColor(src, _gray, Cv.ColorConversionCodes.BGRA2GRAY);
            if (color) src.CopyTo(_scanColor);
        }
        finally { _bmp.UnlockBits(data); }
        return true;
    }

    // ---- HUD-based On Foot / Vehicles switching ----
    // The frame is read for either the minimap auto-switch or the sample recorder (which turns the auto-switch off:
    // its labels must come from the scenario the player sets).
    bool HudWanted => (AppSettings.Instance.AutoMapControls || AppSettings.Instance.AutoScenarioFromPicture || AppSettings.Instance.RecordScenarioSamples) && _engine.Running && _engine.Locked;
    // The picture detector replaces the minimap one when both are on.
    static bool PictureSwitchOn => AppSettings.Instance.AutoScenarioFromPicture;
    /// <summary>What the HUD check sees right now ("" when off).</summary>
    public string HudStatus => !HudWanted ? "" : AppSettings.Instance.RecordScenarioSamples
        ? $"recording samples ({_rec?.Saved ?? 0} this session)" + (PictureSwitchOn && !string.IsNullOrEmpty(_vc?.Seen) ? $", {_vc.Seen}" : "")
        : (_vc?.Seen ?? "");
    const long SkipAfterEnterExitMs = 3000; // getting in / out frames are ambiguous and often filed under the old scenario
    readonly MapClassifier _mapClassifier = new();
    VehicleClassifier _vc;
    bool _vcFailed;

    readonly Cv.Mat _fullBgra = new();
    SampleRecorder _rec;

    void CheckHud()
    {
        if (!HudWanted) { _vc?.Reset(); return; }
        long lastF = _engine.LastEnterExitMs;
        if (AppSettings.Instance.RecordScenarioSamples && (lastF == 0 || Environment.TickCount64 - lastF > SkipAfterEnterExitMs))
        {
            try
            {
                var full = new Drw.Rectangle(0, 0, _gray.Width, _gray.Height);
                (_rec ??= new SampleRecorder()).Offer(_engine.CurrentScenario, m => ReadColor(full, m), _fullBgra);
            }
            catch (Exception ex) { PromptLog.Write("Sample recording failed", ex); }
        }
        bool autoMap = AppSettings.Instance.AutoMapControls;
        if (autoMap || PictureSwitchOn)
        {
            if (!ReadColor(new Drw.Rectangle(0, 0, _gray.Width, _gray.Height), _fullBgra) || _fullBgra.Empty()) return;
            if (autoMap) _engine.ObserveMap(_mapClassifier.IsMap(_fullBgra));
            if (!PictureSwitchOn) return;
            if (_vc == null && !_vcFailed) { _vc = VehicleClassifier.TryCreate(); _vcFailed = _vc == null; }
            if (_vc == null) return;
            try
            {
                _vc.Update(_fullBgra, _engine);
            }
            catch (Exception ex) { PromptLog.Write("Vehicle detector failed", ex); }
            return;
        }
    }

    /// <summary>BGRA copy of <paramref name="area"/> (target-relative) of the frame CaptureFrame just read.
    /// The play.xbox stream draws a thin stats strip across the top of the picture. The vehicle detector and the sample
    /// recorder never saw it before the built-in window, so its rows are painted over with the first clean row (same geometry).</summary>
    bool ReadColor(Drw.Rectangle area, Cv.Mat bgraOut)
    {
        if (!ReadColorRaw(area, bgraOut)) return false;
        if (AppSettings.Instance.HideStreamStatsStrip && _targetDesc == "play.xbox window" && area.Y == 0 && bgraOut.Rows >= 100)
        {
            int n = (int)Math.Round(bgraOut.Rows * StatsStripFrac);
            using var clean = bgraOut.RowRange(n, n + 1);
            for (int i = 0; i < n; i++) { using var row = bgraOut.RowRange(i, i + 1); clean.CopyTo(row); }
        }
        return true;
    }

    const double StatsStripFrac = 0.06;

    bool ReadColorRaw(Drw.Rectangle area, Cv.Mat bgraOut)
    {
        var wc = Volatile.Read(ref _wcap);
        if (wc != null && !wc.Closed && wc.FrameId > 0) return wc.GrabBgra(area, bgraOut);
        if (_bmp == null) return false;
        area = Drw.Rectangle.Intersect(area, new Drw.Rectangle(0, 0, _bmp.Width, _bmp.Height));
        if (area.Width <= 0 || area.Height <= 0) return false;
        var data = _bmp.LockBits(area, Drw.Imaging.ImageLockMode.ReadOnly, Drw.Imaging.PixelFormat.Format32bppRgb);
        try
        {
            using var src = Cv.Mat.FromPixelData(area.Height, area.Width, Cv.MatType.CV_8UC4, data.Scan0, data.Stride);
            src.CopyTo(bgraOut);
        }
        finally { _bmp.UnlockBits(data); }
        return true;
    }

    void ScanOnce(long now)
    {
        var r = _target;
        int w = r.Width, h = r.Height;
        long c0 = Stopwatch.GetTimestamp();
        if (_tplHeight != h) lock (_sync) BuildScaledTemplates(h);
        if (!CaptureFrame(r)) return;
        Cv.Cv2.Resize(_gray, _small, new Cv.Size(), ScanScale, ScanScale, Cv.InterpolationFlags.Area);
        long c1 = Stopwatch.GetTimestamp();

        var set = AppSettings.Instance;
        double thr = Math.Clamp(set.OverlayMatchScore, 0.3, 0.99);
        // Hysteresis: match at a slightly lower score so a label that's already showing survives stream
        // blur/compression; only hits >= thr may start a NEW label (see the track merge below).
        double thrKeep = Math.Max(0.3, thr - KeepMargin);
        _hits.Clear();
        MatchBright(thrKeep, BrightThreshold);
        Dedupe();
        long c2 = Stopwatch.GetTimestamp();
        double capMs = (c1 - c0) * 1000.0 / Stopwatch.Frequency, matMs = (c2 - c1) * 1000.0 / Stopwatch.Frequency;
        CaptureMs = CaptureMs == 0 ? capMs : CaptureMs * 0.9 + capMs * 0.1;
        MatchMs = MatchMs == 0 ? matMs : MatchMs * 0.9 + matMs * 0.1;

        lock (_sync)
        {
            MergeHits(now, thr, c0);
            PublishIfChanged(r);
        }
        // The vehicle / sample check (a neural-network pass, 30-100 ms now and then) runs AFTER the labels are published,
        // so it never delays them.
        long h0 = Stopwatch.GetTimestamp();
        CheckHud();
        HudMs = HudMs == 0 ? (Stopwatch.GetTimestamp() - h0) * 1000.0 / Stopwatch.Frequency : HudMs * 0.9 + (Stopwatch.GetTimestamp() - h0) * 1000.0 / Stopwatch.Frequency * 0.1;
    }
    public double HudMs { get; private set; }

    static int Dist2(Drw.Rectangle a, Drw.Rectangle b)
    {
        int dx = (a.X + a.Width / 2) - (b.X + b.Width / 2), dy = (a.Y + a.Height / 2) - (b.Y + b.Height / 2);
        return dx * dx + dy * dy;
    }

    readonly HashSet<Track> _claimed = new();

    /// <summary>Template + one size step either side (scan thread only: FullAt's cache isn't thread-safe).</summary>
    void SetSizes(Track tr, Hit hit)
    {
        tr.Tpl = hit.Tpl; tr.S = hit.S;
        if (hit.Q < 0 || !hit.S.FullRes) { tr.Sizes = new[] { hit.S }; return; }
        var list = new List<STpl>(3);
        foreach (int q in new[] { hit.Q - 1, hit.Q, hit.Q + 1 })
        {
            var st = q == hit.Q ? hit.S : FullAt(hit.Tpl, q);
            if (st != null) list.Add(st);
        }
        tr.Sizes = list.ToArray();
    }

    /// <summary>
    /// Full-scan hits → labels. Pass 1 matches hits to the label already sitting on them; pass 2 lets a hit
    /// that jumped (fast camera move) take over the nearest unclaimed label of the same button instead of
    /// spawning a second "ghost" label while the old one waits out HoldMs.
    /// </summary>
    void MergeHits(long now, double thr, long stamp)
    {
        _claimed.Clear();
        var pending = new List<Hit>();
        foreach (var hit in _kept) // _kept is sorted best score first
        {
            Track best = null; int bestD = int.MaxValue;
            int lim = Math.Max(hit.Rect.Width, hit.Rect.Height) / 2;
            foreach (var c in _tracks)
            {
                if (c.Target != hit.Tpl.Icon.Target || _claimed.Contains(c)) continue;
                int d = Dist2(c.Rect, hit.Rect);
                if (d <= lim * lim * 2 && d < bestD) { best = c; bestD = d; }
            }
            if (best == null) { pending.Add(hit); continue; }
            _claimed.Add(best); best.Last = now; best.FailSince = 0;
            // The follower measures sub-pixel at ~60/s; a full-scan hit (whole pixels, older frame) only takes over
            // when following has stalled.
            if (now - best.Followed > 120) { Place(best, hit.Rect, stamp); SetSizes(best, hit); }
        }
        foreach (var hit in pending)
        {
            Track best = null; int bestD = int.MaxValue;
            int jump = Math.Max(hit.Rect.Width, hit.Rect.Height) * JumpFactor;
            foreach (var c in _tracks)
            {
                if (c.Target != hit.Tpl.Icon.Target || _claimed.Contains(c)) continue;
                int d = Dist2(c.Rect, hit.Rect);
                if (d <= jump * jump && d < bestD) { best = c; bestD = d; }
            }
            if (best != null) { _claimed.Add(best); Place(best, hit.Rect, stamp); SetSizes(best, hit); best.Last = now; best.FailSince = 0; continue; }
            if (hit.Score < thr) continue; // weak hit: may keep an existing label alive, never start one
            var tr = new Track { Target = hit.Tpl.Icon.Target, Last = now };
            Place(tr, hit.Rect, stamp); SetSizes(tr, hit);
            _tracks.Add(tr); _claimed.Add(tr);
        }
        // One label per spot: a different button's label still sitting where this scan found a button is stale
        // (e.g. a frame misread as one button, then followed) - the newest scan verdict wins.
        foreach (var hit in _kept)
            _tracks.RemoveAll(t => t.Target != hit.Tpl.Icon.Target && !_claimed.Contains(t) && Overlaps(t.Rect, hit.Rect));
        Prune(now);
    }

    /// <summary>Centres closer than half the smaller box: the same on-screen icon.</summary>
    static bool Overlaps(Drw.Rectangle a, Drw.Rectangle b)
    {
        double dx = (a.X + a.Width / 2.0) - (b.X + b.Width / 2.0), dy = (a.Y + a.Height / 2.0) - (b.Y + b.Height / 2.0);
        double lim = Math.Min(Math.Max(a.Width, a.Height), Math.Max(b.Width, b.Height)) * 0.6;
        return dx * dx + dy * dy <= lim * lim;
    }

    // ---- Fast tracking: between full scans, re-find each shown icon in a small window around it ----
    // All follow-capture state below is owned by the follow thread only (never touched by the scan thread).
    Drw.Bitmap _trkBmp;
    Drw.Graphics _trkGfx;
    DesktopDup _dup;                 // DXGI desktop duplication of the target's monitor (null = GDI fallback)
    Drw.Rectangle _dupFor;           // monitor bounds _dup was made for
    long _dupRetryAt;                // TickCount64: don't retry a failed DXGI setup before this
    readonly Cv.Mat _trkGray = new(), _trkSmall = new(), _trkRes = new();
    readonly Cv.Mat _trackColor = new();

    const int MaxUnionArea = 640 * 640; // GDI: grab one area covering all labels when they're this close together
    const int DupMinPeriodMs = 3;       // DXGI / window capture: each grab waits for the next frame; never loop faster than this
    long _wcSeen = -1;                  // follow thread: last window-capture frame used
    volatile bool _wcSeenReset;         // a new window capture started: its frame ids start again at 0
    readonly List<(Track Tr, Drw.Rectangle Roi)> _trkRois = new();

    /// <summary>
    /// Follow thread, independent of full scans. With DXGI desktop duplication each step waits for the next
    /// composed desktop frame, so labels are re-found on every new frame of the stream (~0.2 ms to read the
    /// area instead of a 7-13 ms GDI grab). Fallback: GDI grabs ~60x/s paced by a high-resolution timer.
    /// </summary>
    void FollowLoop()
    {
        var sw = Stopwatch.StartNew();
        using var timer = HiResTimer.TryCreate(); // plain waits round up to the 15.6 ms Windows timer tick
        long idleSince = 0;
        while (!_stop)
        {
            Perf.SampleThread("follower");
            long t0 = sw.ElapsedTicks;
            bool active = false;
            try { active = FollowStep(); }
            catch (Exception ex) { PromptLog.Write("Follow step failed", ex); }
            if (active) idleSince = 0;
            else if (idleSince == 0) idleSince = Environment.TickCount64;
            else if (Environment.TickCount64 - idleSince > 3000 && (_dup != null || _trkBmp != null)) FreeFollowCapture();

            double spent = (sw.ElapsedTicks - t0) * 1000.0 / Stopwatch.Frequency;
            int period = !active ? 30 : (_dup != null || WindowCaptureActive) ? DupMinPeriodMs : TrackIntervalMs;
            int ms = (int)Math.Ceiling(period - spent);
            if (ms <= 0) continue;
            if (timer != null) timer.Wait(ms, _stopEvt.WaitHandle); else _stopEvt.Wait(ms);
        }
        FreeFollowCapture();
    }

    void FreeFollowCapture()
    {
        _dup?.Dispose(); _dup = null; _dupFor = Drw.Rectangle.Empty;
        _trkGfx?.Dispose(); _trkGfx = null;
        _trkBmp?.Dispose(); _trkBmp = null;
    }

    /// <summary>
    /// One follow step: plan the search windows (lock held briefly), capture WITHOUT the lock (a capture may wait
    /// for the next desktop frame), then re-find each label's icon (lock held). Returns false when nothing is shown.
    /// </summary>
    bool FollowStep()
    {
        Drw.Rectangle r, union = Drw.Rectangle.Empty;
        double thrKeep;
        lock (_sync)
        {
            if (State != OverlayState.Scanning || _tracks.Count == 0 || _target.IsEmpty) return false;
            r = _target;
            thrKeep = Math.Max(0.3, Math.Clamp(AppSettings.Instance.OverlayMatchScore, 0.3, 0.99) - KeepMargin);
            var bounds = new Drw.Rectangle(0, 0, r.Width, r.Height);
            // Search window per label: its box grown by one icon size on every side.
            _trkRois.Clear();
            foreach (var tr in _tracks)
            {
                if (_trkRois.Count >= MaxTracked) break;
                if (tr.S == null || !tr.S.Alive) continue;
                int pad = Math.Max(tr.Rect.Width, tr.Rect.Height);
                var roi = Drw.Rectangle.Intersect(Drw.Rectangle.Inflate(tr.Rect, pad, pad), bounds);
                if (roi.Width < 8 || roi.Height < 8) continue;
                _trkRois.Add((tr, roi));
                union = union.IsEmpty ? roi : Drw.Rectangle.Union(union, roi);
            }
        }
        if (_trkRois.Count == 0) return true;

        var wc = Volatile.Read(ref _wcap);
        if (wc != null && !wc.Closed && wc.FrameId > 0)
        {
            // Window capture: read the area around all labels as soon as the window has a new frame.
            if (_dup != null) FreeFollowCapture();
            if (_wcSeenReset) { _wcSeenReset = false; _wcSeen = -1; }
            if (!wc.Grab(union, _trkGray, _wcSeen, 25, out long id, out long wstamp, _trackColor)) return true;
            _wcSeen = id;
            if (_trkGray.Width != union.Width || _trkGray.Height != union.Height) return true;
            lock (_sync) FollowAll(r, union, thrKeep, wstamp);
            return true;
        }

        var dup = DupFor(r);
        if (dup != null)
        {
            // One read of the area around all labels, as soon as the desktop shows a new frame.
            var area = new Drw.Rectangle(r.X + union.X - dup.Bounds.X, r.Y + union.Y - dup.Bounds.Y, union.Width, union.Height);
            bool fresh; long stamp;
            try { fresh = dup.Grab(area, _trkGray, 25, out stamp, _trackColor); }
            catch (Exception ex)
            {
                PromptLog.Write("DXGI grab failed; following with GDI grabs", ex);
                FreeFollowCapture(); _dupRetryAt = Environment.TickCount64 + 10000;
                return true;
            }
            if (!fresh) return true; // nothing new on screen: labels stay where they are
            if (_trkGray.Width != union.Width || _trkGray.Height != union.Height) return true; // clipped at the monitor edge
            lock (_sync) FollowAll(r, union, thrKeep, stamp);
            return true;
        }

        if ((long)union.Width * union.Height <= MaxUnionArea)
        {
            long stamp = GrabGray(r, union);
            lock (_sync) FollowAll(r, union, thrKeep, stamp);
        }
        else
        {
            foreach (var (tr, roi) in _trkRois)
            {
                long stamp = GrabGray(r, roi);
                lock (_sync) if (_target == r && _tracks.Contains(tr)) FollowIcon(tr, roi, _trkGray, default, thrKeep, Environment.TickCount64, stamp);
            }
            lock (_sync)
            {
                long now = Environment.TickCount64;
                Prune(now);
                if (_target == r && State == OverlayState.Scanning) PublishIfChanged(r);
            }
        }
        return true;
    }

    /// <summary>Follows every planned label inside one grabbed area (_trkGray = <paramref name="union"/>). Lock held.</summary>
    void FollowAll(Drw.Rectangle r, Drw.Rectangle union, double thrKeep, long stamp)
    {
        if (_target != r || State != OverlayState.Scanning) return; // target changed while capturing: re-plan next step
        long now = Environment.TickCount64;
        long f0 = Stopwatch.GetTimestamp();
        foreach (var (tr, roi) in _trkRois)
        {
            if (!_tracks.Contains(tr)) continue; // dropped by a full scan meanwhile
            using var sub = new Cv.Mat(_trkGray, new Cv.Rect(roi.X - union.X, roi.Y - union.Y, roi.Width, roi.Height));
            FollowIcon(tr, roi, sub, new Cv.Point(roi.X - union.X, roi.Y - union.Y), thrKeep, now, stamp);
        }
        Prune(now);
        PublishIfChanged(r);
        long f1 = Stopwatch.GetTimestamp();
        double fm = (f1 - f0) * 1000.0 / Stopwatch.Frequency, delay = (f1 - stamp) * 1000.0 / Stopwatch.Frequency;
        FollowMs = FollowMs == 0 ? fm : FollowMs * 0.95 + fm * 0.05;
        if (delay >= 0 && delay < 1000) LabelDelayMs = LabelDelayMs == 0 ? delay : LabelDelayMs * 0.95 + delay * 0.05;
        // Lag that comes and goes: write each spike to crash.log (at most one line every 2 s) so it can be read afterwards
        double gap = _lastFollowAt == 0 ? 0 : (f0 - _lastFollowAt) * 1000.0 / Stopwatch.Frequency;
        if (gap > 1000) gap = 0; // came back from an idle stretch (no labels): not a stall
        _lastFollowAt = f1;
        if ((fm > 12 || delay > 60 || gap > 120) && Environment.TickCount64 - _lastSpikeLog > 2000)
        {
            _lastSpikeLog = Environment.TickCount64;
            PromptLog.Write(string.Create(CultureInfo.InvariantCulture,
                $"Lag spike: follow {fm:0.#} ms, frame {delay:0} ms old, {gap:0} ms since the last frame, {_trkRois.Count} labels, {(WindowCaptureActive ? "window capture" : "screen capture")}, drawn {PromptOverlayWindow.ShownAgeMs:0} ms after capture, scan {AvgScanMs:0} ms (capture {CaptureMs:0} · match {MatchMs:0}), GC {GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)}"));
        }
    }
    long _lastFollowAt, _lastSpikeLog, _lastScanSpikeLog;

    /// <summary>DXGI duplication of the monitor holding the whole target (null = use GDI). Follow thread only.</summary>
    DesktopDup DupFor(Drw.Rectangle target)
    {
        var mon = System.Windows.Forms.Screen.FromRectangle(target).Bounds;
        if (!mon.Contains(target)) { if (_dup != null) { _dup.Dispose(); _dup = null; _dupFor = Drw.Rectangle.Empty; } return null; }
        if (_dup != null && _dupFor == mon) return _dup;
        _dup?.Dispose(); _dup = null; _dupFor = Drw.Rectangle.Empty;
        if (Environment.TickCount64 < _dupRetryAt) return null;
        _dup = DesktopDup.TryCreate(mon);
        if (_dup == null)
        {
            _dupRetryAt = Environment.TickCount64 + 10000;
            PromptLog.Write("DXGI desktop duplication unavailable; following with GDI grabs");
            return null;
        }
        _dupFor = mon;
        return _dup;
    }

    /// <summary>GDI screen copy of <paramref name="area"/> (target-relative) into _trkGray (grayscale, full resolution).</summary>
    long GrabGray(Drw.Rectangle target, Drw.Rectangle area)
    {
        if (_trkBmp == null || _trkBmp.Width < area.Width || _trkBmp.Height < area.Height)
        {
            _trkGfx?.Dispose(); _trkBmp?.Dispose();
            _trkBmp = new Drw.Bitmap(Math.Max(area.Width, 128), Math.Max(area.Height, 128), Drw.Imaging.PixelFormat.Format32bppRgb);
            _trkGfx = Drw.Graphics.FromImage(_trkBmp);
        }
        _trkGfx.CopyFromScreen(target.X + area.X, target.Y + area.Y, 0, 0, area.Size, Drw.CopyPixelOperation.SourceCopy);
        long stamp = Stopwatch.GetTimestamp(); // the grab returns once the compositor hands over the frame
        var data = _trkBmp.LockBits(new Drw.Rectangle(0, 0, area.Width, area.Height), Drw.Imaging.ImageLockMode.ReadOnly, Drw.Imaging.PixelFormat.Format32bppRgb);
        try
        {
            using var src = Cv.Mat.FromPixelData(area.Height, area.Width, Cv.MatType.CV_8UC4, data.Scan0, data.Stride);
            Cv.Cv2.CvtColor(src, _trkGray, Cv.ColorConversionCodes.BGRA2GRAY);
            src.CopyTo(_trackColor);
        }
        finally { _trkBmp.UnlockBits(data); }
        return stamp;
    }

    /// <summary>
    /// Re-find one label's icon in its search window: tries its size and one step either side (prompts on world
    /// objects grow/shrink as you move), refines the peak to sub-pixel, and keeps D-pad labels on real D-pads.
    /// </summary>
    void FollowIcon(Track tr, Drw.Rectangle roi, Cv.Mat grayRoi, Cv.Point colorOffset, double thrKeep, long now, long stamp)
    {
        if (tr.Target == PadTarget.DUpDown) thrKeep = Math.Max(thrKeep, ZoomMinScore);
        double bestScore = -1; STpl bestSt = null; double bx = 0, by = 0;
        var sizes = tr.Sizes ?? new[] { tr.S };
        foreach (var st in sizes)
        {
            if (st == null || !st.Alive) continue;
            double k = st.FullRes ? 1.0 : ScanScale;
            var img = grayRoi;
            if (!st.FullRes)
            {
                Cv.Cv2.Resize(grayRoi, _trkSmall, new Cv.Size(), ScanScale, ScanScale, Cv.InterpolationFlags.Area);
                img = _trkSmall;
            }
            if (img.Width < st.Img.Width || img.Height < st.Img.Height) continue;
            double score = BestMatch(img, st, _trkRes, out Cv.Point loc);
            if (score < thrKeep || score <= bestScore) continue;
            if (tr.Tpl?.Red != true && IsRedBadge(_trackColor, new Cv.Rect(
                    colorOffset.X + (int)Math.Round(loc.X / k), colorOffset.Y + (int)Math.Round(loc.Y / k),
                    (int)Math.Round(st.Img.Width / k), (int)Math.Round(st.Img.Height / k)))) continue;
            if (st.FullRes && tr.Tpl != null && IsDpad(tr.Tpl) && LevelDiff(img, loc.X, loc.Y, st, 0) > DpadLevelGate) continue;
            var (sx, sy) = SubPixel(_trkRes, loc);
            bestScore = score; bestSt = st;
            // icon centre in target-relative px
            bx = roi.X + (loc.X + sx + st.Img.Width / 2.0) / k;
            by = roi.Y + (loc.Y + sy + st.Img.Height / 2.0) / k;
        }
        if (tr.Tpl != null && IsRDisc(tr.Tpl)) thrKeep = Math.Max(thrKeep, RDiscKeep);
        if (bestSt == null || bestScore < thrKeep) { if (tr.FailSince == 0) { tr.FailSince = now; KickScan(); } return; } // not found: see Prune
        double kk = bestSt.FullRes ? 1.0 : ScanScale;
        int w = (int)Math.Round(bestSt.Img.Width / kk), h = (int)Math.Round(bestSt.Img.Height / kk);
        tr.S = bestSt;
        tr.Cx = bx; tr.Cy = by; tr.Stamp = stamp;
        tr.Rect = new Drw.Rectangle((int)Math.Round(bx - w / 2.0), (int)Math.Round(by - h / 2.0), w, h);
        tr.Last = now; tr.Followed = now; tr.FailSince = 0;
    }

    /// <summary>
    /// Drops labels whose button is gone: not confirmed for HoldMs, or missed by the follower on every frame for
    /// LostMs with no full scan seeing it there meanwhile. (Label traces: when a prompt jumps to another object the
    /// old label used to sit on the empty spot for the whole HoldMs while the follower scored 0.24-0.47 there - a
    /// real button scores 0.83-0.93.)
    /// </summary>
    void Prune(long now) =>
        _tracks.RemoveAll(t => now - t.Last > HoldMs || (t.FailSince != 0 && now - t.FailSince > LostMs));
    const int LostMs = 150;

    /// <summary>Sub-pixel offset of a correlation peak (parabola through the neighbours), each in [-0.5, 0.5].</summary>
    static (double dx, double dy) SubPixel(Cv.Mat res, Cv.Point p)
    {
        static double Fit(double l, double c, double r)
        {
            double den = l - 2 * c + r;
            return den < -1e-6 ? Math.Clamp((l - r) / (2 * den), -0.5, 0.5) : 0;
        }
        double dx = 0, dy = 0;
        if (p.X > 0 && p.X < res.Width - 1)
            dx = Fit(res.At<float>(p.Y, p.X - 1), res.At<float>(p.Y, p.X), res.At<float>(p.Y, p.X + 1));
        if (p.Y > 0 && p.Y < res.Height - 1)
            dy = Fit(res.At<float>(p.Y - 1, p.X), res.At<float>(p.Y, p.X), res.At<float>(p.Y + 1, p.X));
        return (dx, dy);
    }

    void PublishIfChanged(Drw.Rectangle r)
    {
        // Publish only when the visible set changed.
        var scen = _engine.CurrentScenario ?? "";
        var hc = new HashCode();
        hc.Add(r);
        hc.Add(scen, StringComparer.OrdinalIgnoreCase);
        var shown = _tracks;
        foreach (var t in shown.OrderBy(x => x.Target).ThenBy(x => x.Rect.X).ThenBy(x => x.Rect.Y))
        {
            hc.Add(t.Target); hc.Add(t.Rect.Width); hc.Add(t.Rect.Height);
            hc.Add((int)Math.Round(t.Cx * 4)); hc.Add((int)Math.Round(t.Cy * 4)); // quarter-pixel moves publish
        }
        int sig = hc.ToHashCode();
        if (shown.Count == 0)
        {
            if (_published) { _published = false; _lastSig = 0; _publish(new PromptSnapshot(r, Array.Empty<PromptHit>(), scen)); }
            return;
        }
        if (_published && sig == _lastSig) return;
        _published = true; _lastSig = sig;
        _publish(new PromptSnapshot(r, shown.Select(t => new PromptHit(t.Target, t.Rect, t.Cx, t.Cy, t.Stamp)).ToArray(), scen));
    }

    /// <summary>Fast path: icons are bright glyphs, so only match templates around bright blobs of roughly icon size.</summary>
    readonly List<(Tpl T, int Q, double S)> _rough = new();
    readonly Dictionary<PadTarget, (double S, Drw.Rectangle R, Tpl T, int Q)> _per = new();

    /// <summary>
    /// Fast path. 1) bright blobs at scan scale; 2) per blob, every template whose bright-blob shape fits gets a
    /// rough masked match at scan scale (one size); 3) the 2 best get a full-resolution masked match at 3 sizes;
    /// 4) the best button wins if it scores &gt;= thr and beats the best *different* button by WinMargin.
    /// Tested offline on the game's controls screen at 70% / 130% and pasted over noise: 13-14 of 16 icons found,
    /// none misidentified.
    /// </summary>
    void MatchBright(double thr, double bright)
    {
        if (bright != _blobThr) ComputeBlobs(bright);
        Cv.Cv2.Threshold(_small, _bin, bright, 255, Cv.ThresholdTypes.Binary);
        // Third candidate source (taken before any dilation): solid bright shapes of the raw mask. An icon on a bright
        // surface (e.g. the ATM's Y next to the screen glow) is separated from it only by its thin dark outline,
        // which the joining dilation bridges. Only mostly-filled shapes (icon discs, not text strokes), and never
        // used for D-pads (whose bright part is a small arm that already has strict checks).
        Cv.Cv2.FindContours(_bin, out Cv.Point[][] contoursRaw, out Cv.HierarchyIndex[] _, Cv.RetrievalModes.External, Cv.ContourApproximationModes.ApproxSimple);
        // Second candidate source: the same mask with 1-2 px lines removed. Menus attach thin white connector
        // lines to icons (e.g. the shop list's A), which merge into one tall blob that fails the shape check.
        // Removing lines everywhere would break icons with thin white parts (LB/RB/View...), so use both.
        Cv.Cv2.MorphologyEx(_bin, _binOpen, Cv.MorphTypes.Open, _kernel3);
        Cv.Cv2.Dilate(_binOpen, _binOpen, _kernel);
        Cv.Cv2.Dilate(_bin, _bin, _kernel); // join glyph strokes / letter-split shapes into one blob
        Cv.Cv2.FindContours(_bin, out Cv.Point[][] contours, out Cv.HierarchyIndex[] _, Cv.RetrievalModes.External, Cv.ContourApproximationModes.ApproxSimple);
        Cv.Cv2.FindContours(_binOpen, out Cv.Point[][] contoursOpen, out Cv.HierarchyIndex[] _, Cv.RetrievalModes.External, Cv.ContourApproximationModes.ApproxSimple);
        _boxes.Clear();
        foreach (var c in contours) _boxes.Add(Cv.Cv2.BoundingRect(c));
        int plain = _boxes.Count;
        foreach (var c in contoursOpen)
        {
            var bo = Cv.Cv2.BoundingRect(c);
            bool dup = false;
            for (int i = 0; i < plain && !dup; i++)
            {
                var b0 = _boxes[i];
                dup = Math.Abs(b0.X - bo.X) <= 1 && Math.Abs(b0.Y - bo.Y) <= 1 && Math.Abs(b0.Width - bo.Width) <= 1 && Math.Abs(b0.Height - bo.Height) <= 1;
            }
            if (!dup) _boxes.Add(bo);
        }
        int nonRaw = _boxes.Count;
        foreach (var c in contoursRaw)
        {
            var b = Cv.Cv2.BoundingRect(c);
            if (b.Width < 4 || b.Height < 4 || Cv.Cv2.ContourArea(c) < RawFillMin * b.Width * b.Height) continue;
            var br = new Cv.Rect(b.X - 2, b.Y - 2, b.Width + 4, b.Height + 4); // look like a 5x5-dilated box
            bool dup = false;
            for (int i = 0; i < _boxes.Count && !dup; i++)
            {
                var b0 = _boxes[i];
                dup = Math.Abs(b0.X - br.X) <= 1 && Math.Abs(b0.Y - br.Y) <= 1 && Math.Abs(b0.Width - br.Width) <= 1 && Math.Abs(b0.Height - br.Height) <= 1;
            }
            if (!dup) _boxes.Add(br);
        }

        _cands.Clear();
        for (int bi = 0; bi < _boxes.Count; bi++)
        {
            var box = _boxes[bi];
            bool rawOnly = bi >= nonRaw;
            if (box.Width < 5 || box.Height < 5) continue;
            double best = double.MaxValue;
            foreach (var t in _tpls)
                if ((!rawOnly || !IsDpad(t)) && BlobScale(t, box, out double sc)) best = Math.Min(best, Math.Abs(Math.Log(sc)));
            if (best < double.MaxValue) _cands.Add((box, best, rawOnly ? CandidateSource.Raw : CandidateSource.Dilated));
        }
        var zoom = _tpls.FirstOrDefault(t => t.Icon.Target == PadTarget.DUpDown);
        if (zoom != null)
        {
            // At smaller stream sizes the 5x5 dilation merges the two bright arms. Anchor
            // the combined template on one of the original contours in that case.
            foreach (var contour in contoursRaw)
            {
                var arm = Cv.Cv2.BoundingRect(contour);
                if (arm.Width < 3 || arm.Height < 3) continue;
                var box = new Cv.Rect(arm.X - 2, arm.Y - 2, arm.Width + 4, arm.Height + 4);
                if (BlobScale(zoom, box, out double scale) && HasOtherZoomArm(arm, bright))
                    _cands.Add((box, Math.Abs(Math.Log(scale)), CandidateSource.ZoomArm));
            }
        }
        if (_cands.Count > MaxCandidates)
        {
            if (!_loggedCandCap) { _loggedCandCap = true; PromptLog.Write($"{_cands.Count} bright candidates; keeping the {MaxCandidates} most icon-like (raise the brightness threshold if this repeats)."); }
            _cands.Sort((x, y) => x.Dist.CompareTo(y.Dist));
            _cands.RemoveRange(MaxCandidates, _cands.Count - MaxCandidates);
        }

        var cands = _cands.ToArray();
        if (cands.Length < 8)
        {
            var one = new MatchBuf();
            foreach (var (box, _, source) in cands) MatchOne(box, source, thr, one);
            one.Res.Dispose();
        }
        else
            // each candidate is independent: spread them over a few threads (scan time was 150-270 ms in busy scenes)
            System.Threading.Tasks.Parallel.ForEach(cands,
                new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount - 2, 2, 8) },
                () => new MatchBuf(), (c, _, buf) => { MatchOne(c.Box, c.Source, thr, buf); return buf; }, b => b.Res.Dispose());
    }

    bool HasOtherZoomArm(Cv.Rect arm, double bright)
    {
        int x = arm.X + arm.Width / 2, y = arm.Y + arm.Height / 2;
        int distance = arm.Width + arm.Height;
        for (int d = Math.Max(3, distance - 2); d <= distance + arm.Width; d++)
            if ((y - d >= 0 && _small.At<byte>(y - d, x) > bright) ||
                (y + d < _small.Height && _small.At<byte>(y + d, x) > bright)) return true;
        return false;
    }

    sealed class MatchBuf
    {
        public readonly Cv.Mat Res = new();
        public readonly List<(Tpl T, int Q, double S)> Rough = new();
        public readonly Dictionary<PadTarget, (double S, Drw.Rectangle R, Tpl T, int Q)> Per = new();
    }

    void MatchOne(Cv.Rect box, CandidateSource source, double thr, MatchBuf buf)
    {
        var res = buf.Res; var rough = buf.Rough; var per = buf.Per;
        // Stage 1: rough ranking at scan scale.
        rough.Clear();
        foreach (var t in _tpls)
        {
            if (source == CandidateSource.Raw && IsDpad(t) ||
                source == CandidateSource.ZoomArm && t.Icon.Target != PadTarget.DUpDown) continue;
            if (!BlobScale(t, box, out double sc)) continue;
            int q = (int)Math.Round(sc * ScaleSteps);
            var st = ScaledAt(t, q);
            if (st == null) continue;
            double sq = (double)q / ScaleSteps;
            int ex = box.X - (int)Math.Round(t.Blob.X * sq), ey = box.Y - (int)Math.Round(t.Blob.Y * sq);
            // D-pad icons are one small white arm on a plain grey cross: almost any small bright square in the
            // game has that shape and correlates well. Their absolute grey/white levels must match too.
            if (source != CandidateSource.ZoomArm && IsDpad(t) && LevelDiff(_small, ex, ey, st, 1) > DpadLevelGateRough) continue;
            var roiR = Clamp(new Cv.Rect(ex - 2, ey - 2, st.Img.Width + 4, st.Img.Height + 4), _small);
            if (roiR.Width < st.Img.Width || roiR.Height < st.Img.Height) continue;
            using var roi = new Cv.Mat(_small, roiR);
            rough.Add((t, q, BestMatch(roi, st, res, out _)));
        }
        if (rough.Count == 0) return;
        rough.Sort((x, y) => y.S.CompareTo(x.S));

        // Stage 2: full resolution, 3 sizes, best 2 templates (+ the 3rd when its rough score is a near-tie with
        // the 2nd: look-alike R / letter discs can otherwise push the right button out of the top 2).
        per.Clear();
        int nFine = Math.Min(rough.Count, rough.Count > 2 && rough[2].S >= rough[1].S - 0.03 ? 3 : 2);
        for (int i = 0; i < nFine; i++)
        {
            var (t, q0, _) = rough[i];
            int sizeMargin = source == CandidateSource.ZoomArm ? 2 : 1;
            for (int q = q0 - sizeMargin; q <= q0 + sizeMargin; q++)
            {
                var st = FullAt(t, q);
                if (st == null) continue;
                double sq = (double)q / ScaleSteps;
                int ex = (int)Math.Round((box.X - t.Blob.X * sq) / ScanScale), ey = (int)Math.Round((box.Y - t.Blob.Y * sq) / ScanScale);
                int px = Math.Max(3, (int)Math.Round(st.Img.Width * 0.3)), py = Math.Max(3, (int)Math.Round(st.Img.Height * 0.3));
                var roiR = Clamp(new Cv.Rect(ex - px, ey - py, st.Img.Width + 2 * px, st.Img.Height + 2 * py), _gray);
                if (roiR.Width < st.Img.Width || roiR.Height < st.Img.Height) continue;
                using var roi = new Cv.Mat(_gray, roiR);
                double v = BestMatch(roi, st, res, out Cv.Point l);
                var patch = new Cv.Rect(roiR.X + l.X, roiR.Y + l.Y, st.Img.Width, st.Img.Height);
                if (v >= thr && !t.Red && IsRedBadge(_scanColor, patch)) continue;
                if (IsDpad(t) && LevelDiff(_gray, roiR.X + l.X, roiR.Y + l.Y, st, 0) > DpadLevelGate) v = 0;
                var target = t.Icon.Target;
                if (target == PadTarget.DUpDown && v < ZoomMinScore) continue;
                if (!per.TryGetValue(target, out var cur) || v > cur.S)
                    per[target] = (v, new Drw.Rectangle(roiR.X + l.X, roiR.Y + l.Y, st.Img.Width, st.Img.Height), t, q);
            }
        }
        if (per.Count == 0) return;
        var top = per.OrderByDescending(kv => kv.Value.S).First();
        double second = per.Where(kv => kv.Key != top.Key).Select(kv => kv.Value.S).DefaultIfEmpty(0).Max();
        double need = IsDpad(top.Value.T) ? Math.Max(thr, DpadMinScore) : IsRDisc(top.Value.T) ? Math.Max(thr, RDiscMinScore) : thr;
        if (!(top.Value.S >= need) || top.Value.S - second < WinMargin) return;
        if (IsRDisc(top.Value.T))
        {
            // must clearly beat every letter disc (B scores 0.72-0.75 against the plain R disc)
            double other = per.Where(kv => !IsRDiscTarget(kv.Key)).Select(kv => kv.Value.S).DefaultIfEmpty(0).Max();
            if (top.Value.S - other < RDiscMargin) return;
        }
        // Tracking follows the icon at full resolution with the exact template size that won.
        var trackTpl = FullAt(top.Value.T, top.Value.Q);
        if (trackTpl == null) return;
        lock (_hits) _hits.Add(new Hit(top.Value.T, top.Value.R, top.Value.S, trackTpl, top.Value.Q));
    }

    const double WinMargin = 0.05; // the winning button must beat the best different button by this much

    // Compare the centre of the match. A coloured badge beside a white button should
    // not count against the button, and a white prompt can sit over a red background.
    internal static unsafe bool IsRedBadge(Cv.Mat color, Cv.Rect box, bool ignoreTransparent = false)
    {
        int channels = color.Channels();
        if (channels is not (3 or 4)) return false;
        int insetX = box.Width / 5, insetY = box.Height / 5;
        int left = Math.Max(0, box.X + insetX), right = Math.Min(color.Width, box.Right - insetX);
        int top = Math.Max(0, box.Y + insetY), bottom = Math.Min(color.Height, box.Bottom - insetY);
        int pixels = 0, red = 0, light = 0;
        for (int y = top; y < bottom; y++)
        {
            byte* row = (byte*)color.Ptr(y);
            for (int x = left; x < right; x++)
            {
                byte* pixel = row + x * channels;
                if (ignoreTransparent && channels == 4 && pixel[3] < 128) continue;
                int b = pixel[0], g = pixel[1], r = pixel[2];
                pixels++;
                if (r >= 105 && r - g >= 45 && r - b >= 35) red++;
                if (r >= 150 && g >= 150 && b >= 150) light++;
            }
        }
        return pixels > 0 && red >= pixels * 0.35 && red > light;
    }
    const double RawFillMin = 0.58; // raw-mask candidates must fill this much of their box (discs yes, text strokes no; R discs with arrows ~0.6)
    // D-pad icons carry little detail (one white arm on a plain grey cross), so they get extra checks.
    // Tuned on a live 1080p capture of the stream (real D-pads differ from the template by 11-22 levels after
    // compression) and a prompt-free cluttered scene (stays at 0 false D-pads).
    const double DpadLevelGateRough = 45, DpadLevelGate = 30, DpadMinScore = 0.80;
    const double ZoomMinScore = 0.88;

    static bool IsDpad(Tpl t) => t.Icon.Target is PadTarget.DUp or PadTarget.DDown or PadTarget.DLeft or PadTarget.DRight or PadTarget.DUpDown;

    // "R" disc prompts (hotwire: right stick down, key cloner: rotate) are a letter in a white disc, like B / A / X / Y.
    // Measured: the plain R disc scores 0.67-0.75 on real B / A / X icons, the real icons score 0.9+.
    const double RDiscMinScore = 0.82, RDiscMargin = 0.10, RDiscKeep = 0.88; // keep: B under heavy compression still reaches 0.83, real R discs 0.95+
    static bool IsRDiscTarget(PadTarget t) => t is PadTarget.RStickDown or PadTarget.RStickRotate or PadTarget.RStickUpDown;
    static bool IsRDisc(Tpl t) => IsRDiscTarget(t.Icon.Target);

    /// <summary>
    /// Mean |frame - template| over the icon's pixels (mask) with the template's top-left at (x, y); with
    /// <paramref name="slack"/> &gt; 0 the best of the (2*slack+1)^2 nearby positions. Large when absolute
    /// brightness levels disagree even though the light/dark pattern correlates.
    /// </summary>
    static double LevelDiff(Cv.Mat img, int x, int y, STpl st, int slack)
    {
        double best = double.MaxValue;
        using var dif = new Cv.Mat();
        for (int oy = -slack; oy <= slack; oy++)
            for (int ox = -slack; ox <= slack; ox++)
            {
                var r = new Cv.Rect(x + ox, y + oy, st.Img.Width, st.Img.Height);
                if (r.X < 0 || r.Y < 0 || r.X + r.Width > img.Width || r.Y + r.Height > img.Height) continue;
                using var patch = new Cv.Mat(img, r);
                Cv.Cv2.Absdiff(patch, st.Img, dif);
                double m = st.Mask != null ? Cv.Cv2.Mean(dif, st.Mask).Val0 : Cv.Cv2.Mean(dif).Val0;
                if (m < best) best = m;
            }
        return best;
    }

    static Cv.Rect Clamp(Cv.Rect r, Cv.Mat m)
    {
        int x0 = Math.Max(0, r.X), y0 = Math.Max(0, r.Y);
        int x1 = Math.Min(m.Width, r.X + r.Width), y1 = Math.Min(m.Height, r.Y + r.Height);
        return new Cv.Rect(x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
    }

    /// <summary>Template (and mask) at full resolution x q/ScaleSteps, cached. Null when too small.</summary>
    STpl FullAt(Tpl t, int q)
    {
        lock (t.FullByScale) { return FullAtLocked(t, q); }
    }
    STpl FullAtLocked(Tpl t, int q)
    {
        if (t.FullByScale.TryGetValue(q, out var st)) return st;
        double sc = (double)q / ScaleSteps;
        int w = (int)Math.Round(t.Full.Width * sc), h = (int)Math.Round(t.Full.Height * sc);
        if (w < 8 || h < 8) { t.FullByScale[q] = null; return null; }
        var m = new Cv.Mat();
        Cv.Cv2.Resize(t.Full, m, new Cv.Size(w, h), 0, 0, sc < 1 ? Cv.InterpolationFlags.Area : Cv.InterpolationFlags.Linear);
        st = new STpl { Img = m, Mask = t.Mask == null ? null : ResizeMask(t.Mask, w, h), FullRes = true };
        t.FullByScale[q] = st;
        return st;
    }

    const int ScaleSteps = 20;          // sizes are quantized to 5% steps (one cached template per step)
    const double MinScale = 0.3, MaxScale = 3.0, MaxAspectDiff = 1.2; // 1.2 tested best: fewer wrong candidates, faster
    double _blobThr = -1;

    /// <summary>Normalized match (masked when the icon has transparency). Returns the best score and its location.</summary>
    static double BestMatch(Cv.Mat img, STpl st, Cv.Mat res, out Cv.Point loc)
    {
        if (st.Mask != null) MaskedMatch(img, st.Img, st.Mask, res);
        else Cv.Cv2.MatchTemplate(img, st.Img, res, Cv.TemplateMatchModes.CCoeffNormed);
        if (st.Mask != null) SanitizeScores(res);
        Cv.Cv2.MinMaxLoc(res, out _, out double max, out _, out loc);
        return max;
    }

    /// <summary>Masked correlation can produce NaN/inf on perfectly flat patches; treat those as "no match".</summary>
    internal static void MaskedMatchPublic(Cv.Mat img, Cv.Mat tpl, Cv.Mat mask, Cv.Mat res) => MaskedMatch(img, tpl, mask, res);
    internal static void SanitizePublic(Cv.Mat res) => SanitizeScores(res);

    static void SanitizeScores(Cv.Mat res)
    {
        Cv.Cv2.PatchNaNs(res, 0);
        Cv.Cv2.Threshold(res, res, 1.0, 0, Cv.ThresholdTypes.TozeroInv); // > 1 (inf) -> 0
    }

    /// <summary>
    /// Masked CCoeffNormed match. Works around an OpenCV 4.10 bug: when the result is exactly 1 column x 4 rows
    /// (search area as wide as the template and 3 px taller) OpenCV mistakes a 4-value column for a Scalar and throws
    /// "input arrays ... have different types" (offline: 2143 of 136080 calls, every one of them this shape; it was
    /// the rare "Scan failed" in crash.log). That shape is matched as two overlapping 1x3 halves instead.
    /// </summary>
    static void MaskedMatch(Cv.Mat img, Cv.Mat tpl, Cv.Mat mask, Cv.Mat res)
    {
        if (img.Width - tpl.Width + 1 == 1 && img.Height - tpl.Height + 1 == 4)
        {
            using var top = new Cv.Mat(img, new Cv.Rect(0, 0, img.Width, img.Height - 1));
            using var bottom = new Cv.Mat(img, new Cv.Rect(0, 1, img.Width, img.Height - 1));
            using var rTop = new Cv.Mat();
            using var rBottom = new Cv.Mat();
            Cv.Cv2.MatchTemplate(top, tpl, rTop, Cv.TemplateMatchModes.CCoeffNormed, mask);       // positions 0..2
            Cv.Cv2.MatchTemplate(bottom, tpl, rBottom, Cv.TemplateMatchModes.CCoeffNormed, mask); // positions 1..3
            res.Create(4, 1, Cv.MatType.CV_32FC1);
            for (int y = 0; y < 3; y++) res.Set(y, 0, rTop.At<float>(y, 0));
            res.Set(3, 0, rBottom.At<float>(2, 0));
            return;
        }
        Cv.Cv2.MatchTemplate(img, tpl, res, Cv.TemplateMatchModes.CCoeffNormed, mask);
    }

    static Cv.Mat ResizeMask(Cv.Mat mask, int w, int h)
    {
        var m = new Cv.Mat();
        Cv.Cv2.Resize(mask, m, new Cv.Size(w, h), 0, 0, Cv.InterpolationFlags.Nearest);
        return m;
    }

    /// <summary>Scale at which template <paramref name="t"/>'s bright blob would look like <paramref name="box"/>; false if the shapes disagree.</summary>
    static bool BlobScale(Tpl t, Cv.Rect box, out double scale)
    {
        scale = 0;
        if (t.Blob.Width < 5 || t.Blob.Height < 5) return false;
        // Both boxes were dilated by the same 5x5 kernel (+4 px); compare the undilated sizes.
        double sx = (box.Width - 4.0) / (t.Blob.Width - 4.0), sy = (box.Height - 4.0) / (t.Blob.Height - 4.0);
        if (sx <= 0 || sy <= 0) return false;
        if (IsDpad(t))
        {
            // A D-pad's bright part is one small arm (~7x9 px at 1080p, half res): one pixel of stream blur on a
            // side swings its aspect ratio a lot. Only reject if the shapes disagree beyond +-1 px per side.
            double sxLo = (box.Width - 5.0) / (t.Blob.Width - 4.0), sxHi = (box.Width - 3.0) / (t.Blob.Width - 4.0);
            double syLo = (box.Height - 5.0) / (t.Blob.Height - 4.0), syHi = (box.Height - 3.0) / (t.Blob.Height - 4.0);
            double gap = sxLo > syHi ? sxLo / Math.Max(1e-6, syHi) : syLo > sxHi ? syLo / Math.Max(1e-6, sxHi) : 1.0;
            if (gap > MaxAspectDiff) return false;
        }
        else if (Math.Max(sx, sy) / Math.Min(sx, sy) > MaxAspectDiff) return false;
        scale = Math.Sqrt(sx * sy);
        return scale >= MinScale && scale <= MaxScale;
    }

    /// <summary>Template (and mask) resized to scan scale x q/ScaleSteps, cached. Null when too small to match reliably.</summary>
    STpl ScaledAt(Tpl t, int q)
    {
        lock (t.ByScale) { return ScaledAtLocked(t, q); }
    }
    STpl ScaledAtLocked(Tpl t, int q)
    {
        if (t.ByScale.TryGetValue(q, out var st)) return st;
        double sc = ScanScale * q / ScaleSteps;
        int w = (int)Math.Round(t.Full.Width * sc), h = (int)Math.Round(t.Full.Height * sc);
        if (w < 6 || h < 6) { t.ByScale[q] = null; return null; }
        var m = new Cv.Mat();
        Cv.Cv2.Resize(t.Full, m, new Cv.Size(w, h), 0, 0, sc < 1 ? Cv.InterpolationFlags.Area : Cv.InterpolationFlags.Linear);
        st = new STpl { Img = m, Mask = t.Mask == null ? null : ResizeMask(t.Mask, w, h) };
        t.ByScale[q] = st;
        return st;
    }

    /// <summary>Measures each template's largest bright blob at scan scale, processed exactly like a frame.</summary>
    void ComputeBlobs(double bright)
    {
        _blobThr = bright;
        foreach (var t in _tpls)
        {
            t.Blob = default;
            const int pad = 6; // full-res pixels; keeps the 5x5 dilation from being clipped at the template edge
            using var fullP = new Cv.Mat();
            Cv.Cv2.CopyMakeBorder(t.Full, fullP, pad, pad, pad, pad, Cv.BorderTypes.Constant, Cv.Scalar.All(0));
            using var small = new Cv.Mat();
            using var bin = new Cv.Mat();
            Cv.Cv2.Resize(fullP, small, new Cv.Size(), ScanScale, ScanScale, Cv.InterpolationFlags.Area);
            Cv.Cv2.Threshold(small, bin, bright, 255, Cv.ThresholdTypes.Binary);
            if (t.Mask != null)
            {
                using var maskP = new Cv.Mat();
                Cv.Cv2.CopyMakeBorder(t.Mask, maskP, pad, pad, pad, pad, Cv.BorderTypes.Constant, Cv.Scalar.All(0));
                using var ms = ResizeMask(maskP, small.Width, small.Height);
                Cv.Cv2.BitwiseAnd(bin, ms, bin); // transparent pixels never count as bright
            }
            Cv.Cv2.Dilate(bin, bin, _kernel);
            Cv.Cv2.FindContours(bin, out Cv.Point[][] cs, out Cv.HierarchyIndex[] _, Cv.RetrievalModes.External, Cv.ContourApproximationModes.ApproxSimple);
            double bestArea = 0;
            foreach (var c in cs)
            {
                var r = Cv.Cv2.BoundingRect(c);
                if (r.Width * r.Height > bestArea) { bestArea = r.Width * r.Height; t.Blob = r; }
            }
            t.Blob.X -= (int)(pad * ScanScale); t.Blob.Y -= (int)(pad * ScanScale); // back to unpadded template coords
            if (bestArea == 0) PromptLog.Write($"Icon {t.Icon.File} has no part brighter than {bright:0}; it can only be found in thorough mode.");
        }
    }


    /// <summary>Best score wins: drops hits overlapping a better one (same template: any overlap; otherwise IoU &gt; 0.3).</summary>
    void Dedupe()
    {
        _kept.Clear();
        _hits.Sort((a, b) => b.Score.CompareTo(a.Score));
        foreach (var h in _hits)
        {
            bool drop = false;
            foreach (var k in _kept)
            {
                var inter = Drw.Rectangle.Intersect(k.Rect, h.Rect);
                if (inter.IsEmpty) continue;
                double ia = (double)inter.Width * inter.Height;
                double iou = ia / ((double)k.Rect.Width * k.Rect.Height + (double)h.Rect.Width * h.Rect.Height - ia);
                if (ReferenceEquals(k.Tpl, h.Tpl) || iou > 0.3) { drop = true; break; }
            }
            if (!drop) _kept.Add(h);
        }
    }

    public void Dispose()
    {
        _stop = true;
        _stopEvt.Set();
        try { _thread.Join(1500); } catch { }
        try { _followThread?.Join(1000); } catch { }
        try { _wcap?.Dispose(); } catch { }
        _wcap = null;
        DisposeBuffers();
        DisposeTemplates(scaledOnly: false);
        _gray.Dispose(); _scanColor.Dispose(); _trackColor.Dispose(); _small.Dispose(); _bin.Dispose(); _res.Dispose(); _kernel.Dispose(); _kernel3.Dispose(); _binOpen.Dispose();
    }
}

// ------------------------------------------------------------------------------------------
// Click-through overlay window
// ------------------------------------------------------------------------------------------
public sealed class PromptOverlayWindow : Window
{
    readonly Engine _engine;
    readonly Func<Profile> _profile;
    readonly Canvas _canvas = new() { IsHitTestVisible = false };
    PromptSnapshot _pending;
    int _posted;
    string _lastSig, _layoutSig;

    // ---- Smooth motion: badges glide toward the latest tracked position at display refresh rate ----
    /// <summary>
    /// One label's motion, in label-CENTRE coordinates (DIP). X/Y + U/W: where the label is drawn and how fast it moves;
    /// TX/TY: last measured icon centre (capture time StampMs); PX/PY: the measurement before it; VX/VY: the icon's
    /// estimated velocity (DIP per ms). HDip: label height it was built with (kept within 10% to avoid rebuild pops).
    /// </summary>
    sealed class Motion
    {
        public PadTarget Target;
        public double X, Y, U, W, TX, TY, PX, PY, VX, VY, StampMs, PStampMs, HDip;
        public bool HasPrev;
        public double SeenStamp;
    }
    readonly List<Motion> _motion = new();

    static double NowMs() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency; // same clock as capture stamps
    double _lastFrameMs;
    bool _animating;
    // Label motion = critically damped spring toward the icon position extrapolated to "now" (with the icon's velocity
    // fed forward), so the label's speed changes smoothly instead of jumping at every new stream frame.
    // Simulated (60 fps stream, 144 Hz display, 0.35 px detection noise, pans / sways / stop-go / walking) against the
    // previous first-order glide: ~30% less frame-to-frame shake and ~20% less error vs the icon on screen.
    static double SpringOmega => Math.Clamp(AppSettings.Instance.LabelStiffness, 3, 60) / 100.0;  // 1/ms; higher = stiffer (tracks closer, shakes more)
    static double LeadMs => Math.Clamp(AppSettings.Instance.LabelLeadMs, 0, 150);                    // extrapolate along the measured velocity up to this long (hides tracking lag)
    /// <summary>Average age of the picture a label was measured on when it is first drawn (capture -> screen), ms.</summary>
    public static double ShownAgeMs;
    const double BrakePx = 2, BrakeFactor = 0.3; // icon fell this far short of the prediction: it's stopping -> cut velocity
    const double SnapDip = 160;       // jumps larger than this snap instead of gliding
    Drw.Rectangle _placedRect;
    // The window only covers a box around the labels (target-relative px), not the whole game: a WPF window with
    // AllowsTransparency is drawn on the CPU and the whole bitmap is handed to Windows on every label move, so a
    // full-screen one (8 MB per frame at 1080p) could not keep up at 60+ fps and labels stuttered / trailed.
    // The canvas keeps target-DIP coordinates; _shift moves it so the window's box shows the right part.
    Drw.Rectangle _viewPx;
    Rect _viewDip = Rect.Empty;
    double _k = 1;
    readonly TranslateTransform _shift = new();
    const double ViewMarginDip = 160, ViewKeepDip = 24;

    static readonly Brush BadgeBg = Frozen(new SolidColorBrush(Color.FromArgb(0xE0, 0x1E, 0x0E, 0x26)));
    static readonly Brush BadgeBorder = Frozen(new SolidColorBrush(Color.FromRgb(0xF6, 0x87, 0xB3)));
    static readonly Brush Amber = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xC8, 0x57)));
    static Brush Frozen(Brush b) { b.Freeze(); return b; }

    public PromptOverlayWindow(Engine engine, Func<Profile> profile)
    {
        _engine = engine; _profile = profile;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -32000; Top = -32000; Width = 10; Height = 10;
        _canvas.RenderTransform = _shift;
        Content = _canvas;
        Closed += (_, _) => StopAnimating();
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            long ex = OvNative.GetWindowLongPtr(h, OvNative.GWL_EXSTYLE).ToInt64();
            ex |= OvNative.WS_EX_TRANSPARENT | OvNative.WS_EX_LAYERED | OvNative.WS_EX_TOOLWINDOW | OvNative.WS_EX_NOACTIVATE;
            OvNative.SetWindowLongPtr(h, OvNative.GWL_EXSTYLE, new IntPtr(ex));
            // Keep our own badges out of the detector's screen captures. Otherwise a badge covers the icon,
            // the next scan misses it, the badge is removed, the icon reappears... = flicker loop.
            if (!OvNative.SetWindowDisplayAffinity(h, OvNative.WDA_EXCLUDEFROMCAPTURE))
                PromptLog.Write("SetWindowDisplayAffinity(EXCLUDEFROMCAPTURE) failed; overlay may be captured by the detector", null);
            _captureVisible = false;
        };
    }

    bool _captureVisible;

    /// <summary>
    /// Show the overlay to screen captures (Discord / OBS screen share, recordings) or hide it from them. Only safe
    /// while the detector reads the game window's own content: a screen grab would see our labels covering icons.
    /// </summary>
    public void SetCaptureVisible(bool visible)
    {
        if (visible == _captureVisible) return;
        var h = new WindowInteropHelper(this).Handle;
        if (h == IntPtr.Zero) return;
        if (OvNative.SetWindowDisplayAffinity(h, visible ? OvNative.WDA_NONE : OvNative.WDA_EXCLUDEFROMCAPTURE)) _captureVisible = visible;
    }

    /// <summary>Thread-safe; coalesces so at most one dispatcher call is pending.</summary>
    public void Post(PromptSnapshot s)
    {
        Interlocked.Exchange(ref _pending, s);
        if (Interlocked.Exchange(ref _posted, 1) == 0)
            Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(Apply));
    }

    void Apply()
    {
        Volatile.Write(ref _posted, 0);
        var s = Interlocked.Exchange(ref _pending, null);
        if (s == null) return;
        try { Render(s); }
        catch (Exception ex) { PromptLog.Write("Overlay render failed", ex); }
    }

    (string Text, bool Unmapped, List<string> Keys, bool Combo) LabelFor(PadTarget t, string scenario)
    {
        if (t == PadTarget.DUpDown)
        {
            var keysForZoom = new[] { PadTarget.DUp, PadTarget.DDown }
                .Select(direction => BoundKeys(direction, scenario).Keys.FirstOrDefault() ?? "?").ToList();
            return (string.Join(" / ", keysForZoom), keysForZoom.All(key => key == "?"), keysForZoom, false);
        }

        var (text, unmapped, keys) = BoundKeys(t, scenario);
        if (!unmapped) return (text, false, keys, false);
        // A stick direction with no key bound is done with the mouse (stick-hold key + move the mouse that way).
        string dir = t switch
        {
            PadTarget.RStickUp or PadTarget.LStickUp => "Up", PadTarget.RStickDown or PadTarget.LStickDown => "Down",
            PadTarget.RStickLeft or PadTarget.LStickLeft => "Left", PadTarget.RStickRight or PadTarget.LStickRight => "Right",
            PadTarget.RStickRotate => "Rotate",
            PadTarget.RStickUpDown => "UpDown",
            _ => null
        };
        var stick = _profile()?.Mouse?.Stick ?? MouseStick.None;
        bool right = t is PadTarget.RStickUp or PadTarget.RStickDown or PadTarget.RStickLeft or PadTarget.RStickRight or PadTarget.RStickRotate or PadTarget.RStickUpDown;
        if (dir == null || stick == MouseStick.None || (stick == MouseStick.Right) != right) return (text, true, keys, false);
        // Stick-hold key + move the mouse that way (the stick stays where the mouse puts it while the key is held).
        var combo = new List<string>();
        string hold = AppSettings.Instance.HotkeyStickHold;
        if (!string.IsNullOrWhiteSpace(hold)) combo.Add(hold);
        combo.Add("MouseMove" + dir);
        return (string.Join(" + ", combo), false, combo, true);
    }

    (string Text, bool Unmapped, List<string> Keys) BoundKeys(PadTarget t, string scenario)
    {
        var all = _profile()?.Bindings?.Where(b => b.Target == t && !string.IsNullOrEmpty(b.Input)).ToList() ?? new List<Binding>();
        static bool IsAll(Binding b) => string.IsNullOrEmpty(b.Scenario) || b.Scenario.Equals("All", StringComparison.OrdinalIgnoreCase);
        var set = all.Where(b => !IsAll(b) && b.Scenario.Equals(scenario, StringComparison.OrdinalIgnoreCase)).ToList();
        if (set.Count == 0) set = all.Where(IsAll).ToList();
        if (set.Any(b => b.Activator == KeyActivator.Regular)) set = set.Where(b => b.Activator == KeyActivator.Regular).ToList();
        if (set.Count == 0) return ("?", true, new List<string>());
        var keys = set.Select(b => b.Input).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToList();
        return (string.Join(" / ", keys), false, keys);
    }

    double _seenSaveMs, _lastRenderMs;
    /// <summary>Minimal mode: counts how long each prompt has been labelled and drops the ones you have seen long enough.</summary>
    PromptSnapshot ApplyMinimal(PromptSnapshot s)
    {
        var st = AppSettings.Instance;
        if (!st.LabelMinimal || s.Hits.Length == 0) { _lastRenderMs = NowMs(); return s; }
        double now = NowMs(), dt = Math.Clamp(now - _lastRenderMs, 0, 1000) / 1000.0;
        _lastRenderMs = now;
        double limit = Math.Max(5, st.LabelLearnedSeconds);
        var keep = new List<PromptHit>(s.Hits.Length);
        foreach (var h in s.Hits)
        {
            string key = h.Target.ToString();
            st.LabelSeen.TryGetValue(key, out double seen);
            if (seen >= limit) continue;
            st.LabelSeen[key] = seen + dt;
            keep.Add(h);
        }
        if (now - _seenSaveMs > 30000) { _seenSaveMs = now; try { st.Save(); } catch { } }
        return keep.Count == s.Hits.Length ? s : s with { Hits = keep.ToArray() };
    }

    void Render(PromptSnapshot s)
    {
        s = ApplyMinimal(s);
        // Never Hide()/Show() between prompts: re-showing a transparent window flashes. Just clear the labels.
        if (s.Hits.Length == 0 || s.TargetRect.IsEmpty)
        {
            if (_canvas.Children.Count > 0) _canvas.Children.Clear();
            _motion.Clear(); StopAnimating();
            _lastSig = null; _layoutSig = null;
            if (IsVisible) PlaceView(new WindowInteropHelper(this).Handle); // shrink to 1 px: nothing over the game
            return;
        }

        var labels = s.Hits.Select(h => LabelFor(h.Target, s.Scenario)).ToArray();
        string sig = AppSettings.Instance.LabelLookSig + "|" + s.TargetRect + "|" + string.Join(";", s.Hits.Select((h, i) => $"{h.Target}:{h.Rect.Width}x{h.Rect.Height}@{Math.Round(h.Cx * 4)},{Math.Round(h.Cy * 4)}:{labels[i].Text}"));
        if (IsVisible && sig == _lastSig) return;
        _lastSig = sig;

        if (!IsVisible) Show();
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        // Physical pixels: WPF Left/Top/Width/Height are DIPs and wrong across mixed-DPI monitors.
        // Only move the window when the target actually moved.
        if (s.TargetRect != _placedRect)
        {
            // new target: park a 1 px window on it first, so the DPI read below is that monitor's
            _placedRect = s.TargetRect;
            _viewDip = Rect.Empty;
            PlaceView(hwnd);
        }

        double dpi = OvNative.GetDpiForWindow(hwnd);
        if (dpi < 24) dpi = VisualTreeHelper.GetDpi(this).PixelsPerInchX;
        double k = 96.0 / dpi, ppd = dpi / 96.0;
        if (k != _k) { _k = k; _viewDip = Rect.Empty; }

        // Match each hit to the label already showing that button nearby (hits may come in any order).
        int n = s.Hits.Length;
        var match = new Motion[n];
        var used = new HashSet<Motion>();
        for (int i = 0; i < n; i++)
        {
            double cx = s.Hits[i].Cx * k, cy = s.Hits[i].Cy * k, bestD = SnapDip * SnapDip;
            foreach (var m in _motion)
            {
                if (m.Target != s.Hits[i].Target || used.Contains(m)) continue;
                double d = (m.TX - cx) * (m.TX - cx) + (m.TY - cy) * (m.TY - cy);
                if (d < bestD) { bestD = d; match[i] = m; }
            }
            if (match[i] != null) used.Add(match[i]);
        }
        // Label height: keep the current one while the icon size stays within 10% (the follower switching between
        // neighbouring template sizes used to rebuild the label = a visible pop).
        var hDips = new double[n];
        for (int i = 0; i < n; i++)
        {
            double raw = Math.Max(22, s.Hits[i].Rect.Height * 1.05 * Math.Clamp(AppSettings.Instance.LabelScale, 40, 250) / 100.0) * k;
            var m = match[i];
            hDips[i] = m != null && Math.Abs(raw - m.HDip) <= m.HDip * 0.10 ? m.HDip : Math.Round(raw * 2) / 2;
        }

        // Same labels in the same order: only feed the new positions to the existing badges.
        string layoutSig = AppSettings.Instance.LabelLookSig + "|" + dpi + "|" + string.Join(";", s.Hits.Select((h, i) => $"{h.Target}:{hDips[i]}:{labels[i].Text}"));
        bool sameOrder = _canvas.Children.Count == n && _motion.Count == n;
        for (int i = 0; sameOrder && i < n; i++) sameOrder = ReferenceEquals(match[i], _motion[i]);
        if (layoutSig == _layoutSig && sameOrder)
        {
            for (int i = 0; i < n; i++) Measure(_motion[i], s.Hits[i], k);
            EnsureView(hwnd);
            StartAnimating();
            return;
        }
        _layoutSig = layoutSig;

        // Rebuild the badges; labels that already existed keep their motion (no jump, no lost velocity).
        _canvas.Children.Clear();
        var motions = new List<Motion>(n);
        for (int i = 0; i < n; i++)
        {
            var (_, unmapped, keys, combo) = labels[i];
            FrameworkElement badge = KeyIcons.Build(keys, hDips[i], unmapped, ppd, combo); // keycaps / mouse icons, centred on the icon
            badge.Opacity = Math.Clamp(AppSettings.Instance.LabelOpacity, 20, 100) / 100.0;
            var m = match[i];
            if (m == null)
            {
                double cx = s.Hits[i].Cx * k, cy = s.Hits[i].Cy * k;
                m = new Motion { Target = s.Hits[i].Target, X = cx, Y = cy, TX = cx, TY = cy, StampMs = s.Hits[i].Stamp * 1000.0 / Stopwatch.Frequency };
            }
            else Measure(m, s.Hits[i], k);
            m.HDip = hDips[i];
            Canvas.SetLeft(badge, m.X - badge.Width / 2);
            Canvas.SetTop(badge, m.Y - badge.Height / 2);
            _canvas.Children.Add(badge);
            motions.Add(m);
        }
        _motion.Clear(); _motion.AddRange(motions);
        EnsureView(hwnd);
        StartAnimating();
    }

    /// <summary>Moves / resizes the window when a label is about to leave its box (box = labels + a wide margin).</summary>
    void EnsureView(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || _placedRect.IsEmpty) return;
        Rect bounds = Rect.Empty;
        foreach (FrameworkElement b in _canvas.Children)
        {
            double l = Canvas.GetLeft(b), t = Canvas.GetTop(b);
            if (double.IsNaN(l) || double.IsNaN(t)) continue;
            bounds.Union(new Rect(l, t, Math.Max(1, b.Width), Math.Max(1, b.Height)));
        }
        if (bounds.IsEmpty) { if (!_viewDip.IsEmpty || _viewPx.Width != 1) { _viewDip = Rect.Empty; PlaceView(hwnd); } return; }
        var keep = bounds; keep.Inflate(ViewKeepDip, ViewKeepDip);
        if (!_viewDip.IsEmpty && _viewDip.Contains(keep)) return;
        var want = bounds; want.Inflate(ViewMarginDip, ViewMarginDip);
        int x0 = Math.Max(0, (int)Math.Floor(want.Left / _k)), y0 = Math.Max(0, (int)Math.Floor(want.Top / _k));
        int x1 = Math.Min(_placedRect.Width, (int)Math.Ceiling(want.Right / _k)), y1 = Math.Min(_placedRect.Height, (int)Math.Ceiling(want.Bottom / _k));
        if (x1 <= x0 || y1 <= y0) return;
        _viewPx = new Drw.Rectangle(x0, y0, x1 - x0, y1 - y0);
        _viewDip = new Rect(x0 * _k, y0 * _k, (x1 - x0) * _k, (y1 - y0) * _k);
        // labels near the game window's edge: the box is clipped there, so don't treat it as "about to leave"
        if (x0 == 0) _viewDip = new Rect(_viewDip.Left - 1e5, _viewDip.Top, _viewDip.Width + 1e5, _viewDip.Height);
        if (y0 == 0) _viewDip = new Rect(_viewDip.Left, _viewDip.Top - 1e5, _viewDip.Width, _viewDip.Height + 1e5);
        if (x1 == _placedRect.Width) _viewDip.Width += 1e5;
        if (y1 == _placedRect.Height) _viewDip.Height += 1e5;
        _shift.X = -x0 * _k; _shift.Y = -y0 * _k;
        OvNative.SetTopmostPx(hwnd, new Drw.Rectangle(_placedRect.X + x0, _placedRect.Y + y0, x1 - x0, y1 - y0));
    }

    /// <summary>No labels: a 1 px window at the game window's corner (stays shown: re-showing a transparent window flashes).</summary>
    void PlaceView(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || _placedRect.IsEmpty) return;
        _viewPx = new Drw.Rectangle(0, 0, 1, 1);
        _viewDip = Rect.Empty;
        _shift.X = 0; _shift.Y = 0;
        OvNative.SetTopmostPx(hwnd, new Drw.Rectangle(_placedRect.X, _placedRect.Y, 1, 1));
    }

    /// <summary>Feeds one new icon measurement (centre, capture time) into a label's motion state.</summary>
    static void Measure(Motion m, PromptHit hit, double k)
    {
        double tx = hit.Cx * k, ty = hit.Cy * k;
        double stampMs = hit.Stamp * 1000.0 / Stopwatch.Frequency;
        if (stampMs <= m.StampMs) return; // same capture as before: nothing new
        double dt = stampMs - m.StampMs;
        if (Math.Abs(tx - m.X) > SnapDip || Math.Abs(ty - m.Y) > SnapDip || dt >= 250)
        {
            // big jump (new spot / scene cut) or a long gap: start over from here
            if (Math.Abs(tx - m.X) > SnapDip || Math.Abs(ty - m.Y) > SnapDip) { m.X = tx; m.Y = ty; m.U = m.W = 0; }
            m.VX = m.VY = 0; m.HasPrev = false;
        }
        else
        {
            // Brake: the icon landed well short of where its velocity predicted -> it's stopping / turning.
            double rx = tx - (m.TX + m.VX * dt), ry = ty - (m.TY + m.VY * dt);
            if (rx * m.VX < 0 && Math.Abs(rx) > BrakePx) m.VX *= BrakeFactor;
            if (ry * m.VY < 0 && Math.Abs(ry) > BrakePx) m.VY *= BrakeFactor;
            // Velocity over the last two frame intervals (halves detection noise), then smoothed.
            bool two = m.HasPrev && stampMs - m.PStampMs < 500;
            double span = Math.Max(1, two ? stampMs - m.PStampMs : dt);
            double ix = (tx - (two ? m.PX : m.TX)) / span, iy = (ty - (two ? m.PY : m.TY)) / span;
            m.VX = m.VX * 0.5 + ix * 0.5;
            m.VY = m.VY * 0.5 + iy * 0.5;
            m.PX = m.TX; m.PY = m.TY; m.PStampMs = m.StampMs; m.HasPrev = true;
        }
        m.TX = tx; m.TY = ty; m.StampMs = stampMs;
    }

    /// <summary>Exact critically damped spring step (stable for any dt): x/v chase target p moving at velocity pv.</summary>
    static void Spring(ref double x, ref double v, double p, double pv, double dt)
    {
        double ex = x - p, ev = v - pv, e = Math.Exp(-SpringOmega * dt), c = ev + SpringOmega * ex;
        x = p + (ex + c * dt) * e;
        v = pv + (ev - c * SpringOmega * dt) * e;
    }

    void StartAnimating()
    {
        if (_animating) return;
        _animating = true;
        _lastFrameMs = NowMs();
        CompositionTarget.Rendering += OnFrame;
    }

    void StopAnimating()
    {
        if (!_animating) return;
        _animating = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    /// <summary>Per display frame: move each badge with a spring toward its (velocity-extrapolated) tracked position.</summary>
    void OnFrame(object sender, EventArgs e)
    {
        double now = NowMs();
        double dt = Math.Clamp(now - _lastFrameMs, 0, 100);
        _lastFrameMs = now;
        bool moving = false;
        for (int i = 0; i < _motion.Count && i < _canvas.Children.Count; i++)
        {
            var m = _motion[i];
            // Extrapolate from the capture time to now (covers capture + processing + display latency), capped;
            // past the cap the target stops, so its velocity is no longer fed forward.
            double age = now - m.StampMs;
            if (m.StampMs != m.SeenStamp) { m.SeenStamp = m.StampMs; if (age >= 0 && age < 500) ShownAgeMs = ShownAgeMs == 0 ? age : ShownAgeMs * 0.95 + age * 0.05; }
            bool lead = age >= 0 && age < LeadMs;
            double la = Math.Clamp(age, 0, LeadMs);
            double px = m.TX + m.VX * la, py = m.TY + m.VY * la;
            Spring(ref m.X, ref m.U, px, lead ? m.VX : 0, dt);
            Spring(ref m.Y, ref m.W, py, lead ? m.VY : 0, dt);
            var b = (FrameworkElement)_canvas.Children[i];
            Canvas.SetLeft(b, m.X - b.Width / 2); Canvas.SetTop(b, m.Y - b.Height / 2);
            if (Math.Abs(px - m.X) > 0.2 || Math.Abs(py - m.Y) > 0.2 || Math.Abs(m.U) + Math.Abs(m.W) > 0.002 || age < 150) moving = true;
        }
        EnsureView(new WindowInteropHelper(this).Handle);
        if (!moving) StopAnimating(); // idle: no per-frame work while labels sit still
    }
}
