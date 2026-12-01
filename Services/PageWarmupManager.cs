namespace SurfPlay;

public static class PageWarmupManager
{
    public enum Target { Home, Browser, Settings }

    static readonly object Gate = new();
    static bool _started;
    static bool _browserReady;
    static bool _settingsReady;
    static bool _running;
    static Target? _priority;

    public static void StartAfterFirstFrame()
    {
        lock (Gate)
        {
            if (_started) return;
            _started = true;
        }

        _ = WarmSequenceAsync();
    }

    public static void Prioritize(Target target)
    {
        if (target == Target.Home) return;
        lock (Gate) _priority = target;
        if (MainThread.IsMainThread) Ensure(target);
        else MainThread.BeginInvokeOnMainThread(() => Ensure(target));
    }

    static async Task WarmSequenceAsync()
    {
        lock (Gate)
        {
            if (_running) return;
            _running = true;
        }
        try
        {
            await Task.Delay(180);
            await MainThread.InvokeOnMainThreadAsync(() => Ensure(Target.Browser));
            await Task.Delay(180);
            await MainThread.InvokeOnMainThreadAsync(() => Ensure(Target.Settings));
        }
        catch {   }
        finally { lock (Gate) _running = false; }
    }

    static void Ensure(Target target)
    {
        if (!MainThread.IsMainThread)
        {
            MainThread.BeginInvokeOnMainThread(() => Ensure(target));
            return;
        }

        if (target == Target.Browser)
        {
            lock (Gate) if (_browserReady) return;
            var shell = App.Tabs as MainShell;
            shell?.EnsureBrowserPage();
            lock (Gate) _browserReady = shell?.BrowserPage != null;
            return;
        }

        if (target == Target.Settings)
        {
            lock (Gate) if (_settingsReady) return;
            NavigationService.PrewarmSettingsCore();
            lock (Gate) _settingsReady = true;
        }
    }
}
