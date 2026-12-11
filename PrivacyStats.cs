namespace SurfPlay;

// Lifetime counters for the home screen. "Blocked" is a real count of requests the ad/tracker
// blocker stopped. "Saved" is an ESTIMATE (blocked requests x an average size), shown with "~".
static class PrivacyStats
{
    const string BlockedKey = "stat_blocked_total";
    const long AverageBlockedBytes = 24_000;
    static long _blocked = Preferences.Get(BlockedKey, 0L);

    public static long Blocked => Interlocked.Read(ref _blocked);
    public static long EstimatedSavedBytes => Blocked * AverageBlockedBytes;

    public static void Add()
    {
        var n = Interlocked.Increment(ref _blocked);
        if (n % 25 == 0) Preferences.Set(BlockedKey, n);
    }

    public static void Flush() => Preferences.Set(BlockedKey, Blocked);

    public static string FormatSaved()
    {
        var b = EstimatedSavedBytes;
        if (b < 1_000_000) return "~" + Math.Max(0, b / 1000) + " KB";
        if (b < 1_000_000_000) return "~" + (b / 1_000_000d).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " MB";
        return "~" + (b / 1_000_000_000d).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " GB";
    }
}
