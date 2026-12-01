namespace SurfPlay;

public static class QualityPolicy
{
    public const string MobileKey = "quality_mobile";
    public const string WifiKey = "quality_wifi";
    public const string WifiModeKey = "quality_wifi_mode";
    public const string WifiAutoKey = "quality_wifi_auto_enabled";
    public const string WifiMaxKey = "quality_wifi_max";
    static readonly int[] Resolutions = { 144, 240, 360, 480, 720, 1080 };
    public static int AutoFloorHeight => Normalize(Preferences.Get("quality_wifi_auto_floor", 240));
    public static int AutoCooldownSeconds => 25;
    public static int ChooseAdaptiveHeight(IEnumerable<int> available, int current, long bufferedMs, int playbackState)
    {
        var choices = available.Where(h => h > 0 && h <= WifiMaxHeight).Distinct().OrderBy(h => h).ToArray();
        if (choices.Length == 0) return 0;
        var currentIndex = Array.IndexOf(choices, current);
        if (currentIndex < 0) return choices[^1];

        if (playbackState == 2 || bufferedMs < 4500)
            return choices[Math.Max(0, currentIndex - 1)];

        if (bufferedMs >= 32_000 && currentIndex < choices.Length - 1)
            return choices[currentIndex + 1];
        return current;
    }

    static QualityPolicy()
    {
        Initialize();
        NetworkManager.WifiStateChanged += OnWifiStateChanged;
        Preferences.Set("pq", PreferredHeight());
    }

    static void OnWifiStateChanged(bool wifi) => Preferences.Set("pq", PreferredHeight(wifi));

    public static void Initialize()
    {
        if (!Preferences.ContainsKey(WifiAutoKey))
            Preferences.Set(WifiAutoKey, string.Equals(Preferences.Get(WifiModeKey, "manual"), "auto", StringComparison.OrdinalIgnoreCase));
        var migratedV1 = Preferences.Get("quality_migrated_v1", false);
        var legacy = Normalize(Preferences.ContainsKey("pq")
            ? Preferences.Get("pq", 240)
            : Preferences.Get("qpref", 240));

        if (!migratedV1)
        {
            if (!Preferences.ContainsKey(MobileKey)) Preferences.Set(MobileKey, legacy);
            if (!Preferences.ContainsKey(WifiKey)) Preferences.Set(WifiKey, legacy);
        }

        if (!Preferences.Get("quality_migrated_v2", false))
        {
            if (migratedV1)
            {
                Preferences.Set(MobileKey, legacy);
                Preferences.Set(WifiKey, legacy);
            }
            Preferences.Set("quality_migrated_v2", true);
        }

        if (migratedV1) return;

        if (!Preferences.ContainsKey(WifiModeKey)) Preferences.Set(WifiModeKey, "manual");
        if (!Preferences.ContainsKey(WifiMaxKey)) Preferences.Set(WifiMaxKey, 1080);
        if (!Preferences.ContainsKey("quality_wifi_auto_floor")) Preferences.Set("quality_wifi_auto_floor", 240);
        Preferences.Set("quality_migrated_v1", true);

        if (!Preferences.Get("prefetch_policy_v1", false))
        {
            Preferences.Set("preload", 1);
            Preferences.Set("warm", true);
            Preferences.Set("prefetch_policy_v1", true);
        }
    }

    public static IReadOnlyList<int> AvailableResolutions => Resolutions;
    public static int MobileHeight => Normalize(Preferences.Get(MobileKey, 144));
    public static int WifiHeight => Normalize(Preferences.Get(WifiKey, 480));
    public static int WifiMaxHeight => Normalize(Preferences.Get(WifiMaxKey, 1080));
    public static bool WifiAuto => Preferences.Get(WifiAutoKey, false);
    public static bool IsWifi => NetworkManager.IsWifi;

    public static int LastAutoHeight;

    public static int StartCap(bool? wifi = null)
    {
        var cap = PreferredHeight(wifi);
        if ((wifi ?? IsWifi) && WifiAuto && LastAutoHeight > 0) cap = Math.Min(cap, LastAutoHeight);
        return cap;
    }

    public static int SelectStartHeight(IEnumerable<int> available, bool? wifi = null)
    {
        var cap = StartCap(wifi);
        return available.Where(h => h > 0 && h <= cap).Distinct().OrderByDescending(h => h).FirstOrDefault();
    }

    public static int PreferredHeight(bool? wifi = null)
    {
        var onWifi = wifi ?? IsWifi;
        if (!onWifi) return MobileHeight;

        return WifiAuto ? WifiMaxHeight : WifiHeight;
    }

    public static int Normalize(int height) => Resolutions.Where(x => x <= height).DefaultIfEmpty(144).Max();

    public static void SetMobileHeight(int height)
    {
        var value = Normalize(height);
        Preferences.Set(MobileKey, value);
        if (!IsWifi) Preferences.Set("pq", value);
    }
    public static void SetWifiHeight(int height)
    {
        var value = Normalize(height);
        Preferences.Set(WifiKey, value);
        if (IsWifi && !WifiAuto) Preferences.Set("pq", value);
    }
    public static void SetWifiMaxHeight(int height)
    {
        var value = Normalize(height);
        Preferences.Set(WifiMaxKey, value);
        if (IsWifi && WifiAuto) Preferences.Set("pq", value);
    }
    public static void SetWifiAuto(bool enabled)
    {
        Preferences.Set(WifiModeKey, enabled ? "auto" : "manual");
        Preferences.Set(WifiAutoKey, enabled);
        if (IsWifi) Preferences.Set("pq", enabled ? WifiMaxHeight : WifiHeight);
    }

    public static void SetManualHeightForCurrentNetwork(int height)
    {
        var value = Normalize(height);
        if (IsWifi)
        {
            SetWifiAuto(false);
            SetWifiHeight(value);
        }
        else SetMobileHeight(value);
        Preferences.Set("pq", value);
    }
}
