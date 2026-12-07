using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using WBinding = System.Windows.Data.Binding;

namespace ReBuns;

public partial class MainWindow : Window
{
    readonly Engine _engine = new();
    List<Profile> _profiles;
    Profile _cur;
    PadTarget _sel = PadTarget.DUp;
    string _selKeyInput = null;
    string _lastJson = "";
    ReleaseInfo _pendingUpdate;
    SchematicHoldView _holdView = SchematicHoldView.TapAndHold;
    string _previewCategory = "ON FOOT";
    ControllerType _controllerType = ControllerType.Xbox;

    readonly Dictionary<PadTarget, Shape> _shapes = new();
    readonly Dictionary<PadTarget, TextBlock> _spotTexts = new();
    Ellipse _padLsDot, _padRsDot;
    TextBlock _schematicHeaderText;

    record CalloutRowUI(
        int SlotIndex,
        bool IsLeft,
        Border RowBorder,
        TextBlock ActionText,
        TextBlock KeyBadgeText,
        TextBlock GlyphText,
        Ellipse HoldRing);

    readonly List<CalloutRowUI> _calloutRows = new();

    record KbCap(string Input, Border Box, TextBlock TopText, TextBlock MapText, int Code);
    readonly List<KbCap> _kbCaps = new();

    System.Windows.Forms.NotifyIcon _tray;
    MediaPlayer _introPlayer;
    static readonly Brush DarkBtnFill = new SolidColorBrush(Color.FromRgb(0x22, 0x22, 0x2B));
    static readonly Brush DarkInk = new SolidColorBrush(Color.FromRgb(0x1A, 0x0C, 0x24));
    static readonly Brush WhiteGrad = new LinearGradientBrush(Colors.White, Color.FromRgb(0xDF, 0xCE, 0xE8), 0);
    static readonly Brush OnFill = new SolidColorBrush(Color.FromRgb(0x3D, 0xDC, 0x97));
    static readonly Brush PinkFill = new SolidColorBrush(Color.FromRgb(0xF6, 0x87, 0xB3));
    static readonly Brush SelStroke = new SolidColorBrush(Color.FromRgb(0xFF, 0xC8, 0x57));
    static readonly Brush DefStroke = new SolidColorBrush(Color.FromRgb(0x48, 0x48, 0x5A));
    static readonly Brush MappedCapBg = new SolidColorBrush(Color.FromRgb(0x4A, 0x22, 0x58));
    static readonly Brush UnmappedCapBg = new SolidColorBrush(Color.FromRgb(0x2C, 0x16, 0x38));

    public MainWindow()
    {
        InitializeComponent();
        VersionText.Text = Updater.CurrentVersionString;

        Localization.CurrentLanguage = AppSettings.Instance.Language;
        InitLanguageCombo();

        BuildPreviewCategories();
        BuildPad();
        BuildKeyboardAndMouse();
        SetupKbScenarioCombo();
        BuildHotkeysPanel();
        BuildGrid();

        _engine.StateChanged += () => Dispatcher.BeginInvoke(UpdateStatus);
        InitPromptOverlay();
        _profiles = Profile.LoadAll();
        ProfileList.ItemsSource = _profiles;
        int idx = _profiles.FindIndex(p => p.Name == AppSettings.Instance.LastSelectedProfile);
        if (idx < 0) idx = _profiles.FindIndex(p => p.LayoutId == GtaLayoutId.ReBuns);
        ProfileList.SelectedIndex = Math.Max(0, idx);

        _controllerType = _cur?.ControllerType ?? AppSettings.Instance.ControllerType;
        _engine.ControllerType = _controllerType;
        UpdateControllerTypeButtons();

        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        t.Tick += (_, _) => Live();
        t.Start();

        var save = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        save.Tick += (_, _) => SyncProfile();
        save.Start();

        SetupTray();
        RefreshDriverBadge();
        UpdateHoldViewButtons();
        ApplyLanguage();
        UpdateStatus();

        Loaded += async (_, _) =>
        {
            await RunLaunchAnimationAsync();
            if (!AppSettings.Instance.HasCompletedLanguageSetup)
            {
                ShowLanguagePickerDialog();
            }
            // Auto-detect if ViGEmBus driver is missing on this PC; if missing, pop up the built-in setup installer automatically!
            if (!DriverHelper.IsViGEmInstalled())
            {
                new SystemSetupWindow(driverMissing: true) { Owner = this }.ShowDialog();
                RefreshDriverBadge();
            }
            if (!AppSettings.Instance.HasCompletedInitialSetup)
            {
                ShowLayoutPickerDialog();
                AppSettings.Instance.HasCompletedInitialSetup = true;
                AppSettings.Instance.Save();
                ShowQuickSetup();
            }
            if (AppSettings.Instance.AutoCheckUpdates)
                await CheckForUpdatesAsync(silentIfUpToDate: true);
        };
    }

    bool _updatingLangCombo;

    void InitLanguageCombo()
    {
        _updatingLangCombo = true;
        LanguageCombo.Items.Clear();
        int selIdx = 0;
        for (int i = 0; i < Localization.SupportedLanguages.Length; i++)
        {
            var l = Localization.SupportedLanguages[i];
            LanguageCombo.Items.Add($"🌐 {l.Code.ToUpperInvariant()} · {l.NativeName}");
            if (l.Code.Equals(Localization.CurrentLanguage, StringComparison.OrdinalIgnoreCase))
                selIdx = i;
        }
        LanguageCombo.SelectedIndex = selIdx;
        _updatingLangCombo = false;
    }

    void LanguageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingLangCombo || LanguageCombo.SelectedIndex < 0 || LanguageCombo.SelectedIndex >= Localization.SupportedLanguages.Length)
            return;
        string code = Localization.SupportedLanguages[LanguageCombo.SelectedIndex].Code;
        Localization.CurrentLanguage = code;
        AppSettings.Instance.Language = code;
        AppSettings.Instance.HasCompletedLanguageSetup = true;
        AppSettings.Instance.Save();
        ApplyLanguage();
        UpdateStatus();
    }

    void ShowLanguagePickerDialog()
    {
        try
        {
            var dlg = new LanguageWindow(AppSettings.Instance.Language) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                Localization.CurrentLanguage = dlg.SelectedLanguage;
                AppSettings.Instance.Language = dlg.SelectedLanguage;
            }
            AppSettings.Instance.HasCompletedLanguageSetup = true;
            AppSettings.Instance.Save();
            InitLanguageCombo();
            ApplyLanguage();
            UpdateStatus();
        }
        catch { }
    }

    void ScrollViewer_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        if (sender is ScrollViewer sv && !e.Handled)
        {
            sv.ScrollToVerticalOffset(sv.VerticalOffset - e.Delta * 0.65);
            e.Handled = true;
        }
    }

    void ApplyLanguage()
    {
        try
        {
            Title = Localization.T("AppTitle");
            if (UpdateBtn != null) UpdateBtn.Content = Localization.T("CheckUpdates");
            RefreshFooter();
            RefreshDriverBadge();
        }
        catch { }
    }

    // ---- Hotkey display helpers ----
    static bool IsKeySet(string k) => !string.IsNullOrWhiteSpace(k);

    static bool IsWinKeyName(string k) => k is "LWin" or "RWin";

    // Display name for a hotkey button / text
    static string HkName(string k) => IsWinKeyName(k) ? "Windows Key" : InputNames.Pretty(k);

    // Returns which hotkey a key input is bound to ("On Foot", "Vehicles", "Melee", "Aiming", "Lock / Unlock", "Stop") or null
    static string HotkeyRoleOf(string input)
    {
        if (!IsKeySet(input)) return null;
        var s = AppSettings.Instance;
        bool Is(string k) => IsKeySet(k) && string.Equals(input, k, StringComparison.OrdinalIgnoreCase);
        if (Is(s.HotkeyLock) || (IsWinKeyName(input) && (IsWinKeyName(s.HotkeyLock) || s.LockAlsoWindowsKey))) return "Lock / Unlock";
        if (Is(s.HotkeyStop)) return "Stop";
        if (Is(s.HotkeyOnFoot)) return "On Foot";
        if (Is(s.HotkeyVehicles)) return "Vehicles";
        if (Is(s.HotkeyMelee)) return "Melee";
        if (Is(s.HotkeyAiming)) return "Aiming";
        if (Is(s.HotkeyBicycle)) return "Bicycle";
        if (Is(s.HotkeyAircraft)) return "Aircraft";
        if (Is(s.HotkeyMap)) return "Map controls";
        if (Is(s.HotkeyStickHold)) return "Stick hold";
        if (s.WeaponWheelKeys && (s.WeaponWheelSlotKeys ?? AppSettings.DefaultWheelKeys()).Any(Is)) return "Weapon wheel slot";
        return null;
    }

    static string HotkeyBadge(string role) => role switch
    {
        "Lock / Unlock" => "LOCK", "On Foot" => "FOOT", "Vehicles" => "CAR", "Melee" => "MELEE", "Aiming" => "AIM", "Bicycle" => "BIKE", "Aircraft" => "FLY", "Stop" => "STOP", "Map controls" => "MAP", "Stick hold" => "HOLD", "Weapon wheel slot" => "SLOT", _ => "KEY"
    };

    static string LockButtonText()
    {
        var s = AppSettings.Instance;
        if (s.LockAlsoWindowsKey) return IsKeySet(s.HotkeyLock) ? $"{InputNames.Pretty(s.HotkeyLock)} or Win" : "Win";
        return IsKeySet(s.HotkeyLock) ? HkName(s.HotkeyLock) : "None";
    }

    static string LockKeysText()
    {
        var s = AppSettings.Instance;
        var parts = new List<string>();
        if (IsKeySet(s.HotkeyLock)) parts.Add(HkName(s.HotkeyLock));
        if (s.LockAlsoWindowsKey && !IsWinKeyName(s.HotkeyLock)) parts.Add("Windows Key");
        return parts.Count == 0 ? "(no lock key set)" : string.Join(" or ", parts.Select(x => $"[{x}]"));
    }

    void RefreshFooter()
    {
        if (Footer == null) return;
        var s = AppSettings.Instance;
        if (s.HotkeysAreDefault) { Footer.Text = Localization.T("HotkeysFooter"); return; }

        var parts = new List<string>();
        var lockKeys = new List<string>();
        if (IsKeySet(s.HotkeyLock)) lockKeys.Add(IsWinKeyName(s.HotkeyLock) ? "Win" : InputNames.Pretty(s.HotkeyLock));
        if (s.LockAlsoWindowsKey && !IsWinKeyName(s.HotkeyLock)) lockKeys.Add("Win");
        if (lockKeys.Count > 0) parts.Add($"[{string.Join(" / ", lockKeys)}] = Pause/Play");

        var sc = new[] { s.HotkeyOnFoot, s.HotkeyVehicles, s.HotkeyMelee, s.HotkeyAiming, s.HotkeyBicycle, s.HotkeyAircraft }
            .Select(k => IsKeySet(k) ? InputNames.Pretty(k) : "-").ToList();
        if (sc.Any(k => k != "-")) parts.Add($"[{string.Join(" / ", sc)}] = Switch Scenario");

        // Ctrl + Alt + Delete always stops; show the custom stop key only when it is something else
        bool stopIsCtrlAltDel = IsKeySet(s.HotkeyStop) && s.StopRequiresCtrlAlt && s.HotkeyStop is "Delete" or "Back";
        parts.Add("[CTRL+ALT+DEL] = Stop");
        if (IsKeySet(s.HotkeyStop) && !stopIsCtrlAltDel)
            parts.Add($"[{(s.StopRequiresCtrlAlt ? "CTRL+ALT+" : "")}{InputNames.Pretty(s.HotkeyStop).ToUpperInvariant()}] = Stop");
        Footer.Text = string.Join("   ·   ", parts);
    }

    void PlayIntroSound()
    {
        try
        {
            string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "re-B.U.N.S");
            Directory.CreateDirectory(dir);
            string mp3Path = System.IO.Path.Combine(dir, "intro.mp3");
            using (var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("intro.mp3"))
            {
                if (s != null)
                {
                    using var fs = new FileStream(mp3Path, FileMode.Create, FileAccess.Write, FileShare.Read);
                    s.CopyTo(fs);
                }
            }
            if (File.Exists(mp3Path))
            {
                _introPlayer ??= new MediaPlayer();
                _introPlayer.Open(new Uri(mp3Path, UriKind.Absolute));
                _introPlayer.Volume = 1.0;
                _introPlayer.Play();
            }
        }
        catch { }
    }

    async Task RunLaunchAnimationAsync()
    {
        try
        {
            PlayIntroSound();

            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            SplashCardScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.84, 1.0, TimeSpan.FromMilliseconds(1400)) { EasingFunction = ease });
            SplashCardScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.84, 1.0, TimeSpan.FromMilliseconds(1400)) { EasingFunction = ease });
            Ring1Scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.75, 1.30, TimeSpan.FromMilliseconds(3400)) { EasingFunction = ease });
            Ring1Scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.75, 1.30, TimeSpan.FromMilliseconds(3400)) { EasingFunction = ease });
            Ring2Scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.65, 1.42, TimeSpan.FromMilliseconds(3600)) { EasingFunction = ease });
            Ring2Scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.65, 1.42, TimeSpan.FromMilliseconds(3600)) { EasingFunction = ease });
            SplashBarFill.BeginAnimation(WidthProperty, new DoubleAnimation(12, 376, TimeSpan.FromMilliseconds(3300)) { EasingFunction = ease });

            await Task.Delay(1100);
            SplashStatusText.Text = "LOADING re-B.U.N.S GTA 6 CONTROL SCHEMES...";
            await Task.Delay(1200);
            SplashStatusText.Text = $"READY  ·  ACTIVE PRESET: {(_cur?.Name ?? "★ re-B.U.N.S").ToUpper()}";
            await Task.Delay(1150);

            var fade = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(420)) { EasingFunction = ease };
            LaunchOverlay.BeginAnimation(OpacityProperty, fade);
            await Task.Delay(430);
            LaunchOverlay.Visibility = Visibility.Collapsed;
        }
        catch
        {
            LaunchOverlay.Visibility = Visibility.Collapsed;
        }
    }

    // ================= GTA 6 Preview Categories (Left Column) =================
    static readonly string[] PreviewCategories =
    {
        "On Foot",
        "Aiming",
        "Melee",
        "Land / Water Vehicles",
        "Aircraft",
        "Bicycle",
        "Swimming",
        "Parachute"
    };

    readonly List<(string Name, Ellipse Dot, TextBlock Label)> _previewRows = new();

    void BuildPreviewCategories()
    {
        PreviewList.Children.Clear();
        _previewRows.Clear();
        foreach (var cat in PreviewCategories)
        {
            var row = new Border
            {
                BorderBrush = new SolidColorBrush(Color.FromArgb(55, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(4, 9, 8, 9),
                Cursor = System.Windows.Input.Cursors.Hand,
                Background = Brushes.Transparent
            };
            var dock = new DockPanel();
            var outerRing = new Grid { Width = 18, Height = 18 };
            outerRing.Children.Add(new Ellipse
            {
                Stroke = new SolidColorBrush(Color.FromArgb(140, 0xFF, 0xFF, 0xFF)),
                StrokeThickness = 1.5
            });
            var innerDot = new Ellipse
            {
                Width = 10, Height = 10,
                Fill = PinkFill,
                Visibility = cat == "On Foot" ? Visibility.Visible : Visibility.Collapsed
            };
            outerRing.Children.Add(innerDot);
            DockPanel.SetDock(outerRing, Dock.Right);
            dock.Children.Add(outerRing);

            var lbl = new TextBlock
            {
                Text = cat,
                FontSize = 14,
                FontWeight = cat == "On Foot" ? FontWeights.Bold : FontWeights.Normal,
                Foreground = cat == "On Foot" ? Brushes.White : (Brush)FindResource("Dim"),
                VerticalAlignment = VerticalAlignment.Center
            };
            dock.Children.Add(lbl);
            row.Child = dock;

            string captured = cat;
            void UpdatePreviewRowVisual(Border r, TextBlock l, Ellipse ring, bool hovered)
            {
                bool sel = _previewCategory == captured.ToUpperInvariant();
                if (hovered)
                {
                    r.Background = WhiteGrad;
                    l.Foreground = DarkInk;
                    ring.Stroke = DarkInk;
                }
                else
                {
                    r.Background = Brushes.Transparent;
                    l.Foreground = sel ? Brushes.White : (Brush)FindResource("Dim");
                    ring.Stroke = new SolidColorBrush(Color.FromArgb(140, 0xFF, 0xFF, 0xFF));
                }
            }
            var outerEllipse = (Ellipse)outerRing.Children[0];
            row.MouseEnter += (_, _) => UpdatePreviewRowVisual(row, lbl, outerEllipse, true);
            row.MouseLeave += (_, _) => UpdatePreviewRowVisual(row, lbl, outerEllipse, false);
            row.MouseLeftButtonDown += (_, _) =>
            {
                SelectScenario(captured);
                UpdatePreviewRowVisual(row, lbl, outerEllipse, row.IsMouseOver);
            };
            PreviewList.Children.Add(row);
            _previewRows.Add((cat, innerDot, lbl));
        }
    }

    string _activeScenarioName = "On Foot";

    void SelectScenario(string scenarioName)
    {
        if (string.IsNullOrWhiteSpace(scenarioName)) scenarioName = "On Foot";
        _activeScenarioName = scenarioName;
        _previewCategory = scenarioName.ToUpperInvariant();
        _engine.CurrentScenario = scenarioName;
        if (_cur != null) _cur.ActiveScenario = scenarioName;

        if (_schematicHeaderText != null)
            _schematicHeaderText.Text = _previewCategory + (_controllerType == ControllerType.PlayStation ? "  ·  PLAYSTATION" : "  ·  XBOX");

        foreach (var pr in _previewRows)
        {
            bool sel = pr.Name.Equals(scenarioName, StringComparison.OrdinalIgnoreCase);
            pr.Dot.Visibility = sel ? Visibility.Visible : Visibility.Collapsed;
            pr.Label.FontWeight = sel ? FontWeights.Bold : FontWeights.Normal;
            pr.Label.Foreground = sel ? Brushes.White : (Brush)FindResource("Dim");
        }

        if (ScenarioFilterCombo != null && ScenarioFilterCombo.Items.Contains(scenarioName))
            ScenarioFilterCombo.SelectedItem = scenarioName;

        ApplyBindingsFilter();
        Changed();
    }

    // ================= Control Scheme 1/3, 2/3, 3/3 Cycling =================
    void PrevScheme_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        CycleScheme(-1);
    }

    void NextScheme_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        CycleScheme(+1);
    }

    /// <summary>Click on the scheme box: pick any profile, and for a custom one, the game scheme its labels follow.</summary>
    void SchemeBox_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && FindParent<Button>(d) != null) return; // the arrows handle themselves
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var p in _profiles)
        {
            var item = new MenuItem { Header = ProfileTitle(p), IsCheckable = true, IsChecked = ReferenceEquals(p, _cur), FontWeight = ReferenceEquals(p, _cur) ? FontWeights.Bold : FontWeights.Normal };
            var picked = p;
            item.Click += (_, _) => ProfileList.SelectedItem = picked;
            menu.Items.Add(item);
        }
        if (_cur != null && _cur.LayoutId == GtaLayoutId.Custom)
        {
            menu.Items.Add(new Separator());
            var labels = new MenuItem { Header = $"'{_cur.Name}' uses the game's labels for…" };
            foreach (var info in Profile.GtaLayouts.Where(x => x.Id != GtaLayoutId.ReBuns))
            {
                var id = info.Id;
                var sub = new MenuItem { Header = info.SchemeName, IsCheckable = true, IsChecked = _cur.SchemeId == id };
                sub.Click += (_, _) => { _cur.BaseLayout = id; _lastJson = ""; Changed(); };
                labels.Items.Add(sub);
            }
            menu.Items.Add(labels);
        }
        menu.IsOpen = true;
        e.Handled = true;
    }

    static T FindParent<T>(DependencyObject d) where T : DependencyObject
    {
        for (; d != null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is T t) return t;
        return null;
    }

    /// <summary>A built-in scheme shows its scheme name; a custom profile shows its own name.</summary>
    static string ProfileTitle(Profile p) =>
        p.LayoutId != GtaLayoutId.Custom && Profile.GtaLayouts.FirstOrDefault(x => x.Id == p.LayoutId) is { } info &&
        string.Equals(p.Name, info.ProfileName, StringComparison.OrdinalIgnoreCase) ? info.SchemeName : p.Name;

    /// <summary>The arrows step through every profile: the 4 built-in schemes, then the custom ones.</summary>
    void CycleScheme(int delta)
    {
        if (_profiles.Count == 0) return;
        int at = Math.Max(0, _profiles.IndexOf(_cur));
        ProfileList.SelectedItem = _profiles[(at + delta % _profiles.Count + _profiles.Count) % _profiles.Count];
        UpdateSchemeHeader();
    }

    void HoldView_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && int.TryParse(b.Tag?.ToString(), out int v))
        {
            _holdView = (SchematicHoldView)v;
            UpdateHoldViewButtons();
            RefreshPadLabels();
        }
    }

    void CycleHoldView_Click(object sender, RoutedEventArgs e)
    {
        _holdView = (SchematicHoldView)(((int)_holdView + 1) % 3);
        UpdateHoldViewButtons();
        RefreshPadLabels();
    }

    void UpdateHoldViewButtons()
    {
        var btns = new[]
        {
            (ViewBothBtn, SchematicHoldView.TapAndHold),
            (ViewTapBtn, SchematicHoldView.TapOnly),
            (ViewHoldBtn, SchematicHoldView.HoldOnly)
        };
        foreach (var (btn, mode) in btns)
        {
            bool active = _holdView == mode;
            btn.Background = active ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x3D, 0x1F, 0x4C));
            btn.Foreground = active ? new SolidColorBrush(Color.FromRgb(0x2B, 0x16, 0x38)) : Brushes.White;
            btn.BorderBrush = active ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x75, 0x4A, 0x84));
        }
    }

    // ================= play.xbox window =================
    void PlayXbox_Click(object sender, RoutedEventArgs e)
    {
        bool fresh = PlayWindow.Current == null;
        var w = PlayWindow.Open(PlayWindow.SavedScreen());
        if (fresh)
        {
            // the mouse lock follows the play window's monitor while it is open
            w.MonitorChanged += UpdateLockMonitor;
            UpdateLockMonitor();
        }
    }

    /// <summary>The mouse lock uses the play.xbox window's monitor, else the PS Remote Play window's, else the cursor's.</summary>
    void UpdateLockMonitor() =>
        _engine.LockBoundsOverride = PlayWindow.Current?.MonitorBounds ?? RemotePlay.MonitorBounds;

    bool _remotePlayBusy, _remotePlayHooked;

    async void PsRemotePlay_Click(object sender, RoutedEventArgs e)
    {
        if (_remotePlayBusy) return;
        _remotePlayBusy = true;
        try
        {
            var exe = RemotePlay.FindExe();
            if (exe == null)
            {
                RemotePlay.Asset asset;
                try { asset = await RemotePlay.LatestPortableAsync(); }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Couldn't reach GitHub to get chiaki-ng: " + ex.Message, "PS Remote Play", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                var ok = MessageBox.Show(this,
                    "PS Remote Play runs through chiaki-ng, a free, open-source PS5 / PS4 remote play app " +
                    "(Sony's own app doesn't accept virtual controllers like re-B.U.N.S's).\n\n" +
                    $"Download chiaki-ng {asset.Tag} ({asset.Size / 1048576.0:0} MB) from github.com/chiaki-ng/chiaki-ng and set it up now?\n\n" +
                    "The download is checked against the checksum GitHub publishes for it before anything runs.",
                    "Set up PS Remote Play", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (ok != MessageBoxResult.Yes) return;

                var win = new InstallProgressWindow($"Downloading {asset.Name}…") { Owner = this };
                win.Show();
                try
                {
                    var progress = new Progress<double>(v => win.Report(v, v >= 0.95 ? "Checking and unpacking…" : null));
                    exe = await RemotePlay.InstallAsync(asset, progress, win.Cancel.Token);
                }
                catch (OperationCanceledException) { return; }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "chiaki-ng couldn't be set up: " + ex.Message, "PS Remote Play", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                finally { win.Close(); }
                MessageBox.Show(this,
                    "chiaki-ng is ready. The first time, sign in to PSN in chiaki-ng and register your PS5 (it walks you through it). " +
                    "After that, ▶ PS REMOTE PLAY opens it fullscreen on your chosen monitor.",
                    "PS Remote Play", MessageBoxButton.OK, MessageBoxImage.Information);
            }

            // PlayStation output: the virtual pad becomes a DualShock 4, so chiaki-ng sees PS buttons and the labels match
            if (_controllerType != ControllerType.PlayStation) SetControllerType(ControllerType.PlayStation);
            if (!_remotePlayHooked) { RemotePlay.Changed += UpdateLockMonitor; _remotePlayHooked = true; }
            try { RemotePlay.Launch(exe, PlayWindow.SavedScreen()); }
            catch (Exception ex) { MessageBox.Show(this, "chiaki-ng couldn't start: " + ex.Message, "PS Remote Play", MessageBoxButton.OK, MessageBoxImage.Warning); }
        }
        finally { _remotePlayBusy = false; }
    }

    void PlayMonitor_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        var saved = PlayWindow.SavedScreen();
        var screens = System.Windows.Forms.Screen.AllScreens;
        for (int i = 0; i < screens.Length; i++)
        {
            var sc = screens[i];
            var item = new MenuItem { Header = PlayWindow.ScreenLabel(sc, i), IsCheckable = true, IsChecked = sc.DeviceName == saved.DeviceName };
            item.Click += (_, _) =>
            {
                AppSettings.Instance.PlayMonitorDevice = sc.DeviceName;
                AppSettings.Instance.Save();
                PlayWindow.Current?.MoveTo(sc); // an open window moves straight there
                RemotePlay.MoveTo(sc);
            };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    void XboxToggle_Click(object sender, RoutedEventArgs e) => SetControllerType(ControllerType.Xbox);
    void PsToggle_Click(object sender, RoutedEventArgs e) => SetControllerType(ControllerType.PlayStation);

    void SetControllerType(ControllerType type)
    {
        _controllerType = type;
        if (_cur != null)
        {
            _cur.ControllerType = type;
            try { _cur.Save(); } catch { }
        }
        AppSettings.Instance.ControllerType = type;
        AppSettings.Instance.Save();
        _engine.ControllerType = type;

        if (_engine.Running)
        {
            _engine.Stop();
            _engine.Start();
        }

        UpdateControllerTypeButtons();
        RefreshPadLabels();
    }

    void UpdateControllerTypeButtons()
    {
        bool isXbox = _controllerType == ControllerType.Xbox;
        var inactiveBg = Brushes.Transparent;
        var inactiveBorder = Brushes.Transparent;
        var inactiveFg = new SolidColorBrush(Color.FromRgb(0xC8, 0xA2, 0xC8));

        if (XboxToggleBtn != null && PsToggleBtn != null)
        {
            XboxToggleBtn.Background = isXbox ? new SolidColorBrush(Color.FromRgb(0x10, 0x7C, 0x10)) : inactiveBg;
            XboxToggleBtn.BorderBrush = isXbox ? new SolidColorBrush(Color.FromRgb(0x3D, 0xDC, 0x97)) : inactiveBorder;
            XboxToggleBtn.Foreground = isXbox ? Brushes.White : inactiveFg;

            PsToggleBtn.Background = !isXbox ? new SolidColorBrush(Color.FromRgb(0x00, 0x37, 0x91)) : inactiveBg;
            PsToggleBtn.BorderBrush = !isXbox ? new SolidColorBrush(Color.FromRgb(0x56, 0x9C, 0xD6)) : inactiveBorder;
            PsToggleBtn.Foreground = !isXbox ? Brushes.White : inactiveFg;
        }
    }

    void OpenLayoutPicker_Click(object sender, RoutedEventArgs e) => ShowLayoutPickerDialog();

    void ShowQuickSetup()
    {
        var dlg = new QuickSetupWindow(_controllerType, AppSettings.Instance.OverlayEnabled, () => PlayXbox_Click(this, new RoutedEventArgs())) { Owner = this };
        if (dlg.ShowDialog() != true) return;
        if (dlg.Controller != _controllerType) SetControllerType(dlg.Controller);
        AppSettings.Instance.OverlayEnabled = dlg.ShowLabels;
        AppSettings.Instance.Save();
    }

    void ShowLayoutPickerDialog()
    {
        var curId = _cur?.SchemeId ?? GtaLayoutId.ReBuns;
        var dlg = new GtaLayoutWindow(curId) { Owner = this };
        if (dlg.ShowDialog() == true)
            SelectOrCreateGtaLayout(dlg.SelectedLayout, dlg.ResetRequested);
    }

    void SelectOrCreateGtaLayout(GtaLayoutId id, bool resetToDefault)
    {
        if (id == GtaLayoutId.Custom) return;
        var info = Profile.GtaLayouts.FirstOrDefault(x => x.Id == id) ?? Profile.GtaLayouts[0];
        var existing = _profiles.FirstOrDefault(p => p.LayoutId == id || string.Equals(p.Name, info.ProfileName, StringComparison.OrdinalIgnoreCase));

        if (existing != null && resetToDefault)
        {
            try { File.Delete(existing.FilePath); } catch { }
            int idx = _profiles.IndexOf(existing);
            var fresh = Profile.CreateGta6Preset(id);
            fresh.Save();
            _profiles[idx] = fresh;
            existing = fresh;
        }
        else if (existing == null)
        {
            existing = Profile.CreateGta6Preset(id);
            existing.Save();
            _profiles.Add(existing);
        }

        ProfileList.Items.Refresh();
        ProfileList.SelectedItem = existing;
        UpdateSchemeHeader();
    }

    void UpdateSchemeHeader()
    {
        // the box shows the selected profile (built-in scheme name, or the custom profile's own name) and where it is
        // in the profile list the arrows step through
        if (_cur == null) { SchemeNameText.Text = "—"; SchemeIndexText.Text = ""; return; }
        SchemeNameText.Text = ProfileTitle(_cur);
        SchemeNameText.TextTrimming = TextTrimming.CharacterEllipsis;
        SchemeIndexText.Text = $"{_profiles.IndexOf(_cur) + 1}  /  {_profiles.Count}";
        var scheme = Profile.GtaLayouts.FirstOrDefault(x => x.Id == _cur.SchemeId)?.SchemeName ?? "Default";
        if (SchemeNameText.Parent is FrameworkElement box && box.Parent is Border border)
            border.ToolTip = _cur.LayoutId == GtaLayoutId.Custom
                ? $"{_cur.Name}: custom profile with {scheme} labels. Click to switch profile or change its labels; ◀ ▶ step through your profiles."
                : $"{scheme}: built-in scheme. Click to pick a profile; ◀ ▶ step through your profiles.";
    }

    // ================= Driver & Updates =================
    void RefreshDriverBadge()
    {
        bool ok = DriverHelper.IsViGEmInstalled();
        DriverBtn.Content = ok ? "✓ ViGEmBus Ready" : "⚠ Install ViGEmBus Driver";
        DriverBtn.Foreground = ok
            ? new SolidColorBrush(Color.FromRgb(0x3D, 0xDC, 0x97))
            : new SolidColorBrush(Color.FromRgb(0xFF, 0xC8, 0x57));
    }

    void DriverBtn_Click(object sender, RoutedEventArgs e)
    {
        bool missing = !DriverHelper.IsViGEmInstalled();
        new SystemSetupWindow(driverMissing: missing) { Owner = this }.ShowDialog();
        RefreshDriverBadge();
    }

    async void UpdateBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingUpdate != null)
        {
            new UpdateWindow(_pendingUpdate) { Owner = this }.ShowDialog();
            return;
        }
        await CheckForUpdatesAsync(silentIfUpToDate: false);
    }

    bool _checkingForUpdates;

    async Task CheckForUpdatesAsync(bool silentIfUpToDate, bool sharedPlayPreview = false)
    {
        if (_checkingForUpdates) return;
        _checkingForUpdates = true;
        bool preview = sharedPlayPreview || Updater.IsSharedPlayPreview;
        UpdateBtn.IsEnabled = false;
        UpdateStatusText.Text = preview ? "Checking for Shared Play preview updates..." : "Checking GitHub for updates...";

        try
        {
            var (rel, isNewer, err) = preview
                ? await Updater.CheckForSharedPlayPreviewAsync()
                : await Updater.CheckForUpdateAsync();
            ShowUpdateCheckResult(rel, isNewer, err, silentIfUpToDate, preview);
        }
        finally
        {
            _checkingForUpdates = false;
            UpdateBtn.IsEnabled = true;
        }
    }

    void ShowUpdateCheckResult(ReleaseInfo rel, bool isNewer, string err, bool silentIfUpToDate, bool preview)
    {
        if (err != null)
        {
            UpdateStatusText.Text = silentIfUpToDate ? "" : "Update check: " + err;
            if (!silentIfUpToDate)
                MessageBox.Show($"Could not check for updates from {AppSettings.Instance.GitHubRepo}:\n\n{err}",
                    "re-B.U.N.S Update Check", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (isNewer && rel != null)
        {
            if (preview && !Updater.IsSharedPlayPreview)
            {
                UpdateStatusText.Text = "";
                new UpdateWindow(rel) { Owner = this }.ShowDialog();
                return;
            }
            _pendingUpdate = rel;
            UpdateBtn.Content = $"⬇ Update to {rel.TagName}";
            UpdateBtn.Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x8A, 0x5A));
            UpdateBtn.BorderBrush = new SolidColorBrush(Color.FromRgb(0x3D, 0xDC, 0x97));
            UpdateStatusText.Text = $"New release {rel.TagName} available on GitHub!";
            new UpdateWindow(rel) { Owner = this }.ShowDialog();
        }
        else
        {
            UpdateStatusText.Text = "";
            if (!silentIfUpToDate)
                MessageBox.Show($"No newer {(preview ? "Shared Play preview" : "release")} is available for re-B.U.N.S ({Updater.CurrentVersionString}).",
                    "re-B.U.N.S is Up to Date", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    // ================= Tab 1: GTA 6 White Controller Schematic & 18 Callouts =================
    record PadSpot(PadTarget T, double X, double Y, double R, string Text, bool Rect = false);

    static readonly PadSpot[] Spots =
    {
        // positions measured on the GTA 6 controller art (pad_xbox.png drawn 360 wide at 360,185)
        new(PadTarget.LT, 445, 145, 16, "LT", true), new(PadTarget.RT, 635, 145, 16, "RT", true),
        new(PadTarget.LB, 435, 172, 15, "LB", true), new(PadTarget.RB, 645, 172, 15, "RB", true),
        new(PadTarget.Guide, 540, 220, 13, "❖"),
        new(PadTarget.Back, 515, 256, 8, "⧉"), new(PadTarget.Start, 565, 254, 8, "≡"),
        new(PadTarget.Y, 630, 232, 12, "Y"), new(PadTarget.X, 607, 255, 12, "X"),
        new(PadTarget.B, 653, 255, 12, "B"), new(PadTarget.A, 630, 279, 12, "A"),
        new(PadTarget.LS, 449, 256, 21, "L"), new(PadTarget.RS, 585, 309, 21, "R"),
        new(PadTarget.DUp, 494, 297, 8, "▲"), new(PadTarget.DDown, 494, 328, 8, "▼"),
        new(PadTarget.DLeft, 479, 312, 8, "◀"), new(PadTarget.DRight, 510, 312, 8, "▶"),
    };

    // PS5 DualSense: D-pad top-left, face buttons top-right, both sticks low and symmetric with the PS button
    // between them, Create / Options beside the touchpad.
    static readonly PadSpot[] PsSpots =
    {
        // positions measured on the GTA 6 controller art (pad_ps5.png drawn 360 wide at 360,185)
        new(PadTarget.LT, 445, 145, 16, "L2", true), new(PadTarget.RT, 635, 145, 16, "R2", true),
        new(PadTarget.LB, 435, 172, 15, "L1", true), new(PadTarget.RB, 645, 172, 15, "R1", true),
        new(PadTarget.Back, 455, 215, 8, "⧉"), new(PadTarget.Start, 623, 214, 8, "≡"),
        new(PadTarget.Guide, 540, 302, 9, "PS"),
        new(PadTarget.Y, 650, 228, 12, "△"), new(PadTarget.X, 625, 255, 12, "□"),
        new(PadTarget.B, 677, 255, 12, "○"), new(PadTarget.A, 650, 281, 12, "✕"),
        new(PadTarget.DUp, 429, 234, 11, "▲"), new(PadTarget.DDown, 429, 275, 11, "▼"),
        new(PadTarget.DLeft, 408, 255, 11, "◀"), new(PadTarget.DRight, 451, 255, 11, "▶"),
        new(PadTarget.LS, 483, 303, 22, "L"), new(PadTarget.RS, 596, 303, 22, "R"),
    };

    // small PS5 buttons show an arrow / icon instead of a long name (SHARE, ✚↑ ...)
    string SpotLabel(PadSpot s) => _controllerType == ControllerType.PlayStation && s.T is PadTarget.DUp or PadTarget.DDown or PadTarget.DLeft or PadTarget.DRight or PadTarget.Back or PadTarget.Start
        ? s.Text : ControllerNames.Glyph(s.T, _controllerType);

    PadSpot[] CurSpots => _controllerType == ControllerType.PlayStation ? PsSpots : Spots;
    ControllerType? _padBuiltFor;

    void BuildPad()
    {
        Pad.Children.Clear();
        _shapes.Clear();
        _calloutRows.Clear();

        // 1. The GTA 6 controls-screen palms (same layer for both controllers)
        Pad.Children.Add(PadImage("palms.png", 0, 0, 1080, 560));

        // 2. Top Center Header: "ON FOOT" + Vertical Pointer Line down to controller (centered at X = 540)
        _schematicHeaderText = new TextBlock
        {
            Text = "ON FOOT",
            FontSize = 22,
            FontWeight = FontWeights.ExtraBold,
            Foreground = Brushes.White
        };
        _schematicHeaderText.Measure(new Size(300, 50));
        Canvas.SetLeft(_schematicHeaderText, 540 - _schematicHeaderText.DesiredSize.Width / 2);
        Canvas.SetTop(_schematicHeaderText, 18);
        Pad.Children.Add(_schematicHeaderText);

        Pad.Children.Add(new Line
        {
            X1 = 540, Y1 = 54, X2 = 540, Y2 = 165,
            Stroke = new SolidColorBrush(Color.FromRgb(0xF6, 0x87, 0xB3)),
            StrokeThickness = 1.6
        });

        // 3. The GTA 6 controller art in the centre (360 wide, X centre = 540): Xbox Series or PS5 DualSense
        bool ps = _controllerType == ControllerType.PlayStation;
        _padBuiltFor = _controllerType;
        Pad.Children.Add(PadImage(ps ? "pad_ps5.png" : "pad_xbox.png", 360, 185, 360, double.NaN));

        // Controller buttons on the white controller
        _spotTexts.Clear();
        foreach (var s in CurSpots)
        {
            Shape sh = s.Rect
                ? new Rectangle { Width = s.R * 2.5, Height = s.R * 1.2, RadiusX = 5, RadiusY = 5 }
                : new Ellipse { Width = s.R * 2, Height = s.R * 2 };
            // shoulder buttons are hidden in the art: dark badges. The rest sit invisibly over the drawn buttons.
            sh.Fill = s.Rect ? DarkBtnFill : Brushes.Transparent;
            sh.Stroke = s.Rect ? DefStroke : Brushes.Transparent;
            sh.StrokeThickness = 1.5;
            sh.Cursor = System.Windows.Input.Cursors.Hand;
            sh.Tag = s.T;
            Canvas.SetLeft(sh, s.X - sh.Width / 2);
            Canvas.SetTop(sh, s.Y - sh.Height / 2);
            sh.MouseLeftButtonDown += (_, e) =>
            {
                Select(s.T);
                if (e.ClickCount == 2) BeginAddKeyForSelected();
            };
            Pad.Children.Add(sh);
            _shapes[s.T] = sh;

            var tb = new TextBlock
            {
                Text = SpotLabel(s),
                FontWeight = FontWeights.ExtraBold,
                FontSize = s.R >= 13 ? 11 : 8.5,
                Foreground = Brushes.White,
                IsHitTestVisible = false,
                Visibility = s.Rect ? Visibility.Visible : Visibility.Collapsed
            };
            tb.Measure(new Size(100, 100));
            Canvas.SetLeft(tb, s.X - tb.DesiredSize.Width / 2);
            Canvas.SetTop(tb, s.Y - tb.DesiredSize.Height / 2);
            Pad.Children.Add(tb);
            _spotTexts[s.T] = tb;
        }

        // Live stick deflection dots on the controller sticks
        _padLsDot = new Ellipse { Width = 8, Height = 8, Fill = OnFill, IsHitTestVisible = false };
        _padRsDot = new Ellipse { Width = 8, Height = 8, Fill = PinkFill, IsHitTestVisible = false };
        Pad.Children.Add(_padLsDot);
        Pad.Children.Add(_padRsDot);

        // 4. Build the 9 Left Callout Rows & 9 Right Callout Rows (345px wide each, plenty of space!)
        for (int i = 0; i < 9; i++)
        {
            double y = 74 + i * 48;
            BuildCalloutSlot(i, isLeft: true, x: 4, y: y, width: 345);
            BuildCalloutSlot(i, isLeft: false, x: 731, y: y, width: 345);
        }
    }

    static Image PadImage(string file, double x, double y, double w, double h)
    {
        var img = new Image
        {
            Source = new System.Windows.Media.Imaging.BitmapImage(new Uri($"pack://application:,,,/Pad/{file}")),
            Width = w, Stretch = Stretch.Uniform, IsHitTestVisible = false
        };
        if (!double.IsNaN(h)) img.Height = h;
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        Canvas.SetLeft(img, x);
        Canvas.SetTop(img, y);
        return img;
    }

    static readonly Brush PressedOverlay = new SolidColorBrush(Color.FromArgb(0x90, 0x3D, 0xDC, 0x97));

    void BuildCalloutSlot(int slotIdx, bool isLeft, double x, double y, double width)
    {
        var actionTxt = new TextBlock
        {
            FontSize = 14.5,
            FontWeight = FontWeights.ExtraBold,
            Foreground = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center
        };

        var keyBadgeTxt = new TextBlock
        {
            FontSize = 11,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x3D, 0xDC, 0x97)),
            VerticalAlignment = VerticalAlignment.Center
        };
        var keyPill = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(145, 0x1A, 0x0C, 0x24)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(150, 0x3D, 0xDC, 0x97)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6, 2, 6, 2),
            Margin = new Thickness(6, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = keyBadgeTxt
        };

        // Xbox Button Icon Badge with outer Hold Ring
        var iconGrid = new Grid { Width = 32, Height = 32, VerticalAlignment = VerticalAlignment.Center };
        iconGrid.Children.Add(new Ellipse
        {
            Width = 26, Height = 26,
            Fill = new SolidColorBrush(Color.FromRgb(0x1E, 0x16, 0x26)),
            Stroke = new SolidColorBrush(Color.FromArgb(200, 0xFF, 0xFF, 0xFF)),
            StrokeThickness = 1.3
        });
        var holdRing = new Ellipse
        {
            Width = 32, Height = 32,
            Stroke = Brushes.White,
            StrokeThickness = 2.2,
            StrokeDashArray = new DoubleCollection { 4, 1.5 },
            Visibility = Visibility.Collapsed
        };
        iconGrid.Children.Add(holdRing);
        var glyphTxt = new TextBlock
        {
            FontSize = 10.5,
            FontWeight = FontWeights.ExtraBold,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        iconGrid.Children.Add(glyphTxt);

        var rowPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = isLeft ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center
        };

        if (isLeft)
        {
            rowPanel.Children.Add(keyPill);
            rowPanel.Children.Add(actionTxt);
            iconGrid.Margin = new Thickness(10, 0, 0, 0);
            rowPanel.Children.Add(iconGrid);
        }
        else
        {
            iconGrid.Margin = new Thickness(0, 0, 10, 0);
            rowPanel.Children.Add(iconGrid);
            rowPanel.Children.Add(actionTxt);
            rowPanel.Children.Add(keyPill);
        }

        var fitBox = new Viewbox
        {
            Stretch = Stretch.Uniform,
            StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = isLeft ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Child = rowPanel
        };

        var rowBorder = new Border
        {
            Width = width,
            Height = 38,
            Background = Brushes.Transparent,
            BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(6, 2, 6, 2),
            Cursor = System.Windows.Input.Cursors.Hand,
            Child = fitBox
        };
        Canvas.SetLeft(rowBorder, x);
        Canvas.SetTop(rowBorder, y);

        var ui = new CalloutRowUI(slotIdx, isLeft, rowBorder, actionTxt, keyBadgeTxt, glyphTxt, holdRing);
        rowBorder.MouseEnter += (_, _) => ApplyCalloutRowColors(ui);
        rowBorder.MouseLeave += (_, _) => ApplyCalloutRowColors(ui);
        rowBorder.MouseLeftButtonDown += (_, e) =>
        {
            var spec = GetCalloutSpec(ui);
            if (spec != null)
            {
                Select(spec.Target);
                if (e.ClickCount == 2) BeginAddKeyForSelected();
            }
        };
        Pad.Children.Add(rowBorder);
        _calloutRows.Add(ui);
    }

    void ApplyCalloutRowColors(CalloutRowUI ui)
    {
        var spec = GetCalloutSpec(ui);
        bool isSelected = spec != null && spec.Target == _sel;
        bool isHovered = ui.RowBorder.IsMouseOver;

        if (isHovered || isSelected)
        {
            // GTA 6 white highlight bar -> dynamically switch text to dark so it is always high contrast!
            ui.RowBorder.Background = WhiteGrad;
            ui.RowBorder.BorderBrush = Brushes.White;
            ui.ActionText.Foreground = DarkInk;
            ui.HoldRing.Stroke = DarkInk;
        }
        else
        {
            ui.RowBorder.Background = Brushes.Transparent;
            ui.RowBorder.BorderBrush = Brushes.Transparent;
            ui.ActionText.Foreground = Brushes.White;
            ui.HoldRing.Stroke = Brushes.White;
        }
    }

    CalloutSpec GetCalloutSpec(CalloutRowUI ui)
    {
        // the game's labels for this profile's scheme in the previewed scenario
        var sideList = Profile.CalloutsFor(_cur?.SchemeId ?? GtaLayoutId.Default, _activeScenarioName)
            .Where(c => c.IsLeft == ui.IsLeft).ToArray();
        return ui.SlotIndex < sideList.Length ? sideList[ui.SlotIndex] : null;
    }

    // ================= Tab 3: Keyboard & Mouse Schematic =================
    record KeySpec(string Label, string Input, double W = 1.0);

    void BuildKeyboardAndMouse()
    {
        KbCanvas.Children.Clear();
        _kbCaps.Clear();

        var rows = new List<(double y, KeySpec[] keys)>
        {
            (18, new KeySpec[]
            {
                new("Esc","Escape",1.1), new("F1","F1"), new("F2","F2"), new("F3","F3"), new("F4","F4"),
                new("F5","F5"), new("F6","F6"), new("F7","F7"), new("F8","F8"),
                new("F9","F9"), new("F10","F10"), new("F11","F11"), new("F12","F12"),
                new("Del","Delete",1.1)
            }),
            (72, new KeySpec[]
            {
                new("`","Oemtilde"), new("1","D1"), new("2","D2"), new("3","D3"), new("4","D4"), new("5","D5"),
                new("6","D6"), new("7","D7"), new("8","D8"), new("9","D9"), new("0","D0"),
                new("-","OemMinus"), new("=","Oemplus"), new("Backspace","Back",1.9)
            }),
            (120, new KeySpec[]
            {
                new("Tab","Tab",1.45), new("Q","Q"), new("W","W"), new("E","E"), new("R","R"), new("T","T"),
                new("Y","Y"), new("U","U"), new("I","I"), new("O","O"), new("P","P"),
                new("[","OemOpenBrackets"), new("]","OemCloseBrackets"), new("\\","OemPipe",1.45)
            }),
            (168, new KeySpec[]
            {
                new("Caps","Capital",1.75), new("A","A"), new("S","S"), new("D","D"), new("F","F"), new("G","G"),
                new("H","H"), new("J","J"), new("K","K"), new("L","L"),
                new(";","OemSemicolon"), new("'","OemQuotes"), new("Enter","Return",2.15)
            }),
            (216, new KeySpec[]
            {
                new("L-Shift","LShiftKey",2.25), new("Z","Z"), new("X","X"), new("C","C"), new("V","V"),
                new("B","B"), new("N","N"), new("M","M"), new(",","Oemcomma"), new(".","OemPeriod"),
                new("/","OemQuestion"), new("R-Shift","RShiftKey",2.65)
            }),
            (264, new KeySpec[]
            {
                new("L-Ctrl","LControlKey",1.4), new("Win","LWin",1.25), new("L-Alt","LMenu",1.4),
                new("Space","Space",6.3),
                new("R-Alt","RMenu",1.4), new("R-Ctrl","RControlKey",1.4)
            })
        };

        const double unit = 44, gap = 4, startX = 14;
        foreach (var (y, keys) in rows)
        {
            double x = startX;
            foreach (var k in keys)
            {
                double w = k.W * unit + (k.W - 1) * gap;
                AddKeyCap(k.Label, k.Input, x, y, w, 44);
                x += w + gap;
            }
        }

        AddKeyCap("▲", "Up", 590, 326, 46, 40);
        AddKeyCap("◀", "Left", 540, 370, 46, 40);
        AddKeyCap("▼", "Down", 590, 370, 46, 40);
        AddKeyCap("▶", "Right", 640, 370, 46, 40);


        var mouseShell = new Border
        {
            Width = 220, Height = 320,
            Background = new SolidColorBrush(Color.FromRgb(0x2D, 0x16, 0x39)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x6D, 0x43, 0x7A)),
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(70, 70, 90, 90)
        };
        Canvas.SetLeft(mouseShell, 720);
        Canvas.SetTop(mouseShell, 24);
        KbCanvas.Children.Add(mouseShell);

        AddKeyCap("L-Click", "Mouse1", 732, 42, 88, 74);
        AddKeyCap("R-Click", "Mouse2", 840, 42, 88, 74);
        AddKeyCap("Whl ↑", "WheelUp", 804, 122, 52, 34);
        AddKeyCap("M-Click", "Mouse3", 804, 160, 52, 34);
        AddKeyCap("Whl ↓", "WheelDown", 804, 198, 52, 34);
        AddKeyCap("Mouse 5", "Mouse5", 730, 145, 64, 40);
        AddKeyCap("Mouse 4", "Mouse4", 730, 190, 64, 40);

        var moveBadge = new Border
        {
            Width = 176, Height = 64,
            Background = new SolidColorBrush(Color.FromRgb(0x3B, 0x1D, 0x47)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xF6, 0x87, 0xB3)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(8),
            Child = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = "MOUSE LOOK", FontSize = 10, FontWeight = FontWeights.Bold, Foreground = (Brush)FindResource("Accent"), HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = "→ Analog Look Stick", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0,2,0,0) }
                }
            }
        };
        Canvas.SetLeft(moveBadge, 742);
        Canvas.SetTop(moveBadge, 254);
        KbCanvas.Children.Add(moveBadge);
    }

    void AddKeyCap(string label, string input, double x, double y, double w, double h)
    {
        var top = new TextBlock
        {
            Text = label, FontSize = 11, FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        var map = new TextBlock
        {
            Text = "", FontSize = 10, FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x3D, 0xDC, 0x97)),
            HorizontalAlignment = HorizontalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(top);
        sp.Children.Add(map);

        var box = new Border
        {
            Width = w, Height = h,
            Background = UnmappedCapBg,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x55, 0x33, 0x64)),
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(2),
            Cursor = System.Windows.Input.Cursors.Hand,
            Child = sp
        };
        Canvas.SetLeft(box, x);
        Canvas.SetTop(box, y);
        box.MouseLeftButtonDown += (_, _) => SelectKeyCap(input);
        KbCanvas.Children.Add(box);
        _kbCaps.Add(new KbCap(input, box, top, map, InputNames.ToCode(input)));
    }

    void SelectKeyCap(string input)
    {
        _selKeyInput = input;
        RefreshKeyboardCaps();
        BuildKeyInspector();
    }

    // Which scenario the KEYBOARD & MOUSE tab shows and edits. "All" = the bindings used in every scenario.
    string _kbScenario = "On Foot";

    static bool IsGlobalScenario(string s) => string.IsNullOrEmpty(s) || s.Equals("All", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The bindings a key has in the selected scenario, the same way the engine picks them: the key's bindings for that
    /// scenario if it has any (they replace its "All" binding), otherwise its "All" bindings (Inherited = true).
    /// </summary>
    (List<Binding> Binds, bool Inherited, List<Binding> Replaced) KbBindsFor(string input)
    {
        var forKey = _cur.Bindings.Where(b => InputNames.SameKey(b.Input, input)).ToList();
        var global = forKey.Where(b => IsGlobalScenario(b.Scenario)).ToList();
        if (IsGlobalScenario(_kbScenario)) return (global, false, new());
        var own = forKey.Where(b => string.Equals(b.Scenario, _kbScenario, StringComparison.OrdinalIgnoreCase)).ToList();
        return own.Count > 0 ? (own, false, global) : (global, true, new());
    }

    void SetupKbScenarioCombo()
    {
        if (KbScenarioCombo == null || KbScenarioCombo.Items.Count > 0) return;
        foreach (var sc in AllScenarioOptions) KbScenarioCombo.Items.Add(sc == "All" ? "All Scenarios" : sc);
        KbScenarioCombo.SelectedItem = _kbScenario;
        UpdateKbScenarioHint();
        SetKbView(false);
    }

    void KbScenarioCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (KbScenarioCombo.SelectedItem is not string s) return;
        _kbScenario = s == "All Scenarios" ? "All" : s;
        UpdateKbScenarioHint();
        RefreshKeyboardCaps();
        BuildKeyInspector();
    }

    void UpdateKbScenarioHint()
    {
        if (KbScenarioHint == null) return;
        KbScenarioHint.Text = IsGlobalScenario(_kbScenario)
            ? "Used in every scenario unless that scenario binds the same key."
            : "Bright = bound here · dim = uses its All Scenarios bind.";
    }

    // KEYBINDS tab: Keyboard view (scenario picker + inspector + hotkeys) or Table view (every binding)
    void KbView_Click(object sender, RoutedEventArgs e) => SetKbView((sender as Button)?.Tag as string == "table");

    void SetKbView(bool table)
    {
        KbKeyboardView.Visibility = table ? Visibility.Collapsed : Visibility.Visible;
        KbTableView.Visibility = table ? Visibility.Visible : Visibility.Collapsed;
        foreach (var el in new FrameworkElement[] { KbScenarioLabel, KbScenarioCombo, KbScenarioHint }) el.Visibility = table ? Visibility.Collapsed : Visibility.Visible;
        var on = (Brush)FindResource("Accent");
        KbViewKeyboardBtn.BorderBrush = table ? null : on;
        KbViewTableBtn.BorderBrush = table ? on : null;
        KbViewKeyboardBtn.BorderThickness = KbViewTableBtn.BorderThickness = new Thickness(table ? 0 : 2);
        KbViewTableBtn.BorderThickness = new Thickness(table ? 2 : 0);
        if (table && ScenarioFilterCombo != null)
        {
            // open the table on the scenario picked in the keyboard view
            string want = IsGlobalScenario(_kbScenario) ? "All" : _kbScenario;
            if (ScenarioFilterCombo.Items.Contains(want)) ScenarioFilterCombo.SelectedItem = want;
        }
    }

    void RefreshKeyboardCaps()
    {
        if (_cur == null) return;
        foreach (var cap in _kbCaps)
        {
            var role = HotkeyRoleOf(cap.Input);
            if (role != null)
            {
                cap.MapText.Text = HotkeyBadge(role);
                cap.MapText.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xC8, 0x57));
                cap.Box.Background = new SolidColorBrush(Color.FromRgb(0x45, 0x2A, 0x20));
                cap.Box.BorderBrush = cap.Input == _selKeyInput ? SelStroke : new SolidColorBrush(Color.FromRgb(0xC8, 0x92, 0x2A));
                cap.Box.BorderThickness = new Thickness(cap.Input == _selKeyInput ? 2.5 : 1.5);
                continue;
            }
            var (all, inherited, _) = KbBindsFor(cap.Input);
            var binds = all.Where(b => b.Target != PadTarget.None).ToList();
            bool has = binds.Count > 0;
            // bound in this scenario: green; only the All Scenarios binding applies: same text, dimmer
            var green = inherited ? Color.FromRgb(0x2C, 0x8A, 0x66) : Color.FromRgb(0x3D, 0xDC, 0x97);
            cap.MapText.Text = has ? string.Join("+", binds.Select(b => InputNames.ShortTarget(b.Target, _controllerType))) : "—";
            cap.MapText.Foreground = has ? new SolidColorBrush(green) : (Brush)FindResource("Dim");
            cap.Box.Background = has && !inherited ? MappedCapBg : UnmappedCapBg;
            cap.Box.BorderBrush = cap.Input == _selKeyInput ? SelStroke : new SolidColorBrush(has ? green : Color.FromRgb(0x55, 0x33, 0x64));
            cap.Box.BorderThickness = new Thickness(cap.Input == _selKeyInput ? 2.5 : 1.5);
        }
    }

    void BuildKeyInspector()
    {
        KbInspectorPanel.Children.Clear();
        if (_cur == null || string.IsNullOrEmpty(_selKeyInput)) return;

        KbSelTitle.Text = InputNames.Pretty(_selKeyInput);
        var selRole = HotkeyRoleOf(_selKeyInput);
        if (selRole == "Lock / Unlock")
        {
            KbSelSub.Text = $"{LockKeysText()} reserved as the global Lock / Unlock toggle while the virtual controller is running. Change it in the Hotkeys panel below the keyboard.";
            return;
        }
        if (selRole != null)
        {
            string what = selRole == "Stop" ? "Stop hotkey" : selRole + " scenario hotkey";
            KbSelSub.Text = $"{InputNames.Pretty(_selKeyInput)} is the {what}. Change it in the Hotkeys panel below the keyboard.";
            return;
        }

        var (binds, inherited, replaced) = KbBindsFor(_selKeyInput);
        string scName = IsGlobalScenario(_kbScenario) ? "All Scenarios" : _kbScenario;
        string key = InputNames.Pretty(_selKeyInput);
        KbSelSub.Text = binds.Count == 0
            ? $"Nothing bound in {scName} yet. Add one below (you can even bind one action on Single Tap and a different action on Long Hold or Double Tap!):"
            : inherited
                ? $"{key} has no {scName} binding, so it uses its All Scenarios binding below (editing it changes every scenario). Add an action to give {key} its own {scName} binding:"
                : $"{binds.Count} controller action(s) bound to {key} in {scName}:";
        if (replaced.Count > 0)
            KbSelSub.Text += $"\n(Replaces the All Scenarios binding {string.Join(" + ", replaced.Select(r => InputNames.ShortTarget(r.Target, _controllerType)))} while in {scName}.)";

        foreach (var b in binds)
        {
            var card = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x0E, 0x26)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x5A, 0x33, 0x66)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10),
                Margin = new Thickness(0, 0, 0, 8)
            };
            var sp = new StackPanel();

            var topRow = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var delBtn = new Button { Content = "✕", Padding = new Thickness(8, 2, 8, 2) };
            delBtn.Click += (_, _) => { _cur.Bindings.Remove(b); Changed(); BuildKeyInspector(); };
            DockPanel.SetDock(delBtn, Dock.Right);
            topRow.Children.Add(delBtn);

            var cbTarget = new ComboBox
            {
                ItemsSource = PadTargets.Bindable,
                SelectedItem = b.Target,
                Width = 165,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            cbTarget.SelectionChanged += (_, _) => { if (cbTarget.SelectedItem is PadTarget pt) { b.Target = pt; Changed(); } };
            topRow.Children.Add(cbTarget);
            sp.Children.Add(topRow);

            var actRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 4) };
            actRow.Children.Add(new TextBlock { Text = "When Key: ", Width = 72, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("Dim"), FontSize = 11.5 });
            var cbAct = new ComboBox { ItemsSource = Enum.GetValues<KeyActivator>(), SelectedItem = b.Activator, Width = 120 };
            cbAct.SelectionChanged += (_, _) => { if (cbAct.SelectedItem is KeyActivator ka) { b.Activator = ka; Changed(); } };
            actRow.Children.Add(cbAct);
            sp.Children.Add(actRow);

            var modeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 4) };
            modeRow.Children.Add(new TextBlock { Text = "Output: ", Width = 72, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("Dim"), FontSize = 11.5 });
            var cbMode = new ComboBox { ItemsSource = Enum.GetValues<BindMode>(), SelectedItem = b.Mode, Width = 120 };
            cbMode.SelectionChanged += (_, _) => { if (cbMode.SelectedItem is BindMode bm) { b.Mode = bm; Changed(); } };
            modeRow.Children.Add(cbMode);
            sp.Children.Add(modeRow);

            var noteBox = new TextBox { Text = b.Note ?? "", Margin = new Thickness(0, 4, 0, 0) };
            noteBox.TextChanged += (_, _) => { b.Note = noteBox.Text; SyncProfile(); };
            sp.Children.Add(noteBox);

            card.Child = sp;
            KbInspectorPanel.Children.Add(card);
        }

        foreach (var issue in BindingCheck.Run(_cur, _selKeyInput))
            KbInspectorPanel.Children.Add(new TextBlock
            {
                Text = (issue.Serious ? "⚠ " : "ℹ ") + issue.Text, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 0, 0, 6),
                Foreground = new SolidColorBrush(issue.Serious ? Color.FromRgb(0xFF, 0xC8, 0x57) : Color.FromRgb(0x9A, 0xA8, 0xC0))
            });

        var addBtn = new Button
        {
            Content = $"＋ Add {scName} Action to {key}",
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 4, 0, 0)
        };
        addBtn.Click += (_, _) =>
        {
            _cur.Bindings.Add(new Binding { Input = _selKeyInput, Target = PadTarget.A, Scenario = IsGlobalScenario(_kbScenario) ? "All" : _kbScenario });
            Changed();
            BuildKeyInspector();
        };
        KbInspectorPanel.Children.Add(addBtn);
    }

    // ================= Refresh GTA 6 Controller Schematic & Inspector =================
    static bool IsAllScenario(Binding b) => string.IsNullOrEmpty(b.Scenario) || b.Scenario.Equals("All", StringComparison.OrdinalIgnoreCase);

    /// <summary>The binds that work in the previewed scenario, by the engine's rule: a key bound in the scenario
    /// replaces that key's "All Scenarios" bind.</summary>
    List<Binding> ScenarioBinds()
    {
        if (_cur == null) return new();
        var sc = _activeScenarioName ?? "On Foot";
        var own = _cur.Bindings.Where(b => !IsAllScenario(b) && b.Scenario.Equals(sc, StringComparison.OrdinalIgnoreCase)).ToList();
        // by key code like the engine: "Oem3" and "Oemtilde" are the same key
        var ownKeys = new HashSet<int>(own.Select(b => InputNames.ToCode(b.Input)));
        return own.Concat(_cur.Bindings.Where(b => IsAllScenario(b) && !ownKeys.Contains(InputNames.ToCode(b.Input)))).ToList();
    }

    static readonly PadTarget[] LStickDirs = { PadTarget.LStickUp, PadTarget.LStickLeft, PadTarget.LStickDown, PadTarget.LStickRight };
    static readonly PadTarget[] RStickDirs = { PadTarget.RStickUp, PadTarget.RStickLeft, PadTarget.RStickDown, PadTarget.RStickRight };

    /// <summary>The stick callouts (MOVE / LOOK) stand for all 4 directions of their stick.</summary>
    static PadTarget[] CalloutTargets(PadTarget t) => t switch
    {
        PadTarget.LStickUp => LStickDirs,
        PadTarget.RStickUp => RStickDirs,
        _ => new[] { t }
    };

    bool MouseDrivesCallout(PadTarget t) =>
        _cur != null && ((t == PadTarget.RStickUp && _cur.Mouse.Stick == MouseStick.Right) ||
                         (t == PadTarget.LStickUp && _cur.Mouse.Stick == MouseStick.Left));

    string GetKeysSummaryForTarget(PadTarget t)
    {
        if (_cur == null) return "—";
        var binds = ScenarioBinds();
        var targets = CalloutTargets(t);
        if (targets.Length == 4)
        {
            var dirKeys = targets.Select(d => binds.FirstOrDefault(b => b.Target == d)?.Input).ToArray();
            if (dirKeys.SequenceEqual(new[] { "W", "A", "S", "D" })) return "W A S D";
            if (MouseDrivesCallout(t)) return "Mouse";
        }

        var keys = binds.Where(b => targets.Contains(b.Target)).Select(b =>
        {
            string k = InputNames.Pretty(b.Input);
            return b.Activator switch
            {
                KeyActivator.SingleTap => $"{k}(Tap)",
                KeyActivator.LongHold => $"{k}(Hold)",
                KeyActivator.DoubleTap => $"{k}(2x)",
                _ => k
            };
        }).Distinct().ToList();
        return keys.Count == 0 ? "—" : string.Join(" / ", keys.Take(3));
    }

    /// <summary>A callout's labels are the game's own for the scheme + scenario (see Profile.CalloutsFor). The row is dimmed
    /// when nothing is bound to that button in this scenario.</summary>
    (string Tap, string Hold, bool Unbound) CalloutLabels(CalloutSpec spec)
    {
        var targets = CalloutTargets(spec.Target);
        bool bound = ScenarioBinds().Any(b => targets.Contains(b.Target)) || (targets.Length == 4 && MouseDrivesCallout(spec.Target));
        return (spec.TapLabel, spec.HoldLabel, !bound);
    }

    void RefreshPadLabels()
    {
        // Xbox <-> PlayStation (button or profile switch): redraw the controller in the other shape
        if (_padBuiltFor != null && _padBuiltFor != _controllerType) BuildPad();
        UpdateSchemeHeader();

        if (_schematicHeaderText != null)
        {
            _schematicHeaderText.Text = _previewCategory + (_controllerType == ControllerType.PlayStation ? "  ·  PLAYSTATION" : "  ·  XBOX");
            _schematicHeaderText.Measure(new Size(400, 50));
            Canvas.SetLeft(_schematicHeaderText, 540 - _schematicHeaderText.DesiredSize.Width / 2);
        }

        foreach (var (t, tb) in _spotTexts)
        {
            var s = CurSpots.FirstOrDefault(x => x.T == t);
            tb.Text = s != null ? SpotLabel(s) : ControllerNames.Glyph(t, _controllerType);
            tb.Measure(new Size(100, 100));
            if (s != null) Canvas.SetLeft(tb, s.X - tb.DesiredSize.Width / 2);
        }

        // Update all 18 GTA 6 Callout rows
        foreach (var ui in _calloutRows)
        {
            var spec = GetCalloutSpec(ui);
            // scenarios use fewer buttons than On Foot (Melee has 8): hide the spare rows
            ui.RowBorder.Visibility = spec == null ? Visibility.Collapsed : Visibility.Visible;
            if (spec == null) continue;

            // long PS names (SHARE / OPT) don't fit the round callout badge: use the button's icon
            var badge = ControllerNames.Glyph(spec.Target, _controllerType);
            if (badge.Length > 3) badge = CurSpots.FirstOrDefault(x => x.T == spec.Target)?.Text ?? badge;
            ui.GlyphText.Text = badge;
            bool showHoldRing = false;
            string label;
            var (tapLabel, holdLabel, unbound) = CalloutLabels(spec);
            spec = spec with { TapLabel = tapLabel, HoldLabel = holdLabel };
            ui.RowBorder.Opacity = unbound ? 0.45 : 1.0;

            if (spec.HoldLabel == null)
            {
                label = spec.TapLabel;
            }
            else if (spec.TapLabel == null)
            {
                label = $"◎ {spec.HoldLabel}"; // hold-only (e.g. Partner Menu)
                showHoldRing = true;
            }
            else
            {
                switch (_holdView)
                {
                    case SchematicHoldView.TapOnly:
                        label = spec.TapLabel;
                        break;
                    case SchematicHoldView.HoldOnly:
                        label = spec.HoldLabel;
                        showHoldRing = true;
                        break;
                    case SchematicHoldView.TapAndHold:
                    default:
                        label = $"{spec.TapLabel}  /  ◎ {spec.HoldLabel}";
                        showHoldRing = true;
                        break;
                }
            }

            ui.ActionText.Text = ControllerNames.FormatLabel(label, _controllerType);
            ui.HoldRing.Visibility = showHoldRing ? Visibility.Visible : Visibility.Collapsed;
            ui.KeyBadgeText.Text = GetKeysSummaryForTarget(spec.Target);
            ApplyCalloutRowColors(ui);
        }

        foreach (var (t, sh) in _shapes)
        {
            sh.Stroke = t == _sel ? SelStroke : sh is Rectangle ? DefStroke : Brushes.Transparent;
            sh.StrokeThickness = t == _sel ? 2.8 : 1.5;
        }

        RefreshKeyboardCaps();

        // Populate bottom-left inspector for selected controller action
        SelKeys.Items.Clear();
        AddKeyBtn.IsEnabled = _sel != PadTarget.None && _cur != null;
        if (_sel == PadTarget.None || _cur == null) return;

        var curId = _cur.SchemeId;
        var matchSpec = Profile.CalloutsFor(curId, _activeScenarioName).FirstOrDefault(c => c.Target == _sel);
        var glyph = ControllerNames.Glyph(_sel, _controllerType);

        SelName.Text = matchSpec != null
            ? ControllerNames.FormatLabel(matchSpec.HoldLabel != null ? (matchSpec.TapLabel == null ? $"◎ {matchSpec.HoldLabel}  [{glyph}]" : $"{matchSpec.TapLabel}  /  ◎ {matchSpec.HoldLabel}  [{glyph}]") : $"{matchSpec.TapLabel}  [{glyph}]", _controllerType)
            : $"Controller: {ControllerNames.ButtonName(_sel, _controllerType)}";

        var matching = _cur.Bindings.Where(b => b.Target == _sel).ToList();
        SelSub.Text = matchSpec?.HoldLabel != null && matchSpec.TapLabel != null
            ? ControllerNames.FormatLabel($"Tap key = {matchSpec.TapLabel}  ·  Hold key = {matchSpec.HoldLabel} (or bind a dedicated Double-Tap / Long-Hold key below):", _controllerType)
            : $"{matching.Count} keyboard/mouse binding(s) assigned:";

        foreach (var b in matching)
        {
            var rowBorder = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x0E, 0x26)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x5A, 0x33, 0x66)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 3, 6, 3),
                Margin = new Thickness(0, 0, 0, 4)
            };
            var row = new DockPanel();
            var del = new Button { Content = "✕", Padding = new Thickness(6, 1, 6, 1), FontSize = 10.5 };
            del.Click += (_, _) => { _cur.Bindings.Remove(b); Changed(); };
            DockPanel.SetDock(del, Dock.Right);
            row.Children.Add(del);

            var cbAct = new ComboBox
            {
                ItemsSource = Enum.GetValues<KeyActivator>(),
                SelectedItem = b.Activator,
                Width = 92,
                FontSize = 11,
                Margin = new Thickness(4, 0, 4, 0)
            };
            cbAct.SelectionChanged += (_, _) =>
            {
                if (cbAct.SelectedItem is KeyActivator ka)
                {
                    b.Activator = ka;
                    if (ka == KeyActivator.DoubleTap && b.Mode == BindMode.Hold)
                        b.Mode = BindMode.HoldPulse;
                    Changed();
                }
            };
            DockPanel.SetDock(cbAct, Dock.Right);
            row.Children.Add(cbAct);

            row.Children.Add(new TextBlock
            {
                Text = InputNames.Pretty(b.Input) + (b.Mode == BindMode.HoldPulse ? " [◎ 650ms]" : ""),
                VerticalAlignment = VerticalAlignment.Center,
                FontWeight = FontWeights.Bold,
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(0x3D, 0xDC, 0x97))
            });
            rowBorder.Child = row;
            SelKeys.Items.Add(rowBorder);
        }
    }

    void Select(PadTarget t) { _sel = t; RefreshPadLabels(); }

    void AddKey_Click(object sender, RoutedEventArgs e) => BeginAddKeyForSelected();

    void BeginAddKeyForSelected()
    {
        if (_sel == PadTarget.None || _cur == null) return;
        var target = _sel;
        AddKeyBtn.Content = "PRESS ANY KEY OR MOUSE…";
        int actIdx = NewBindActCombo.SelectedIndex;
        var act = actIdx switch
        {
            1 => KeyActivator.SingleTap,
            2 => KeyActivator.LongHold,
            3 => KeyActivator.DoubleTap,
            _ => KeyActivator.Regular
        };
        var mode = act switch
        {
            KeyActivator.SingleTap => BindMode.TapPulse,
            KeyActivator.LongHold => BindMode.HoldPulse,
            KeyActivator.DoubleTap => BindMode.HoldPulse,
            _ => BindMode.Hold
        };
        _engine.Capture = name => Dispatcher.BeginInvoke(() =>
        {
            _cur.Bindings.Add(new Binding { Input = name, Target = target, Activator = act, Mode = mode });
            AddKeyBtn.Content = "＋ BIND KEY / MOUSE";
            Changed();
        });
    }

    static readonly string[] AllScenarioOptions =
    {
        "All", "On Foot", "Land / Water Vehicles", "Melee", "Aiming", "Aircraft", "Bicycle", "Swimming", "Parachute"
    };

    // ================= Tab 4: All Bindings Grid =================
    void BuildGrid()
    {
        if (ScenarioFilterCombo != null)
        {
            ScenarioFilterCombo.Items.Clear();
            ScenarioFilterCombo.Items.Add("Every binding");
            foreach (var sc in AllScenarioOptions) ScenarioFilterCombo.Items.Add(sc);
            ScenarioFilterCombo.SelectedIndex = 0;
        }

        var keyCol = new DataGridTemplateColumn { Header = "Key / Mouse Input", Width = 155 };
        var f = new FrameworkElementFactory(typeof(Button));
        f.SetBinding(ContentProperty, new WBinding("Input") { Converter = new PrettyConv() });
        f.SetValue(PaddingProperty, new Thickness(8, 3, 8, 3));
        f.SetValue(MarginProperty, new Thickness(4, 2, 4, 2));
        f.SetValue(FontWeightProperty, FontWeights.Bold);
        f.AddHandler(Button.ClickEvent, new RoutedEventHandler(CaptureCell_Click));
        keyCol.CellTemplate = new DataTemplate { VisualTree = f };
        Grid.Columns.Add(keyCol);
        Grid.Columns.Add(new DataGridComboBoxColumn
        {
            Header = "Scenario", Width = 160, ItemsSource = AllScenarioOptions,
            SelectedItemBinding = new WBinding("Scenario") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }
        });
        Grid.Columns.Add(new DataGridComboBoxColumn
        {
            Header = "Controller Button", Width = 145, ItemsSource = PadTargets.Bindable,
            SelectedItemBinding = new WBinding("Target") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }
        });
        Grid.Columns.Add(new DataGridComboBoxColumn
        {
            Header = "Key Activator (Tap / Hold / 2x)", Width = 195, ItemsSource = Enum.GetValues<KeyActivator>(),
            SelectedItemBinding = new WBinding("Activator") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }
        });
        Grid.Columns.Add(new DataGridComboBoxColumn
        {
            Header = "Output Mode", Width = 130, ItemsSource = Enum.GetValues<BindMode>(),
            SelectedItemBinding = new WBinding("Mode") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }
        });
        Grid.Columns.Add(new DataGridTextColumn { Header = "Amount %", Width = 80, Binding = new WBinding("Amount") });
        Grid.Columns.Add(new DataGridTextColumn { Header = "GTA 6 Action / Note", Width = new DataGridLength(1, DataGridLengthUnitType.Star), Binding = new WBinding("Note") });
        var hdr = new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader));
        hdr.Setters.Add(new Setter(BackgroundProperty, new SolidColorBrush(Color.FromRgb(0x35, 0x1B, 0x42))));
        hdr.Setters.Add(new Setter(ForegroundProperty, FindResource("Accent")));
        hdr.Setters.Add(new Setter(FontWeightProperty, FontWeights.Bold));
        hdr.Setters.Add(new Setter(PaddingProperty, new Thickness(8, 6, 8, 6)));
        Grid.ColumnHeaderStyle = hdr;
    }

    void ScenarioFilterCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => ApplyBindingsFilter();

    void FilterBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyBindingsFilter();

    void ApplyBindingsFilter()
    {
        if (_cur == null) return;
        string q = FilterBox?.Text.Trim() ?? "";
        string scFilter = ScenarioFilterCombo?.SelectedItem as string ?? "Every binding";

        IEnumerable<Binding> list = _cur.Bindings;
        if (scFilter == "All")
            list = list.Where(b => IsGlobalScenario(b.Scenario));
        else if (scFilter != "Every binding")
        {
            list = list.Where(b =>
                string.IsNullOrEmpty(b.Scenario) ||
                b.Scenario.Equals("All", StringComparison.OrdinalIgnoreCase) ||
                b.Scenario.Equals(scFilter, StringComparison.OrdinalIgnoreCase));
        }
        if (!string.IsNullOrEmpty(q))
        {
            list = list.Where(b =>
                InputNames.Pretty(b.Input).Contains(q, StringComparison.OrdinalIgnoreCase) ||
                b.Input.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                b.Target.ToString().Contains(q, StringComparison.OrdinalIgnoreCase) ||
                b.Activator.ToString().Contains(q, StringComparison.OrdinalIgnoreCase) ||
                (b.Scenario ?? "").Contains(q, StringComparison.OrdinalIgnoreCase) ||
                (b.Note ?? "").Contains(q, StringComparison.OrdinalIgnoreCase));
        }
        Grid.ItemsSource = list.ToList();
    }

    class PrettyConv : IValueConverter
    {
        public object Convert(object v, Type t, object p, System.Globalization.CultureInfo c)
        {
            var s = v as string ?? "";
            return string.IsNullOrEmpty(s) ? "[Click to Bind]" : InputNames.Pretty(s);
        }
        public object ConvertBack(object v, Type t, object p, System.Globalization.CultureInfo c) => throw new NotSupportedException();
    }

    void CaptureCell_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.DataContext is not Binding b) return;
        var btn = (Button)sender;
        btn.Content = "Press key…";
        _engine.Capture = name => Dispatcher.BeginInvoke(() => { b.Input = name; Changed(); });
    }

    void AddBinding_Click(object s, RoutedEventArgs e)
    {
        if (_cur == null) return;
        FilterBox.Text = "";
        string sc = ScenarioFilterCombo?.SelectedItem as string ?? _activeScenarioName;
        if (sc == "Every binding") sc = _activeScenarioName;
        var b = new Binding { Input = "", Target = PadTarget.A, Scenario = sc };
        _cur.Bindings.Add(b);
        ApplyBindingsFilter();
        Changed();
        Grid.SelectedItem = b;
        Grid.ScrollIntoView(b);
    }

    void RemoveBinding_Click(object s, RoutedEventArgs e)
    {
        foreach (var b in Grid.SelectedItems.OfType<Binding>().ToList()) _cur.Bindings.Remove(b);
        FilterBox_TextChanged(null, null);
        Changed();
    }

    // ================= Tab 2 & Tab 5: Controller/Mouse & Updates Panels =================
    // ================= Hotkeys panel (KEYBOARD & MOUSE tab) =================
    string _hkMsg = "";


    void HkApply()
    {
        var s = AppSettings.Instance;
        s.Save();
        _engine.ReloadHotkeys();
        BuildHotkeysPanel();

        RefreshFooter();
        RefreshKeyboardCaps();
        BuildKeyInspector();
    }

    void BuildHotkeysPanel()
    {
        if (HotkeysPanel == null) return;
        var s = AppSettings.Instance;
        var root = new StackPanel();
        root.Children.Add(new TextBlock { Text = "HOTKEYS  (work in every scenario)", Foreground = (Brush)FindResource("Accent"), FontWeight = FontWeights.Bold, FontSize = 11, Margin = new Thickness(0, 0, 0, 4) });

        var wrap = new WrapPanel();
        root.Children.Add(wrap);

        var clashes = new List<string>();
        void AddItem(string label, bool isStop, bool isLock, Func<string> get, Action<string> set, bool allowMouse = false, string tip = null)
        {
            var k = get();
            var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 4) };
            item.Children.Add(new TextBlock { Text = label, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) });
            string text = isLock ? LockButtonText()
                : !IsKeySet(k) ? "None"
                : (isStop && s.StopRequiresCtrlAlt ? "Ctrl + Alt + " : "") + HkName(k);
            var keyBtn = new Button { Content = text, MinWidth = 64, FontSize = 11, Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(0, 0, 3, 0) };
            if (tip != null) { item.ToolTip = tip; }
            var clr = new Button { Content = "✕", FontSize = 10.5, Padding = new Thickness(5, 1, 5, 1), ToolTip = "Clear (disable this hotkey)" };
            keyBtn.Click += (_, _) =>
            {
                keyBtn.Content = allowMouse ? "Press a key or mouse button… (Esc = cancel)" : "Press a key… (Esc = cancel)";
                _engine.Capture = name => Dispatcher.BeginInvoke(() =>
                {
                    if (name == "Escape") { _hkMsg = ""; BuildHotkeysPanel(); return; }
                    int code = InputNames.ToCode(name);
                    if (allowMouse ? (code <= 3 || code >= 0x1000) : (code <= 6 || code >= 0x1000))
                    {
                        _hkMsg = "Mouse buttons and wheel can't be used as hotkeys — pick a keyboard key.";
                        BuildHotkeysPanel();
                        return;
                    }
                    _hkMsg = "";
                    set(name);
                    if (isLock) s.LockAlsoWindowsKey = false;
                    HkApply();
                });
            };
            clr.Click += (_, _) =>
            {
                _engine.Capture = null;
                _hkMsg = "";
                set("");
                if (isLock) s.LockAlsoWindowsKey = false;
                HkApply();
            };
            item.Children.Add(keyBtn);
            item.Children.Add(clr);
            wrap.Children.Add(item);

            bool bound = _cur != null && _cur.Bindings.Any(b => b.Target != PadTarget.None && (
                (IsKeySet(k) && InputNames.SameKey(b.Input, k)) ||
                (isLock && IsWinKeyName(b.Input) && (s.LockAlsoWindowsKey || IsWinKeyName(k)))));
            if (bound) clashes.Add(label);
        }
        AddItem("On Foot", false, false, () => s.HotkeyOnFoot, v => s.HotkeyOnFoot = v);
        AddItem("Vehicles", false, false, () => s.HotkeyVehicles, v => s.HotkeyVehicles = v);
        AddItem("Melee", false, false, () => s.HotkeyMelee, v => s.HotkeyMelee = v);
        AddItem("Aiming", false, false, () => s.HotkeyAiming, v => s.HotkeyAiming = v);
        AddItem("Bicycle", false, false, () => s.HotkeyBicycle, v => s.HotkeyBicycle = v);
        AddItem("Aircraft", false, false, () => s.HotkeyAircraft, v => s.HotkeyAircraft = v);
        AddItem("Lock / Unlock", false, true, () => s.HotkeyLock, v => s.HotkeyLock = v);
        AddItem("Stop", true, false, () => s.HotkeyStop, v => s.HotkeyStop = v);
        AddItem("Map controls", false, false, () => s.HotkeyMap, v => s.HotkeyMap = v,
            tip: "With the map open, press once to enable mouse pan and wheel zoom. Press again to return to normal controls.");
        AddItem("Stick hold", false, false, () => s.HotkeyStickHold, v => s.HotkeyStickHold = v, allowMouse: true,
            tip: "While held, the mouse moves the stick like your thumb and it stays there instead of springing back to centre.\n" +
                 "Hotwiring: hold it and move the mouse down. Key cloner: hold it and move the mouse in circles.");
        if (s.WeaponWheelKeys)
        {
            string[] slotNames = { "top", "top-right", "right", "bottom-right", "bottom", "bottom-left", "left", "top-left" };
            for (int i = 0; i < 8; i++)
            {
                int slot = i;
                AddItem($"Wheel slot {slot + 1}", false, false,
                    () => { var k = s.WeaponWheelSlotKeys ?? AppSettings.DefaultWheelKeys(); return slot < k.Length ? k[slot] : ""; },
                    v =>
                    {
                        var k = (s.WeaponWheelSlotKeys ?? AppSettings.DefaultWheelKeys()).ToArray();
                        if (k.Length < 8) Array.Resize(ref k, 8);
                        k[slot] = v; s.WeaponWheelSlotKeys = k;
                    },
                    tip: $"Picks the {slotNames[slot]} slot of the Loadout (weapon) wheel.");
            }
        }

        string warn = _hkMsg;
        if (string.IsNullOrEmpty(warn) && clashes.Count > 0)
            warn = $"{string.Join(", ", clashes)}: also bound in this profile — the hotkey takes priority.";
        if (!string.IsNullOrEmpty(warn))
            root.Children.Add(new TextBlock { Text = warn, FontSize = 11, Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xC8, 0x57)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 3) });

        var bottom = new WrapPanel();
        var stopChk = new CheckBox { Content = "Stop key requires Ctrl + Alt", IsChecked = s.StopRequiresCtrlAlt, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        stopChk.Click += (_, _) => { s.StopRequiresCtrlAlt = stopChk.IsChecked == true; HkApply(); };
        var reset = new Button { Content = "Reset hotkeys to defaults", FontSize = 11, Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(0, 0, 14, 0) };
        reset.Click += (_, _) => { _engine.Capture = null; _hkMsg = ""; s.ResetHotkeys(); HkApply(); };
        var wheelChk = new CheckBox
        {
            Content = "Weapon wheel slot keys", IsChecked = s.WeaponWheelKeys, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0),
            ToolTip = "Keys that pick a Loadout wheel slot (1-8 by default; change them in the Wheel slot boxes): slot 1 = top, then clockwise.\n" +
                      "The wheel button (LB, or RB in the Left-Handed layout) is held while the look stick points at the slot, then released."
        };
        wheelChk.Click += (_, _) => { s.WeaponWheelKeys = wheelChk.IsChecked == true; HkApply(); };
        bottom.Children.Add(stopChk);
        bottom.Children.Add(wheelChk);
        bottom.Children.Add(reset);
        bottom.Children.Add(new TextBlock { Text = "Ctrl + Alt + Delete always stops the pad.", FontSize = 11, Foreground = (Brush)FindResource("Dim"), VerticalAlignment = VerticalAlignment.Center });
        root.Children.Add(bottom);

        HotkeysPanel.Child = root;
    }

    string _settingsCat = "Aiming";

    void BuildSettings()
    {
        var sp = SettingsPanel;
        sp.Children.Clear();
        UpdatesPanel.Children.Clear();
        if (_cur == null) return;
        var p = _cur;

        var cards = new List<(string Cat, Border Box)>();
        static string CatOf(string t) => t switch
        {
            "MOUSE AIMING" => "Aiming",
            "GAME WINDOW" or "AUTOMATIC SCENARIO SWITCHING" => "Game",
            "BUTTON PROMPT OVERLAY" or "LABEL LOOK" => "Overlay",
            "XBOX STREAM PICTURE" => "Stream",
            "SETUP" or "BINDING CHECK" => "Tools",
            _ => t.StartsWith("DRIVING") || t == "GUN FEEL" ? "Feel" : "Other"
        };

        Border Card(StackPanel host, string title, out StackPanel body)
        {
            body = new StackPanel();
            var b = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x2A, 0x14, 0x35)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x6D, 0x43, 0x7A)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(16),
                Margin = new Thickness(0, 0, 0, 14),
                Child = body
            };
            body.Children.Add(new TextBlock
            {
                Text = title, FontWeight = FontWeights.ExtraBold, FontSize = 14,
                Foreground = (Brush)FindResource("Accent"), Margin = new Thickness(0, 0, 0, 10)
            });
            host.Children.Add(b);
            if (host == sp) cards.Add((CatOf(title), b));
            return b;
        }

        TextBlock Label(string text, double top = 0) => new()
        {
            Text = text, FontSize = 12, Foreground = (Brush)FindResource("Dim"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 4)
        };

        // Mouse aiming (this profile)
        Card(sp, "MOUSE AIMING", out var c2);
        c2.Children.Add(Label("Stick the mouse moves (Right for most layouts, Left for Left-Handed)"));
        var st = new ComboBox
        {
            ItemsSource = Enum.GetValues<MouseStick>(), SelectedItem = p.Mouse.Stick,
            Width = 180, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8)
        };
        st.SelectionChanged += (_, _) => { p.Mouse.Stick = (MouseStick)st.SelectedItem; Changed(); };
        c2.Children.Add(st);

        AddSliderStep(c2, "Horizontal sensitivity", 1, 60, p.Mouse.SensitivityX, v => p.Mouse.SensitivityX = v, 0.1);
        AddSliderStep(c2, "Vertical sensitivity", 1, 60, p.Mouse.SensitivityY, v => p.Mouse.SensitivityY = v, 0.1);
        Action redrawCurve = null;
        AddSlider(c2, "Anti-deadzone % — skips the game's stick deadzone (0 if GTA's deadzone is 0; lower it if small moves overshoot)", 0, 60, p.Mouse.AntiDeadzone, v => { p.Mouse.AntiDeadzone = v; redrawCurve?.Invoke(); });
        AddSliderStep(c2, "Response curve — 1 = linear, below 1 = faster start, above 1 = finer small moves", 0.3, 3.0, p.Mouse.Curve, v => { p.Mouse.Curve = v; redrawCurve?.Invoke(); }, 0.05);
        var curveCv = new Canvas { Width = 200, Height = 100, Background = new SolidColorBrush(Color.FromRgb(0x14, 0x0A, 0x1A)) };
        redrawCurve = () =>
        {
            curveCv.Children.Clear();
            curveCv.Children.Add(new System.Windows.Shapes.Line { X1 = 0, Y1 = 100, X2 = 200, Y2 = 0, Stroke = new SolidColorBrush(Color.FromRgb(0x55, 0x33, 0x64)), StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 3, 3 } });
            double ad = Math.Clamp(p.Mouse.AntiDeadzone, 0, 95) / 100.0, cu = Math.Max(0.1, p.Mouse.Curve);
            var pl = new System.Windows.Shapes.Polyline { Stroke = new SolidColorBrush(Color.FromRgb(0xF6, 0x87, 0xB3)), StrokeThickness = 2 };
            for (int i = 0; i <= 100; i++)
            {
                double x = i / 100.0, u = Math.Pow(x, cu), o = x < 0.003 ? 0 : Math.Min(1, ad + (1 - ad) * Math.Min(1, u));
                pl.Points.Add(new Point(x * 200, 100 - o * 100));
            }
            curveCv.Children.Add(pl);
        };
        redrawCurve();
        c2.Children.Add(new TextBlock { Text = "Curve preview: mouse speed (across) to stick output (up). Dashed = straight 1:1.", FontSize = 11.5, Foreground = (Brush)FindResource("Dim"), Margin = new Thickness(0, 4, 0, 2) });
        c2.Children.Add(new Border { BorderBrush = new SolidColorBrush(Color.FromRgb(0x5A, 0x33, 0x66)), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left, Child = curveCv });
        AddSlider(c2, "Smoothing (ms) — lower = snappier, higher = smoother", 0, 60, p.Mouse.SmoothingMs, v => p.Mouse.SmoothingMs = v);
        AddSlider(c2, "Flick carry (ms) — fast flicks keep turning until the camera catches up (0 = off)", 0, 500, p.Mouse.FlickCarryMs, v => p.Mouse.FlickCarryMs = v);
        AddCheck(c2, "Invert vertical look", p.Mouse.InvertY, v => p.Mouse.InvertY = v);
        var rawS = AppSettings.Instance;
        AddCheck(c2, "Use raw mouse input", rawS.RawMouseInput, v => { rawS.RawMouseInput = v; rawS.Save(); });
        c2.Children.Add(Label("Reads the mouse's hardware movement directly, so Windows pointer acceleration (\"Enhance pointer precision\") no longer affects aim and no movement is lost. The game still receives it as a right stick. Applies to all profiles; off by default." +
            (_engine.RawMouseAvailable ? "" : " Raw input could not be started on this PC, so the normal method is used."), 2));


        // Driving feel (all profiles)
        Card(sp, "DRIVING FEEL (cars, bikes, boats)", out var cd);
        var gs = AppSettings.Instance;
        var gsSave = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        gsSave.Tick += (_, _) => { gsSave.Stop(); gs.Save(); };
        void GsSet(Action a) { a(); gsSave.Stop(); gsSave.Start(); }
        cd.Children.Add(Label("Makes keyboard driving feel analogue. 0 = off (keys act instantly, as before). Only applies in the Land / Water Vehicles scenario.", 4));
        AddSliderStep(cd, "Steering ramp (ms from straight to full lock)", 0, 1000, gs.SteerRampMs, v => GsSet(() => gs.SteerRampMs = v), 10);
        AddSliderStep(cd, "Steering auto-centre (ms to ease back to straight when no steering key is held)", 0, 1000, gs.SteerCenterMs, v => GsSet(() => gs.SteerCenterMs = v), 10);
        AddSliderStep(cd, "Gas ramp (ms from 0 to full throttle)", 0, 1500, gs.ThrottleRampMs, v => GsSet(() => gs.ThrottleRampMs = v), 10);
        AddCheck(cd, "Automatic turn signals while steering", gs.AutoTurnSignals, v => GsSet(() => gs.AutoTurnSignals = v));
        AddSliderStep(cd, "Tap length (ms) - how long a 'tap' binding presses the controller button (handbrake taps, short drifts)", 20, 600, gs.TapPulseMs, v => GsSet(() => gs.TapPulseMs = v), 5);

        Card(sp, "GUN FEEL", out var cg);
        cg.Children.Add(Label("Recoil compensation pulls the look stick down a little while you fire (right trigger held), in the Aiming and On Foot scenarios. 0 = off. Start around 5-10 and adjust to the gun you use most.", 4));
        AddSliderStep(cg, "Recoil compensation (% of full stick)", 0, 40, gs.RecoilPull, v => GsSet(() => gs.RecoilPull = v), 1);

        Card(sp, "SETUP", out var cq);
        var qsBtn = new Button { Content = "Run quick setup again…", HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 3, 10, 3) };
        qsBtn.Click += (_, _) => ShowQuickSetup();
        cq.Children.Add(qsBtn);

        // Binding check
        Card(sp, "BINDING CHECK", out var cb2);
        cb2.Children.Add(Label("Looks for bindings that fight each other: a key doing two things at once, two keys on one action, or a key taken by a hotkey. The key panel on the KEYBINDS tab also shows warnings for the key you select.", 4));
        var chkOut = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White, FontSize = 12, Margin = new Thickness(0, 6, 0, 0) };
        var chkBtn = new Button { Content = "Check this profile's bindings", HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 3, 10, 3) };
        chkBtn.Click += (_, _) =>
        {
            var found = BindingCheck.Run(_cur);
            chkOut.Text = found.Count == 0 ? "✔ No conflicts found." : string.Join(Environment.NewLine, found.OrderByDescending(i => i.Serious).Select(i => (i.Serious ? "⚠ " : "ℹ ") + i.Text));
        };
        cb2.Children.Add(chkBtn);
        cb2.Children.Add(chkOut);

        // Game window, automatic scenario switching, button prompt overlay
        BuildPictureCards(title => { Card(sp, title, out var body); return body; }, AddCheck, AddSlider);

        // Category bar: one group of cards at a time instead of one very long page
        {
            var cats = new[] { ("Aiming", "Mouse aiming"), ("Feel", "Driving & guns"), ("Game", "Game window"), ("Overlay", "Button labels"), ("Stream", "Stream picture"), ("Tools", "Tools") };
            var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 14) };
            var btns = new List<(string Cat, System.Windows.Controls.Primitives.ToggleButton B)>();
            void Show(string cat)
            {
                _settingsCat = cat;
                foreach (var c in cards) c.Box.Visibility = c.Cat == cat ? Visibility.Visible : Visibility.Collapsed;
                foreach (var b in btns) b.B.IsChecked = b.Cat == cat;
            }
            foreach (var (k, name) in cats)
            {
                var tb = new System.Windows.Controls.Primitives.ToggleButton { Content = name, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 6), FontWeight = FontWeights.SemiBold };
                var key = k;
                tb.Click += (_, _) => Show(key);
                btns.Add((k, tb)); bar.Children.Add(tb);
            }
            sp.Children.Insert(0, bar);
            Show(cats.Any(c => c.Item1 == _settingsCat) ? _settingsCat : "Aiming");
        }

        // Updates & driver (PROFILES & UPDATES tab)
        Card(UpdatesPanel, "UPDATES & DRIVER", out var c3);
        c3.Children.Add(new TextBlock
        {
            Text = $"Version {Updater.CurrentVersionString}   ·   ViGEmBus driver: {(DriverHelper.IsViGEmInstalled() ? "installed ✓" : "not installed")}",
            Foreground = Brushes.White,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 10)
        });
        AddCheck(c3, "Check for updates when re-B.U.N.S opens", AppSettings.Instance.AutoCheckUpdates, v =>
        {
            AppSettings.Instance.AutoCheckUpdates = v;
            AppSettings.Instance.Save();
        });

        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        var chkNow = new Button { Content = "⟳  Check for updates now", FontWeight = FontWeights.Bold };
        chkNow.Click += async (_, _) => await CheckForUpdatesAsync(silentIfUpToDate: false);
        var drvNow = new Button { Content = "🎮  Repair / reinstall ViGEmBus driver" };
        drvNow.Click += DriverBtn_Click;
        btnRow.Children.Add(chkNow);
        btnRow.Children.Add(drvNow);
        c3.Children.Add(btnRow);
        if (!Updater.IsSharedPlayPreview)
        {
            var checkPreview = new Button
            {
                Content = "Check for Shared Play preview",
                HorizontalAlignment = HorizontalAlignment.Left
            };
            checkPreview.Click += async (_, _) => await CheckForUpdatesAsync(silentIfUpToDate: false, sharedPlayPreview: true);
            c3.Children.Add(checkPreview);
        }

        // Where updates come from: rarely changed, so folded away
        var adv = new StackPanel();
        adv.Children.Add(Label("GitHub repository (owner/repo)", 6));
        var repoBox = new TextBox { Text = AppSettings.Instance.GitHubRepo, Width = 340, HorizontalAlignment = HorizontalAlignment.Left };
        repoBox.LostFocus += (_, _) => { AppSettings.Instance.GitHubRepo = repoBox.Text.Trim(); AppSettings.Instance.Save(); };
        adv.Children.Add(repoBox);
        adv.Children.Add(Label("GitHub token (only for a private repository)", 8));
        var tokBox = new TextBox { Text = AppSettings.Instance.GitHubToken, Width = 440, HorizontalAlignment = HorizontalAlignment.Left };
        tokBox.LostFocus += (_, _) => { AppSettings.Instance.GitHubToken = tokBox.Text.Trim(); AppSettings.Instance.Save(); };
        adv.Children.Add(tokBox);
        c3.Children.Add(new Expander { Header = "Advanced: update source", Content = adv, Foreground = (Brush)FindResource("Dim"), Margin = new Thickness(0, 12, 0, 0) });

        static void AddCheck(StackPanel parent, string t, bool v, Action<bool> set)
        {
            var c = new CheckBox { Content = t, IsChecked = v };
            c.Click += (_, _) => set(c.IsChecked == true);
            parent.Children.Add(c);
        }
        static void AddSlider(StackPanel parent, string t, double min, double max, double v, Action<double> set)
            => AddSliderStep(parent, t, min, max, v, set, 0);

        /// <summary>Slider + typed box + (−)(+) buttons that nudge by <paramref name="step"/> (0 = pick one from the range).</summary>
        static void AddSliderStep(StackPanel parent, string t, double min, double max, double v, Action<double> set, double step)
        {
            if (step <= 0) step = max - min >= 200 ? 5 : max - min >= 50 ? 1 : max - min >= 2 ? 0.1 : 0.01;
            static string Fmt(double x) => x.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

            var lbl = new TextBlock
            {
                Text = t,
                Foreground = Brushes.White,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Bottom,
                FontSize = 12.5
            };
            // Typed value box above the right end of the slider: Enter or leaving the box applies it,
            // Esc reverts. Accepts "14.5" or "14,5" and is clamped to the slider's range.
            var box = new TextBox
            {
                Text = Fmt(v),
                Width = 64,
                Margin = new Thickness(10, 0, 0, 0),
                HorizontalContentAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                ToolTip = $"Type a value ({Fmt(min)}–{Fmt(max)}) and press Enter"
            };
            var head = new DockPanel { Width = 440, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 2), LastChildFill = true };
            System.Windows.Controls.Primitives.RepeatButton Nudge(string txt, int dir)
            {
                var b = new System.Windows.Controls.Primitives.RepeatButton { Content = txt, Width = 22, Height = 22, Padding = new Thickness(0), Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Bottom, Delay = 400, Interval = 60,
                    ToolTip = $"{(dir < 0 ? "Lower" : "Raise")} by {Fmt(step)} (hold to keep going)" };
                return b;
            }
            var plus = Nudge("+", 1); var minus = Nudge("−", -1);
            DockPanel.SetDock(plus, Dock.Right);
            DockPanel.SetDock(box, Dock.Right);
            DockPanel.SetDock(minus, Dock.Right);
            head.Children.Add(plus);
            head.Children.Add(box);
            head.Children.Add(minus);
            head.Children.Add(lbl);

            var s = new Slider { Minimum = min, Maximum = max, Value = v, Width = 440, HorizontalAlignment = HorizontalAlignment.Left };
            if (step >= 1) { s.TickFrequency = step; s.IsSnapToTickEnabled = true; } // whole numbers for wide ranges
            plus.Click += (_, _) => s.Value = Math.Round(Math.Clamp(s.Value + step, min, max), 3);
            minus.Click += (_, _) => s.Value = Math.Round(Math.Clamp(s.Value - step, min, max), 3);
            s.ValueChanged += (_, e) =>
            {
                set(Math.Round(e.NewValue, 2));
                if (!box.IsKeyboardFocusWithin) box.Text = Fmt(e.NewValue);
            };

            void Apply()
            {
                var txt = box.Text.Trim().Replace(',', '.');
                if (double.TryParse(txt, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var typed))
                    s.Value = Math.Round(Math.Clamp(typed, min, max), 2);
                box.Text = Fmt(s.Value);
            }
            box.KeyDown += (_, e) =>
            {
                if (e.Key == System.Windows.Input.Key.Enter) { Apply(); box.SelectAll(); e.Handled = true; }
                else if (e.Key == System.Windows.Input.Key.Escape) { box.Text = Fmt(s.Value); box.SelectAll(); e.Handled = true; }
            };
            box.LostKeyboardFocus += (_, _) => Apply();
            box.GotKeyboardFocus += (_, _) => box.SelectAll();

            parent.Children.Add(head);
            parent.Children.Add(s);
        }
    }

    // ================= Profiles =================
    void ProfileList_SelectionChanged(object s, SelectionChangedEventArgs e)
    {
        if (ProfileList.SelectedItem is not Profile p) return;
        SyncProfile();
        _cur = p;
        _controllerType = p.ControllerType;
        _engine.ControllerType = _controllerType;
        UpdateControllerTypeButtons();
        AppSettings.Instance.LastSelectedProfile = p.Name;
        AppSettings.Instance.Save();
        _lastJson = "";
        FilterBox.Text = "";
        Grid.ItemsSource = _cur.Bindings;
        BuildSettings();
        BuildHotkeysPanel();
        BuildKeyInspector();
        UpdateSchemeHeader();
        Changed();
    }

    void Changed()
    {
        Grid.Items.Refresh();
        RefreshPadLabels();
        SyncProfile();
    }

    void SyncProfile()
    {
        if (_cur == null) return;
        var json = JsonSerializer.Serialize(_cur);
        if (json == _lastJson) return;
        _lastJson = json;
        _engine.SetProfile(_cur);
        try { _cur.Save(); } catch { }
        RefreshPadLabels();
    }

    void AddProfile(Profile p)
    {
        // a new profile must not take another profile's name or file (files can be renamed in Explorer)
        var baseName = p.Name; int n = 2;
        while (_profiles.Any(x => string.Equals(x.Name, p.Name, StringComparison.OrdinalIgnoreCase) ||
                                  string.Equals(x.FilePath, p.NameFilePath, StringComparison.OrdinalIgnoreCase)))
            p.Name = $"{baseName} ({n++})";
        p.SourceFile = null;
        p.Save();
        _profiles.Add(p);
        ProfileList.Items.Refresh();
        ProfileList.SelectedItem = p;
    }

    // ---- Profile names ----
    bool IsBuiltInPreset(Profile p) => p.LayoutId != GtaLayoutId.Custom &&
        Profile.GtaLayouts.Any(x => x.Id == p.LayoutId && string.Equals(x.ProfileName, p.Name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Why <paramref name="name"/> can't be used (or null). Names become file names, so two names that
    /// map to the same file clash too.</summary>
    string ProfileNameError(string name, Profile renaming)
    {
        if (name.Length > NameDialog.MaxLength) return $"Keep it under {NameDialog.MaxLength} characters.";
        if (Profile.GtaLayouts.Any(x => string.Equals(x.ProfileName, name, StringComparison.OrdinalIgnoreCase)))
            return "That's a built-in scheme's name. Pick another.";
        var file = new Profile { Name = name }.NameFilePath;
        var clash = _profiles.FirstOrDefault(p => !ReferenceEquals(p, renaming) &&
            (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase) || string.Equals(p.FilePath, file, StringComparison.OrdinalIgnoreCase)));
        return clash != null ? $"You already have a profile called '{clash.Name}'." : null;
    }

    string AskProfileName(string title, string prompt, string initial, Profile renaming = null, string okText = "SAVE")
    {
        var dlg = new NameDialog(title, prompt, initial, okText) { Owner = this, Validate = n => ProfileNameError(n, renaming) };
        return dlg.ShowDialog() == true ? dlg.Value : null;
    }

    string UniqueName(string baseName)
    {
        string n = baseName; int i = 2;
        while (ProfileNameError(n, null) != null) n = $"{baseName} ({i++})";
        return n;
    }

    void New_Click(object s, RoutedEventArgs e)
    {
        var name = AskProfileName("New Profile", "Name your new profile:", UniqueName("Custom Profile"), okText: "CREATE");
        if (name != null) AddProfile(new Profile { Name = name, BaseLayout = _cur?.SchemeId ?? GtaLayoutId.Default });
    }

    void Dup_Click(object s, RoutedEventArgs e)
    {
        if (_cur != null) CloneWithName(_cur, $"Copy of '{_cur.Name}'. Name it:");
    }

    void CloneWithName(Profile src, string prompt)
    {
        var name = AskProfileName("Clone Profile", prompt, UniqueName(src.Name + " Copy"), okText: "CREATE");
        if (name == null) return;
        SyncProfile();
        var c = src.Clone();
        c.BaseLayout = src.SchemeId; // keeps the labels of the scheme it came from
        c.Name = name;
        AddProfile(c);
    }

    void Rename_Click(object s, RoutedEventArgs e) => RenameProfile(_cur);

    void ProfileList_MouseDoubleClick(object s, System.Windows.Input.MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as DependencyObject) is { } d && ItemsControl.ContainerFromElement(ProfileList, d) is ListBoxItem { DataContext: Profile p })
            RenameProfile(p);
    }

    void RenameProfile(Profile p)
    {
        if (p == null) return;
        if (IsBuiltInPreset(p))
        {
            // the built-in schemes are found by their name; renaming one would just bring the original back
            CloneWithName(p, $"'{p.Name}' is a built-in scheme, so it keeps its name. Make your own named copy of it:");
            return;
        }
        var name = AskProfileName("Rename Profile", $"New name for '{p.Name}':", p.Name, renaming: p);
        if (name == null || name == p.Name) return;

        if (ReferenceEquals(p, _cur)) SyncProfile();
        var oldFile = p.FilePath;
        p.Name = name;
        p.SourceFile = null; // the file follows the new name
        try
        {
            p.Save();
            if (!string.Equals(oldFile, p.FilePath, StringComparison.OrdinalIgnoreCase)) File.Delete(oldFile);
        }
        catch (Exception ex) { MessageBox.Show("Couldn't save the renamed profile: " + ex.Message, "re-B.U.N.S", MessageBoxButton.OK, MessageBoxImage.Warning); }
        if (ReferenceEquals(p, _cur))
        {
            AppSettings.Instance.LastSelectedProfile = p.Name;
            AppSettings.Instance.Save();
            _lastJson = "";
        }
        ProfileList.Items.Refresh();
    }
    void Del_Click(object s, RoutedEventArgs e)
    {
        if (_cur == null || MessageBox.Show($"Delete profile '{_cur.Name}'?", "re-B.U.N.S", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        try { File.Delete(_cur.FilePath); } catch { }
        _profiles.Remove(_cur);
        if (_profiles.Count == 0) { var g = Profile.Gta6Default(); g.Save(); _profiles.Add(g); }
        ProfileList.Items.Refresh();
        ProfileList.SelectedIndex = 0;
    }

    void ResetGta_Click(object s, RoutedEventArgs e)
    {
        var id = _cur?.SchemeId ?? GtaLayoutId.Default;
        var info = Profile.GtaLayouts.FirstOrDefault(x => x.Id == id) ?? Profile.GtaLayouts[0];
        if (MessageBox.Show($"Restore Control Scheme '{info.SchemeName} ({info.Index}/3)' back to its default GTA 6 keybinds?",
            "Restore Default", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        SelectOrCreateGtaLayout(id, resetToDefault: true);
    }

    void Import_Click(object s, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Filter = "Profiles (*.rebuns;*.json;*.rewasd)|*.rebuns;*.json;*.rewasd|re-B.U.N.S profile (*.rebuns)|*.rebuns|reWASD config (*.rewasd)|*.rewasd",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            if (System.IO.Path.GetExtension(dlg.FileName).Equals(".rewasd", StringComparison.OrdinalIgnoreCase))
                AddProfile(RewasdImporter.Import(dlg.FileName));
            else
                AddSharedProfile(Profile.FromShared(File.ReadAllText(dlg.FileName)));
        }
        catch (Exception ex) { MessageBox.Show("Import failed: " + ex.Message, "re-B.U.N.S", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    // drop a .rebuns / .json profile or a .rewasd config anywhere on the window to add it
    static readonly string[] DropExts = { ".rebuns", ".json", ".rewasd" };

    static string[] DroppedProfiles(DragEventArgs e) =>
        e.Data.GetData(DataFormats.FileDrop) is string[] files
            ? files.Where(f => DropExts.Contains(System.IO.Path.GetExtension(f).ToLowerInvariant())).ToArray()
            : Array.Empty<string>();

    void Window_DragOver(object s, DragEventArgs e)
    {
        e.Effects = DroppedProfiles(e).Length > 0 ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    void Window_Drop(object s, DragEventArgs e)
    {
        foreach (var f in DroppedProfiles(e))
        {
            try
            {
                if (System.IO.Path.GetExtension(f).Equals(".rewasd", StringComparison.OrdinalIgnoreCase)) AddProfile(RewasdImporter.Import(f));
                else AddSharedProfile(Profile.FromShared(File.ReadAllText(f)));
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Couldn't add {System.IO.Path.GetFileName(f)}: {ex.Message}", "re-B.U.N.S", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }

    void AddSharedProfile(Profile p)
    {
        AddProfile(p);
        MessageBox.Show($"Added profile '{p.Name}' ({p.Bindings.Count} binds). It's selected now.", "Profile Imported",
            MessageBoxButton.OK, MessageBoxImage.Information);
    }

    void ExportProfile_Click(object s, RoutedEventArgs e)
    {
        if (_cur == null) return;
        SyncProfile();
        var dlg = new SaveFileDialog
        {
            Filter = "re-B.U.N.S profile (*.rebuns)|*.rebuns",
            FileName = string.Join("_", _cur.Name.Split(System.IO.Path.GetInvalidFileNameChars())) + ".rebuns",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };
        if (dlg.ShowDialog() != true) return;
        try { File.WriteAllText(dlg.FileName, _cur.ToShareFile()); }
        catch (Exception ex) { MessageBox.Show("Export failed: " + ex.Message); }
    }

    void Folder_Click(object s, RoutedEventArgs e) => Process.Start("explorer.exe", Profile.Folder);

    // ================= Engine / Live UI =================
    async void StartBtn_Click(object s, RoutedEventArgs e)
    {
        if (_engine.Running)
        {
            _engine.Stop();
        }
        else
        {
            SyncProfile();
            _engine.ControllerType = _controllerType;
            // Show the persistent Windows Key / Ctrl+Alt+Delete popup first (does NOT auto-close; locks as soon as user clicks Got It!)
            ShowVirtualPadStartedPopup();
            if (!_engine.Start())
            {
                if (MessageBox.Show(_engine.Error + "\n\nWould you like re-B.U.N.S to install the ViGEmBus Virtual Controller Driver right now?",
                    "ViGEmBus Driver Required", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                {
                    var (ok, msg) = await DriverHelper.InstallViGEmAsync(st => StatusText.Text = st);
                    RefreshDriverBadge();
                    if (ok) _engine.Start();
                    else MessageBox.Show(msg, "re-B.U.N.S");
                }
            }
        }
        UpdateStatus();
    }

    void ShowVirtualPadStartedPopup()
    {
        try
        {
            var popup = new VirtualPadStartedWindow(_cur?.Name ?? "★ re-B.U.N.S", _controllerType) { Owner = this };
            popup.ShowDialog();
        }
        catch { }
    }

    void UpdateStatus()
    {
        StartBtn.Content = _engine.Running ? Localization.T("StopPad") : Localization.T("StartPad");
        StartBtn.Background = _engine.Running
            ? new SolidColorBrush(Color.FromRgb(0x9A, 0x28, 0x42))
            : new SolidColorBrush(Color.FromRgb(0x1E, 0x8A, 0x5A));
        StartBtn.BorderBrush = _engine.Running
            ? new SolidColorBrush(Color.FromRgb(0xFF, 0x80, 0x9B))
            : new SolidColorBrush(Color.FromRgb(0x3D, 0xDC, 0x97));

        if (!string.Equals(_activeScenarioName, _engine.CurrentScenario, StringComparison.OrdinalIgnoreCase))
        {
            _activeScenarioName = _engine.CurrentScenario;
            _previewCategory = _activeScenarioName.ToUpperInvariant();
            if (_schematicHeaderText != null)
                _schematicHeaderText.Text = _previewCategory + (_controllerType == ControllerType.PlayStation ? "  ·  PLAYSTATION" : "  ·  XBOX");
            foreach (var pr in _previewRows)
            {
                bool sel = pr.Name.Equals(_activeScenarioName, StringComparison.OrdinalIgnoreCase);
                pr.Dot.Visibility = sel ? Visibility.Visible : Visibility.Collapsed;
                pr.Label.FontWeight = sel ? FontWeights.Bold : FontWeights.Normal;
                pr.Label.Foreground = sel ? Brushes.White : (Brush)FindResource("Dim");
            }
        }

        string text; Color c;
        if (!_engine.Running) { text = Localization.T("Stopped"); c = Color.FromRgb(0x3B, 0x1D, 0x47); }
        else if (!_engine.ProcessOk) { text = Localization.T("WaitingGame"); c = Color.FromRgb(0x6B, 0x5A, 0x1E); }
        else if (_engine.Locked) { text = $"{Localization.T("Running")} · {_engine.CurrentScenario.ToUpperInvariant()}"; c = Color.FromRgb(0x1E, 0x8A, 0x5A); }
        else { text = Localization.T("Paused"); c = Color.FromRgb(0x8A, 0x3A, 0x2E); }
        StatusText.Text = text;
        StatusPill.Background = new SolidColorBrush(c);
        if (_tray != null) _tray.Text = ("re-B.U.N.S – " + text)[..Math.Min(63, ("re-B.U.N.S – " + text).Length)];
    }

    void Live()
    {
        var s = _engine.Snapshot;
        foreach (var (t, sh) in _shapes)
        {
            bool on = s.Has(t)
                || (t == PadTarget.LT && s.LT > 0) || (t == PadTarget.RT && s.RT > 0);
            sh.Fill = sh is Rectangle ? (on ? OnFill : DarkBtnFill) : (on ? PressedOverlay : Brushes.Transparent);
        }

        double lxN = s.LX / 32767.0, lyN = -s.LY / 32767.0;
        double rxN = s.RX / 32767.0, ryN = -s.RY / 32767.0;

        var ls = CurSpots.First(x => x.T == PadTarget.LS); var rs = CurSpots.First(x => x.T == PadTarget.RS);
        Canvas.SetLeft(_padLsDot, ls.X + lxN * 18 - 4);
        Canvas.SetTop(_padLsDot, ls.Y + lyN * 18 - 4);
        Canvas.SetLeft(_padRsDot, rs.X + rxN * 18 - 4);
        Canvas.SetTop(_padRsDot, rs.Y + ryN * 18 - 4);

        Canvas.SetLeft(LsDot, 48 + lxN * 38 - 5);
        Canvas.SetTop(LsDot, 48 + lyN * 38 - 5);
        Canvas.SetLeft(RsDot, 48 + rxN * 38 - 5);
        Canvas.SetTop(RsDot, 48 + ryN * 38 - 5);

        LsText.Text = $"LS: {s.LX,6}, {s.LY,6}";
        RsText.Text = $"RS: {s.RX,6}, {s.RY,6}";
        LiveText.Text = $"LT: {s.LT,3}   RT: {s.RT,3}\nButtons: {s.FormatButtons()}";
        FgProc.Text = string.IsNullOrEmpty(_engine.ForegroundProcess) ? "" : "Focused: " + _engine.ForegroundProcess;

        foreach (var cap in _kbCaps)
        {
            if (cap.Code <= 0) continue;
            bool down = _engine.IsRawDown(cap.Code);
            cap.TopText.Foreground = down
                ? new SolidColorBrush(Color.FromRgb(0x3D, 0xDC, 0x97))
                : Brushes.White;
        }
    }

    void SetupTray()
    {
        try
        {
            System.Drawing.Icon appIcon = null;
            try
            {
                var iconUri = new Uri("pack://application:,,,/re-B.U.N.S.ico", UriKind.Absolute);
                var streamInfo = Application.GetResourceStream(iconUri);
                if (streamInfo?.Stream != null)
                {
                    using (streamInfo.Stream)
                    {
                        appIcon = new System.Drawing.Icon(streamInfo.Stream);
                    }
                }
            }
            catch { }

            if (appIcon == null)
            {
                try
                {
                    if (!string.IsNullOrEmpty(Environment.ProcessPath))
                        appIcon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath);
                }
                catch { }
            }

            appIcon ??= System.Drawing.SystemIcons.Application;

            _tray = new System.Windows.Forms.NotifyIcon
            {
                Icon = appIcon,
                Visible = true,
                Text = "re-B.U.N.S"
            };
            _tray.DoubleClick += (_, _) => { Show(); WindowState = WindowState.Normal; Activate(); };
            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("Open re-B.U.N.S", null, (_, _) => { Show(); WindowState = WindowState.Normal; Activate(); });
            menu.Items.Add("Start / Stop Virtual Controller", null, (_, _) => StartBtn_Click(null, null));
            menu.Items.Add("Check for GitHub Updates", null, async (_, _) => await CheckForUpdatesAsync(false));
            menu.Items.Add("-");
            menu.Items.Add("Exit", null, (_, _) => Close());
            _tray.ContextMenuStrip = menu;
            StateChanged += (_, _) => { if (WindowState == WindowState.Minimized) Hide(); };
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to setup system tray: {ex.Message}");
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        SyncProfile();
        ShutdownPromptOverlay();
        _engine.Dispose();
        try
        {
            if (_tray != null)
            {
                _tray.Visible = false;
                _tray.Dispose();
            }
        }
        catch { }
        base.OnClosed(e);
    }
}
