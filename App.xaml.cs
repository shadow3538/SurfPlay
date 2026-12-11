using System.Text.RegularExpressions;
using YoutubeExplode.Playlists;
using YoutubeExplode.Videos;

namespace SurfPlay;

public partial class App : Application
{
    public static MainShell? Tabs;
    public static DownloadTab? Home;
    public static BrowserPage? BrowserPage;
    public static Page? Host => Tabs?.CurrentPage;
    static bool ShellShown, _draining;
    static DateTime _lastShare = DateTime.MinValue;

    public App()
    {
        InitializeComponent();
        DownloadRepository.LoadOnce();
        if (!Preferences.ContainsKey("theme_setup_done"))
        {
            var existingInstall = Preferences.ContainsKey("theme") || Preferences.ContainsKey("browser_session_v1") || Preferences.ContainsKey(ThemePalette.AccentKey);
            Preferences.Set("theme_setup_done", existingInstall);
        }
        AdBlock.Enabled = Preferences.Get("adblock", true);
        ApplyTheme();
        if (Application.Current != null) Application.Current.RequestedThemeChanged += (_, _) => ThemePalette.Apply();
        _ = Task.Run(async () => await FilterListManager.InitializeAsync());
        IncomingLinks.Received += () => MainThread.BeginInvokeOnMainThread(Drain);
    }

    public static void ApplyTheme()
    {
        // The saved preference is the single source of truth. Set UserAppTheme only when it
        // changes; RequestedThemeChanged then triggers the (coalesced) palette apply, so no
        // timed re-apply is needed and the UI never shows an intermediate wrong theme.
        var target = Preferences.Get("theme", 0) switch { 1 => AppTheme.Light, 2 => AppTheme.Dark, _ => AppTheme.Unspecified };
        if (Application.Current != null && Application.Current.UserAppTheme != target)
            Application.Current.UserAppTheme = target;
        ThemePalette.Apply();
    }

    static void BuildTabs()
    {
        Tabs = new MainShell();
        Home = null;
        BrowserPage = Tabs.BrowserPage;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var w = new Window(new SplashPage());
        w.Stopped += (_, _) =>
        {
            PlaybackState.AppStopped();
            PlaybackService.AppVisible = false;
            PlaybackService.SetVideo(false);
            BrowserPage?.OnAppStopped();
        };
        w.Resumed += async (_, _) => { PlaybackState.AppResumed(); PlaybackService.AppVisible = true; PlaybackService.SetVideo(true); BrowserPage?.OnAppResumed(); PlayerSurface.ReattachAll(); _ = Task.Run(Yt.Warm); _ = UpdateChecker.CheckAsync(false); await CheckClip(); };
        _ = StartAsync(w);
        return w;
    }

    static async Task StartAsync(Window w)
    {
        var quick = IncomingLinks.HasPending || _pendingOpenPlayer || _pendingOpenDownloads || !Preferences.Get("intro_animation", false);
        var splash = w.Page as SplashPage;
        _ = Task.Run(Yt.Warm);

        await Task.Delay(90);
        BuildTabs();
        Tabs!.EnsureBrowserPage();
        if (!quick && splash != null) await splash.IntroAsync();
        if (!quick && splash != null) await splash.WelcomeAsync();

        Tabs!.Opacity = 0;
        w.Page = Tabs;
        await Task.Delay(260);
        _ = Tabs.FadeTo(1, 140, Easing.CubicOut);
        ShellShown = true;
        Drain();
        NavigationService.PrewarmNavigation();
        _ = Task.Run(SecureData.Warm);
        _ = Task.Delay(6000).ContinueWith(_ => { UpdateChecker.ShowPending(); _ = UpdateChecker.CheckAsync(false); });
        _ = Task.Delay(8000).ContinueWith(_ =>
        {
            try { Store.PruneExpiredHistory(); } catch { }
            try { CacheManager.StartupMaintenance(); } catch { }
        });
        if (_pendingOpenPlayer) { _pendingOpenPlayer = false; _ = OpenPlayingMedia(); }
        if (_pendingOpenDownloads) { _pendingOpenDownloads = false; _ = OpenDownloadsFromNotification(); }
    }

    static bool _pendingOpenPlayer, _pendingOpenDownloads;

    static bool _openingPlayer;

    public static async Task OpenPlayingMedia()
    {
        if (!ShellShown || Tabs == null) { _pendingOpenPlayer = true; return; }
        if (_openingPlayer) return;
        _openingPlayer = true;
        try { await OpenPlayingMediaCore(); }
        finally { _openingPlayer = false; }
    }

    static async Task OpenPlayingMediaCore()
    {
        if (Tabs == null) return;
        var id = PlaybackService.Player?.CurrentMediaItem?.MediaId ?? "";
        if (id.StartsWith("yt:", StringComparison.Ordinal))
        {
            if (await YtPlayerPage.RestoreFloatingAsync()) return;

            if (Tabs.Navigation.ModalStack.Any(m => m is YtPlayerPage))
            {
                while (Tabs.Navigation.ModalStack.Count > 0 && Tabs.Navigation.ModalStack[^1] is not YtPlayerPage)
                {
                    try { await Tabs.Navigation.PopModalAsync(false); } catch { break; }
                }
                return;
            }
            if (await YtPlayerPage.OpenCurrentPlaybackAsync()) return;
            return;
        }
        if (id.StartsWith("bg", StringComparison.Ordinal))
        {
            await NavigationService.CloseModals();
            BrowserPage?.ShowPlayingTab();
        }
    }

    public static async Task OpenDownloadsFromNotification()
    {
        if (!ShellShown || Tabs == null) { _pendingOpenDownloads = true; return; }
        await NavigationService.CloseModals();
        await NavigationService.OpenDownloads();
    }

    public static void OpenInBrowser(string url)
    {
        if (Tabs == null) return;
        var browser = (Tabs as MainShell)?.EnsureBrowserPage();
        if (browser == null) return;
        if (Home != null && Tabs.Navigation.ModalStack.Contains(Home)) _ = NavigationService.Go(Destination.Browser);
        browser.Navigate(url);
    }

    public static async Task HandleLink(string text)
    {
        var m = Regex.Match(text, @"https?://\S+");
        if (!m.Success || Tabs == null || BrowserPage == null) return;
        var url = m.Value;
        if ((url.Contains("list=PL", StringComparison.OrdinalIgnoreCase) || url.Contains("/playlist", StringComparison.OrdinalIgnoreCase)) && PlaylistId.TryParse(url) != null)
        {
            await NavigationService.Go(Destination.Browser);
            OpenInBrowser(url);
            return;
        }
        var vid = VideoId.TryParse(url);
        if (vid == null) { OpenInBrowser(url); return; }
        try { await DownloadSheet.Show(vid.Value.Value, null, url, BrowserPage?.IsCurrentTabIncognito == true); }
        catch (Exception ex)
        {
            var host = (Page?)BrowserPage ?? Home;
            if (host != null) await PremiumDialog.InfoAsync(host, "Link failed", ex.Message);
            else AppToast.Show("Link failed: " + ex.Message, ToastKind.Error);
        }
    }

    static async void Drain()
    {
        if (!ShellShown || _draining || Tabs == null || BrowserPage == null) return;
        _draining = true;
        try
        {
            var first = true;
            while (IncomingLinks.TryTake(out var url))
            {
                _lastShare = DateTime.UtcNow;
                _lastClip = url;
                await OpenSharedLink(url, !first);
                first = false;
            }
        }
        catch { }
        finally { _draining = false; }
        if (IncomingLinks.HasPending) Drain();
    }

    static async Task OpenSharedLink(string url, bool preferNewTab)
    {
        if (Tabs == null || BrowserPage == null) return;
        // Shared single video links go straight to the compact download sheet instead of the
        // browser; everything else (normal sites, VIEW intents, playlists) opens as before.
        var shared = IncomingLinks.TakeShared(url);
        if (shared && VideoId.TryParse(url) != null
            && !url.Contains("list=PL", StringComparison.OrdinalIgnoreCase)
            && !url.Contains("/playlist", StringComparison.OrdinalIgnoreCase))
        {
            await HandleLink(url);
            return;
        }
        // Shared direct media files (.mp4/.webm/.m3u8/.mp3 ...) get a download picker too.
        if (shared && SurfPlay.BrowserPage.LooksLikeDirectMedia(url))
        {
            await NavigationService.Go(Destination.Browser);
            await BrowserPage.OfferSharedMedia(url);
            return;
        }
        await NavigationService.Go(Destination.Browser);
        if (shared) await BrowserPage.OpenSharedPage(url);
        else await BrowserPage.OpenExternal(url, preferNewTab);
    }

    static string _lastClip = "";

    static async Task CheckClip()
    {
        try
        {
            if (!Preferences.Get("clip_watch", false)) return;
            if (Tabs == null || BrowserPage == null) return;
            if (IncomingLinks.HasPending || DateTime.UtcNow - _lastShare < TimeSpan.FromSeconds(5)) return;
            var t = await Clipboard.Default.GetTextAsync();
            if (string.IsNullOrWhiteSpace(t) || t == _lastClip) return;
            var m = Regex.Match(t, @"https?://\S+");
            if (!m.Success || (VideoId.TryParse(m.Value) == null && !m.Value.Contains("list=PL"))) return;
            _lastClip = t;
            if (await PremiumDialog.ConfirmAsync(BrowserPage, "Link detected", "Show download options for the YouTube link in the clipboard?", "Show", "No")) await HandleLink(m.Value);
        }
        catch { }
    }

    public static Task DownloadStarted(string what)
    {
        AppToast.Banner("Download started", what, ToastKind.Info, () => _ = NavigationService.OpenDownloads());
        return Task.CompletedTask;
    }

    public static bool HandleBack(Page? current = null)
    {
        if (BlockChrome.ExitFullscreen()) return true;
        if (Tabs == null || BrowserPage == null) return false;
        if (Tabs.Navigation.ModalStack.Count > 0)
        {
            if (Tabs.Navigation.ModalStack[^1] is YtPlayerPage playerPage) { _ = playerPage.MinimizeAsync(); return true; }
            _ = Tabs.Navigation.PopModalAsync(); return true;
        }
        if (Tabs.CurrentPage == BrowserPage)
        {
            if (BrowserPage!.TryBack()) return true;
            if (!BrowserPage.IsOnStartPage) { BrowserPage.ShowStartPage(); return true; }
        }
        return false;
    }
}
