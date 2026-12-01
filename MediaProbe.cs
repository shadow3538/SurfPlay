using System.Text.RegularExpressions;

namespace SurfPlay;

public static class MediaProbe
{
    public record Info(string Name, string Format, string Size);

    static HttpClient Client(string refr)
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Linux; Android 11) AppleWebKit/537.36 Chrome/120 Mobile Safari/537.36");
        if (Uri.TryCreate(refr, UriKind.Absolute, out var r)) http.DefaultRequestHeaders.Referrer = r;
        return http;
    }

    public static string Mb(long bytes, bool approx = false)
    {
        if (bytes <= 0) return "Unknown size";
        var t = bytes >= 1024 * 1024 ? $"{bytes / 1048576.0:0.0} MB" : $"{Math.Max(1, bytes / 1024)} KB";
        return approx ? "~" + t : t;
    }

    static string NameOf(string url)
    {
        var u = new Uri(url);
        var n = Path.GetFileNameWithoutExtension(u.AbsolutePath);
        if (string.IsNullOrWhiteSpace(n) || new[] { "master", "index", "playlist", "manifest", "video", "stream" }.Contains(n.ToLowerInvariant()))
            n = u.Host.Replace("www.", "");
        return n.Length > 28 ? n[..28] + "…" : n;
    }

    static string FormatOf(string path, string? mime)
    {
        if (mime != null && mime.StartsWith("text/html", StringComparison.OrdinalIgnoreCase)) return "HTML";
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".m3u8") return "TS (video)";
        if (ext.Length > 1) return ext[1..].ToUpperInvariant();
        if (mime != null)
        {
            if (mime.StartsWith("video/")) return "MP4";
            if (mime.StartsWith("audio/")) return "M4A";
            if (mime == "application/pdf") return "PDF";
        }
        return "File";
    }

    public static async Task<Info> Probe(string url, string refr)
    {
        var name = NameOf(url);
        var path = new Uri(url).AbsolutePath.ToLowerInvariant();
        try
        {
            using var http = Client(refr);
            if (path.EndsWith(".m3u8")) return new Info(name, FormatOf(path, null), Mb(await HlsBytes(http, url), true));
            using var req = new HttpRequestMessage(HttpMethod.Head, url);
            using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
            long len = resp.Content.Headers.ContentLength ?? 0;
            if (len <= 0 || !resp.IsSuccessStatusCode)
            {
                using var g = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
                len = g.Content.Headers.ContentLength ?? 0;
                return new Info(name, FormatOf(path, g.Content.Headers.ContentType?.MediaType), Mb(len));
            }
            return new Info(name, FormatOf(path, resp.Content.Headers.ContentType?.MediaType), Mb(len));
        }
        catch { return new Info(name, FormatOf(path, null), "Unknown size"); }
    }

    static async Task<long> HlsBytes(HttpClient http, string url)
    {
        var txt = await http.GetStringAsync(url);
        long bw = 0;
        if (txt.Contains("#EXT-X-STREAM-INF"))
        {
            var lines = txt.Split('\n').Select(l => l.Trim()).ToList();
            string? best = null;
            for (int i = 0; i < lines.Count - 1; i++)
            {
                if (!lines[i].StartsWith("#EXT-X-STREAM-INF")) continue;
                var m = Regex.Match(lines[i], @"BANDWIDTH=(\d+)");
                long b = m.Success ? long.Parse(m.Groups[1].Value) : 0;
                if (b > bw || best == null) { bw = b; best = lines[i + 1]; }
            }
            url = new Uri(new Uri(url), best!).ToString();
            txt = await http.GetStringAsync(url);
        }
        double dur = 0;
        foreach (Match m in Regex.Matches(txt, @"#EXTINF:([\d.]+)"))
            dur += double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        if (bw > 0 && dur > 0) return (long)(bw / 8.0 * dur);
        var segs = txt.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("#")).ToList();
        if (segs.Count == 0) return 0;
        using var req = new HttpRequestMessage(HttpMethod.Head, new Uri(new Uri(url), segs[0]));
        using var r = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
        return (r.Content.Headers.ContentLength ?? 0) * segs.Count;
    }
}
