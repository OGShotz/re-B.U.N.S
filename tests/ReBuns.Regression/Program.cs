using ReBuns;

// No driver, game, network requests, or writes to user settings are needed.
int passed = 0;
void Check(string name, Action test)
{
    var s = AppSettings.Instance;
    s.ResetHotkeys();
    s.WeaponWheelKeys = false;
    test();
    Console.WriteLine($"PASS {name}");
    passed++;
}
void Require(bool condition) { if (!condition) throw new Exception("Regression check failed."); }
Binding Bind(string input, PadTarget target, string scenario = "On Foot") =>
    new() { Input = input, Target = target, Scenario = scenario };
List<BindingCheck.Issue> Issues(params Binding[] bindings) =>
    BindingCheck.Run(new Profile { Bindings = bindings.ToList() });

Check("Default update repository", () =>
    Require(new AppSettings().GitHubRepo == "OGShotz/re-B.U.N.S"));
Check("Old update source migrates", () =>
    Require(AppSettings.ResolveUpdateRepository("  fazebuns/re-B.U.N.S  ") == AppSettings.DefaultGitHubRepo));
Check("Empty update source uses default", () =>
    Require(AppSettings.ResolveUpdateRepository(null) == AppSettings.DefaultGitHubRepo &&
            AppSettings.ResolveUpdateRepository(" ") == AppSettings.DefaultGitHubRepo));
Check("Custom update source stays configured", () =>
    Require(AppSettings.ResolveUpdateRepository("  example/custom  ") == "example/custom"));
Check("Stop chord does not reserve Backspace alone", () =>
    Require(Issues(Bind("Back", PadTarget.A)).Count == 0));
Check("Unmodified stop reserves its key", () =>
{
    AppSettings.Instance.StopRequiresCtrlAlt = false;
    Require(Issues(Bind("Back", PadTarget.A)).Single().Serious);
});
Check("Scenario shortcut reserves its key", () =>
    Require(Issues(Bind("F1", PadTarget.A)).Single().Text.Contains("On Foot scenario")));
Check("Disabled shortcut does not reserve its old key", () =>
{
    AppSettings.Instance.HotkeyOnFoot = "";
    Require(Issues(Bind("F1", PadTarget.A)).Count == 0);
});
Check("Invalid mouse scenario shortcut is ignored as in engine", () =>
{
    AppSettings.Instance.HotkeyOnFoot = "Mouse1";
    Require(Issues(Bind("Mouse1", PadTarget.A)).Count == 0);
});
Check("Mouse stick hold reserves its button", () =>
    Require(Issues(Bind("Mouse4", PadTarget.A)).Single().Text.Contains("Stick-hold")));
Check("Unsupported stick hold mouse button is ignored", () =>
{
    AppSettings.Instance.HotkeyStickHold = "Mouse1";
    Require(Issues(Bind("Mouse1", PadTarget.A)).Count == 0);
});
Check("Windows lock fallback reserves both Windows keys", () =>
    Require(Issues(Bind("RWin", PadTarget.A)).Single().Serious));
Check("Disabled Windows fallback releases Windows keys", () =>
{
    AppSettings.Instance.LockAlsoWindowsKey = false;
    Require(Issues(Bind("RWin", PadTarget.A)).Count == 0);
});
Check("Explicit Windows lock reserves both Windows keys", () =>
{
    AppSettings.Instance.LockAlsoWindowsKey = false;
    AppSettings.Instance.HotkeyLock = "LWin";
    Require(Issues(Bind("RWin", PadTarget.A)).Single().Serious);
});
Check("Disabled Loadout shortcuts do not reserve number keys", () =>
    Require(Issues(Bind("D1", PadTarget.A)).Count == 0));
Check("Enabled custom Loadout shortcut reserves its key", () =>
{
    AppSettings.Instance.WeaponWheelKeys = true;
    AppSettings.Instance.WeaponWheelSlotKeys = new[] { "Q" };
    Require(Issues(Bind("Q", PadTarget.A)).Single().Text.Contains("Loadout slot 1"));
});
Check("Null Loadout shortcuts use engine defaults", () =>
{
    AppSettings.Instance.WeaponWheelKeys = true;
    AppSettings.Instance.WeaponWheelSlotKeys = null;
    Require(Issues(Bind("D1", PadTarget.A)).Single().Serious);
});
Check("Aliases of a single key can conflict", () =>
    Require(Issues(Bind("Return", PadTarget.A), Bind("Enter", PadTarget.B)).Single().Serious));
Check("Aliases are not reported as two different keys", () =>
    Require(Issues(Bind("Return", PadTarget.A), Bind("Enter", PadTarget.A)).Count == 0));
Check("Scenario binding overrides global alias without a conflict", () =>
    Require(Issues(Bind("Return", PadTarget.A, "All"), Bind("Enter", PadTarget.B)).Count == 0));
Check("Global and scenario keys on one action are reported", () =>
{
    var issue = Issues(Bind("Q", PadTarget.A, "All"), Bind("E", PadTarget.A)).Single();
    Require(!issue.Serious && issue.Text.Contains("On Foot") && issue.Inputs.Length == 2);
});
Check("Different scenarios do not conflict", () =>
    Require(Issues(Bind("Q", PadTarget.A), Bind("Q", PadTarget.B, "Aiming")).Count == 0));
Check("Null and All scenarios share global context", () =>
    Require(Issues(Bind("Q", PadTarget.A, null), Bind("Q", PadTarget.B, "All")).Single().Serious));
Check("Global-only warnings are not repeated for every scenario", () =>
    Require(Issues(Bind("Q", PadTarget.A, "All"), Bind("E", PadTarget.A, "All"), Bind("W", PadTarget.X)).Count == 1));
Check("Selected-key filtering understands aliases", () =>
{
    var p = new Profile { Bindings = new() { Bind("Enter", PadTarget.A), Bind("Return", PadTarget.B), Bind("Q", PadTarget.X), Bind("Q", PadTarget.Y) } };
    Require(BindingCheck.Run(p, "Return").Single().Inputs.Contains("Enter"));
});
Check("Engine-ignored bindings do not create false conflicts", () =>
    Require(Issues(Bind("Q", PadTarget.None), Bind("Q", PadTarget.RStickRotate), Bind("Q", PadTarget.DUpDown), Bind("Q", PadTarget.A)).Count == 0));
Check("Built-in presets scroll to zoom while aiming", () =>
{
    foreach (var layout in new[] { GtaLayoutId.ReBuns, GtaLayoutId.Default, GtaLayoutId.Classic, GtaLayoutId.LeftHanded })
    {
        var profile = Profile.CreateGta6Preset(layout);
        Require(profile.Bindings.Single(b => b.Input == "WheelUp" && b.Scenario == "Aiming").Target == PadTarget.DUp);
        Require(profile.Bindings.Single(b => b.Input == "WheelDown" && b.Scenario == "Aiming").Target == PadTarget.DDown);
        Require(profile.Bindings.Any(b => b.Input == "WheelUp" && b.Scenario != "Aiming" && b.Target == PadTarget.Y));
    }
});
Check("Scope zoom additions preserve customized bindings", () =>
{
    var profile = new Profile { Bindings = new() { Bind("WheelUp", PadTarget.X, "All"), Bind("OemMinus", PadTarget.DDown, "Aiming") } };
    profile.AddScopeZoomBinds();
    Require(profile.Bindings.Count == 2);
    var preset = Profile.CreateGta6Preset(GtaLayoutId.Default);
    preset.Bindings.RemoveAll(b => b.Scenario == "Aiming");
    preset.AddScopeZoomBinds();
    preset.AddScopeZoomBinds();
    Require(preset.Bindings.Count(b => b.Scenario == "Aiming" && b.Target is PadTarget.DUp or PadTarget.DDown) == 2);
});
Check("Old prompt text settings no longer enter the app", () =>
{
    const string oldSettings = """
        {"OverlayEnabled":true,"OverlayReadText":true,"OverlayDetectByText":true,"PromptWords":{"break in":{"X":6,"Y":1}}}
        """;
    var settings = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(oldSettings);
    Require(settings.OverlayEnabled);
    using var saved = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(settings));
    foreach (var key in new[] { "OverlayReadText", "OverlayDetectByText", "PromptWords" })
        Require(!saved.RootElement.TryGetProperty(key, out _));
});
Check("Automatic turn signals start quickly and cancel after the minimum duration on straight steering", () =>
{
    const uint left = 1u << (int)PadTarget.DLeft;
    var signals = new Engine.TurnSignals();
    Require(signals.Step(0, -1, 0) == 0);
    Require(signals.Step(74, -1, 0) == 0);
    Require(signals.Step(74, 0, 0) == 0);
    Require(signals.Step(100, -1, 0) == 0);
    Require(signals.Step(175, -1, 0) == left);
    Require(signals.Step(264, -1, 0) == left);
    Require(signals.Step(265, -1, 0) == 0);
    Require(signals.Step(300, 0, 0) == 0);
    Require(signals.Step(2374, 0, 0) == 0);
    Require(signals.Step(2375, 0, 0) == left);
    Require(signals.Step(2464, 0, 0) == left);
    Require(signals.Step(2465, 0, 0) == 0);
    Require(signals.Step(3000, 0, 0) == 0);
    Require(signals.Step(3001, -1, 0) == 0);
    Require(signals.Step(3076, -1, 0) == left);
    Require(signals.Step(6000, -1, 0) == 0);
    Require(signals.Step(6001, 0, 0) == 0);
    Require(signals.Step(6650, 0, 0) == 0);
    Require(signals.Step(6651, 0, 0) == left);
});
Check("Reversing a turn cancels the old signal before tapping the new direction", () =>
{
    const uint left = 1u << (int)PadTarget.DLeft;
    const uint right = 1u << (int)PadTarget.DRight;
    var signals = new Engine.TurnSignals();
    Require(signals.Step(0, -1, 0) == 0);
    Require(signals.Step(75, -1, 0) == left);
    Require(signals.Step(200, 1, 0) == 0);
    Require(signals.Step(275, 1, 0) == left);
    Require(signals.Step(365, 1, 0) == 0);
    Require(signals.Step(414, 1, 0) == 0);
    Require(signals.Step(415, 1, 0) == right);
});
Check("Manual D-pad input takes priority over automatic turn signals", () =>
{
    const uint up = 1u << (int)PadTarget.DUp;
    const uint right = 1u << (int)PadTarget.DRight;
    var signals = new Engine.TurnSignals();
    Require(signals.Step(0, -1, 0) == 0);
    Require(signals.Step(75, -1, up) == 0);
    Require(signals.Step(125, -1, 0) == 0);
    Require(signals.Step(200, 1, 0) == 0);
    Require(signals.Step(275, 1, 0) == right);
    Require(signals.Step(450, 0, right) == 0);
    Require(signals.Step(3000, 0, 0) == 0);
    Require(!new AppSettings().AutoTurnSignals);
});
Check("Map controls require consecutive detections and respect the manual override", () =>
{
    var map = new MapControls();
    map.Observe(true, 0); map.Observe(true, 200);
    Require(!map.Active(200, true));
    map.Observe(true, 400);
    Require(map.Active(400, true));
    map.Toggle(450, true); map.Observe(true, 600);
    Require(!map.Active(600, true));
    map.Observe(false, 800); map.Observe(false, 1000); map.Observe(false, 1200);
    map.Observe(true, 1400); map.Observe(true, 1600); map.Observe(true, 1800);
    Require(map.Active(1800, true) && !map.Active(3500, true));
    map.Toggle(3600, false);
    Require(map.Active(3600, false));
});
Check("Bundled map model loads and rejects a blank screen", () =>
{
    using var frame = new OpenCvSharp.Mat(144, 256, OpenCvSharp.MatType.CV_8UC4, OpenCvSharp.Scalar.Black);
    Require(!new MapClassifier().IsMap(frame));
});
Console.WriteLine($"{passed} regression checks passed.");
