namespace ReBuns;

/// <summary>Finds bindings that fight each other: one key doing two things at once, two keys on one action, keys swallowed by a hotkey.</summary>
public static class BindingCheck
{
    public sealed record Issue(string Text, bool Serious, string[] Inputs);

    static string Sc(Binding b) => string.IsNullOrEmpty(b.Scenario) ? "All" : b.Scenario;
    static bool Global(Binding b) => Sc(b).Equals("All", StringComparison.OrdinalIgnoreCase);
    // Keyboard hotkeys accept keyboard keys only; stick hold also accepts Mouse3/4/5.
    static bool KeyboardKey(string key) => InputNames.ToCode(key) is > 6 and < 0x100;

    public static List<Issue> Run(Profile p, string onlyInput = null)
    {
        var list = new List<Issue>();
        if (p == null) return list;
        var s = AppSettings.Instance;
        var hot = new List<(string Key, string Name)>
        {
            (s.HotkeyOnFoot, "On Foot scenario hotkey"), (s.HotkeyVehicles, "Vehicles scenario hotkey"), (s.HotkeyMelee, "Melee scenario hotkey"),
            (s.HotkeyAiming, "Aiming scenario hotkey"), (s.HotkeyBicycle, "Bicycle scenario hotkey"), (s.HotkeyAircraft, "Aircraft scenario hotkey"),
            (s.HotkeyLock, "Lock / Unlock hotkey"), (s.HotkeyMap, "Map controls hotkey")
        };
        hot.RemoveAll(h => !KeyboardKey(h.Key));
        if (!s.StopRequiresCtrlAlt && KeyboardKey(s.HotkeyStop)) hot.Add((s.HotkeyStop, "Stop hotkey"));
        if (InputNames.ToCode(s.HotkeyStickHold) is > 3 and < 0x100) hot.Add((s.HotkeyStickHold, "Stick-hold hotkey"));
        if (s.LockAlsoWindowsKey || InputNames.ToCode(s.HotkeyLock) is 0x5B or 0x5C)
        {
            hot.Add(("LWin", "Lock / Unlock hotkey"));
            hot.Add(("RWin", "Lock / Unlock hotkey"));
        }
        if (s.WeaponWheelKeys)
        {
            var slots = s.WeaponWheelSlotKeys ?? AppSettings.DefaultWheelKeys();
            for (int i = 0; i < Math.Min(8, slots.Length); i++)
                if (KeyboardKey(slots[i])) hot.Add((slots[i], $"Loadout slot {i + 1} shortcut"));
        }
        var binds = p.Bindings.Where(b => b.Target != PadTarget.None && !PadTargets.IsOverlayOnly(b.Target) && InputNames.ToCode(b.Input) > 0).ToList();

        // 1) a hotkey is consumed by the app, so a binding on the same key never fires
        foreach (var b in binds)
            foreach (var (key, name) in hot.Distinct())
                if (!string.IsNullOrEmpty(key) && InputNames.SameKey(b.Input, key))
                    list.Add(new Issue($"{InputNames.Pretty(b.Input)} is the {name}, so its binding to {b.Target} ({Sc(b)}) never fires. Change the hotkey or the binding.", true, new[] { b.Input }));

        var scenarios = binds.Where(b => !Global(b)).Select(Sc).Distinct(StringComparer.OrdinalIgnoreCase).Prepend("All");
        foreach (var scenario in scenarios)
        {
            var specific = binds.Where(b => !Global(b) && Sc(b).Equals(scenario, StringComparison.OrdinalIgnoreCase)).ToList();
            var overridden = specific.Select(b => InputNames.ToCode(b.Input)).ToHashSet();
            var effective = specific.Concat(binds.Where(b => Global(b) && !overridden.Contains(InputNames.ToCode(b.Input)))).ToList();
            // Global-only issues are reported once under All, rather than repeated for every scenario.
            bool Report(IEnumerable<Binding> group) => scenario == "All" || group.Any(b => !Global(b));
            // 2) one key (same trigger) doing two things at once
            foreach (var g in effective.Where(b => b.Activator == KeyActivator.Regular).GroupBy(b => InputNames.ToCode(b.Input)))
            {
                var targets = g.Select(b => b.Target).Distinct().ToList();
                if (targets.Count > 1 && Report(g))
                    list.Add(new Issue($"[{scenario}] {InputNames.Pretty(g.First().Input)} presses {string.Join(" + ", targets)} at the same time.", true, g.Select(b => b.Input).Distinct().ToArray()));
            }
            // 3) two keys on one action (often on purpose, e.g. W and Up)
            foreach (var g in effective.Where(b => b.Activator == KeyActivator.Regular).GroupBy(b => b.Target))
            {
                var keys = g.GroupBy(b => InputNames.ToCode(b.Input)).Select(k => k.First().Input).ToList();
                if (keys.Count > 1 && Report(g))
                    list.Add(new Issue($"[{scenario}] {g.Key} is bound to {string.Join(" and ", keys.Select(InputNames.Pretty))}. Fine if you meant it.", false, keys.ToArray()));
            }
        }

        if (onlyInput != null) list = list.Where(i => i.Inputs.Any(x => InputNames.SameKey(x, onlyInput))).ToList();
        return list;
    }
}
