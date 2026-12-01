using Microsoft.Maui.Controls.Shapes;

namespace SurfPlay;

public sealed class ThemeSetupPage : ContentPage
{
    readonly Grid _paletteGrid = new() { ColumnSpacing = 8, RowSpacing = 8, ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) } };
    readonly HorizontalStackLayout _wallpaperRow = new() { Spacing = 10 };
    readonly List<(Button Button, int Mode)> _modeButtons = new();
    readonly List<(Border Card, Color Color)> _accentCards = new();
    string _wallpaper = Preferences.Get(BrowserBackground.WallpaperKey, "wallpaper_aurora");
    int _themeMode = Preferences.Get("theme", 0);
    Button? _continueButton;
    bool _completed;

    public ThemeSetupPage()
    {
        Title = "Personalize SurfPlay";
        BackgroundColor = ThemePalette.IsDark ? Color.FromArgb("#101A29") : Color.FromArgb("#F3F7FC");
        NavigationPage.SetHasNavigationBar(this, false);

        var title = new Label { Text = "Make SurfPlay yours", FontSize = 27, FontAttributes = FontAttributes.Bold, TextColor = SurfPlayDesign.Text };
        var subtitle = new Label { Text = "Choose a look. You can change everything later in Settings.", FontSize = 13, TextColor = SurfPlayDesign.Muted };
        var modeHeading = Heading("APP APPEARANCE");
        var modes = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) } };
        AddMode(modes, "System", 0);
        AddMode(modes, "Light", 1);
        AddMode(modes, "Dark", 2);

        var paletteHeading = Heading("ACCENT COLOUR");
        for (var row = 0; row < (ThemePalette.Presets.Length + 1) / 2; row++) _paletteGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        foreach (var preset in ThemePalette.Presets)
        {
            var color = Color.FromArgb(preset.Hex);
            var swatch = new Border { WidthRequest = 28, HeightRequest = 28, BackgroundColor = color, Stroke = Color.FromArgb("#44808080"), StrokeThickness = 1, StrokeShape = new RoundRectangle { CornerRadius = 14 }, VerticalOptions = LayoutOptions.Center };
            var label = new Label { Text = preset.Name, FontSize = 12, FontAttributes = FontAttributes.Bold, TextColor = SurfPlayDesign.Text, VerticalOptions = LayoutOptions.Center };
            var row = new Grid { Padding = new Thickness(10, 8), ColumnSpacing = 9, ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) } };
            row.Add(swatch, 0, 0); row.Add(label, 1, 0);
            var card = new Border { Content = row, StrokeThickness = 1, StrokeShape = new RoundRectangle { CornerRadius = 15 } };
            Tokens.Themed(card, Border.BackgroundColorProperty, "SurfaceLight", "SurfaceDark");
            Tokens.ThemedBrush(card, Border.StrokeProperty, "BorderLight", "BorderDark");
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => { ThemePalette.Accent = color; if (_continueButton != null) _continueButton.BackgroundColor = color; UpdateModeSelection(); };
            card.GestureRecognizers.Add(tap);
            _accentCards.Add((card, color));
            var index = _paletteGrid.Children.Count;
            _paletteGrid.Add(card, index % 2, index / 2);
        }

        var wallpaperHeading = Heading("START SCREEN WALLPAPER");
        foreach (var item in BrowserBackground.BuiltInWallpapers)
        {
            var asset = item.Asset + (ThemePalette.IsDark ? "_dark" : "_light");
            var image = new Image { Source = asset, Aspect = Aspect.AspectFill, HeightRequest = 104, WidthRequest = 132 };
            var preview = new Border { Content = image, StrokeThickness = 2, StrokeShape = new RoundRectangle { CornerRadius = 15 } };
            var name = new Label { Text = item.Name, FontSize = 12, FontAttributes = FontAttributes.Bold, HorizontalTextAlignment = TextAlignment.Center, TextColor = SurfPlayDesign.Text };
            var card = new VerticalStackLayout { WidthRequest = 132, Spacing = 5, Children = { preview, name } };
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => { _wallpaper = item.Asset; UpdateWallpaperSelection(); };
            card.GestureRecognizers.Add(tap);
            _wallpaperRow.Add(card);
        }

        var continueButton = new Button { Text = "Continue", HeightRequest = 50, CornerRadius = 17, BackgroundColor = ThemePalette.Accent, TextColor = Colors.White, FontAttributes = FontAttributes.Bold };
        _continueButton = continueButton;
        continueButton.Clicked += async (_, _) => await FinishAsync();
        var skip = new Button { Text = "Skip for now", BackgroundColor = Colors.Transparent, TextColor = SurfPlayDesign.Muted, HeightRequest = 40 };
        skip.Clicked += async (_, _) => await SkipAsync();

        var content = new VerticalStackLayout { Padding = new Thickness(18, 24, 18, 24), Spacing = 12 };
        content.Add(new Image { Source = "surfplay_app_small", WidthRequest = 48, HeightRequest = 48, HorizontalOptions = LayoutOptions.Start });
        content.Add(title); content.Add(subtitle); content.Add(modeHeading); content.Add(modes);
        content.Add(paletteHeading); content.Add(_paletteGrid);
        content.Add(wallpaperHeading); content.Add(new ScrollView { Orientation = ScrollOrientation.Horizontal, Content = _wallpaperRow, HeightRequest = 136 });
        content.Add(continueButton); content.Add(skip);
        Content = new ScrollView { Content = content };
        UpdateModeSelection();
        UpdateWallpaperSelection();
    }

    static Label Heading(string text) => new() { Text = text, FontSize = 10, CharacterSpacing = 1.2, FontAttributes = FontAttributes.Bold, TextColor = SurfPlayDesign.Muted, Margin = new Thickness(2, 10, 2, 0) };

    void AddMode(Grid grid, string title, int mode)
    {
        var button = new Button { Text = title, HeightRequest = 40, CornerRadius = 13, FontSize = 12, Padding = new Thickness(4, 0) };
        button.Clicked += (_, _) =>
        {
            _themeMode = mode;
            Preferences.Set("theme", mode);
            App.ApplyTheme();
            UpdateModeSelection();
            UpdateWallpaperImages();
        };
        _modeButtons.Add((button, mode));
        grid.Add(button, mode, 0);
    }

    void UpdateModeSelection()
    {
        BackgroundColor = ThemePalette.IsDark ? Color.FromArgb("#101A29") : Color.FromArgb("#F3F7FC");
        if (_continueButton != null) _continueButton.BackgroundColor = ThemePalette.Accent;
        foreach (var (button, mode) in _modeButtons)
        {
            var selected = mode == _themeMode;
            button.BackgroundColor = selected ? ThemePalette.Accent : (ThemePalette.IsDark ? Color.FromArgb("#24344A") : Color.FromArgb("#E7EDF5"));
            button.TextColor = selected ? Colors.White : SurfPlayDesign.Text;
        }
        foreach (var (card, color) in _accentCards)
        {
            var selected = color.ToArgbHex() == ThemePalette.Accent.ToArgbHex();
            card.StrokeThickness = selected ? 2 : 1;
            card.Stroke = selected ? ThemePalette.Accent : Tokens.Get(ThemePalette.IsDark ? "BorderDark" : "BorderLight");
        }
    }

    void UpdateWallpaperImages()
    {
        for (var i = 0; i < _wallpaperRow.Children.Count && i < BrowserBackground.BuiltInWallpapers.Length; i++)
        {
            if (_wallpaperRow.Children[i] is VerticalStackLayout card && card.Children.FirstOrDefault() is Border border && border.Content is Image image)
                image.Source = BrowserBackground.BuiltInWallpapers[i].Asset + (ThemePalette.IsDark ? "_dark" : "_light");
        }
        UpdateWallpaperSelection();
    }

    void UpdateWallpaperSelection()
    {
        for (var i = 0; i < _wallpaperRow.Children.Count && i < BrowserBackground.BuiltInWallpapers.Length; i++)
        {
            if (_wallpaperRow.Children[i] is VerticalStackLayout card && card.Children.FirstOrDefault() is Border border)
                border.Stroke = BrowserBackground.BuiltInWallpapers[i].Asset == _wallpaper ? ThemePalette.Accent : Colors.Transparent;
        }
    }

    async Task SkipAsync()
    {
        if (_completed) return;
        _completed = true;
        Preferences.Set("theme_setup_done", true);
        try { if (Navigation.ModalStack.Contains(this)) await Navigation.PopModalAsync(false); } catch { }
    }

    async Task FinishAsync()
    {
        if (_completed) return;
        _completed = true;
        Preferences.Set(BrowserBackground.WallpaperKey, _wallpaper);
        Preferences.Set(BrowserBackground.ModeKey, 3);
        Preferences.Set("theme_setup_done", true);
        ThemePalette.Apply();
        BrowserBackground.Apply();
        try { if (Navigation.ModalStack.Contains(this)) await Navigation.PopModalAsync(false); } catch { }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        if (!_completed) Preferences.Set("theme_setup_done", true);
    }
}
