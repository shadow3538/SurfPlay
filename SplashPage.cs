namespace SurfPlay;

public sealed class SplashPage : ContentPage
{
    readonly Border _logoFrame = new()
    {
        WidthRequest = 132,
        HeightRequest = 132,
        Padding = 0,
        BackgroundColor = Colors.Transparent,
        Stroke = Colors.Transparent,
        StrokeThickness = 0,
        StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle
        {
            CornerRadius = new CornerRadius(30)
        },
        HorizontalOptions = LayoutOptions.Center,
        VerticalOptions = LayoutOptions.End,
        Opacity = 0,
        Scale = 0.92
    };

    readonly Label _message = new()
    {
        Text = "",
        FontSize = 17,
        FontAttributes = FontAttributes.Bold,
        TextColor = Color.FromArgb("#29243B"),
        HorizontalTextAlignment = TextAlignment.Center,
        VerticalTextAlignment = TextAlignment.Start,
        HorizontalOptions = LayoutOptions.Fill,
        VerticalOptions = LayoutOptions.Start,
        Margin = new Thickness(20, 22, 20, 0),
        Opacity = 0,
        CharacterSpacing = 0.15
    };

    public SplashPage()
    {
        BackgroundColor = Color.FromArgb("#F7FBFF");
        NavigationPage.SetHasNavigationBar(this, false);

        _logoFrame.Content = new Image
        {
            Source = "surfplay_mark",
            Aspect = Aspect.AspectFit,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill
        };

        var layout = new Grid
        {
            BackgroundColor = Color.FromArgb("#F7FBFF"),
            Padding = new Thickness(20, 28),
            RowDefinitions =
            {
                new RowDefinition { Height = new GridLength(1, GridUnitType.Star) },
                new RowDefinition { Height = GridLength.Auto },
                new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }
            }
        };

        layout.Add(_logoFrame, 0, 0);
        layout.Add(_message, 0, 1);
        Content = layout;
    }

    public async Task IntroAsync()
    {
        await Task.WhenAll(
            _logoFrame.FadeTo(1, 300, Easing.CubicOut),
            _logoFrame.ScaleTo(1, 360, Easing.CubicOut));

        await Task.Delay(100);

        await _logoFrame.TranslateTo(0, -54, 360, Easing.CubicInOut);

        await TypeMessageAsync("Stream. Browse. Enjoy.", 22);
        await Task.Delay(180);
    }

    public async Task WelcomeAsync()
    {
        await SwapAsync("Welcome to SurfPlay");
        await Task.Delay(220);
    }

    async Task TypeMessageAsync(string text, int delayMs)
    {
        _message.Text = "";
        await _message.FadeTo(1, 160);
        for (var i = 0; i < text.Length; i++)
        {
            _message.Text = text[..(i + 1)];
            await Task.Delay(delayMs);
        }
    }

    async Task SwapAsync(string line)
    {
        await _message.FadeTo(0, 180);
        _message.Text = line;
        await _message.FadeTo(1, 260, Easing.CubicOut);
    }
}
