using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace ReBuns;

/// <summary>
/// Xbox Cloud Gaming (play.xbox) in its own window: borderless and covering the chosen monitor exactly (Windows 11
/// treats a window like that as fullscreen: no taskbar, the same fast path as a borderless game), F11 to a normal
/// window and back. The sign-in is kept in %APPDATA%\re-B.U.N.S\Browser. While it's open the mouse lock and the
/// prompt overlay use this window.
/// </summary>
public sealed class PlayWindow : Window
{
    public const string Url = "https://www.xbox.com/play";
    /// <summary>The new client. Opened as if followed from the www.xbox.com play page (a bare visit loops on /_external/init and is denied).</summary>
    public const string NewUrl = "https://play.xbox.com/";

    static PlayWindow _current;
    static IntPtr _hwnd;
    /// <summary>The open play window's handle (zero when closed). Safe to read from any thread.</summary>
    public static IntPtr Handle => _hwnd;
    public static PlayWindow Current => _current;

    /// <summary>Physical-pixel bounds of the monitor the window is on (for the mouse lock).</summary>
    public System.Drawing.Rectangle MonitorBounds { get; private set; }
    public bool IsFullscreen { get; private set; } = true;

    readonly WebView2 _web;
    System.Windows.Forms.Screen _screen;
    public event Action MonitorChanged;

    public static string UserDataFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "re-B.U.N.S", "Browser");

    /// <summary>Opens the window (or brings the open one forward, moved to <paramref name="screen"/>).</summary>
    public static PlayWindow Open(System.Windows.Forms.Screen screen)
    {
        if (_current != null)
        {
            _current.MoveTo(screen);
            if (_current.WindowState == WindowState.Minimized) _current.WindowState = WindowState.Normal;
            _current.Activate();
            return _current;
        }
        var w = new PlayWindow(screen);
        w.Show();
        return w;
    }

    PlayWindow(System.Windows.Forms.Screen screen)
    {
        _screen = screen;
        Title = "re-B.U.N.S — Xbox Cloud Gaming";
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/re-B.U.N.S.ico"));
        Background = Brushes.Black;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowActivated = true;

        Directory.CreateDirectory(UserDataFolder);
        _web = new WebView2
        {
            DefaultBackgroundColor = System.Drawing.Color.Black,
            CreationProperties = new CoreWebView2CreationProperties
            {
                UserDataFolder = UserDataFolder,
                // The stream must never be slowed because another window (the overlay, the main window) covers part of it
                AdditionalBrowserArguments = "--disable-features=CalculateNativeWinOcclusion --disable-renderer-backgrounding --disable-background-timer-throttling --disable-backgrounding-occluded-windows --ignore-gpu-blocklist --enable-gpu-rasterization --enable-accelerated-video-decode"
                    // zero-copy and hardware video overlays save a little time but tear on some PCs
                    + (AppSettings.Instance.StreamTearFix && !AppSettings.Instance.StreamSuperRes ? " --disable-zero-copy --disable-direct-composition-video-overlays" : " --enable-zero-copy")
                    // NVIDIA RTX Video Super Resolution works on the browser's hardware video overlay
                    + (AppSettings.Instance.StreamSuperRes ? " --enable-features=NvidiaVpSuperResolution" : "")
            },
        };
        _web.CoreWebView2InitializationCompleted += (_, e) =>
        {
            if (!e.IsSuccess)
            {
                MessageBox.Show(this, "The browser couldn't start: " + e.InitializationException?.Message +
                    "\n\nInstall or repair the Microsoft Edge WebView2 Runtime and try again.", "re-B.U.N.S", MessageBoxButton.OK, MessageBoxImage.Warning);
                Close();
                return;
            }
            var boost = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(8) }; // renderer / GPU / decoder processes appear lazily
            boost.Tick += (_, _) => Perf.BoostChildren(Environment.ProcessId);
            boost.Start();
            Closed += (_, _) => boost.Stop();
            Perf.BoostChildren(Environment.ProcessId);
            _ = LogVideoSupportAsync();
            _ = ApplySharpenAsync();
            var s = _web.CoreWebView2.Settings;
            s.AreBrowserAcceleratorKeysEnabled = false; // F5 / Ctrl+R / Ctrl+zoom must not reload or zoom the game
            s.IsStatusBarEnabled = false;
            s.IsZoomControlEnabled = false;
            s.AreDefaultContextMenusEnabled = false;
            // the page's own "fullscreen" button: the window already is; just keep the video filling it
            _web.CoreWebView2.ContainsFullScreenElementChanged += (_, _) => { if (!IsFullscreen) SetFullscreen(true); };
            // www.xbox.com/<locale>/play is the older client; the new one is on play.xbox.com and the old page usually
            // forwards there by itself. When it doesn't, reload it (a few times) instead of staying on the old page.
            _web.CoreWebView2.NavigationCompleted += (_, _) => _ = CheckOldPageAsync();
            // links that open new windows (sign-in pop-ups) stay in this window
            _web.CoreWebView2.NewWindowRequested += (_, a) => { a.Handled = true; _web.CoreWebView2.Navigate(a.Uri); };
        };
        _web.Source = new Uri(Url);
        Content = _web;

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F11) { SetFullscreen(!IsFullscreen); e.Handled = true; }
            else if (e.Key == Key.F9) { _ = CompareAsync(null); e.Handled = true; }
        };
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            PlaceOnScreen();
        };
        Closed += (_, _) =>
        {
            _hwnd = IntPtr.Zero;
            _current = null;
            try { _web.Dispose(); } catch { }
            MonitorChanged?.Invoke();
        };
        _current = this;
    }

    /// <summary>CSS filter for the colour look: the chosen profile times the brightness / contrast / saturation sliders ("" = untouched).</summary>
    static string LookFilter()
    {
        var s = AppSettings.Instance;
        var (b, c, sat) = (s.StreamProfile ?? "None") switch
        {
            "Vivid" => (1.0, 1.08, 1.25),
            "Night" => (1.22, 0.96, 1.05),
            "Cinema" => (0.97, 1.12, 0.88),
            _ => (1.0, 1.0, 1.0)
        };
        b *= 1 + Math.Clamp(s.StreamBrightness, -50, 50) / 100;
        c *= 1 + Math.Clamp(s.StreamContrast, -50, 50) / 100;
        sat *= 1 + Math.Clamp(s.StreamSaturation, -50, 50) / 100;
        if (Math.Abs(b - 1) < 0.005 && Math.Abs(c - 1) < 0.005 && Math.Abs(sat - 1) < 0.005) return "";
        string F(double x) => x.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        return $"brightness({F(b)}) contrast({F(c)}) saturate({F(sat)})";
    }

    /// <summary>Shows the original picture (true), the processed one (false), or flips between them (null). Returns true while the original is shown.</summary>
    public async System.Threading.Tasks.Task<bool> CompareAsync(bool? on)
    {
        try
        {
            if (_web?.CoreWebView2 == null) return false;
            string arg = on.HasValue ? (on.Value ? "true" : "false") : "";
            string r = await _web.CoreWebView2.ExecuteScriptAsync($"window.__rbSharp?window.__rbSharp.compare({arg}):false");
            return r.Trim() == "true";
        }
        catch { return false; }
    }

    string _sharpScriptId;
    /// <summary>Sharpens the stream's video with a small convolution filter (strength from the settings, 0 = off). Also applied to pages loaded later.</summary>
    public async System.Threading.Tasks.Task ApplySharpenAsync()
    {
        try
        {
            if (_web?.CoreWebView2 == null) return;
            // Super Resolution only works on the untouched video, so every filter and canvas stays off while it is on
            bool vsr = AppSettings.Instance.StreamSuperRes;
            double a = vsr ? 0 : Math.Clamp(AppSettings.Instance.StreamSharpen, 0, 100) / 100.0;
            string tpl;
            using (var st = typeof(PlayWindow).Assembly.GetManifestResourceStream("StreamSharpen.js"))
            using (var rd = new StreamReader(st!)) tpl = rd.ReadToEnd();
            string js = tpl.Replace("__A__", a.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture))
                           .Replace("__LOOK__", vsr ? "" : LookFilter())
                           .Replace("__AUTO__", AppSettings.Instance.StreamAutoSharpen ? "true" : "false")
                           .Replace("__STATS__", AppSettings.Instance.StreamStats && !vsr ? "true" : "false")
                           .Replace("__ENH__", AppSettings.Instance.StreamSharpenEnhanced ? "true" : "false")
                           .Replace("__UP__", AppSettings.Instance.StreamUpscale && !vsr ? "true" : "false")
                           .Replace("__VSYNC__", AppSettings.Instance.StreamVsync ? "true" : "false");
            using (var stream = typeof(PlayWindow).Assembly.GetManifestResourceStream("StreamSmooth.js"))
            using (var reader = new StreamReader(stream!))
                js += "\n" + reader.ReadToEnd().Replace("__SMOOTH__", AppSettings.Instance.StreamSmoothing && !vsr ? "true" : "false")
                    .Replace("__FORCE30__", AppSettings.Instance.StreamAssume30 ? "true" : "false");
            if (_sharpScriptId != null) _web.CoreWebView2.RemoveScriptToExecuteOnDocumentCreated(_sharpScriptId);
            _sharpScriptId = await _web.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(js);
            await _web.CoreWebView2.ExecuteScriptAsync(js);
            if (a > 0 || (AppSettings.Instance.StreamUpscale && !vsr))
            {
                await System.Threading.Tasks.Task.Delay(4000); // the video may not have started yet
                string res = await _web.CoreWebView2.ExecuteScriptAsync("window.__rbSharp?window.__rbSharp.status:'script not active'");
                PromptLog.Write("Stream sharpening: " + res.Trim('"'));
            }
        }
        catch (Exception ex) { PromptLog.Write("Could not apply the stream sharpening", ex); }
    }

    bool _newFailed;
    /// <summary>Opens the entry page, which forwards to the new client (play.xbox.com). A bare visit to play.xbox.com is denied or leaves a grey window.</summary>
    void GoNew() => _web.CoreWebView2.Navigate(Url);

    int _oldReloads;
    static bool IsOldEntryPage(string uri)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var u) || !u.Host.Equals("www.xbox.com", StringComparison.OrdinalIgnoreCase)) return false;
        var parts = u.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 1 && parts[0].Equals("play", StringComparison.OrdinalIgnoreCase)
            || parts.Length == 2 && parts[1].Equals("play", StringComparison.OrdinalIgnoreCase) && parts[0].Length is 2 or 5;
    }

    async System.Threading.Tasks.Task CheckOldPageAsync()
    {
        try
        {
            if (!IsOldEntryPage(_web.CoreWebView2.Source))
            {
                if (_web.CoreWebView2.Source.StartsWith("https://play.xbox.com", StringComparison.OrdinalIgnoreCase))
                {
                    _oldReloads = 0;
                    await System.Threading.Tasks.Task.Delay(1500);
                    string t = "";
                    try { t = await _web.CoreWebView2.ExecuteScriptAsync("document.body ? document.body.innerText.slice(0,200) : ''"); } catch { }
                    if (!_newFailed && t.Contains("Access Denied", StringComparison.OrdinalIgnoreCase))
                    {
                        _newFailed = true; // direct open refused: go the long way (the old page forwards to the new one)
                        PromptLog.Write("play.xbox.com said Access Denied; going through www.xbox.com/play instead");
                        _web.CoreWebView2.Navigate(Url);
                    }
                }
                return;
            }
            await System.Threading.Tasks.Task.Delay(6000); // give the page its own chance to forward to the new client
            if (_web.CoreWebView2 == null || !IsOldEntryPage(_web.CoreWebView2.Source)) return;
            string text = "";
            try { text = (await _web.CoreWebView2.ExecuteScriptAsync("document.body ? document.body.innerText.slice(0,400) : ''")).Replace("\n", " | "); } catch { }
            if (_oldReloads >= 3) { PromptLog.Write("Still on the old Xbox play page after 3 reloads: " + text); return; }
            _oldReloads++;
            PromptLog.Write($"Old Xbox play page ({_web.CoreWebView2.Source}); reload {_oldReloads}. Page said: {text}");
            GoNew();
        }
        catch { }
    }

    /// <summary>
    /// Writes to crash.log whether this browser decodes the stream's codecs on the graphics card ("hardware") or on the
    /// CPU ("software"), and whether the GPU draws the page. Software decoding is a common cause of stream stutter.
    /// </summary>
    async System.Threading.Tasks.Task LogVideoSupportAsync()
    {
        try
        {
            await System.Threading.Tasks.Task.Delay(2500); // let the page settle
            const string js = @"(async()=>{const out={};const c={h264:'video/mp4; codecs=""avc1.640028""',h265:'video/mp4; codecs=""hev1.1.6.L120.B0""',vp9:'video/webm; codecs=""vp09.00.40.08""',av1:'video/mp4; codecs=""av01.0.08M.08""'};for(const k in c){try{const r=await navigator.mediaCapabilities.decodingInfo({type:'media-source',video:{contentType:c[k],width:1920,height:1080,bitrate:12000000,framerate:60}});out[k]=(r.supported?(r.powerEfficient?'hardware':'software'):'unsupported')+(r.smooth?'':' (not smooth)');}catch(e){out[k]='error';}}return JSON.stringify(out);})()";
            // ExecuteScriptAsync can't wait for a promise (it returns {}): evaluate through the DevTools protocol instead
            string res;
            try
            {
                string raw = await _web.CoreWebView2.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
                    System.Text.Json.JsonSerializer.Serialize(new { expression = js, awaitPromise = true, returnByValue = true }));
                using var rd = System.Text.Json.JsonDocument.Parse(raw);
                res = rd.RootElement.GetProperty("result").TryGetProperty("value", out var v) ? v.GetString() : "no result";
            }
            catch (Exception ex) { res = "check failed: " + ex.Message; }
            string gpu = "";
            try
            {
                string info = await _web.CoreWebView2.CallDevToolsProtocolMethodAsync("SystemInfo.getInfo", "{}");
                using var doc = System.Text.Json.JsonDocument.Parse(info);
                if (doc.RootElement.TryGetProperty("gpu", out var g) && g.TryGetProperty("featureStatus", out var fs))
                    gpu = " | GPU: video_decode=" + (fs.TryGetProperty("video_decode", out var vd) ? vd.GetString() : "?") +
                          ", gpu_compositing=" + (fs.TryGetProperty("gpu_compositing", out var gc) ? gc.GetString() : "?") +
                          ", rasterization=" + (fs.TryGetProperty("rasterization", out var ra) ? ra.GetString() : "?");
            }
            catch { /* the page target has no SystemInfo domain on some runtimes: the codec check above still tells enough */ }
            PromptLog.Write("Browser video decoding (1080p60): " + res + gpu);
        }
        catch (Exception ex) { PromptLog.Write("Could not check the browser's video decoding", ex); }
    }

    public void MoveTo(System.Windows.Forms.Screen screen)
    {
        _screen = screen;
        PlaceOnScreen();
    }

    public void SetFullscreen(bool on)
    {
        IsFullscreen = on;
        WindowStyle = on ? WindowStyle.None : WindowStyle.SingleBorderWindow;
        ResizeMode = on ? ResizeMode.NoResize : ResizeMode.CanResize;
        PlaceOnScreen();
    }

    /// <summary>Fullscreen: exactly the monitor (physical pixels). Windowed: 1280x720 (or smaller) centred on it.</summary>
    void PlaceOnScreen()
    {
        if (_hwnd == IntPtr.Zero) return;
        var b = _screen.Bounds;
        MonitorBounds = b;
        WindowState = WindowState.Normal;
        int x = b.Left, y = b.Top, w = b.Width, h = b.Height;
        if (!IsFullscreen)
        {
            double scale = GetDpiForWindow(_hwnd) / 96.0;
            w = Math.Min((int)(1280 * scale), b.Width - 80);
            h = Math.Min((int)(760 * scale), b.Height - 80);
            x = b.Left + (b.Width - w) / 2;
            y = b.Top + (b.Height - h) / 2;
        }
        SetWindowPos(_hwnd, IntPtr.Zero, x, y, w, h, SWP_NOZORDER | SWP_FRAMECHANGED | SWP_SHOWWINDOW);
        MonitorChanged?.Invoke();
    }

    const uint SWP_NOZORDER = 0x0004, SWP_FRAMECHANGED = 0x0020, SWP_SHOWWINDOW = 0x0040;
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);

    /// <summary>"1: 2560×1440 (main)" style names for the monitor picker.</summary>
    public static string ScreenLabel(System.Windows.Forms.Screen s, int i) =>
        $"Monitor {i + 1}:  {s.Bounds.Width}×{s.Bounds.Height}{(s.Primary ? "  (main)" : "")}";

    /// <summary>The saved monitor (by device name), else the main one.</summary>
    public static System.Windows.Forms.Screen SavedScreen()
    {
        var all = System.Windows.Forms.Screen.AllScreens;
        var name = AppSettings.Instance.PlayMonitorDevice;
        return all.FirstOrDefault(s => string.Equals(s.DeviceName, name, StringComparison.OrdinalIgnoreCase))
               ?? System.Windows.Forms.Screen.PrimaryScreen ?? all[0];
    }
}
