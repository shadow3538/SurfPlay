namespace SurfPlay;

public static class NavigationService
{
    static MainShell? Shell => App.Tabs as MainShell;
    static SettingsPage? _settingsPage;

    public static Destination? Current
    {
        get
        {
            var s = Shell;
            if (s == null) return null;
            if (App.Home != null && App.Tabs?.Navigation.ModalStack.Contains(App.Home) == true) return Destination.Home;
            var p = s.CurrentPage;
            if (p == s.BrowserPage) return Destination.Browser;
            return null;
        }
    }

    public static async Task CloseModals()
    {
        var nav = App.Tabs?.Navigation;
        if (nav == null) return;
        for (var i = 0; i < 8 && nav.ModalStack.Count > 0; i++)
        {
            try
            {
                var before = nav.ModalStack.Count;

                if (nav.ModalStack[^1] is YtPlayerPage player)
                {
                    await player.MinimizeAsync();
                    if (nav.ModalStack.Count < before) continue;
                }
                await nav.PopModalAsync(false);
            }
            catch { break; }
        }
    }

    public static async Task Go(Destination destination)
    {
        if (destination == Destination.Home) { await OpenMediaHub(); return; }
        var shell = Shell;
        if (shell == null) return;
        await CloseModals();
        shell.Show(Destination.Browser);
    }

    public static async Task OpenMediaHub()
    {
        var shell = Shell;
        var nav = App.Tabs?.Navigation;
        if (nav == null || shell == null) return;
        var home = App.Home ?? shell.HomePage;
        App.Home = home;
        if (nav.ModalStack.Contains(home)) return;
        await CloseModals();
        await nav.PushModalAsync(home, false);
    }

    public static void PrewarmNavigation() => PageWarmupManager.StartAfterFirstFrame();

    internal static void PrewarmSettingsCore()
    {
        try { _settingsPage ??= new SettingsPage(true); } catch { }
    }

    public static async Task OpenSettings()
    {
        var nav = App.Tabs?.Navigation;
        if (nav == null) return;

        PageWarmupManager.Prioritize(PageWarmupManager.Target.Settings);
        if (nav.ModalStack.LastOrDefault() is SettingsPage) return;
        await CloseModals();
        _settingsPage ??= new SettingsPage(true);
        await nav.PushModalAsync(_settingsPage, false);
    }

    public static async Task OpenDownloads()
    {
        var nav = App.Tabs?.Navigation;
        if (nav == null) return;
        await nav.PushModalAsync(new DownloadsPage(false));
    }

    public static async Task OpenFiles()
    {
        var nav = App.Tabs?.Navigation;
        if (nav == null) return;
        await nav.PushModalAsync(new FilesTab(true));
    }

    public static async Task OpenAbout()
    {
        var nav = App.Tabs?.Navigation;
        if (nav == null) return;
        await nav.PushModalAsync(new AboutPage());
    }

    public static async Task OpenIncognitoTab()
    {
        await Go(Destination.Browser);
        if (App.BrowserPage != null) await App.BrowserPage.OpenNewTab(true);
    }

    public static async Task OpenHistory()
    {
        var nav = App.Tabs?.Navigation;
        if (nav == null) return;
        await CloseModals();
        await nav.PushModalAsync(new BrowserHistoryPage());
    }

    public static Task OpenBookmarks() =>
        App.BrowserPage?.ShowBookmarks() ?? Task.CompletedTask;
}
