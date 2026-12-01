namespace SurfPlay;

public sealed class AboutPage : ContentPage
{
    static readonly string[] Features =
    {
        "Private tabs with isolated browser storage when supported by Android WebView",
        "Ad and tracker blocking with per-site controls and a privacy dashboard",
        "Multi-tab browsing, bookmarks, browsing history and smart address suggestions",
        "Download manager for supported video, audio and media links",
        "Media3-powered video playback with background audio and lock-screen controls",
        "Mobile data saver with network-aware buffering and Wi-Fi playback preparation",
        "Site permission controls and safer HTTPS, cookie and mixed-content defaults",
        "Light and dark appearance with customizable browser shortcuts"
    };

    public AboutPage()
    {
        var root = new VerticalStackLayout { Padding = new Thickness(18, 8, 18, 28), Spacing = 0 };
        var back = new IconButton("arrow-left", 24) { HorizontalOptions = LayoutOptions.Start };
        back.Clicked += async (_, _) => { if (Navigation.ModalStack.Count > 0) await Navigation.PopModalAsync(); };
        root.Add(back);
        root.Add(new Image { Source = "stream_surf_logo", WidthRequest = 250, HeightRequest = 158, Aspect = Aspect.AspectFit, Margin = new Thickness(0, 8, 0, 10) });
        root.Add(new Label { Text = "SurfPlay", FontSize = 28, FontAttributes = FontAttributes.Bold, HorizontalOptions = LayoutOptions.Center });
        var ver = new Label { Text = $"Version {AppInfo.VersionString} (Build {AppInfo.BuildString})", FontSize = 14, HorizontalOptions = LayoutOptions.Center };
        Tokens.Themed(ver, Label.TextColorProperty, "MutedLight", "MutedDark");
        root.Add(ver);

        var developerCard = new Border
        {
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 22 },
            Padding = new Thickness(18, 16),
            Margin = new Thickness(0, 18, 0, 18)
        };

        var darkTheme = SurfPlayDesign.Dark;
        developerCard.Background = new LinearGradientBrush(new GradientStopCollection
        {
            new(Color.FromArgb(darkTheme ? "#D9285A8C" : "#F2D8ECFF"), 0f),
            new(Color.FromArgb(darkTheme ? "#CC17375C" : "#E6EAF5FF"), 1f)
        }, new Point(0, 0), new Point(1, 1));
        developerCard.Stroke = new LinearGradientBrush(new GradientStopCollection
        {
            new(Color.FromArgb(darkTheme ? "#66B9E1FF" : "#CCFFFFFF"), 0f),
            new(Color.FromArgb(darkTheme ? "#1FB9E1FF" : "#4D9CCBF2"), 1f)
        }, new Point(0, 0), new Point(1, 1));
        developerCard.StrokeThickness = 1.4;
        developerCard.Shadow = new Shadow { Brush = Brush.Black, Opacity = darkTheme ? .35f : .12f, Radius = 24, Offset = new Point(0, 10) };
        var developerContent = new VerticalStackLayout { Spacing = 7, HorizontalOptions = LayoutOptions.Center };
        var avatar = new Border
        {
            WidthRequest = 104, HeightRequest = 104, Padding = 2,
            Stroke = Tokens.Get("Accent"), StrokeThickness = 2,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.Ellipse(),
            BackgroundColor = Colors.Transparent,
            HorizontalOptions = LayoutOptions.Center,
            Content = new Image { Source = "developer_profile", Aspect = Aspect.AspectFill, WidthRequest = 98, HeightRequest = 98 }
        };
        developerContent.Add(avatar);
        var devName = new Label
        {
            Text = "MD ABDUL MALEK", FontSize = 21, FontAttributes = FontAttributes.Bold, CharacterSpacing = 0.6,
            HorizontalTextAlignment = TextAlignment.Center
        };
        Tokens.Themed(devName, Label.TextColorProperty, "TextLight", "TextDark");
        developerContent.Add(devName);
        var devRole = new Label
        {
            Text = "SURFPLAY DEVELOPER", FontSize = 10, CharacterSpacing = 2.2, FontAttributes = FontAttributes.Bold,
            HorizontalTextAlignment = TextAlignment.Center
        };
        Tokens.Themed(devRole, Label.TextColorProperty, "Accent", "Accent");
        developerContent.Add(devRole);
        var githubChip = Icons.Chip("code", "GitHub", () => _ = Launcher.Default.OpenAsync(new Uri("https://github.com/shadow3538")));
        var facebookChip = Icons.Chip("user", "Facebook", () => _ = Launcher.Default.OpenAsync(new Uri("https://www.facebook.com/shadow.xxy")));
        githubChip.Padding = new Thickness(16, 0);
        facebookChip.Padding = new Thickness(16, 0);
        developerContent.Add(new HorizontalStackLayout { Spacing = 10, HorizontalOptions = LayoutOptions.Center, Margin = new Thickness(0, 8, 0, 0), Children = { githubChip, facebookChip } });
        developerCard.Content = developerContent;
        root.Add(developerCard);

        var sys = SettingsKit.Group(root, "Device");
        SettingsKit.Info(sys, "🤖", "Android", Android.OS.Build.VERSION.Release ?? "");
        string web = "";
        try { web = Android.Webkit.WebView.CurrentWebViewPackage?.VersionName ?? ""; } catch { }
        SettingsKit.Info(sys, "🌐", "WebView", web);
        SettingsKit.Info(sys, "🕶", "Private profile", IncognitoProfile.Supported ? "Isolated profile supported" : "Unavailable · isolated profile required");

        var news = SettingsKit.Group(root, "SurfPlay features");
        foreach (var n in Features)
        {
            var l = new Label { Text = "•  " + n, FontSize = 13, Margin = new Thickness(16, 8) };
            news.Add(l);
        }
        Content = new ScrollView { Content = root };
    }

    protected override bool OnBackButtonPressed() => App.HandleBack(this) || base.OnBackButtonPressed();
}
