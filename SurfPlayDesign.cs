using Microsoft.Maui.Controls.Shapes;

namespace SurfPlay;

public static class SurfPlayDesign
{
    public static bool Dark => ThemePalette.IsDark;

    static readonly List<WeakReference<ContentPage>> Pages = new();

    public static void RefreshPages()
    {
        lock (Pages)
            for (var i = Pages.Count - 1; i >= 0; i--)
            {
                if (!Pages[i].TryGetTarget(out var page)) { Pages.RemoveAt(i); continue; }
                page.BackgroundColor = Page;
            }
    }
    public static Color Page => Tokens.Get(Dark ? "PageDark" : "PageLight");
    public static Color Surface => Tokens.Get(Dark ? "SurfaceDark" : "SurfaceLight");
    public static Color Elevated => Tokens.Get(Dark ? "ElevatedDark" : "ElevatedLight");
    public static Color Text => Tokens.Get(Dark ? "TextDark" : "TextLight", Dark ? Color.FromArgb("#F2F5FB") : Color.FromArgb("#182337"));
    public static Color Muted => Tokens.Get(Dark ? "MutedDark" : "MutedLight", Dark ? Color.FromArgb("#AAB5C7") : Color.FromArgb("#65738A"));
    public static Color Border => Tokens.Get(Dark ? "BorderDark" : "BorderLight");
    public static Color Accent => ThemePalette.Accent;

    static Color Blend(Color a, Color b, float t) => Color.FromRgb(
        a.Red + (b.Red - a.Red) * t, a.Green + (b.Green - a.Green) * t, a.Blue + (b.Blue - a.Blue) * t);

    public static Brush AccentGradient()
    {
        var a = Accent;
        return new LinearGradientBrush(new GradientStopCollection
        {
            new(Blend(a, Colors.White, .14f), 0f), new(Blend(a, Colors.Black, .12f), 1f)
        }, new Point(0, 0), new Point(1, 1));
    }

    public static Brush HeroGradient() => new LinearGradientBrush(new GradientStopCollection
    {
        new(Blend(Surface, Accent, Dark ? .22f : .10f), 0f), new(Surface, 1f)
    }, new Point(0, 0), new Point(1, 1));

    public static void ApplyPage(ContentPage page)
    {
        page.BackgroundColor = Page;
        lock (Pages) Pages.Add(new WeakReference<ContentPage>(page));
    }

    public static void ApplyCard(Border card, double radius = 22, bool elevated = false, bool shadow = true)
    {
        card.StrokeShape = new RoundRectangle { CornerRadius = radius };
        card.StrokeThickness = 1;
        Tokens.Themed(card, Microsoft.Maui.Controls.Border.BackgroundColorProperty, elevated ? "ElevatedLight" : "SurfaceLight", elevated ? "ElevatedDark" : "SurfaceDark");
        Tokens.ThemedBrush(card, Microsoft.Maui.Controls.Border.StrokeProperty, "BorderLight", "BorderDark");
        if (elevated && shadow) card.Shadow = new Shadow
        {
            Brush = new SolidColorBrush(Color.FromArgb(Dark ? "#66000000" : "#1F1B2B4B")),
            Offset = new Point(0, elevated ? 8 : 5), Radius = elevated ? 22 : 14, Opacity = Dark ? .34f : .14f
        };
    }

    public static Label Heading(string value, double size = 25) => new()
    {
        Text = value, FontSize = size, FontAttributes = FontAttributes.Bold,
        CharacterSpacing = -.35, TextColor = Text, LineBreakMode = LineBreakMode.TailTruncation
    };

    public static void StyleSearch(SearchBar search)
    {
        search.HeightRequest = 48;
        search.Margin = new Thickness(0, 4, 0, 8);
        search.BackgroundColor = Colors.Transparent;
        search.CancelButtonColor = Accent;
        search.TextColor = Text;
        search.PlaceholderColor = Muted;
    }

    public static void StyleButton(Button button, bool primary = false, bool compact = false)
    {
        button.CornerRadius = compact ? 14 : 17;
        button.HeightRequest = compact ? 36 : 44;
        button.Padding = compact ? new Thickness(12, 0) : new Thickness(16, 0);
        button.FontSize = compact ? 12 : 14;
        button.FontAttributes = FontAttributes.Bold;
        if (primary) button.Background = AccentGradient(); else button.BackgroundColor = Elevated;
        button.TextColor = primary ? Tokens.On(Accent) : Text;
    }
}
