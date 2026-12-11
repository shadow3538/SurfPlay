using System.Text.Json;
using System.Text.RegularExpressions;

namespace SurfPlay;

// Site-specific media lookup through the sites' own PUBLIC player/metadata endpoints.
// Used where a page's player is built with scripts the plain HTML scan / sniffer cannot see.
// Only publicly viewable videos are read; no login, DRM or access control is bypassed.
// Add a site = add one matcher + one method. Each one needs live testing: endpoints change.
public static class SiteExtractors
{
    public sealed record Found(string Title, List<(FacebookMedia.Item Item, MediaProbe.Info Info)> Options);

    const string Ua = "Mozilla/5.0 (Linux; Android 13; Mobile) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Mobile Safari/537.36";

    public static bool Matches(string url) => VimeoId(url) != null || DailymotionId(url) != null;

    public static async Task<Found?> ExtractAsync(string url)
    {
        try
        {
            if (VimeoId(url) is { } v) return await Vimeo(v);
            if (DailymotionId(url) is { } d) return await Dailymotion(d);
        }
        catch (Exception ex) { Android.Util.Log.Warn("SurfPlay.Site", "Extract failed: " + ex.GetType().Name + " " + ex.Message); }
        return null;
    }

    static HttpClient Client(string referer)
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", Ua);
        http.DefaultRequestHeaders.TryAddWithoutValidation("Referer", referer);
        http.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json,*/*");
        return http;
    }

    static string? VimeoId(string url) =>
        Regex.Match(url, @"(?:vimeo\.com/(?:[^/?#]+/)*|player\.vimeo\.com/video/)(\d{6,12})(?:[/?#]|$)") is { Success: true } m ? m.Groups[1].Value : null;

    static string? DailymotionId(string url) =>
        Regex.Match(url, @"(?:dailymotion\.com/(?:video|embed/video)/|dai\.ly/)([a-zA-Z0-9]+)") is { Success: true } m ? m.Groups[1].Value : null;

    static async Task<Found?> Vimeo(string id)
    {
        const string referer = "https://vimeo.com/";
        using var http = Client(referer);
        var json = await http.GetStringAsync($"https://player.vimeo.com/video/{id}/config");
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var title = root.TryGetProperty("video", out var video) && video.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
        if (!root.TryGetProperty("request", out var request) || !request.TryGetProperty("files", out var files)) return null;

        var found = new List<(int H, string Url)>();
        if (files.TryGetProperty("progressive", out var prog) && prog.ValueKind == JsonValueKind.Array)
            foreach (var p in prog.EnumerateArray())
            {
                var url = p.TryGetProperty("url", out var u) ? u.GetString() : null;
                var h = p.TryGetProperty("height", out var hh) && hh.TryGetInt32(out var hv) ? hv : 0;
                if (!string.IsNullOrEmpty(url)) found.Add((h, url));
            }
        var options = new List<(FacebookMedia.Item, MediaProbe.Info)>();
        foreach (var f in found.GroupBy(x => x.H).Select(g => g.First()).OrderByDescending(x => x.H))
        {
            var info = await MediaProbe.Probe(f.Url, referer);
            options.Add((new FacebookMedia.Item(f.H > 0 ? f.H + "p" : "Video", f.Url, false), new MediaProbe.Info(title, "MP4", info.Size)));
        }
        if (options.Count == 0 && files.TryGetProperty("hls", out var hls) && hls.TryGetProperty("cdns", out var cdns) && cdns.ValueKind == JsonValueKind.Object)
        {
            foreach (var cdn in cdns.EnumerateObject())
            {
                var master = cdn.Value.TryGetProperty("url", out var mu) ? mu.GetString() : null;
                if (string.IsNullOrEmpty(master)) continue;
                var hlsOpts = await MediaProbe.HlsOptionsAsync(master, referer);
                if (hlsOpts.Count == 0) options.Add((new FacebookMedia.Item("Stream (HLS)", master, false), new MediaProbe.Info(title, "HLS", "")));
                else options.AddRange(hlsOpts);
                break;
            }
        }
        return options.Count == 0 ? null : new Found(title, options);
    }

    static async Task<Found?> Dailymotion(string id)
    {
        const string referer = "https://www.dailymotion.com/";
        using var http = Client(referer);
        var json = await http.GetStringAsync($"https://www.dailymotion.com/player/metadata/video/{id}");
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var title = root.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
        if (!root.TryGetProperty("qualities", out var q) || q.ValueKind != JsonValueKind.Object) return null;

        var mp4 = new List<(int H, string Url)>();
        string? hlsUrl = null;
        foreach (var quality in q.EnumerateObject())
        {
            if (quality.Value.ValueKind != JsonValueKind.Array) continue;
            foreach (var s in quality.Value.EnumerateArray())
            {
                var type = s.TryGetProperty("type", out var ty) ? ty.GetString() ?? "" : "";
                var url = s.TryGetProperty("url", out var u) ? u.GetString() : null;
                if (string.IsNullOrEmpty(url)) continue;
                if (type.Contains("mpegURL", StringComparison.OrdinalIgnoreCase)) { hlsUrl ??= url; continue; }
                if (type.Contains("mp4", StringComparison.OrdinalIgnoreCase) && int.TryParse(quality.Name, out var h)) mp4.Add((h, url));
            }
        }
        var options = new List<(FacebookMedia.Item, MediaProbe.Info)>();
        foreach (var f in mp4.GroupBy(x => x.H).Select(g => g.First()).OrderByDescending(x => x.H))
        {
            var info = await MediaProbe.Probe(f.Url, referer);
            options.Add((new FacebookMedia.Item(f.H + "p", f.Url, false), new MediaProbe.Info(title, "MP4", info.Size)));
        }
        if (options.Count == 0 && hlsUrl != null)
        {
            var hlsOpts = await MediaProbe.HlsOptionsAsync(hlsUrl, referer);
            if (hlsOpts.Count == 0) options.Add((new FacebookMedia.Item("Stream (HLS)", hlsUrl, false), new MediaProbe.Info(title, "HLS", "")));
            else options.AddRange(hlsOpts);
        }
        return options.Count == 0 ? null : new Found(title, options);
    }
}
