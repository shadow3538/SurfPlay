using System.Text.Json;

namespace SurfPlay;

public static class SitePermissionManager
{
    const string StoreKey = "surfplay_site_permissions_v1";
    const string Camera = "android.webkit.resource.VIDEO_CAPTURE";
    const string Microphone = "android.webkit.resource.AUDIO_CAPTURE";
    static readonly object Sync = new();
    static Dictionary<string, Dictionary<string, string>> _cache = Load();

    static Dictionary<string, Dictionary<string, string>> Load()
    {
        try
        {
            var json = Preferences.Get(StoreKey, string.Empty);
            var loaded = string.IsNullOrWhiteSpace(json)
                ? new Dictionary<string, Dictionary<string, string>>()
                : JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(json)
                    ?? new Dictionary<string, Dictionary<string, string>>();
            var normalized = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in loaded)
            {
                var key = OriginKey(pair.Key);
                if (key.Length == 0 || pair.Value == null) continue;
                var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in pair.Value)
                    if ((item.Key == "camera" || item.Key == "microphone") && (item.Value == "allow" || item.Value == "deny")) values[item.Key] = item.Value;
                if (values.Count > 0) normalized[key] = values;
            }
            return normalized;
        }
        catch { return new(StringComparer.OrdinalIgnoreCase); }
    }

    static string OriginKey(string? origin)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            !string.IsNullOrEmpty(uri.UserInfo) || uri.AbsolutePath != "/" || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)) return string.Empty;
        if (string.IsNullOrWhiteSpace(uri.Host) || uri.Host.Length > 253) return string.Empty;
        return uri.GetLeftPart(UriPartial.Authority).TrimEnd('/').ToLowerInvariant();
    }

    static bool IsSecurePermissionOrigin(string? origin)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return true;
        if (uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
            return uri.IsLoopback || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase);
        return false;
    }

    static void Save()
    {
        try { Preferences.Set(StoreKey, JsonSerializer.Serialize(_cache)); } catch { }
    }

    public static string GetDecision(string? origin, string resource)
    {
        var key = OriginKey(origin);
        if (key.Length == 0) return "ask";
        lock (Sync)
            return _cache.TryGetValue(key, out var values) && values.TryGetValue(resource, out var value) ? value : "ask";
    }

    public static void SetDecision(string? origin, string resource, string decision)
    {
        var key = OriginKey(origin);
        if (key.Length == 0 || (decision != "allow" && decision != "deny" && decision != "ask")) return;
        lock (Sync)
        {
            if (!_cache.TryGetValue(key, out var values)) _cache[key] = values = new(StringComparer.OrdinalIgnoreCase);
            if (decision == "ask") values.Remove(resource); else values[resource] = decision;
            if (values.Count == 0) _cache.Remove(key);
            Save();
        }
    }

    public static void ClearSite(string? origin)
    {
        var key = OriginKey(origin);
        if (key.Length == 0) return;
        lock (Sync) { _cache.Remove(key); Save(); }
    }

    public static async Task HandleRequestAsync(Page page, Android.Webkit.PermissionRequest? request, string? origin, bool incognito)
    {
        if (request == null) return;
        var resources = request.GetResources() ?? Array.Empty<string>();
        var supported = resources.Where(x => x == Camera || x == Microphone).Distinct().ToArray();

        var requestOrigin = request.Origin?.ToString() ?? string.Empty;
        var requestedKey = OriginKey(requestOrigin);
        var currentKey = OriginKey(origin);
        var secureOrigin = IsSecurePermissionOrigin(requestOrigin);

        if (supported.Length == 0 || supported.Length != resources.Length ||
            requestedKey.Length == 0 || currentKey.Length == 0 ||
            !string.Equals(requestedKey, currentKey, StringComparison.OrdinalIgnoreCase) ||
            !secureOrigin)
        {
            try { request.Deny(); } catch { }
            return;
        }
        origin = requestOrigin;

        try
        {
            var cameraDecision = supported.Contains(Camera) ? (incognito ? "ask" : GetDecision(origin, "camera")) : "allow";
            var micDecision = supported.Contains(Microphone) ? (incognito ? "ask" : GetDecision(origin, "microphone")) : "allow";
            if (cameraDecision == "deny" || micDecision == "deny") { request.Deny(); return; }

            var needsPrompt = cameraDecision == "ask" || micDecision == "ask";
            var persist = false;
            if (needsPrompt)
            {
                var site = OriginKey(origin);
                var requested = string.Join(" and ", new[] {
                    supported.Contains(Camera) ? "camera" : null,
                    supported.Contains(Microphone) ? "microphone" : null
                }.Where(x => x != null));
                var choice = await MainThread.InvokeOnMainThreadAsync(async () => await page.DisplayActionSheet(
                    $"{site} wants to use your {requested}", "Cancel", null,
                    "Allow once", "Always allow on this site", "Block on this site"));
                if (choice == "Block on this site")
                {
                    if (!incognito)
                    {
                        if (supported.Contains(Camera)) SetDecision(origin, "camera", "deny");
                        if (supported.Contains(Microphone)) SetDecision(origin, "microphone", "deny");
                    }
                    request.Deny(); return;
                }
                if (choice != "Allow once" && choice != "Always allow on this site") { request.Deny(); return; }
                persist = choice == "Always allow on this site" && !incognito;
            }

            if (supported.Contains(Camera))
            {
                var status = await Permissions.CheckStatusAsync<Permissions.Camera>();
                if (status != PermissionStatus.Granted) status = await MainThread.InvokeOnMainThreadAsync(async () => await Permissions.RequestAsync<Permissions.Camera>());
                if (status != PermissionStatus.Granted)
                {
                    if (!incognito) SetDecision(origin, "camera", "ask");
                    request.Deny(); return;
                }
            }
            if (supported.Contains(Microphone))
            {
                var status = await Permissions.CheckStatusAsync<Permissions.Microphone>();
                if (status != PermissionStatus.Granted) status = await MainThread.InvokeOnMainThreadAsync(async () => await Permissions.RequestAsync<Permissions.Microphone>());
                if (status != PermissionStatus.Granted)
                {
                    if (!incognito) SetDecision(origin, "microphone", "ask");
                    request.Deny(); return;
                }
            }

            if (persist)
            {
                if (supported.Contains(Camera)) SetDecision(origin, "camera", "allow");
                if (supported.Contains(Microphone)) SetDecision(origin, "microphone", "allow");
            }
            request.Grant(supported);
        }
        catch { try { request.Deny(); } catch { } }
    }
}
