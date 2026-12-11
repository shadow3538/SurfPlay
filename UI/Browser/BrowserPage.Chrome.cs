namespace SurfPlay;

public partial class BrowserPage
{
    void BuildPremiumChrome()
    {
        try
        {
            Overlay(NavHomeBtn, "home", 23, "TextLight", "TextDark");
            Overlay(NavBackBtn, "arrow-left", 23, "TextLight", "TextDark");
            Overlay(NavBookmarkBtn, "bookmark", 23, "TextLight", "TextDark");
            Overlay(NavSettingsBtn, "sliders", 23, "TextLight", "TextDark");
            Overlay(HomeMicBtn, "mic", 20, "TextLight", "TextDark");
            Overlay(HomeScanBtn, "scan", 20, "TextLight", "TextDark");
            Fit.Attach(SuggestScroll, AddressSuggestionRows, 340);
            Fit.Attach(MenuScroll, MenuList, 470);
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("Premium chrome: " + ex); }
    }

    static void Overlay(Button button, string icon, double size, string lightKey, string darkKey)
    {
        if (button.Parent is not Grid grid) return;
        button.Text = "";
        var view = new IconView(icon, size, null, lightKey, darkKey)
        {
            InputTransparent = true, IsVisible = button.IsVisible, Opacity = button.Opacity
        };
        Grid.SetColumn(view, Grid.GetColumn(button));
        Grid.SetRow(view, Grid.GetRow(button));
        grid.Children.Add(view);
        button.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(VisualElement.Opacity)) view.Opacity = button.Opacity;
            else if (e.PropertyName == nameof(VisualElement.IsVisible)) view.IsVisible = button.IsVisible;
        };
    }
}
