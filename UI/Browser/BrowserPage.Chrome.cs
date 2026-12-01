namespace SurfPlay;

public partial class BrowserPage
{
    void BuildPremiumChrome()
    {
        try
        {
            Overlay(NavDownloadBtn, "download", 24, "TextLight", "TextDark");
            Overlay(NavSearchBtn, "bookmark", 23, "TextLight", "TextDark");
            Overlay(NavMenuBtn, "more-h", 26, "TextDark", "TextDark");
            Overlay(NavQuickSettingsBtn, "search", 23, "TextLight", "TextDark");
            Fit.Attach(SuggestScroll, AddressSuggestionRows, 340);
            Fit.Attach(MenuScroll, MenuList, 470);
            PrivacyIconHost.Content = Icons.Create("shield-check", 26, null, "Accent", "Accent");
            BrowserChips.Add(Icons.Chip("clock", "History", () => OnOpenHistory(this, EventArgs.Empty)), 0, 0);
            BrowserChips.Add(Icons.Chip("star", "Saved", () => OnOpenBookmarks(this, EventArgs.Empty)), 1, 0);
            BrowserChips.Add(Icons.Chip("plus", "New tab", () => OnOpenNewTab(this, EventArgs.Empty)), 2, 0);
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
