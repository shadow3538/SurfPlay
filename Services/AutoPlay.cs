namespace SurfPlay;

public static class AutoPlay
{
    public const string Key = "auto";

    public static bool Enabled
    {
        get => Preferences.Get(Key, true);
        set { Preferences.Set(Key, value); Changed?.Invoke(value); }
    }

    public static event Action<bool>? Changed;
}
