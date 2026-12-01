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

    public static Label Eyebrow(string value) => new()
    {
        Text = value.ToUpperInvariant(), FontSize = 10, CharacterSpacing = 1.35,
        FontAttributes = FontAttributes.Bold, TextColor = Muted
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

    public static Task ToggleReveal(VisualElement view, bool open)
    {
        var tcs = new TaskCompletionSource();
        try
        {
            if (view is Layout layout) layout.IsClippedToBounds = true;
            var width = (view.Parent as VisualElement)?.Width ?? 0;
            if (width <= 0) width = DeviceDisplay.MainDisplayInfo.Width / DeviceDisplay.MainDisplayInfo.Density;
            if (open)
            {
                view.HeightRequest = -1;
                view.IsVisible = true;
                var full = ((IView)view).Measure(width, double.PositiveInfinity).Height;
                if (full <= 1) { view.Opacity = 1; tcs.SetResult(); return tcs.Task; }
                view.Opacity = 0;
                view.HeightRequest = 0;
                var anim = new Animation();
                anim.Add(0, 1, new Animation(v => view.HeightRequest = v, 0, full, Easing.CubicOut));
                anim.Add(0.15, 1, new Animation(v => view.Opacity = v, 0, 1, Easing.CubicOut));
                anim.Commit(view, "reveal", 16, 260, Easing.Linear, (_, _) => { view.HeightRequest = -1; view.Opacity = 1; tcs.TrySetResult(); });
            }
            else
            {
                var current = view.Height;
                if (current <= 1) { view.IsVisible = false; view.HeightRequest = -1; tcs.SetResult(); return tcs.Task; }
                var anim = new Animation();
                anim.Add(0, 1, new Animation(v => view.HeightRequest = v, current, 0, Easing.CubicIn));
                anim.Add(0, .7, new Animation(v => view.Opacity = v, 1, 0, Easing.CubicIn));
                anim.Commit(view, "reveal", 16, 200, Easing.Linear, (_, _) => { view.IsVisible = false; view.HeightRequest = -1; view.Opacity = 1; tcs.TrySetResult(); });
            }
        }
        catch
        {
            view.HeightRequest = -1; view.Opacity = 1; view.IsVisible = open; tcs.TrySetResult();
        }
        return tcs.Task;
    }
}
