using System.Reflection;

namespace SurfPlay;

public static class IncognitoProfile
{
    public const string Name = "surfplay_private";
    const string DirtyKey = "private_profile_dirty";
    static readonly Assembly Kit = typeof(AndroidX.WebKit.WebViewCompat).Assembly;

    static bool? _supported;

    public static bool Supported
    {
        get
        {
            if (_supported != null) return _supported.Value;
            try
            {
                var feature = Kit.GetType("AndroidX.WebKit.WebViewFeature");
                var name = feature?.GetField("MultiProfile")?.GetRawConstantValue() as string ?? "MULTI_PROFILE";
                var check = feature?.GetMethod("IsFeatureSupported", new[] { typeof(string) });
                var set = typeof(AndroidX.WebKit.WebViewCompat).GetMethod("SetProfile", new[] { typeof(Android.Webkit.WebView), typeof(string) });
                _supported = check != null && set != null && check.Invoke(null, new object[] { name }) is true;
            }
            catch { _supported = false; }
            return _supported.Value;
        }
    }

    public static bool TryApply(Android.Webkit.WebView wv)
    {
        if (!Supported) return false;
        try
        {
            var set = typeof(AndroidX.WebKit.WebViewCompat).GetMethod("SetProfile", new[] { typeof(Android.Webkit.WebView), typeof(string) });
            if (set == null) return false;
            set.Invoke(null, new object[] { wv, Name });

            Preferences.Set(DirtyKey, true);
            return true;
        }
        catch { return false; }
    }

    public static bool Wipe()
    {
        try
        {
            var storeType = Kit.GetType("AndroidX.WebKit.ProfileStore");
            if (storeType == null) return false;
            var store = storeType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null)
                        ?? storeType.GetMethod("GetInstance", BindingFlags.Public | BindingFlags.Static)?.Invoke(null, null);
            var delete = storeType.GetMethod("DeleteProfile", new[] { typeof(string) });
            if (store == null || delete == null) return false;
            delete.Invoke(store, new object[] { Name });
            Preferences.Set(DirtyKey, false);
            return true;
        }
        catch { return false; }
    }

    public static void WipeIfDirty()
    {
        if (!Preferences.Get(DirtyKey, false)) return;
        if (Supported) Wipe();
    }

    public static void WipeSoon()
    {
        if (!Supported) return;
        if (Wipe()) return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(2500);
            MainThread.BeginInvokeOnMainThread(() => Wipe());
        });
    }
}
