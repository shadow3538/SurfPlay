using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;

namespace SurfPlay;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTask, SupportsPictureInPicture = true,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode |
    ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
[IntentFilter(new[] { Intent.ActionSend }, Categories = new[] { Intent.CategoryDefault }, DataMimeType = "text/plain")]
[IntentFilter(new[] { "android.intent.action.PROCESS_TEXT" }, Categories = new[] { Intent.CategoryDefault }, DataMimeType = "text/plain")]
[IntentFilter(new[] { Intent.ActionView }, Categories = new[] { Intent.CategoryDefault, Intent.CategoryBrowsable }, DataScheme = "http")]
[IntentFilter(new[] { Intent.ActionView }, Categories = new[] { Intent.CategoryDefault, Intent.CategoryBrowsable }, DataScheme = "https")]
public class MainActivity : MauiAppCompatActivity
{
    public override void OnPictureInPictureModeChanged(bool isInPictureInPictureMode, Android.Content.Res.Configuration? newConfig)
    {
        base.OnPictureInPictureModeChanged(isInPictureInPictureMode, newConfig);
        if (YtPlayerPage.IsCurrentPipTarget)
            YtPlayerPage.OnPipChanged(isInPictureInPictureMode);
        else if (App.BrowserPage?.IsPipSessionReady == true)
            App.BrowserPage.OnPipChanged(isInPictureInPictureMode);
    }

    protected override void OnUserLeaveHint()
    {
        base.OnUserLeaveHint();

        if (YtPlayerPage.TryEnterPipOnLeave()) return;
        if (Build.VERSION.SdkInt < BuildVersionCodes.S) App.BrowserPage?.TryEnterPipOnLeave();
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        var bg = new Android.Graphics.Drawables.ColorDrawable(Android.Graphics.Color.ParseColor("#FFFFFF"));
        Window?.SetBackgroundDrawable(bg);
        base.OnCreate(savedInstanceState);
        Window?.SetBackgroundDrawable(bg);
        OnBackPressedDispatcher.AddCallback(this, new BackCb(this));

        if (savedInstanceState == null) Handle(Intent);
        if (Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu &&
            CheckSelfPermission(Android.Manifest.Permission.PostNotifications) != Android.Content.PM.Permission.Granted)
            RequestPermissions(new[] { Android.Manifest.Permission.PostNotifications }, 4102);
    }

    protected override void OnResume()
    {
        base.OnResume();
        ScreenGuard.Apply();
        AppLock.OnResume(this);
    }

    protected override void OnPause()
    {
        AppLock.OnPause();
        base.OnPause();
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        AppLock.OnResult(this, requestCode, resultCode == Result.Ok);
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (hasFocus) SystemUi.Apply();
    }

    public override void OnTrimMemory(TrimMemory level)
    {
        base.OnTrimMemory(level);
        if ((int)level >= (int)TrimMemory.RunningLow) App.BrowserPage?.OnMemoryTrim();
        if ((int)level >= (int)TrimMemory.UiHidden) CacheManager.OnTrimMemory(level);
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        if (intent != null) Intent = intent;
        Handle(intent);
    }

    new static void Handle(Intent? i)
    {
        foreach (var url in IntentLinkReader.Read(i)) IncomingLinks.Push(url);
        HandleNotificationTap(i);
    }

    static void HandleNotificationTap(Intent? i)
    {
        if (i == null) return;
        if (i.GetBooleanExtra("open_player", false))
        {
            i.RemoveExtra("open_player");
            _ = App.OpenPlayingMedia();
        }
        if (i.GetBooleanExtra("open_downloads", false))
        {
            i.RemoveExtra("open_downloads");
            _ = App.OpenDownloadsFromNotification();
        }
    }
}

class BackCb : AndroidX.Activity.OnBackPressedCallback
{
    readonly Activity _a;
    public BackCb(Activity a) : base(true) { _a = a; }
    public override void HandleOnBackPressed()
    {
        if (!App.HandleBack()) _a.MoveTaskToBack(true);
    }
}
