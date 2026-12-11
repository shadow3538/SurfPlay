using System.Text.RegularExpressions;

namespace SurfPlay;

// Quality labels written in a page's HTML: <source size="720">, or {"file":"…","label":"720p"}.
// Same rules as the browser's in-page scan (GenericScanJs in BrowserPage).
internal static class PageQuality
{
    const string Q = "(2160|1440|1080|720|576|480|360|240|144)";

    // "text" must already have \/ and &amp; unescaped. Returns absolute media URL -> height.
    public static Dictionary<string, int> Read(string text, string pageUrl)
    {
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        if (!Uri.TryCreate(pageUrl, UriKind.Absolute, out var page)) return map;
        void Add(Match url, Match quality)
        {
            if (url.Success && quality.Success && Uri.TryCreate(page, url.Groups[1].Value, out var u) && (u.Scheme == "http" || u.Scheme == "https"))
                map.TryAdd(u.AbsoluteUri, int.Parse(quality.Groups[1].Value));
        }
        const RegexOptions Opt = RegexOptions.IgnoreCase;
        foreach (Match tag in Regex.Matches(text, @"<(?:source|video)\b[^>]{0,1500}>", Opt))
            Add(Regex.Match(tag.Value, @"\ssrc\s*=\s*[""']([^""']+)[""']", Opt),
                Regex.Match(tag.Value, @"\s(?:size|label|res|data-res|data-quality)\s*=\s*[""'][^""']*?(?<![0-9])" + Q + @"(?![0-9])", Opt));
        foreach (var o in Regex.Matches(text, @"\{[^{}]{0,1500}\}").Take(20000))
            Add(Regex.Match(o.Value, @"[""']?\b(?:file|src|url|videoUrl|video_url|link)[""']?\s*:\s*[""']([^""'\s]+\.(?:mp4|m4v|webm|mov|m3u8)(?:\?[^""'\s]*)?)[""']", Opt),
                Regex.Match(o.Value, @"[""']?\b(?:label|quality|res|resolution|height)[""']?\s*:\s*[""']?(?:[0-9]{3,4}x)?" + Q + @"(?![0-9])", Opt));
        return map;
    }
}
