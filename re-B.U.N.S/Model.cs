using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ReBuns;

public enum PadTarget
{
    None,
    A, B, X, Y, LB, RB, Back, Start, Guide, LS, RS,
    DUp, DDown, DLeft, DRight,
    LT, RT,
    LStickUp, LStickDown, LStickLeft, LStickRight,
    RStickUp, RStickDown, RStickLeft, RStickRight,
    RStickRotate, // overlay only ("rotate the right stick" prompt, e.g. the key cloner); never sent to the pad
    RStickUpDown, // overlay only ("move the right stick up/down" prompt, e.g. scrolling); never sent to the pad
    Focus,        // presses L3 + R3 together. Its own target, so its key (Caps) is never shown as the L3 / R3 key on the overlay
    DUpDown,      // overlay only (D-pad up and down on a single prompt)
}

public static class PadTargets
{
    /// <summary>Targets a key can be bound to (excludes overlay-only ones).</summary>
    public static readonly PadTarget[] Bindable = Enum.GetValues<PadTarget>().Where(t => !IsOverlayOnly(t)).ToArray();

    public static bool IsOverlayOnly(PadTarget t) => t is PadTarget.RStickRotate or PadTarget.RStickUpDown or PadTarget.DUpDown;
}

/// <summary>How the physical key / mouse button triggers the binding.</summary>
public enum KeyActivator
{
    Regular,    // 1:1 while pressed (tapping key = tap controller button, holding key = hold controller button)
    SingleTap,  // Triggers on quick tap (< 220 ms)
    LongHold,   // Triggers when held (>= 260 ms)
    DoubleTap   // Triggers when double-tapped within 280 ms
}

/// <summary>What the virtual controller button does when triggered.</summary>
public enum BindMode
{
    Hold,       // Held while key is active (1:1)
    TapPulse,   // Quick 90 ms controller tap
    HoldPulse,  // 650 ms controller hold (triggers GTA 6 HOLD actions like Loadout / Waink App / Rest)
    Toggle,     // Latches on/off
    Turbo       // Rapid repeat while held
}

public enum MouseStick { Right, Left, None }

public enum UnlockMode { Toggle, Hold }

/// <summary>The 4 Built-in GTA 6 Presets: #1 ReBuns + the 3 in-game Control Schemes (Default, Classic, Left-Handed).</summary>
public enum GtaLayoutId
{
    Custom = 0,
    ReBuns = 1,      // 1 / 4: ★ ReBuns (exact 1:1 custom keybind preset)
    Default = 2,     // 2 / 4: GTA 6 Default
    Classic = 3,     // 3 / 4: GTA 6 Classic
    LeftHanded = 4   // 4 / 4: GTA 6 Left-Handed
}

public enum SchematicHoldView
{
    TapAndHold = 0,
    TapOnly = 1,
    HoldOnly = 2
}

public enum ControllerType
{
    Xbox = 0,
    PlayStation = 1
}

public static class ControllerNames
{
    public static string ButtonName(PadTarget target, ControllerType type) => type switch
    {
        ControllerType.PlayStation => target switch
        {
            PadTarget.A => "✕ Cross",
            PadTarget.B => "○ Circle",
            PadTarget.X => "□ Square",
            PadTarget.Y => "△ Triangle",
            PadTarget.LB => "L1",
            PadTarget.RB => "R1",
            PadTarget.LT => "L2",
            PadTarget.RT => "R2",
            PadTarget.LS => "L3",
            PadTarget.RS => "R3",
            PadTarget.Back => "Share / Touchpad",
            PadTarget.Start => "Options",
            PadTarget.Guide => "PS Button",
            PadTarget.DUp => "D-Pad ↑",
            PadTarget.DDown => "D-Pad ↓",
            PadTarget.DLeft => "D-Pad ←",
            PadTarget.DRight => "D-Pad →",
            PadTarget.LStickUp => "Left Stick ↑",
            PadTarget.LStickDown => "Left Stick ↓",
            PadTarget.LStickLeft => "Left Stick ←",
            PadTarget.LStickRight => "Left Stick →",
            PadTarget.RStickUp => "Right Stick ↑",
            PadTarget.RStickDown => "Right Stick ↓",
            PadTarget.RStickLeft => "Right Stick ←",
            PadTarget.RStickRight => "Right Stick →",
            PadTarget.RStickRotate => "Right Stick ⟳",
            PadTarget.RStickUpDown => "Right Stick ↕",
            PadTarget.Focus => "Focus (L3 + R3)",
            _ => target.ToString()
        },
        _ => target switch
        {
            PadTarget.A => "A",
            PadTarget.B => "B",
            PadTarget.X => "X",
            PadTarget.Y => "Y",
            PadTarget.LB => "LB",
            PadTarget.RB => "RB",
            PadTarget.LT => "LT",
            PadTarget.RT => "RT",
            PadTarget.LS => "L3",
            PadTarget.RS => "R3",
            PadTarget.Back => "Back / View",
            PadTarget.Start => "Start / Menu",
            PadTarget.Guide => "Xbox Guide",
            PadTarget.DUp => "D-Pad ↑",
            PadTarget.DDown => "D-Pad ↓",
            PadTarget.DLeft => "D-Pad ←",
            PadTarget.DRight => "D-Pad →",
            PadTarget.LStickUp => "Left Stick ↑",
            PadTarget.LStickDown => "Left Stick ↓",
            PadTarget.LStickLeft => "Left Stick ←",
            PadTarget.LStickRight => "Left Stick →",
            PadTarget.RStickUp => "Right Stick ↑",
            PadTarget.RStickDown => "Right Stick ↓",
            PadTarget.RStickLeft => "Right Stick ←",
            PadTarget.RStickRight => "Right Stick →",
            PadTarget.RStickRotate => "Right Stick ⟳",
            PadTarget.RStickUpDown => "Right Stick ↕",
            PadTarget.Focus => "Focus (L3 + R3)",
            _ => target.ToString()
        }
    };

    public static string Glyph(PadTarget target, ControllerType type) => type switch
    {
        ControllerType.PlayStation => target switch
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
            PadTarget.Back => "SHARE",
            PadTarget.Start => "OPT",
            PadTarget.Guide => "PS",
            PadTarget.DUp => "✚↑",
            PadTarget.DDown => "✚↓",
            PadTarget.DLeft => "✚←",
            PadTarget.DRight => "✚→",
            PadTarget.LStickUp or PadTarget.LStickDown or PadTarget.LStickLeft or PadTarget.LStickRight => "L",
            PadTarget.RStickUp or PadTarget.RStickDown or PadTarget.RStickLeft or PadTarget.RStickRight => "R",
            PadTarget.Focus => "L3+R3",
            _ => target.ToString()
        },
        _ => target switch
        {
            PadTarget.A => "A",
            PadTarget.B => "B",
            PadTarget.X => "X",
            PadTarget.Y => "Y",
            PadTarget.LB => "LB",
            PadTarget.RB => "RB",
            PadTarget.LT => "LT",
            PadTarget.RT => "RT",
            PadTarget.LS => "L3",
            PadTarget.RS => "R3",
            PadTarget.Back => "⧉",
            PadTarget.Start => "≡",
            PadTarget.Guide => "❖",
            PadTarget.DUp => "✚↑",
            PadTarget.DDown => "✚↓",
            PadTarget.DLeft => "✚←",
            PadTarget.DRight => "✚→",
            PadTarget.LStickUp or PadTarget.LStickDown or PadTarget.LStickLeft or PadTarget.LStickRight => "L",
            PadTarget.RStickUp or PadTarget.RStickDown or PadTarget.RStickLeft or PadTarget.RStickRight => "R",
            PadTarget.Focus => "L3+R3",
            _ => target.ToString()
        }
    };

    public static string FormatLabel(string label, ControllerType type)
    {
        if (string.IsNullOrEmpty(label) || type != ControllerType.PlayStation) return label;
        // whole words only: "PARTNER" / "DEFAULT" must not become "PAR2NER" / "DEFAUL2"
        return System.Text.RegularExpressions.Regex.Replace(label, @"\b(LB|RB|LT|RT)\b", m => m.Value switch
            {
                "LB" => "L1", "RB" => "R1", "LT" => "L2", _ => "R2"
            })
            .Replace("/ B)", "/ ○)")
            .Replace("/ A)", "/ ✕)")
            .Replace("/ X)", "/ □)")
            .Replace("/ Y)", "/ △)");
    }
}

public record CalloutSpec(
    PadTarget Target,
    string ButtonGlyph,
    string TapLabel,
    string HoldLabel,   // null if same as TapLabel
    bool IsLeft);

public class GtaLayoutInfo
{
    public GtaLayoutId Id { get; init; }
    public int Index { get; init; } // 1..4
    public string SchemeName { get; init; } = "";
    public string ProfileName { get; init; } = "";
    public string Subtitle { get; init; } = "";
    public string Summary { get; init; } = "";
    public CalloutSpec[] Callouts { get; init; } = Array.Empty<CalloutSpec>();
}

public class Binding
{
    public string Input { get; set; } = "";
    public PadTarget Target { get; set; }
    public KeyActivator Activator { get; set; } = KeyActivator.Regular;
    public BindMode Mode { get; set; } = BindMode.Hold;
    public int Amount { get; set; } = 100;
    public int TurboMs { get; set; } = 60;
    public string Note { get; set; } = "";
    public string Scenario { get; set; } = "On Foot";
}

public class MouseSettings
{
    public MouseStick Stick { get; set; } = MouseStick.Right;
    public double SensitivityX { get; set; } = 14.0;
    public double SensitivityY { get; set; } = 14.0;
    public double AntiDeadzone { get; set; } = 32.5;
    public double Curve { get; set; } = 1.0;
    public double SmoothingMs { get; set; } = 12.0;
    public bool InvertY { get; set; }
    /// <summary>Flick carry: mouse movement beyond full stick is kept and paid out by holding full stick up to this long (0 = off).</summary>
    public double FlickCarryMs { get; set; } = 400.0;
}

public class Profile
{
    public string Name { get; set; } = "New Profile";
    public GtaLayoutId LayoutId { get; set; } = GtaLayoutId.Custom;

    /// <summary>For a custom profile: the in-game control scheme it is made for (its labels, Left-Handed wheel ...).
    /// Custom = not known yet (worked out from the binds on load).</summary>
    public GtaLayoutId BaseLayout { get; set; } = GtaLayoutId.Custom;

    /// <summary>The in-game control scheme this profile's labels and scheme logic follow.</summary>
    [JsonIgnore]
    public GtaLayoutId SchemeId => LayoutId != GtaLayoutId.Custom ? LayoutId
        : BaseLayout != GtaLayoutId.Custom ? BaseLayout : GtaLayoutId.Default;

    /// <summary>The built-in scheme whose binds this profile shares the most of (what it was most likely copied from).</summary>
    public GtaLayoutId GuessBaseLayout()
    {
        static HashSet<(int, PadTarget, string)> Set(IEnumerable<Binding> bs) =>
            new(bs.Select(b => (InputNames.ToCode(b.Input), b.Target, string.IsNullOrEmpty(b.Scenario) ? "All" : b.Scenario)));
        var mine = Set(Bindings);
        // shared / all (Jaccard), so a scheme with more binds doesn't win just by being bigger
        double Score(GtaLayoutId id)
        {
            var theirs = Set(CreateGta6Preset(id).Bindings);
            int both = theirs.Count(mine.Contains);
            return both / (double)(mine.Count + theirs.Count - both);
        }
        return GtaLayouts.Select(i => i.Id)
            .OrderByDescending(Score)
            .ThenBy(id => id == GtaLayoutId.Default ? 0 : 1)
            .First();
    }
    public ControllerType ControllerType { get; set; } = ControllerType.Xbox;
    public string ActiveScenario { get; set; } = "On Foot";
    public List<string> Processes { get; set; } = new();
    public bool OnlyWhenProcessFocused { get; set; }
    public bool BlockUnmappedKeys { get; set; }
    public UnlockMode UnlockMode { get; set; } = UnlockMode.Toggle;
    public MouseSettings Mouse { get; set; } = new();
    public List<Binding> Bindings { get; set; } = new();

    /// <summary>Bumped whenever the built-in preset bindings change so saved copies get refreshed.</summary>
    public int PresetVersion { get; set; }
    public const int CurrentPresetVersion = 3;
    /// <summary>Presets saved before this version get their bindings rebuilt; newer ones only get additions (3: Caps = Focus).</summary>
    const int RebuildBelowPresetVersion = 2;

    /// <summary>One-time fixes already applied to this saved profile.</summary>
    public int FixLevel { get; set; }
    public const int CurrentFixLevel = 5;

    internal void AddScopeZoomBinds()
    {
        const string aiming = "Aiming";
        Add("WheelUp", PadTarget.DUp, "Zoom scope in");
        Add("WheelDown", PadTarget.DDown, "Zoom scope out");

        void Add(string wheel, PadTarget target, string note)
        {
            if (Bindings.Any(b => string.Equals(b.Scenario, aiming, StringComparison.OrdinalIgnoreCase) &&
                (b.Target == target || InputNames.SameKey(b.Input, wheel)))) return;
            if (Bindings.Any(b => InputNames.SameKey(b.Input, wheel) &&
                (string.IsNullOrEmpty(b.Scenario) || string.Equals(b.Scenario, "All", StringComparison.OrdinalIgnoreCase)) &&
                (b.Target != PadTarget.Y || b.Note != "INTERACT / Cycle (Y)" ||
                 b.Activator != KeyActivator.Regular || b.Mode != BindMode.Hold || b.Amount != 100))) return;
            Bindings.Add(new Binding { Input = wheel, Target = target, Note = note, Scenario = aiming });
        }
    }

    /// <summary>Riding a bike, per game scheme (bicycle controls: Default RT pedal / LT brake / B bunnyhop / A sprint / L3 bell;
    /// Classic A pedal+sprint / RT front brake / LT rear brake / X bunnyhop; Left-Handed mirrors and swaps Bell (A) with
    /// Sprint (R3)). W pedals, S brakes, Space bunnyhops, Shift sprints, E rings the bell, L-Click shoots.</summary>
    public static List<Binding> BicycleBinds(GtaLayoutId scheme)
    {
        const string Bk = "Bicycle";
        var list = new List<Binding>();
        void B(string k, PadTarget t, string n) => list.Add(new Binding { Input = k, Target = t, Note = n, Scenario = Bk });
        string N(PadTarget t) => InputNames.ShortTarget(t);
        bool lh = scheme == GtaLayoutId.LeftHanded, classic = scheme == GtaLayoutId.Classic;
        var pedal = classic ? PadTarget.A : lh ? PadTarget.LT : PadTarget.RT;
        var brake = lh ? PadTarget.RT : PadTarget.LT;
        var hop = classic ? PadTarget.X : PadTarget.B;
        var sprint = lh ? PadTarget.RS : PadTarget.A;
        var bell = lh ? PadTarget.A : PadTarget.LS;
        var shoot = lh ? PadTarget.LB : PadTarget.RB;
        var look = lh ? PadTarget.LS : PadTarget.RS;
        B("W", pedal, $"Pedal ({N(pedal)})");
        B("S", brake, $"{(classic ? "Rear Brake / Reverse" : "Brake / Reverse")} ({N(brake)})");
        B("A", lh ? PadTarget.RStickLeft : PadTarget.LStickLeft, "Steer Left");
        B("D", lh ? PadTarget.RStickRight : PadTarget.LStickRight, "Steer Right");
        B("Space", hop, $"Bunnyhop ({N(hop)})");
        B("LShiftKey", sprint, $"Sprint ({N(sprint)})");
        B("E", bell, $"Bell ({N(bell)})");
        B("Mouse1", shoot, $"Shoot ({N(shoot)})");
        if (classic) B("Mouse2", PadTarget.RT, "Front Brake (RT)");
        B("F", PadTarget.Y, "Dismount (Y)");
        B("C", look, $"Look Behind ({N(look)})");
        return list;
    }

    /// <summary>Flying a helicopter or plane. The left stick pitches and rolls (leaning forward flies forward), the triggers climb
    /// and descend, X / B yaw. Left-Handed mirrors the sticks, triggers and bumpers. W/S/A/D pitch and roll, Space climbs,
    /// Ctrl descends, Q / E yaw, G undercarriage, L-Click shoots, F exits.</summary>
    public static List<Binding> AircraftBinds(GtaLayoutId scheme)
    {
        const string Ac = "Aircraft";
        var list = new List<Binding>();
        void B(string k, PadTarget t, string n) => list.Add(new Binding { Input = k, Target = t, Note = n, Scenario = Ac });
        string N(PadTarget t) => InputNames.ShortTarget(t);
        bool lh = scheme == GtaLayoutId.LeftHanded;
        var up = lh ? PadTarget.LT : PadTarget.RT;
        var down = lh ? PadTarget.RT : PadTarget.LT;
        var shoot = lh ? PadTarget.LB : PadTarget.RB;
        var gear = lh ? PadTarget.RS : PadTarget.LS;
        var look = lh ? PadTarget.LS : PadTarget.RS;
        B("W", lh ? PadTarget.RStickUp : PadTarget.LStickUp, "Pitch Forward / Fly Forward");
        B("S", lh ? PadTarget.RStickDown : PadTarget.LStickDown, "Pitch Back / Slow Down");
        B("A", lh ? PadTarget.RStickLeft : PadTarget.LStickLeft, "Roll Left");
        B("D", lh ? PadTarget.RStickRight : PadTarget.LStickRight, "Roll Right");
        B("Space", up, $"Climb / Throttle Up ({N(up)})");
        B("LControlKey", down, $"Descend / Throttle Down ({N(down)})");
        B("Q", PadTarget.X, "Yaw Left (X)");
        B("E", PadTarget.B, "Yaw Right (B)");
        B("G", gear, $"Undercarriage ({N(gear)})");
        B("Mouse1", shoot, $"Shoot ({N(shoot)})");
        B("F", PadTarget.Y, "Exit Vehicle (Y)");
        B("C", look, $"Look Behind ({N(look)})");
        return list;
    }

    /// <summary>The game's Headlights button while driving: X in Classic, B in the other schemes.</summary>
    public static PadTarget HeadlightsButton(GtaLayoutId scheme) => scheme == GtaLayoutId.Classic ? PadTarget.X : PadTarget.B;

    /// <summary>Fixes binds that older versions set up wrong, only where the old default bind is still untouched
    /// (same key, scenario and note), so the user's own changes are kept.</summary>
    bool ApplyFixes()
    {
        if (FixLevel >= CurrentFixLevel) return false;
        const string V = "Land / Water Vehicles";
        if (FixLevel < 2 && !Bindings.Any(b => b.Scenario == V && InputNames.SameKey(b.Input, "LShiftKey")))
        {
            // L-Shift turns the headlights on / off while driving (it used to carry Run into the car)
            var h = HeadlightsButton(SchemeId);
            Bindings.Add(new Binding { Input = "LShiftKey", Target = h, Note = $"Headlights ({InputNames.ShortTarget(h)})", Scenario = V });
        }
        // 3: bike controls (before, a bike used the On Foot or car binds, which press the wrong buttons on a bike)
        if (FixLevel < 3 && !Bindings.Any(b => b.Scenario == "Bicycle"))
            Bindings.AddRange(BicycleBinds(SchemeId));
        // 4: flight controls (before, a helicopter or plane used the car binds)
        if (FixLevel < 4 && !Bindings.Any(b => b.Scenario == "Aircraft"))
            Bindings.AddRange(AircraftBinds(SchemeId));
        if (FixLevel < 5 && LayoutId != GtaLayoutId.Custom)
            AddScopeZoomBinds();
        if (FixLevel < 1)
        foreach (var b in Bindings.Where(b => b.Scenario == V))
        {
            // Space was put on the shoot button (RB / LB) as "Handbrake"; the game's handbrake is A
            if (InputNames.SameKey(b.Input, "Space") && b.Target != PadTarget.A && (b.Note ?? "").StartsWith("Handbrake (", StringComparison.OrdinalIgnoreCase))
            { b.Target = PadTarget.A; b.Note = "Handbrake (A)"; }
            // that button is the game's Shoot, not "drive-by shoot while aiming"
            else if ((b.Note ?? "").StartsWith("Drive-by Shoot (", StringComparison.OrdinalIgnoreCase))
                b.Note = $"Shoot ({InputNames.ShortTarget(b.Target)})";
        }
        FixLevel = CurrentFixLevel;
        return true;
    }

    /// <summary>Saved profiles get the Focus (L3 + R3) bind on Caps once, unless they already have a Focus bind or use Caps.</summary>
    public bool FocusBindAdded { get; set; }

    bool AddFocusBindOnce()
    {
        if (FocusBindAdded) return false;
        FocusBindAdded = true;
        if (!Bindings.Any(b => b.Target == PadTarget.Focus) &&
            !Bindings.Any(b => InputNames.SameKey(b.Input, "Capital")))
            Bindings.Add(new Binding { Input = "Capital", Target = PadTarget.Focus, Note = "FOCUS (L3 + R3)", Scenario = "All" });
        return true;
    }

    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>The 4 built-in presets: #1 ReBuns + #2 Default + #3 Classic + #4 Left-Handed.</summary>
    public static readonly GtaLayoutInfo[] GtaLayouts =
    {
        new()
        {
            Id = GtaLayoutId.ReBuns,
            Index = 1,
            SchemeName = "★ re-B.U.N.S",
            ProfileName = "GTA 6 — 1/4 ★ re-B.U.N.S",
            Subtitle = "1 / 4  ·  re-B.U.N.S Custom Preset (Q/Tab=LB, E/M3=RB, Ctrl/C=R3, X/Back=B, R=X, F/Wheel=Y, Shift=L3, Space=A)",
            Summary = "re-B.U.N.S custom GTA 6 keybinds: Q & Tab → LB, E & Middle-Click → RB, L-Ctrl & C → R3, X & Backspace → B, R → X, F & Wheel → Y, L-Shift → L3, Space & Enter → A, B/N/Z/T + Arrows → D-Pad, V/M → Back, Esc/, → Start.",
            Callouts = new CalloutSpec[]
            {
                // Left side
                new(PadTarget.Back,       "⧉",  "MAP (M / V)",          null,               true),
                new(PadTarget.LB,         "LB", "HOLSTER (Q / Tab)",    "LOADOUT",          true),
                new(PadTarget.LT,         "LT", "AIM / INTERACT",       null,               true),
                new(PadTarget.DUp,        "✚↑", "CELLPHONE (Up / B)",   "WAINK APP",        true),
                new(PadTarget.DLeft,      "✚←", "RADIO (Left / N)",     "RADIO MENU",       true),
                new(PadTarget.DDown,      "✚↓", "MINIMAP (Down / Z)",   "QUICK NAVIGATION", true),
                new(PadTarget.DRight,     "✚→", "DETONATE (Right / T)", "PARTNER MENU",     true),
                new(PadTarget.LS,         "L3", "RUN (L-Shift)",        null,               true),
                new(PadTarget.LStickUp,   "L",  "MOVE (W A S D)",       null,               true),
                // Right side
                new(PadTarget.Start,      "≡",  "PAUSE (Esc / ,)",      null,               false),
                new(PadTarget.RB,         "RB", "ACTION / COVER (E)",   null,               false),
                new(PadTarget.RT,         "RT", "SHOOT (L-Click)",      null,               false),
                new(PadTarget.Y,          "Y",  "VEHICLE (F / Wheel)",  null,               false),
                new(PadTarget.X,          "X",  "RELOAD / MELEE (R)",   null,               false),
                new(PadTarget.B,          "B",  "CROUCH (X / Back)",    "REST",             false),
                new(PadTarget.A,          "A",  "JUMP (Space / Enter)", null,               false),
                new(PadTarget.RS,         "R3", "CROUCH / LOOK (Ctrl/C)", null,             false),
                new(PadTarget.RStickUp,   "R",  "LOOK (Mouse)",         null,               false),
            }
        },
        new()
        {
            Id = GtaLayoutId.Default,
            Index = 2,
            SchemeName = "Default",
            ProfileName = "GTA 6 — 2/4 Default",
            Subtitle = "2 / 4  ·  GTA 6 In-Game 'Default' Scheme (L3 Run · A Jump/Climb · B Crouch/Rest · RB Cover · LB Holster/Loadout)",
            Summary = "GTA 6 In-Game Control Scheme (Default). L3 is Run (L-Shift), A is Jump/Climb (Space), B is Crouch (Tap) / Rest (Hold) (L-Ctrl), RB is Cover (Q/E), and LB is Holster (Tap) / Loadout (Hold) (Tab).",
            Callouts = new CalloutSpec[]
            {
                // Left side (Screenshots 1 & 2)
                new(PadTarget.Back,       "⧉",  "MAP",                  null,               true),
                new(PadTarget.LB,         "LB", "HOLSTER",              "LOADOUT",          true),
                new(PadTarget.LT,         "LT", "AIM / INTERACT",       null,               true),
                new(PadTarget.DUp,        "✚↑", "CELLPHONE",            "WAINK APP",        true),
                new(PadTarget.DLeft,      "✚←", "RADIO CONTROLS",       "RADIO MENU",       true),
                new(PadTarget.DDown,      "✚↓", "OBJECTIVE / MINIMAP",  "QUICK NAVIGATION", true),
                new(PadTarget.DRight,     "✚→", "DETONATE EXPLOSIVES",  "PARTNER MENU",     true),
                new(PadTarget.LS,         "L3", "RUN",                  null,               true),
                new(PadTarget.LStickUp,   "L",  "MOVE",                 null,               true),
                // Right side (Screenshots 1 & 2)
                new(PadTarget.Start,      "≡",  "PAUSE",                null,               false),
                new(PadTarget.RB,         "RB", "COVER",                null,               false),
                new(PadTarget.RT,         "RT", "SHOOT",                null,               false),
                new(PadTarget.Y,          "Y",  "INTERACT",             null,               false),
                new(PadTarget.X,          "X",  "MELEE",                null,               false),
                new(PadTarget.B,          "B",  "CROUCH",               "REST",             false),
                new(PadTarget.A,          "A",  "JUMP / CLIMB",         null,               false),
                new(PadTarget.RS,         "R3", "LOOK BEHIND",          null,               false),
                new(PadTarget.RStickUp,   "R",  "LOOK",                 null,               false),
            }
        },
        new()
        {
            Id = GtaLayoutId.Classic,
            Index = 3,
            SchemeName = "Classic",
            ProfileName = "GTA 6 — 3/4 Classic",
            Subtitle = "3 / 4  ·  GTA 6 In-Game 'Classic' Scheme (A Run · X Jump/Climb · B Melee · L3 Crouch/Rest · RB Cover)",
            Summary = "GTA 6 In-Game Control Scheme (Classic). A is Run (L-Shift), X is Jump/Climb (Space), B is Melee (R/X), L3 is Crouch (Tap) / Rest (Hold) (L-Ctrl), RB is Cover, and LB is Holster/Loadout.",
            Callouts = new CalloutSpec[]
            {
                // Left side (Screenshots 3 & 4)
                new(PadTarget.Back,       "⧉",  "MAP",                  null,               true),
                new(PadTarget.LB,         "LB", "HOLSTER",              "LOADOUT",          true),
                new(PadTarget.LT,         "LT", "AIM / INTERACT",       null,               true),
                new(PadTarget.DUp,        "✚↑", "CELLPHONE",            "WAINK APP",        true),
                new(PadTarget.DLeft,      "✚←", "RADIO CONTROLS",       "RADIO MENU",       true),
                new(PadTarget.DDown,      "✚↓", "OBJECTIVE / MINIMAP",  "QUICK NAVIGATION", true),
                new(PadTarget.DRight,     "✚→", "DETONATE EXPLOSIVES",  "PARTNER MENU",     true),
                new(PadTarget.LS,         "L3", "CROUCH",               "REST",             true),
                new(PadTarget.LStickUp,   "L",  "MOVE",                 null,               true),
                // Right side (Screenshots 3 & 4)
                new(PadTarget.Start,      "≡",  "PAUSE",                null,               false),
                new(PadTarget.RB,         "RB", "COVER",                null,               false),
                new(PadTarget.RT,         "RT", "SHOOT",                null,               false),
                new(PadTarget.Y,          "Y",  "INTERACT",             null,               false),
                new(PadTarget.X,          "X",  "JUMP / CLIMB",         null,               false),
                new(PadTarget.B,          "B",  "MELEE",                null,               false),
                new(PadTarget.A,          "A",  "RUN",                  null,               false),
                new(PadTarget.RS,         "R3", "LOOK BEHIND",          null,               false),
                new(PadTarget.RStickUp,   "R",  "LOOK",                 null,               false),
            }
        },
        new()
        {
            Id = GtaLayoutId.LeftHanded,
            Index = 4,
            SchemeName = "Left-Handed",
            ProfileName = "GTA 6 — 4/4 Left-Handed",
            Subtitle = "4 / 4  ·  GTA 6 In-Game 'Left-Handed' Scheme (LT Shoot · RT Aim · LB Cover · RB Holster/Loadout · R3 Run · R-Stick Move)",
            Summary = "GTA 6 In-Game Control Scheme (Left-Handed). Swaps triggers, bumpers, and sticks: LT is Shoot, RT is Aim, LB is Cover, RB is Holster/Loadout, R3 is Run, R-Stick is Move, and L-Stick is Look.",
            Callouts = new CalloutSpec[]
            {
                // Left side (Screenshots 5 & 6)
                new(PadTarget.Back,       "⧉",  "MAP",                  null,               true),
                new(PadTarget.LB,         "LB", "COVER",                null,               true),
                new(PadTarget.LT,         "LT", "SHOOT",                null,               true),
                new(PadTarget.DUp,        "✚↑", "CELLPHONE",            "WAINK APP",        true),
                new(PadTarget.DLeft,      "✚←", "RADIO CONTROLS",       "RADIO MENU",       true),
                new(PadTarget.DDown,      "✚↓", "OBJECTIVE / MINIMAP",  "QUICK NAVIGATION", true),
                new(PadTarget.DRight,     "✚→", "DETONATE EXPLOSIVES",  "PARTNER MENU",     true),
                new(PadTarget.LS,         "L3", "LOOK BEHIND",          null,               true),
                new(PadTarget.LStickUp,   "L",  "LOOK",                 null,               true),
                // Right side (Screenshots 5 & 6)
                new(PadTarget.Start,      "≡",  "PAUSE",                null,               false),
                new(PadTarget.RB,         "RB", "HOLSTER",              "LOADOUT",          false),
                new(PadTarget.RT,         "RT", "AIM / INTERACT",       null,               false),
                new(PadTarget.Y,          "Y",  "INTERACT",             null,               false),
                new(PadTarget.X,          "X",  "MELEE",                null,               false),
                new(PadTarget.B,          "B",  "CROUCH",               "REST",             false),
                new(PadTarget.A,          "A",  "JUMP / CLIMB",         null,               false),
                new(PadTarget.RS,         "R3", "RUN",                  null,               false),
                new(PadTarget.RStickUp,   "R",  "MOVE",                 null,               false),
            }
        }
    };

    // ================= In-game labels per scenario =================
    // Default scheme, read from the game's own controls screens (Xbox + PS5 screenshots, tap and hold views merged).
    // Tap label, hold label (null = none). A null tap with a hold label = hold-only.
    static CalloutSpec S(PadTarget t, string tap, string hold = null) => new(t, "", tap, hold, IsLeftSide(t));

    static bool IsLeftSide(PadTarget t) => t is PadTarget.Back or PadTarget.LB or PadTarget.LT or PadTarget.DUp or PadTarget.DLeft
        or PadTarget.DDown or PadTarget.DRight or PadTarget.LS or PadTarget.LStickUp;

    static readonly PadTarget[] CalloutOrder =
    {
        PadTarget.Back, PadTarget.LB, PadTarget.LT, PadTarget.DUp, PadTarget.DLeft, PadTarget.DDown, PadTarget.DRight, PadTarget.LS, PadTarget.LStickUp,
        PadTarget.Start, PadTarget.RB, PadTarget.RT, PadTarget.Y, PadTarget.X, PadTarget.B, PadTarget.A, PadTarget.RS, PadTarget.RStickUp
    };

    public static readonly string[] GameScenarios = { "On Foot", "Aiming", "Melee", "Land / Water Vehicles", "Aircraft", "Bicycle", "Swimming", "Parachute" };

    static readonly Dictionary<string, CalloutSpec[]> DefaultScenarioCallouts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Aiming"] = new[]
        {
            S(PadTarget.Back, "MAP"), S(PadTarget.LB, "HOLSTER", "LOADOUT"), S(PadTarget.LT, "AIM / INTERACT"),
            S(PadTarget.DUp, "ZOOM SCOPE IN"), S(PadTarget.DLeft, "SWITCH SHOULDER"), S(PadTarget.DDown, "ZOOM SCOPE OUT"),
            S(PadTarget.DRight, "DETONATE EXPLOSIVES"), S(PadTarget.LS, "RUN"), S(PadTarget.LStickUp, "MOVE"),
            S(PadTarget.Start, "PAUSE"), S(PadTarget.RB, "COVER", "QUICK THROW"), S(PadTarget.RT, "SHOOT"),
            S(PadTarget.Y, "QUICK SWAP WEAPON"), S(PadTarget.X, "MELEE"), S(PadTarget.B, "CROUCH"),
            S(PadTarget.RS, "ZOOM / THROW PATH"), S(PadTarget.RStickUp, "LOOK"),
        },
        ["Melee"] = new[]
        {
            S(PadTarget.Back, "MAP"), S(PadTarget.LT, "LOCK-ON / STRAFE"), S(PadTarget.LStickUp, "MOVE"),
            S(PadTarget.Start, "PAUSE"), S(PadTarget.RT, "GRAPPLE"), S(PadTarget.X, "PUNCH / KICK"),
            S(PadTarget.A, "BLOCK / DODGE"), S(PadTarget.RStickUp, "LOOK"),
        },
        ["Land / Water Vehicles"] = new[]
        {
            S(PadTarget.Back, "MAP"), S(PadTarget.LB, "HOLSTER"), S(PadTarget.LT, "BRAKE / REVERSE"),
            S(PadTarget.DUp, "CELLPHONE", "INTERACT"), S(PadTarget.DLeft, "INDICATE LEFT"), S(PadTarget.DDown, "OBJECTIVE / MINIMAP", "QUICK NAVIGATION"),
            S(PadTarget.DRight, "INDICATE RIGHT", "PARTNER MENU"), S(PadTarget.LS, "HORN / NITROUS"), S(PadTarget.LStickUp, "TURN"),
            S(PadTarget.Start, "PAUSE"), S(PadTarget.RB, "SHOOT"), S(PadTarget.RT, "ACCELERATE"),
            S(PadTarget.Y, "EXIT VEHICLE"), S(PadTarget.X, "MELEE"), S(PadTarget.B, "HEADLIGHTS", "DUCK"),
            S(PadTarget.A, "HANDBRAKE"), S(PadTarget.RS, "LOOK BEHIND"), S(PadTarget.RStickUp, "LOOK"),
        },
        ["Aircraft"] = new[]
        {
            S(PadTarget.Back, "MAP"), S(PadTarget.LB, "HOLSTER"), S(PadTarget.LT, "THROTTLE DOWN"),
            S(PadTarget.DUp, "CELLPHONE"), S(PadTarget.DLeft, "RADIO CONTROLS"), S(PadTarget.DDown, "OBJECTIVE / MINIMAP"),
            S(PadTarget.DRight, null, "PARTNER MENU"), S(PadTarget.LS, "UNDERCARRIAGE"), S(PadTarget.LStickUp, "PITCH / ROLL"),
            S(PadTarget.Start, "PAUSE"), S(PadTarget.RB, "SHOOT"), S(PadTarget.RT, "THROTTLE UP"),
            S(PadTarget.Y, "EXIT VEHICLE"), S(PadTarget.X, "YAW LEFT"), S(PadTarget.B, "YAW RIGHT"),
            S(PadTarget.RS, "LOOK BEHIND"), S(PadTarget.RStickUp, "LOOK"),
        },
        ["Bicycle"] = new[]
        {
            S(PadTarget.Back, "MAP"), S(PadTarget.LB, "HOLSTER", "LOADOUT"), S(PadTarget.LT, "BRAKE / REVERSE"),
            S(PadTarget.DUp, "CELLPHONE", "INTERACT"), S(PadTarget.DDown, "OBJECTIVE / MINIMAP", "QUICK NAVIGATION"),
            S(PadTarget.DRight, null, "PARTNER MENU"), S(PadTarget.LS, "BELL"), S(PadTarget.LStickUp, "TURN / LEAN"),
            S(PadTarget.Start, "PAUSE"), S(PadTarget.RB, "SHOOT"), S(PadTarget.RT, "PEDAL / MOVE FORWARD"),
            S(PadTarget.Y, "DISMOUNT"), S(PadTarget.X, "MELEE"), S(PadTarget.B, "BUNNYHOP"),
            S(PadTarget.A, "SPRINT"), S(PadTarget.RS, "LOOK BEHIND"), S(PadTarget.RStickUp, "LOOK"),
        },
        ["Swimming"] = new[]
        {
            S(PadTarget.Back, "MAP"), S(PadTarget.LB, "HOLSTER"), S(PadTarget.LT, "AIM / STRAFE"),
            S(PadTarget.DLeft, "RADIO CONTROLS"), S(PadTarget.DDown, "OBJECTIVE / MINIMAP"), S(PadTarget.DRight, null, "PARTNER MENU"),
            S(PadTarget.LS, "SWIM FASTER"), S(PadTarget.LStickUp, "MOVE"),
            S(PadTarget.Start, "PAUSE"), S(PadTarget.RB, "DIVE"), S(PadTarget.RT, "SHOOT"),
            S(PadTarget.X, "MELEE"), S(PadTarget.A, "SURFACE"), S(PadTarget.RS, "LOOK BEHIND"), S(PadTarget.RStickUp, "LOOK"),
        },
        ["Parachute"] = new[]
        {
            S(PadTarget.Back, "MAP"), S(PadTarget.LB, "HOLSTER"), S(PadTarget.LT, "BRAKE LEFT"),
            S(PadTarget.DUp, "CELLPHONE"), S(PadTarget.DLeft, "RADIO CONTROLS"), S(PadTarget.DDown, "OBJECTIVE / MINIMAP"),
            S(PadTarget.DRight, null, "PARTNER MENU"), S(PadTarget.LStickUp, "TURN"),
            S(PadTarget.Start, "PAUSE"), S(PadTarget.RB, "SHOOT"), S(PadTarget.RT, "BRAKE RIGHT"),
            S(PadTarget.Y, "DETACH PARACHUTE"), S(PadTarget.A, "OPEN PARACHUTE"), S(PadTarget.RS, "LOOK BEHIND"), S(PadTarget.RStickUp, "LOOK"),
        },
    };

    // Classic and Left-Handed per scenario, from the published scheme tables (Insider Gaming's full per-scheme tables,
    // cross-checked with GamerFuzion and OutputLag). Classic changes these buttons vs Default (tap + hold both null =
    // the button does nothing there); Aircraft and Parachute are the same as Default.
    static readonly Dictionary<string, (PadTarget T, string Tap, string Hold)[]> ClassicChanges = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Aiming"] = new[] { (PadTarget.A, "RUN", (string)null), (PadTarget.X, "JUMP / CLIMB", null), (PadTarget.B, "MELEE", null), (PadTarget.LS, "CROUCH", null) },
        ["Melee"] = new[] { (PadTarget.X, "BLOCK / DODGE", (string)null), (PadTarget.B, "PUNCH / KICK", null), (PadTarget.A, null, null) },
        ["Land / Water Vehicles"] = new[] { (PadTarget.X, "HEADLIGHTS", "DUCK"), (PadTarget.B, "MELEE", null) },
        ["Bicycle"] = new[]
        {
            (PadTarget.RT, "FRONT BRAKE", (string)null), (PadTarget.LT, "REAR BRAKE / REVERSE", null),
            (PadTarget.A, "PEDAL / SPRINT", null), (PadTarget.X, "BUNNYHOP", null), (PadTarget.B, "MELEE", null)
        },
        ["Swimming"] = new[] { (PadTarget.X, "SURFACE", (string)null), (PadTarget.A, "SWIM FASTER", null), (PadTarget.B, "MELEE", null), (PadTarget.LS, null, null) },
    };

    // Left-Handed mirrors bumpers, triggers, stick clicks and sticks everywhere; the bicycle also swaps Bell and Sprint.
    static readonly Dictionary<string, (PadTarget T, string Tap, string Hold)[]> LeftHandedChanges = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Bicycle"] = new[] { (PadTarget.A, "BELL", (string)null), (PadTarget.RS, "SPRINT", null) },
    };

    static PadTarget Mirror(PadTarget t) => t switch
    {
        PadTarget.LB => PadTarget.RB, PadTarget.RB => PadTarget.LB, PadTarget.LT => PadTarget.RT, PadTarget.RT => PadTarget.LT,
        PadTarget.LS => PadTarget.RS, PadTarget.RS => PadTarget.LS, PadTarget.LStickUp => PadTarget.RStickUp, PadTarget.RStickUp => PadTarget.LStickUp,
        _ => t
    };

    static bool IsOnFoot(string scenario) => string.IsNullOrEmpty(scenario) || scenario.Equals("On Foot", StringComparison.OrdinalIgnoreCase);

    /// <summary>The game's button labels for a scheme in a scenario, in callout order (left side, then right side).</summary>
    public static CalloutSpec[] CalloutsFor(GtaLayoutId scheme, string scenario)
    {
        // ★ re-B.U.N.S is a keyboard preset for the game's Default scheme: it shows Default's labels
        var gameScheme = scheme is GtaLayoutId.ReBuns or GtaLayoutId.Custom ? GtaLayoutId.Default : scheme;
        if (IsOnFoot(scenario) || !DefaultScenarioCallouts.TryGetValue(scenario, out var def))
            return (GtaLayouts.FirstOrDefault(x => x.Id == gameScheme) ?? GtaLayouts[1]).Callouts;

        var list = def.Select(c => S(gameScheme == GtaLayoutId.LeftHanded ? Mirror(c.Target) : c.Target, c.TapLabel, c.HoldLabel)).ToList();
        var changes = gameScheme switch
        {
            GtaLayoutId.Classic => ClassicChanges,
            GtaLayoutId.LeftHanded => LeftHandedChanges,
            _ => null
        };
        if (changes != null && changes.TryGetValue(scenario, out var edits))
            foreach (var (t, tap, hold) in edits)
            {
                list.RemoveAll(c => c.Target == t);
                if (tap != null || hold != null) list.Add(S(t, tap, hold));
            }
        return list.OrderBy(c => Array.IndexOf(CalloutOrder, c.Target)).ToArray();
    }

    public static string Folder
    {
        get
        {
            var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "re-B.U.N.S", "Profiles");
            Directory.CreateDirectory(d);
            return d;
        }
    }

    /// <summary>The file this profile was loaded from / last saved to. Saving and deleting use it, so a profile whose
    /// file name doesn't match its name (e.g. renamed in Explorer) still saves back to its own file.</summary>
    [JsonIgnore] public string SourceFile { get; set; }

    /// <summary>Where a profile with this name is saved when it has no file yet (new, cloned, imported, renamed).</summary>
    public string NameFilePath => Path.Combine(Folder, string.Join("_", Name.Split(Path.GetInvalidFileNameChars())) + ".json");

    public string FilePath => SourceFile ?? NameFilePath;

    public void Save()
    {
        var path = FilePath;
        File.WriteAllText(path, JsonSerializer.Serialize(this, Json));
        SourceFile = path;
    }

    public static Profile Load(string path)
    {
        var p = JsonSerializer.Deserialize<Profile>(File.ReadAllText(path), Json);
        if (p != null) p.SourceFile = path;
        return p;
    }

    public Profile Clone() => JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(this, Json), Json);

    // ---- Sharing: a .rebuns file is the profile as readable JSON ----
    public string ToShareFile() => JsonSerializer.Serialize(this, Json);

    /// <summary>Reads a shared .rebuns / .json profile. Throws a readable error for anything else.</summary>
    public static Profile FromShared(string text)
    {
        text = (text ?? "").Trim();
        if (!text.StartsWith("{")) throw new InvalidDataException("That file isn't a re-B.U.N.S profile.");

        Profile p;
        try { p = JsonSerializer.Deserialize<Profile>(text, Json); }
        catch (Exception ex) { throw new InvalidDataException("The profile file couldn't be read: " + ex.Message); }
        p?.Bindings?.RemoveAll(b => b == null);
        if (p == null || p.Bindings == null || p.Bindings.Count == 0) throw new InvalidDataException("The profile file has no bindings.");
        p.Mouse ??= new();
        p.Processes ??= new();
        if (string.IsNullOrWhiteSpace(p.Name)) p.Name = "Shared Profile";
        // a shared copy is its own profile: it must not replace (or be refreshed as) one of the built-in schemes,
        // but it keeps that scheme's labels
        if (p.BaseLayout == GtaLayoutId.Custom) p.BaseLayout = p.LayoutId;
        p.LayoutId = GtaLayoutId.Custom;
        return p;
    }

    public static List<Profile> LoadAll()
    {
        var list = new List<Profile>();
        string[] obsoleteNames =
        {
            "GTA 6 (Keyboard + Mouse)",
            "GTA 6 — Layout 1: Standard FPS (Your Setup)",
            "GTA 6 — Layout 2: GTA Standard (Default)",
            "GTA 6 — Layout 3: Standard FPS 2",
            "GTA 6 — Layout 4: Alternate",
            "GTA 6 — 1/3 Default",
            "GTA 6 — 2/3 Classic",
            "GTA 6 — 3/3 Left-Handed",
            "GTA 6 — 1/4 ★ Your reWASD Config",
            "GTA 6 — 1/4 ★ ReBuns"
        };

        foreach (var f in Directory.GetFiles(Folder, "*.json"))
        {
            try
            {
                var p = Load(f);
                if (p == null) continue;
                if (obsoleteNames.Contains(p.Name, StringComparer.OrdinalIgnoreCase))
                {
                    try { File.Delete(f); } catch { }
                    continue;
                }
                // Built-in preset saved by an older version: refresh its bindings (keeps the user's
                // mouse tuning, controller type, processes and options).
                var builtIn = GtaLayouts.FirstOrDefault(x => x.Id == p.LayoutId);
                bool dirty = false;
                if (builtIn != null && p.PresetVersion < CurrentPresetVersion &&
                    string.Equals(p.Name, builtIn.ProfileName, StringComparison.OrdinalIgnoreCase))
                {
                    if (p.PresetVersion < RebuildBelowPresetVersion) p.Bindings = CreateGta6Preset(p.LayoutId).Bindings;
                    p.PresetVersion = CurrentPresetVersion;
                    dirty = true;
                }
                dirty |= p.AddFocusBindOnce(); // keeps the user's own edits: only adds Caps = Focus
                if (p.LayoutId == GtaLayoutId.Custom && p.BaseLayout == GtaLayoutId.Custom && p.Bindings.Count > 0)
                {
                    p.BaseLayout = p.GuessBaseLayout(); // custom profiles from before BaseLayout existed
                    dirty = true;
                }
                dirty |= p.ApplyFixes(); // after the scheme is known (Headlights differ in Classic)
                // two files holding the same name (e.g. one copied or renamed in Explorer): keep both, tell them apart
                if (list.Any(x => string.Equals(x.Name, p.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    var baseName = p.Name; int n = 2;
                    while (list.Any(x => string.Equals(x.Name, p.Name, StringComparison.OrdinalIgnoreCase))) p.Name = $"{baseName} ({n++})";
                    if (p.LayoutId != GtaLayoutId.Custom) { p.BaseLayout = p.LayoutId; p.LayoutId = GtaLayoutId.Custom; } // only one copy can be the built-in scheme
                    dirty = true;
                }
                if (dirty) try { p.Save(); } catch { }
                list.Add(p);
            }
            catch { }
        }

        // Ensure all 4 built-in presets exist (#1 Your reWASD Config, #2 Default, #3 Classic, #4 Left-Handed)
        foreach (var info in GtaLayouts)
        {
            if (!list.Any(p => p.LayoutId == info.Id && string.Equals(p.Name, info.ProfileName, StringComparison.OrdinalIgnoreCase)))
            {
                var preset = CreateGta6Preset(info.Id);
                preset.Save();
                list.Add(preset);
            }
        }

        return list
            .OrderBy(p => p.LayoutId == GtaLayoutId.Custom ? 99 : (int)p.LayoutId)
            .ThenBy(p => p.Name)
            .ToList();
    }

    public static Profile Gta6Default() => CreateGta6Preset(GtaLayoutId.ReBuns);

    public static Profile CreateGta6Preset(GtaLayoutId id)
    {
        var info = GtaLayouts.FirstOrDefault(x => x.Id == id) ?? GtaLayouts[0];
        var p = new Profile
        {
            Name = info.ProfileName,
            LayoutId = info.Id,
            PresetVersion = CurrentPresetVersion,
            FocusBindAdded = true,
            FixLevel = CurrentFixLevel,
            Processes = { "Greenlight.exe", "XboxPcApp.exe", "GameBar.exe", "chrome.exe", "msedge.exe", "brave.exe", "GTA6.exe", "PlayGTA6.exe" },
        };
        void B(string k, PadTarget t, string n = "", KeyActivator act = KeyActivator.Regular, BindMode mode = BindMode.Hold, string sc = "All") =>
            p.Bindings.Add(new Binding { Input = k, Target = t, Note = n, Activator = act, Mode = mode, Scenario = sc });
        p.AddScopeZoomBinds();

        if (id == GtaLayoutId.ReBuns)
        {
            // EXACT 1:1 match of C:\Users\Public\Documents\reWASD\Profiles\gta\Controller\Config 1.rewasd
            p.Mouse.Stick = MouseStick.Right;
            p.Mouse.SensitivityX = 14.0;
            p.Mouse.SensitivityY = 14.0;
            p.Mouse.AntiDeadzone = 32.5; // 10648 / 32767
            p.Mouse.SmoothingMs = 12.0;

            // Global Menus & Navigation (Active across all scenarios)
            B("Escape",      PadTarget.Start,       "Pause Menu (Start)", sc: "All");
            B("Back",        PadTarget.B,           "Cancel / Back (B)", sc: "All");
            B("Return",      PadTarget.A,           "Accept (A)", sc: "All");
            B("V",           PadTarget.Back,        "Camera / Map (Back)", sc: "All");
            B("M",           PadTarget.Back,        "Map (Back)", sc: "All");
            B("Oemcomma",    PadTarget.Start,       "Pause Menu (Start)", sc: "All");
            B("Up",          PadTarget.DUp,         "Cellphone / Waink App (D-Up)", sc: "All");
            B("B",           PadTarget.DUp,         "Cellphone / Waink App (D-Up)", sc: "All");
            B("Left",        PadTarget.DLeft,       "Radio Controls / Menu (D-Left)", sc: "All");
            B("N",           PadTarget.DLeft,       "Radio Controls / Menu (D-Left)", sc: "All");
            B("Right",       PadTarget.DRight,      "Detonate / Partner Menu (D-Right)", sc: "All");
            B("T",           PadTarget.DRight,      "Detonate / Partner Menu (D-Right)", sc: "All");
            B("Down",        PadTarget.DDown,       "Objective / Quick Nav (D-Down)", sc: "All");
            B("Z",           PadTarget.DDown,       "Objective / Quick Nav (D-Down)", sc: "All");
            B("Capital",     PadTarget.Focus,       "FOCUS (L3 + R3)", sc: "All");

            // On Foot Scenario
            B("Tab",         PadTarget.LB,          "Weapon Wheel / Holster (LB)", sc: "On Foot");
            B("Q",           PadTarget.LB,          "Take Cover (LB)", sc: "On Foot");
            B("W",           PadTarget.LStickUp,    "Move Forward (LS Up)", sc: "On Foot");
            B("E",           PadTarget.RB,          "Action / Horn (RB)", sc: "On Foot");
            B("R",           PadTarget.X,           "Reload / Melee (X)", sc: "On Foot");
            B("LControlKey", PadTarget.RS,          "Crouch / Look Behind (R3)", sc: "On Foot");
            B("A",           PadTarget.LStickLeft,  "Move Left (LS Left)", sc: "On Foot");
            B("S",           PadTarget.LStickDown,  "Move Back (LS Down)", sc: "On Foot");
            B("D",           PadTarget.LStickRight, "Move Right (LS Right)", sc: "On Foot");
            B("F",           PadTarget.Y,           "Enter Vehicle / Interact (Y)", sc: "On Foot");
            B("LShiftKey",   PadTarget.LS,          "Run / Sprint (L3)", sc: "On Foot");
            B("X",           PadTarget.B,           "Crouch / Rest / Cancel (B)", sc: "On Foot");
            B("C",           PadTarget.RS,          "Look Behind (R3)", sc: "On Foot");
            B("Space",       PadTarget.A,           "Jump / Climb (A)", sc: "On Foot");
            B("Mouse1",      PadTarget.RT,          "Shoot (RT)", sc: "On Foot");
            B("Mouse2",      PadTarget.LT,          "Aim / Interact (LT)", sc: "On Foot");
            B("Mouse3",      PadTarget.RB,          "Action / Cover (RB)", sc: "On Foot");
            B("WheelUp",     PadTarget.Y,           "Weapon Next (Y)", sc: "On Foot");
            B("WheelDown",   PadTarget.Y,           "Weapon Prev (Y)", sc: "On Foot");

            // Land / Water Vehicles Scenario
            B("W",           PadTarget.RT,          "Accelerate / Gas (RT)", sc: "Land / Water Vehicles");
            B("S",           PadTarget.LT,          "Brake / Reverse (LT)", sc: "Land / Water Vehicles");
            B("A",           PadTarget.LStickLeft,  "Steer Left (LS Left)", sc: "Land / Water Vehicles");
            B("D",           PadTarget.LStickRight, "Steer Right (LS Right)", sc: "Land / Water Vehicles");
            B("Space",       PadTarget.A,           "Handbrake (A)", sc: "Land / Water Vehicles");
            B("LShiftKey",   PadTarget.B,           "Headlights (B)", sc: "Land / Water Vehicles");
            B("E",           PadTarget.LS,          "Horn / Siren (L3)", sc: "Land / Water Vehicles");
            B("Q",           PadTarget.DLeft,       "Next Radio Station", sc: "Land / Water Vehicles");
            // LT is the brake in a vehicle, so aiming can't live there (right-click used to brake the car).
            B("Mouse2",      PadTarget.LB,          "Drive-by Aim (LB)", sc: "Land / Water Vehicles");
            B("Mouse1",      PadTarget.RB,          "Shoot (RB)", sc: "Land / Water Vehicles");
            B("F",           PadTarget.Y,           "Exit Vehicle (Y)", sc: "Land / Water Vehicles");
            B("C",           PadTarget.RS,          "Look Behind (R3)", sc: "Land / Water Vehicles");

            // Melee Scenario
            B("Mouse1",      PadTarget.B,           "Punch / Melee Attack (B)", sc: "Melee");
            B("Space",       PadTarget.X,           "Dodge / Evade / Counter (X)", sc: "Melee");
            B("Mouse2",      PadTarget.LT,          "Lock-On Combat Target (LT)", sc: "Melee");
            B("R",           PadTarget.B,           "Heavy Attack / Finisher (B)", sc: "Melee");
            B("W",           PadTarget.LStickUp,    "Step Forward", sc: "Melee");
            B("S",           PadTarget.LStickDown,  "Step Back", sc: "Melee");
            B("A",           PadTarget.LStickLeft,  "Strafe Left", sc: "Melee");
            B("D",           PadTarget.LStickRight, "Strafe Right", sc: "Melee");

            // Aiming Scenario
            B("Mouse1",      PadTarget.RT,          "Fire Weapon (RT)", sc: "Aiming");
            B("Mouse2",      PadTarget.LT,          "Fine Aim / Zoom (LT)", sc: "Aiming");
            B("R",           PadTarget.X,           "Reload Weapon (X)", sc: "Aiming");
            B("LShiftKey",   PadTarget.LS,          "Hold Breath / Steady Scope (L3)", sc: "Aiming");
            B("Q",           PadTarget.LB,          "Cover / Peek (LB)", sc: "Aiming");
            B("Space",       PadTarget.A,           "Combat Roll (A)", sc: "Aiming");

            p.Bindings.AddRange(AircraftBinds(GtaLayoutId.Default));
            p.Bindings.AddRange(BicycleBinds(GtaLayoutId.Default)); // the preset plays on the game's Default scheme
            return p;
        }

        // Shared menus & D-Pad for the 3 GTA 6 in-game Control Schemes
        B("Escape", PadTarget.Start, "PAUSE");
        B("Oemcomma", PadTarget.Start, "PAUSE");
        B("M", PadTarget.Back, "MAP");
        B("V", PadTarget.Back, "MAP");
        B("Return", PadTarget.A, "Accept / Select");
        B("Back", PadTarget.B, "Back / Cancel");

        B("Up", PadTarget.DUp, "Tap: CELLPHONE · Hold: WAINK APP");
        B("B", PadTarget.DUp, "Tap: CELLPHONE · Hold: WAINK APP");
        B("Left", PadTarget.DLeft, "Tap: RADIO CONTROLS · Hold: RADIO MENU");
        B("N", PadTarget.DLeft, "Tap: RADIO CONTROLS · Hold: RADIO MENU");
        B("Down", PadTarget.DDown, "Tap: OBJECTIVE / MINIMAP · Hold: QUICK NAVIGATION");
        B("Z", PadTarget.DDown, "Tap: OBJECTIVE / MINIMAP · Hold: QUICK NAVIGATION");
        B("Right", PadTarget.DRight, "Tap: DETONATE EXPLOSIVES · Hold: PARTNER MENU");
        B("T", PadTarget.DRight, "Tap: DETONATE EXPLOSIVES · Hold: PARTNER MENU");
        B("Capital", PadTarget.Focus, "FOCUS (L3 + R3)");

        switch (id)
        {
            case GtaLayoutId.Default:
            default:
                p.Mouse.Stick = MouseStick.Right;
                B("W", PadTarget.LStickUp, "MOVE Forward");
                B("A", PadTarget.LStickLeft, "MOVE Left");
                B("S", PadTarget.LStickDown, "MOVE Back");
                B("D", PadTarget.LStickRight, "MOVE Right");
                B("LShiftKey", PadTarget.LS, "RUN (L3)");
                B("Space", PadTarget.A, "JUMP / CLIMB (A)");
                B("LControlKey", PadTarget.B, "Tap: CROUCH · Hold: REST (B)");
                B("X", PadTarget.B, "Tap: CROUCH · Hold: REST (B)");
                B("R", PadTarget.X, "MELEE / Reload (X)");
                B("F", PadTarget.Y, "INTERACT / Vehicle (Y)");
                B("WheelUp", PadTarget.Y, "INTERACT / Cycle (Y)");
                B("WheelDown", PadTarget.Y, "INTERACT / Cycle (Y)");
                B("Tab", PadTarget.LB, "Tap: HOLSTER · Hold: LOADOUT (LB)");
                B("Q", PadTarget.RB, "COVER (RB)");
                B("E", PadTarget.RB, "COVER / Action (RB)");
                B("Mouse3", PadTarget.RB, "COVER (RB)");
                B("Mouse1", PadTarget.RT, "SHOOT (RT)");
                B("Mouse2", PadTarget.LT, "AIM / INTERACT (LT)");
                B("C", PadTarget.RS, "LOOK BEHIND (R3)");
                AddVehicle(PadTarget.RT, PadTarget.LT, PadTarget.LStickLeft, PadTarget.LStickRight, PadTarget.RB, PadTarget.LB, PadTarget.LS, PadTarget.RS);
                break;

            case GtaLayoutId.Classic:
                p.Mouse.Stick = MouseStick.Right;
                B("W", PadTarget.LStickUp, "MOVE Forward");
                B("A", PadTarget.LStickLeft, "MOVE Left");
                B("S", PadTarget.LStickDown, "MOVE Back");
                B("D", PadTarget.LStickRight, "MOVE Right");
                B("LShiftKey", PadTarget.A, "RUN (A)");
                B("Space", PadTarget.X, "JUMP / CLIMB (X)");
                B("LControlKey", PadTarget.LS, "Tap: CROUCH · Hold: REST (L3)");
                B("R", PadTarget.B, "MELEE / Reload (B)");
                B("X", PadTarget.B, "MELEE (B)");
                B("F", PadTarget.Y, "INTERACT / Vehicle (Y)");
                B("WheelUp", PadTarget.Y, "INTERACT / Cycle (Y)");
                B("WheelDown", PadTarget.Y, "INTERACT / Cycle (Y)");
                B("Tab", PadTarget.LB, "Tap: HOLSTER · Hold: LOADOUT (LB)");
                B("Q", PadTarget.RB, "COVER (RB)");
                B("E", PadTarget.RB, "COVER / Action (RB)");
                B("Mouse3", PadTarget.RB, "COVER (RB)");
                B("Mouse1", PadTarget.RT, "SHOOT (RT)");
                B("Mouse2", PadTarget.LT, "AIM / INTERACT (LT)");
                B("C", PadTarget.RS, "LOOK BEHIND (R3)");
                AddVehicle(PadTarget.RT, PadTarget.LT, PadTarget.LStickLeft, PadTarget.LStickRight, PadTarget.RB, PadTarget.LB, PadTarget.LS, PadTarget.RS);
                break;

            case GtaLayoutId.LeftHanded:
                p.Mouse.Stick = MouseStick.Left;
                B("W", PadTarget.RStickUp, "MOVE Forward (R-Stick)");
                B("A", PadTarget.RStickLeft, "MOVE Left (R-Stick)");
                B("S", PadTarget.RStickDown, "MOVE Back (R-Stick)");
                B("D", PadTarget.RStickRight, "MOVE Right (R-Stick)");
                B("LShiftKey", PadTarget.RS, "RUN (R3)");
                B("Space", PadTarget.A, "JUMP / CLIMB (A)");
                B("LControlKey", PadTarget.B, "Tap: CROUCH · Hold: REST (B)");
                B("X", PadTarget.B, "Tap: CROUCH · Hold: REST (B)");
                B("R", PadTarget.X, "MELEE / Reload (X)");
                B("F", PadTarget.Y, "INTERACT / Vehicle (Y)");
                B("WheelUp", PadTarget.Y, "INTERACT / Cycle (Y)");
                B("WheelDown", PadTarget.Y, "INTERACT / Cycle (Y)");
                B("Q", PadTarget.LB, "COVER (LB)");
                B("E", PadTarget.LB, "COVER (LB)");
                B("Tab", PadTarget.RB, "Tap: HOLSTER · Hold: LOADOUT (RB)");
                B("Mouse3", PadTarget.RB, "Tap: HOLSTER · Hold: LOADOUT (RB)");
                B("Mouse1", PadTarget.LT, "SHOOT (LT)");
                B("Mouse2", PadTarget.RT, "AIM / INTERACT (RT)");
                B("C", PadTarget.LS, "LOOK BEHIND (L3)");
                // Left-Handed mirrors triggers, bumpers and sticks.
                AddVehicle(PadTarget.LT, PadTarget.RT, PadTarget.RStickLeft, PadTarget.RStickRight, PadTarget.LB, PadTarget.RB, PadTarget.RS, PadTarget.LS);
                break;
        }
        p.Bindings.AddRange(AircraftBinds(id));
        p.Bindings.AddRange(BicycleBinds(id));
        return p;

        // Vehicle scenario (F2). These override the on-foot "All" bindings for the same keys only
        // while driving, so W/S become gas/brake instead of pushing the stick.
        // the game's vehicle controls: handbrake is A in every scheme; shoot is RB (LB in Left-Handed)
        void AddVehicle(PadTarget gas, PadTarget brake, PadTarget steerL, PadTarget steerR, PadTarget shoot, PadTarget aim, PadTarget horn, PadTarget lookBehind)
        {
            const string V = "Land / Water Vehicles";
            string n(PadTarget t) => InputNames.ShortTarget(t);
            B("W", gas, $"Accelerate ({n(gas)})", sc: V);
            B("S", brake, $"Brake / Reverse ({n(brake)})", sc: V);
            B("A", steerL, $"Steer Left ({n(steerL)})", sc: V);
            B("D", steerR, $"Steer Right ({n(steerR)})", sc: V);
            B("Space", PadTarget.A, "Handbrake (A)", sc: V);
            B("LShiftKey", HeadlightsButton(id), $"Headlights ({n(HeadlightsButton(id))})", sc: V);
            B("E", horn, $"Horn ({n(horn)})", sc: V);
            B("F", PadTarget.Y, "Exit Vehicle (Y)", sc: V);
            B("C", lookBehind, $"Look Behind ({n(lookBehind)})", sc: V);
            B("Mouse2", aim, $"Drive-by Aim ({n(aim)})", sc: V);
            B("Mouse1", shoot, $"Shoot ({n(shoot)})", sc: V);
            B("Q", PadTarget.DLeft, "Radio Station (D-Left)", sc: V);
        }
    }
}
