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

    // Expands an HLS master playlist into one download option per resolution. Each option points
    // to that variant's own media playlist, so the download engine fetches exactly the quality
    // the user picked. When the audio lives in a separate playlist it travels in Item.AudioUrl and
    // the download engine merges the two. Returns empty when this is not a master playlist.
    public static async Task<List<(FacebookMedia.Item Item, Info Info)>> HlsOptionsAsync(string url, string refr)
    {
        var result = new List<(FacebookMedia.Item, Info)>();
        try
        {
            using var http = Client(refr);
            var txt = await http.GetStringAsync(url);
            if (Dash.IsMpd(url)) return DashOptions(txt, url);
            if (!txt.Contains("#EXT-X-STREAM-INF", StringComparison.Ordinal)) return result;
            var baseUri = new Uri(url);
            var lines = txt.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()).ToArray();
            var audioGroups = new Dictionary<string, string>(StringComparer.Ordinal); // group -> playlist URL
            foreach (var l in lines)
            {
                if (!l.StartsWith("#EXT-X-MEDIA:", StringComparison.Ordinal)) continue;
                if (!l.Contains("TYPE=AUDIO", StringComparison.OrdinalIgnoreCase) || !l.Contains("URI=\"", StringComparison.Ordinal)) continue;
                var g = Regex.Match(l, "GROUP-ID=\"([^\"]+)\"", RegexOptions.IgnoreCase);
                var a = Regex.Match(l, "URI=\"([^\"]+)\"");
                if (g.Success && a.Success && (!audioGroups.ContainsKey(g.Groups[1].Value) || l.Contains("DEFAULT=YES", StringComparison.OrdinalIgnoreCase)))
                    audioGroups[g.Groups[1].Value] = new Uri(baseUri, a.Groups[1].Value).ToString();
            }
            var vars = new List<(string Url, int H, long Bw, double Fps, string? Audio)>();
            for (var i = 0; i < lines.Length; i++)
            {
                if (!lines[i].StartsWith("#EXT-X-STREAM-INF:", StringComparison.Ordinal)) continue;
                var uri = lines.Skip(i + 1).FirstOrDefault(x => x.Length > 0 && !x.StartsWith('#'));
                if (uri == null) continue;
                var au = Regex.Match(lines[i], "AUDIO=\"([^\"]+)\"", RegexOptions.IgnoreCase);
                var audio = au.Success && audioGroups.TryGetValue(au.Groups[1].Value, out var audioUrl) ? audioUrl : null;
                var h = Regex.Match(lines[i], @"RESOLUTION=\d+x(\d+)", RegexOptions.IgnoreCase);
                var b = Regex.Match(lines[i], @"(?:AVERAGE-BANDWIDTH|BANDWIDTH)=(\d+)", RegexOptions.IgnoreCase);
                var f = Regex.Match(lines[i], @"FRAME-RATE=([\d.]+)", RegexOptions.IgnoreCase);
                vars.Add((new Uri(baseUri, uri).ToString(),
                    h.Success ? int.Parse(h.Groups[1].Value) : 0,
                    b.Success ? long.Parse(b.Groups[1].Value) : 0,
                    f.Success ? double.Parse(f.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0,
                    audio));
            }
            if (vars.Count == 0) return result;
            // One entry per resolution (the highest bandwidth); unknown resolutions stay separate.
            var picked = vars.Where(v => v.H > 0).GroupBy(v => v.H).Select(g => g.OrderByDescending(v => v.Bw).First())
                .OrderByDescending(v => v.H).Concat(vars.Where(v => v.H == 0).OrderByDescending(v => v.Bw)).ToList();
            double dur = 0;
            try
            {
                var low = vars.OrderBy(v => v.Bw).First();
                var t = await http.GetStringAsync(low.Url);
                foreach (Match m in Regex.Matches(t, @"#EXTINF:([\d.]+)"))
                    dur += double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            }
            catch { }
            var name = NameOf(url);
            foreach (var v in picked)
            {
                var kind = v.H > 0 ? $"{v.H}p" + (v.Fps >= 50 ? $" {Math.Round(v.Fps)}fps" : "") : $"{v.Bw / 1000} kbps";
                var size = dur > 0 && v.Bw > 0 ? Mb((long)(v.Bw / 8.0 * dur), true) : "Unknown size";
                result.Add((new FacebookMedia.Item(kind, v.Url, false, v.Audio), new Info(name, "HLS", size)));
            }
        }
        catch { result.Clear(); }
        return result;
    }

    // One entry per height (H.264 preferred, then HEVC), each paired with the best AAC audio.
    static List<(FacebookMedia.Item Item, Info Info)> DashOptions(string xml, string url)
    {
        var result = new List<(FacebookMedia.Item, Info)>();
        var mpd = url.Split('#')[0];
        var reps = Dash.Parse(xml, new Uri(mpd));
        static bool Avc(string c) => c.StartsWith("avc", StringComparison.OrdinalIgnoreCase);
        static bool Playable(string c) => c.Length == 0 || Avc(c) || c.StartsWith("hvc", StringComparison.OrdinalIgnoreCase) || c.StartsWith("hev", StringComparison.OrdinalIgnoreCase);
        string Address(Dash.Rep r) => r.File ?? mpd + "#sp=" + Uri.EscapeDataString(r.Id);
        var audios = reps.Where(r => !r.Video && (r.Codecs.Length == 0 || r.Codecs.StartsWith("mp4a", StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(r => r.Bandwidth).ToList();
        var hasAudio = reps.Any(r => !r.Video);
        var name = NameOf(mpd);
        foreach (var g in reps.Where(r => r.Video && r.Height > 0 && Playable(r.Codecs)).GroupBy(r => r.Height).OrderByDescending(x => x.Key))
        {
            var v = g.OrderByDescending(r => Avc(r.Codecs)).ThenByDescending(r => r.Bandwidth).First();
            // The engine merges two files or two segment lists, not one of each.
            var a = audios.FirstOrDefault(x => (x.File != null) == (v.File != null));
            if (hasAudio && a == null) continue; // never offer a silent file by accident
            var bytes = (long)((v.Bandwidth + (a?.Bandwidth ?? 0)) / 8.0 * v.Seconds);
            var kind = (g.Key >= 720 ? "HD " : "SD ") + g.Key + "p";
            result.Add((new FacebookMedia.Item(kind, Address(v), false, a == null ? null : Address(a)),
                new Info(name, "DASH", bytes > 0 ? Mb(bytes, true) : "Unknown size")));
        }
        return result;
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
