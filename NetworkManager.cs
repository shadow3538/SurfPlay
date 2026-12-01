using Microsoft.Maui.Networking;

namespace SurfPlay;

public static class NetworkManager
{
    static NetworkManager()
    {
        try { Connectivity.Current.ConnectivityChanged += OnConnectivityChanged; }
        catch {   }
    }

    public static event Action<bool>? WifiStateChanged;

    public static bool IsWifi
    {
        get
        {
            try { return Connectivity.Current.ConnectionProfiles.Contains(ConnectionProfile.WiFi); }
            catch { return false; }
        }
    }

    public static bool HasInternet
    {
        get
        {
            try { return Connectivity.Current.NetworkAccess == NetworkAccess.Internet; }
            catch { return false; }
        }
    }

    public static string Profile => IsWifi ? "Wi-Fi" : "Mobile / Other";

    static void OnConnectivityChanged(object? sender, ConnectivityChangedEventArgs e)
    {
        var wifi = e.ConnectionProfiles.Contains(ConnectionProfile.WiFi);
        MainThread.BeginInvokeOnMainThread(() => WifiStateChanged?.Invoke(wifi));
    }
}
