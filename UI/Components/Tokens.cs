namespace SurfPlay;

public static class Tokens
{
    sealed record Binding(WeakReference<BindableObject> Target, BindableProperty Property, string LightKey, string DarkKey, bool Brush);
    static readonly List<Binding> Bindings = new();
    static readonly object Gate = new();

    public static Color Get(string key, Color? fallback = null)
    {
        var custom = ThemePalette.GetToken(key);
        if (custom != null) return custom;
        try { if (Application.Current?.Resources.TryGetValue(key, out var v) == true && v is Color c) return c; }
        catch { }
        return fallback ?? Colors.Gray;
    }

    public static Color On(Color bg)
    {
        var lum = 0.2126f * bg.Red + 0.7152f * bg.Green + 0.0722f * bg.Blue;
        return lum > 0.58f ? Color.FromArgb("#14161F") : Colors.White;
    }

    public static void Themed(BindableObject target, BindableProperty property, string lightKey, string darkKey)
    {
        Apply(target, property, lightKey, darkKey, false);
        lock (Gate) Bindings.Add(new(new WeakReference<BindableObject>(target), property, lightKey, darkKey, false));
    }

    public static void ThemedBrush(BindableObject target, BindableProperty property, string lightKey, string darkKey)
    {
        Apply(target, property, lightKey, darkKey, true);
        lock (Gate) Bindings.Add(new(new WeakReference<BindableObject>(target), property, lightKey, darkKey, true));
    }

    static void Apply(BindableObject target, BindableProperty property, string lightKey, string darkKey, bool brush)
    {
        var dark = ThemePalette.IsDark;
        var color = Get(dark ? darkKey : lightKey);
        if (brush) target.SetValue(property, new SolidColorBrush(color));
        else target.SetValue(property, color);
    }

    public static void RefreshAll()
    {
        Icons.RefreshAll();
        MainThread.BeginInvokeOnMainThread(() =>
        {
            lock (Gate)
            {
                for (var i = Bindings.Count - 1; i >= 0; i--)
                {
                    var b = Bindings[i];
                    if (!b.Target.TryGetTarget(out var target)) { Bindings.RemoveAt(i); continue; }
                    Apply(target, b.Property, b.LightKey, b.DarkKey, b.Brush);
                }
            }
        });
    }
}
