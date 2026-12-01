namespace SurfPlay;

public static class Fit
{
    public static ScrollView Scroll(View content, double maxHeight)
    {
        var scroll = new ScrollView { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Never };
        Attach(scroll, content, maxHeight);
        return scroll;
    }

    public static void Attach(ScrollView scroll, View content, double maxHeight)
    {
        content.VerticalOptions = LayoutOptions.Start;
        scroll.MaximumHeightRequest = maxHeight;
        if (scroll.HeightRequest < 0) scroll.HeightRequest = 1;
        content.SizeChanged += (_, _) =>
        {
            if (scroll.Content != content) return;
            var h = content.Height;
            if (h <= 0) return;
            var target = Math.Min(h, maxHeight);
            if (Math.Abs(scroll.HeightRequest - target) > 0.5) scroll.HeightRequest = target;
        };
    }
}
