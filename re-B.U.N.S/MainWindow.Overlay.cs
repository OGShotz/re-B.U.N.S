using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Drw = System.Drawing;

namespace ReBuns;

// Button Prompt Overlay glue: lifecycle and the BUTTON PROMPT OVERLAY settings card.
public partial class MainWindow
{
    PromptIconStore _ovStore;
    PromptDetector _ovDetector;
    PromptOverlayWindow _ovWindow;
    DispatcherTimer _ovTimer, _ovSaveTimer;
    Process _ovProc;
    TextBlock _ovStatus;
    string _ovNote = "";
    long _ovNoteUntil;

    sealed record OvProc(string Exe, string Hint, string Text) { public override string ToString() => Text; }

    /// <summary>What to remember about the chosen window's title: "xbox" for cloud gaming tabs, else nothing (largest window).</summary>
    static string TitleHint(string title) => title.Contains("xbox", StringComparison.OrdinalIgnoreCase) ? "xbox" : "";

    void InitPromptOverlay()
    {
        try
        {
            _ovStore = new PromptIconStore();
            _ovStore.InstallBundled();
            _ovWindow = new PromptOverlayWindow(_engine, () => _cur);
            _ovDetector = new PromptDetector(_engine, _ovStore, _ovWindow.Post);

            _ovTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _ovTimer.Tick += (_, _) => UpdateOverlayStatus();
            _ovTimer.Start();
            _ovSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _ovSaveTimer.Tick += (_, _) => { _ovSaveTimer.Stop(); AppSettings.Instance.Save(); };
        }
        catch (Exception ex) { PromptLog.Write("Overlay init failed", ex); }
    }

    void ShutdownPromptOverlay()
    {
        try { _ovTimer?.Stop(); } catch { }
        try { _ovDetector?.Dispose(); } catch (Exception ex) { PromptLog.Write("Detector dispose failed", ex); }
        try { _ovWindow?.Close(); } catch { }
        try { _ovProc?.Dispose(); } catch { }
    }

    void SetOverlayNote(string text)
    {
        _ovNote = text;
        _ovNoteUntil = Environment.TickCount64 + 6000;
        UpdateOverlayStatus();
    }


    TextBlock Hint(string text, double bottom = 8) => new()
    {
        Text = text, FontSize = 11.5, Foreground = (Brush)FindResource("Dim"), TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 2, 0, bottom)
    };

    /// <summary>The SETTINGS cards for the game picture: GAME WINDOW, AUTOMATIC SCENARIO SWITCHING, BUTTON PROMPT OVERLAY.</summary>
    void BuildPictureCards(Func<string, StackPanel> card, Action<StackPanel, string, bool, Action<bool>> addCheck,
        Action<StackPanel, string, double, double, double, Action<double>> addSlider)
    {
        var s = AppSettings.Instance;

        // ---- Game window (used by the vehicle detector, the sample recorder and the overlay) ----
        var c = card("GAME WINDOW");
        c.Children.Add(Hint("The window the game plays in. The vehicle detector and the button prompt overlay read this window.", 6));
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        var combo = new ComboBox { Width = 420 };
        var refresh = new Button { Content = "↻", Padding = new Thickness(9, 2, 9, 2), Margin = new Thickness(6, 0, 0, 0), ToolTip = "Refresh the list of open windows" };
        bool filling = false;
        void Fill()
        {
            filling = true;
            var items = new List<OvProc> { new("", "", "Screen the mouse is locked to") };
            try
            {
                // one entry per window, so the browser window playing play.xbox.com can be picked
                foreach (var (exe, title) in WinInfo.ListWindows().OrderBy(x => x.Exe, StringComparer.OrdinalIgnoreCase))
                    items.Add(new OvProc(exe, TitleHint(title), $"{exe} — {(title.Length > 56 ? title[..56] + "…" : title)}"));
            }
            catch (Exception ex) { PromptLog.Write("Window list failed", ex); }
            var st = AppSettings.Instance;
            string saved = st.OverlayTargetProcess ?? "", savedHint = st.OverlayTargetTitle ?? "";
            int idx = items.FindIndex(i => string.Equals(i.Exe, saved, StringComparison.OrdinalIgnoreCase) && string.Equals(i.Hint, savedHint, StringComparison.OrdinalIgnoreCase));
            if (idx < 0) idx = items.FindIndex(i => string.Equals(i.Exe, saved, StringComparison.OrdinalIgnoreCase));
            if (idx < 0 && saved != "") { items.Add(new OvProc(saved, savedHint, savedHint == "" ? saved : $"{saved} — window with \"{savedHint}\" in its title")); idx = items.Count - 1; }
            combo.ItemsSource = items;
            combo.SelectedIndex = Math.Max(0, idx);
            filling = false;
        }
        combo.SelectionChanged += (_, _) =>
        {
            if (filling || combo.SelectedItem is not OvProc p) return;
            AppSettings.Instance.OverlayTargetProcess = p.Exe;
            AppSettings.Instance.OverlayTargetTitle = p.Hint;
            AppSettings.Instance.Save();
            UpdateCaptureVisibility();
        };
        refresh.Click += (_, _) => Fill();
        Fill();
        row.Children.Add(combo);
        row.Children.Add(refresh);
        c.Children.Add(row);
        c.Children.Add(Hint("Pick the window your game or stream plays in (Xbox app, PS Remote Play, a browser …). Windows on top of it then don't matter, and Discord / OBS screen shares show the labels (share your whole screen, not just that window)."));
        var borderBtn = new Button
        {
            Content = "Hide the yellow border around the game window…", HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 0, 2),
            ToolTip = "Opens Windows Settings > Privacy & security > Screenshot borders. Allow desktop apps to hide the border; it disappears within a few seconds."
        };
        borderBtn.Click += (_, _) => WindowCapture.OpenBorderSettings();
        c.Children.Add(borderBtn);
        c.Children.Add(Hint("Windows draws it while an app reads a window; allow hiding it once in Windows Settings."));
        _ovStatus = new TextBlock { FontSize = 12, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        c.Children.Add(_ovStatus);

        // ---- Automatic scenario switching ----
        c = card("AUTOMATIC SCENARIO SWITCHING");
        addCheck(c, "Switch mouse pan and zoom on when the game picture shows the map", s.AutoMapControls, v => { s.AutoMapControls = v; s.Save(); });
        addCheck(c, "Switch On Foot ↔ Vehicles from the game picture", s.AutoScenarioFromPicture, v => { s.AutoScenarioFromPicture = v; s.Save(); });
        c.Children.Add(Hint("Checks the game about 5 times a second. Right after F (enter / exit) it switches within a second; otherwise only when it is sure. Menus (pause, map, settings) use On Foot controls and switch back when they close. F1–F4 always work."));
        addCheck(c, "Ignore the stream-stats strip at the top of the play.xbox window", s.HideStreamStatsStrip, v => { s.HideStreamStatsStrip = v; s.Save(); });
        c.Children.Add(Hint("Only turn this on if the Xbox stream shows its stats bar across the top. With the bar off, leave it off.", 4));
        addCheck(c, "Switch to Aiming while holding right-click (On Foot only)", s.AutoSwitchAimOnRightClick, v => { s.AutoSwitchAimOnRightClick = v; s.Save(); });
        c.Children.Add(new Border { Height = 8 });
        addCheck(c, "Record training samples", s.RecordScenarioSamples, v => { s.RecordScenarioSamples = v; s.Save(); });
        c.Children.Add(Hint("Saves a small screenshot about once a second into a folder named after the current scenario, to improve the detector. Fix a wrong scenario with F1–F4 as you play.", 4));
        var samplesBtn = new Button { Content = "Open samples folder", HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 3, 10, 3) };
        samplesBtn.Click += (_, _) =>
        {
            try { System.IO.Directory.CreateDirectory(SampleRecorder.Folder); System.Diagnostics.Process.Start("explorer.exe", SampleRecorder.Folder); } catch { }
        };
        samplesBtn.ToolTip = "Saved so far: " + SampleRecorder.Summary();
        samplesBtn.ToolTipOpening += (_, _) => samplesBtn.ToolTip = "Saved so far: " + SampleRecorder.Summary();
        c.Children.Add(samplesBtn);

        // ---- Button prompt overlay ----
        c = card("BUTTON PROMPT OVERLAY");
        addCheck(c, "Show my keys on the game's button prompts", s.OverlayEnabled, v => { s.OverlayEnabled = v; s.Save(); });
        c.Children.Add(Hint("Draws your key on top of the controller prompts (A, RB, LT …) while the pad is locked. Uses the Xbox or PlayStation icons to match your controller."));
        c.Children.Add(Hint("Nothing is drawn for the words themselves. The words are learned while icons are matched, then used to double-check labels and to catch prompts whose icon the detector misses. When the words disagree with a label twice in a row the label is hidden until they agree again; this shows in the status line above and in crash.log.", 6));
        addSlider(c, "Match strictness (higher = fewer wrong labels, lower = finds more prompts)", 0.55, 0.95, Math.Clamp(s.OverlayMatchScore, 0.55, 0.95), v =>
        {
            s.OverlayMatchScore = v;
            _ovSaveTimer?.Stop();
            _ovSaveTimer?.Start(); // debounce disk writes while dragging
        });

        addSlider(c, "Label prediction (ms) - how far ahead of the picture the label aims; raise it if labels trail in fast turns", 0, 100, Math.Clamp(s.LabelLeadMs, 0, 100), v =>
        {
            s.LabelLeadMs = Math.Round(v);
            _ovSaveTimer?.Stop();
            _ovSaveTimer?.Start();
        });
        addSlider(c, "Label stiffness - higher = sticks closer to the icon but shakes more; lower = smoother but looser", 1, 60, Math.Clamp(s.LabelStiffness, 1, 60), v =>
        {
            s.LabelStiffness = Math.Round(v);
            _ovSaveTimer?.Stop();
            _ovSaveTimer?.Start();
        });
        c.Children.Add(Hint("Both apply live while you play. Defaults: prediction 35 ms, stiffness 13."));

        c = card("LABEL LOOK");
        void LookChanged() { _ovSaveTimer?.Stop(); _ovSaveTimer?.Start(); }
        c.Children.Add(new TextBlock { Text = "Key style", Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 12.5, Margin = new Thickness(0, 4, 0, 2) });
        var themeBox = new ComboBox { Width = 200, HorizontalAlignment = HorizontalAlignment.Left, ItemsSource = new[] { "Light", "Dark", "Pink", "Amber" }, SelectedItem = s.LabelTheme };
        themeBox.SelectionChanged += (_, _) => { if (themeBox.SelectedItem is string t) { s.LabelTheme = t; LookChanged(); } };
        c.Children.Add(themeBox);
        c.Children.Add(new TextBlock { Text = "Font", Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 12.5, Margin = new Thickness(0, 8, 0, 2) });
        var fontBox = new ComboBox { Width = 200, HorizontalAlignment = HorizontalAlignment.Left, ItemsSource = new[] { "Segoe UI", "Arial", "Verdana", "Consolas", "Bahnschrift", "Trebuchet MS", "Georgia" }, SelectedItem = s.LabelFont };
        fontBox.SelectionChanged += (_, _) => { if (fontBox.SelectedItem is string f) { s.LabelFont = f; LookChanged(); } };
        c.Children.Add(fontBox);
        addSlider(c, "Label size (% of the button icon; 100 = same size)", 40, 250, Math.Clamp(s.LabelScale, 40, 250), v => { s.LabelScale = v; LookChanged(); });
        addSlider(c, "Label opacity (%)", 20, 100, Math.Clamp(s.LabelOpacity, 20, 100), v => { s.LabelOpacity = v; LookChanged(); });
        addCheck(c, "Minimal: stop labelling prompts you've seen long enough", s.LabelMinimal, v => { s.LabelMinimal = v; s.Save(); });
        addSlider(c, "…after this many seconds of seeing a prompt labelled", 10, 600, Math.Clamp(s.LabelLearnedSeconds, 10, 600), v => { s.LabelLearnedSeconds = v; LookChanged(); });
        var forget = new Button { Content = "Forget what I've learned (label everything again)", HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 4, 0, 0) };
        forget.Click += (_, _) => { s.LabelSeen.Clear(); s.Save(); };
        c.Children.Add(forget);

        c = card("XBOX STREAM PICTURE");
        void ApplyPicture() { _ovSaveTimer?.Stop(); _ovSaveTimer?.Start(); _ = PlayWindow.Current?.ApplySharpenAsync(); }
        addCheck(c, "NVIDIA Super Resolution mode (RTX cards)", s.StreamSuperRes, v => { s.StreamSuperRes = v; s.Save(); _ = PlayWindow.Current?.ApplySharpenAsync(); });
        c.Children.Add(Hint("Leaves the video untouched so NVIDIA's own upscaler can work on it. While ticked, FSR, sharpening, smoothing, colour look, stats and the tear fix are all paused. Also turn on Super Resolution in the NVIDIA App, then restart re-B.U.N.S."));
        addCheck(c, "Upscale to my screen's resolution (AMD FSR 1) - for 1440p and 4K monitors", s.StreamUpscale, v => { s.StreamUpscale = v; s.Save(); _ = PlayWindow.Current?.ApplySharpenAsync(); });
        c.Children.Add(Hint("Redraws the stream at your screen's full resolution with cleaner edges than the browser's normal stretch. The sharpening slider below sets how crisp it is. Make the Xbox window full screen to get the full size."));
        addSlider(c, "Sharpening for the play.xbox window (0 = off; 30-50 is a good start)", 0, 100, Math.Clamp(s.StreamSharpen, 0, 100), v => { s.StreamSharpen = v; ApplyPicture(); });
        var sharpSlider = c.Children.OfType<Slider>().Last();
        var presetRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
        foreach (var (name, val) in new[] { ("Off", 0.0), ("Light", 25.0), ("Crisp", 55.0) })
        {
            var pb = new Button { Content = name, Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, 6, 0), ToolTip = $"Sharpening {val:0}" };
            double vv = val;
            pb.Click += (_, _) => { s.StreamSharpenEnhanced = true; sharpSlider.Value = vv; };
            presetRow.Children.Add(pb);
        }
        c.Children.Add(presetRow);
        addCheck(c, "Edge-aware sharpening (AMD CAS, like Edge's Clarity Boost) - adds about one frame of delay", s.StreamSharpenEnhanced, v => { s.StreamSharpenEnhanced = v; s.Save(); _ = PlayWindow.Current?.ApplySharpenAsync(); });
        addCheck(c, "VSync (stops screen tearing; turn off for slightly less delay)", s.StreamVsync, v => { s.StreamVsync = v; s.Save(); _ = PlayWindow.Current?.ApplySharpenAsync(); });
        addCheck(c, "Tear fix: safer video output (restart re-B.U.N.S to apply)", s.StreamTearFix, v => { s.StreamTearFix = v; s.Save(); });
        addCheck(c, "Smooth 30 fps game motion to 60 fps (experimental, adds display delay)", s.StreamSmoothing, v => { s.StreamSmoothing = v; s.Save(); _ = PlayWindow.Current?.ApplySharpenAsync(); });
        addCheck(c, "Assume 30 fps game motion when smoothing (skip repeat detection)", s.StreamAssume30, v => { s.StreamAssume30 = v; s.Save(); _ = PlayWindow.Current?.ApplySharpenAsync(); });
        addCheck(c, "Sharpen dark scenes less (compression noise shows most there)", s.StreamAutoSharpen, v => { s.StreamAutoSharpen = v; s.Save(); _ = PlayWindow.Current?.ApplySharpenAsync(); });
        c.Children.Add(Hint("Crisper edges on the stream's video. It can't add detail the stream's compression removed, and too much looks harsh. Use the Xbox window to judge it live."));

        c.Children.Add(new TextBlock { Text = "Colour look", Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 12.5, Margin = new Thickness(0, 8, 0, 2) });
        var profiles = new ComboBox { Width = 200, HorizontalAlignment = HorizontalAlignment.Left, ItemsSource = new[] { "None", "Vivid", "Night", "Cinema" }, SelectedItem = s.StreamProfile ?? "None" };
        profiles.SelectionChanged += (_, _) => { if (profiles.SelectedItem is string p) { s.StreamProfile = p; ApplyPicture(); } };
        c.Children.Add(profiles);
        c.Children.Add(Hint("Vivid = richer colour, Night = lifted shadows for dark scenes, Cinema = more contrast, softer colour. The sliders below add to the look.", 2));
        addSlider(c, "Brightness (−50 … +50, 0 = unchanged)", -50, 50, Math.Clamp(s.StreamBrightness, -50, 50), v => { s.StreamBrightness = v; ApplyPicture(); });
        addSlider(c, "Contrast (−50 … +50)", -50, 50, Math.Clamp(s.StreamContrast, -50, 50), v => { s.StreamContrast = v; ApplyPicture(); });
        addSlider(c, "Colour saturation (−50 … +50)", -50, 50, Math.Clamp(s.StreamSaturation, -50, 50), v => { s.StreamSaturation = v; ApplyPicture(); });
        addCheck(c, "Show stream stats on the Xbox window (fps, skipped frames, longest gap)", s.StreamStats, v => { s.StreamStats = v; s.Save(); _ = PlayWindow.Current?.ApplySharpenAsync(); });
        var cmp = new CheckBox { Content = "Compare: show the original picture (also F9 in the Xbox window)", Foreground = Brushes.White, Margin = new Thickness(0, 8, 0, 2) };
        cmp.Checked += (_, _) => _ = PlayWindow.Current?.CompareAsync(true);
        cmp.Unchecked += (_, _) => _ = PlayWindow.Current?.CompareAsync(false);
        c.Children.Add(cmp);

        UpdateOverlayStatus();
    }

    /// <summary>
    /// Discord / OBS see the overlay whenever the detector reads the game window itself (window capture). With a
    /// screen grab it must stay hidden from captures, or the detector would see its own labels covering the icons.
    /// </summary>
    void UpdateCaptureVisibility()
    {
        try { _ovWindow?.SetCaptureVisible(_ovDetector != null && _ovDetector.WindowCaptureActive); }
        catch (Exception ex) { PromptLog.Write("Capture visibility change failed", ex); }
    }

    void UpdateOverlayStatus()
    {
        UpdateCaptureVisibility();
        if (_ovStatus == null || _ovDetector == null) return;
        try
        {
            _ovProc ??= Process.GetCurrentProcess();
            _ovProc.Refresh();
            double mb = _ovProc.PrivateMemorySize64 / 1048576.0;
            string text = _ovDetector.StatusText();
            string hud = _ovDetector.HudStatus;
            if (hud != "") text += $"\nAuto scenario: {hud} · now: {_engine.CurrentScenario}";
            if (_ovDetector.WindowCaptureHasBorder) text += "\nYellow border shown: use the button above to hide it.";
            if (Environment.TickCount64 < _ovNoteUntil && _ovNote != "") text = _ovNote + "\n" + text;
            _ovStatus.Text = text + "\nMemory: " + mb.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " MB";
        }
        catch { }
    }
}
