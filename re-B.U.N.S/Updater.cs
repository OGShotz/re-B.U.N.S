using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ReBuns;

public class AppSettings
{
    public const string DefaultGitHubRepo = "OGShotz/re-B.U.N.S";
    public string GitHubRepo { get; set; } = DefaultGitHubRepo;
    public string GitHubToken { get; set; } = "";
    public bool AutoCheckUpdates { get; set; } = true;
    public bool HasCompletedInitialSetup { get; set; } = false;
    public bool HasCompletedLanguageSetup { get; set; } = false;
    public string Language { get; set; } = "en";
    public bool ShowLayoutPickerOnStartup { get; set; } = false;
    public string LastSelectedProfile { get; set; } = "";
    public ControllerType ControllerType { get; set; } = ControllerType.Xbox;
    public int LockMonitorIndex { get; set; } = -1; // -1 = Auto (active monitor with cursor), 0..N = specific monitor
    public bool AutoSwitchAimOnRightClick { get; set; } = false;
    /// <summary>Read mouse movement with Windows Raw Input (hardware counts, no pointer acceleration) instead of the hook's cursor position.</summary>
    public bool RawMouseInput { get; set; } = false;

    // Remappable global hotkeys (InputNames key names; empty = disabled)
    public string HotkeyOnFoot { get; set; } = "F1";
    public string HotkeyVehicles { get; set; } = "F2";
    public string HotkeyMelee { get; set; } = "F3";
    public string HotkeyAiming { get; set; } = "F4";
    public string HotkeyBicycle { get; set; } = "F5";
    public string HotkeyAircraft { get; set; } = "F6";
    /// <summary>Monitor for the play.xbox window (Screen.DeviceName, e.g. \\.\DISPLAY2); empty = the main monitor.</summary>
    public string PlayMonitorDevice { get; set; } = "";
    public string HotkeyLock { get; set; } = "Oemtilde";
    // Back-compat only: true until the user picks/clears a lock key (then the lock key fully replaces backtick + Win)
    public bool LockAlsoWindowsKey { get; set; } = true;
    public string HotkeyStop { get; set; } = "Back";
    public bool StopRequiresCtrlAlt { get; set; } = true;
    // Held: the mouse places the stick like a thumb and it stays there (hold down for hotwiring, circle for the key cloner)
    public string HotkeyMap { get; set; } = "F7";
    public string HotkeyStickHold { get; set; } = "Mouse4";

    // Button prompt overlay (draws the mapped key on top of on-screen controller prompts)
    public bool OverlayEnabled { get; set; } = false;
    public string OverlayTargetProcess { get; set; } = ""; // "" = the screen the mouse is locked to
    public string OverlayTargetTitle { get; set; } = "";   // prefer the window of that app whose title contains this (e.g. "xbox")
    public double LabelLeadMs { get; set; } = 35;      // how far ahead of the last picture the label aims (ms)
    public double LabelStiffness { get; set; } = 13;   // spring stiffness x100: higher = tracks closer, shakes more
    public bool StreamSharpenEnhanced { get; set; } = true; // edge-aware (AMD CAS, WebGL) sharpening instead of the simple filter; costs about one frame of delay
    // Driving feel (land / water vehicles): 0 = off (keys are instant, like before)
    public bool AutoTurnSignals { get; set; }
    public double SteerRampMs { get; set; } = 0;     // time for A/D to reach full lock
    public double SteerCenterMs { get; set; } = 0;   // time to ease back to straight when no steering key is held
    public double ThrottleRampMs { get; set; } = 0;  // time for the gas key to reach full throttle
    public double TapPulseMs { get; set; } = 90;     // length of a "tap" binding's controller press (handbrake taps, etc.)
    // Label look
    public string LabelTheme { get; set; } = "Light";   // Light / Dark / Pink / Amber
    public string LabelFont { get; set; } = "Segoe UI";
    public double LabelScale { get; set; } = 100;       // % of the icon's size
    public double LabelOpacity { get; set; } = 100;     // %
    public bool LabelMinimal { get; set; } = false;     // stop labelling prompts you have seen long enough
    public double LabelLearnedSeconds { get; set; } = 90;
    public Dictionary<string, double> LabelSeen { get; set; } = new();
    [System.Text.Json.Serialization.JsonIgnore] public string LabelLookSig => $"{LabelTheme}|{LabelFont}|{LabelScale}|{LabelOpacity}";
    public bool StreamStats { get; set; } = false;       // frame-rate / dropped-frame readout on the Xbox window
    public double RecoilPull { get; set; } = 0;          // % of full stick pulled down on the look stick while firing
    public bool StreamAutoSharpen { get; set; } = true;   // sharpen dark scenes less (compression noise shows there)
    public double StreamBrightness { get; set; } = 0;     // -50..50 (%)
    public double StreamContrast { get; set; } = 0;
    public double StreamSaturation { get; set; } = 0;
    public string StreamProfile { get; set; } = "None";   // None / Vivid / Night / Cinema
    public double StreamSharpen { get; set; } = 0; // 0 = off; 0..100 sharpening on the play.xbox video
    public bool HideStreamStatsStrip { get; set; } = false; // paint over the stream-stats strip at the top of the play.xbox window (only when its stats overlay is on)
    public bool StreamAssume30 { get; set; }
    public bool StreamUpscale { get; set; } = false; // draw the play.xbox video at the screen's resolution with AMD FSR 1
    public bool StreamVsync { get; set; } = true; // show the processed stream in step with the screen (no tearing)
    public bool StreamTearFix { get; set; } = false; // browser video without zero-copy / hardware overlays; applies when the app restarts
    public bool StreamSuperRes { get; set; } = false; // leave the video untouched so NVIDIA RTX Video Super Resolution can upscale it
    public bool StreamSmoothing { get; set; } = false; // experimental: interpolate a 30 fps play.xbox stream to 60 fps in the video window (adds about half a source frame of delay)
    public bool AutoMapControls { get; set; }
    public bool AutoScenarioFromPicture { get; set; } = false; // switch On Foot <-> Vehicles with the image classifier (VehicleClassifier)
    public bool RecordScenarioSamples { get; set; } = false; // save ~1 frame/s per scenario (classifier training data)
    public bool WeaponWheelKeys { get; set; } = false;      // number keys 1-8 pick a Loadout wheel slot
    public int WeaponWheelHoldMs { get; set; } = 700;       // how long the wheel button is held (opens the Loadout)
    public string[] WeaponWheelSlotKeys { get; set; } = DefaultWheelKeys(); // keys for Loadout slots 1-8 (1 = top, clockwise)
    public static string[] DefaultWheelKeys() => new[] { "D1", "D2", "D3", "D4", "D5", "D6", "D7", "D8" };
    public int BundledIconsVersion { get; set; } // last built-in prompt-icon set installed (PromptIconStore.BundledVersion)
    public double OverlayMatchScore { get; set; } = 0.70; // masked full-res score needed to show a label (was OverlayThreshold 0.82, unmasked half-res)

    [System.Text.Json.Serialization.JsonIgnore]
    public bool HotkeysAreDefault =>
        HotkeyOnFoot == "F1" && HotkeyVehicles == "F2" && HotkeyMelee == "F3" && HotkeyAiming == "F4" && HotkeyBicycle == "F5" && HotkeyAircraft == "F6" &&
        HotkeyLock == "Oemtilde" && LockAlsoWindowsKey && HotkeyStop == "Back" && StopRequiresCtrlAlt && HotkeyMap == "F7" && HotkeyStickHold == "Mouse4";

    public void ResetHotkeys()
    {
        HotkeyOnFoot = "F1"; HotkeyVehicles = "F2"; HotkeyMelee = "F3"; HotkeyAiming = "F4"; HotkeyBicycle = "F5"; HotkeyAircraft = "F6";
        HotkeyLock = "Oemtilde"; LockAlsoWindowsKey = true; HotkeyStop = "Back"; StopRequiresCtrlAlt = true; HotkeyMap = "F7"; HotkeyStickHold = "Mouse4";
        WeaponWheelSlotKeys = DefaultWheelKeys();
    }

    static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "re-B.U.N.S", "settings.json");

    public static AppSettings Instance { get; private set; } = Load();

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
                s.GitHubRepo = ResolveUpdateRepository(s.GitHubRepo);
                return s;
            }
        }
        catch { }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            string json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(FilePath, json);
        }
        catch { }
    }

    // Migrate the old built-in source while preserving explicitly configured forks.
    public static string ResolveUpdateRepository(string repo) =>
        string.IsNullOrWhiteSpace(repo) || string.Equals(repo.Trim(), "FaZeBuns/re-B.U.N.S", StringComparison.OrdinalIgnoreCase)
            ? DefaultGitHubRepo : repo.Trim();
}

public class ReleaseInfo
{
    public string TagName { get; set; } = "";
    public Version Version { get; set; } = new(1, 0, 0);
    public string Title { get; set; } = "";
    public string Notes { get; set; } = "";
    public string PublishedAt { get; set; } = "";
    public string AssetName { get; set; } = "";
    public string AssetApiUrl { get; set; } = "";
    public string AssetBrowserUrl { get; set; } = "";
    public long AssetSize { get; set; }
    public string HtmlUrl { get; set; } = "";
}

public static class Updater
{
    const string SharedPlaySuffix = "-shared-play-preview";

    public static Version CurrentVersion =>
        Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);

    internal static bool IsSharedPlayPreview =>
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion.StartsWith(CurrentVersion + SharedPlaySuffix, StringComparison.OrdinalIgnoreCase) == true;

    public static string CurrentVersionString =>
        CurrentVersion.Revision > 0
            ? $"v{CurrentVersion.Major}.{CurrentVersion.Minor}.{Math.Max(0, CurrentVersion.Build)}.{CurrentVersion.Revision}"
            : $"v{CurrentVersion.Major}.{CurrentVersion.Minor}.{Math.Max(0, CurrentVersion.Build)}";

    /// <summary>Resolves a GitHub token if explicitly provided, or empty string for standard anonymous public access.</summary>
    public static string ResolveGitHubToken()
    {
        if (!string.IsNullOrWhiteSpace(AppSettings.Instance.GitHubToken))
            return AppSettings.Instance.GitHubToken.Trim();

        var env = Environment.GetEnvironmentVariable("REBUNS_GITHUB_TOKEN");
        if (!string.IsNullOrWhiteSpace(env))
            return env.Trim();

        // Repository is public — never prompt or query local git credentials or gh CLI
        return "";
    }

    static HttpClient CreateClient(string accept = "application/vnd.github+json")
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("re-B.U.N.S", CurrentVersion.ToString()));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
        var token = ResolveGitHubToken();
        if (!string.IsNullOrEmpty(token))
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return http;
    }

    public static Version ParseVersionTag(string tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return new Version(0, 0, 0);
        var clean = tag.Trim().TrimStart('v', 'V');
        int dash = clean.IndexOf('-');
        if (dash > 0) clean = clean[..dash];
        // Keep the 4th part: "v1.6.7.2" must compare newer than the running 1.6.7.1.
        return Version.TryParse(clean, out var v) ? new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision)) : new Version(0, 0, 0);
    }

    public static Task<(ReleaseInfo Release, bool IsNewer, string Error)> CheckForUpdateAsync() => CheckReleaseAsync(false);

    internal static Task<(ReleaseInfo Release, bool IsNewer, string Error)> CheckForSharedPlayPreviewAsync() => CheckReleaseAsync(true);

    static async Task<(ReleaseInfo Release, bool IsNewer, string Error)> CheckReleaseAsync(bool preview)
    {
        try
        {
            string repo = AppSettings.ResolveUpdateRepository(AppSettings.Instance.GitHubRepo);

            using var http = CreateClient();
            string path = preview ? "releases?per_page=100" : "releases/latest";
            using var resp = await http.GetAsync($"https://api.github.com/repos/{repo}/{path}");
            if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
                return (null, false, "No published releases found on GitHub yet.");
            if (!resp.IsSuccessStatusCode)
                return (null, false, $"GitHub API returned {(int)resp.StatusCode} ({resp.ReasonPhrase}).");

            var json = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            var info = preview ? SelectSharedPlayPreview(doc.RootElement) : ReadRelease(doc.RootElement);
            if (info == null) return (null, false, "No Windows Shared Play preview is available from this update source.");
            var local = CurrentVersion;
            var localVersion = new Version(local.Major, local.Minor, Math.Max(0, local.Build), Math.Max(0, local.Revision));
            return (info, info.Version > localVersion, null);
        }
        catch (Exception ex)
        {
            return (null, false, ex.Message);
        }
    }

    internal static ReleaseInfo SelectSharedPlayPreview(JsonElement releases)
    {
        ReleaseInfo latest = null;
        foreach (var release in releases.EnumerateArray())
        {
            if (!release.TryGetProperty("prerelease", out var prerelease) || prerelease.ValueKind != JsonValueKind.True ||
                release.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True ||
                !release.TryGetProperty("tag_name", out var tagName) || tagName.GetString() is not { } tag ||
                !tag.EndsWith(SharedPlaySuffix, StringComparison.OrdinalIgnoreCase) ||
                !Version.TryParse(tag[..^SharedPlaySuffix.Length].TrimStart('v', 'V'), out var version) || version.Revision < 0) continue;
            var info = ReadRelease(release, requireAppAsset: true);
            if (!string.IsNullOrEmpty(info.AssetName) && info.AssetSize > 0 && (latest == null || info.Version > latest.Version))
                latest = info;
        }
        return latest;
    }

    static ReleaseInfo ReadRelease(JsonElement root, bool requireAppAsset = false)
    {
        string GetString(JsonElement obj, string property) =>
            obj.TryGetProperty(property, out var value) ? value.GetString() ?? "" : "";
        string tag = GetString(root, "tag_name");
        var version = ParseVersionTag(tag);
        string title = GetString(root, "name");
        var info = new ReleaseInfo
        {
            TagName = tag,
            Version = new Version(version.Major, version.Minor, Math.Max(0, version.Build), Math.Max(0, version.Revision)),
            Title = string.IsNullOrWhiteSpace(title) ? tag : title,
            Notes = GetString(root, "body"),
            PublishedAt = GetString(root, "published_at"),
            HtmlUrl = GetString(root, "html_url")
        };
        if (!root.TryGetProperty("assets", out var assets)) return info;
        foreach (var asset in assets.EnumerateArray())
        {
            string name = GetString(asset, "name");
            bool isApp = name.Equals("re-BUNS.exe", StringComparison.OrdinalIgnoreCase);
            if (!isApp && (requireAppAsset || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))) continue;
            if (!isApp && !string.IsNullOrEmpty(info.AssetName)) continue;
            string apiUrl = GetString(asset, "url");
            string browserUrl = GetString(asset, "browser_download_url");
            if (requireAppAsset && (apiUrl.Length == 0 && browserUrl.Length == 0 || GetString(asset, "state") != "uploaded")) continue;
            info.AssetName = name;
            info.AssetApiUrl = apiUrl;
            info.AssetBrowserUrl = browserUrl;
            info.AssetSize = asset.TryGetProperty("size", out var size) ? size.GetInt64() : 0;
            if (isApp) break;
        }
        return info;
    }

    public static async Task DownloadAndInstallUpdateAsync(ReleaseInfo rel, Action<double, string> onProgress)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "re-BUNS_Update");
        Directory.CreateDirectory(tempDir);
        string assetName = string.IsNullOrEmpty(rel.AssetName) ? "re-BUNS.exe" : rel.AssetName;
        string targetFile = Path.Combine(tempDir, assetName);

        onProgress(0, $"Connecting to GitHub ({rel.TagName})...");

        // Use AssetApiUrl with application/octet-stream so private AND public repos both work
        string downloadUrl = !string.IsNullOrEmpty(rel.AssetApiUrl) ? rel.AssetApiUrl : rel.AssetBrowserUrl;
        if (string.IsNullOrEmpty(downloadUrl))
            throw new InvalidOperationException("This release does not contain an executable asset.");

        using (var http = CreateClient("application/octet-stream"))
        {
            http.Timeout = TimeSpan.FromMinutes(10);
            using var resp = await http.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead);
            resp.EnsureSuccessStatusCode();

            long total = resp.Content.Headers.ContentLength ?? rel.AssetSize;
            await using var stream = await resp.Content.ReadAsStreamAsync();
            await using var fs = new FileStream(targetFile, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);

            byte[] buf = new byte[81920];
            long readTotal = 0;
            int r;
            while ((r = await stream.ReadAsync(buf)) > 0)
            {
                await fs.WriteAsync(buf.AsMemory(0, r));
                readTotal += r;
                if (total > 0)
                {
                    double pct = Math.Min(100, readTotal * 100.0 / total);
                    onProgress(pct, $"Downloading {assetName}... {pct:0}% ({readTotal / 1048576.0:0.1} / {total / 1048576.0:0.1} MB)");
                }
                else
                {
                    onProgress(50, $"Downloading {assetName}... ({readTotal / 1048576.0:0.1} MB)");
                }
            }
        }

        onProgress(100, "Installing update and restarting re-B.U.N.S...");
        await Task.Delay(300);

        string currentExe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "re-BUNS.exe");
        int pid = Environment.ProcessId;
        string script = Path.Combine(tempDir, "apply_update.cmd");
        File.WriteAllText(script,
            $"@echo off\r\n" +
            $"timeout /t 1 /nobreak >nul\r\n" +
            $":waitloop\r\n" +
            $"tasklist /FI \"PID eq {pid}\" 2>NUL | find /I \"{pid}\" >NUL\r\n" +
            $"if \"%ERRORLEVEL%\"==\"0\" (\r\n" +
            $"  timeout /t 1 /nobreak >nul\r\n" +
            $"  goto waitloop\r\n" +
            $")\r\n" +
            $"copy /Y \"{targetFile}\" \"{currentExe}\" >nul\r\n" +
            $"start \"\" \"{currentExe}\"\r\n");
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{script}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false
        });

        Application.Current.Dispatcher.Invoke(() => Application.Current.Shutdown());
    }
}

public static class DriverHelper
{
    public const string ViGEmDownloadUrl =
        "https://github.com/nefarius/ViGEmBus/releases/download/v1.22.0/ViGEmBus_1.22.0_x64_x86_arm64.exe";

    public static bool IsViGEmInstalled()
    {
        try
        {
            using var client = new Nefarius.ViGEm.Client.ViGEmClient();
            return true;
        }
        catch
        {
            return File.Exists(Path.Combine(Environment.SystemDirectory, "drivers", "ViGEmBus.sys"));
        }
    }

    public static async Task<(bool Ok, string Message)> InstallViGEmAsync(Action<string> status)
    {
        try
        {
            string installerPath = Path.Combine(Path.GetTempPath(), "ViGEmBus_Setup.exe");

            // 1. Extract embedded ViGEmBus_Setup.exe directly from inside re-B.U.N.S.exe!
            var asm = Assembly.GetExecutingAssembly();
            await using (var resStream = asm.GetManifestResourceStream("ViGEmBus_Setup.exe"))
            {
                if (resStream != null)
                {
                    status("Extracting embedded ViGEmBus driver package...");
                    await using var fs = new FileStream(installerPath, FileMode.Create, FileAccess.Write, FileShare.None);
                    await resStream.CopyToAsync(fs);
                }
            }

            // 2. Fallback to download only if embedded resource wasn't present
            if (!File.Exists(installerPath))
            {
                status("Downloading official ViGEmBus v1.22.0 driver...");
                using var http = new HttpClient();
                var bytes = await http.GetByteArrayAsync(ViGEmDownloadUrl);
                await File.WriteAllBytesAsync(installerPath, bytes);
            }

            status("Installing ViGEmBus Virtual Controller Driver...");
            var psi = new ProcessStartInfo(installerPath, "/qn")
            {
                UseShellExecute = true,
                Verb = "runas"
            };
            using var proc = Process.Start(psi);
            if (proc != null) await proc.WaitForExitAsync();

            if (!IsViGEmInstalled())
            {
                var psi2 = new ProcessStartInfo(installerPath) { UseShellExecute = true };
                using var proc2 = Process.Start(psi2);
                if (proc2 != null) await proc2.WaitForExitAsync();
            }

            bool ok = IsViGEmInstalled();
            return (ok, ok ? "ViGEmBus virtual controller driver is installed and ready!" : "Driver installation did not complete.");
        }
        catch (Exception ex)
        {
            return (false, "Driver install error: " + ex.Message);
        }
    }

    public static void CreateShortcut(string lnkPath, string targetExe, string workDir, string description)
    {
        try
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            if (t == null) return;
            object shell = Activator.CreateInstance(t);
            object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
            Type st = sc.GetType();
            st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { targetExe });
            st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { workDir });
            st.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { description });
            st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { targetExe + ",0" });
            st.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
        }
        catch { }
    }
}

public class SystemSetupWindow : Window
{
    readonly CheckBox _drvChk, _startMenuChk, _desktopChk;
    readonly TextBlock _status;
    readonly ProgressBar _bar;
    readonly Button _installBtn, _skipBtn;

    public SystemSetupWindow(bool driverMissing)
    {
        Title = "re-B.U.N.S — System & Driver Setup";
        Width = 560;
        Height = 390;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        Background = new LinearGradientBrush(Color.FromRgb(0x72, 0x38, 0x6C), Color.FromRgb(0x29, 0x14, 0x35), 65);
        Foreground = Brushes.White;
        System.Windows.Documents.TextElement.SetForeground(this, Brushes.White);

        var card = new Border
        {
            Margin = new Thickness(16),
            Background = new SolidColorBrush(Color.FromArgb(215, 0x22, 0x10, 0x2C)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(140, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(22)
        };

        var dock = new DockPanel();
        var hdr = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        DockPanel.SetDock(hdr, Dock.Top);
        hdr.Children.Add(new TextBlock
        {
            Text = driverMissing ? "⚠   REQUIRED DRIVER DETECTED MISSING" : "✓   SYSTEM & DRIVER SETUP",
            FontSize = 12,
            FontWeight = FontWeights.ExtraBold,
            Foreground = new SolidColorBrush(driverMissing ? Color.FromRgb(0xFF, 0xC8, 0x57) : Color.FromRgb(0x3D, 0xDC, 0x97))
        });
        hdr.Children.Add(new TextBlock
        {
            Text = driverMissing
                ? "Install ViGEmBus Virtual Controller Driver"
                : "re-B.U.N.S Driver & Shortcut Setup",
            FontSize = 20,
            FontWeight = FontWeights.ExtraBold,
            Margin = new Thickness(0, 4, 0, 4)
        });
        hdr.Children.Add(new TextBlock
        {
            Text = driverMissing
                ? "re-B.U.N.S detected that the ViGEmBus Virtual Controller Driver is not installed on this PC yet. Click 'Install & Continue' to install the bundled driver automatically."
                : "ViGEmBus Virtual Controller Driver is already installed and ready on this PC. You can repair the driver or create shortcuts below.",
            FontSize = 12.5,
            Foreground = new SolidColorBrush(Color.FromRgb(0xD6, 0xC4, 0xDE)),
            TextWrapping = TextWrapping.Wrap
        });
        dock.Children.Add(hdr);

        var footer = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        _status = new TextBlock
        {
            Text = "All required setup packages are bundled inside re-BUNS.exe (works offline).",
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromRgb(0xD6, 0xC4, 0xDE)),
            Margin = new Thickness(0, 0, 0, 6)
        };
        footer.Children.Add(_status);

        _bar = new ProgressBar
        {
            Height = 8, Minimum = 0, Maximum = 100, Value = 0,
            Visibility = Visibility.Collapsed,
            Foreground = new SolidColorBrush(Color.FromRgb(0x3D, 0xDC, 0x97)),
            Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x14, 0x38)),
            Margin = new Thickness(0, 0, 0, 10)
        };
        footer.Children.Add(_bar);

        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        _skipBtn = new Button
        {
            Content = driverMissing ? "Skip for Now" : "Close",
            Padding = new Thickness(16, 8, 16, 8),
            Margin = new Thickness(0, 0, 8, 0)
        };
        _skipBtn.Click += (_, _) => Close();

        _installBtn = new Button
        {
            Content = driverMissing ? "⚡  Install Driver & Continue" : "⚡  Apply Setup",
            Padding = new Thickness(20, 8, 20, 8),
            FontWeight = FontWeights.ExtraBold,
            Background = Brushes.White,
            Foreground = new SolidColorBrush(Color.FromRgb(0x1A, 0x0C, 0x24)),
            BorderBrush = Brushes.White
        };
        _installBtn.Click += InstallBtn_Click;
        btns.Children.Add(_skipBtn);
        btns.Children.Add(_installBtn);
        footer.Children.Add(btns);
        dock.Children.Add(footer);

        var body = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _drvChk = new CheckBox
        {
            Content = driverMissing
                ? "Install ViGEmBus Virtual Controller Driver (Required)"
                : "Reinstall / Repair ViGEmBus Virtual Controller Driver (Already installed ✓)",
            IsChecked = driverMissing,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold
        };
        _startMenuChk = new CheckBox
        {
            Content = "Create Start Menu Shortcut for re-B.U.N.S",
            IsChecked = true,
            FontSize = 13
        };
        _desktopChk = new CheckBox
        {
            Content = "Create Desktop Shortcut for re-B.U.N.S",
            IsChecked = false,
            FontSize = 13
        };
        body.Children.Add(_drvChk);
        body.Children.Add(_startMenuChk);
        body.Children.Add(_desktopChk);
        dock.Children.Add(body);

        card.Child = dock;
        Content = card;
    }

    async void InstallBtn_Click(object sender, RoutedEventArgs e)
    {
        _installBtn.IsEnabled = false;
        _skipBtn.IsEnabled = false;
        _bar.Visibility = Visibility.Visible;
        _bar.Value = 25;

        string exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "re-BUNS.exe");
        string dir = Path.GetDirectoryName(exe)!;

        if (_drvChk.IsChecked == true)
        {
            var (ok, msg) = await DriverHelper.InstallViGEmAsync(s => Dispatcher.Invoke(() => _status.Text = s));
            _bar.Value = 75;
            if (!ok)
            {
                MessageBox.Show(msg, "re-B.U.N.S Driver Setup", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        if (_startMenuChk.IsChecked == true)
        {
            string sm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "re-B.U.N.S.lnk");
            DriverHelper.CreateShortcut(sm, exe, dir, "re-B.U.N.S — GTA 6 Keyboard & Mouse to Xbox Controller");
        }
        if (_desktopChk.IsChecked == true)
        {
            string desk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "re-B.U.N.S.lnk");
            DriverHelper.CreateShortcut(desk, exe, dir, "re-B.U.N.S — GTA 6 Keyboard & Mouse to Xbox Controller");
        }

        _bar.Value = 100;
        _status.Text = "Setup complete!";
        await Task.Delay(250);
        DialogResult = true;
        Close();
    }
}

public class UpdateWindow : Window
{
    readonly ReleaseInfo _rel;
    readonly ProgressBar _bar;
    readonly TextBlock _status;
    readonly Button _installBtn;
    readonly Button _laterBtn;

    public UpdateWindow(ReleaseInfo rel)
    {
        _rel = rel;
        Title = $"re-B.U.N.S Update Available — {rel.TagName}";
        Width = 540;
        Height = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        Background = new SolidColorBrush(Color.FromRgb(0x22, 0x10, 0x2C));
        Foreground = Brushes.White;
        System.Windows.Documents.TextElement.SetForeground(this, Brushes.White);

        var root = new Border
        {
            Margin = new Thickness(16),
            Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x21, 0x28)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x3D, 0xDC, 0x97)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(20)
        };

        var dock = new DockPanel();

        // Header
        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(header, Dock.Top);
        header.Children.Add(new TextBlock
        {
            Text = "NEW GITHUB UPDATE AVAILABLE",
            FontSize = 11,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x3D, 0xDC, 0x97))
        });
        header.Children.Add(new TextBlock
        {
            Text = $"{rel.Title}  ({Updater.CurrentVersionString} → {rel.TagName})",
            FontSize = 20,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 4, 0, 2)
        });
        header.Children.Add(new TextBlock
        {
            Text = $"Repository: {AppSettings.Instance.GitHubRepo}   ·   Asset: {(string.IsNullOrEmpty(rel.AssetName) ? "Source release" : rel.AssetName)}",
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromRgb(0x8B, 0x91, 0xA0))
        });
        dock.Children.Add(header);

        // Footer buttons & progress
        var footer = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);

        _status = new TextBlock
        {
            Text = "Click 'Install Update & Restart' to automatically download and apply this update.",
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromRgb(0x8B, 0x91, 0xA0)),
            Margin = new Thickness(0, 0, 0, 6)
        };
        footer.Children.Add(_status);

        _bar = new ProgressBar
        {
            Height = 8,
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            Visibility = Visibility.Collapsed,
            Foreground = new SolidColorBrush(Color.FromRgb(0x3D, 0xDC, 0x97)),
            Background = new SolidColorBrush(Color.FromRgb(0x26, 0x2A, 0x33)),
            Margin = new Thickness(0, 0, 0, 12)
        };
        footer.Children.Add(_bar);

        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        _laterBtn = new Button
        {
            Content = "Remind Me Later",
            Padding = new Thickness(14, 8, 14, 8),
            Margin = new Thickness(0, 0, 8, 0)
        };
        _laterBtn.Click += (_, _) => Close();

        _installBtn = new Button
        {
            Content = "⬇  Install Update & Restart",
            Padding = new Thickness(18, 8, 18, 8),
            FontWeight = FontWeights.Bold,
            Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x8A, 0x5A)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x3D, 0xDC, 0x97))
        };
        _installBtn.Click += InstallBtn_Click;

        btns.Children.Add(_laterBtn);
        btns.Children.Add(_installBtn);
        footer.Children.Add(btns);
        dock.Children.Add(footer);

        // Release notes body
        var notesBox = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x15, 0x17, 0x1C)),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12)
        };
        var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        sv.Content = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(rel.Notes) ? "No release notes provided." : rel.Notes,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13,
            LineHeight = 20
        };
        notesBox.Child = sv;
        dock.Children.Add(notesBox);

        root.Child = dock;
        Content = root;
    }

    async void InstallBtn_Click(object sender, RoutedEventArgs e)
    {
        _installBtn.IsEnabled = false;
        _laterBtn.IsEnabled = false;
        _bar.Visibility = Visibility.Visible;
        try
        {
            await Updater.DownloadAndInstallUpdateAsync(_rel, (pct, msg) =>
            {
                Dispatcher.Invoke(() =>
                {
                    _bar.Value = pct;
                    _status.Text = msg;
                });
            });
        }
        catch (Exception ex)
        {
            _installBtn.IsEnabled = true;
            _laterBtn.IsEnabled = true;
            _status.Text = "Update failed: " + ex.Message;
            MessageBox.Show("Could not install update:\n" + ex.Message, "re-B.U.N.S Update", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
