using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using Microsoft.Maui.Controls.Shapes;
using YoutubeExplode.Playlists;

namespace SurfPlay;

public record Hit(string Id, string Title, string Channel, string Thumb, string Dur);

public class DownloadTab : ContentPage
{
    static readonly (string name, string letter, string url, string color)[] Sites =
    {
        ("YouTube", "▶", "https://m.youtube.com", "#F06A6A"),
        ("Facebook", "f", "https://m.facebook.com", "#4C7DF0"),
        ("Instagram", "◎", "https://www.instagram.com", "#C45AB3"),
        ("TikTok", "♪", "https://www.tiktok.com", "#3B3B4F"),
        ("X", "X", "https://x.com", "#44444F"),
        ("Vimeo", "V", "https://vimeo.com", "#2BB6D9"),
        ("Dailymotion", "d", "https://www.dailymotion.com", "#4A7BD0"),
        ("Google", "G", "https://www.google.com", "#8F7CF5"),
    };

    readonly SearchBar _q = new()
    {
        Placeholder = "Search videos or paste a media link",
        BackgroundColor = Colors.Transparent,
        HeightRequest = 52,
        FontSize = 14
    };
    readonly ObservableCollection<Hit> _hits = new();
    readonly CollectionView _list = new() { IsVisible = false, SelectionMode = SelectionMode.None };
    readonly Border _playlistHeader = new() { IsVisible = false, Padding = new Thickness(12, 9), Margin = new Thickness(4, 6, 4, 10), StrokeThickness = 1 };
    readonly Button _playlistDownloadAll = new() { Text = "Download all", FontSize = 12, FontAttributes = FontAttributes.Bold, CornerRadius = 14, HeightRequest = 38, Padding = new Thickness(14, 0) };
    readonly ScrollView _tiles;
    readonly ActivityIndicator _busy = new() { IsVisible = false, HeightRequest = 26 };
    readonly List<Action> _downloadOverlayRefreshers = new();
    int _ver;
    readonly List<Label> _siteLabels = new();
    List<Label> _headLabels = new();
    readonly Image _bgImage = new() { Aspect = Aspect.AspectFill, IsVisible = false, InputTransparent = true };
    readonly BoxView _bgScrim = new() { IsVisible = false, InputTransparent = true };
    string _bgSig = "";

    public DownloadTab()
    {
        SurfPlayDesign.ApplyPage(this);
        Loaded += async (_, _) => { try { await Permissions.RequestAsync<Permissions.PostNotifications>(); } catch { } };
        DownloadRepository.Changed += RefreshDownloadOverlays;
        _q.SearchButtonPressed += async (_, _) => await Submit();
        _q.TextChanged += (_, _) => { if (string.IsNullOrEmpty(_q.Text)) Reset(); };

        var grid = new Grid
        {
            ColumnSpacing = 10, RowSpacing = 12, Padding = new Thickness(4, 8),
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) },
            RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto) }
        };
        for (int i = 0; i < Sites.Length; i++)
        {
            var (name, letter, url, color) = Sites[i];
            var tile = new Border
            {
                StrokeShape = new RoundRectangle { CornerRadius = 20 }, Stroke = Colors.Transparent, HeightRequest = 66, BackgroundColor = Color.FromArgb(color),
                Content = Icons.Resolve(letter) != null ? Icons.Create(letter, 26, Colors.White) : new Label { Text = letter, TextColor = Colors.White, FontSize = 24, FontAttributes = FontAttributes.Bold, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center }
            };
            var siteLabel = new Label { Text = name, FontSize = 11, HorizontalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation };
            var st = new VerticalStackLayout { Spacing = 4, Children = { tile, siteLabel } };
            _siteLabels.Add(siteLabel);
            var tap = new TapGestureRecognizer();
            tap.Tapped += async (_, _) =>
            {
                await st.ScaleTo(0.965, 175, Easing.CubicOut);
                await st.ScaleTo(1, 235, Easing.CubicOut);
                App.OpenInBrowser(url);
            };
            st.GestureRecognizers.Add(tap);
            grid.Add(st, i % 4, i / 4);
        }

        var tilesCard = new Border
        {
            StrokeThickness = 1, StrokeShape = new RoundRectangle { CornerRadius = 24 },
            Padding = new Thickness(12, 6, 12, 10), Margin = new Thickness(4, 4, 4, 2),
            Content = new VerticalStackLayout
            {
                Children =
                {
                    grid,
                    new Label { Text = "Open a platform or share a public media link to get started.", FontSize = 12, TextColor = Colors.Gray, HorizontalTextAlignment = TextAlignment.Center, Margin = new Thickness(10, 6) }
                }
            }
        };
        GlassDesign.ApplyGlass(tilesCard);
        var exploreTitle = new Label { Text = "EXPLORE YOUR PLATFORMS", FontSize = 11, CharacterSpacing = 1.35, FontAttributes = FontAttributes.Bold, Margin = new Thickness(8, 4, 8, 2) };
        Tokens.Themed(exploreTitle, Label.TextColorProperty, "MutedLight", "MutedDark");
        var actionGrid = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) } };
        Border ActionCard(string glyph, string caption, Func<Task> action)
        {
            var label = new Label { Text = caption, FontSize = 11, FontAttributes = FontAttributes.Bold, HorizontalTextAlignment = TextAlignment.Center, VerticalOptions = LayoutOptions.Center };
            Tokens.Themed(label, Label.TextColorProperty, "TextLight", "TextDark");
            var tile = new Border { StrokeThickness = 1, StrokeShape = new RoundRectangle { CornerRadius = 18 }, Padding = new Thickness(5, 12), Content = new VerticalStackLayout { Spacing = 6, Children = { Icons.Tile(glyph, 40, 22), label } } };
            Tokens.Themed(tile, Border.BackgroundColorProperty, "ElevatedLight", "ElevatedDark");
            Tokens.ThemedBrush(tile, Border.StrokeProperty, "BorderLight", "BorderDark");
            var tapAction = new TapGestureRecognizer();
            tapAction.Tapped += async (_, _) => { _ = FluentMotion.PressAsync(tile, .965); await action(); };
            tile.GestureRecognizers.Add(tapAction);
            return tile;
        }
        actionGrid.Add(ActionCard("⌕", "Browser", () => NavigationService.Go(Destination.Browser)), 0, 0);
        actionGrid.Add(ActionCard("↓", "Downloads", NavigationService.OpenDownloads), 1, 0);
        actionGrid.Add(ActionCard("⚙", "Settings", NavigationService.OpenSettings), 2, 0);
        var actionPanel = new Border { StrokeThickness = 1, Stroke = Color.FromArgb("#337DBFEA"), StrokeShape = new RoundRectangle { CornerRadius = 22 }, Padding = new Thickness(12), Margin = new Thickness(4, 4, 4, 10), Content = actionGrid };
        SurfPlayDesign.ApplyCard(actionPanel, 22, true);
        var homeStack = new VerticalStackLayout { Spacing = 7, Children = { actionPanel, exploreTitle, tilesCard } };
        _tiles = new ScrollView { Content = homeStack };

        _list.ItemsSource = _hits;
        var playlistHeaderGrid = new Grid
        {
            ColumnSpacing = 10,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }
        };
        var playlistHeaderText = new VerticalStackLayout
        {
            Spacing = 2,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                new Label { Text = "PLAYLIST", FontSize = 10, CharacterSpacing = 1.1, FontAttributes = FontAttributes.Bold, TextColor = Colors.Gray },
                new Label { Text = "Choose individual videos or add the whole playlist to the queue.", FontSize = 11, TextColor = Colors.Gray, MaxLines = 2 }
            }
        };
        _playlistDownloadAll.BackgroundColor = Tokens.Get("Accent");
        _playlistDownloadAll.TextColor = Tokens.On(Tokens.Get("Accent"));
        _playlistDownloadAll.Clicked += async (_, _) => await DownloadPlaylistAsync();
        playlistHeaderGrid.Add(playlistHeaderText, 0, 0);
        playlistHeaderGrid.Add(_playlistDownloadAll, 1, 0);
        _playlistHeader.Content = playlistHeaderGrid;
        SurfPlayDesign.ApplyCard(_playlistHeader, 18, false);
        _list.Header = _playlistHeader;
        _list.ItemTemplate = new DataTemplate(() =>
        {
            var img = new Image { Aspect = Aspect.AspectFill, WidthRequest = 130, HeightRequest = 74, BackgroundColor = Color.FromArgb("#22808080") };
            img.SetBinding(Image.SourceProperty, nameof(Hit.Thumb));
            var processingSpinner = new ActivityIndicator { IsRunning = false, Color = Colors.White, WidthRequest = 22, HeightRequest = 22 };
            var processingText = new Label { Text = "Preparing…", FontSize = 9, TextColor = Colors.White, HorizontalTextAlignment = TextAlignment.Center, LineBreakMode = LineBreakMode.TailTruncation };
            var processingProgress = new ProgressBar { Progress = 0, ProgressColor = Color.FromArgb("#75D7C6"), BackgroundColor = Color.FromArgb("#55FFFFFF"), HeightRequest = 3, WidthRequest = 90 };
            var processing = new Border
            {
                IsVisible = false, BackgroundColor = Color.FromArgb("#CC0D1726"),
                Stroke = Color.FromArgb("#66FFFFFF"), StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 12 }, Padding = new Thickness(6, 4),
                Content = new VerticalStackLayout { Spacing = 3, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center,
                    Children = { processingSpinner, processingText, processingProgress } }
            };
            var t = new Label { FontAttributes = FontAttributes.Bold, FontSize = 14, MaxLines = 2, LineBreakMode = LineBreakMode.TailTruncation };
            t.SetBinding(Label.TextProperty, nameof(Hit.Title));
            var c = new Label { FontSize = 12, TextColor = Colors.Gray, MaxLines = 1, LineBreakMode = LineBreakMode.TailTruncation };
            c.SetBinding(Label.TextProperty, nameof(Hit.Channel));
            var d = new Label { FontSize = 11 };
            Tokens.Themed(d, Label.TextColorProperty, "Accent", "Accent");
            d.SetBinding(Label.TextProperty, nameof(Hit.Dur));
            var b = new IconButton("download", 21, 44, Tokens.Get("Accent")) { VerticalOptions = LayoutOptions.Center };
            b.Clicked += async (s, _) =>
            {
                var button = (IconButton)s!;
                if (button.BindingContext is not Hit h) return;
                if (!button.IsEnabled) return;
                button.IsEnabled = false;
                processing.IsVisible = true;
                try
                {
                    await FluentMotion.PressAsync(button, 0.90);
                    processing.IsVisible = true;
                    processingSpinner.IsRunning = true;
                    processingText.Text = "Preparing…";
                    await DownloadSheet.Show(h.Id, h.Title, null, App.BrowserPage?.IsCurrentTabIncognito == true);
                }
                finally
                {
                    RefreshDownloadOverlays();
                    button.IsEnabled = true;
                }
            };
            var thumb = new Grid { WidthRequest = 130, HeightRequest = 74 };
            thumb.Add(img); thumb.Add(processing);
            var g = new Grid { ColumnSpacing = 10, Padding = new Thickness(0, 6), ColumnDefinitions = { new ColumnDefinition(new GridLength(130)), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
            g.Add(thumb, 0, 0);
            g.Add(new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center, Children = { t, c, d } }, 1, 0);
            g.Add(b, 2, 0);
            var tp = new TapGestureRecognizer();
            tp.Tapped += async (s, _) => { if (((Grid)s!).BindingContext is Hit h)
            {
                if (Preferences.Get("ytweb", true)) App.OpenInBrowser($"https://m.youtube.com/watch?v={h.Id}");
                else await YtPlayerPage.Open(_hits.ToList(), _hits.IndexOf(h));
            }
        };
            g.GestureRecognizers.Add(tp);
            Action refreshOverlay = () => RefreshOneDownloadOverlay(g, processing, processingSpinner, processingText, processingProgress);
            _downloadOverlayRefreshers.Add(refreshOverlay);
            g.BindingContextChanged += (_, _) => refreshOverlay();
            refreshOverlay();
            return g;
        });

        var brandImage = new Image { Source = "surfplay_mark", WidthRequest = 46, HeightRequest = 46, Aspect = Aspect.AspectFit };
        var brandTile = new Border
        {
            WidthRequest = 54, HeightRequest = 54, Padding = 2, StrokeThickness = 1,
            Stroke = new SolidColorBrush(Color.FromArgb("#55FFFFFF")),
            StrokeShape = new RoundRectangle { CornerRadius = 18 }, BackgroundColor = Color.FromArgb("#1A16A8E0"),
            VerticalOptions = LayoutOptions.Center, Content = brandImage
        };
        var heroTitle = new Label { Text = "Your media.\nOne simple space.", FontSize = 24, FontAttributes = FontAttributes.Bold, LineHeight = 1.02, MaxLines = 2 };
        Tokens.Themed(heroTitle, Label.TextColorProperty, "TextLight", "TextDark");
        var heroCaption = new Label { Text = "Discover · Browse · Download", FontSize = 12, CharacterSpacing = 0.5 };
        Tokens.Themed(heroCaption, Label.TextColorProperty, "MutedLight", "MutedDark");
        var heroCopy = new VerticalStackLayout { Spacing = 5, VerticalOptions = LayoutOptions.Center, Children = { heroTitle, heroCaption } };
        var headingGrid = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) }, ColumnSpacing = 14 };
        headingGrid.Add(brandTile, 0, 0); headingGrid.Add(heroCopy, 1, 0);
        var heading = new Border
        {
            StrokeShape = new RoundRectangle { CornerRadius = 24 }, StrokeThickness = 1,
            Padding = new Thickness(16, 16), Margin = new Thickness(4, 8, 4, 10), Content = headingGrid
        };
        SurfPlayDesign.ApplyCard(heading, 24, true);
        var searchCard = new Border
        {
            StrokeThickness = 1,
            Stroke = Color.FromArgb("#557CB8F4"),
            StrokeShape = new RoundRectangle { CornerRadius = 20 },
            Padding = new Thickness(12, 3),
            Margin = new Thickness(4, 0, 4, 8),
            Content = _q
        };
        SurfPlayDesign.ApplyCard(searchCard, 20, true);
        Tokens.Themed(_q, SearchBar.TextColorProperty, "TextLight", "TextDark");
        Tokens.Themed(_q, SearchBar.PlaceholderColorProperty, "MutedLight", "MutedDark");
        Tokens.Themed(_busy, ActivityIndicator.ColorProperty, "Accent", "Accent");
        SurfPlayDesign.ApplyCard(tilesCard, 24, true);
        var root = new Grid
        {
            Padding = new Thickness(14, 0),
            RowSpacing = 0,
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star)
            }
        };
        root.Add(heading, 0, 0);
        root.Add(searchCard, 0, 1);
        root.Add(_busy, 0, 2);
        root.Add(_tiles, 0, 3);
        root.Add(_list, 0, 3);

        Content = new Grid { Children = { _bgImage, _bgScrim, root } };
        _headLabels = new List<Label> { heroTitle, heroCaption };
        var title = heroTitle;
        if (title != null) Tokens.Themed(title, Label.TextColorProperty, "Accent", "Accent");
        Application.Current!.RequestedThemeChanged += (_, _) => ApplyBackground();
        ApplyBackground(force: true);

        var introPlayed = false;
        Loaded += async (_, _) =>
        {
            if (introPlayed) return;
            introPlayed = true;
            await Task.WhenAll(
                GlassDesign.RevealAsync(heading, 150, 5),
                GlassDesign.RevealAsync(searchCard, 150, 5),
                GlassDesign.RevealAsync(tilesCard, 150, 5));
        };
    }

    public void ApplyBackground(bool force = false)
    {
        if (!MainThread.IsMainThread) { MainThread.BeginInvokeOnMainThread(() => ApplyBackground(force)); return; }
        var dark = ThemePalette.IsDark;
        var sig = dark.ToString();
        if (!force && sig == _bgSig) return;
        _bgSig = sig;
        // One solid background per theme; no pictures.
        _bgImage.IsVisible = false;
        _bgImage.Source = null;
        _bgScrim.IsVisible = false;
        this.ClearValue(BackgroundColorProperty);
        for (var i = 0; i < _headLabels.Count; i++)
        {
            if (i == 0) Tokens.Themed(_headLabels[i], Label.TextColorProperty, "Accent", "Accent");
            else _headLabels[i].TextColor = Colors.Gray;
        }
    }

    void RefreshDownloadOverlays()
    {
        if (MainThread.IsMainThread) RefreshDownloadOverlaysOnMain();
        else MainThread.BeginInvokeOnMainThread(RefreshDownloadOverlaysOnMain);
    }

    void RefreshDownloadOverlaysOnMain()
    {
        foreach (var refresh in _downloadOverlayRefreshers.ToArray())
        {
            try { refresh(); } catch { }
        }
    }

    static void RefreshOneDownloadOverlay(Grid row, Border overlay, ActivityIndicator spinner, Label text, ProgressBar progress)
    {
        if (row.BindingContext is not Hit hit) { overlay.IsVisible = false; return; }
        DlJob? job;
        lock (DlJob.All)
            job = DlJob.All.Where(x => string.Equals(x.Id, hit.Id, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.CreatedAt).FirstOrDefault();
        if (job == null || !job.IsActive)
        {
            overlay.IsVisible = false;
            spinner.IsRunning = false;
            return;
        }
        overlay.IsVisible = true;
        spinner.IsRunning = job.State is DlState.Queued or DlState.Running or DlState.Downloading;
        text.Text = job.State switch
        {
            DlState.Queued => "In queue…",
            DlState.Running => "Starting…",
            DlState.Merging => "Finalizing…",
            _ => job.BytesTotal > 0 ? $"Downloading · {job.Pct}%" : "Downloading…"
        };
        progress.Progress = Math.Clamp(job.Pct / 100d, 0, 1);
        progress.IsVisible = job.State == DlState.Downloading && job.BytesTotal > 0;
    }

    void Reset()
    {
        _ver++;
        _downloadOverlayRefreshers.Clear();
        _hits.Clear();
        _playlistHeader.IsVisible = false;
        _list.IsVisible = false;
        _tiles.IsVisible = true;
        _busy.IsVisible = _busy.IsRunning = false;
    }

    async Task Submit()
    {
        var t = (_q.Text ?? "").Trim();
        _q.Unfocus();
        if (t.Length == 0) return;
        if (PlaylistId.TryParse(t) != null) { await ShowPlaylist(t); return; }
        if (Regex.IsMatch(t, @"^https?://\S+$") || t.StartsWith("www.")) { await App.HandleLink(t.StartsWith("www.") ? "https://" + t : t); return; }
        await Search(t);
    }

    static string Dur(TimeSpan? d) => d is not { } x ? "LIVE" : x.TotalHours >= 1 ? x.ToString(@"h\:mm\:ss") : x.ToString(@"m\:ss");

    async Task Search(string q)
    {
        var my = ++_ver;
        _tiles.IsVisible = false; _list.IsVisible = true; _playlistHeader.IsVisible = false; _downloadOverlayRefreshers.Clear(); _hits.Clear();
        _busy.IsVisible = _busy.IsRunning = true;
        try
        {
            await Task.Run(async () =>
            {
                int n = 0;
                await foreach (var r in Yt.C.Search.GetVideosAsync(q))
                {
                    if (my != _ver) return;
                    var it = new Hit(r.Id.Value, r.Title, r.Author.ChannelTitle, $"https://i.ytimg.com/vi/{r.Id.Value}/mqdefault.jpg", Dur(r.Duration));
                    MainThread.BeginInvokeOnMainThread(() => { if (my == _ver) _hits.Add(it); });
                    if (n < 4 && !DataSaver.Active) Yt.Prefetch(r.Id.Value);
                    if (++n >= 30) break;
                }
            });
        }
        catch (Exception ex) { await PremiumDialog.InfoAsync(this, "Search failed", ex.Message); }
        finally { if (my == _ver) _busy.IsVisible = _busy.IsRunning = false; }
    }

    async Task DownloadPlaylistAsync()
    {
        var items = _hits.ToList();
        if (items.Count == 0) return;
        var privateContext = App.BrowserPage?.IsCurrentTabIncognito == true;
        var privateNotice = privateContext
            ? "\n\nPrivate session: downloaded files remain on this device; browser download history is cleared when you close private tabs."
            : "";
        var confirmed = await PremiumDialog.ConfirmAsync(
            this,
            "Download playlist",
            $"Add all {items.Count} videos to the download queue? SurfPlay will select the highest compatible available format for each video. Downloads will run two at a time.{privateNotice}",
            "Add to queue",
            "Cancel",
            true);
        if (!confirmed) return;
        if (!await SurfPlayStorage.EnsureAccessAsync()) return;

        var added = 0;
        var wifiOnly = Preferences.Get("wifi", false);
        _playlistDownloadAll.IsEnabled = false;
        try
        {
            foreach (var item in items)
            {
                var intent = new Android.Content.Intent(Platform.AppContext, typeof(DownloadService));
                intent.PutExtra("id", item.Id);
                intent.PutExtra("h", 4320);
                intent.PutExtra("ab", 0L);
                intent.PutExtra("t", item.Title);
                intent.PutExtra("wifi", wifiOnly);
                intent.PutExtra("incognito", privateContext);
                intent.PutExtra("private_session_id", privateContext ? IncognitoProfile.CurrentSessionId : "");
                if (!await DownloadService.LaunchAsync(intent)) break;
                added++;
                await Task.Delay(120);
            }
        }
        finally
        {
            _playlistDownloadAll.IsEnabled = true;
        }

        AppToast.Show(added == items.Count
            ? $"{added} videos added to the download queue."
            : $"{added} of {items.Count} videos added. Check storage permission and try again.",
            added == items.Count ? ToastKind.Success : ToastKind.Warning);
        if (added > 0) await NavigationService.OpenDownloads();
    }

    public async Task ShowPlaylist(string url)
    {
        var pid = PlaylistId.TryParse(url);
        if (pid == null) return;
        var my = ++_ver;
        _tiles.IsVisible = false; _list.IsVisible = true; _playlistHeader.IsVisible = false; _downloadOverlayRefreshers.Clear(); _hits.Clear();
        _busy.IsVisible = _busy.IsRunning = true;
        try
        {
            var items = await Task.Run(async () =>
            {
                var l = new List<Hit>();
                await foreach (var v in Yt.C.Playlists.GetVideosAsync(pid.Value))
                {
                    l.Add(new Hit(v.Id.Value, v.Title, v.Author.ChannelTitle, $"https://i.ytimg.com/vi/{v.Id.Value}/mqdefault.jpg", Dur(v.Duration)));
                    if (l.Count >= 100) break;
                }
                return l;
            });
            if (my == _ver)
            {
                foreach (var h in items) _hits.Add(h);
                _playlistDownloadAll.Text = $"Download all ({_hits.Count})";
                _playlistHeader.IsVisible = _hits.Count > 0;
            }
        }
        catch (Exception ex) { await PremiumDialog.InfoAsync(this, "Playlist failed", ex.Message); }
        finally { if (my == _ver) _busy.IsVisible = _busy.IsRunning = false; }
    }
}
