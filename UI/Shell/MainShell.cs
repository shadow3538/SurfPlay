namespace SurfPlay;

/// <summary>
/// The browser is the single root page. NavigationPage supplies the existing
/// modal/navigation stack without adding a second native bottom tab bar.
/// </summary>
public sealed class MainShell : NavigationPage
{
    DownloadTab? _homePage;
    readonly BrowserPage _browserPage;

    public DownloadTab HomePage => _homePage ??= new DownloadTab
    {
        Title = "Media Hub",
        BackgroundColor = SurfPlayDesign.Page
    };

    public BrowserPage BrowserPage => _browserPage;

    public MainShell() : this(CreateBrowserPage()) { }

    MainShell(BrowserPage browserPage) : base(browserPage)
    {
        _browserPage = browserPage;
        NavigationPage.SetHasNavigationBar(browserPage, false);
        BarBackgroundColor = Colors.Transparent;
        BarTextColor = Colors.Transparent;
    }

    static BrowserPage CreateBrowserPage() => new()
    {
        Title = "Browser",
        BackgroundColor = SurfPlayDesign.Page
    };

    public BrowserPage EnsureBrowserPage()
    {
        if (!MainThread.IsMainThread)
            return MainThread.InvokeOnMainThreadAsync(EnsureBrowserPage).GetAwaiter().GetResult();

        App.BrowserPage = _browserPage;
        return _browserPage;
    }

    public void Show(Destination destination)
    {
        // Browser is always the root page. Secondary destinations are opened
        // through NavigationService as modal pages/sheets.
    }
}
