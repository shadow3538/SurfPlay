using Microsoft.Maui.Controls.Shapes;

namespace SurfPlay;

public sealed class ThemeColorPickerPage : ContentPage
{
    readonly TaskCompletionSource<string?> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    bool _finished;
    public Task<string?> Result => _result.Task;

    public ThemeColorPickerPage()
    {
        Title = "Choose app color";
        BackgroundColor = ThemePalette.IsDark ? Color.FromArgb("#11121B") : Color.FromArgb("#F4F6FC");
        var close = new Button { Text = "‹  Back", BackgroundColor = Colors.Transparent, HorizontalOptions = LayoutOptions.Start, Padding = new Thickness(0, 4), FontSize = 14 };
        Tokens.Themed(close, Button.TextColorProperty, "TextLight", "TextDark");
        close.Clicked += async (_, _) => await Finish(null);
        var title = new Label { Text = "Choose your app color", FontSize = 25, FontAttributes = FontAttributes.Bold };
        var hint = new Label { Text = "Tap a color to preview it across SurfPlay. Text contrast is adjusted automatically.", FontSize = 12, TextColor = Colors.Gray };
        var preview = new Border { Padding = 14, Margin = new Thickness(0, 8, 0, 12), StrokeThickness = 1, StrokeShape = new RoundRectangle { CornerRadius = 18 } };
        Tokens.Themed(preview, Border.BackgroundColorProperty, "SurfaceLight", "SurfaceDark");
        Tokens.ThemedBrush(preview, Border.StrokeProperty, "BorderLight", "BorderDark");
        var previewTitle = new Label { Text = "SurfPlay Preview", FontSize = 16, FontAttributes = FontAttributes.Bold };
        var previewBody = new Label { Text = "Readable text · Cards · Buttons", FontSize = 12 };
        var previewButton = new Button { Text = "Sample action", HeightRequest = 40, CornerRadius = 14, TextColor = Colors.White };
        preview.Content = new VerticalStackLayout { Spacing = 8, Children = { previewTitle, previewBody, previewButton } };
        var list = new VerticalStackLayout { Spacing = 8 };
        foreach (var p in ThemePalette.Presets)
        {
            var color = Color.FromArgb(p.Hex);
            var swatch = new Border { WidthRequest = 42, HeightRequest = 42, BackgroundColor = color, Stroke = Color.FromArgb("#44808080"), StrokeThickness = 1, StrokeShape = new RoundRectangle { CornerRadius = 13 }, VerticalOptions = LayoutOptions.Center };
            var name = new Label { Text = p.Name, FontSize = 14, FontAttributes = FontAttributes.Bold };
            var desc = new Label { Text = p.Hint + "  ·  " + p.Hex, FontSize = 11, TextColor = Colors.Gray };
            var row = new Grid { Padding = new Thickness(12, 8), ColumnSpacing = 12, ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
            row.Add(swatch, 0, 0);
            row.Add(new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center, Children = { name, desc } }, 1, 0);
            row.Add(new Label { Text = "›", FontSize = 24, VerticalOptions = LayoutOptions.Center, TextColor = Colors.Gray }, 2, 0);
            var card = new Border { Content = row, StrokeThickness = 1, StrokeShape = new RoundRectangle { CornerRadius = 15 }, Padding = 0 };
            Tokens.Themed(card, Border.BackgroundColorProperty, "SurfaceLight", "SurfaceDark");
            Tokens.ThemedBrush(card, Border.StrokeProperty, "BorderLight", "BorderDark");
            var tap = new TapGestureRecognizer();
            tap.Tapped += async (_, _) => { ThemePalette.Accent = color; previewButton.BackgroundColor = color; preview.Stroke = new SolidColorBrush(color); await Finish(p.Hex); };
            card.GestureRecognizers.Add(tap);
            list.Add(card);
        }
        var custom = new Button { Text = "＋  Enter custom HEX color", BackgroundColor = Colors.Transparent, FontSize = 14 };
        Tokens.Themed(custom, Button.TextColorProperty, "TextLight", "TextDark");
        custom.Clicked += async (_, _) =>
        {
            var value = await PremiumDialog.PromptAsync(this, "Custom app color", "Enter a HEX value, for example #397DA8", "Apply", "Cancel", "#RRGGBB", 9);
            if (string.IsNullOrWhiteSpace(value)) return;
            value = value.Trim(); if (!value.StartsWith('#')) value = "#" + value;
            if (!Color.TryParse(value, out var c)) { await PremiumDialog.InfoAsync(this, "Invalid color", "Please enter a valid HEX color."); return; }
            ThemePalette.Accent = c; previewButton.BackgroundColor = c; preview.Stroke = new SolidColorBrush(c); await Finish(value);
        };
        var content = new VerticalStackLayout { Padding = new Thickness(18, 12, 18, 28), Spacing = 8 };
        content.Add(close); content.Add(title); content.Add(hint); content.Add(preview); content.Add(list); content.Add(custom);
        Content = new ScrollView { Content = content };
    }

    async Task Finish(string? value)
    {
        if (_finished) return;
        _finished = true; _result.TrySetResult(value);
        try { if (Navigation.ModalStack.Contains(this)) await Navigation.PopModalAsync(false); } catch { }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        if (!_finished) { _finished = true; _result.TrySetResult(null); }
    }
}
