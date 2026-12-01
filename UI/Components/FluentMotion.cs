namespace SurfPlay;

public static class FluentMotion
{
    public static async Task PressAsync(VisualElement view, double pressedScale = 0.965)
    {
        if (view is null || !view.IsEnabled) return;
        try
        {
            await view.ScaleTo(pressedScale, 100, Easing.CubicOut);
            await view.ScaleTo(1, 150, Easing.CubicOut);
        }
        catch { view.Scale = 1; }
    }

    public static async Task RevealAsync(VisualElement view, uint duration = 440)
    {
        if (view is null) return;
        duration = Math.Min(duration, 240u);
        view.Opacity = 0;
        view.TranslationY = 18;
        await Task.WhenAll(view.FadeTo(1, duration, Easing.CubicOut), view.TranslateTo(0, 0, duration, Easing.CubicOut));
    }
}
