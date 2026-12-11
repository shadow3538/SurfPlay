using Microsoft.Maui.Controls.Shapes;
using YoutubeExplode.Playlists;

namespace SurfPlay;

public static class DownloadSheet
{
    static long _lastShowTick;
    static string? _lastShowId;

    public static async Task Show(string id, string? title, string? playlistUrl = null, bool isPrivate = false)
    {
        if (App.Tabs == null) return;
        var dialogHost = App.Host ?? App.Tabs;
        if (dialogHost == null) return;

        var tick = Environment.TickCount64;
        if (id == _lastShowId && tick - _lastShowTick < 1500) return;
        _lastShowId = id; _lastShowTick = tick;
        var curTitle = title ?? "YouTube video";
        var titleLabel = new Label { Text = curTitle, FontAttributes = FontAttributes.Bold, FontSize = 14, MaxLines = 2, LineBreakMode = LineBreakMode.TailTruncation };
        var privateNotice = new Label
        {
            Text = "Private session: downloaded files remain on this device; browser download history is cleared when you close private tabs.",
            FontSize = 11, TextColor = Colors.Gray, IsVisible = isPrivate
        };
        var nav = App.Tabs.Navigation;
        var dark = ThemePalette.IsDark;
        var accent = Tokens.Get("Accent");
        var fg = Tokens.Get(dark ? "TextDark" : "TextLight");
        var video = new VerticalStackLayout { Spacing = 2 };
        var audio = new VerticalStackLayout { Spacing = 2, IsVisible = false };
        var busy = new ActivityIndicator { IsRunning = true, Color = accent, HeightRequest = 30, Margin = new Thickness(0, 10) };
        var loadingText = new Label { Text = "Preparing available formats…", FontSize = 12, TextColor = Colors.Gray, HorizontalTextAlignment = TextAlignment.Center };
        var loadingStack = new VerticalStackLayout { Spacing = 2, Children = { busy, loadingText } };
        var playlistPanel = new VerticalStackLayout { Spacing = 9, IsVisible = false };
        var playlistRows = new VerticalStackLayout { Spacing = 2 };
        var playlistStatus = new Label { Text = "Checking playlist…", FontSize = 12, TextColor = Colors.Gray };
        var playlistCount = new Label { Text = "PLAYLIST", FontSize = 10, CharacterSpacing = 1.1, FontAttributes = FontAttributes.Bold, TextColor = Colors.Gray };
        var playlistAll = new Button { Text = "Download all", FontSize = 14, FontAttributes = FontAttributes.Bold, CornerRadius = 14, HeightRequest = 44, BackgroundColor = accent, TextColor = Tokens.On(accent), IsEnabled = false };
        var playlistToggle = new Button { Text = "Choose videos", FontSize = 12, CornerRadius = 12, HeightRequest = 36, Padding = new Thickness(12, 0), BackgroundColor = Colors.Transparent, TextColor = fg, BorderColor = Color.FromArgb("#44808080"), BorderWidth = 1, IsVisible = false };
        var playlistSelectAll = new Button { Text = "Select all", FontSize = 11, HeightRequest = 32, Padding = new Thickness(8, 0), CornerRadius = 10, BackgroundColor = Colors.Transparent, TextColor = accent };
        var playlistSelected = new Button { Text = "Download selected", FontSize = 13, CornerRadius = 13, HeightRequest = 40, BackgroundColor = Color.FromArgb("#1A808080"), TextColor = fg, BorderColor = Color.FromArgb("#55808080"), BorderWidth = 1, IsVisible = false, IsEnabled = false };
        var playlistDetails = new VerticalStackLayout { Spacing = 5, IsVisible = false };
        var playlistItems = new List<(string Id, string Title, CheckBox Check)>();
        void UpdatePlaylistSelection()
        {
            var selectedCount = playlistItems.Count(x => x.Check.IsChecked);
            playlistSelected.Text = $"Download selected ({selectedCount})";
            playlistSelected.IsEnabled = selectedCount > 0;
            playlistSelectAll.Text = selectedCount == playlistItems.Count && playlistItems.Count > 0 ? "Deselect all" : "Select all";
        }
        playlistSelectAll.Clicked += (_, _) =>
        {
            var select = playlistSelectAll.Text == "Select all";
            foreach (var item in playlistItems) item.Check.IsChecked = select;
            UpdatePlaylistSelection();
        };
        playlistToggle.Clicked += async (_, _) =>
        {
            var expand = !playlistDetails.IsVisible;
            if (expand)
            {
                playlistDetails.Opacity = 0;
                playlistDetails.IsVisible = true;
                playlistSelected.IsVisible = true;
                playlistToggle.Text = "Hide video list";
                await playlistDetails.FadeTo(1, 160, Easing.CubicOut);
            }
            else
            {
                await playlistDetails.FadeTo(0, 120, Easing.CubicIn);
                playlistDetails.IsVisible = false;
                playlistSelected.IsVisible = false;
                playlistToggle.Text = "Choose videos";
            }
        };
        playlistDetails.Children.Add(new HorizontalStackLayout { Spacing = 4, HorizontalOptions = LayoutOptions.End, Children = { playlistSelectAll } });
        playlistDetails.Children.Add(Fit.Scroll(playlistRows, 190));
        playlistDetails.Children.Add(playlistSelected);
        var playlistCard = new Border
        {
            Padding = new Thickness(12),
            Stroke = Color.FromArgb(dark ? "#33FFFFFF" : "#22000000"),
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 17 },
            BackgroundColor = Tokens.Get(dark ? "SurfaceDark" : "SurfaceLight"),
            Content = new VerticalStackLayout
            {
                Spacing = 8,
                Children =
                {
                    new VerticalStackLayout { Spacing = 2, Children = { playlistCount, playlistStatus } },
                    playlistAll,
                    playlistToggle,
                    playlistDetails
                }
            }
        };
        playlistPanel.Children.Add(playlistCard);
        async Task QueuePlaylist(bool selectedOnly)
        {
            var chosen = playlistItems.Where(x => !selectedOnly || x.Check.IsChecked).ToList();
            if (chosen.Count == 0) { AppToast.Show("Select at least one video.", ToastKind.Warning); return; }
            var confirmed = await PremiumDialog.ConfirmAsync(dialogHost, "Add playlist to queue", $"Add {chosen.Count} video(s) to the download queue? SurfPlay will choose the highest compatible available format. Two downloads can run at a time.", "Add to queue", "Cancel", true);
            if (!confirmed || !await SurfPlayStorage.EnsureAccessAsync()) return;
            playlistAll.IsEnabled = playlistSelected.IsEnabled = false;
            var added = 0;
            try
            {
                foreach (var item in chosen)
                {
                    var intent = new Android.Content.Intent(Platform.AppContext, typeof(DownloadService));
                    intent.PutExtra("id", item.Id); intent.PutExtra("h", 4320); intent.PutExtra("ab", 0L);
                    intent.PutExtra("t", item.Title); intent.PutExtra("wifi", Preferences.Get("wifi", false));
                    intent.PutExtra("incognito", isPrivate);
                    intent.PutExtra("private_session_id", isPrivate ? IncognitoProfile.CurrentSessionId : "");
                    if (!await DownloadService.LaunchAsync(intent)) break;
                    added++;
                    await Task.Delay(100);
                }
            }
            finally
            {
                playlistAll.IsEnabled = playlistItems.Count > 0;
                UpdatePlaylistSelection();
            }
            AppToast.Show(added == chosen.Count ? $"{added} videos added to the download queue." : $"{added} of {chosen.Count} videos added.", added == chosen.Count ? ToastKind.Success : ToastKind.Warning);
            if (added > 0) { try { await nav.PopModalAsync(false); } catch { } await NavigationService.OpenDownloads(); }
        }
        playlistAll.Clicked += async (_, _) => await QueuePlaylist(false);
        playlistSelected.Clicked += async (_, _) => await QueuePlaylist(true);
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

        async void Choose(int h, long ab, string format = "auto")
        {
            var ext = h > 0 ? (format == "webm" ? ".webm" : ".mp4") : ".m4a";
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
            Start(id, curTitle, h, ab, allowDuplicate, format, isPrivate);
        }
        View Row(string fmt, string size, Action go)
        {
            var g = new Grid { Padding = new Thickness(8, 9), ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(new GridLength(32)) } };
            g.Add(new Label { Text = fmt, FontSize = 12, MaxLines = 2, LineBreakMode = LineBreakMode.TailTruncation, TextColor = fg, VerticalOptions = LayoutOptions.Center }, 0, 0);
            g.Add(new Label { Text = size, FontSize = 12, TextColor = Colors.Gray, VerticalOptions = LayoutOptions.Center }, 1, 0);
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
            Margin = new Thickness(18, 14, 18, 22), Padding = new Thickness(14), VerticalOptions = LayoutOptions.End, HorizontalOptions = LayoutOptions.Center, MaximumWidthRequest = 380,
            BackgroundColor = Tokens.Get(dark ? "SurfaceDark" : "SurfaceLight"),
            Content = new VerticalStackLayout
            {
                Spacing = 8,
                Children =
                {
                    new Border { StrokeShape = new RoundRectangle { CornerRadius = 14 }, Stroke = Colors.Transparent,
                        Content = new Image { Source = $"https://i.ytimg.com/vi/{id}/mqdefault.jpg", Aspect = Aspect.AspectFill, HeightRequest = 150 } },
                    titleLabel,
                    privateNotice,
                    new HorizontalStackLayout { Spacing = 8, Children = { tv, ta, play } },
                    playlistPanel,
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
        if (!string.IsNullOrWhiteSpace(playlistUrl) && PlaylistId.TryParse(playlistUrl) is { } playlistId)
        {
            playlistPanel.IsVisible = true;
            playlistStatus.Text = "Loading playlist videos…";
            playlistAll.Text = "Loading playlist…";
            _ = Task.Run(async () =>
            {
                try
                {
                    var entries = new List<(string Id, string Title)>();
                    await foreach (var item in Yt.C.Playlists.GetVideosAsync(playlistId))
                    {
                        entries.Add((item.Id.Value, item.Title));
                        if (entries.Count >= 100) break;
                    }
                    MainThread.BeginInvokeOnMainThread(() =>
                    {
                        playlistRows.Children.Clear(); playlistItems.Clear();
                        foreach (var entry in entries)
                        {
                            var check = new CheckBox { IsChecked = true, Color = accent, VerticalOptions = LayoutOptions.Center };
                            check.CheckedChanged += (_, _) => UpdatePlaylistSelection();
                            var name = new Label { Text = entry.Title, FontSize = 12, TextColor = fg, MaxLines = 2, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation };
                            var row = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) }, Padding = new Thickness(2, 5) };
                            row.Add(check, 0, 0); row.Add(name, 1, 0); playlistRows.Children.Add(row);
                            playlistItems.Add((entry.Id, entry.Title, check));
                        }
                        playlistStatus.Text = entries.Count > 0 ? $"{entries.Count} videos available" : "No downloadable videos found.";
                        playlistCount.Text = "PLAYLIST";
                        playlistAll.IsEnabled = entries.Count > 0;
                        playlistAll.Text = entries.Count > 0 ? $"Download all · {entries.Count} videos" : "No videos available";
                        playlistToggle.IsVisible = entries.Count > 0;
                        playlistSelected.IsVisible = false;
                        playlistDetails.IsVisible = false;
                        playlistToggle.Text = "Choose videos";
                        UpdatePlaylistSelection();
                    });
                }
                catch (Exception)
                {
                    MainThread.BeginInvokeOnMainThread(() =>
                    {
                        playlistStatus.Text = "Could not load this playlist. Check the link or try again.";
                        playlistAll.Text = "Playlist unavailable";
                        playlistAll.IsEnabled = false;
                        playlistToggle.IsVisible = false;
                    });
                }
            });
        }
        try
        {
            var man = await Yt.Man(id);
            var downloadOptions = Pick.DownloadOptions(man);
            var highestHeight = downloadOptions.Select(o => o.H).DefaultIfEmpty(0).Max();
            var allRows = new List<(int H, View Row)>();
            foreach (var o in downloadOptions)
            {
                var fps = o.V.VideoQuality.Framerate;
                var size = o.V.Size.Bytes + (o.A?.Size.Bytes ?? 0);
                var format = o.WebM ? "webm" : "mp4";
                var formatLabel = o.WebM ? "WebM · VP9" : "MP4 · AVC";
                var resolution = o.H switch { 2160 => "4K", 4320 => "8K", 1440 => "QHD", _ => o.H + "p" };
                var videoRate = o.V.Bitrate.KiloBitsPerSecond;
                var audioRate = o.A?.Bitrate.KiloBitsPerSecond ?? 0;
                var label = o.A == null ? $"{resolution} · {formatLabel} · {videoRate:0} kbps total" :
                    $"{resolution} · {formatLabel} · {videoRate:0} kbps video";
                if (audioRate > 0)
                {
                    var audioCodec = o.A!.AudioCodec.StartsWith("opus", StringComparison.OrdinalIgnoreCase) ? "Opus" :
                        o.A.AudioCodec.StartsWith("mp4a", StringComparison.OrdinalIgnoreCase) ? "AAC" : o.A.AudioCodec;
                    label += $" + {audioCodec} {audioRate:0} kbps";
                }
                if (fps > 0) label += $" · {fps}fps";
                if (o.H == highestHeight) label += " · Highest";
                var hh = o.H;
                allRows.Add((hh, Row(label, MediaProbe.Mb(size), () => Choose(hh, 0, format))));
            }
            // 360 / 720 / 1080 first; every other format sits behind "Show more".
            var common = new[] { 1080, 720, 360 };
            var primaryRows = allRows.Where(r => common.Contains(r.H)).Take(3).ToList();
            foreach (var r in allRows) { if (primaryRows.Count >= 3) break; if (!primaryRows.Contains(r)) primaryRows.Add(r); }
            var restRows = allRows.Where(r => !primaryRows.Contains(r)).ToList();
            if (allRows.Count <= 3) { primaryRows = allRows; restRows = new(); }
            foreach (var r in primaryRows) video.Add(r.Row);
            if (restRows.Count > 0)
            {
                var moreBox = new VerticalStackLayout { Spacing = 2, IsVisible = false };
                foreach (var r in restRows) moreBox.Add(r.Row);
                var moreBtn = new Label { Text = $"⋯ Show more ({restRows.Count})", FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = accent, Padding = new Thickness(8, 11) };
                var moreTap = new TapGestureRecognizer();
                moreTap.Tapped += (_, _) => { moreBox.IsVisible = true; moreBtn.IsVisible = false; };
                moreBtn.GestureRecognizers.Add(moreTap);
                video.Add(moreBtn);
                video.Add(moreBox);
            }
            foreach (var au in Pick.Audios(man))
            {
                long bps = au.Bitrate.BitsPerSecond;
                var codec = au.AudioCodec.StartsWith("mp4a", StringComparison.OrdinalIgnoreCase) ? "AAC" : au.AudioCodec;
                audio.Add(Row($"M4A · {codec} · {au.Bitrate.KiloBitsPerSecond:0} kbps", MediaProbe.Mb(au.Size.Bytes), () => Choose(0, bps)));
            }
            if (video.Children.Count == 0) video.Add(new Label { Text = "No video formats are available", TextColor = Colors.Gray, Margin = new Thickness(8) });
        }
        catch (Exception ex) { video.Add(new Label { Text = "Could not load: " + ex.Message, TextColor = Colors.Gray, Margin = new Thickness(8) }); }
        finally { busy.IsVisible = busy.IsRunning = false; loadingText.Text = "Choose a format to download"; loadingText.TextColor = Color.FromArgb("#3CBFAE"); }
    }

    public static void Start(string id, string title, int h, long ab, bool allowDuplicate = false, string format = "auto", bool isPrivate = false)
    {
        AppToast.Show("Preparing download…", ToastKind.Info);
        var ctx = Platform.AppContext;
        var it = new Android.Content.Intent(ctx, typeof(DownloadService));
        it.PutExtra("id", id);
        it.PutExtra("h", h);
        it.PutExtra("ab", ab);
        it.PutExtra("fmt", format);
        it.PutExtra("t", title);
        it.PutExtra("wifi", Preferences.Get("wifi", false));
        it.PutExtra("allow_duplicate", allowDuplicate);
        it.PutExtra("incognito", isPrivate);
        it.PutExtra("private_session_id", isPrivate ? IncognitoProfile.CurrentSessionId : "");
        _ = DownloadService.LaunchAsync(it, title);
    }
}
