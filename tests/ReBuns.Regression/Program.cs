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
    Require(Issues(Bind("Q", PadTarget.None), Bind("Q", PadTarget.RStickRotate), Bind("Q", PadTarget.A)).Count == 0));
Check("Both players can control one virtual pad", () =>
{
    Require(SharedPadInput.TryRead(new[] { 1 << 3, 0, 800, 200, 0, 500, -350 }, 1000, out var guest));
    uint buttons = 1u << (int)PadTarget.A;
    double lt = .6, rt = .1, lx = .7, ly = .2, rx = 0, ry = 0;
    guest.Merge(1016, ref buttons, ref lt, ref rt, ref lx, ref ly, ref rx, ref ry);
    Require(buttons == ((1u << (int)PadTarget.A) | (1u << (int)PadTarget.Y)));
    Require(lx == .7 && ly == .2 && rx == .5 && ry == -.35 && lt == .6 && rt == .8);
});
Check("Expired guest input releases every control", () =>
{
    Require(SharedPadInput.TryRead(new[] { 1, 0, 1000, 1000, 0, 0, 0 }, 1000, out var guest));
    uint buttons = 0;
    double lt = 0, rt = 0, lx = 0, ly = 0, rx = 0, ry = 0;
    guest.Merge(1000 + SharedPadInput.TimeoutMs, ref buttons, ref lt, ref rt, ref lx, ref ly, ref rx, ref ry);
    Require(buttons == 0 && rt == 0 && lx == 0);
});
Check("Invalid guest packets cannot change the controller", () =>
{
    Require(!SharedPadInput.TryRead(new[] { 0, 0, 0, 0, 1001, 0, 0 }, 1000, out _));
    Require(!SharedPadInput.TryRead(new[] { 1 << 14, 0, 0, 0, 0, 0, 0 }, 1000, out _));
    Require(!SharedPadInput.TryRead(new[] { 1, 0 }, 1000, out _));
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
Console.WriteLine($"{passed} regression checks passed.");
