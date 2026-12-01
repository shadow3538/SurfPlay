using Microsoft.Maui.Controls.Shapes;

namespace SurfPlay;

public static class DownloadSheet
{
    static long _lastShowTick;
    static string? _lastShowId;

    public static async Task Show(string id, string? title)
    {
        if (App.Tabs == null) return;

        var tick = Environment.TickCount64;
        if (id == _lastShowId && tick - _lastShowTick < 1500) return;
        _lastShowId = id; _lastShowTick = tick;
        var curTitle = title ?? "YouTube video";
        var titleLabel = new Label { Text = curTitle, FontAttributes = FontAttributes.Bold, FontSize = 14, MaxLines = 2, LineBreakMode = LineBreakMode.TailTruncation };
        var nav = App.Tabs.Navigation;
        var dark = ThemePalette.IsDark;
        var accent = Tokens.Get("Accent");
        var fg = Tokens.Get(dark ? "TextDark" : "TextLight");
        var video = new VerticalStackLayout { Spacing = 2 };
        var audio = new VerticalStackLayout { Spacing = 2, IsVisible = false };
        var busy = new ActivityIndicator { IsRunning = true, Color = accent, HeightRequest = 30, Margin = new Thickness(0, 10) };
        var loadingText = new Label { Text = "Preparing available formats…", FontSize = 12, TextColor = Colors.Gray, HorizontalTextAlignment = TextAlignment.Center };
        var loadingStack = new VerticalStackLayout { Spacing = 2, Children = { busy, loadingText } };
        var tv = new Button { Text = "🎬 Video", FontSize = 14, CornerRadius = 14, HeightRequest = 38, Padding = new Thickness(18, 0) };
        var ta = new Button { Text = "🎧 Audio", FontSize = 14, CornerRadius = 14, HeightRequest = 38, Padding = new Thickness(18, 0) };
        void Sel(bool v)
        {
            video.IsVisible = v; audio.IsVisible = !v;
            tv.BackgroundColor = v ? accent : Colors.Transparent; tv.TextColor = v ? Tokens.On(accent) : fg;
            ta.BackgroundColor = v ? Colors.Transparent : accent; ta.TextColor = v ? fg : Tokens.On(accent);
        }
        var play = new Button { Text = "▶ Play", FontSize = 14, CornerRadius = 14, HeightRequest = 38, Padding = new Thickness(18, 0), BackgroundColor = Color.FromArgb("#3CBFAE") };
        play.Clicked += async (_, _) =>
        {
            try { await nav.PopModalAsync(false); } catch { }
            if (Preferences.Get("ytweb", true)) App.OpenInBrowser($"https://m.youtube.com/watch?v={id}");
            else await YtPlayerPage.Open(new List<Hit> { new Hit(id, curTitle, "", $"https://i.ytimg.com/vi/{id}/mqdefault.jpg", "") }, 0);
        };
        Sel(true);
        tv.Clicked += (_, _) => Sel(true);
        ta.Clicked += (_, _) => Sel(false);

        async void Choose(int h, long ab)
        {
            var ext = h > 0 ? ".mp4" : ".m4a";
            var expected = DownloadService.SafeFileName(curTitle) + ext;
            var exists = false;
            try { exists = LibraryFiles.List().Any(f => string.Equals(f.Name, expected, StringComparison.OrdinalIgnoreCase)); } catch { }
            var allowDuplicate = false;
            if (exists)
            {
                var host = App.Host;

                var choice = host == null ? -1 : await PremiumDialog.ChooseAsync(host, "File already exists", $"{expected} is already in your downloads.", new[] { "Keep both", "Replace", "Cancel" }, 2);
                if (choice < 0 || choice > 1) return;
                allowDuplicate = true;
                if (choice == 1) DownloadService.ReplaceNames[expected.ToLowerInvariant()] = true;
            }
            try { await nav.PopModalAsync(false); } catch { }
            Start(id, curTitle, h, ab, allowDuplicate);
        }
        View Row(string fmt, string size, Action go)
        {
            var g = new Grid { Padding = new Thickness(8, 12), ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(new GridLength(36)) } };
            g.Add(new Label { Text = fmt, FontSize = 15, TextColor = fg, VerticalOptions = LayoutOptions.Center }, 0, 0);
            g.Add(new Label { Text = size, FontSize = 13, TextColor = Colors.Gray, VerticalOptions = LayoutOptions.Center }, 1, 0);
            g.Add(Icons.Create("download", 20, accent), 2, 0);
            var tp = new TapGestureRecognizer();
            tp.Tapped += async (_, _) =>
            {
                g.IsEnabled = false;
                await g.ScaleTo(0.975, 165, Easing.CubicOut);
                await g.ScaleTo(1, 230, Easing.CubicOut);
                await g.FadeTo(0.72, 140, Easing.CubicOut);
                go();
            };
            g.GestureRecognizers.Add(tp);
            return g;
        }

        var box = new Border
        {
            StrokeShape = new RoundRectangle { CornerRadius = 24 }, Stroke = Colors.Transparent,
            Margin = new Thickness(14, 14, 14, 22), Padding = new Thickness(14), VerticalOptions = LayoutOptions.End,
            BackgroundColor = Tokens.Get(dark ? "SurfaceDark" : "SurfaceLight"),
            Content = new VerticalStackLayout
            {
                Spacing = 8,
                Children =
                {
                    new Border { StrokeShape = new RoundRectangle { CornerRadius = 14 }, Stroke = Colors.Transparent,
                        Content = new Image { Source = $"https://i.ytimg.com/vi/{id}/mqdefault.jpg", Aspect = Aspect.AspectFill, HeightRequest = 150 } },
                    titleLabel,
                    new HorizontalStackLayout { Spacing = 8, Children = { tv, ta, play } },
                    loadingStack,
                    Fit.Scroll(new Grid { Children = { video, audio } }, 300)
                }
            }
        };
        box.GestureRecognizers.Add(new TapGestureRecognizer());
        var root = new Grid { BackgroundColor = Color.FromArgb("#66000000"), Opacity = 0, Children = { box } };
        var close = new TapGestureRecognizer();
        close.Tapped += async (_, _) => { try { await Task.WhenAll(root.FadeTo(0, 240, Easing.CubicIn), box.TranslateTo(0, 55, 260, Easing.CubicIn), box.FadeTo(0, 240, Easing.CubicIn)); await nav.PopModalAsync(false); } catch { } };
        root.GestureRecognizers.Add(close);
        var popupPage = new ContentPage { BackgroundColor = Colors.Transparent, Content = root };
        box.Opacity = 0; box.TranslationY = 70; box.Scale = 0.975;
        await nav.PushModalAsync(popupPage, false);
        await Task.WhenAll(root.FadeTo(1, 320, Easing.CubicOut), box.FadeTo(1, 340, Easing.CubicOut), box.TranslateTo(0, 0, 390, Easing.CubicOut), box.ScaleTo(1, 390, Easing.CubicOut));

        titleLabel.TextColor = fg;
        if (title == null)
            _ = Task.Run(async () =>
            {
                try { var v = await Yt.C.Videos.GetAsync(id); MainThread.BeginInvokeOnMainThread(() => { curTitle = v.Title; titleLabel.Text = v.Title; }); } catch { }
            });
        try
        {
            var man = await Yt.Man(id);
            foreach (var h in Pick.Heights(man, true))
            {
                var o = Pick.Get(man, h, true);
                var fps = o.V.VideoQuality.Framerate;
                var size = o.V.Size.Bytes + (o.A?.Size.Bytes ?? 0);
                int hh = h;
                video.Add(Row($"MP4 · {h}p" + (fps > 30 ? $" {fps}fps" : ""), MediaProbe.Mb(size), () => Choose(hh, 0)));
            }
            foreach (var au in Pick.Audios(man))
            {
                long bps = au.Bitrate.BitsPerSecond;
                audio.Add(Row($"M4A · {au.Bitrate.KiloBitsPerSecond:0} kbps", MediaProbe.Mb(au.Size.Bytes), () => Choose(0, bps)));
            }
            if (video.Children.Count == 0) video.Add(new Label { Text = "No video formats are available", TextColor = Colors.Gray, Margin = new Thickness(8) });
        }
        catch (Exception ex) { video.Add(new Label { Text = "Could not load: " + ex.Message, TextColor = Colors.Gray, Margin = new Thickness(8) }); }
        finally { busy.IsVisible = busy.IsRunning = false; loadingText.Text = "Choose a format to download"; loadingText.TextColor = Color.FromArgb("#3CBFAE"); }
    }

    public static void Start(string id, string title, int h, long ab, bool allowDuplicate = false)
    {
        AppToast.Show("Preparing download…", ToastKind.Info);
        var ctx = Platform.AppContext;
        var it = new Android.Content.Intent(ctx, typeof(DownloadService));
        it.PutExtra("id", id);
        it.PutExtra("h", h);
        it.PutExtra("ab", ab);
        it.PutExtra("t", title);
        it.PutExtra("wifi", Preferences.Get("wifi", false));
        it.PutExtra("allow_duplicate", allowDuplicate);
        _ = DownloadService.LaunchAsync(it, title);
    }
}
