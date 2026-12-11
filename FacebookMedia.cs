using System.Text.Json;
using System.Text.RegularExpressions;

namespace SurfPlay;

public static class FacebookMedia
{
    public sealed record Item(string Kind, string Url, bool AudioOnly, string? AudioUrl = null);

    static readonly string[] Hosts = { "facebook.com", "fb.watch", "fb.com", "fb.me" };

    public static bool IsFacebook(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var u)) return false;
        var h = u.Host.ToLowerInvariant();
        return Hosts.Any(x => h == x || h.EndsWith("." + x));
    }

    static readonly (string Key, string Label)[] Keys =
    {
        ("browser_native_hd_url", "HD video"), ("playable_url_quality_hd", "HD video"), ("hd_src_no_ratelimit", "HD video"), ("hd_src", "HD video"),
        ("browser_native_sd_url", "SD video"), ("playable_url", "SD video"), ("sd_src_no_ratelimit", "SD video"), ("sd_src", "SD video"),
        ("video_url_hd", "HD video"), ("video_url", "SD video"), ("progressive_url", "Video"),
    };

    static readonly Regex DashRx = new("\"dash_manifest\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.Compiled);
    static readonly Regex MetaVideoRx = new("<(?:meta|link)\\b[^>]*(?:property|name|rel)=\"(?:og:video(?::secure_url|:url)?|twitter:player:stream|video_src)\"[^>]*(?:content|href)=\"([^\"]+)\"", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    static string? Unescape(string raw)
    {
        try
        {
            var s = JsonSerializer.Deserialize<string>("\"" + raw + "\"");
            if (string.IsNullOrWhiteSpace(s)) return null;
            s = System.Net.WebUtility.HtmlDecode(s).Replace("\\/", "/", StringComparison.Ordinal).Trim();
            return Uri.TryCreate(s, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https") ? s : null;
        }
        catch { return null; }
    }

    public static List<Item> Extract(string source)
    {
        var list = new List<Item>();
        if (string.IsNullOrEmpty(source)) return list;

        source = System.Net.WebUtility.HtmlDecode(source).Replace("\\/", "/", StringComparison.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (key, label) in Keys)
        {
            foreach (Match m in Regex.Matches(source, "\"" + key + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.IgnoreCase))
            {
                var url = Unescape(m.Groups[1].Value);
                if (url != null) url = Normalize(url);
                if (url == null || !LooksLikeMedia(url) || !seen.Add(StripSig(url))) continue;
                list.Add(new Item(label, url, false));
            }
        }

        foreach (Match m in MetaVideoRx.Matches(source))
        {
            var raw = System.Net.WebUtility.HtmlDecode(m.Groups[1].Value).Replace("&amp;", "&", StringComparison.OrdinalIgnoreCase);
            raw = Normalize(raw);
            if (Uri.TryCreate(raw, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https") && LooksLikeMedia(raw) && seen.Add(StripSig(raw)))
                list.Add(new Item("Video", raw, false));
        }

        foreach (Match d in DashRx.Matches(source))
        {
            var xml = Unescape2(d.Groups[1].Value);
            if (xml == null) continue;
            foreach (var it in DashItems(xml))
                if (seen.Add(StripSig(it.Url))) list.Add(it);
        }

        if (!list.Any(x => x.AudioUrl != null))
        {
            var normalized = source.Replace("\\u0026", "&", StringComparison.OrdinalIgnoreCase).Replace("&amp;", "&", StringComparison.OrdinalIgnoreCase);
            var urls = new List<string>();
            foreach (Match m in RawUrlRx.Matches(normalized))
            {
                var u = m.Value.TrimEnd('\\', ',', ')', ';');
                if (u.Contains(".mp4", StringComparison.OrdinalIgnoreCase) || u.Contains(".m4a", StringComparison.OrdinalIgnoreCase)) urls.Add(u);
            }
            foreach (var it in FromSniffed(urls))
                if (seen.Add(StripSig(it.Url))) list.Add(it);
        }
        return list.OrderBy(Rank).ToList();
    }

    static readonly Regex RawUrlRx = new(@"https?://[^""'\s<>\\]*?(?:fbcdn|akamaihd)[^""'\s<>\\]*", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    static int Rank(Item i) => i.AudioUrl != null ? 0 : i.AudioOnly ? 4 : i.Kind.StartsWith("HD") ? 1 : i.Kind.StartsWith("Video (picture only)") ? 3 : 2;

    public sealed record Cand(string Url, bool Video, bool Audio, int Height, long Bytes);

    public static List<Item> BuildFromInspected(IReadOnlyCollection<Cand> all)
    {
        var list = new List<Item>();
        var sound = all.Where(x => x.Audio && !x.Video).OrderByDescending(x => x.Bytes).FirstOrDefault();
        Cand? muxed = null;
        foreach (var g in all.Where(x => x.Video).GroupBy(x => x.Height).OrderByDescending(g => g.Key).Take(8))
        {
            var best = g.OrderByDescending(x => x.Bytes).First();
            var label = (g.Key >= 720 ? "HD " : "SD ") + (g.Key > 0 ? g.Key + "p" : "video");
            if (best.Audio) { list.Add(new Item(label, best.Url, false)); muxed ??= best; }
            else if (sound != null) list.Add(new Item(label + " (with sound)", best.Url, false, sound.Url));
            else list.Add(new Item(label + " (no sound)", best.Url, false));
        }
        if (sound != null) list.Add(new Item("Audio only", sound.Url, true));
        else if (muxed != null) list.Add(new Item("Audio only (extracted)", muxed.Url, false));
        return list;
    }

    public static List<Item> Combine(IEnumerable<Item> fromPage, IEnumerable<Item> fromPlayer)
    {
        var all = new List<Item>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var it in fromPage.Concat(fromPlayer))
            if (seen.Add(StripSig(it.Url) + "|" + (it.AudioUrl != null ? StripSig(it.AudioUrl) : ""))) all.Add(it);
        if (!all.Any(x => x.AudioUrl != null))
        {
            var picture = all.FirstOrDefault(x => !x.AudioOnly && x.Kind.StartsWith("Video (picture only)"));
            var sound = all.FirstOrDefault(x => x.AudioOnly);
            if (picture != null && sound != null) all.Insert(0, new Item("HD video (with sound)", picture.Url, false, sound.Url));
        }
        if (all.Any(x => x.AudioUrl != null)) all.RemoveAll(x => !x.AudioOnly && x.AudioUrl == null && x.Kind.StartsWith("Video (picture only)"));
        return all.OrderBy(Rank).ToList();
    }

    static List<Item> DashItems(string xml)
    {
        var list = new List<Item>();
        try
        {
            var doc = System.Xml.Linq.XDocument.Parse(xml);
            string? bestA = null;
            long bestAb = 0;
            var videos = new Dictionary<int, (string Url, long Bw)>();
            foreach (var rep in doc.Descendants().Where(e => e.Name.LocalName == "Representation"))
            {
                var set = rep.Parent;
                var type = ((string?)set?.Attribute("contentType") ?? (string?)set?.Attribute("mimeType") ?? (string?)rep.Attribute("mimeType") ?? "").ToLowerInvariant();
                var raw = rep.Elements().FirstOrDefault(e => e.Name.LocalName == "BaseURL")?.Value?.Trim();
                if (string.IsNullOrEmpty(raw)) continue;
                var url = Normalize(System.Net.WebUtility.HtmlDecode(raw));
                if (!IsDirectMedia(url)) continue;
                var bw = long.TryParse((string?)rep.Attribute("bandwidth"), out var b) ? b : 0;
                var h = int.TryParse((string?)rep.Attribute("height"), out var hh) ? hh : 0;
                if (type.Contains("audio")) { if (bw >= bestAb) { bestAb = bw; bestA = url; } }
                else if (type.Contains("video") && (!videos.TryGetValue(h, out var old) || bw > old.Bw)) videos[h] = (url, bw);
            }
            // One option per real resolution (BaseURL-based manifests only; segment-template DASH is not handled here).
            foreach (var v in videos.OrderByDescending(x => x.Key))
            {
                var label = v.Key > 0 ? $"{v.Key}p" : "Video";
                if (bestA != null) list.Add(new Item($"{label} video (with sound)", v.Value.Url, false, bestA));
                else list.Add(new Item($"Video (picture only) · {label}", v.Value.Url, false));
            }
            if (bestA != null) list.Add(new Item("Audio only", bestA, true));
        }
        catch { }
        return list;
    }

    static readonly Regex VideoIdRx = new(@"(?:/reel/|/videos/|/watch/\?v=|[?&]v=|/video\.php\?v=)(\d{6,})", RegexOptions.Compiled);

    public static async Task<(List<Item> Items, string Diag)> ResolveAsync(string pageUrl, string? cookie, string? webViewUa)
    {
        const string desktopUa = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36";
        var finalUrl = pageUrl;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd(desktopUa);
            using var resp = await http.GetAsync(pageUrl, HttpCompletionOption.ResponseHeadersRead);
            finalUrl = resp.RequestMessage?.RequestUri?.AbsoluteUri ?? pageUrl;
        }
        catch { }
        var id = VideoIdRx.Match(finalUrl) is { Success: true } m1 ? m1.Groups[1].Value : VideoIdRx.Match(pageUrl) is { Success: true } m2 ? m2.Groups[1].Value : null;

        var pages = new List<string> { finalUrl, pageUrl };
        if (id != null)
        {
            pages.Add("https://www.facebook.com/watch/?v=" + id);
            pages.Add("https://www.facebook.com/reel/" + id);
            pages.Add("https://m.facebook.com/watch/?v=" + id);
        }

        pages.Add("https://www.facebook.com/plugins/video.php?show_text=false&href=" + Uri.EscapeDataString(finalUrl));
        var uas = new[] { desktopUa, webViewUa }.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!).Distinct().ToList();
        var tried = 0;
        foreach (var url in pages.Distinct())
            foreach (var ua in uas)
            {
                tried++;
                var found = await FetchAsync(url, cookie, ua);
                if (found.Count > 0) return (found, "page " + tried);
            }
        return (new List<Item>(), $"{tried} page loads, video id {id ?? "not found"}");
    }

    public static List<Item> FromSniffed(IEnumerable<string> urls)
    {
        var list = new List<Item>();
        string? video = null, audio = null;
        var bestH = -1;
        foreach (var raw in urls)
        {
            var url = Normalize(raw);
            if (!IsDirectMedia(url)) continue;
            var tag = EncodeTag(url);
            if (tag.Contains("audio")) audio ??= url;
            else if (tag.Contains("dash"))
            {
                var h = int.TryParse(Regex.Match(tag, @"(\d{3,4})p").Groups[1].Value, out var hh) ? hh : 0;
                if (video == null || h > bestH) { video = url; bestH = h; }
            }
            else if (list.All(x => StripSig(x.Url) != StripSig(url)))
            {
                var h = int.TryParse(Regex.Match(tag, @"(\d{3,4})p").Groups[1].Value, out var ph) ? ph : 0;
                list.Add(new Item(h >= 720 ? "HD video" : h > 0 ? "SD video" : "Video from this page", url, false));
            }
        }
        if (video != null && audio != null) list.Insert(0, new Item(bestH >= 720 ? "HD video (with sound)" : "Video (with sound)", video, false, audio));
        else if (video != null) list.Add(new Item("Video (picture only)", video, false));
        if (audio != null) list.Add(new Item("Audio only", audio, true));
        return list.Take(6).ToList();
    }

    static string EncodeTag(string url)
    {
        try
        {
            var m = Regex.Match(new Uri(url).Query, "[?&]efg=([^&]+)");
            if (!m.Success) return "";
            var b64 = Uri.UnescapeDataString(m.Groups[1].Value).Replace('-', '+').Replace('_', '/');
            b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
            var json = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(b64));
            var t = Regex.Match(json, "\"vencode_tag\"\\s*:\\s*\"([^\"]+)\"");
            return t.Success ? t.Groups[1].Value.ToLowerInvariant() : "";
        }
        catch { return ""; }
    }

    static string? Unescape2(string raw)
    {
        try { return JsonSerializer.Deserialize<string>("\"" + raw + "\""); } catch { return null; }
    }

    static bool LooksLikeMedia(string url) => IsDirectMedia(url);

    public static bool IsDirectMedia(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https")) return false;
        var l = url.ToLowerInvariant();
        if (l.Contains(".jpg") || l.Contains(".jpeg") || l.Contains(".png") || l.Contains(".webp") || l.Contains(".gif")) return false;
        var host = u.Host.ToLowerInvariant();
        var path = u.AbsolutePath.ToLowerInvariant();
        var isFbPage = Hosts.Any(x => host == x || host.EndsWith("." + x)) && !host.Contains("cdn");
        if (isFbPage) return false;
        return host.Contains("fbcdn") || host.Contains("akamaihd") || host.Contains("video") ||
               path.EndsWith(".mp4") || path.EndsWith(".m4a") || path.EndsWith(".webm") || path.EndsWith(".mov") || path.Contains(".mp4");
    }

    public static string Normalize(string url)
    {
        try
        {
            var u = new Uri(url);
            if (string.IsNullOrEmpty(u.Query)) return url;
            var kept = u.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Where(p => { var k = p.Split('=')[0].ToLowerInvariant(); return k != "bytestart" && k != "byteend"; }).ToList();
            if (kept.Count == u.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Length) return url;
            return new UriBuilder(u) { Query = string.Join("&", kept) }.Uri.AbsoluteUri;
        }
        catch { return url; }
    }

    static string StripSig(string url)
    {
        var i = url.IndexOf('?');
        return i < 0 ? url : url[..i];
    }

    public static async Task<List<Item>> FetchAsync(string pageUrl, string? cookie, string? userAgent)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
            using var req = new HttpRequestMessage(HttpMethod.Get, pageUrl);
            req.Headers.UserAgent.ParseAdd(string.IsNullOrWhiteSpace(userAgent) ? "Mozilla/5.0 (Linux; Android 13) AppleWebKit/537.36 Chrome/120 Mobile Safari/537.36" : userAgent);
            req.Headers.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9,bn;q=0.8");
            req.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
            req.Headers.TryAddWithoutValidation("Cache-Control", "no-cache");
            if (!string.IsNullOrWhiteSpace(cookie)) req.Headers.TryAddWithoutValidation("Cookie", cookie);
            using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseContentRead);
            if (!resp.IsSuccessStatusCode) return new List<Item>();
            var html = await resp.Content.ReadAsStringAsync();
            return Extract(html);
        }
        catch { return new List<Item>(); }
    }

    public const string ScanJs = """
(function(){try{var s=document.documentElement.innerHTML;var out=[];var m;
var re=/"(?:browser_native_hd_url|browser_native_sd_url|playable_url_quality_hd|playable_url|hd_src_no_ratelimit|sd_src_no_ratelimit|hd_src|sd_src|video_url_hd|video_url|progressive_url|dash_manifest)"\s*:\s*"(?:[^"\\]|\\.)*"/gi;
while((m=re.exec(s))!==null&&out.length<100){out.push(m[0]);}
var metas=document.querySelectorAll('meta[property="og:video"],meta[property="og:video:url"],meta[property="og:video:secure_url"],meta[name="twitter:player:stream"]');
for(var i=0;i<metas.length&&out.length<110;i++){var v=metas[i].content;if(v)out.push('<meta property="og:video" content="'+v.replace(/&/g,'&amp;').replace(/"/g,'&quot;')+'">');}
var t=s.replace(/\\\//g,'/').replace(/\\u0026/g,'&').replace(/&amp;/g,'&');
var re2=/https?:\/\/[^"'\s<>\\]*?(?:fbcdn|akamaihd)[^"'\s<>\\]*/gi;var seen={};var n=0;
while((m=re2.exec(t))!==null&&n<60){var u=m[0];if(u.indexOf('.mp4')<0&&u.indexOf('.m4a')<0)continue;var k=u.split('?')[0]+(u.match(/[?&]efg=[^&]*/)||[''])[0];if(seen[k])continue;seen[k]=1;n++;out.push(u);}
return out.join('\n');}catch(e){return '';}})()
""";

    public static string DecodeJs(string? raw)
    {
        if (string.IsNullOrEmpty(raw) || raw == "null") return "";
        try { return JsonSerializer.Deserialize<string>(raw) ?? ""; } catch { return ""; }
    }
}

sealed class RawJsCb : Java.Lang.Object, Android.Webkit.IValueCallback
{
    readonly Action<string?> _a;
    public RawJsCb(Action<string?> a) { _a = a; }
    public void OnReceiveValue(Java.Lang.Object? v) => _a(v?.ToString());
}
