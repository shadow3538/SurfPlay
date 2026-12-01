namespace SurfPlay;

public static class BrowserProxy
{
    public static bool Active =>
        PlaybackService.AppVisible && PlaybackService.BrowserMode && PlayerManager.IsBrowserSession && (App.BrowserPage?.HasWebPlayback ?? false);

    public static void SetPlaying(bool play) => MainThread.BeginInvokeOnMainThread(() => App.BrowserPage?.WebSetPlaying(play));
    public static void Next() => MainThread.BeginInvokeOnMainThread(() => App.BrowserPage?.WebStep(true));
    public static void Previous() => MainThread.BeginInvokeOnMainThread(() => App.BrowserPage?.WebStep(false));
}
