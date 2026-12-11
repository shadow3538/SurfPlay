
namespace SurfPlay;

public static class ThemePalette
{
    public static bool IsDark
    {
        get
        {
            var app = Application.Current;
            if (app == null) return false;
            return app.UserAppTheme != AppTheme.Unspecified ? app.UserAppTheme == AppTheme.Dark : app.RequestedTheme == AppTheme.Dark;
        }
    }

    public const string AccentKey = "app_palette_accent";
    public const string SourceKey = "app_palette_source";
    public static readonly (string Name, string Hex, string Hint)[] Presets =
    {
        ("SurfPlay Ocean", "#087FEA", "Ocean blue · cyan accent"), ("Royal Purple", "#7656C9", "Elegant violet"),
        ("Emerald", "#21866B", "Fresh green"), ("Rose", "#C45B78", "Soft pink-red"),
        ("Sunset Orange", "#C66A3D", "Warm orange"), ("Sky Cyan", "#16C6D8", "Bright cyan"),
        ("Ruby Red", "#B84252", "Bold red"), ("Golden Amber", "#A87518", "Warm gold"),
        ("Graphite", "#626B7B", "Neutral grey-blue"), ("Teal", "#258C86", "Cool teal"),
        ("Lavender Mist", "#9277D8", "Soft lavender"), ("Coral", "#E07868", "Warm coral"),
        ("Mint Leaf", "#4B9A7C", "Fresh mint"), ("Indigo", "#4F65B8", "Deep indigo"),
        ("Berry", "#A64F83", "Rich berry"), ("Glacier", "#4B9DB8", "Cool glacier blue")
    };

    public static Color Accent
    {
        get => Color.TryParse(Preferences.Get(AccentKey, "#087FEA"), out var c) ? c : Color.FromArgb("#087FEA");
        set { Preferences.Set(AccentKey, value.ToArgbHex()); Preferences.Set(SourceKey, "color"); Apply(); }
    }

    public static Color? GetToken(string key)
    {
        var a = Accent;
        var dark = ThemePalette.IsDark;
        return key switch
        {
            "Accent" => a,
            "AccentSoft" => Mix(a, Colors.White, dark ? .28f : .18f),
            "AccentTintLight" => Mix(a, Colors.White, .87f),
            "AccentTintDark" => Mix(a, Color.FromArgb("#171827"), .72f),
            "BorderLight" => Mix(Color.FromArgb("#E5E7F0"), a, .10f),
            "BorderDark" => Mix(Color.FromArgb("#2B3148"), a, .18f),
            "TextLight" => Color.FromArgb("#172B3C"),
            "TextDark" => Color.FromArgb("#F2F5FB"),
            "MutedLight" => Color.FromArgb("#637D90"),
            "MutedDark" => Color.FromArgb("#9CA8BE"),
            "PageLight" => Mix(Color.FromArgb("#F5F7FC"), a, .03f),
            "PageDark" => Mix(Color.FromArgb("#0B0D14"), a, .06f),
            "SurfaceLight" => Mix(Colors.White, a, .025f),
            "SurfaceDark" => Mix(Color.FromArgb("#141824"), a, .08f),
            "ElevatedLight" => Mix(Color.FromArgb("#F0F1F8"), a, .055f),
            "ElevatedDark" => Mix(Color.FromArgb("#1D2232"), a, .11f),
            "NavLight" => Mix(Color.FromArgb("#E9EDF5"), a, .10f),
            "NavDark" => Mix(Color.FromArgb("#10141F"), a, .12f),
            "ChipLight" => Mix(Color.FromArgb("#E4EAF2"), a, .12f),
            "ChipDark" => Mix(Color.FromArgb("#252B39"), a, .18f),
            "DividerLight" => Mix(Color.FromArgb("#D8DFE9"), a, .16f),
            "DividerDark" => Mix(Color.FromArgb("#343B4B"), a, .20f),
            _ => null
        };
    }

    static int _applyPending;

    // Calls made before the queued apply runs are coalesced into one pass. The pass reads the
    // saved theme/accent when it executes, so it always sees the latest state.
    public static void Apply()
    {
        if (Interlocked.Exchange(ref _applyPending, 1) == 1) return;
        MainThread.BeginInvokeOnMainThread(() =>
        {
            Interlocked.Exchange(ref _applyPending, 0);
            try
            {
                if (Application.Current is { } app)
                {
                    var a = Accent;
                    app.Resources["Accent"] = a;
                    app.Resources["AccentSoft"] = Mix(a, Colors.White, .2f);
                    app.Resources["AccentTintLight"] = Mix(a, Colors.White, .87f);
                    app.Resources["AccentTintDark"] = Mix(a, Color.FromArgb("#171827"), .72f);
                    app.Resources["BorderLight"] = Mix(Color.FromArgb("#E5E7F0"), a, .10f);
                    app.Resources["BorderDark"] = Mix(Color.FromArgb("#2B3148"), a, .18f);
                    app.Resources["PageLight"] = Mix(Color.FromArgb("#F5F7FC"), a, .03f);
                    app.Resources["PageDark"] = Mix(Color.FromArgb("#0B0D14"), a, .06f);
                    app.Resources["SurfaceLight"] = Mix(Colors.White, a, .025f);
                    app.Resources["SurfaceDark"] = Mix(Color.FromArgb("#141824"), a, .08f);
                    app.Resources["ElevatedLight"] = Mix(Color.FromArgb("#F0F1F8"), a, .055f);
                    app.Resources["ElevatedDark"] = Mix(Color.FromArgb("#1D2232"), a, .11f);
                    app.Resources["NavLight"] = Mix(Color.FromArgb("#E9EDF5"), a, .10f);
                    app.Resources["NavDark"] = Mix(Color.FromArgb("#10141F"), a, .12f);
                    app.Resources["ChipLight"] = Mix(Color.FromArgb("#E4EAF2"), a, .12f);
                    app.Resources["ChipDark"] = Mix(Color.FromArgb("#252B39"), a, .18f);
                    app.Resources["DividerLight"] = Mix(Color.FromArgb("#D8DFE9"), a, .16f);
                    app.Resources["DividerDark"] = Mix(Color.FromArgb("#343B4B"), a, .20f);
                }
                Tokens.RefreshAll();
                SurfPlayDesign.RefreshPages();
                GlassDesign.RefreshAll();
                App.BrowserPage?.ApplyGradient(force: true);
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("Theme apply: " + ex); }
        });
    }

    static Color Mix(Color a, Color b, float amount) => Color.FromRgb(
        a.Red * (1 - amount) + b.Red * amount,
        a.Green * (1 - amount) + b.Green * amount,
        a.Blue * (1 - amount) + b.Blue * amount);
}
