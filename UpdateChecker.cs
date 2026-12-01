using System.Globalization;
using System.Net;
using System.Text.Json;
using Android.App;
using Android.Content;
using AndroidX.Core.App;

namespace SurfPlay;

public static class UpdateChecker
{
    public const string Owner = "shadow3538";
    public const string Repo = "SurfPlay";

    public const string EnabledKey = "update_check";
    const string LastKey = "update_last_check_utc";
    const string NotifiedKey = "update_notified_tag";
    const string PendingTagKey = "update_pending_tag";
    const string PendingUrlKey = "update_pending_url";
    const string PendingNotesKey = "update_pending_notes";
    const string ChannelId = "surfplay_updates";
    const int NotificationId = 7001;

    static readonly HttpClient Http = Create();
    static bool _running;

    static HttpClient Create()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("SurfPlay-update-check");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static bool Enabled => Preferences.Get(EnabledKey, true);

    static void Say(string message) => AppToast.Show(message, ToastKind.Info);

    static bool TryParse(string? text, out Version version)
    {
        var core = new string((text ?? "").TrimStart('v', 'V').TakeWhile(c => char.IsDigit(c) || c == '.').ToArray()).Trim('.');
        var ok = Version.TryParse(core, out var parsed);
        version = parsed ?? new Version(0, 0);
        return ok;
    }

    static bool IsNewer(string tag) =>
        TryParse(tag, out var remote) && TryParse(AppInfo.VersionString, out var current) && remote > current;

    public static async Task CheckAsync(bool manual)
    {
        if (_running) return;
        if (!manual)
        {
            if (!Enabled) return;
            if (DateTime.TryParse(Preferences.Get(LastKey, ""), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var last)
                && DateTime.UtcNow - last < TimeSpan.FromHours(6)) return;
        }
        _running = true;
        try
        {
            using var response = await Http.GetAsync($"https://api.github.com/repos/{Owner}/{Repo}/releases/latest").ConfigureAwait(false);
            string body;
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                using var tags = await Http.GetAsync($"https://api.github.com/repos/{Owner}/{Repo}/tags?per_page=1").ConfigureAwait(false);
                tags.EnsureSuccessStatusCode();
                using var tagDoc = JsonDocument.Parse(await tags.Content.ReadAsStringAsync().ConfigureAwait(false));
                if (tagDoc.RootElement.ValueKind != JsonValueKind.Array || tagDoc.RootElement.GetArrayLength() == 0)
                {
                    if (manual) Say("No version has been published on GitHub yet.");
                    return;
                }
                var name = tagDoc.RootElement[0].GetProperty("name").GetString() ?? "";
                body = JsonSerializer.Serialize(new { tag_name = name, html_url = $"https://github.com/{Owner}/{Repo}/releases/tag/{name}", body = "" });
            }
            else
            {
                response.EnsureSuccessStatusCode();
                body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            }
            Preferences.Set(LastKey, DateTime.UtcNow.ToString("O"));
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
            var page = root.TryGetProperty("html_url", out var h) ? h.GetString() ?? "" : "";
            var notes = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
            string? apk = null;
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                foreach (var asset in assets.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                    if (name.EndsWith(".apk", StringComparison.OrdinalIgnoreCase) && asset.TryGetProperty("browser_download_url", out var u)) { apk = u.GetString(); break; }
                }
            if (!IsNewer(tag))
            {
                Preferences.Remove(PendingTagKey);
                if (manual) Say($"You have the latest version ({AppInfo.VersionString}).");
                return;
            }
            var url = apk ?? page;
            Preferences.Set(PendingTagKey, tag);
            Preferences.Set(PendingUrlKey, url);
            Preferences.Set(PendingNotesKey, notes.Length > 700 ? notes[..700] + "…" : notes);
            if (manual) { await MainThread.InvokeOnMainThreadAsync(() => ShowDialogAsync(tag, notes, url)); return; }
            if (Preferences.Get(NotifiedKey, "") == tag) return;
            Preferences.Set(NotifiedKey, tag);
            Notify(tag);
            ShowBanner(tag, notes, url);
        }
        catch (Exception ex)
        {
            if (manual) Say("Could not check for updates: " + ex.Message);
        }
        finally { _running = false; }
    }

    public static void ShowPending()
    {
        var tag = Preferences.Get(PendingTagKey, "");
        if (string.IsNullOrEmpty(tag)) return;
        if (!IsNewer(tag)) { Preferences.Remove(PendingTagKey); return; }
        ShowBanner(tag, Preferences.Get(PendingNotesKey, ""), Preferences.Get(PendingUrlKey, ""));
    }

    static void ShowBanner(string tag, string notes, string url) =>
        AppToast.Banner("Update available", $"SurfPlay {tag} is ready. Tap to see what is new", ToastKind.Info, () => _ = ShowDialogAsync(tag, notes, url));

    static async Task ShowDialogAsync(string tag, string notes, string url)
    {
        var host = App.Host;
        if (host == null || string.IsNullOrEmpty(url)) return;
        var text = (string.IsNullOrWhiteSpace(notes) ? "" : (notes.Length > 600 ? notes[..600] + "…" : notes) + "\n\n") + $"You are using version {AppInfo.VersionString}.";
        var go = await PremiumDialog.ConfirmAsync(host, $"SurfPlay {tag} is available", text, "Download", "Later");
        if (go) { try { await Launcher.Default.OpenAsync(new Uri(url)); } catch { } }
    }

    static void Notify(string tag)
    {
        try
        {
            var context = Platform.AppContext;
            if (context.GetSystemService(Context.NotificationService) is not NotificationManager manager) return;
            if (OperatingSystem.IsAndroidVersionAtLeast(26) && manager.GetNotificationChannel(ChannelId) == null)
                manager.CreateNotificationChannel(new NotificationChannel(ChannelId, "App updates", NotificationImportance.Default) { Description = "Tells you when a new SurfPlay version is available" });
            var launch = context.PackageManager?.GetLaunchIntentForPackage(context.PackageName ?? "");
            var pending = PendingIntent.GetActivity(context, NotificationId, launch, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
            var notification = new NotificationCompat.Builder(context, ChannelId)
                .SetSmallIcon(context.ApplicationInfo?.Icon ?? 0)!
                .SetContentTitle("SurfPlay update available")!
                .SetContentText($"Version {tag} is ready. Tap to open SurfPlay.")!
                .SetContentIntent(pending)!
                .SetAutoCancel(true)!
                .Build();
            manager.Notify(NotificationId, notification);
        }
        catch { }
    }
}
