using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace SurfPlay;

// DASH (.mpd), on demand only. A representation is either one file (BaseURL) or a list of
// segments; for segments the address is "<mpd>#sp=<representation id>" and the download engine
// turns it into a segment playlist. Protected (DRM) and live manifests give nothing.
internal static class Dash
{
    public sealed record Rep(string Id, bool Video, int Height, long Bandwidth, string Codecs, string? File, List<string>? Segments, string? Init, double Seconds);

    const int MaxSegments = 20000;

    public static bool IsMpd(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.AbsolutePath.EndsWith(".mpd", StringComparison.OrdinalIgnoreCase);

    static IEnumerable<XElement> Kids(XElement e, string name) => e.Elements().Where(x => x.Name.LocalName == name);

    public static List<Rep> Parse(string xml, Uri mpdUri)
    {
        var result = new List<Rep>();
        var mpd = XDocument.Parse(xml).Root;
        if (mpd == null || mpd.Name.LocalName != "MPD" || (string?)mpd.Attribute("type") == "dynamic") return result;
        if (mpd.Descendants().Any(x => x.Name.LocalName == "ContentProtection")) return result;
        var periods = Kids(mpd, "Period").ToList();
        if (periods.Count != 1) return result;
        var period = periods[0];
        var duration = (string?)period.Attribute("duration") ?? (string?)mpd.Attribute("mediaPresentationDuration");
        var seconds = duration == null ? 0 : System.Xml.XmlConvert.ToTimeSpan(duration).TotalSeconds;

        static Uri Base(Uri from, XElement e) => Kids(e, "BaseURL").FirstOrDefault() is { } b ? new Uri(from, b.Value.Trim()) : from;
        var periodBase = Base(Base(mpdUri, mpd), period);

        foreach (var set in Kids(period, "AdaptationSet"))
        foreach (var rep in Kids(set, "Representation"))
        {
            string Prop(string n) => (string?)rep.Attribute(n) ?? (string?)set.Attribute(n) ?? "";
            var mime = Prop("mimeType");
            if (mime.Length == 0) mime = Prop("contentType") + "/mp4";
            var video = mime == "video/mp4";
            if (!video && mime != "audio/mp4") continue; // WebM cannot be muxed into MP4 here
            var id = (string?)rep.Attribute("id");
            if (string.IsNullOrEmpty(id)) continue;
            int.TryParse(Prop("height"), out var height);
            long.TryParse(Prop("bandwidth"), out var bw);
            var url = Base(Base(periodBase, set), rep);
            var chain = new[] { period, set, rep };

            string? file = null, init = null;
            List<string>? segments = null;
            var templates = chain.SelectMany(e => Kids(e, "SegmentTemplate")).ToList();
            var list = chain.SelectMany(e => Kids(e, "SegmentList")).LastOrDefault();
            if (templates.Count > 0)
            {
                // Lower levels override the attributes of higher ones.
                string? Attr(string n) => templates.Select(t => (string?)t.Attribute(n)).LastOrDefault(v => v != null);
                long Num(string n, long fallback) => long.TryParse(Attr(n), out var v) ? v : fallback;
                var media = Attr("media");
                if (media == null) continue;
                var number = Num("startNumber", 1);
                var scale = Math.Max(1, Num("timescale", 1));
                string Fill(string pattern, long n, long time) => new Uri(url, Regex.Replace(pattern,
                    @"\$(RepresentationID|Number|Time|Bandwidth)(?:%0(\d+)d)?\$|\$\$", m =>
                    {
                        var width = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 1;
                        return m.Groups[1].Value switch
                        {
                            "RepresentationID" => id,
                            "Number" => n.ToString("D" + width),
                            "Time" => time.ToString("D" + width),
                            "Bandwidth" => bw.ToString("D" + width),
                            _ => "$"
                        };
                    })).AbsoluteUri;
                if (Attr("initialization") is { } first) init = Fill(first, number, 0);
                segments = new List<string>();
                var timeline = templates.SelectMany(t => Kids(t, "SegmentTimeline")).LastOrDefault();
                if (timeline != null)
                {
                    var entries = Kids(timeline, "S").ToList();
                    long time = 0;
                    for (var i = 0; i < entries.Count; i++)
                    {
                        if ((long?)entries[i].Attribute("t") is { } t) time = t;
                        var d = (long?)entries[i].Attribute("d") ?? 0;
                        if (d <= 0) break;
                        var repeat = (long?)entries[i].Attribute("r") ?? 0;
                        if (repeat < 0) // until the next entry, or the end of the period
                        {
                            var end = (i + 1 < entries.Count ? (long?)entries[i + 1].Attribute("t") : null) ?? (long)(seconds * scale);
                            repeat = Math.Max(0, (end - time + d - 1) / d - 1);
                        }
                        for (long k = 0; k <= repeat && segments.Count <= MaxSegments; k++, time += d)
                            segments.Add(Fill(media, number++, time));
                    }
                }
                else
                {
                    var d = Num("duration", 0);
                    if (d <= 0 || seconds <= 0) continue;
                    var count = (long)Math.Ceiling(seconds * scale / d);
                    if (count > MaxSegments) continue;
                    for (long k = 0; k < count; k++) segments.Add(Fill(media, number + k, k * d));
                }
            }
            else if (list != null)
            {
                var parts = Kids(list, "SegmentURL").ToList();
                if (parts.Any(p => p.Attribute("media") == null || p.Attribute("mediaRange") != null)) continue;
                if (Kids(list, "Initialization").FirstOrDefault() is { } first)
                {
                    if (first.Attribute("range") != null) continue;
                    init = new Uri(url, (string?)first.Attribute("sourceURL") ?? "").AbsoluteUri;
                }
                segments = parts.Select(p => new Uri(url, (string)p.Attribute("media")!).AbsoluteUri).ToList();
            }
            else if (Kids(rep, "BaseURL").Any() || Kids(set, "BaseURL").Any()) file = url.AbsoluteUri;
            else continue;

            if (segments != null && (segments.Count == 0 || segments.Count > MaxSegments)) continue;
            result.Add(new Rep(id, video, height, bw, Prop("codecs"), file, segments, init, seconds));
        }
        return result;
    }

    // Segment playlist (HLS text) for "<mpd>#sp=<id>", read by the same engine as HLS.
    public static string ToPlaylist(string xml, Uri uri)
    {
        var id = uri.Fragment.StartsWith("#sp=", StringComparison.Ordinal) ? Uri.UnescapeDataString(uri.Fragment[4..]) : "";
        var rep = Parse(xml, uri).FirstOrDefault(r => r.Id == id && r.Segments != null)
            ?? throw new IOException("This DASH stream is protected, live or no longer available");
        var text = new System.Text.StringBuilder("#EXTM3U\n");
        if (rep.Init != null) text.Append("#EXT-X-MAP:URI=\"").Append(rep.Init).Append("\"\n");
        foreach (var segment in rep.Segments!) text.Append("#EXTINF:1,\n").Append(segment).Append('\n');
        return text.Append("#EXT-X-ENDLIST\n").ToString();
    }
}
