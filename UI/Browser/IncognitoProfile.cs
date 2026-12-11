using System.Reflection;

namespace SurfPlay;

public static class IncognitoProfile
{
    public const string Name = "surfplay_private";
    const string DirtyKey = "private_profile_dirty";
    static readonly Assembly Kit = typeof(AndroidX.WebKit.WebViewCompat).Assembly;

    static bool? _supported;
    static bool _activeInProcess;
    static string? _name; // profile of the running private session
    const string StaleKey = "private_profiles_stale";
    static string? _sessionId;
    // Why the last private-profile step failed; shown in the dialog.
    public static string LastError { get; private set; } = "";

    static bool Fail(string step, Exception? ex = null)
    {
        var inner = ex?.GetBaseException(); // reflection wraps the real Android error
        LastError = inner == null ? step : $"{step}: {inner.GetType().Name}: {inner.Message}";
        Android.Util.Log.Warn("SurfPlay.Private", LastError);
        return false;
    }
    public static string CurrentSessionId => _activeInProcess ? _sessionId ?? "" : "";
    public static bool IsSessionActive(string? id) => _activeInProcess && !string.IsNullOrEmpty(id) && string.Equals(_sessionId, id, StringComparison.Ordinal);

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
                if (_supported == false) Fail($"support check (feature={feature != null}, check={check != null}, setProfile={set != null})");
            }
            catch (Exception ex) { _supported = false; Fail("support check", ex); }
            return _supported.Value;
        }
    }

    // Every private session gets its own profile name. WebView refuses to delete a profile that
    // was already loaded in this process, so opening a new private tab must never depend on the
    // old one being deleted. Old names are remembered and deleted when possible (next app start).
    public static bool TryApply(Android.Webkit.WebView wv)
    {
        if (!Supported) return false;
        try
        {
            var name = _activeInProcess ? _name : null;
            var session = _sessionId;
            if (name == null)
            {
                Wipe(); // best effort; a failure is logged and does not block
                session = Guid.NewGuid().ToString("N");
                name = Name + "_" + session;
            }
            var set = typeof(AndroidX.WebKit.WebViewCompat).GetMethod("SetProfile", new[] { typeof(Android.Webkit.WebView), typeof(string) });
            if (set == null) return Fail("SetProfile not found");
            set.Invoke(null, new object[] { wv, name });

            var stale = Stale();
            if (!stale.Contains(name)) { stale.Add(name); Save(stale); }
            _name = name;
            _sessionId = session;
            _activeInProcess = true;
            LastError = "";
            return true;
        }
        catch (Exception ex) { return Fail("SetProfile", ex); }
    }

    // Profile names that still have data on disk.
    static List<string> Stale()
    {
        var list = Preferences.Get(StaleKey, "").Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (Preferences.Get(DirtyKey, false) && !list.Contains(Name)) list.Add(Name); // from older versions
        return list;
    }

    static void Save(List<string> names)
    {
        Preferences.Set(StaleKey, string.Join(';', names));
        Preferences.Set(DirtyKey, false);
    }

    // Deletes every remembered profile except the one in use. True when none is left over.
    public static bool Wipe()
    {
        try
        {
            var store = AndroidX.WebKit.IProfileStore.Instance;
            if (store == null) return Fail("wipe: ProfileStore.Instance is null");
            var left = new List<string>();
            var clean = true;
            foreach (var name in Stale())
            {
                if (_activeInProcess && name == _name) { left.Add(name); continue; }
                try
                {
                    store.DeleteProfile(name);
                }
                catch (Exception ex) { left.Add(name); clean = Fail("wipe", ex); }
            }
            Save(left);
            return clean;
        }
        catch (Exception ex) { return Fail("wipe", ex); }
    }

    static void EndSession()
    {
        _activeInProcess = false;
        _sessionId = null;
        _name = null;
    }

    // At app start: nothing is loaded yet, so old profiles can be deleted.
    public static void WipeIfDirty()
    {
        EndSession();
        if (Stale().Count > 0 && Supported) Wipe();
    }

    // All private tabs were closed.
    public static void WipeSoon()
    {
        EndSession();
        if (Stale().Count == 0 || !Supported || Wipe()) return;
        _ = Task.Run(async () =>
        {
            foreach (var delay in new[] { 1200, 3000, 7000 })
            {
                await Task.Delay(delay).ConfigureAwait(false);
                var completed = false;
                try { await MainThread.InvokeOnMainThreadAsync(() => completed = Wipe()); } catch { }
                if (completed) return;
            }
        });
    }
}
