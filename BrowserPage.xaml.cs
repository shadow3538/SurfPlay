using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.RegularExpressions;
using Android.Content;
using Android.Webkit;
using Bitmap = Android.Graphics.Bitmap;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using Java.Interop;

namespace SurfPlay;

public partial class BrowserPage : ContentPage
{
    readonly ObservableCollection<string> _found = new();
    bool _inc;
    bool _addressSuggestionSelection;
    bool _suppressSuggest;
    int _suggestSeq;
    string _addressBaseline = "";
    readonly List<AddressSuggestionRow> _suggestRows = new();
    readonly List<FeedItem> _pendingHistory = new();
    bool _historyFlushQueued;
    Sniffer? _sn;
    sealed class TabState
    {
        public string Url = "";
        public string Title = "New tab";
        public Microsoft.Maui.Controls.WebView View = new();
        public Sniffer? Sniffer;
        public string SniffToken = "";
        public volatile string? PickToken;
        public bool HasLoaded;
        public string? VideoId;
        public string VideoTitle = "YouTube";
        public string? ExternalMediaUrl;
        public long PositionMs;
        public bool IsPlaying;
        public int SavedScrollY;
        public int PendingScrollY;
        public string? QualityAppliedFor;
        public int QualityTick;
        public int EndedPolls;
        public string? EndedHandledFor;
        public bool LastAd;
        public string? AdSwitchedFor;
        public bool IsIncognito;
        public bool DesktopMode;
        public bool Isolated;
        public bool IsLooping;
        public string? AutoPlayAppliedFor;
        public bool? AutoPlayAppliedValue;
        public bool ResetHistory;
        public bool PlayAfterLoad;
        public byte[]? Favicon;
        public string FaviconHost = "";
        public string? DefaultUserAgent;
        public byte[]? Preview;
        public bool Placeholder;
        public bool PreviewIsHome;
    }
    static int MaxTabs => TabLimit.Current;
    const string SessionKey = "browser_session_v1";
    const string DesktopModeKey = "browser_desktop_mode";
    sealed class SessionTab
    {
        public SessionTab() { }
        public string Url { get; set; } = "";
        public string Title { get; set; } = "New tab";
        public bool DesktopMode { get; set; }
        public int ScrollY { get; set; }
    }
    sealed class SessionClosedTab
    {
        public SessionClosedTab() { }
        public string Url { get; set; } = "";
    }
    sealed class BrowserSession
    {
        public BrowserSession() { }
        public List<SessionTab> Tabs { get; set; } = new();
        public int SelectedIndex { get; set; }

        public List<SessionClosedTab> RecentlyClosed { get; set; } = new();
    }
    int _pollTick;
    readonly List<TabState> _tabs = new() { new TabState() };
    readonly List<(string Url, bool Incognito)> _closedTabs = new();
    int _tab;
    int _playbackTab;
    Microsoft.Maui.Controls.WebView Web => _tabs[_tab].View;

    public BrowserPage()
    {
        InitializeComponent();
        BuildPremiumChrome();
        SurfPlayDesign.ApplyPage(this);
        Loaded += async (_, _) =>
        {
            if (_menuBuilt) return;
            await Task.Delay(700);
            if (!_menuBuilt) { BuildMenu(); _menuBuilt = true; _menuTabCount = _tabs.Count; }
        };
        BuildQuickAccess();
        ApplyStartPagePreferences();

        IncognitoProfile.WipeIfDirty();
        RestoreSessionIntoMemory();
        Start.SizeChanged += (_, _) => FitQuickGrid();
        ApplyGradient();
        Start.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(VisualElement.IsVisible) && Start.IsVisible) RefreshArticles(); };
        Application.Current!.RequestedThemeChanged += (_, _) => { ApplyGradient(); ApplyIncognitoAppearance(); };
        _found.CollectionChanged += (_, _) => UpdateDownloadButton();
        NetworkManager.WifiStateChanged += _ => ApplyDataPolicyToAllTabs();
        DlBtn.IsVisible = false;
        UpdateDownloadButton();
        foreach (var tab in _tabs)
        {
            ConfigureTab(tab);
            WebHost.Add(tab.View);
        }
        ShowTab();
        UpdateTabBtn();
        UpdateBrowserNavigationUi();
    }

    void ConfigureTab(TabState tab)
    {
        tab.View.HandlerChanged += (_, _) =>
        {
            if (tab.View.Handler?.PlatformView is not Android.Webkit.WebView wv) return;

            if (tab.IsIncognito) tab.Isolated = IncognitoProfile.TryApply(wv);
            tab.DefaultUserAgent ??= wv.Settings.UserAgentString;
            wv.Settings.UserAgentString = tab.DesktopMode
                ? DesktopUserAgent(tab.DefaultUserAgent) : tab.DefaultUserAgent;
            wv.Settings.JavaScriptEnabled = true;
            wv.Settings.MediaPlaybackRequiresUserGesture = false;
            wv.Settings.CacheMode = tab.IsIncognito ? CacheModes.NoCache : CacheModes.Default;
            wv.Settings.DomStorageEnabled = true;
            wv.Settings.JavaScriptCanOpenWindowsAutomatically = false;
            wv.Settings.SetSupportMultipleWindows(true);

            PrivacyPolicy.Apply(wv);
            DataSaver.Apply(wv);
            if (tab.SniffToken.Length == 0) tab.SniffToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            tab.Sniffer = new Sniffer(tab.SniffToken)
            {
                Found = u => MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (_tabs[_tab] == tab && _found.Count < 40) { var key = MediaKey(u); if (!_found.Any(x => MediaKey(x) == key)) _found.Add(FacebookMedia.Normalize(u)); }
                })
            };
            if (_tabs[_tab] == tab) _sn = tab.Sniffer;
            tab.Sniffer.Visited = (u, t) => MainThread.BeginInvokeOnMainThread(() => AddHistory(u, t, tab));
            tab.Sniffer.Finished = (u, t) => MainThread.BeginInvokeOnMainThread(() =>
            {
                if (_tabs[_tab] == tab) _ytTitle = t;
                if (tab.PendingScrollY > 0 && !string.IsNullOrEmpty(u) && u != "about:blank")
                {
                    var y = tab.PendingScrollY; tab.PendingScrollY = 0;
                    Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(450), () => { try { wv.ScrollTo(0, y); } catch { } });
                }
                var blank = string.IsNullOrEmpty(u) || u == "about:blank";
                tab.Url = blank ? "" : u!;
                if (_tabs[_tab] == tab)
                {
                    UpdateSecurityIndicator(blank ? null : u);
                    UpdateBrowserNavigationUi();
                }
                if (blank && tab.ResetHistory) { tab.ResetHistory = false; try { wv.ClearHistory(); } catch { } }
                if (!blank && !string.IsNullOrWhiteSpace(t)) tab.Title = t;
                if (tab.VideoId != null) tab.VideoTitle = string.IsNullOrWhiteSpace(t) ? "YouTube" : t.Replace(" - YouTube", "");
                PersistSession();
                AddHistory(u, t, tab);
                if (tab.PlayAfterLoad)
                {
                    tab.PlayAfterLoad = false;
                    Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(900), () =>
                        wv.EvaluateJavascript("(function(){var v=document.querySelector('video');if(v){var p=v.play();if(p&&p.catch)p.catch(function(){});}})()", null));
                }
            });
            tab.Sniffer.Navigated = u =>
            {
                if (tab.PickToken != null) StopElementPicker(tab);
                if (_tabs[_tab] == tab) { if (!string.IsNullOrEmpty(u) && u != "about:blank" && !Url.IsFocused) Url.Text = u; UpdateSecurityIndicator(u); UpdateBrowserNavigationUi(); CheckYt(u); }
            };
            wv.SetWebViewClient(tab.Sniffer!);
            try
            {
                if (AdBlock.Enabled)
                    AndroidX.WebKit.WebViewCompat.AddDocumentStartJavaScript(wv, AdBlock.YtAdJs + "\n" + AdBlock.Js,
                        new HashSet<string> { "https://youtube.com", "https://*.youtube.com", "https://m.youtube.com" });
            }
            catch { }
            wv.ScrollChange += (_, e) => OnPageScrolled(wv, e.ScrollY, e.OldScrollY);
            try
            {
                if (PrivacyPolicy.BlockWebRtc)
                    AndroidX.WebKit.WebViewCompat.AddDocumentStartJavaScript(wv, PrivacyPolicy.WebRtcJs, new HashSet<string> { "*" });
            }
            catch { }
            wv.SetWebChromeClient(new BlockChrome(progress => MainThread.BeginInvokeOnMainThread(() =>
            {
                if (_tabs[_tab] == tab) { PageProgress.Progress = Math.Clamp(progress / 100d, 0d, 1d); PageProgress.IsVisible = progress < 100; }
            }), icon => MainThread.BeginInvokeOnMainThread(() =>
            {
                tab.Favicon = icon;
                tab.FaviconHost = HostOf(tab.Url);
            }), request => _ = SitePermissionManager.HandleRequestAsync(
                this, request, tab.Sniffer?.Page ?? tab.Url, tab.IsIncognito)));
            PullToRefresh.Attach(wv, () => PullAllowed(tab), OnPull, OnPullEnd);
            wv.SetDownloadListener(new DlListener(() => wv, () => tab.Sniffer?.Page ?? tab.Url));

            try { wv.AddJavascriptInterface(new BlobBridge(), BlobBridge.Name); } catch { }
            try { wv.AddJavascriptInterface(new SniffBridge(u => MainThread.BeginInvokeOnMainThread(() => tab.Sniffer?.Found?.Invoke(u)), tab.SniffToken), SniffBridge.Name); } catch { }
            try { wv.AddJavascriptInterface(new PickBridge((nonce, sel) => MainThread.BeginInvokeOnMainThread(() => OnElementPicked(tab, nonce, sel)),
                () => MainThread.BeginInvokeOnMainThread(() => StopElementPicker(tab)), () => tab.PickToken), PickBridge.Name); } catch { }

            if (_tabs[_tab] == tab && !tab.HasLoaded && !string.IsNullOrWhiteSpace(tab.Url))
            {
                tab.HasLoaded = true;
                tab.View.Source = tab.Url;
            }
            wv.LongClick += (_, e) => { e.Handled = HandleLongPress(wv, tab); };
        };
    }

    static string MediaKey(string url)
    {
        var n = FacebookMedia.Normalize(url);
        var i = n.IndexOf('?');
        return i > 0 && n.Contains("fbcdn", StringComparison.OrdinalIgnoreCase) ? n[..i] : n;
    }

    void UpdateDownloadButton()
    {
        var currentVideo = _tabs.Count > _tab && _tabs[_tab].VideoId != null;
        var candidates = _found.Any(IsDirectVideoUrl);
        var facebook = FacebookMedia.IsFacebook(Plat?.Url);
        DlBtn.IsVisible = (currentVideo || candidates || facebook) && PageOpen && !Url.IsFocused;
        UpdateBarIcons();
        MaybePrefetchDownloads();
        ApplyIncognitoAppearance();
    }

    Color? CustomBackground() =>
        Preferences.Get(BrowserBackground.ModeKey, 0) == 1 && Color.TryParse(Preferences.Get(BrowserBackground.ColorKey, ""), out var c) ? c : null;

    Color StartChromeColor()
    {
        var dark = ThemePalette.IsDark;
        if (Preferences.Get(BrowserBackground.ModeKey, 0) == 3)
            return Color.FromArgb(dark ? "#A0101B2D" : "#BFEAF0F8");
        return CustomBackground() ?? Color.FromArgb(dark ? "#101A29" : "#F4F8FE");
    }

    sealed class HomePalette
    {
        public bool Themed = true;
        public bool UseGlass;
        public Color Primary = Colors.Black, Secondary = Colors.Gray, Accent = Colors.Blue;
        public Color Glass = Colors.Transparent, Card = Colors.Transparent;
        public string Key => Themed ? "themed" : Primary.ToArgbHex() + (UseGlass ? "g" : "");
    }

    static readonly Color DarkText = Color.FromArgb("#1B1C28");
    HomePalette _pal = new();
    string _bgSig = "", _tilesKey = "", _picturePathShown = "";

    HomePalette BuildPalette(Color? solid, bool picture, string picturePath)
    {
        if (solid == null && !picture) return new HomePalette();
        var lum = picture ? BrowserBackground.PictureLuminance(picturePath) : BrowserBackground.RelativeLuminance(solid!);

        var lightText = picture ? lum < 0.20 : BrowserBackground.UsesLightText(new BrowserBackground.Backdrop(lum, false));
        var p = new HomePalette { Themed = false, UseGlass = picture };
        p.Primary = lightText ? Colors.White : DarkText;
        p.Secondary = p.Primary.WithAlpha(0.82f);
        p.Accent = lightText ? Color.FromArgb("#C5D2FF") : Color.FromArgb("#3347B8");

        p.Glass = lightText ? Color.FromArgb("#99101420") : Color.FromArgb("#9EFFFFFF");
        p.Card = picture ? p.Glass : (lightText ? Color.FromArgb("#29FFFFFF") : Color.FromArgb("#9EFFFFFF"));
        return p;
    }

    static void Tint(BindableObject o, BindableProperty prop, string light, string dark, Color? forced)
    {
        if (forced == null) o.SetAppThemeColor(prop, Color.FromArgb(light), Color.FromArgb(dark));
        else { o.RemoveBinding(prop); o.SetValue(prop, forced); }
    }

    void ApplyStartPalette()
    {
        var p = _pal;
        Color? primary = p.Themed ? null : p.Primary, secondary = p.Themed ? null : p.Secondary, accent = p.Themed ? null : p.Accent;
        Tint(StartBrand, Label.TextColorProperty, "#6576C8", "#AAB5FF", accent);
        Tint(StartTitle, Label.TextColorProperty, "#20283A", "#F4F2FA", primary);
        Tint(StartSub, Label.TextColorProperty, "#727E95", "#AAA7BA", secondary);
        Tint(QuickTitle, Label.TextColorProperty, "#293247", "#F0EFF8", primary);
        Tint(QuickEditBtn, Button.TextColorProperty, "#596FE0", "#B2B9FF", accent);
        Tint(QuickEmpty, Label.TextColorProperty, "#7A8499", "#A4A3B5", secondary);
        Tint(PrivacyTitle, Label.TextColorProperty, "#35436F", "#D9DCFF", primary);
        Tint(PrivacyText, Label.TextColorProperty, "#687697", "#A8ABC4", secondary);
        Tint(PrivacyCard, VisualElement.BackgroundColorProperty, "#EAF0FF", "#25263B", p.Themed ? null : p.Card);

        var themeGlass = Color.FromArgb(ThemePalette.IsDark ? "#A6141C2E" : "#B8FFFFFF");
        var glass = p.UseGlass ? p.Glass : (p.Themed ? themeGlass : p.Card);
        HeadGlass.BackgroundColor = QuickGlass.BackgroundColor = ArticlesCard.BackgroundColor = glass;
        HeadGlass.Padding = new Thickness(16, 12);
        QuickGlass.Padding = new Thickness(14, 12);
        Tint(ArticlesTitle, Label.TextColorProperty, "#4B5870", "#B4BED3", secondary);
        if (_articles.Count > 0) RenderArticles();
        FitQuickGrid();
    }

    void ApplyTopBarContrast(Color? bar)
    {
        Color? fg = bar == null ? null : (BrowserBackground.RelativeLuminance(bar) < 0.205 ? Colors.White : DarkText);
        Tint(TabBtn, Button.TextColorProperty, "#30394D", "#F3EFF8", fg);
        Tint(MenuBtn, Button.TextColorProperty, "#30394D", "#F3EFF8", fg);
    }

    void FitQuickGrid()
    {
        var avail = Start.Width - 40 - 28;
        if (avail > 0) StartLinks.WidthRequest = Math.Min(avail, 4 * 72 + 3 * 4);
    }

    public void ApplyStartPagePreferences()
    {
        var privateStart = _tabs.Count > _tab && _tabs[_tab].IsIncognito;
        var showQuickAccess = Preferences.Get("start_show_quick_access", true);
        QuickGlass.IsVisible = !privateStart;
        QuickTitle.IsVisible = !privateStart && showQuickAccess;
        QuickEditBtn.IsVisible = !privateStart && showQuickAccess;
        StartLinks.IsVisible = !privateStart && showQuickAccess;
        QuickEmpty.IsVisible = !privateStart && showQuickAccess && QuickAccess.Load().Count == 0;
        StartCustomizeBtn.IsVisible = !privateStart;
        BrowserChipsCard.IsVisible = !privateStart && Preferences.Get("start_show_browser_tools", true);
        PrivacyCard.IsVisible = !privateStart && Preferences.Get("start_show_privacy_card", true);
    }

    public void ApplyGradient(bool force = false)
    {
        if (!MainThread.IsMainThread) { MainThread.BeginInvokeOnMainThread(() => ApplyGradient(force)); return; }
        var dark = ThemePalette.IsDark;
        var mode = Preferences.Get(BrowserBackground.ModeKey, 0);
        var custom = CustomBackground();
        var picturePath = BrowserBackground.ImagePath;
        var picture = mode == 2 && File.Exists(picturePath);
        var builtIn = mode == 3;
        var wallpaperBase = Preferences.Get(BrowserBackground.WallpaperKey, "wallpaper_aurora");
        if (!BrowserBackground.BuiltInWallpapers.Any(x => x.Asset == wallpaperBase)) wallpaperBase = "wallpaper_aurora";
        var wallpaper = wallpaperBase + (dark ? "_dark" : "_light");
        var stamp = picture ? new FileInfo(picturePath).LastWriteTimeUtc.Ticks : 0;
        var sig = $"{mode}|{Preferences.Get(BrowserBackground.ColorKey, "")}|{picturePath}|{stamp}|{wallpaper}|{dark}";
        if (!force && sig == _bgSig) return;
        _bgSig = sig;

        Brush b = new LinearGradientBrush(new GradientStopCollection
        {
            new GradientStop(Color.FromArgb(dark ? "#1B1736" : "#E3ECFF"), 0f),
            new GradientStop(Color.FromArgb(dark ? "#2A2050" : "#F3E8FF"), 1f)
        }, new Point(0, 0), new Point(1, 1));
        if (custom != null) b = new SolidColorBrush(custom);

        var wall = !picture && !builtIn && custom == null;
        TopBar.Background = new SolidColorBrush(StartChromeColor());
        Start.Background = b;

        _pal = BuildPalette(custom, picture, picturePath);
        StartBgImage.IsVisible = picture || wall || builtIn;
        StartScrim.IsVisible = picture || builtIn;
        if (picture)
        {
            if (force || _picturePathShown != picturePath + stamp)
            {
                _picturePathShown = picturePath + stamp;
                StartBgImage.Source = ImageSource.FromStream(() => File.OpenRead(picturePath));
            }
            StartScrim.Color = Color.FromArgb(_pal.Primary == Colors.White ? "#22000000" : "#0D000000");
        }
        else if (builtIn)
        {
            if (force || _picturePathShown != wallpaper)
            {
                _picturePathShown = wallpaper;
                StartBgImage.Source = wallpaper;
            }
            StartScrim.Color = Color.FromArgb(dark ? "#12000000" : "#10FFFFFF");
        }
        else if (wall)
        {
            var defaultWallpaper = dark ? "start_wallpaper_dark" : "start_wallpaper_light";
            if (force || _picturePathShown != defaultWallpaper) { _picturePathShown = defaultWallpaper; StartBgImage.Source = defaultWallpaper; }
        }
        else { StartBgImage.Source = null; _picturePathShown = ""; }

        ApplyStartPalette();
        if (_tilesKey != _pal.Key) BuildQuickAccess();
        if (_tabs.Count > _tab) ApplyIncognitoAppearance();
        else ApplyTopBarContrast(custom);
    }

    List<Article> _articles = new();
    DateTime _articlesAt = DateTime.MinValue;
    bool _articlesBusy;
    string _articleFilter = "";

    async void RefreshArticles(bool force = false)
    {
        if (!ArticleFeed.Enabled) { ArticlesCard.IsVisible = false; return; }
        if (_articlesBusy) return;
        if (!force && _articles.Count > 0 && DateTime.UtcNow - _articlesAt < TimeSpan.FromMinutes(15)) { ArticlesCard.IsVisible = !_inc; return; }
        _articlesBusy = true;
        try
        {
            if (_articles.Count == 0)
            {
                var saved = ArticleFeed.Cached(out _);
                if (saved.Count > 0) { _articles = saved; RenderArticles(); }
            }
            var items = await ArticleFeed.LoadAsync(force);
            if (items.Count > 0) { _articles = items; _articlesAt = DateTime.UtcNow; RenderArticles(); }
            else if (_articles.Count == 0) ArticlesCard.IsVisible = false;
        }
        catch { }
        finally { _articlesBusy = false; }
    }

    public void ReloadArticles()
    {
        _articles = new List<Article>();
        _articlesAt = DateTime.MinValue;
        _articleFilter = "";
        ArticleRows.Children.Clear();
        ArticlesCard.IsVisible = false;
        if (Start.IsVisible) RefreshArticles(true);
    }

    void OnHideArticles(object? sender, EventArgs e)
    {
        ArticleFeed.Enabled = false;
        ArticlesCard.IsVisible = false;
        AppToast.Show("Top stories hidden. Turn them back on in Settings → Browser.", ToastKind.Info);
    }

    void RenderArticles()
    {
        ArticleRows.Children.Clear();
        ArticleChips.Children.Clear();
        var dark = ThemePalette.IsDark;
        var p = _pal;
        var primary = p.Themed ? Color.FromArgb(dark ? "#F2F5FF" : "#141A2A") : p.Primary;
        var secondary = p.Themed ? Color.FromArgb(dark ? "#B4BED3" : "#4B5870") : p.Secondary;
        var accent = p.Themed ? Color.FromArgb(dark ? "#8FB4FF" : "#1B5BD8") : p.Accent;

        var categories = _articles.Select(a => a.Category).Distinct().ToList();
        if (_articleFilter.Length > 0 && !categories.Contains(_articleFilter)) _articleFilter = "";
        if (categories.Count > 1)
        {
            ArticleChips.Children.Add(Chip("All", "", primary, accent));
            foreach (var c in categories) ArticleChips.Children.Add(Chip(c, c, primary, accent));
        }
        ArticleChipsScroll.IsVisible = categories.Count > 1;

        var shown = _articles.Where(a => _articleFilter.Length == 0 || a.Category == _articleFilter).Take(9).ToList();
        for (var i = 0; i < shown.Count; i++)
            ArticleRows.Children.Add(i == 0 ? ArticleHero(shown[i], primary, secondary) : ArticleRow(shown[i], primary, secondary));
        ArticlesTitle.Text = "TOP STORIES";
        ArticlesCard.IsVisible = shown.Count > 0 && ArticleFeed.Enabled && !_inc;
    }

    View Chip(string text, string value, Color primary, Color accent)
    {
        var on = _articleFilter == value;
        var chip = new Border
        {
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 16 }, Stroke = Colors.Transparent,
            Padding = new Thickness(13, 7), BackgroundColor = on ? accent : Color.FromArgb("#2A808080"),
            Content = new Label { Text = text, FontSize = 12, FontAttributes = FontAttributes.Bold, TextColor = on ? Tokens.On(accent) : primary }
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => { _articleFilter = value; RenderArticles(); };
        chip.GestureRecognizers.Add(tap);
        SemanticProperties.SetDescription(chip, text);
        return chip;
    }

    static string Meta(Article a) =>
        a.Source + (a.Category == ArticleFeed.MySources ? "" : "  •  " + a.Category) + (a.Published == null ? "" : "  •  " + ArticleFeed.Ago(a.Published));

    View ArticleHero(Article a, Color primary, Color secondary)
    {
        var box = new VerticalStackLayout { Spacing = 8 };
        if (a.Image != null)
            box.Children.Add(new Border
            {
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 16 }, Stroke = Colors.Transparent,
                HeightRequest = 168, BackgroundColor = Color.FromArgb("#22808080"),
                Content = new Image { Source = ImageSource.FromUri(new Uri(a.Image)), Aspect = Aspect.AspectFill }
            });
        box.Children.Add(new Label { Text = a.Title, FontSize = 18, FontAttributes = FontAttributes.Bold, TextColor = primary, MaxLines = 3, LineBreakMode = LineBreakMode.TailTruncation });
        box.Children.Add(new Label { Text = Meta(a), FontSize = 11, TextColor = secondary });
        return WithTap(box, a);
    }

    View ArticleRow(Article a, Color primary, Color secondary)
    {
        var text = new VerticalStackLayout
        {
            Spacing = 4, VerticalOptions = LayoutOptions.Center,
            Children =
            {
                new Label { Text = a.Title, FontSize = 15, FontAttributes = FontAttributes.Bold, TextColor = primary, MaxLines = 3, LineBreakMode = LineBreakMode.TailTruncation },
                new Label { Text = Meta(a), FontSize = 11, TextColor = secondary }
            }
        };
        var row = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(new GridLength(a.Image == null ? 0 : 96)) } };
        row.Add(text, 0, 0);
        if (a.Image != null)
            row.Add(new Border
            {
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 14 }, Stroke = Colors.Transparent,
                WidthRequest = 96, HeightRequest = 68, BackgroundColor = Color.FromArgb("#22808080"),
                Content = new Image { Source = ImageSource.FromUri(new Uri(a.Image)), Aspect = Aspect.AspectFill }
            }, 1, 0);
        return WithTap(row, a);
    }

    View WithTap(View view, Article a)
    {
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => Navigate(a.Link);
        view.GestureRecognizers.Add(tap);
        SemanticProperties.SetDescription(view, a.Title + ", " + a.Source);
        return view;
    }

    void AddHistory(string? url, string? title, TabState tab)
    {
        if (tab.IsIncognito || string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var u) ||
            (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps)) return;
        var t = string.IsNullOrWhiteSpace(title) ? u.Host : title.Trim();
        var item = new FeedItem(u.ToString(), t, u.Host, "", DateTime.UtcNow);

        lock (_pendingHistory)
        {
            _pendingHistory.RemoveAll(x => string.Equals(x.Id, item.Id, StringComparison.OrdinalIgnoreCase));
            _pendingHistory.Add(item);
            if (_historyFlushQueued) return;
            _historyFlushQueued = true;
        }
        _ = Task.Delay(1200).ContinueWith(_ => FlushPendingHistory(), TaskScheduler.Default);
    }

    void FlushPendingHistory()
    {
        List<FeedItem> batch;
        lock (_pendingHistory)
        {
            batch = _pendingHistory.ToList();
            _pendingHistory.Clear();
            _historyFlushQueued = false;
        }
        if (batch.Count > 0) { try { Store.AddMany("bhist", batch, 500); } catch { } }
    }

    public void ApplyPrivacyToAllTabs()
    {
        foreach (var tab in _tabs)
            if (tab.View.Handler?.PlatformView is Android.Webkit.WebView native) PrivacyPolicy.Apply(native);
    }

    public void ClearWebHistory()
    {
        ClearBrowsingHistory();
    }

    public void ApplyDataPolicyToAllTabs()
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            foreach (var tab in _tabs)
            {
                tab.QualityAppliedFor = null;
                if (tab.View.Handler?.PlatformView is Android.Webkit.WebView native) DataSaver.Apply(native);
            }
        });
    }

    public void ClearWebCache()
    {
        foreach (var tab in _tabs)
            if (tab.View.Handler?.PlatformView is Android.Webkit.WebView native)
            {
                try { native.ClearCache(true); } catch { }
            }
    }

    public void ClearBrowsingHistory()
    {
        lock (_pendingHistory) _pendingHistory.Clear();
        Store.Save("bhist", new List<FeedItem>());
        SearchHistory.Clear();
        foreach (var tab in _tabs.Where(t => !t.IsIncognito))
            (tab.View.Handler?.PlatformView as Android.Webkit.WebView)?.ClearHistory();
    }

    public void OnMemoryTrim()
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            for (var i = 0; i < _tabs.Count; i++)
            {
                var tab = _tabs[i];
                if (i == _tab || tab.IsPlaying) continue;
                if (tab.View.Handler?.PlatformView is Android.Webkit.WebView native)
                {
                    try { native.OnPause(); native.ClearCache(false); } catch { }
                }
            }
        });
    }

    Android.Webkit.WebView? Plat => Web.Handler?.PlatformView as Android.Webkit.WebView;

    static bool IsWeb(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps);

    string? ActiveUrl()
    {
        if (Start.IsVisible || _tab < 0 || _tab >= _tabs.Count) return null;
        var tab = _tabs[_tab];
        var live = (tab.View.Handler?.PlatformView as Android.Webkit.WebView)?.Url;
        if (IsWeb(live)) return live;
        if (IsWeb(tab.Sniffer?.Page)) return tab.Sniffer!.Page;
        return IsWeb(tab.Url) ? tab.Url : null;
    }

    string? ActiveHost() => Uri.TryCreate(ActiveUrl(), UriKind.Absolute, out var u) ? u.Host : null;

    string ActiveTitle()
    {
        var tab = _tabs[_tab];
        var live = (tab.View.Handler?.PlatformView as Android.Webkit.WebView)?.Title;
        return !string.IsNullOrWhiteSpace(live) ? live! : tab.Title;
    }

    void GoStartPage()
    {
        SaveTab();
        var tab = _tabs[_tab];
        tab.Url = string.Empty;
        tab.Title = "New tab";
        tab.HasLoaded = true;
        tab.ResetHistory = true;
        tab.VideoId = null;
        Web.Source = "about:blank";
        Start.IsVisible = true;
        tab.Preview = null; tab.PreviewIsHome = false;
        Url.Text = string.Empty;
        UpdateSecurityIndicator(null);
        _found.Clear();
        UpdateDownloadButton();
        PersistSession();
    }

    public bool IsOnStartPage => Start.IsVisible;
    public void ShowStartPage() => GoStartPage();

    bool PullAllowed(TabState tab) =>
        _tabs[_tab] == tab && !Start.IsVisible && !MenuLayer.IsVisible && !QuickSettingsLayer.IsVisible && !tab.IsPlaying;

    void OnPull(double p)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            PullIndicator.IsVisible = p > 0.02;
            PullIndicator.Opacity = Math.Min(1, p * 1.3);
            PullIndicator.TranslationY = -62 + p * 96;
            PullGlyph.Rotation = p * 300;
            PullGlyph.Text = p >= 1 ? "↻" : "⟳";
        });
    }

    void OnPullEnd(bool refresh)
    {
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            if (refresh)
            {
                Plat?.Reload();
                PullIndicator.TranslationY = 40;
                await PullGlyph.RotateTo(PullGlyph.Rotation + 360, 650, Easing.CubicInOut);
            }
            await Task.WhenAll(PullIndicator.FadeTo(0, 160), PullIndicator.TranslateTo(0, -70, 160, Easing.CubicIn));
            PullIndicator.IsVisible = false;
            PullGlyph.Rotation = 0;
            PullGlyph.Text = "⟳";
        });
    }

    bool _menuBuilt;
    int _menuTabCount = -1;
    Grid? _quickSettingsCards;
    int _quickSettingsCardIndex;
    async void OnMenu(object? s, EventArgs e)
    {
        if (QuickSettingsLayer.IsVisible) await CloseQuickSettingsAsync();
        if (MenuLayer.IsVisible) { await CloseMenuAsync(); return; }
        // Navigation availability changes after every page load, so rebuild the small menu on open.
        MenuList.Clear();
        BuildMenu();
        _menuBuilt = true;
        _menuTabCount = _tabs.Count;
        MenuLayer.IsVisible = true;
        MenuLayer.Opacity = 1;
        MenuPanel.Opacity = 1;
        MenuPanel.TranslationY = 22;
        await MenuPanel.TranslateTo(0, 0, 155, Easing.CubicOut);
    }

    async void OnCloseMenu(object? s, EventArgs e) => await CloseMenuAsync();

    async Task CloseMenuAsync()
    {
        if (!MenuLayer.IsVisible) return;
        try { await MenuPanel.TranslateTo(0, 22, 100, Easing.CubicIn); } catch { }
        MenuLayer.IsVisible = false;
    }

    static Color Ink => ThemePalette.IsDark ? Color.FromArgb("#F3EFF8") : Color.FromArgb("#34394A");

    void Item(string icon, string text, Func<Task> act)
    {
        var g = new Grid { Padding = new Thickness(12, 9), MinimumHeightRequest = 46, ColumnSpacing = 12,
            ColumnDefinitions = { new ColumnDefinition(new GridLength(34)), new ColumnDefinition(GridLength.Star) } };
        var glyph = Icons.Tile(icon, 34, 19);
        g.Add(glyph, 0, 0);
        g.Add(new Label { Text = text, FontSize = 13, FontAttributes = FontAttributes.None, TextColor = SurfPlayDesign.Text, LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 1, VerticalOptions = LayoutOptions.Center }, 1, 0);
        var tp = new TapGestureRecognizer();
        tp.Tapped += async (_, _) =>
        {
            await g.ScaleTo(.985, 65, Easing.CubicOut);
            await g.ScaleTo(1, 85, Easing.CubicOut);
            await CloseMenuAsync(); await act();
        };
        g.GestureRecognizers.Add(tp);
        MenuList.Add(g);
    }

    void ToggleItem(string icon, string text, bool on, Action<bool> changed)
    {
        var sw = new Switch { IsToggled = on, VerticalOptions = LayoutOptions.Center };
        sw.Toggled += (_, e) => changed(e.Value);
        var g = new Grid { Padding = new Thickness(12, 6), MinimumHeightRequest = 48, ColumnSpacing = 12,
            ColumnDefinitions = { new ColumnDefinition(new GridLength(34)), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
        var glyph = Icons.Tile(icon, 34, 19);
        sw.OnColor = Tokens.Get("Accent"); sw.ThumbColor = Colors.White;
        g.Add(glyph, 0, 0);
        g.Add(new Label { Text = text, FontSize = 13, FontAttributes = FontAttributes.None, TextColor = SurfPlayDesign.Text, LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 1, VerticalOptions = LayoutOptions.Center }, 1, 0);
        g.Add(sw, 2, 0);
        MenuList.Add(g);
    }

    void Divider() => MenuList.Add(new BoxView { HeightRequest = 1, Margin = new Thickness(12, 6), Color = Tokens.Get(SurfPlayDesign.Dark ? "BorderDark" : "BorderLight") });

    void QuickRow()
    {
        var canBack = Plat?.CanGoBack() == true && !Start.IsVisible;
        var canFwd = Plat?.CanGoForward() == true && !Start.IsVisible;
        var canReload = !Start.IsVisible && Plat != null;
        var row = new Grid { Padding = new Thickness(2, 4, 2, 2), ColumnSpacing = 2 };
        for (var i = 0; i < 3; i++) row.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        void Btn(int col, string glyph, string caption, bool enabled, Func<Task> act)
        {
            var v = new VerticalStackLayout { Spacing = 0, Padding = new Thickness(0, 4), Opacity = enabled ? 1 : 0.35, HorizontalOptions = LayoutOptions.Fill };
            v.Add(Icons.Create(glyph, 22, Ink));
            v.Add(new Label { Text = caption, FontSize = 10, HorizontalOptions = LayoutOptions.Center, TextColor = Ink });
            var tp = new TapGestureRecognizer();
            tp.Tapped += async (_, _) => { if (!enabled) return; await CloseMenuAsync(); await act(); };
            v.GestureRecognizers.Add(tp);
            row.Add(v, col, 0);
        }
        Btn(0, "arrow-left", "Back", canBack, NavigateBackFromControlCenter);
        Btn(1, "arrow-right", "Forward", canFwd, NavigateForwardFromControlCenter);
        Btn(2, "refresh", "Reload", canReload, ReloadFromControlCenter);
        MenuList.Add(row);
    }


    Task NavigateBackFromControlCenter()
    {
        var active = Plat;
        if (!Start.IsVisible && active?.CanGoBack() == true) active.GoBack();
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(80), UpdateBrowserNavigationUi);
        return Task.CompletedTask;
    }

    Task NavigateForwardFromControlCenter()
    {
        var active = Plat;
        if (!Start.IsVisible && active?.CanGoForward() == true) active.GoForward();
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(80), UpdateBrowserNavigationUi);
        return Task.CompletedTask;
    }

    Task ReloadFromControlCenter()
    {
        var active = Plat;
        if (!Start.IsVisible && active != null) active.Reload();
        return Task.CompletedTask;
    }

    async Task OpenQuickSettingsAsync()
    {
        if (MenuLayer.IsVisible) await CloseMenuAsync();
        BuildQuickSettings();
        QuickSettingsLayer.IsVisible = true;
        QuickSettingsPanel.Opacity = 0;
        QuickSettingsPanel.TranslationY = 18;
        await Task.WhenAll(
            QuickSettingsPanel.FadeTo(1, 130, Easing.CubicOut),
            QuickSettingsPanel.TranslateTo(0, 0, 150, Easing.CubicOut));
    }

    async void OnCloseQuickSettings(object? sender, EventArgs e) => await CloseQuickSettingsAsync();

    async Task CloseQuickSettingsAsync()
    {
        if (!QuickSettingsLayer.IsVisible) return;
        await Task.WhenAll(
            QuickSettingsPanel.FadeTo(0, 90, Easing.CubicIn),
            QuickSettingsPanel.TranslateTo(0, 14, 90, Easing.CubicIn));
        QuickSettingsLayer.IsVisible = false;
        QuickSettingsPanel.TranslationY = 0;
    }

    void BuildQuickSettings()
    {
        QuickSettingsList.Clear();
        _quickSettingsCardIndex = 0;
        _quickSettingsCards = new Grid { ColumnSpacing = 10, RowSpacing = 10, ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) } };
        QuickSettingsList.Add(_quickSettingsCards);
        QuickToggle("shield-check", "Ad & tracker blocking", "Protect websites from known trackers", AdBlock.Enabled, enabled =>
        {
            AdBlock.Enabled = enabled;
            AdBlock.Version++;
            Preferences.Set("adblock", enabled);
        });
        QuickToggle("bolt", "Data saver", "Reduce background loading and image use", DataSaver.Current != DataSaver.Mode.Off, enabled =>
        {
            Preferences.Set(DataSaver.ModeKey, enabled ? (int)DataSaver.Mode.MobileDataOnly : (int)DataSaver.Mode.Off);
            ApplyDataPolicyToAllTabs();
        });
        QuickToggle("tv", "Desktop site", "Use desktop layout for this tab", _tabs[_tab].DesktopMode, SetDesktopMode);
        QuickToggle("skip-next", "Autoplay next video", "Continue to the next supported video", AutoPlay.Enabled, SetAutoPlay);
        QuickToggle("theme", "Dark theme", "Switch the whole app to light or dark", ThemePalette.IsDark, enabled =>
        {
            Preferences.Set("theme", enabled ? 2 : 1);
            App.ApplyTheme();
        });
        QuickAction("shield", "Privacy dashboard", OnPrivacyDashboard);
        QuickAction("sliders", "All browser settings", NavigationService.OpenSettings);
    }

    void AddQuickSettingsCard(View view, bool fullWidth = false)
    {
        if (_quickSettingsCards == null) return;
        var index = _quickSettingsCardIndex++;
        var row = index / 2;
        var col = index % 2;
        while (_quickSettingsCards.RowDefinitions.Count <= row) _quickSettingsCards.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        _quickSettingsCards.Add(view, fullWidth ? 0 : col, row);
        if (fullWidth) Grid.SetColumnSpan(view, 2);
    }

    Border QuickSettingsCard(View content, double minHeight = 116)
    {
        var card = new Border
        {
            Padding = new Thickness(10, 10), MinimumHeightRequest = minHeight,
            StrokeThickness = 1, Stroke = Tokens.Get(SurfPlayDesign.Dark ? "BorderDark" : "BorderLight"),
            BackgroundColor = Tokens.Get(SurfPlayDesign.Dark ? "SurfaceDark" : "SurfaceLight"),
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 18 }, Content = content
        };
        return card;
    }

    void QuickToggle(string glyph, string title, string subtitle, bool value, Action<bool> changed)
    {
        var toggle = new Switch { IsToggled = value, OnColor = Tokens.Get("Accent"), ThumbColor = Colors.White, HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Center };
        toggle.Toggled += (_, e) => changed(e.Value);
        var top = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
        top.Add(Icons.Tile(glyph, 40, 21), 0, 0);
        top.Add(toggle, 1, 0);
        var text = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.End };
        text.Add(new Label { Text = title, FontSize = 12, FontAttributes = FontAttributes.Bold, TextColor = SurfPlayDesign.Text, MaxLines = 2 });
        text.Add(new Label { Text = subtitle, FontSize = 9, TextColor = SurfPlayDesign.Muted, MaxLines = 2, LineBreakMode = LineBreakMode.TailTruncation });
        var content = new VerticalStackLayout { Spacing = 8, Children = { top, text } };
        AddQuickSettingsCard(QuickSettingsCard(content));
    }

    void QuickAction(string glyph, string title, Func<Task> action)
    {
        var content = new VerticalStackLayout { Spacing = 8 };
        var top = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
        top.Add(Icons.Tile(glyph, 40, 21), 0, 0);
        top.Add(Icons.Create("chevron-right", 18, SurfPlayDesign.Muted), 1, 0);
        content.Add(top);
        content.Add(new Label { Text = title, FontSize = 12, FontAttributes = FontAttributes.Bold, TextColor = SurfPlayDesign.Text, VerticalOptions = LayoutOptions.End });
        var card = QuickSettingsCard(content, 96);
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) => { await CloseQuickSettingsAsync(); await action(); };
        card.GestureRecognizers.Add(tap);
        AddQuickSettingsCard(card, fullWidth: title == "All browser settings");
    }

    void BuildMenu()
    {
        MenuList.Clear();
        QuickRow();
        Divider();
        Item("star", "Bookmarks", ShowBookmarks);
        Item("tabs", $"Tabs ({_tabs.Count})", () => ShowTabs());
        if (_closedTabs.Count > 0) Item("undo", $"Restore closed tab ({_closedTabs.Count})", RestoreClosedTab);
        Item("plus", "New tab", () => NewTab(false));
        Item("copy", "Duplicate current tab", DuplicateCurrentTab);
        Item("close", "Close other tabs", CloseOtherTabs);
        Item("incognito", "New private tab", () => NewTab(true));
        ToggleItem("tv", "Desktop mode", _tabs[_tab].DesktopMode, SetDesktopMode);
        ToggleItem("tv", "Desktop mode for new tabs", Preferences.Get(DesktopModeKey, false),
            enabled => Preferences.Set(DesktopModeKey, enabled));
        Divider();
        Item("home", "Start page", () => { GoStartPage(); return Task.CompletedTask; });
        Item("clock", "Browsing history", () => Navigation.PushModalAsync(new BrowserHistoryPage()));
        Item("download", "Downloads", NavigationService.OpenDownloads);
        Item("folder", "Downloaded files", NavigationService.OpenFiles);
        Item("sliders", "Settings", NavigationService.OpenSettings);
        Item("info", "About SurfPlay", NavigationService.OpenAbout);
        if (!Start.IsVisible) Item("search", "Find in page", FindInPage);
        if (_found.Count > 0) Item("download", "Download video", DlPick);
        if (_ytId != null) Item("play", "Play in SurfPlay Player", OpenNativePlayer);
        if (_ytId != null) ToggleItem("shield", "Ad fallback: SurfPlay Player", Preferences.Get("adswitch", false), v => Preferences.Set("adswitch", v));
        Divider();
        ToggleItem("skip-next", "Autoplay (next video)", AutoPlay.Enabled, SetAutoPlay);
        Item("shield-check", "Privacy dashboard", OnPrivacyDashboard);
        var siteHost = ActiveHost();
        if (siteHost != null) ToggleItem("block", "Ad blocker · " + AdBlock.SiteKey(siteHost), AdBlock.Active(siteHost), enabled => SetSiteAdBlock(siteHost, enabled));
        else Item("block", "Ad blocker (open a website)", () => { AppToast.Show("Open a website first. The start screen has no site to configure.", ToastKind.Warning); return Task.CompletedTask; });
        Item("trash", "Clear cookies and history", ClearBrowserData);
    }

    void UpdateTabBtn()
    {
        TabBtn.Text = $"▢{_tabs.Count}";
        if (NavTabsCount != null) NavTabsCount.Text = _tabs.Count > 99 ? "99+" : _tabs.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        UpdateBrowserNavigationUi();
    }

    void UpdateBrowserNavigationUi()
    {
        if (NavBackBtn == null) return;
        var native = Plat;
        var onWebPage = !Start.IsVisible && native != null;
        NavBackBtn.IsEnabled = onWebPage && native!.CanGoBack();
        NavForwardBtn.IsEnabled = onWebPage && native!.CanGoForward();
        NavBackBtn.Opacity = NavBackBtn.IsEnabled ? 1 : 0.38;
        NavForwardBtn.Opacity = NavForwardBtn.IsEnabled ? 1 : 0.38;
    }

    void UpdateSecurityIndicator(string? url)
    {
        UpdateBarIcons();
    }

    bool PageOpen => !Start.IsVisible && Uri.TryCreate(ActiveUrl(), UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps);

    void UpdateBarIcons()
    {
        if (SiteInfoBtn == null) return;
        var show = PageOpen && !Url.IsFocused;
        SiteInfoBtn.IsVisible = show;
        ShieldBtn.IsVisible = show;
        PipBtn.IsVisible = show && IsYoutubeWatchPage();
    }

    bool IsYoutubeWatchPage()
    {
        if (!Uri.TryCreate(Plat?.Url, UriKind.Absolute, out var u)) return false;
        var h = u.Host.ToLowerInvariant();
        if (h == "youtu.be") return true;
        var yt = h == "youtube.com" || h.EndsWith(".youtube.com");
        var p = u.AbsolutePath;
        return yt && (p.StartsWith("/watch", StringComparison.Ordinal) || p.StartsWith("/shorts", StringComparison.Ordinal) || p.StartsWith("/live", StringComparison.Ordinal));
    }

    bool VideoOnPage() => (_tabs.Count > _tab && _tabs[_tab].VideoId != null) || _found.Any(IsDirectVideoUrl) || FacebookMedia.IsFacebook(Plat?.Url);

    SiteContext BuildSiteContext()
    {
        var url = ActiveUrl() ?? "";
        var host = ActiveHost() ?? "";
        var secure = Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps;
        var origin = Uri.TryCreate(url, UriKind.Absolute, out var o) ? o.GetLeftPart(UriPartial.Authority) : "";
        return new SiteContext
        {
            Host = host, Origin = origin, Url = url, Secure = secure,
            ShieldUp = () => AdBlock.Active(host),
            SetShield = on => SetSiteAdBlock(host, on),
            Blocked = () => _tabs[_tab].Sniffer?.TabBlockedRequests ?? 0,
            ShredAsync = () => ShredSiteData(host, origin),
            PickElement = StartElementPicker,
            AllowDomainAsync = () => AllowDomainOnSite(host),
            GlobalSettingsAsync = OnPrivacyDashboard,
            Reload = () => { var wv = Plat; if (wv == null) return; SiteRules.ApplyTo(wv, host); wv.Reload(); }
        };
    }

    async void OnShields(object? sender, EventArgs e)
    {
        if (!PageOpen) return;
        try { await Navigation.PushModalAsync(new ShieldsPopup(BuildSiteContext()), false); } catch { }
    }

    async void OnSiteInfo(object? sender, EventArgs e)
    {
        if (!PageOpen) return;
        await SitePopups.ShowSiteInfoAsync(this, BuildSiteContext());
    }

    DateTime _pickUntil = DateTime.MinValue;

    void StartElementPicker()
    {
        if (!PageOpen || Plat is not Android.Webkit.WebView view) return;
        var tab = _tabs[_tab];
        StopElementPicker(tab);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        tab.PickToken = token;
        _pickUntil = DateTime.UtcNow.AddSeconds(90);
        try { view.EvaluateJavascript(SiteRules.PickerScriptFor(token), null); }
        catch { StopElementPicker(tab); AppToast.Show("Could not start the element picker", ToastKind.Warning); return; }
        Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(90), () => { if (tab.PickToken == token) StopElementPicker(tab); });
        AppToast.Show("Tap the item you want to hide", ToastKind.Info);
    }

    void StopElementPicker(TabState tab)
    {
        tab.PickToken = null;
        _pickUntil = DateTime.MinValue;
    }

    void OnElementPicked(TabState tab, string token, string selector)
    {
        if (DateTime.UtcNow > _pickUntil || tab.PickToken != token || _tabs[_tab] != tab) { StopElementPicker(tab); return; }
        StopElementPicker(tab);
        if (selector.IndexOfAny(new[] { '{', '}', ';', '<', '>', '\\' }) >= 0) return;
        var host = ActiveHost();
        if (host == null) return;
        SiteRules.Edit(host, r => { if (!r.Hidden.Contains(selector)) r.Hidden.Add(selector); });
        var js = SiteRules.HiddenJs(host);
        if (js.Length > 0) Plat?.EvaluateJavascript(js, null);
        AppToast.Show("Hidden on this site. Undo: Shields → Block element", ToastKind.Success);
    }

    async Task ShredSiteData(string host, string origin)
    {
        try
        {
            var cookies = CookieManager.Instance;
            if (cookies != null && origin.Length > 0)
            {
                var names = (cookies.GetCookie(origin) ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
                    .Select(c => c.Split('=')[0].Trim()).Where(n => n.Length > 0).Distinct().ToList();
                var parts = host.Split('.');
                var domains = new List<string> { "" };
                for (var i = 0; i < parts.Length - 1; i++) domains.Add("; Domain=." + string.Join('.', parts[i..]));
                foreach (var name in names)
                    foreach (var d in domains)
                        cookies.SetCookie(origin, $"{name}=; Max-Age=0; Expires=Thu, 01 Jan 1970 00:00:00 GMT; Path=/{d}", null);
                cookies.Flush();
            }
            WebStorage.Instance?.DeleteOrigin(origin);
            Plat?.Reload();
            AppToast.Show("Data of " + host + " deleted", ToastKind.Success);
        }
        catch { AppToast.Show("Could not delete the data of this site", ToastKind.Warning); }
        await Task.CompletedTask;
    }

    async Task AllowDomainOnSite(string host)
    {
        var allowed = AdBlock.GetSiteRequestAllows(host);
        var choices = new List<string> { "Add domain" };
        choices.AddRange(allowed.Select(x => "Remove: " + x));
        var choice = await DisplayActionSheet("Site-specific domain exceptions", "Cancel", null, choices.ToArray());
        if (choice == "Add domain")
        {
            var domain = await DisplayPromptAsync("Site exception", "Allow this domain's requests on this website only:", "Add", "Cancel", "example-cdn.com", maxLength: 253);
            if (string.IsNullOrWhiteSpace(domain)) return;
            domain = domain.Trim().TrimEnd('.').ToLowerInvariant();
            if (AdBlock.AddSiteRequestAllow(host, domain)) AppToast.Show($"{domain} is allowed on {host}", ToastKind.Success);
            else AppToast.Show("Enter a valid domain name, such as cdn.example.com", ToastKind.Warning);
        }
        else if (choice != null && choice.StartsWith("Remove: ", StringComparison.Ordinal))
        {
            var domain = choice[8..];
            AdBlock.RemoveSiteRequestAllow(host, domain);
            AppToast.Show($"{domain} is protected again on {host}", ToastKind.Info);
        }
    }

    const string PipOnJs = """
    (function(){
      var videos=[].slice.call(document.querySelectorAll('video'));
      var visible=function(v){var r=v.getBoundingClientRect();return r.width>80&&r.height>45&&r.bottom>0&&r.right>0&&r.top<innerHeight&&r.left<innerWidth;};
      var playing=videos.filter(function(v){return !v.paused&&!v.ended&&v.readyState>=2&&v.videoWidth>0&&visible(v);});
      playing.sort(function(a,b){var ar=a.getBoundingClientRect(),br=b.getBoundingClientRect();return br.width*br.height-ar.width*ar.height;});
      var v=playing[0]||videos.find(function(x){return !x.paused&&!x.ended&&x.readyState>=2&&x.videoWidth>0;})||
        videos.find(function(x){return x.readyState>=2&&x.videoWidth>0&&visible(x);});
      if(!v)return 'none';
      window.__spPipVideo=v;
      var style=document.getElementById('__sp_pip_css');
      if(!style){
        style=document.createElement('style');style.id='__sp_pip_css';
        style.textContent='html.__sp_pip,html.__sp_pip body{width:100%!important;height:100%!important;min-height:100%!important;margin:0!important;padding:0!important;overflow:hidden!important;background:#000!important}'+
          'html.__sp_pip .__sp_anc{transform:none!important;filter:none!important;perspective:none!important;contain:none!important;overflow:visible!important;clip-path:none!important;will-change:auto!important}'+
          'html.__sp_pip body *:not(.__sp_anc):not(video){visibility:hidden!important}'+
          'html.__sp_pip body video:not(.__sp_v){visibility:hidden!important}'+
          'html.__sp_pip video.__sp_v{display:block!important;position:fixed!important;inset:0!important;width:100vw!important;height:100vh!important;max-width:none!important;max-height:none!important;z-index:2147483647!important;object-fit:contain!important;background:#000!important;visibility:visible!important;transform:none!important;margin:0!important}';
        document.documentElement.appendChild(style);
      }
      for(var a=v.parentElement;a&&a!==document.documentElement;a=a.parentElement)a.classList.add('__sp_anc');
      v.classList.add('__sp_v');document.documentElement.classList.add('__sp_pip');
      return 'on|'+(v.videoWidth||16)+'|'+(v.videoHeight||9);
    })();
    """;
    const string PipOffJs = """
    (function(){
      document.documentElement.classList.remove('__sp_pip');
      [].slice.call(document.querySelectorAll('.__sp_anc')).forEach(function(a){a.classList.remove('__sp_anc')});
      [].slice.call(document.querySelectorAll('video.__sp_v')).forEach(function(v){v.classList.remove('__sp_v')});
      var style=document.getElementById('__sp_pip_css');if(style)style.remove();
      window.__spPipVideo=null;
    })();
    """;

    bool _inPip;
    bool _pipReady;
    public bool IsPipSessionReady => _pipReady || _inPip;
    int _pipWidth = 16, _pipHeight = 9;

    Android.App.PictureInPictureParams BuildPipParams(bool autoEnter)
    {
        var width = Math.Max(1, _pipWidth);
        var height = Math.Max(1, _pipHeight);
        var ratio = Math.Clamp((double)width / height, 1d / 2.39d, 2.39d);
        var builder = new Android.App.PictureInPictureParams.Builder();
        builder.SetAspectRatio(new Android.Util.Rational((int)Math.Round(ratio * 1000), 1000));
        // The WebView bounds are not the video's bounds; omitting a false source hint
        // lets Android perform the PiP transition using the actual window geometry.
        if (Android.OS.Build.VERSION.SdkInt >= Android.OS.BuildVersionCodes.S)
        {
            builder.SetSeamlessResizeEnabled(true);
            builder.SetAutoEnterEnabled(autoEnter);
        }
        return builder.Build()!;
    }

    void OnPip(object? sender, EventArgs e)
    {
        var activity = Platform.CurrentActivity;
        var webView = Plat;
        if (activity == null || webView == null) return;
        if (Android.OS.Build.VERSION.SdkInt < Android.OS.BuildVersionCodes.O ||
            !activity.PackageManager!.HasSystemFeature(Android.Content.PM.PackageManager.FeaturePictureInPicture))
        {
            AppToast.Show("Picture in picture is not available on this phone", ToastKind.Warning);
            return;
        }
        if (!IsYoutubeWatchPage())
        {
            AppToast.Show("Picture in picture is available on YouTube videos", ToastKind.Info);
            return;
        }

        SetPipChrome(true);
        webView.EvaluateJavascript(PipOnJs, new RawJsCb(raw =>
        {
            string value;
            try { value = JsonSerializer.Deserialize<string>(raw ?? "\"none\"") ?? "none"; }
            catch { value = raw?.Trim('\"') ?? "none"; }
            if (!value.StartsWith("on|", StringComparison.Ordinal))
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    SetPipChrome(false);
                    AppToast.Show("No playable video found on this page", ToastKind.Info);
                });
                return;
            }

            var parts = value.Split('|');
            if (parts.Length >= 3)
            {
                _ = int.TryParse(parts[1], out _pipWidth);
                _ = int.TryParse(parts[2], out _pipHeight);
            }
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                try
                {
                    await Task.Delay(110);
                    if (Plat != webView || !PageOpen)
                    {
                        _pipReady = false;
                        SetPipChrome(false);
                        webView.EvaluateJavascript(PipOffJs, null);
                        return;
                    }
                    _pipReady = true;
                    var parameters = BuildPipParams(true);
                    activity.SetPictureInPictureParams(parameters);
                    var entered = activity.EnterPictureInPictureMode(parameters);
                    _inPip = entered;
                    if (!entered)
                    {
                        _pipReady = false;
                        AppToast.Show("Could not start picture in picture", ToastKind.Warning);
                        SetPipChrome(false);
                        webView.EvaluateJavascript(PipOffJs, null);
                    }
                }
                catch
                {
                    _inPip = false;
                    _pipReady = false;
                    SetPipChrome(false);
                    webView.EvaluateJavascript(PipOffJs, null);
                    AppToast.Show("Could not start picture in picture", ToastKind.Warning);
                }
            });
        }));
    }

    public void TryEnterPipOnLeave()
    {
        if (!_pipReady || _inPip || Android.OS.Build.VERSION.SdkInt < Android.OS.BuildVersionCodes.O) return;
        try
        {
            var activity = Platform.CurrentActivity;
            if (activity == null) return;
            _inPip = activity.EnterPictureInPictureMode(BuildPipParams(false));
        }
        catch { _inPip = false; }
    }

    void SetPipChrome(bool pip)
    {
        if (pip) { MenuLayer.IsVisible = false; QuickSettingsLayer.IsVisible = false; }
        TopBar.IsVisible = !pip;
        BottomChrome.IsVisible = !pip;
        PullIndicator.IsVisible = false;
        if (pip) DlBtn.IsVisible = false; else UpdateDownloadButton();
        SetBottomBarVisible(!pip);
    }

    public void OnPipChanged(bool inPip)
    {
        _inPip = inPip;
        if (!inPip) _pipReady = false;
        SetPipChrome(inPip);
        if (inPip)
        {
            PlaybackService.AppVisible = true;
            PlaybackState.AppResumed();
            Plat?.OnResume();
            Plat?.ResumeTimers();
        }
        else
        {
            Plat?.EvaluateJavascript(PipOffJs, null);

            try { Platform.CurrentActivity?.SetPictureInPictureParams(BuildPipParams(false)); } catch { }
        }
    }

    static void SetBottomBarVisible(bool visible)
    {
        try
        {
            var root = Platform.CurrentActivity?.Window?.DecorView;
            if (root == null) return;
            var stack = new Stack<Android.Views.View>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var v = stack.Pop();
                if (v.GetType().Name.Contains("BottomNavigationView", StringComparison.Ordinal)) { v.Visibility = Android.Views.ViewStates.Gone; return; }
                if (v is Android.Views.ViewGroup g) for (var i = 0; i < g.ChildCount; i++) { var c = g.GetChildAt(i); if (c != null) stack.Push(c); }
            }
        }
        catch { }
    }

    async void OnToolbarDownloads(object? s, EventArgs e) => await NavigationService.OpenDownloads();
    async void OnOpenHistory(object? s, EventArgs e) => await NavigationService.OpenHistory();
    async void OnOpenBookmarks(object? s, EventArgs e) => await ShowBookmarks();
    async void OnOpenNewTab(object? s, EventArgs e) => await NewTab(false);
    void OnToolbarSearch(object? s, EventArgs e)
    {
        Url.Focus();
        Url.CursorPosition = 0;
        Url.SelectionLength = Url.Text?.Length ?? 0;
    }
    async void OnToolbarTabsTap(object? s, TappedEventArgs e) => await ShowTabs();
    void OnToolbarMenu(object? s, EventArgs e) => OnMenu(s, e);
    async void OnQuickSettings(object? s, EventArgs e) => await OpenQuickSettingsAsync();

    async Task RestoreClosedTab()
    {
        if (_closedTabs.Count == 0) return;
        var item = _closedTabs[^1];
        var previousCount = _tabs.Count;
        await NewTab(item.Incognito);
        if (_tabs.Count == previousCount) return;
        _closedTabs.RemoveAt(_closedTabs.Count - 1);
        if (Uri.TryCreate(item.Url, UriKind.Absolute, out _)) Navigate(item.Url);
    }

    async void OnTabs(object? s, EventArgs e) => await ShowTabs();

    void SaveTab()
    {
        if (Start.IsVisible)
        {
            _tabs[_tab].Url = "";
            PersistSession();
            return;
        }

        if (Plat is Android.Webkit.WebView wv)
        {
            _tabs[_tab].Url = wv.Url ?? _tabs[_tab].Sniffer?.Page ?? _tabs[_tab].Url;
        }
        else
        {
            var sniffer = _tabs[_tab].Sniffer;
            var page = sniffer?.Page;
            if (!string.IsNullOrEmpty(page) && page != "about:blank")
                _tabs[_tab].Url = page;
        }
        PersistSession();
    }

    static string DesktopUserAgent(string? original)
    {
        var ua = original ?? "";
        var match = Regex.Match(ua, @"Chrome/([0-9.]+)");
        var chrome = match.Success ? match.Groups[1].Value : "120.0.0.0";
        return $"Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/{chrome} Safari/537.36";
    }

    void RestoreSessionIntoMemory()
    {
        try
        {
            var stored = Preferences.Get(SessionKey, "");
            var json = SecureData.Unprotect(stored);
            if (string.IsNullOrWhiteSpace(json)) return;
            if (!SecureData.IsProtected(stored))
            {
                try { Preferences.Set(SessionKey, SecureData.Protect(json)); } catch { }
            }
            var session = JsonSerializer.Deserialize<BrowserSession>(json);
            if (session == null) return;

            _closedTabs.Clear();
            foreach (var item in (session.RecentlyClosed ?? new List<SessionClosedTab>()).TakeLast(10))
            {
                if (item != null && Uri.TryCreate(item.Url, UriKind.Absolute, out var closedUri) &&
                    (closedUri.Scheme == Uri.UriSchemeHttp || closedUri.Scheme == Uri.UriSchemeHttps))
                    _closedTabs.Add((item.Url, false));
            }

            if (session.Tabs == null || session.Tabs.Count == 0) return;
            var safe = session.Tabs
                .Select((item, index) => (item, index))
                .Where(x => x.item != null &&
                    Uri.TryCreate(x.item.Url, UriKind.Absolute, out var u) &&
                    (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps))
                .Take(MaxTabs)
                .ToList();
            if (safe.Count == 0) return;

            _tabs.Clear();
            foreach (var entry in safe)
            {
                var item = entry.item;
                var title = string.IsNullOrWhiteSpace(item.Title) ? HostOf(item.Url) : item.Title;
                _tabs.Add(new TabState
                {
                    Url = item.Url,
                    Title = title,
                    DesktopMode = item.DesktopMode,
                    SavedScrollY = Math.Max(0, item.ScrollY),
                    PendingScrollY = Math.Max(0, item.ScrollY),
                    HasLoaded = false,
                    IsIncognito = false
                });
            }

            var selected = safe.FindIndex(x => x.index == session.SelectedIndex);
            _tab = selected >= 0 ? selected : 0;
        }
        catch
        {
            Preferences.Remove(SessionKey);
            _closedTabs.Clear();
            _tabs.Clear();
            _tabs.Add(new TabState());
            _tab = 0;
        }
    }

    static int CurrentScroll(TabState t)
    {
        try
        {
            if (t.HasLoaded && t.View.Handler?.PlatformView is Android.Webkit.WebView w) t.SavedScrollY = Math.Max(0, w.ScrollY);
        }
        catch { }
        return t.SavedScrollY;
    }

    void PersistSession()
    {
        try
        {
            var regularTabs = _tabs.Where(t => !t.IsIncognito && Uri.TryCreate(t.Url, UriKind.Absolute, out var u) &&
                    (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps)).Take(MaxTabs).ToList();
            var selected = _tabs[_tab];
            var selectedIndex = regularTabs.IndexOf(selected);
            var session = new BrowserSession
            {
                SelectedIndex = selectedIndex >= 0 ? selectedIndex : 0,
                Tabs = regularTabs.Select(t => new SessionTab { Url = t.Url, Title = t.Title, DesktopMode = t.DesktopMode, ScrollY = CurrentScroll(t) }).ToList(),
                RecentlyClosed = _closedTabs
                    .Where(t => !t.Incognito && Uri.TryCreate(t.Url, UriKind.Absolute, out var u) &&
                        (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps))
                    .TakeLast(10)
                    .Select(t => new SessionClosedTab { Url = t.Url })
                    .ToList()
            };
            {
                var payload = JsonSerializer.Serialize(session);
                _ = Task.Run(() =>
                {
                    try { Preferences.Set(SessionKey, SecureData.Protect(payload)); }
                    catch (Exception ex) { Android.Util.Log.Warn("SurfPlay.Storage", "Session encryption failed: " + ex.GetType().Name); }
                });
            }
        }
        catch { }
    }

    void SetDesktopMode(bool enabled)
    {
        var tab = _tabs[_tab];
        tab.DesktopMode = enabled;
        if (tab.View.Handler?.PlatformView is Android.Webkit.WebView native)
        {
            tab.DefaultUserAgent ??= native.Settings.UserAgentString;
            native.Settings.UserAgentString = enabled ? DesktopUserAgent(tab.DefaultUserAgent) : tab.DefaultUserAgent;
            try { native.Reload(); } catch { }
        }
        PersistSession();
    }

    async Task DuplicateCurrentTab()
    {
        SaveTab();
        var source = _tabs[_tab];
        var url = source.Url;
        if (string.IsNullOrWhiteSpace(url)) { await NewTab(source.IsIncognito); return; }
        var before = _tabs.Count;
        await NewTab(source.IsIncognito);
        if (_tabs.Count > before) Navigate(url);
    }

    async Task CloseOtherTabs()
    {
        var keep = _tabs[_tab];
        for (var i = _tabs.Count - 1; i >= 0; i--)
            if (_tabs[i] != keep) await CloseTab(i);
        _tab = _tabs.IndexOf(keep);
        if (_tab < 0) _tab = 0;
        ShowTab();
        PersistSession();
    }

    void ShowTab()
    {
        for (var i = 0; i < _tabs.Count; i++) if (i != _tab && _tabs[i].PickToken != null) StopElementPicker(_tabs[i]);
        var t = _tabs[_tab];
        _sn = t.Sniffer;
        _inc = t.IsIncognito;
        _found.Clear();
        ApplyIncognitoAppearance();
        UpdateTabBtn();
        UpdateSecurityIndicator(string.IsNullOrWhiteSpace(t.Url) ? null : t.Url);
        foreach (var tab in _tabs)
        {
            var active = tab == t;
            tab.View.InputTransparent = !active;
            tab.View.Opacity = active ? 1 : 0.015;
            tab.View.ZIndex = active ? 1 : 0;

            if (tab.View.Handler?.PlatformView is Android.Webkit.WebView native)
            {
                try { if (active) native.OnResume(); else if (!tab.IsPlaying && _tabs.IndexOf(tab) != _playbackTab) native.OnPause(); } catch { }
            }
        }
        if (string.IsNullOrEmpty(t.Url) || t.Url == "about:blank")
        {
            Start.IsVisible = true;
            Url.Text = "";
            UpdateSecurityIndicator(null);
            UpdateBrowserNavigationUi();
            if (!t.HasLoaded) { t.View.Source = "about:blank"; t.HasLoaded = true; }
            return;
        }
        Start.IsVisible = false;
        Url.Text = t.Url;
        UpdateBrowserNavigationUi();
        if (!t.HasLoaded)
        {
            if (t.View.Handler?.PlatformView is Android.Webkit.WebView)
            {
                t.HasLoaded = true;
                t.View.Source = t.Url;
            }
        }
        if (t.Sniffer?.Page is string current && current.Length > 0) CheckYt(current);
    }

    public Task OpenNewTab(bool incognito) => NewTab(incognito);
    public int OpenTabCount => _tabs.Count;
    public void RefreshQuickAccess() => MainThread.BeginInvokeOnMainThread(BuildQuickAccess);

    async Task NewTab(bool incognito = false)
    {
        if (incognito && !IncognitoProfile.Supported)
        {
            await PremiumDialog.InfoAsync(this, "Private profile unavailable",
                "This device's Android System WebView does not support isolated browser profiles. SurfPlay will not open a tab that could share cookies or logins with regular browsing. Update Android System WebView/Chrome and try again.");
            return;
        }
        if (_tabs.Count >= MaxTabs)
        {
            await PremiumDialog.InfoAsync(this, "Tab limit reached", $"You have {_tabs.Count} tabs open and your limit is {TabLimit.Label(TabLimit.Value).ToLowerInvariant()}. Close a tab, or raise the limit in Settings → Browser → Tabs.");
            return;
        }
        if (!incognito)
        {
            var spare = _tabs.FindIndex(x => x.Placeholder && !x.IsIncognito);
            if (spare >= 0) { _tabs[spare].Placeholder = false; _tab = spare; ShowTab(); return; }
        }
        SaveTab();
        CaptureCurrentPreview();
        var tab = new TabState { IsIncognito = incognito, DesktopMode = Preferences.Get(DesktopModeKey, false) };
        _tabs.Add(tab);

        ConfigureTab(tab);
        WebHost.Add(tab.View);
        _tab = _tabs.Count - 1;
        if (incognito)
        {
            for (var i = 0; i < 60 && tab.View.Handler?.PlatformView is not Android.Webkit.WebView; i++)
                await Task.Delay(50);
            if (!tab.Isolated)
            {
                WebHost.Remove(tab.View);
                _tabs.Remove(tab);
                _tab = Math.Max(0, _tabs.Count - 1);
                ShowTab();
                await PremiumDialog.InfoAsync(this, "Private profile unavailable",
                    "Android WebView could not attach the isolated private profile. No website was opened, and your regular cookies were not exposed to a private tab.");
                return;
            }
        }
        ShowTab();
    }

    static string HostOf(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https")
            ? (u.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? u.Host[4..] : u.Host) : "";

    List<TabInfo> Snapshot()
    {
        SaveTab();
        var list = new List<TabInfo>();
        for (var i = 0; i < _tabs.Count; i++)
        {
            var t = _tabs[i];
            if (t.Placeholder && !t.IsIncognito && (string.IsNullOrEmpty(t.Url) || t.Url == "about:blank")) continue;
            var host = HostOf(t.Url);
            var blank = string.IsNullOrEmpty(t.Url) || t.Url == "about:blank";
            var title = blank ? "New tab" : (string.IsNullOrWhiteSpace(t.Title) || t.Title == "New tab" ? host : t.Title.Trim());
            var icon = t.Favicon != null && t.FaviconHost == host ? t.Favicon : null;

            if (i == _tab && !Start.IsVisible && !blank) { t.Preview = CaptureTabPreview(t) ?? t.Preview; t.PreviewIsHome = false; }
            else if (i == _tab && Start.IsVisible && blank && !t.IsIncognito) { t.Preview = CaptureStartPreview() ?? t.Preview; t.PreviewIsHome = t.Preview != null; }
            else if (blank && !t.PreviewIsHome) t.Preview = null;
            var preview = t.IsIncognito || (blank && !t.PreviewIsHome) ? null : t.Preview;
            list.Add(new TabInfo(i, title, host, icon, t.IsIncognito, i == _tab, t.IsPlaying, blank, preview));
        }
        return list;
    }

    void CaptureCurrentPreview()
    {
        var t = _tabs[_tab];
        if (t.IsIncognito) return;
        if (!Start.IsVisible) { t.Preview = CaptureTabPreview(t) ?? t.Preview; t.PreviewIsHome = false; }
        else { t.Preview = CaptureStartPreview() ?? t.Preview; t.PreviewIsHome = t.Preview != null; }
    }

    byte[]? CaptureStartPreview()
    {
        try
        {
            if (Start.Handler?.PlatformView is not Android.Views.View view || view.Width <= 0 || view.Height <= 0) return null;
            const int maxWidth = 360;
            var scale = Math.Min(1f, maxWidth / (float)view.Width);
            var width = Math.Max(1, (int)(view.Width * scale));
            var height = Math.Max(1, (int)(view.Height * scale));
            using var bitmap = Bitmap.CreateBitmap(width, height, Bitmap.Config.Rgb565!);
            using var canvas = new Android.Graphics.Canvas(bitmap);
            canvas.Scale(scale, scale);
            view.Draw(canvas);
            using var stream = new MemoryStream();
            bitmap.Compress(Bitmap.CompressFormat.Jpeg!, 62, stream);
            return stream.Length > 0 ? stream.ToArray() : null;
        }
        catch { return null; }
    }

    static byte[]? CaptureTabPreview(TabState tab)
    {
        try
        {
            if (tab.IsIncognito || tab.View.Handler?.PlatformView is not Android.Webkit.WebView web || web.Width <= 0 || web.Height <= 0)
                return null;
            const int maxWidth = 420;
            var scale = Math.Min(1f, maxWidth / (float)web.Width);
            var width = Math.Max(1, (int)(web.Width * scale));
            var height = Math.Max(1, (int)(web.Height * scale));
            using var bitmap = Bitmap.CreateBitmap(width, height, Bitmap.Config.Rgb565!);
            using var canvas = new Android.Graphics.Canvas(bitmap);
            canvas.Scale(scale, scale);
            web.Draw(canvas);
            using var stream = new MemoryStream();
            bitmap.Compress(Bitmap.CompressFormat.Jpeg!, 58, stream);
            return stream.Length > 0 ? stream.ToArray() : null;
        }
        catch { return null; }
    }

    async Task ShowTabs(bool startOnPrivate = false)
    {
        SaveTab();
        var startPrivate = startOnPrivate || _tabs[_tab].IsIncognito;
        var page = new TabSwitcherPage(Snapshot,
            select: i => { if (i >= 0 && i < _tabs.Count) { _tab = i; ShowTab(); } return Task.CompletedTask; },
            close: CloseTab,
            add: incognito => NewTab(incognito),
            closeAll: CloseAllTabs,
            startOnPrivate: startPrivate,
            restore: RestoreClosedTab,
            closedCount: () => _closedTabs.Count(x => !x.Incognito),
            clearData: ClearBrowserData,
            openSettings: async () => { try { await NavigationService.OpenSettings(); } catch { } });
        await Navigation.PushModalAsync(page, false);
    }

    async Task CloseTab(int index)
    {
        if (index < 0 || index >= _tabs.Count) return;
        var wasCurrent = index == _tab;
        if (wasCurrent) SaveTab();
        var removed = _tabs[index];
        var closedUrl = removed.Url;
        if (!removed.IsIncognito && !string.IsNullOrWhiteSpace(closedUrl) &&
            Uri.TryCreate(closedUrl, UriKind.Absolute, out var closedUri) &&
            (closedUri.Scheme == Uri.UriSchemeHttp || closedUri.Scheme == Uri.UriSchemeHttps))
        {
            _closedTabs.Add((closedUrl, false));
            if (_closedTabs.Count > 10) _closedTabs.RemoveAt(0);
        }
        if (index == _playbackTab)
        {
            if (BackgroundPlayer.IsActive) BackgroundPlayer.Stop();
            _ytId = null; _ytPlaying = false; _handoff = false;
            _playbackTab = 0;
        }
        else if (index < _playbackTab) _playbackTab--;
        _tabs.RemoveAt(index);
        ReleaseTab(removed);
        if (_tabs.Count == 0)
        {
            var fresh = new TabState { Placeholder = true };
            _tabs.Add(fresh);
            WebHost.Add(fresh.View);
            ConfigureTab(fresh);
        }
        if (index < _tab) _tab--;
        if (_tab >= _tabs.Count) _tab = _tabs.Count - 1;
        UpdateTabBtn();
        PersistSession();
        if (wasCurrent) ShowTab();
        if (removed.IsIncognito && !_tabs.Any(t => t.IsIncognito))
        {
            IncognitoProfile.WipeSoon();
            _closedTabs.RemoveAll(x => x.Incognito);
        }
        await Task.CompletedTask;
    }

    void ReleaseTab(TabState tab)
    {
        if (tab.PickToken != null) StopElementPicker(tab);
        if (tab.Sniffer != null)
        {
            tab.Sniffer.Found = null; tab.Sniffer.Navigated = null; tab.Sniffer.Finished = null; tab.Sniffer.Visited = null;
        }
        var native = tab.View.Handler?.PlatformView as Android.Webkit.WebView;
        WebHost.Remove(tab.View);
        try { native?.StopLoading(); native?.OnPause(); } catch { }
        try { tab.View.Handler?.DisconnectHandler(); } catch { }
        try { native?.Destroy(); } catch { }
        tab.Favicon = null;
    }

    async Task CloseAllTabs(bool incognito)
    {
        for (var i = _tabs.Count - 1; i >= 0; i--)
            if (_tabs[i].IsIncognito == incognito) await CloseTab(i);
    }

    public void ShowPlayingTab()
    {
        if (_playbackTab < 0 || _playbackTab >= _tabs.Count) return;
        _tab = _playbackTab;
        ShowTab();
    }

    public async Task OpenExternal(string url, bool preferNewTab)
    {
        var safeUrl = LinkExtractor.Normalize(url);
        if (safeUrl == null) return;
        MenuLayer.IsVisible = false;
        if ((preferNewTab || _tabs[_tab].IsPlaying) && _tabs.Count < MaxTabs) await NewTab();
        var targetTab = _tabs[_tab];

        for (var i = 0; i < 60 && targetTab.View.Handler?.PlatformView is not Android.Webkit.WebView; i++)
            await Task.Delay(50);
        if (!_tabs.Contains(targetTab)) return;
        _tab = _tabs.IndexOf(targetTab);
        Navigate(safeUrl);
        Url.Unfocus();
    }

    async Task FindInPage()
    {
        var native = Plat;
        if (native == null || Start.IsVisible) return;
        var query = await PremiumDialog.PromptAsync(this, "Find in page", "Search text on this page", "Find", "Cancel", "Enter text", 120);
        if (string.IsNullOrWhiteSpace(query)) { native.ClearMatches(); return; }
        try
        {
            native.FindAllAsync(query.Trim());
            native.FindNext(true);
        }
        catch { }
    }

    public void Navigate(string url)
    {
        HideAddressSuggestions();
        if (_tabs.Count > _tab) _tabs[_tab].Placeholder = false;
        url = PrivacyPolicy.UpgradeHttpUrl(url);
        Start.IsVisible = false;
        UpdateSecurityIndicator(url);
        UpdateBrowserNavigationUi();
        _found.Clear();
        _suppressSuggest = true;
        try { Url.Text = url; } finally { _suppressSuggest = false; }
        _tabs[_tab].Url = url;
        _tabs[_tab].HasLoaded = true;
        Web.Source = url;
        PersistSession();
    }

    void Submit(string? text)
    {
        var raw = (text ?? string.Empty).Trim();
        var target = UrlInput.Resolve(raw);
        if (target == null) return;

        if (!_tabs[_tab].IsIncognito && !UrlInput.TryNormalizeSite(raw, out _))
        {
            try { SearchHistory.Add(raw); } catch { }
        }
        Navigate(target);
        Url.Unfocus();
        HomeSearch.Unfocus();
        HomeSearch.Text = "";
    }

    void OnGo(object? s, EventArgs e)
    {
        HideAddressSuggestions();
        Submit(Url.Text);
    }

    void OnAddressFocused(object? s, FocusEventArgs e)
    {
        _addressBaseline = Url.Text ?? string.Empty;
        UpdateBarIcons();
        HideAddressSuggestions();
        Dispatcher.Dispatch(() =>
        {
            try
            {
                if (Url.IsFocused && !string.IsNullOrEmpty(Url.Text))
                {
                    Url.CursorPosition = 0;
                    Url.SelectionLength = Url.Text.Length;
                }
            }
            catch { }
            ScheduleAddressSuggestions();
        });
    }

    void OnAddressUnfocused(object? s, FocusEventArgs e)
    {
        _suggestSeq++;
        UpdateBarIcons();
        UpdateDownloadButton();

        // Close the custom suggestion panel as soon as the address field loses focus.
        // Do not leave clipboard actions visible after the user exits the address bar.
        if (!_addressSuggestionSelection) AddressSuggestions.IsVisible = false;
    }

    void OnAddressTextChanged(object? s, TextChangedEventArgs e)
    {
        if (_suppressSuggest || !Url.IsFocused) return;
        ScheduleAddressSuggestions();
    }

    void HideAddressSuggestions()
    {
        _suggestSeq++;
        AddressSuggestions.IsVisible = false;
    }

    void ScheduleAddressSuggestions()
    {
        var text = (Url.Text ?? string.Empty).Trim();
        if (_tabs[_tab].IsIncognito)
        {
            _ = ShowAddressSuggestionsAsync(text, new List<AddressSuggestion>());
            return;
        }
        var seq = ++_suggestSeq;

        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(60), async () =>
        {
            try
            {
                if (seq != _suggestSeq) return;
                var matches = text.Length == 0 || string.Equals(text, _addressBaseline.Trim(), StringComparison.Ordinal)
                    ? new List<AddressSuggestion>() : await AddressSuggester.QueryAsync(text);
                if (seq != _suggestSeq || !Url.IsFocused) return;
                await ShowAddressSuggestionsAsync(text, matches);
            }
            catch { }
        });
    }

    void EnsureSuggestionRows()
    {
        if (_suggestRows.Count > 0) return;
        for (var i = 0; i < 8; i++)
        {
            var row = new AddressSuggestionRow(OpenSuggestion);
            _suggestRows.Add(row);
            AddressSuggestionRows.Children.Add(row);
        }
    }

    async void PasteIntoAddressBar()
    {
        string? clip = null;
        try { clip = await Clipboard.Default.GetTextAsync(); } catch { }
        if (string.IsNullOrWhiteSpace(clip)) { AppToast.Show("Nothing copied yet", ToastKind.Info); return; }
        HideAddressSuggestions();
        Url.Text = clip.Trim();
        Url.Focus();
        try { Url.CursorPosition = Url.Text.Length; Url.SelectionLength = 0; } catch { }
    }

    async Task ShowAddressSuggestionsAsync(string text, List<AddressSuggestion> matches)
    {
        EnsureSuggestionRows();
        var tokens = AddressSuggester.Tokens(text);
        var next = 0;
        if (!string.IsNullOrWhiteSpace(text))
        {
            var top = UrlInput.TryNormalizeSite(text, out var site)
                ? new AddressSuggestion(site, "Go to " + text, site, SuggestionKind.Go)
                : new AddressSuggestion(UrlInput.SearchUrl(text), "Search for “" + text + "”",
                    Preferences.Get("browser_search_engine", "Google"), SuggestionKind.Search);
            _suggestRows[next++].Bind(top, tokens);
            foreach (var match in matches)
            {
                if (next >= _suggestRows.Count - 4) break;
                _suggestRows[next++].Bind(match, tokens);
            }
        }
        string? clip = null;
        try { clip = await Clipboard.Default.GetTextAsync(); } catch { }
        if (!Url.IsFocused) return;
        if (!string.IsNullOrWhiteSpace(clip) && next < _suggestRows.Count)
            _suggestRows[next++].Bind(new AddressSuggestion("action:paste", "Paste from clipboard", "Use copied text or link", SuggestionKind.Paste), Array.Empty<string>());
        var current = Plat?.Url;
        if (!string.IsNullOrWhiteSpace(current) && Uri.TryCreate(current, UriKind.Absolute, out var uri) && (uri.Scheme == "http" || uri.Scheme == "https"))
        {
            if (next < _suggestRows.Count) _suggestRows[next++].Bind(new AddressSuggestion("action:copy", "Copy current link", uri.Host, SuggestionKind.CopyLink), Array.Empty<string>());
            if (next < _suggestRows.Count) _suggestRows[next++].Bind(new AddressSuggestion("action:share", "Share current link", uri.Host, SuggestionKind.ShareLink), Array.Empty<string>());
        }
        var visibleCount = next;
        for (; next < _suggestRows.Count; next++) _suggestRows[next].IsVisible = false;
        AddressSuggestions.IsVisible = visibleCount > 0;
    }

    void OpenSuggestion(string target)
    {
        if (target.StartsWith("action:", StringComparison.Ordinal))
        {
            var page = Plat?.Url ?? "";
            if (target == "action:paste") { PasteIntoAddressBar(); return; }
            HideAddressSuggestions();
            Url.Unfocus();
            if (target == "action:copy") _ = CopyText(page, "Link copied");
            else if (target == "action:share") _ = ShareLink(page, null);
            return;
        }
        _addressSuggestionSelection = true;
        HideAddressSuggestions();
        Url.Unfocus();
        Navigate(target);
        _addressSuggestionSelection = false;
    }

    bool _quickEdit;

    void OnQuickEdit(object? s, EventArgs e)
    {
        _quickEdit = !_quickEdit;
        QuickEditBtn.Text = _quickEdit ? "Done" : "Edit";
        BuildQuickAccess();
    }

    async void OnCustomizeStartScreen(object? sender, EventArgs e)
    {
        var page = new ContentPage { BackgroundColor = Colors.Transparent };
        var close = new IconButton("close", 20, 42);
        close.Clicked += async (_, _) => await page.Navigation.PopModalAsync(false);
        var heading = new Label { Text = "Customize start page", FontSize = 20, FontAttributes = FontAttributes.Bold, TextColor = SurfPlayDesign.Text };
        var hint = new Label { Text = "Choose what appears and how your shortcuts look.", FontSize = 12, TextColor = SurfPlayDesign.Muted };
        var head = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }, ColumnSpacing = 8 };
        head.Add(new VerticalStackLayout { Spacing = 3, Children = { heading, hint } }, 0, 0);
        head.Add(close, 1, 0);
        var cards = new Grid { ColumnSpacing = 10, RowSpacing = 10, ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) } };
        void AddCard(string icon, string title, string subtitle, Func<Task> action, bool span = false)
        {
            var content = new VerticalStackLayout { Spacing = 7, Padding = new Thickness(13, 12), MinimumHeightRequest = 106 };
            content.Add(Icons.Tile(icon, 42, 21));
            content.Add(new Label { Text = title, FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = SurfPlayDesign.Text, MaxLines = 1 });
            content.Add(new Label { Text = subtitle, FontSize = 10, TextColor = SurfPlayDesign.Muted, MaxLines = 2 });
            var card = new Border { StrokeThickness = 1, Stroke = Tokens.Get(SurfPlayDesign.Dark ? "BorderDark" : "BorderLight"), BackgroundColor = Tokens.Get(SurfPlayDesign.Dark ? "SurfaceDark" : "SurfaceLight"), StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 18 }, Content = content };
            var tap = new TapGestureRecognizer();
            tap.Tapped += async (_, _) => { await page.Navigation.PopModalAsync(false); await action(); };
            card.GestureRecognizers.Add(tap);
            var index = cards.Children.Count; var row = index / 2; var col = index % 2;
            while (cards.RowDefinitions.Count <= row) cards.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            cards.Add(card, span ? 0 : col, row);
            if (span) Grid.SetColumnSpan(card, 2);
        }
        AddCard("image", "Wallpaper", "Choose a background image or colour", () => BrowserBackground.ChooseAsync(this));
        AddCard("star", "Quick access", "Add, remove and reorder shortcuts", async () => { _quickEdit = true; QuickEditBtn.Text = "Done"; BuildQuickAccess(); await Task.CompletedTask; });
        AddCard("tv", "Browser tools", Preferences.Get("start_show_browser_tools", true) ? "Visible · tap to hide" : "Hidden · tap to show", async () => { Preferences.Set("start_show_browser_tools", !Preferences.Get("start_show_browser_tools", true)); ApplyStartPagePreferences(); await Task.CompletedTask; });
        AddCard("shield-check", "Privacy card", Preferences.Get("start_show_privacy_card", true) ? "Visible · tap to hide" : "Hidden · tap to show", async () => { Preferences.Set("start_show_privacy_card", !Preferences.Get("start_show_privacy_card", true)); ApplyStartPagePreferences(); await Task.CompletedTask; });
        AddCard("bookmark", "Quick access section", Preferences.Get("start_show_quick_access", true) ? "Visible · tap to hide" : "Hidden · tap to show", async () => { Preferences.Set("start_show_quick_access", !Preferences.Get("start_show_quick_access", true)); ApplyStartPagePreferences(); await Task.CompletedTask; });
        AddCard("sliders", "Shortcut layout", "Columns and spacing", ChooseQuickAccessLayoutAsync);
        AddCard("theme", "More appearance", "Open full appearance settings", NavigationService.OpenSettings, true);
        var body = new VerticalStackLayout { Spacing = 12, Padding = new Thickness(18, 16, 18, 24), Children = { head, cards } };
        var scroll = new ScrollView { Content = body };
        page.Content = new Border { Margin = new Thickness(8, 8, 8, 8), Padding = 0, StrokeThickness = 1, Stroke = Tokens.Get(SurfPlayDesign.Dark ? "BorderDark" : "BorderLight"), StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 26 }, BackgroundColor = Tokens.Get(SurfPlayDesign.Dark ? "SurfaceDark" : "SurfaceLight"), VerticalOptions = LayoutOptions.End, Content = scroll };
        await Navigation.PushModalAsync(page, false);
    }

    async Task ChooseQuickAccessLayoutAsync()
    {
        var choice = await PremiumDialog.ChooseAsync(this, "Quick access layout",
            "Adjust how your website shortcuts fit the start screen.",
            new[] { "3 columns", "4 columns", "Compact spacing", "Comfortable spacing", "Cancel" }, 4);
        if (choice == 0) Preferences.Set("start_quick_columns", 3);
        else if (choice == 1) Preferences.Set("start_quick_columns", 4);
        else if (choice == 2) Preferences.Set("start_quick_compact", true);
        else if (choice == 3) Preferences.Set("start_quick_compact", false);
        else return;
        BuildQuickAccess();
        AppToast.Show("Quick access layout updated.", ToastKind.Success);
    }

    void BuildQuickAccess()
    {
        _tilesKey = _pal.Key;
        var items = QuickAccess.Load();
        var columns = Math.Clamp(Preferences.Get("start_quick_columns", 4), 3, 4);
        var compact = Preferences.Get("start_quick_compact", false);
        StartLinks.Children.Clear();
        StartLinks.RowDefinitions.Clear();
        StartLinks.ColumnDefinitions.Clear();
        for (var c = 0; c < columns; c++) StartLinks.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        StartLinks.ColumnSpacing = compact ? 2 : 8;
        StartLinks.RowSpacing = compact ? 5 : 12;
        QuickEmpty.IsVisible = items.Count == 0;
        for (var i = 0; i < items.Count; i++)
        {
            if (i % columns == 0) StartLinks.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            StartLinks.Add(QuickTile(items[i], compact), i % columns, i / columns);
        }
        if (items.Count < QuickAccess.Max)
        {
            StartLinks.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var add = AddShortcutTile();
            StartLinks.Add(add, 0, StartLinks.RowDefinitions.Count - 1);
            Grid.SetColumnSpan(add, columns);
        }
    }

    View QuickTile(FeedItem item, bool compact)
    {
        var badgeSize = compact ? 50 : 58;
        var iconSize = compact ? 29 : 34;
        var letter = string.IsNullOrWhiteSpace(item.Title) ? "?" : item.Title.Trim()[..1].ToUpperInvariant();
        var glyph = new Label { Text = _quickEdit ? "✎" : letter, TextColor = Colors.White, FontSize = compact ? 20 : 23, FontAttributes = FontAttributes.Bold, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        var icon = new Image { WidthRequest = iconSize, HeightRequest = iconSize, Aspect = Aspect.AspectFit, IsVisible = false, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        var badge = new Border
        {
            WidthRequest = badgeSize, HeightRequest = badgeSize, StrokeThickness = 0, HorizontalOptions = LayoutOptions.Center,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.Ellipse(),
            BackgroundColor = _quickEdit ? Tokens.Get("AccentSoft") : Tokens.Get("Accent"),
            Content = new Grid { Children = { glyph, icon } }
        };
        if (!_quickEdit)
            Favicons.Load(item.Id, src =>
            {
                icon.Source = src; icon.IsVisible = true; glyph.IsVisible = false;

                badge.BackgroundColor = Colors.White; badge.Stroke = Color.FromArgb("#26000000"); badge.StrokeThickness = 1;
            });
        var name = new Label { Text = item.Title, FontSize = 11, HorizontalTextAlignment = TextAlignment.Center, HorizontalOptions = LayoutOptions.Fill, LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 2 };
        Tint(name, Label.TextColorProperty, "#30394D", "#F3EFF8", _pal.Themed ? null : _pal.Primary);
        var stack = new VerticalStackLayout { Spacing = compact ? 2 : 4, VerticalOptions = LayoutOptions.Start, Padding = new Thickness(0, 2), Children = { badge, name } };
        SemanticProperties.SetDescription(stack, item.Title);
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) => { if (_quickEdit) await EditShortcut(item); else Navigate(item.Id); };
        stack.GestureRecognizers.Add(tap);
        var cell = new Grid { VerticalOptions = LayoutOptions.Start };
        cell.Add(stack);
        if (_quickEdit)
        {
            var controls = new VerticalStackLayout
            {
                Spacing = 2,
                HorizontalOptions = LayoutOptions.End,
                VerticalOptions = LayoutOptions.Center,
                Margin = new Thickness(0, 0, 0, compact ? 12 : 18)
            };
            var list = QuickAccess.Load();
            var index = list.FindIndex(x => x.Id == item.Id);
            var up = new Button
            {
                Text = "↑", FontSize = 12, Padding = 0, WidthRequest = 25, HeightRequest = 23,
                CornerRadius = 8, BackgroundColor = Tokens.Get("SurfaceLight"),
                TextColor = Tokens.Get("TextLight"), IsEnabled = index > 0
            };
            up.Clicked += (_, _) => MoveShortcut(item.Id, -1);
            var down = new Button
            {
                Text = "↓", FontSize = 12, Padding = 0, WidthRequest = 25, HeightRequest = 23,
                CornerRadius = 8, BackgroundColor = Tokens.Get("SurfaceLight"),
                TextColor = Tokens.Get("TextLight"), IsEnabled = index >= 0 && index < list.Count - 1
            };
            down.Clicked += (_, _) => MoveShortcut(item.Id, 1);
            controls.Children.Add(up);
            controls.Children.Add(down);
            cell.Add(controls);

            var remove = new IconButton("close", 12, 24, Colors.White, background: Color.FromArgb("#E5484D"))
            {
                HorizontalOptions = LayoutOptions.End,
                VerticalOptions = LayoutOptions.Start
            };
            remove.Clicked += (_, _) =>
            {
                var current = QuickAccess.Load();
                current.RemoveAll(x => x.Id == item.Id);
                QuickAccess.Save(current);
                BuildQuickAccess();
            };
            cell.Add(remove);
        }
        return cell;
    }

    void MoveShortcut(string id, int offset)
    {
        var items = QuickAccess.Load();
        var index = items.FindIndex(x => x.Id == id);
        var target = index + offset;
        if (index < 0 || target < 0 || target >= items.Count) return;
        (items[index], items[target]) = (items[target], items[index]);
        QuickAccess.Save(items);
        BuildQuickAccess();
    }

    View AddShortcutTile()
    {
        var add = new Button { Text = "＋  Add shortcut", CornerRadius = 15, HeightRequest = 46, WidthRequest = 190, HorizontalOptions = LayoutOptions.Center, FontSize = 14, FontAttributes = FontAttributes.Bold, BackgroundColor = Colors.Transparent, BorderWidth = 1 };
        var forced = _pal.Themed ? (Color?)null : _pal.Accent;
        Tint(add, Button.TextColorProperty, "#596FE0", "#B2B9FF", forced);
        Tint(add, Button.BorderColorProperty, "#C9D2F5", "#4A4D78", forced);
        add.Clicked += async (_, _) => await EditShortcut(null);
        return add;
    }

    async Task EditShortcut(FeedItem? existing)
    {
        var name = await PremiumDialog.PromptAsync(this, existing == null ? "Add shortcut" : "Edit shortcut", "Name", "Next", "Cancel", "e.g. My site", 24, initialValue: existing?.Title ?? "");
        if (name == null) return;
        var address = await PremiumDialog.PromptAsync(this, existing == null ? "Add shortcut" : "Edit shortcut", "Website address", "Save", "Cancel", "example.com", 2048, Keyboard.Url, existing?.Id ?? "");
        if (address == null) return;
        if (!UrlInput.TryNormalizeSite(address, out var url)) { AppToast.Show("That is not a valid website address.", ToastKind.Error); return; }
        var title = string.IsNullOrWhiteSpace(name) ? (Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host.Replace("www.", "") : url) : name.Trim();
        var list = QuickAccess.Load();
        var index = existing == null ? -1 : list.FindIndex(x => x.Id == existing.Id);
        if (existing != null) list.RemoveAll(x => x.Id == existing.Id);
        else if (list.Any(x => string.Equals(x.Id, url, StringComparison.OrdinalIgnoreCase))) { AppToast.Show("That shortcut already exists.", ToastKind.Info); return; }
        var entry = new FeedItem(url, title, "", "", default);
        if (index >= 0) list.Insert(Math.Min(index, list.Count), entry); else list.Add(entry);
        QuickAccess.Save(list);
        BuildQuickAccess();
    }

    public bool HasWebPlayback => _playbackTab >= 0 && _playbackTab < _tabs.Count && (_tabs[_playbackTab].VideoId != null || _tabs[_playbackTab].ExternalMediaUrl != null);

    public void WebSetPlaying(bool play)
    {
        if (!HasWebPlayback || _tabs[_playbackTab].View.Handler?.PlatformView is not Android.Webkit.WebView wv) return;
        wv.EvaluateJavascript("(function(){document.querySelectorAll('video').forEach(function(v){try{" + (play ? "var p=v.play();if(p&&p.catch)p.catch(function(){})" : "v.pause()") + "}catch(e){}})})()", null);
        _tabs[_playbackTab].IsPlaying = play;
    }

    public void WebStep(bool next)
    {
        if (!HasWebPlayback || _tabs[_playbackTab].View.Handler?.PlatformView is not Android.Webkit.WebView wv) return;
        wv.EvaluateJavascript(next
            ? "(function(){var b=document.querySelector('.ytp-next-button,a.ytp-next-button,button[aria-label*=Next]');if(b){b.click();return 1}var v=document.querySelector('video');if(v&&isFinite(v.duration))v.currentTime=v.duration;return 0})()"
            : "(function(){var b=document.querySelector('.ytp-prev-button,button[aria-label*=Previous]');if(b){b.click();return 1}var v=document.querySelector('video');if(v)v.currentTime=0;return 0})()", null);
    }

    int _scrollAccum;
    int _chromeVersion;

    void OnPageScrolled(Android.Webkit.WebView source, int y, int oldY)
    {
        if (!ReferenceEquals(source, Plat) || Url.IsFocused || _inPip || Start.IsVisible) return;
        if (y < 48) { _scrollAccum = 0; ApplyChrome(true, true); return; }
        var dy = y - oldY;
        if (dy == 0) return;
        if (Math.Sign(dy) != Math.Sign(_scrollAccum)) _scrollAccum = 0;
        _scrollAccum += dy;
        if (_scrollAccum > 70) { _scrollAccum = 0; ApplyChrome(false, false); }
        else if (_scrollAccum < -70) { _scrollAccum = 0; ApplyChrome(TopBar.IsVisible, true); }
    }

    async void ApplyChrome(bool top, bool bottom)
    {
        if (TopBar.IsVisible == top && BottomChrome.IsVisible == bottom) return;
        var version = ++_chromeVersion;
        if ((TopBar.IsVisible && !top) || (BottomChrome.IsVisible && !bottom))
        {
            await Task.WhenAll(TopBar.IsVisible && !top ? TopBar.FadeTo(0, 90) : Task.CompletedTask, BottomChrome.IsVisible && !bottom ? BottomChrome.FadeTo(0, 90) : Task.CompletedTask);
            if (version != _chromeVersion) return;
        }
        TopBar.IsVisible = top; BottomChrome.IsVisible = bottom;
        TopBar.Opacity = 1; BottomChrome.Opacity = 1;
    }

    string? _ytId;
    double _ytPos;
    bool _ytPlaying, _handoff;
    int _lifecycleEpoch;
    string _ytTitle = "";
    IDispatcherTimer? _ytTimer;

    bool _switching;

    async Task SwitchToOwn() => await OpenNativePlayer();

    async Task OpenNativePlayer()
    {
        if (_switching || _ytId == null) return;
        _switching = true;
        if (_playbackTab >= 0 && _playbackTab < _tabs.Count &&
            _tabs[_playbackTab].View.Handler?.PlatformView is Android.Webkit.WebView playbackWebView)
            playbackWebView.EvaluateJavascript("document.querySelectorAll('video').forEach(function(v){v.pause()})", null);
        var title = _ytTitle.Replace(" - YouTube", "");
        var id = _ytId;
        await YtPlayerPage.Open(new List<Hit> { new Hit(id, string.IsNullOrWhiteSpace(title) ? "YouTube" : title, "", $"https://i.ytimg.com/vi/{id}/mqdefault.jpg", "") }, 0, (long)_ytPos);
    }

    protected override void OnAppearing() { base.OnAppearing(); _switching = false; ApplyGradient(); ApplyStartPagePreferences(); if (Start.IsVisible) RefreshArticles(); }

    protected override void OnDisappearing()
    {
        SaveTab();
        PersistSession();
        base.OnDisappearing();
    }

    void Poll()
    {
        if (!PlaybackService.AppVisible) return;
        for (var index = 0; index < _tabs.Count; index++)
        {
            var tab = _tabs[index];
            if (index != _tab && index != _playbackTab && !tab.IsPlaying) continue;
            if (string.IsNullOrWhiteSpace(tab.Url) || tab.View.Handler?.PlatformView is not Android.Webkit.WebView wv) continue;
            var tabIndex = index;
            wv.EvaluateJavascript("(function(){var v=document.querySelector('video');var ad=document.querySelector('.html5-video-player.ad-showing')?1:0;var loop=false;try{var p=document.getElementById('movie_player');var u=new URL(location.href);var hasList=u.searchParams.has('list');var checked=Array.from(document.querySelectorAll('.ytp-menuitem[aria-checked=\"true\"],ytm-menu-service-item-renderer[aria-checked=\"true\"],[role=menuitemcheckbox][aria-checked=\"true\"]')).some(function(e){return /loop video|^loop$/i.test((e.innerText||e.getAttribute('aria-label')||'').trim())});var apiLoop=!!(p&&typeof p.getLoop==='function'&&p.getLoop());var pl=p&&typeof p.getPlaylist==='function'?p.getPlaylist():null;loop=!!(v&&v.loop)||checked||(apiLoop&&!hasList&&(!pl||pl.length<=1));}catch(e){}return v?(Math.floor(v.currentTime*1000)+','+(v.paused?0:1)+','+ad+','+encodeURIComponent(location.href)+','+encodeURIComponent(v.currentSrc||v.src||'')+','+(v.ended?1:0)+','+(loop?1:0)):( '0,1,0,'+encodeURIComponent(location.href)+',,0,0');})()", new JsCb(raw =>
            {
                if (string.IsNullOrEmpty(raw) || tabIndex >= _tabs.Count || _tabs[tabIndex] != tab) return;
                var parts = raw.Split(',');
                if (parts.Length < 4 || !long.TryParse(parts[0], out var ms)) return;
                string pageUrl; try { pageUrl = Uri.UnescapeDataString(parts[3]); } catch { pageUrl = tab.Url; }
                if (Uri.TryCreate(pageUrl, UriKind.Absolute, out var pageUri) && (pageUri.Host.EndsWith("youtube.com", StringComparison.OrdinalIgnoreCase) || pageUri.Host == "youtu.be"))
                {
                    var foundId = YoutubeExplode.Videos.VideoId.TryParse(pageUrl)?.Value;
                    if (foundId != tab.VideoId)
                    {
                        tab.VideoId = foundId;
                        tab.AdSwitchedFor = null;
                        tab.IsPlaying = false;
                        tab.IsLooping = false;
                        tab.AutoPlayAppliedFor = null;
                        tab.AutoPlayAppliedValue = null;
                        if (foundId != null) { Yt.Prefetch(foundId); _ = PlaybackService.Ensure(); }
                        else if (_playbackTab == tabIndex) { _ytId = null; _ytPlaying = false; }
                    }
                    tab.Url = pageUrl;
                }
                var ad = parts[2] == "1";
                var adStarted = ad && !tab.LastAd;
                tab.LastAd = ad;
                var loop = parts.Length > 6 && parts[6] == "1";
                tab.IsLooping = loop;
                string sourceUrl = ""; try { if (parts.Length > 4) sourceUrl = Uri.UnescapeDataString(parts[4]); } catch { }
                tab.ExternalMediaUrl = tab.VideoId == null && IsDirectVideoUrl(sourceUrl) ? sourceUrl : null;
                if (_tabs[_tab] == tab && tab.ExternalMediaUrl is string detectedMedia && !_found.Contains(detectedMedia))
                {
                    _found.Insert(0, detectedMedia);
                    UpdateDownloadButton();
                }
                var playing = parts[1] == "1" && (tab.VideoId != null || tab.ExternalMediaUrl != null);

                if (playing && tab.VideoId != null && tab.View.Handler?.PlatformView is Android.Webkit.WebView qw &&
                    (tab.QualityAppliedFor != tab.VideoId || ++tab.QualityTick % 15 == 0))
                {
                    tab.QualityAppliedFor = tab.VideoId;
                    ApplyYouTubeQuality(qw);
                }
                var ended = parts.Length > 5 && parts[5] == "1";
                if (ended && !loop && !ad && AutoPlay.Enabled && tab.VideoId is string endedId) tab.EndedPolls++; else tab.EndedPolls = 0;
                if (tab.EndedPolls >= 3 && tab.VideoId is string finishedId && tab.EndedHandledFor != finishedId)
                {
                    tab.EndedHandledFor = finishedId;
                    var listId = ListId(pageUrl);
                    _ = Task.Run(async () =>
                    {
                        var next = await YtNext.ResolveAsync(finishedId, listId, null);
                        if (string.IsNullOrEmpty(next) || next == finishedId) return;
                        MainThread.BeginInvokeOnMainThread(() =>
                        {
                            if (tabIndex >= _tabs.Count || _tabs[tabIndex] != tab || tab.VideoId != finishedId) return;
                            var url = "https://m.youtube.com/watch?v=" + next + (string.IsNullOrEmpty(listId) ? "" : "&list=" + listId);
                            if (tab.View.Handler?.PlatformView is Android.Webkit.WebView w2) w2.LoadUrl(url);
                        });
                    });
                }
                if (tab.VideoId is string loopVideoId && (tabIndex == _playbackTab || playing))
                    BackgroundPlayer.SetRepeatOne(loopVideoId, loop);
                if (!ad) tab.PositionMs = ms;
                if (playing && !tab.IsPlaying)
                {
                    foreach (var other in _tabs)
                    {
                        if (other == tab) continue;
                        if (other.View.Handler?.PlatformView is Android.Webkit.WebView otherWeb)
                            otherWeb.EvaluateJavascript("document.querySelectorAll('video').forEach(function(v){v.pause()})", null);
                        other.IsPlaying = false;
                    }
                    _playbackTab = tabIndex;
                    _ytId = tab.VideoId;
                    _ytTitle = tab.VideoId != null ? tab.VideoTitle : tab.Title;
                    _ytPos = tab.PositionMs;
                    _handoff = false;
                }
                tab.IsPlaying = playing;

                if (tab.VideoId is string activeVideoId &&
                    (tab.AutoPlayAppliedFor != activeVideoId || tab.AutoPlayAppliedValue != AutoPlay.Enabled))
                    ApplyYouTubeAutoplay(tab, AutoPlay.Enabled, force: false);
                if (_playbackTab == tabIndex)
                {
                    _ytId = tab.VideoId;
                    _ytPos = tab.PositionMs;
                    _ytPlaying = playing;
                    BackgroundPlayer.PlaylistId = ListId(pageUrl);
                    if (tab.VideoId != null || tab.ExternalMediaUrl != null) BackgroundPlayer.SyncForeground(playing, ms);
                    if (tab.VideoId is string hv && playing && ++_pollTick % 4 == 0)
                        wv.EvaluateJavascript("(function(){try{var cur=new URL(location.href).searchParams.get('v');var ids=[];[].slice.call(document.querySelectorAll('ytm-playlist-panel-renderer a[href*=watch]')).forEach(function(x){var q=(x.href||'').match(/[?&]v=([A-Za-z0-9_-]{11})/);if(q&&ids.indexOf(q[1])<0)ids.push(q[1])});var ci=ids.indexOf(cur);if(ci>=0&&ci<ids.length-1)return ids[ci+1];var a=document.querySelector('ytm-autonav-endscreen a[href*=\"watch?v=\"],ytm-compact-autoplay-renderer a[href*=\"watch?v=\"],ytm-autoplay-renderer a[href*=\"watch?v=\"],a.ytp-next-button[href*=\"watch?v=\"]');if(!a)return '';var m=(a.href||'').match(/[?&]v=([A-Za-z0-9_-]{11})/);return m?m[1]:'';}catch(e){return '';}})()", new JsCb(nx =>
                        {
                            if (nx is { Length: 11 } && nx != hv) BackgroundPlayer.SetNextHint(hv, nx);
                        }));

                    if (adStarted && Preferences.Get("adswitch", false) && PlaybackState.Current == PlayState.Stopped &&
                        tab.VideoId != null && tab.AdSwitchedFor != tab.VideoId)
                    {
                        tab.AdSwitchedFor = tab.VideoId;
                        _ = SwitchToOwn();
                    }
                    if (playing && tab.VideoId is string playingId &&
                        !BackgroundPlayer.IsPrepared(playingId) && BackgroundPlayer.PreparingId != playingId)
                        _ = BackgroundPlayer.PrepareAsync(playingId, tab.VideoTitle, ms);
                    if (playing && tab.ExternalMediaUrl is string externalUrl)
                    {
                        if (PlaybackService.Player == null) _ = PlaybackService.Ensure();
                        _ = BackgroundPlayer.PrepareExternalAsync(externalUrl,
                            string.IsNullOrWhiteSpace(tab.Title) ? "Browser video" : tab.Title, ms);
                    }
                }
            }));
        }
    }

    public async void OnAppStopped()
    {
        try { SaveTab(); } catch { }
        // PiP transition callbacks can arrive after the MAUI Stopped event.
        // Query Android's actual window state to avoid handing off/pausing the PiP video.
        if (_pipReady || _inPip || Platform.CurrentActivity?.IsInPictureInPictureMode == true ||
            _handoff || _playbackTab < 0 || _playbackTab >= _tabs.Count) return;
        var tab = _tabs[_playbackTab];
        if (!tab.IsPlaying) return;

        var currentMediaId = PlaybackService.Player?.CurrentMediaItem?.MediaId ?? "";

        if (currentMediaId.StartsWith("yt:", StringComparison.Ordinal)) return;

        BackgroundPlayer.EndProxy();
        _handoff = true;
        var liveUrl = (tab.View.Handler?.PlatformView as Android.Webkit.WebView)?.Url;
        BackgroundPlayer.PlaylistId = ListId(liveUrl ?? "") ?? ListId(tab.Url);
        var handoffEpoch = _lifecycleEpoch;
        var position = Math.Max(0, tab.PositionMs);
        _ytPos = position;
        bool started = false;

        if (tab.VideoId is string youtubeId)
        {
            _ytId = youtubeId;
            BackgroundPlayer.SetRepeatOne(youtubeId, tab.IsLooping);
            started = BackgroundPlayer.StartPrepared(youtubeId, position);

            if (!started)
                started = await BackgroundPlayer.Start(youtubeId,
                    string.IsNullOrWhiteSpace(tab.VideoTitle) ? "YouTube" : tab.VideoTitle, position);
        }
        else if (tab.ExternalMediaUrl is string mediaUrl)
        {
            started = BackgroundPlayer.StartPreparedExternal(mediaUrl, position);
            if (!started)
                started = await BackgroundPlayer.StartExternal(mediaUrl,
                    string.IsNullOrWhiteSpace(tab.Title) ? "Browser video" : tab.Title, position);
        }

        if (handoffEpoch != _lifecycleEpoch)
        {
            BackgroundPlayer.PauseForForeground();
            _handoff = false;
            return;
        }

        if (started)
        {
            if (tab.View.Handler?.PlatformView is Android.Webkit.WebView wv)
                wv.EvaluateJavascript("(function(){var v=document.querySelector('video');if(v)v.pause();})()", null);
        }
        else
        {
            _handoff = false;
            AppToast.Show("This site video could not be transferred to the background player. Some sites use DRM, Blob URLs or protected streams.", ToastKind.Warning);
        }
    }

    public void OnAppResumed()
    {
        _lifecycleEpoch++;
        if (!_handoff) return;
        _handoff = false;
        var bgId = BackgroundPlayer.CurrentVideoId;
        var position = BackgroundPlayer.PauseForForeground();
        if (position < 0) position = (long)_ytPos;
        if (bgId != null && _playbackTab < _tabs.Count && _tabs[_playbackTab].VideoId is string cur && cur != bgId)
        {
            FollowBackground(bgId, position);
            return;
        }
        if (position >= 0) ResumeBrowserVideo(position);
    }

    static string YtQualityLabel(int h) => h switch { <= 144 => "tiny", <= 240 => "small", <= 360 => "medium", <= 480 => "large", <= 720 => "hd720", <= 1080 => "hd1080", <= 1440 => "hd1440", _ => "hd2160" };

    static void ApplyYouTubeQuality(Android.Webkit.WebView w)
    {
        try
        {
            var hi = YtQualityLabel(QualityPolicy.PreferredHeight());
            var lo = NetworkManager.IsWifi && QualityPolicy.WifiAuto ? "tiny" : hi;
            w.EvaluateJavascript("(function(){try{var p=document.getElementById('movie_player')||document.querySelector('.html5-video-player');" +
                $"if(p&&p.setPlaybackQualityRange){{p.setPlaybackQualityRange('{lo}','{hi}');return 1}}}}catch(e){{}}return 0}})()", null);
        }
        catch { }
    }

    static string? ListId(string url)
    {
        var m = Regex.Match(url ?? "", @"[?&]list=([A-Za-z0-9_-]+)");
        return m.Success ? m.Groups[1].Value : null;
    }

    void FollowBackground(string id, long positionMs)
    {
        var tab = _tabs[_playbackTab];
        var list = BackgroundPlayer.PlaylistId;
        var url = $"https://m.youtube.com/watch?v={id}&t={Math.Max(0, positionMs / 1000)}s" + (string.IsNullOrEmpty(list) ? "" : "&list=" + list);
        tab.Url = url; tab.HasLoaded = true; tab.VideoId = id; tab.IsPlaying = false; tab.PlayAfterLoad = true;
        tab.VideoTitle = BackgroundPlayer.TitleOf(id);
        tab.View.Source = url;
        if (_tabs[_tab] == tab) { Start.IsVisible = false; Url.Text = url; }
    }

    void ResumeBrowserVideo(long position)
    {
        if (_playbackTab < 0 || _playbackTab >= _tabs.Count) return;
        if (_tabs[_playbackTab].View.Handler?.PlatformView is not Android.Webkit.WebView wv) return;
        _ytPos = position;
        _tabs[_playbackTab].PositionMs = position;
        var seconds = (position / 1000.0).ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
        wv.EvaluateJavascript("(function(){var v=document.querySelector('video');if(!v)return;v.currentTime=" + seconds + ";var p=v.play();if(p&&p.catch)p.catch(function(){});})()", null);
    }

    void CheckYt(string u)
    {
        _scrollAccum = 0;
        ApplyChrome(true, true);
        string? id = null;
        if (Uri.TryCreate(u, UriKind.Absolute, out var uri) && (uri.Host.EndsWith("youtube.com") || uri.Host == "youtu.be"))
            id = YoutubeExplode.Videos.VideoId.TryParse(u)?.Value;
        var tab = _tabs[_tab];
        tab.Url = u;
        var was = tab.VideoId;
        tab.VideoId = id;
        if (id != null && id != was) { tab.IsPlaying = false; tab.VideoTitle = string.IsNullOrWhiteSpace(tab.Title) ? "YouTube" : tab.Title.Replace(" - YouTube", ""); Yt.Prefetch(id); }
        if (id != null && _playbackTab == _tab) _ytId = id;
        if (was != null && id != was && BackgroundPlayer.IsActive)
        {
            BackgroundPlayer.Stop();
            _handoff = false;
        }
        UpdateDownloadButton();
        if (_ytTimer == null) { _ytTimer = Dispatcher.CreateTimer(); _ytTimer.Interval = TimeSpan.FromSeconds(1); _ytTimer.Tick += (_, _) => Poll(); _ytTimer.Start(); }
        if (id != null && (was == null || id != was)) _ = PlaybackService.Ensure();
        else if (id == null && was != null)
        {
            tab.IsPlaying = false;
            if (_playbackTab == _tab) { _ytId = null; _ytPlaying = false; PlaybackService.BrowserMode = false; }
        }
    }

    async void OnDl(object? s, EventArgs e) => await DlPick();

    bool _dlBusy;
    string _prefetchedFor = "";
    sealed record DlOffer(string Page, List<FacebookMedia.Item> Items, List<MediaProbe.Info> Infos, DateTime At, string Diag);
    DlOffer? _offer;

    void SetDlBusy(bool busy)
    {
        _dlBusy = busy;
        MainThread.BeginInvokeOnMainThread(() =>
        {
            DlSpinner.Color = ThemePalette.Accent;
            DlSpinner.IsVisible = busy;
            DlSpinner.IsRunning = busy;
            DlBtn.Opacity = busy ? 0.25 : 1;
            DlBtn.InputTransparent = busy;
        });
    }

    const string SilentUnmuteJs = """
    (function(){try{window.__spVol=[];var b=document.querySelector('[aria-label*="nmute" i]');var vs=[].slice.call(document.querySelectorAll('video'));
    if(b&&vs.some(function(v){return v.muted}))b.click();
    vs.forEach(function(v){try{window.__spVol.push([v,v.muted,v.volume]);v.muted=false;v.volume=0;var p=v.play();if(p&&p.catch)p.catch(function(){});}catch(e){}});}catch(e){}return 'ok'})();
    """;
    const string RestoreVolumeJs = """
    (function(){try{(window.__spVol||[]).forEach(function(a){try{a[0].muted=a[1];a[0].volume=a[2]}catch(e){}});window.__spVol=[]}catch(e){}})();
    """;

    const string GenericScanJs = """
    (function(){try{var out=[],seen={};
    function add(u){try{u=String(u).replace(/\\u0026/g,'&').replace(/\\\//g,'/').replace(/&amp;/g,'&');
    if(!/^https?:\/\//i.test(u)||u.length>2000||seen[u])return;
    if(/\.(jpg|jpeg|png|webp|gif|avif|svg|css|js|vtt|srt|json)(\?|$)/i.test(u))return;
    if(/thumb|sprite|preview|poster/i.test(u)&&!/\.(mp4|m3u8|webm|mov|m4a)/i.test(u))return;
    seen[u]=1;out.push(u)}catch(e){}}
    [].forEach.call(document.querySelectorAll('video,audio,source'),function(v){add(v.currentSrc||v.src||'')});
    [].forEach.call(document.querySelectorAll('meta[property="og:video"],meta[property="og:video:url"],meta[property="og:video:secure_url"],meta[name="twitter:player:stream"]'),function(m){add(m.content)});
    var t=document.documentElement.innerHTML.replace(/\\\//g,'/').replace(/\\u0026/g,'&').replace(/&amp;/g,'&');
    var rx=/https?:\/\/[^"'\s<>\\]+?\.(?:mp4|m4a|webm|m3u8|mov)(?:\?[^"'\s<>\\]*)?/gi;var m;
    while((m=rx.exec(t))&&out.length<60)add(m[0]);
    return out.join('\n')}catch(e){return ''}})()
    """;

    async Task DlPick()
    {
        if (_dlBusy) return;
        SetDlBusy(true);
        try
        {
            if (_tabs[_tab].VideoId is string currentVideoId)
            {
                var id = currentVideoId;
                var title = "YouTube video";
                try { title = (await Task.Run(async () => await Yt.C.Videos.GetAsync(id))).Title; } catch { }
                SetDlBusy(false);
                await DownloadSheet.Show(id, title);
                return;
            }
            var page = Plat?.Url ?? "";
            var offer = _offer is { Items.Count: > 0 } cached && cached.Page == page && DateTime.UtcNow - cached.At < TimeSpan.FromMinutes(3)
                ? cached
                : await BuildOfferAsync(page, true);
            SetDlBusy(false);
            if (offer.Items.Count == 0)
            {
                await PremiumDialog.InfoAsync(this, "Download video",
                    "No downloadable video was found on this page. Play the video for a few seconds, then try again. Protected (DRM) streams, private videos and live streams cannot be downloaded.\n\nDetails: " + offer.Diag);
                return;
            }
            await ShowOffer(offer);
        }
        catch (Exception ex)
        {
            SetDlBusy(false);
            await PremiumDialog.InfoAsync(this, "Download video", "Could not read this page: " + ex.Message);
        }
        finally { SetDlBusy(false); }
    }

    void MaybePrefetchDownloads()
    {
        if (!DlBtn.IsVisible || _dlBusy || _tabs.Count <= _tab || _tabs[_tab].VideoId != null) return;
        var page = Plat?.Url ?? "";
        if (page.Length == 0 || page == _prefetchedFor) return;
        _prefetchedFor = page;
        async void Run()
        {
            await Task.Delay(2500);
            if (_dlBusy || (Plat?.Url ?? "") != page) return;
            try
            {
                var offer = await BuildOfferAsync(page, false);
                if (offer.Items.Count > 0 && (Plat?.Url ?? "") == page) _offer = offer;
            }
            catch { }
        }
        Run();
    }

    async Task<DlOffer> BuildOfferAsync(string page, bool interactive)
    {
        var facebook = FacebookMedia.IsFacebook(page);
        var refr = facebook ? "https://www.facebook.com/" : (_sn?.Page ?? page);
        Plat?.EvaluateJavascript(SilentUnmuteJs, null);
        await Task.Delay(interactive ? 1500 : 1800);

        var urls = new List<string>();
        var pageItems = new List<FacebookMedia.Item>();
        if (Plat is Android.Webkit.WebView web)
        {
            var tcs = new TaskCompletionSource<string?>();
            web.EvaluateJavascript(facebook ? FacebookMedia.ScanJs : GenericScanJs, new RawJsCb(raw => tcs.TrySetResult(raw)));
            if (await Task.WhenAny(tcs.Task, Task.Delay(4000)) == tcs.Task)
            {
                var decoded = FacebookMedia.DecodeJs(await tcs.Task);
                if (facebook) pageItems = FacebookMedia.Extract(decoded);
                else urls.AddRange(decoded.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            }
            web.EvaluateJavascript(RestoreVolumeJs, null);
        }
        foreach (var it in pageItems) { urls.Add(it.Url); if (it.AudioUrl != null) urls.Add(it.AudioUrl); }
        urls.AddRange(_found.Where(IsDirectVideoUrl));

        static bool IsPlaylist(string u) => u.Contains(".m3u8", StringComparison.OrdinalIgnoreCase);
        var unique = urls.Select(FacebookMedia.Normalize)
            .Where(u => Uri.TryCreate(u, UriKind.Absolute, out var uu) && (uu.Scheme == "http" || uu.Scheme == "https")
                        && !u.Contains("thumbnail", StringComparison.OrdinalIgnoreCase) && !u.Contains("sprite", StringComparison.OrdinalIgnoreCase))
            .GroupBy(MediaKey).Select(g => g.First()).Take(interactive ? 16 : 10).ToList();

        var inspected = await Task.WhenAll(unique.Where(u => !IsPlaylist(u)).Select(async u => (Url: u, Info: await Mp4Info.InspectAsync(u, refr))));
        var cands = inspected.Where(x => x.Info != null)
            .Select(x => new FacebookMedia.Cand(x.Url, x.Info!.Video, x.Info.Audio, x.Info.Height, x.Info.TotalBytes)).ToList();
        var items = cands.Any(c => c.Video || c.Audio) ? FacebookMedia.BuildFromInspected(cands) : new List<FacebookMedia.Item>();
        var readable = new HashSet<string>(cands.Select(c => c.Url));
        foreach (var u in unique)
        {
            if (readable.Contains(u)) continue;
            if (IsPlaylist(u)) items.Add(new FacebookMedia.Item("Stream (HLS)", u, false));
            else if (u.Contains(".webm", StringComparison.OrdinalIgnoreCase) || u.Contains(".mkv", StringComparison.OrdinalIgnoreCase))
                items.Add(new FacebookMedia.Item("Video (WebM)", u, false));
        }
        var diag = $"{unique.Count} media addresses seen, {cands.Count} files readable";
        if (items.Count == 0 && facebook)
        {
            items = FacebookMedia.Combine(pageItems, FacebookMedia.FromSniffed(_found.Where(IsDirectVideoUrl)));
            if (items.Count == 0)
            {
                string? cookie = null, ua = null;
                try { cookie = Android.Webkit.CookieManager.Instance?.GetCookie(page); } catch { }
                try { ua = Plat?.Settings?.UserAgentString; } catch { }
                string d2;
                (items, d2) = await FacebookMedia.ResolveAsync(page, cookie, ua);
                diag += "; " + d2;
            }
        }
        if (items.Count == 0)
            foreach (var u in unique.Take(4)) items.Add(new FacebookMedia.Item("Video file", u, false));

        var probed = await Task.WhenAll(items.Select(async x => (Item: x, Info: await MediaProbe.Probe(x.Url, refr))));
        var usable = probed.Where(x => x.Info.Format != "HTML").ToList();
        return new DlOffer(page, usable.Select(x => x.Item).ToList(), usable.Select(x => x.Info).ToList(), DateTime.UtcNow, diag.Trim(' ', ';'));
    }

    async Task ShowOffer(DlOffer offer)
    {
        var labels = offer.Items.Select((x, k) =>
        {
            var audio = x.AudioOnly || x.Kind.StartsWith("Audio only", StringComparison.Ordinal);
            return (audio ? "🎧 " : "🎬 ") + x.Kind + " · " + (audio ? "M4A" : offer.Infos[k].Format) + " · " + offer.Infos[k].Size;
        }).ToArray();
        var i = await Sheet.Pick(this, "Download", labels);
        if (i < 0) return;
        StartDownload(offer.Items[i], offer.Page);
    }

    void StartDownload(FacebookMedia.Item pick, string page)
    {
        var facebook = FacebookMedia.IsFacebook(page);
        var refr = facebook ? "https://www.facebook.com/" : (_sn?.Page ?? page);
        var audioFromVideo = pick.Kind.StartsWith("Audio only (extracted)", StringComparison.Ordinal);
        var soundOnly = pick.AudioOnly || audioFromVideo;
        var title = (Plat?.Title ?? _tabs[_tab].Title ?? "").Replace("| Facebook", "").Replace("- Facebook", "").Trim();
        if (string.IsNullOrWhiteSpace(title) || title.Equals("Facebook", StringComparison.OrdinalIgnoreCase))
        {
            title = facebook ? "Facebook video" : "";
            if (title.Length == 0)
            {
                try { title = System.IO.Path.GetFileNameWithoutExtension(new Uri(pick.Url).AbsolutePath); } catch { }
                if (string.IsNullOrWhiteSpace(title)) title = "video";
            }
        }
        var suffix = soundOnly ? " (audio)" : pick.Kind.StartsWith("HD", StringComparison.Ordinal) ? " (HD)" : pick.Kind.StartsWith("SD", StringComparison.Ordinal) ? " (SD)" : "";
        var baseName = DownloadService.SafeFileName(title + suffix);
        var ctx = Platform.AppContext;
        var intent = new Intent(ctx, typeof(DownloadService));
        intent.PutExtra("url", pick.Url);
        if (pick.AudioUrl != null) intent.PutExtra("audio_url", pick.AudioUrl);
        intent.PutExtra("ref", refr);
        intent.PutExtra("headers", BuildMediaHeaders(pick.Url, refr));
        intent.PutExtra("t", baseName);
        if (soundOnly) intent.PutExtra("fn", baseName + ".m4a");
        else if (pick.AudioUrl != null || pick.Kind.StartsWith("HD", StringComparison.Ordinal) || pick.Kind.StartsWith("SD", StringComparison.Ordinal))
            intent.PutExtra("fn", baseName + ".mp4");
        if (audioFromVideo) intent.PutExtra("extract_audio", true);
        _ = Task.Run(async () =>
        {
            var started = await DownloadService.LaunchAsync(intent, baseName);
            if (!started) AppToast.Show("The download could not start. Please try again.", ToastKind.Warning);
        });
    }

    string BuildMediaHeaders(string url, string referer)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var cookies = Android.Webkit.CookieManager.Instance?.GetCookie(url);
            if (!string.IsNullOrWhiteSpace(cookies)) headers["Cookie"] = cookies;
        }
        catch { }
        try
        {
            if (Plat?.Settings?.UserAgentString is string ua && !string.IsNullOrWhiteSpace(ua)) headers["User-Agent"] = ua;
        }
        catch { }
        if (Uri.TryCreate(referer, UriKind.Absolute, out var r)) headers["Referer"] = r.ToString();
        return System.Text.Json.JsonSerializer.Serialize(headers);
    }

    static bool IsDirectVideoUrl(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https")) return false;
        var path = uri.AbsolutePath.ToLowerInvariant();
        if (path.EndsWith(".jpg") || path.EndsWith(".jpeg") || path.EndsWith(".png") || path.EndsWith(".webp") || path.EndsWith(".gif") || path.EndsWith(".avif")) return false;

        return true;
    }

    void ApplyIncognitoAppearance()
    {
        var incognito = _tabs.Count > _tab && _tabs[_tab].IsIncognito;
        _inc = incognito;
        if (ScreenGuard.IncognitoActive != incognito) { ScreenGuard.IncognitoActive = incognito; ScreenGuard.Apply(); }
        var dark = ThemePalette.IsDark;
        TopBar.Background = new SolidColorBrush(incognito ? Color.FromArgb("#382454") : StartChromeColor());
        ApplyTopBarContrast(incognito ? Color.FromArgb("#382454") : CustomBackground());
        TabBtn.Text = incognito ? $"🕶{_tabs.Count}" : $"⧉{_tabs.Count}";

        StartTitle.Text = incognito ? "Private tabs" : "What are you looking for?";
        StartSub.Text = incognito
            ? "This tab does not save history or cache. Your regular tabs remain open."
            : "Search above or open a website directly";
        StartLinks.IsVisible = !incognito;
        ArticlesCard.IsVisible = !incognito && _articles.Count > 0 && ArticleFeed.Enabled;
        ApplyStartPagePreferences();
    }

    void SetAutoPlay(bool enabled)
    {
        AutoPlay.Enabled = enabled;
        foreach (var tab in _tabs)
        {
            tab.AutoPlayAppliedFor = null;
            tab.AutoPlayAppliedValue = null;
            ApplyYouTubeAutoplay(tab, enabled, force: true);
        }
    }

    void ApplyYouTubeAutoplay(TabState tab, bool enabled, bool force)
    {
        if (tab.VideoId == null || tab.View.Handler?.PlatformView is not Android.Webkit.WebView wv) return;
        if (!force && tab.AutoPlayAppliedFor == tab.VideoId && tab.AutoPlayAppliedValue == enabled) return;
        var wanted = enabled ? "true" : "false";
        var videoId = tab.VideoId;
        wv.EvaluateJavascript("(function(){try{var b=document.querySelector('.ytm-autonav-toggle-button-container button,button[class*=\"autonav-toggle\"],.ytp-autonav-toggle-button')||document.querySelector('.ytm-autonav-toggle-button-container');if(!b)return 'missing';var a=b.getAttribute('aria-pressed');if(a===null)a=b.getAttribute('aria-checked');if(a===null)return 'unknown';if((a==='true')!==" + wanted + ")b.click();return 'ok';}catch(e){return 'error';}})()", new JsCb(result =>
        {
            var state = (result ?? string.Empty).Trim().Trim('\"');
            if (state == "ok" && tab.VideoId == videoId)
            {
                tab.AutoPlayAppliedFor = videoId;
                tab.AutoPlayAppliedValue = enabled;
            }
        }));
    }

    Task OnStar()
    {
        var url = ActiveUrl();
        if (url == null) { AppToast.Show("Open a website first, then bookmark it.", ToastKind.Warning); return Task.CompletedTask; }
        if (Store.Load("bm").Any(x => string.Equals(x.Id, url, StringComparison.OrdinalIgnoreCase)))
        {
            AppToast.Show("Already in your bookmarks.", ToastKind.Info);
            return Task.CompletedTask;
        }
        var host = ActiveHost() ?? "";
        var title = ActiveTitle();
        Store.Add("bm", new FeedItem(url, string.IsNullOrWhiteSpace(title) || title == "New tab" ? host : title, host, "", default), 500);
        AppToast.Show("Bookmark added.", ToastKind.Success);
        return Task.CompletedTask;
    }

    public Task ShowBookmarks()
    {
        MenuLayer.IsVisible = false;
        var host = (Page?)App.Tabs ?? this;
        return BookmarksSheet.Show(host,
            () => ActiveUrl() is { } u ? (u, ActiveTitle()) : null,
            url => Navigate(url));
    }

    public bool TryBack()
    {
        // Dismiss transient browser overlays before navigating the page or leaving the app.
        if (QuickSettingsLayer.IsVisible)
        {
            QuickSettingsLayer.IsVisible = false;
            QuickSettingsPanel.Opacity = 0;
            QuickSettingsPanel.TranslationY = 0;
            return true;
        }

        if (MenuLayer.IsVisible) { MenuLayer.IsVisible = false; return true; }

        if (AddressSuggestions.IsVisible) { AddressSuggestions.IsVisible = false; Url.Unfocus(); return true; }
        if (Url.IsFocused || HomeSearch.IsFocused) { Url.Unfocus(); HomeSearch.Unfocus(); return true; }
        if (Start.IsVisible) return false;
        var native = Plat;
        if (native != null && native.CanGoBack()) { native.GoBack(); return true; }
        GoStartPage();
        return true;
    }

    async Task OnPrivacyDashboard()
    {
        var url = ActiveUrl() ?? "";
        var host = ActiveHost() ?? "";
        var secure = Uri.TryCreate(url, UriKind.Absolute, out var current) && current.Scheme == Uri.UriSchemeHttps;
        var page = new PrivacyDashboardPage(
            host,
            secure,
            AdBlock.Active(host),
            _tabs[_tab].Sniffer?.TabTotalRequests ?? 0,
            _tabs[_tab].Sniffer?.TabBlockedRequests ?? 0,
            _tabs[_tab].Sniffer?.TabBlockedTrackers ?? 0,
            _tabs[_tab].Sniffer?.TabBlockedAds ?? 0,
            async () =>
            {
                try { await Navigation.PopModalAsync(false); } catch { }
                await OnShield();
            },
            () =>
            {
                if (_tabs[_tab].Sniffer is { } activeSniffer)
                {
                    System.Threading.Interlocked.Exchange(ref activeSniffer.TabTotalRequests, 0);
                    System.Threading.Interlocked.Exchange(ref activeSniffer.TabBlockedRequests, 0);
                    System.Threading.Interlocked.Exchange(ref activeSniffer.TabBlockedTrackers, 0);
                    System.Threading.Interlocked.Exchange(ref activeSniffer.TabBlockedAds, 0);
                }
            },
            (key, value) =>
            {
                Preferences.Set(key, value);

                if (key == PrivacyPolicy.ThirdPartyCookiesKey || key == PrivacyPolicy.SafeBrowsingKey)
                    ApplyPrivacyToAllTabs();
                if (key == PrivacyPolicy.HttpsOnlyKey && value && Uri.TryCreate(ActiveUrl(), UriKind.Absolute, out var currentUrl) && currentUrl.Scheme == Uri.UriSchemeHttp)
                    Navigate(PrivacyPolicy.UpgradeHttpUrl(currentUrl.AbsoluteUri));
                UpdateSecurityIndicator(ActiveUrl());
                AppToast.Show($"{(value ? "Enabled" : "Disabled")}: {(key == PrivacyPolicy.HttpsOnlyKey ? "HTTPS-only" : key == PrivacyPolicy.SafeBrowsingKey ? "Safe Browsing" : "third-party cookies")}", ToastKind.Info);
            }, url,
            async () =>
            {
                var allowed = AdBlock.GetSiteRequestAllows(host);
                var choices = new List<string> { "Add domain" };
                choices.AddRange(allowed.Select(x => "Remove: " + x));
                var choice = await DisplayActionSheet("Site-specific domain exceptions", "Cancel", null, choices.ToArray());
                if (choice == "Add domain")
                {
                    var domain = await DisplayPromptAsync("Site exception", "Allow this domain's requests on this website only:", "Add", "Cancel", "example-cdn.com", maxLength: 253);
                    if (string.IsNullOrWhiteSpace(domain)) return;
                    domain = domain.Trim().TrimEnd('.').ToLowerInvariant();
                    if (AdBlock.AddSiteRequestAllow(host, domain))
                        await PremiumDialog.InfoAsync(this, "Site exception added", $"{domain} is allowed on {host}. Other websites remain protected.");
                    else
                        await PremiumDialog.InfoAsync(this, "Invalid domain", "Enter a valid domain name, such as cdn.example.com.");
                }
                else if (choice.StartsWith("Remove: ", StringComparison.Ordinal))
                {
                    var domain = choice[8..];
                    AdBlock.RemoveSiteRequestAllow(host, domain);
                    await PremiumDialog.InfoAsync(this, "Site exception removed", $"{domain} is protected again on {host}.");
                }
            });
        await Navigation.PushModalAsync(page, false);
    }

    public void WipeBrowsingData()
    {
        Preferences.Remove(SessionKey);
        foreach (var tab in _tabs.Where(t => !t.IsIncognito)) tab.Url = string.Empty;
        CookieManager.Instance?.RemoveAllCookies(null);
        CookieManager.Instance?.Flush();
        WebStorage.Instance?.DeleteAllData();
        foreach (var t in _tabs.Where(t => !t.IsIncognito))
            (t.View.Handler?.PlatformView as Android.Webkit.WebView)?.ClearHistory();
        if (!_tabs[_tab].IsIncognito) { Url.Text = ""; Start.IsVisible = true; _tabs[_tab].Url = string.Empty; }
        _found.Clear();
    }

    async Task ClearBrowserData()
    {
        var ok = await PremiumDialog.ConfirmAsync(this, "Clear browsing data",
            "Cookies, site local storage and WebView history will be deleted. Downloads and bookmarks will be kept. Cache will not be cleared. Continue?", "Delete", "Cancel", true);
        if (!ok) return;
        WipeBrowsingData();
        await PremiumDialog.InfoAsync(this, "Done", "Cookies and browsing history have been cleared. Cache is unchanged.");
    }

    void SetSiteAdBlock(string host, bool enabled)
    {
        AdBlock.SetSite(host, enabled);
        AppToast.Show(enabled ? $"Ad blocker on for {AdBlock.SiteKey(host)}" : $"Ad blocker off for {AdBlock.SiteKey(host)}", enabled ? ToastKind.Success : ToastKind.Info);

        if (string.Equals(ActiveHost() is { } now ? AdBlock.SiteKey(now) : null, AdBlock.SiteKey(host), StringComparison.OrdinalIgnoreCase)) Plat?.Reload();
    }

    async Task OnShield()
    {
        var host = ActiveHost();
        if (host == null) { AppToast.Show("Open a website first. The start screen has no site to configure.", ToastKind.Warning); return; }
        SetSiteAdBlock(host, !AdBlock.Active(host));
        await Task.CompletedTask;
    }

    protected override bool OnBackButtonPressed()
    {
        if (TryBack()) return true;
        return App.HandleBack(this) || base.OnBackButtonPressed();
    }
}

class BlockChrome : WebChromeClient
{
    readonly Action<int>? _progress;
    readonly Action<byte[]>? _icon;
    readonly Action<Android.Webkit.PermissionRequest?>? _permissionRequest;
    public BlockChrome(Action<int>? progress = null, Action<byte[]>? icon = null,
        Action<Android.Webkit.PermissionRequest?>? permissionRequest = null)
    { _progress = progress; _icon = icon; _permissionRequest = permissionRequest; }

    public override void OnReceivedIcon(Android.Webkit.WebView? view, Bitmap? icon)
    {
        base.OnReceivedIcon(view, icon);
        if (icon == null || _icon == null) return;
        try
        {
            using var ms = new MemoryStream();
            icon.Compress(Bitmap.CompressFormat.Png!, 90, ms);
            _icon(ms.ToArray());
        }
        catch { }
    }

    public override void OnProgressChanged(Android.Webkit.WebView? view, int newProgress)
    {
        base.OnProgressChanged(view, newProgress);
        _progress?.Invoke(newProgress);
    }

    public override void OnPermissionRequest(Android.Webkit.PermissionRequest? request)
    {
        if (_permissionRequest == null) { try { request?.Deny(); } catch { } return; }
        try { _permissionRequest.Invoke(request); } catch { try { request?.Deny(); } catch { } }
    }

    static Android.Views.View? _custom;
    static ICustomViewCallback? _customCallback;
    public static bool IsFullscreen => _custom != null;

    public override void OnShowCustomView(Android.Views.View? view, ICustomViewCallback? callback)
    {
        var activity = Platform.CurrentActivity;
        if (view == null || activity?.Window?.DecorView is not Android.Widget.FrameLayout decor || _custom != null)
        {
            callback?.OnCustomViewHidden();
            return;
        }
        _custom = view; _customCallback = callback;
        view.SetBackgroundColor(Android.Graphics.Color.Black);
        decor.AddView(view, new Android.Widget.FrameLayout.LayoutParams(-1, -1));
        try
        {
            activity.RequestedOrientation = Android.Content.PM.ScreenOrientation.SensorLandscape;
            var window = activity.Window;
            var c = AndroidX.Core.View.WindowCompat.GetInsetsController(window, decor);
            if (c != null)
            {
                c.SystemBarsBehavior = AndroidX.Core.View.WindowInsetsControllerCompat.BehaviorShowTransientBarsBySwipe;
                c.Hide(AndroidX.Core.View.WindowInsetsCompat.Type.SystemBars());
            }
        }
        catch { }
    }

    public override void OnHideCustomView() => ExitFullscreen();

    public static bool ExitFullscreen()
    {
        var view = _custom;
        if (view == null) return false;
        _custom = null;
        var cb = _customCallback; _customCallback = null;
        try
        {
            (view.Parent as Android.Views.ViewGroup)?.RemoveView(view);
            cb?.OnCustomViewHidden();
            var activity = Platform.CurrentActivity;
            if (activity != null)
            {
                activity.RequestedOrientation = Android.Content.PM.ScreenOrientation.Unspecified;
                if (activity.Window?.DecorView is { } decor && activity.Window is { } window)
                    AndroidX.Core.View.WindowCompat.GetInsetsController(window, decor)?.Show(AndroidX.Core.View.WindowInsetsCompat.Type.StatusBars());
            }
        }
        catch { }
        SystemUi.Apply();
        return true;
    }

    public override bool OnCreateWindow(Android.Webkit.WebView? view, bool isDialog, bool isUserGesture, Android.OS.Message? resultMsg)
    {
        if (view == null || resultMsg == null) return false;
        var pageHost = Uri.TryCreate(view.Url, UriKind.Absolute, out var pageUri) ? pageUri.Host : "";
        var blocking = AdBlock.Active(pageHost);
        if (blocking && !isUserGesture)
        {
            PopupBlocked();
            return false;
        }
        if (resultMsg.Obj is not Android.Webkit.WebView.WebViewTransport transport) return false;
        var tappedLink = !string.IsNullOrWhiteSpace(view.GetHitTestResult()?.Extra);
        var popup = new Android.Webkit.WebView(view.Context!);
        popup.SetWebViewClient(new PopupGate(view, popup, pageHost, blocking, tappedLink, isUserGesture));
        transport.WebView = popup;
        resultMsg.SendToTarget();
        return true;
    }

    static long _lastRedirectToast;

    internal static void RedirectBlocked(string host)
    {
        var now = System.Environment.TickCount64;
        if (now - System.Threading.Interlocked.Read(ref _lastRedirectToast) < 4000) return;
        System.Threading.Interlocked.Exchange(ref _lastRedirectToast, now);
        AppToast.Show("Blocked a redirect to " + host + ". If this site needs it: ⋮ menu → Ad blocker.", ToastKind.Info);
    }

    static long _lastPopupToast;
    internal static void PopupBlocked()
    {
        System.Threading.Interlocked.Increment(ref Sniffer.BlockedPopups);
        var now = System.Environment.TickCount64;
        if (now - System.Threading.Interlocked.Read(ref _lastPopupToast) < 3000) return;
        System.Threading.Interlocked.Exchange(ref _lastPopupToast, now);
        AppToast.Show("Popup blocked", ToastKind.Info);
    }
}

sealed class PopupGate : WebViewClient
{
    static readonly string[] SignInHosts =
    {
        "accounts.google.com", "appleid.apple.com", "login.microsoftonline.com", "login.live.com",
        "facebook.com", "github.com", "paypal.com"
    };

    readonly Android.Webkit.WebView _opener, _popup;
    readonly string _pageHost;
    readonly bool _blocking, _tappedLink, _gesture;
    bool _decided;

    static readonly string[] AppSchemes = { "whatsapp", "sms", "smsto", "mms", "mailto", "tel", "tg", "fb-messenger", "fb-messenger-share-api", "viber", "line" };
    static readonly string[] ShareHosts = { "wa.me", "api.whatsapp.com", "web.whatsapp.com", "t.me", "telegram.me", "m.me" };

    internal static bool IsAppScheme(string? scheme) => !string.IsNullOrEmpty(scheme) && AppSchemes.Contains(scheme.ToLowerInvariant());

    static bool TryOpenInApp(string url)
    {
        try
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return false;
            var web = u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps;
            var app = IsAppScheme(u.Scheme) || (web && ShareHosts.Any(h => u.Host.Equals(h, StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase)));
            if (!app) return false;
            var open = new Android.Content.Intent(Android.Content.Intent.ActionView, Android.Net.Uri.Parse(url));
            open.AddFlags(Android.Content.ActivityFlags.NewTask);
            Platform.AppContext.StartActivity(open);
            return true;
        }
        catch { return false; }
    }

    public PopupGate(Android.Webkit.WebView opener, Android.Webkit.WebView popup, string pageHost, bool blocking, bool tappedLink, bool gesture)
    {
        _opener = opener; _popup = popup; _pageHost = pageHost; _blocking = blocking; _tappedLink = tappedLink; _gesture = gesture;

        _ = Task.Delay(8000).ContinueWith(_ => MainThread.BeginInvokeOnMainThread(Discard));
    }

    public override bool ShouldOverrideUrlLoading(Android.Webkit.WebView? view, IWebResourceRequest? request)
    {
        Decide(request?.Url?.ToString());
        return true;
    }

    public override void OnPageStarted(Android.Webkit.WebView? view, string? url, Bitmap? favicon)
    {
        base.OnPageStarted(view, url, favicon);
        Decide(url);
    }

    void Decide(string? url)
    {
        if (_decided || string.IsNullOrEmpty(url) || url == "about:blank") return;
        _decided = true;
        if (_gesture && TryOpenInApp(url)) { MainThread.BeginInvokeOnMainThread(Discard); return; }
        var allow = Uri.TryCreate(url, UriKind.Absolute, out var target) &&
            (target.Scheme == Uri.UriSchemeHttp || target.Scheme == Uri.UriSchemeHttps) && Allowed(target);
        if (allow) MainThread.BeginInvokeOnMainThread(() => { try { _opener.LoadUrl(PrivacyPolicy.UpgradeHttpUrl(url)); } catch { } });
        else BlockChrome.PopupBlocked();
        MainThread.BeginInvokeOnMainThread(Discard);
    }

    bool Allowed(Uri target)
    {
        var host = target.Host;
        if (!_blocking) return true;
        if (Sniffer.HostIn(host, Sniffer.AdDomains) || Sniffer.HostHasWord(host)) return false;
        // User-initiated target=_blank links can be attachment endpoints without file extensions.
        // Route them through the opener so its DownloadListener can process Content-Disposition.
        if (_gesture) return true;
        if (!_tappedLink)
        {
            var popupDecision = AdBlock.EvaluatePopup("https://" + _pageHost + "/", target.AbsoluteUri);
            if (popupDecision == true) return false;
            if (popupDecision == false) return true;
        }
        if (_tappedLink) return true;
        if (AdBlock.IsFileHost(host) || AdBlock.LooksLikeDownload(target.AbsolutePath)) return true;
        if (AdBlock.IsBlocked(host)) return false;
        if (!AdBlock.IsThirdParty(_pageHost, host)) return true;
        return Sniffer.HostIn(host, SignInHosts);
    }

    void Discard()
    {
        try { _popup.StopLoading(); _popup.Destroy(); } catch { }
    }
}

class DlListener : Java.Lang.Object, IDownloadListener
{
    static readonly string[] Bad = { ".apk", ".xapk", ".apks", ".exe", ".msi", ".bat", ".scr", ".jar", ".dmg" };
    const int MaxDataUrlChars = 24 * 1024 * 1024;

    readonly Func<Android.Webkit.WebView?> _view;
    readonly Func<string> _page;

    public DlListener(Func<Android.Webkit.WebView?> view, Func<string> page) { _view = view; _page = page; }

    public void OnDownloadStart(string? url, string? userAgent, string? contentDisposition, string? mimetype, long contentLength)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try
            {
                if (!await ConfirmDownloadAsync(url, contentDisposition, mimetype, contentLength)) return;
                await HandleDownloadAsync(url, userAgent, contentDisposition, mimetype);
            }
            catch (Exception ex)
            {
                AppToast.Show("Could not start this download: " + ex.Message, ToastKind.Error);
            }
        });
    }

    async Task<bool> ConfirmDownloadAsync(string url, string? contentDisposition, string? mimetype, long contentLength)
    {
        var mime = (mimetype ?? "").Split(';')[0].Trim().ToLowerInvariant();
        var isBlob = url.StartsWith("blob:", StringComparison.OrdinalIgnoreCase);
        var isData = url.StartsWith("data:", StringComparison.OrdinalIgnoreCase);
        string guessed;
        try { guessed = isBlob || isData ? "" : (URLUtil.GuessFileName(url, contentDisposition, mime) ?? ""); }
        catch { guessed = ""; }
        var fileName = NameFrom(contentDisposition, guessed, mime);
        var size = contentLength > 0 ? FormatSize(contentLength) : "Size will be determined by the server";
        var type = string.IsNullOrWhiteSpace(mime) ? "Unknown file type" : mime;
        var hostText = Uri.TryCreate(url, UriKind.Absolute, out var target) && !string.IsNullOrEmpty(target.Host)
            ? target.Host : "This webpage";
        var host = (Page?)App.Host ?? App.BrowserPage;
        if (host == null)
        {
            AppToast.Show("Open the browser before starting a download.", ToastKind.Warning);
            return false;
        }
        return await PremiumDialog.ConfirmAsync(host, "Download this file?",
            $"{fileName}\n{type} · {size}\nFrom: {hostText}", "Download", "Cancel");
    }

    static string FormatSize(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB" };
        double size = bytes;
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1) { size /= 1024; unit++; }
        return size.ToString(size >= 10 || unit == 0 ? "0" : "0.0", System.Globalization.CultureInfo.InvariantCulture) + " " + units[unit];
    }

    async Task HandleDownloadAsync(string? url, string? userAgent, string? contentDisposition, string? mimetype)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        var mime = (mimetype ?? "").Split(';')[0].Trim().ToLowerInvariant();
        var isBlob = url.StartsWith("blob:", StringComparison.OrdinalIgnoreCase);
        var isData = url.StartsWith("data:", StringComparison.OrdinalIgnoreCase);

        string guessed;
        try { guessed = isBlob || isData ? "" : (URLUtil.GuessFileName(url, contentDisposition, mime) ?? ""); } catch { guessed = ""; }
        var fileName = NameFrom(contentDisposition, guessed, mime);

        var path = isBlob || isData ? "" : url.Split('?')[0].ToLowerInvariant();
        if (Bad.Any(x => path.EndsWith(x) || fileName.EndsWith(x, StringComparison.OrdinalIgnoreCase)) || mime == "application/vnd.android.package-archive")
        {
            AppToast.Show("An unwanted file download was blocked", ToastKind.Warning);
            return;
        }

        if (isBlob)
        {
            var view = _view();
            if (view == null) return;
            BlobBridge.Request(view, url, fileName, mime);
            AppToast.Banner("Download started", fileName, ToastKind.Success, () => _ = NavigationService.OpenDownloads());
            return;
        }
        if (isData) { SaveDataUrl(url, fileName); return; }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            AppToast.Show("This kind of link cannot be downloaded.", ToastKind.Warning);
            return;
        }

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(userAgent)) headers["User-Agent"] = userAgent;

        try { var cookie = Android.Webkit.CookieManager.Instance?.GetCookie(url); if (!string.IsNullOrWhiteSpace(cookie)) headers["Cookie"] = cookie; } catch { }

        var referer = RefererFor(uri, _page());
        if (referer != null) headers["Referer"] = referer;

        var i = new Intent(Platform.AppContext, typeof(DownloadService));
        i.PutExtra("url", url);
        i.PutExtra("ref", referer ?? "");
        i.PutExtra("headers", System.Text.Json.JsonSerializer.Serialize(headers));
        i.PutExtra("t", System.IO.Path.GetFileNameWithoutExtension(fileName));
        i.PutExtra("fn", fileName);
        var started = await DownloadService.LaunchAsync(i, fileName);
        if (!started) AppToast.Show("Download was not started. Check the download permission and try again.", ToastKind.Warning);
        else AppToast.Banner("Download started", fileName, ToastKind.Success, () => _ = NavigationService.OpenDownloads());
    }

    static string? RefererFor(Uri target, string page)
    {
        if (!Uri.TryCreate(page, UriKind.Absolute, out var p) || (p.Scheme != Uri.UriSchemeHttp && p.Scheme != Uri.UriSchemeHttps)) return null;
        return string.Equals(p.Host, target.Host, StringComparison.OrdinalIgnoreCase) ? p.GetLeftPart(UriPartial.Query) : p.GetLeftPart(UriPartial.Authority) + "/";
    }

    internal static string NameFrom(string? contentDisposition, string guessed, string mime)
    {
        string name = "";
        if (!string.IsNullOrWhiteSpace(contentDisposition))
        {
            var star = Regex.Match(contentDisposition, @"filename\*\s*=\s*[^']*'[^']*'([^;]+)", RegexOptions.IgnoreCase);
            var plain = Regex.Match(contentDisposition, @"filename\s*=\s*(?:""([^""]+)""|([^;]+))", RegexOptions.IgnoreCase);
            try
            {
                if (star.Success) name = Uri.UnescapeDataString(star.Groups[1].Value.Trim());
                else if (plain.Success) name = (plain.Groups[1].Success ? plain.Groups[1].Value : plain.Groups[2].Value).Trim();
            }
            catch { name = ""; }
        }
        if (name.Length == 0) name = guessed;
        name = DownloadService.SafeFileName(name);
        var ext = System.IO.Path.GetExtension(name).ToLowerInvariant();
        var scriptLike = ext is ".php" or ".asp" or ".aspx" or ".jsp" or ".cgi" or ".html" or ".htm" or ".do" or ".action";
        if (ext.Length == 0 || ext.Length > 6 || scriptLike)
        {
            var stem = scriptLike || ext.Length > 6 ? System.IO.Path.GetFileNameWithoutExtension(name) : name;
            var fromMime = DownloadService.ExtFromMime(mime);
            name = (stem.Length == 0 ? "download" : stem) + (fromMime.Length > 0 ? fromMime : ".bin");
        }
        return name;
    }

    static void SaveDataUrl(string url, string fileName)
    {
        if (url.Length > MaxDataUrlChars) { AppToast.Show("This file is too large to save from the page. Use a download link instead.", ToastKind.Warning); return; }
        var comma = url.IndexOf(',');
        if (comma < 5) { AppToast.Show("Could not read this download.", ToastKind.Error); return; }
        var meta = url[5..comma];
        var payload = url[(comma + 1)..];
        byte[] data;
        try { data = meta.EndsWith(";base64", StringComparison.OrdinalIgnoreCase) ? Convert.FromBase64String(payload) : System.Text.Encoding.UTF8.GetBytes(Uri.UnescapeDataString(payload)); }
        catch { AppToast.Show("Could not read this download.", ToastKind.Error); return; }
        var mime = meta.Split(';')[0].Trim().ToLowerInvariant();
        if (System.IO.Path.GetExtension(fileName).Length == 0 || fileName.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
        {
            var e = DownloadService.ExtFromMime(mime);
            if (e.Length > 0) fileName = System.IO.Path.GetFileNameWithoutExtension(fileName) + e;
        }
        var path = System.IO.Path.Combine(DownloadService.BlobCacheDir, Guid.NewGuid().ToString("N") + ".part");
        File.WriteAllBytes(path, data);
        BlobBridge.Hand(path, fileName, mime);
        AppToast.Banner("Download started", fileName, ToastKind.Success, () => _ = NavigationService.OpenDownloads());
    }
}

sealed class BlobBridge : Java.Lang.Object
{
    public const string Name = "SurfPlayBlob";
    const long MaxBytes = 1L << 30;
    const int MaxChunkChars = 3_000_000;

    sealed class Transfer
    {
        public string Path = "", FileName = "", Mime = "";
        public FileStream? Out;
        public long Expected = -1, Written;
        public long Deadline;
    }

    static readonly ConcurrentDictionary<string, Transfer> Active = new();

    const string Script = """
    (function(url, token){
      function fail(m){ try{ SurfPlayBlob.fail(token, String(m)); }catch(e){} }
      try{
        fetch(url).then(function(r){ return r.blob(); }).then(function(b){
          var size = b.size, off = 0, CH = 1048576;
          SurfPlayBlob.begin(token, String(size), b.type || '');
          (function next(){
            if(off >= size){ SurfPlayBlob.end(token); return; }
            var fr = new FileReader();
            fr.onload = function(){
              var s = String(fr.result), i = s.indexOf(',');
              SurfPlayBlob.chunk(token, s.substring(i + 1));
              off += CH; setTimeout(next, 0);
            };
            fr.onerror = function(){ fail('read'); };
            fr.readAsDataURL(b.slice(off, Math.min(off + CH, size)));
          })();
        }).catch(function(e){ fail(e && e.message ? e.message : e); });
      }catch(e){ fail('script'); }
    })(__URL__, __TOKEN__);
    """;

    public static void Request(Android.Webkit.WebView view, string blobUrl, string fileName, string mime)
    {
        if (!blobUrl.StartsWith("blob:", StringComparison.OrdinalIgnoreCase) || blobUrl.Length > 2048) return;
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var t = new Transfer
        {
            FileName = fileName, Mime = mime,
            Path = System.IO.Path.Combine(DownloadService.BlobCacheDir, token + ".part"),
            Deadline = System.Environment.TickCount64 + 15 * 60 * 1000
        };
        Active[token] = t;
        var js = Script
            .Replace("__URL__", System.Text.Json.JsonSerializer.Serialize(blobUrl))
            .Replace("__TOKEN__", System.Text.Json.JsonSerializer.Serialize(token));
        AppToast.Show("Preparing download…", ToastKind.Info);
        view.Post(() => { try { view.EvaluateJavascript(js, null); } catch { Abort(token, "The page could not be read."); } });
    }

    static Transfer? Find(string? token)
    {
        if (string.IsNullOrEmpty(token) || !Active.TryGetValue(token, out var t)) return null;
        if (System.Environment.TickCount64 > t.Deadline) { Abort(token, null); return null; }
        return t;
    }

    static void Abort(string token, string? message)
    {
        if (Active.TryRemove(token, out var t))
        {
            try { t.Out?.Dispose(); } catch { }
            try { if (File.Exists(t.Path)) File.Delete(t.Path); } catch { }
            if (message != null) AppToast.Show(message, ToastKind.Error);
        }
    }

    [JavascriptInterface, Export("begin")]
    public void Begin(string? token, string? size, string? mime)
    {
        var t = Find(token);
        if (t == null || t.Out != null) return;
        if (!long.TryParse(size, out var n) || n < 0 || n > MaxBytes) { Abort(token!, "This file is too large to save from the page."); return; }
        try
        {
            t.Expected = n;
            if (!string.IsNullOrWhiteSpace(mime)) t.Mime = mime.Split(';')[0].Trim().ToLowerInvariant();
            if (System.IO.Path.GetExtension(t.FileName).Length == 0 || t.FileName.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
            {
                var e = DownloadService.ExtFromMime(t.Mime);
                if (e.Length > 0) t.FileName = System.IO.Path.GetFileNameWithoutExtension(t.FileName) + e;
            }
            t.Out = new FileStream(t.Path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920);
        }
        catch { Abort(token!, "Could not prepare the download."); }
    }

    [JavascriptInterface, Export("chunk")]
    public void Chunk(string? token, string? base64)
    {
        var t = Find(token);
        if (t?.Out == null || base64 == null || base64.Length > MaxChunkChars) { if (token != null && t != null) Abort(token, "The download data was not valid."); return; }
        try
        {
            var bytes = Convert.FromBase64String(base64);
            if (t.Written + bytes.Length > Math.Min(MaxBytes, t.Expected)) { Abort(token!, "The download data did not match its size."); return; }
            t.Out.Write(bytes, 0, bytes.Length);
            t.Written += bytes.Length;
        }
        catch { Abort(token!, "The download data was not valid."); }
    }

    [JavascriptInterface, Export("end")]
    public void End(string? token)
    {
        var t = Find(token);
        if (t?.Out == null) return;
        try
        {
            t.Out.Flush(); t.Out.Dispose(); t.Out = null;
            if (t.Written != t.Expected) { Abort(token!, "The download was incomplete. Try again."); return; }
        }
        catch { Abort(token!, "Could not save the download."); return; }
        Active.TryRemove(token!, out _);
        Hand(t.Path, t.FileName, t.Mime);
    }

    [JavascriptInterface, Export("fail")]
    public void Fail(string? token, string? reason)
    {
        if (Find(token) != null) Abort(token!, "Could not read this download from the page.");
    }

    internal static void Hand(string path, string fileName, string mime)
    {
        var i = new Intent(Platform.AppContext, typeof(DownloadService));
        i.PutExtra("local", path);
        i.PutExtra("fn", fileName);
        i.PutExtra("mime", string.IsNullOrEmpty(mime) ? "application/octet-stream" : mime);
        i.PutExtra("t", System.IO.Path.GetFileNameWithoutExtension(fileName));
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            var started = false;
            try { started = await DownloadService.LaunchAsync(i); } catch { }
            if (!started) { try { File.Delete(path); } catch { } }
        });
    }
}

class Sniffer : WebViewClient
{
    public string BridgeToken { get; }
    public Sniffer(string bridgeToken) => BridgeToken = bridgeToken;
    public Action<string>? Found;
    public Action<string>? Navigated;
    public Action<string, string>? Finished;
    public Action<string, string>? Visited;
    public string Page = "";
    public string PageHost => Uri.TryCreate(Page, UriKind.Absolute, out var u) ? u.Host : "";

    internal static readonly string[] AdDomains =
    {
        "doubleclick.net", "googlesyndication.com", "googleadservices.com", "adservice.google.com", "adnxs.com",
        "taboola.com", "outbrain.com", "popads.net", "exoclick.com", "juicyads.com", "pubmatic.com",
        "rubiconproject.com", "criteo.com", "amazon-adsystem.com", "moatads.com", "2mdn.net"
    };

    static readonly string[] AdHostWords = { "propellerads", "adsterra", "clickadu", "popunder", "popcash" };

    static readonly string[] YtAdPaths = { "/api/stats/ads", "/pagead/", "/ptracking", "/get_midroll_info" };
    static readonly string[] Media = { ".mp4", ".m3u8", ".mpd", ".webm", ".mov", ".m4v", ".mkv" };
    static readonly string[] TrackerDomains =
    {
        "google-analytics.com", "googletagmanager.com", "hotjar.com", "segment.io", "mixpanel.com", "amplitude.com",
        "clarity.ms", "scorecardresearch.com", "quantserve.com", "doubleverify.com", "newrelic.com", "sentry.io"
    };

    internal static bool HostIn(string host, string[] domains)
    {
        foreach (var d in domains)
            if (host.Equals(d, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    internal static bool HostHasWord(string host) => AdHostWords.Any(w => host.Contains(w, StringComparison.OrdinalIgnoreCase));
    public static long BlockedPopups;

    public static long BlockedRequests;
    public static long BlockedTrackers;
    public static long BlockedAds;
    public long TabTotalRequests;
    public long TabBlockedRequests;
    public long TabBlockedTrackers;
    public long TabBlockedAds;

    static string Root(string h) { var p = h.Split('.'); return p.Length <= 2 ? h : string.Join('.', p[^2..]); }

    const string VisJs = "(function(){try{Object.defineProperty(document,'hidden',{get:function(){return false}});Object.defineProperty(document,'visibilityState',{get:function(){return 'visible'}});document.addEventListener('visibilitychange',function(e){e.stopImmediatePropagation()},true);window.addEventListener('blur',function(e){e.stopImmediatePropagation()},true);}catch(e){}})();";

    public override void DoUpdateVisitedHistory(Android.Webkit.WebView? view, string? url, bool isReload)
    {
        base.DoUpdateVisitedHistory(view, url, isReload);
        if (url != null)
        {
            Page = url;
            Navigated?.Invoke(url);
            Visited?.Invoke(url, view?.Title ?? "");
        }
    }

    public override void OnPageStarted(Android.Webkit.WebView? view, string? url, Bitmap? favicon)
    {
        if (url != null && url.Contains("youtube.com")) { view?.EvaluateJavascript(AdBlock.YtAdJs, null); view?.EvaluateJavascript(VisJs, null); }
        else if (view != null && DataSaver.Active && url != null && url.StartsWith("http", StringComparison.Ordinal)) view.EvaluateJavascript(DataSaver.PageJs, null);
        if (view != null && url != null && Uri.TryCreate(url, UriKind.Absolute, out var started) && started.Scheme.StartsWith("http", StringComparison.Ordinal))
        {
            SiteRules.ApplyTo(view, started.Host);
            if (MediaSniff.Wanted(started.Host)) view.EvaluateJavascript(MediaSniff.ScriptFor(BridgeToken), null);
            if (SiteRules.Get(started.Host).Fingerprint) view.EvaluateJavascript(SiteRules.FingerprintJs, null);
        }
        Page = url ?? Page;
        if (url != null) Navigated?.Invoke(url);

        if (url != null && url.StartsWith("http", StringComparison.Ordinal)) Visited?.Invoke(url, view?.Title ?? "");
        base.OnPageStarted(view, url, favicon);
    }

    static long _lastSslWarning;
    public override void OnReceivedSslError(Android.Webkit.WebView? view, Android.Webkit.SslErrorHandler? handler, Android.Net.Http.SslError? error)
    {
        try { handler?.Cancel(); } catch { }
        var now = System.Environment.TickCount64;
        if (now - System.Threading.Interlocked.Read(ref _lastSslWarning) < 4000) return;
        System.Threading.Interlocked.Exchange(ref _lastSslWarning, now);
        var host = Uri.TryCreate(view?.Url, UriKind.Absolute, out var current) ? current.Host : "this website";
        MainThread.BeginInvokeOnMainThread(() => AppToast.Show("Blocked an invalid or untrusted security certificate for " + host + ".", ToastKind.Warning));
    }

    public override void OnReceivedError(Android.Webkit.WebView? view, IWebResourceRequest? request, WebResourceError? error)
    {
        base.OnReceivedError(view, request, error);
        if (view == null || request == null || !request.IsForMainFrame) return;
        var url = request.Url?.ToString() ?? "";
        if (!url.StartsWith("http", StringComparison.Ordinal)) return;
        var reason = error?.Description?.ToString() ?? "";
        if (reason.Contains("ERR_ABORTED", StringComparison.Ordinal) || reason.Contains("ERR_UNKNOWN_URL_SCHEME", StringComparison.Ordinal)) return;
        var host = System.Net.WebUtility.HtmlEncode(request.Url?.Host ?? "this page");
        var detail = System.Net.WebUtility.HtmlEncode(reason.Length > 0 ? reason : "The page could not be loaded.");
        var html = "<html><head><meta name='viewport' content='width=device-width,initial-scale=1'><title>" + host + "</title>" +
            "<style>body{font-family:sans-serif;margin:0;padding:48px 24px;text-align:center;background:#fff;color:#22202a}" +
            "@media(prefers-color-scheme:dark){body{background:#17151f;color:#f3eff8}}p{color:#7d8494;line-height:1.5}</style></head>" +
            "<body><h2>Can’t open " + host + "</h2><p>" + detail + "</p><p>Check your connection, then pull down to reload.</p></body></html>";
        view.LoadDataWithBaseURL(url, html, "text/html", "utf-8", url);
    }

    public override void OnPageFinished(Android.Webkit.WebView? view, string? url)
    {
        base.OnPageFinished(view, url);
        if (url != null && url.Contains("youtube.com")) view?.EvaluateJavascript(VisJs, null);
        var host = Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : "";
        if (AdBlock.Active(host))
        {
            view?.EvaluateJavascript(AdBlock.Js, null);
            var cosmeticJs = AdBlock.CosmeticJsFor(host);
            if (cosmeticJs.Length > 0) view?.EvaluateJavascript(cosmeticJs, null);
        }
        if (view != null && MediaSniff.Wanted(host)) view.EvaluateJavascript(MediaSniff.ScriptFor(BridgeToken), null);
        if (view != null && Preferences.Get("browser_force_select", true)) view.EvaluateJavascript(MediaSniff.SelectJs, null);
        var hideJs = SiteRules.HiddenJs(host);
        if (view != null && hideJs.Length > 0)
        {
            view.EvaluateJavascript(hideJs, null);

            _ = Task.Delay(1500).ContinueWith(_ => MainThread.BeginInvokeOnMainThread(() => { try { view.EvaluateJavascript(hideJs, null); } catch { } }));
        }
        if (url != null) Finished?.Invoke(url, view?.Title ?? "");
    }

    long _gestureUntil;

    public override bool ShouldOverrideUrlLoading(Android.Webkit.WebView? view, IWebResourceRequest? r)
    {
        var u = r?.Url;
        if (u == null || r == null) return false;
        var scheme = u.Scheme ?? "";
        if (view != null && r.IsForMainFrame && (scheme == "http" || scheme == "https") && !string.IsNullOrEmpty(u.Host)) SiteRules.ApplyTo(view, u.Host);

        if (scheme == "http" || scheme == "https")
        {
            var raw = u.ToString() ?? "";
            if (string.IsNullOrWhiteSpace(u.Host) || !string.IsNullOrEmpty(u.UserInfo) ||
                raw.Any(c => char.IsControl(c)) || !Uri.TryCreate(raw, UriKind.Absolute, out var safeUri) ||
                (safeUri.Scheme != Uri.UriSchemeHttp && safeUri.Scheme != Uri.UriSchemeHttps))
                return true;
        }

        if (scheme == "http" && PrivacyPolicy.HttpsOnly)
        {
            var secureUrl = PrivacyPolicy.UpgradeHttpUrl(u.ToString());
            if (!string.Equals(secureUrl, u.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                try { view?.StopLoading(); view?.LoadUrl(secureUrl); } catch { }
                return true;
            }
        }

        if (view != null && r.IsForMainFrame && (scheme == "http" || scheme == "https") &&
            string.Equals(r.Method, "GET", StringComparison.OrdinalIgnoreCase))
        {
            var original = u.ToString() ?? "";
            var cleaned = PrivacyPolicy.StripTracking(original);
            if (!string.Equals(cleaned, original, StringComparison.Ordinal))
            {
                try { view.StopLoading(); view.LoadUrl(cleaned); } catch { }
                return true;
            }
        }
        if (scheme == "blob") return false;
        if (scheme != "http" && scheme != "https")
        {
            if (r.HasGesture && PopupGate.IsAppScheme(scheme))
            {
                try
                {
                    var open = new Android.Content.Intent(Android.Content.Intent.ActionView, u);
                    open.AddFlags(Android.Content.ActivityFlags.NewTask);
                    Platform.AppContext.StartActivity(open);
                }
                catch { }
            }
            return true;
        }
        if (r.HasGesture) { System.Threading.Interlocked.Exchange(ref _gestureUntil, System.Environment.TickCount64 + 15000); return false; }
        if (!AdBlock.Active(PageHost)) return false;
        var host = u.Host ?? "";

        if (AdBlock.IsThirdParty(PageHost, host) && (HostIn(host, AdDomains) || HostHasWord(host)))
        {
            System.Threading.Interlocked.Increment(ref BlockedPopups);
            return true;
        }

        if (AdBlock.LooksLikeDownload(u.Path) || AdBlock.IsFileHost(host)) return false;

        if (r.IsRedirect && System.Environment.TickCount64 < System.Threading.Interlocked.Read(ref _gestureUntil)) return false;

        var blocked = AdBlock.IsBlockedFor(PageHost, host);
        if (blocked)
        {
            System.Threading.Interlocked.Increment(ref BlockedPopups);
            BlockChrome.RedirectBlocked(host);
        }
        return blocked;
    }

    static FilterRuleEngine.ResourceKind GetResourceKind(Android.Net.Uri? uri, string path, System.Collections.Generic.IDictionary<string, string>? headers)
    {
        string Header(string name) => headers != null && headers.TryGetValue(name, out var value) ? value ?? "" : "";
        var dest = Header("Sec-Fetch-Dest").ToLowerInvariant();
        var accept = Header("Accept").ToLowerInvariant();
        var mode = Header("Sec-Fetch-Mode").ToLowerInvariant();
        if (uri?.Scheme is "ws" or "wss") return FilterRuleEngine.ResourceKind.WebSocket;
        if (dest == "script" || path.EndsWith(".js", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".mjs", StringComparison.OrdinalIgnoreCase)) return FilterRuleEngine.ResourceKind.Script;
        if (dest == "image" || accept.Contains("image/")) return FilterRuleEngine.ResourceKind.Image;
        if (dest == "style" || accept.Contains("text/css")) return FilterRuleEngine.ResourceKind.Stylesheet;
        if (dest == "font" || path.EndsWith(".woff", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".woff2", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase)) return FilterRuleEngine.ResourceKind.Font;
        if (dest == "video" || dest == "audio" || accept.Contains("video/") || accept.Contains("audio/") || path.Contains("/videoplayback", StringComparison.OrdinalIgnoreCase)) return FilterRuleEngine.ResourceKind.Media;
        if (dest == "object" || dest == "embed") return FilterRuleEngine.ResourceKind.Object;
        if (dest == "iframe" || dest == "frame" || dest == "document") return FilterRuleEngine.ResourceKind.Subdocument;
        if (mode == "cors" || mode == "same-origin" || dest == "empty") return FilterRuleEngine.ResourceKind.XmlHttpRequest;
        return FilterRuleEngine.ResourceKind.Other;
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _decisions = new();
    static int _decisionVersion = -1;

    public override WebResourceResponse? ShouldInterceptRequest(Android.Webkit.WebView? view, IWebResourceRequest? request)
    {
        var uri = request?.Url;
        var u = uri?.ToString() ?? "";

        if (request != null && !request.IsForMainFrame)
            System.Threading.Interlocked.Increment(ref TabTotalRequests);
        if (request != null && !request.IsForMainFrame && AdBlock.Active(PageHost))
        {
            bool shouldBlock, isTracker;
            if (_decisionVersion != AdBlock.Version) { _decisions.Clear(); _decisionVersion = AdBlock.Version; }
            var cacheKey = PageHost + "\n" + u;
            if (_decisions.TryGetValue(cacheKey, out var cachedDecision))
            {
                shouldBlock = cachedDecision != 0;
                isTracker = cachedDecision == 2;
            }
            else
            {
                var host = uri?.Host ?? "";

                var siteAllowed = AdBlock.IsSiteRequestAllowed(PageHost, host);
                var adPath = uri?.Path?.ToLowerInvariant() ?? "";
                var adRequestHeaders = request.RequestHeaders;
                var fetchDest = adRequestHeaders != null && adRequestHeaders.TryGetValue("Sec-Fetch-Dest", out var destValue) ? destValue ?? "" : "";
                var acceptHeader = adRequestHeaders != null && adRequestHeaders.TryGetValue("Accept", out var adAcceptValue) ? adAcceptValue ?? "" : "";
                var mediaRequest = Media.Any(x => adPath.EndsWith(x, StringComparison.OrdinalIgnoreCase)) ||
                    adPath.Contains("/videoplayback", StringComparison.OrdinalIgnoreCase) ||
                    adPath.Contains("/manifest", StringComparison.OrdinalIgnoreCase) ||
                    adPath.Contains("/segment", StringComparison.OrdinalIgnoreCase) ||
                    fetchDest.Equals("video", StringComparison.OrdinalIgnoreCase) ||
                    acceptHeader.Contains("video/", StringComparison.OrdinalIgnoreCase);
                var thirdParty = AdBlock.IsThirdParty(PageHost, host);
                var downloadShaped = AdBlock.LooksLikeDownload(adPath);
                var fileHost = AdBlock.IsFileHost(host);
                var resourceKind = GetResourceKind(uri, adPath, adRequestHeaders);
                FilterRuleEngine.FilterMatch? filterDecision = (!downloadShaped && !fileHost)
                    ? AdBlock.EvaluateRequest(Page, u, resourceKind)
                    : null;
                var hostBlocked = thirdParty && AdBlock.IsBlocked(host);
                var adMatch = thirdParty && (HostIn(host, AdDomains) || HostHasWord(host) || adPath.Contains("adsbygoogle", StringComparison.Ordinal));
                var youtubeAd = HostIn(host, new[] { "youtube.com" }) && YtAdPaths.Any(x => adPath.StartsWith(x, StringComparison.Ordinal));
                var trackerMatch = thirdParty && HostIn(host, TrackerDomains);

                shouldBlock = !siteAllowed && (filterDecision?.Blocked == true || (filterDecision == null && !mediaRequest && !downloadShaped && !fileHost && (hostBlocked || adMatch || youtubeAd || trackerMatch)));
                isTracker = filterDecision?.Tracker == true || trackerMatch;
                if (_decisions.Count > 6000) _decisions.Clear();
                _decisions[cacheKey] = (byte)(!shouldBlock ? 0 : isTracker ? 2 : 1);
            }
            if (shouldBlock)
            {
                System.Threading.Interlocked.Increment(ref BlockedRequests);
                System.Threading.Interlocked.Increment(ref TabBlockedRequests);
                if (isTracker)
                {
                    System.Threading.Interlocked.Increment(ref BlockedTrackers);
                    System.Threading.Interlocked.Increment(ref TabBlockedTrackers);
                }
                else
                {
                    System.Threading.Interlocked.Increment(ref BlockedAds);
                    System.Threading.Interlocked.Increment(ref TabBlockedAds);
                }
                return new WebResourceResponse("text/plain", "utf-8", new MemoryStream());
            }
        }
        var mediaPath = uri?.Path?.ToLowerInvariant() ?? "";
        var mediaRequestHeaders = request?.RequestHeaders;
        var accept = mediaRequestHeaders != null && mediaRequestHeaders.TryGetValue("Accept", out var mediaAcceptValue) ? mediaAcceptValue ?? "" : "";
        var destHeader = mediaRequestHeaders != null && mediaRequestHeaders.TryGetValue("Sec-Fetch-Dest", out var destVal) ? destVal ?? "" : "";
        var mediaCandidate = Media.Any(x => mediaPath.EndsWith(x, StringComparison.OrdinalIgnoreCase)) ||
            destHeader.Equals("video", StringComparison.OrdinalIgnoreCase) ||
            mediaPath.Contains("/videoplayback", StringComparison.OrdinalIgnoreCase) ||
            mediaPath.Contains("/video/", StringComparison.OrdinalIgnoreCase) ||
            accept.Contains("video/", StringComparison.OrdinalIgnoreCase);
        if (mediaCandidate && !u.Contains("thumbnail", StringComparison.OrdinalIgnoreCase) &&
            !u.Contains("preview", StringComparison.OrdinalIgnoreCase) && !u.Contains("sprite", StringComparison.OrdinalIgnoreCase)) Found?.Invoke(u);
        return base.ShouldInterceptRequest(view, request);
    }
}

class JsCb : Java.Lang.Object, Android.Webkit.IValueCallback
{
    readonly Action<string?> _a;
    public JsCb(Action<string?> a) { _a = a; }
    public void OnReceiveValue(Java.Lang.Object? v) => _a(v?.ToString()?.Trim('"'));
}
