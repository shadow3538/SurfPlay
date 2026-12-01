using Microsoft.Maui.Controls.Shapes;

namespace SurfPlay;

public static class SettingsPopup
{
    sealed class PopupPage : ContentPage
    {
        public Func<Task>? OnBack;
        protected override bool OnBackButtonPressed()
        {
            if (OnBack == null) return base.OnBackButtonPressed();
            _ = OnBack();
            return true;
        }
    }

    public static async Task ShowAsync(Page host, string title, string icon, Func<VerticalStackLayout> getBody)
    {
        var nav = host.Navigation;
        var page = new PopupPage { BackgroundColor = Colors.Transparent };
        var root = new Grid { BackgroundColor = Color.FromArgb("#66090B14"), Opacity = 0 };
        var closing = false;
        ScrollView? scrollRef = null;

        async Task CloseAsync()
        {
            if (closing) return;
            closing = true;
            try
            {
                await Task.WhenAll(root.FadeTo(0, 150, Easing.CubicIn), root.Children.Count > 0 && root.Children[0] is View card ? card.ScaleTo(.96, 150, Easing.CubicIn) : Task.CompletedTask);
                if (nav.ModalStack.Contains(page)) await nav.PopModalAsync(false);
            }
            catch { }
            try { if (scrollRef != null) scrollRef.Content = null; } catch { }
        }
        page.OnBack = CloseAsync;

        var body = getBody();

        var titleLabel = new Label { Text = title, FontSize = 17, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center };
        Tokens.Themed(titleLabel, Label.TextColorProperty, "TextLight", "TextDark");
        var close = new IconButton("close", 18, 38, null, "MutedLight", "MutedDark");
        close.Clicked += async (_, _) => await CloseAsync();
        var header = new Grid
        {
            Padding = new Thickness(16, 14, 10, 10), ColumnSpacing = 12,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }
        };
        header.Add(Icons.Tile(icon, 40, 22), 0, 0);
        header.Add(titleLabel, 1, 0);
        header.Add(close, 2, 0);
        var divider = new BoxView { HeightRequest = 1 };
        Tokens.Themed(divider, BoxView.ColorProperty, "BorderLight", "BorderDark");

        var display = DeviceDisplay.MainDisplayInfo;
        var maxHeight = display.Height / display.Density * 0.82;
        var width = Math.Min(display.Width / display.Density - 24, 440);
        var card = new Border
        {
            StrokeShape = new RoundRectangle { CornerRadius = 28 }, StrokeThickness = 1, Padding = 0,
            HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center, WidthRequest = width, Margin = new Thickness(12),
            Shadow = new Shadow { Brush = Brush.Black, Opacity = .30f, Radius = 30, Offset = new Point(0, 12) },
            Content = new VerticalStackLayout { Spacing = 0, Children = { header, divider, (scrollRef = Fit.Scroll(body, maxHeight - 72)) } }
        };
        Tokens.Themed(card, Border.BackgroundColorProperty, "SurfaceLight", "SurfaceDark");
        Tokens.ThemedBrush(card, Border.StrokeProperty, "BorderLight", "BorderDark");
        card.GestureRecognizers.Add(new TapGestureRecognizer());
        var outside = new TapGestureRecognizer();
        outside.Tapped += async (_, _) => await CloseAsync();
        root.GestureRecognizers.Add(outside);
        root.Add(card);
        page.Content = root;

        card.Opacity = 0; card.Scale = .92; card.TranslationY = 18;
        await nav.PushModalAsync(page, false);
        await Task.WhenAll(root.FadeTo(1, 170, Easing.CubicOut), card.FadeTo(1, 200, Easing.CubicOut),
            card.ScaleTo(1, 260, Easing.SpringOut), card.TranslateTo(0, 0, 240, Easing.CubicOut));
    }
}
