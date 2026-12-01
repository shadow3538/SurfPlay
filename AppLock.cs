using Android.App;
using Android.Content;
using Android.Views;

namespace SurfPlay;

public static class AppLock
{
    public const string Key = "app_lock";
    const int RequestCode = 7311;
    const long GraceMs = 30_000;
    static bool _unlocked, _prompting;
    static long _backgroundAt;

    public static bool Available()
    {
        try { return (Platform.AppContext.GetSystemService(Context.KeyguardService) as KeyguardManager)?.IsDeviceSecure == true; }
        catch { return false; }
    }

    public static bool Enabled => Preferences.Get(Key, false) && Available();

    public static void OnPause()
    {
        if (!_prompting) _backgroundAt = System.Environment.TickCount64;
    }

    public static void OnResume(Activity a)
    {
        if (!Enabled) { _unlocked = true; return; }
        if (_prompting) return;
        if (_unlocked && System.Environment.TickCount64 - _backgroundAt < GraceMs) return;
        _unlocked = false;
        try
        {
            var km = a.GetSystemService(Context.KeyguardService) as KeyguardManager;
            var intent = km?.CreateConfirmDeviceCredentialIntent("SurfPlay", "Unlock SurfPlay");
            if (intent == null) { _unlocked = true; return; }
            _prompting = true;
            a.StartActivityForResult(intent, RequestCode);
        }
        catch { _prompting = false; _unlocked = true; }
    }

    public static void OnResult(Activity a, int requestCode, bool ok)
    {
        if (requestCode != RequestCode) return;
        _prompting = false;
        _unlocked = ok;
        _backgroundAt = System.Environment.TickCount64;
        if (!ok) a.MoveTaskToBack(true);
    }
}

public static class ScreenGuard
{
    public static bool IncognitoActive;

    public static void Apply()
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            try
            {
                var w = Platform.CurrentActivity?.Window;
                if (w == null) return;
                if (AppLock.Enabled || IncognitoActive) w.SetFlags(WindowManagerFlags.Secure, WindowManagerFlags.Secure);
                else w.ClearFlags(WindowManagerFlags.Secure);
            }
            catch { }
        });
    }
}
