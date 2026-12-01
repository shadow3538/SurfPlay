namespace SurfPlay;

public static class GlassDesign
{
    static readonly List<WeakReference<Border>> Surfaces = new();
    static readonly object Gate = new();
    public static bool Enabled
    {
        get => Preferences.Get("surfplay_glass_enabled", true);
        set => Preferences.Set("surfplay_glass_enabled", value);
    }

    public static void ApplyGlass(Border border, bool prominent = false)
    {
        lock (Gate)
        {
            if (!Surfaces.Any(w => w.TryGetTarget(out var existing) && ReferenceEquals(existing, border)))
                Surfaces.Add(new WeakReference<Border>(border));
        }
        var dark = ThemePalette.IsDark;
        border.StrokeThickness = 1;
        border.Stroke = dark
            ? new SolidColorBrush(Color.FromArgb("#42FFFFFF"))
            : new SolidColorBrush(Color.FromArgb("#A6FFFFFF"));
        border.Background = Enabled
            ? new SolidColorBrush(Color.FromArgb(dark
                ? (prominent ? "#B32B3A52" : "#8C233046")
                : (prominent ? "#D9FBFDFF" : "#B3FBFDFF")))
            : new SolidColorBrush(Tokens.Get(dark ? "SurfaceDark" : "SurfaceLight"));
        border.Shadow = new Shadow
        {
            Brush = new SolidColorBrush(Color.FromArgb(dark ? "#55000000" : "#220E3150")),
            Offset = new Point(0, prominent ? 7 : 4),
            Radius = prominent ? 18 : 12,
            Opacity = dark ? 0.42f : 0.22f
        };
    }

    public static void RefreshAll()
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            lock (Gate)
            {
                for (var i = Surfaces.Count - 1; i >= 0; i--)
                {
                    if (!Surfaces[i].TryGetTarget(out var border)) { Surfaces.RemoveAt(i); continue; }
                    ApplyGlass(border);
                }
            }
        });
    }

    public static void ApplyGlassSearch(SearchBar search)
    {
        search.BackgroundColor = Colors.Transparent;
        search.HeightRequest = Math.Max(search.HeightRequest, 48);
        search.CancelButtonColor = ThemePalette.Accent;
    }


    public static async Task RevealAsync(VisualElement element, uint duration = 360, double offset = 14)
    {
        element.Opacity = 0;
        element.TranslationY = offset;
        await Task.WhenAll(element.FadeTo(1, duration, Easing.CubicOut), element.TranslateTo(0, 0, duration, Easing.CubicOut));
    }
}
