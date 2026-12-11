using System.Text;

namespace SurfPlay;

public static class Mp4Info
{
    public sealed record Result(bool Video, bool Audio, int Width, int Height, long TotalBytes);

    static readonly HttpClient Http = Create();

    static HttpClient Create()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Linux; Android 11) AppleWebKit/537.36 Chrome/120 Mobile Safari/537.36");
        return h;
    }

    public static async Task<Result?> InspectAsync(string url, string referer)
    {
        try
        {
            var (head, total) = await ReadRange(url, referer, 0, HeadBytes).ConfigureAwait(false);
            if (head == null) return null;
            var first = Parse(head, head.Length, total);

            // The "moov" box (resolution, tracks) is often at the END of an MP4, or longer than the
            // first 128 KB. Fetch it from its real offset; otherwise such files have no height.
            var moov = MoovOutside(head, total);
            if (moov < 0) return first;
            var (tail, _) = await ReadRange(url, referer, moov, MoovBytes).ConfigureAwait(false);
            return (tail == null ? null : Parse(tail, tail.Length, total)) ?? first;
        }
        catch { return null; }
    }

    const int HeadBytes = 131072;
    const int MoovBytes = 2 * 1024 * 1024;

    static async Task<(byte[]? Data, long Total)> ReadRange(string url, string referer, long from, int length)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(from, from + length - 1);
        if (Uri.TryCreate(referer, UriKind.Absolute, out var r)) req.Headers.Referrer = r;
        using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        // A server that ignores Range sends the file from byte 0: useless for a later offset.
        if (!resp.IsSuccessStatusCode || (from > 0 && resp.StatusCode != System.Net.HttpStatusCode.PartialContent)) return (null, 0);
        var total = resp.Content.Headers.ContentRange?.Length ?? resp.Content.Headers.ContentLength ?? 0;
        await using var s = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false);
        var buf = new byte[total > from ? (int)Math.Min(length, total - from) : length];
        var n = 0;
        while (n < buf.Length)
        {
            var k = await s.ReadAsync(buf.AsMemory(n, buf.Length - n)).ConfigureAwait(false);
            if (k <= 0) break;
            n += k;
        }
        if (n < buf.Length) Array.Resize(ref buf, n);
        return (buf, total);
    }

    // Offset to fetch when the moov box is not completely inside the first bytes; -1 = nothing to fetch.
    static long MoovOutside(byte[] b, long total)
    {
        long pos = 0;
        while (pos + 8 <= b.Length)
        {
            var p = (int)pos;
            long size = U32(b, p);
            var type = Tag(b, p + 4);
            if (pos == 0 && type != "ftyp") return -1;
            var header = 8;
            if (size == 1)
            {
                if (p + 16 > b.Length) return -1;
                size = (U32(b, p + 8) << 32) | U32(b, p + 12);
                header = 16;
            }
            if (type == "moov") return size > b.Length - pos ? pos : -1;
            if (size < header || size > long.MaxValue - pos) return -1;
            pos += size;
        }
        return pos > 0 && pos < total ? pos : -1;
    }

    static long U32(byte[] b, int p) => ((long)b[p] << 24) | ((long)b[p + 1] << 16) | ((long)b[p + 2] << 8) | b[p + 3];
    static string Tag(byte[] b, int p) => Encoding.ASCII.GetString(b, p, 4);

    static Result? Parse(byte[] b, int len, long total)
    {
        bool video = false, audio = false, sawMoov = false;
        long width = 0, height = 0, trackW = 0, trackH = 0;

        void Walk(int start, int end)
        {
            var pos = start;
            while (pos + 8 <= end)
            {
                long size = U32(b, pos);
                var type = Tag(b, pos + 4);
                var header = 8;
                if (size == 1)
                {
                    if (pos + 16 > end) break;
                    size = (U32(b, pos + 8) << 32) | U32(b, pos + 12);
                    header = 16;
                }
                else if (size == 0) size = end - pos;
                if (size < header) break;
                var body = pos + header;
                var boxEnd = (int)Math.Min(end, pos + size);
                switch (type)
                {
                    case "moov": sawMoov = true; Walk(body, boxEnd); break;
                    case "trak": trackW = trackH = 0; Walk(body, boxEnd); break;
                    case "mdia": Walk(body, boxEnd); break;
                    case "tkhd":
                        {
                            var version = b[body];
                            var off = body + 4 + (version == 1 ? 32 : 20) + 52;
                            if (off + 8 <= boxEnd) { trackW = U32(b, off) >> 16; trackH = U32(b, off + 4) >> 16; }
                            break;
                        }
                    case "hdlr":
                        if (body + 12 <= boxEnd)
                        {
                            var handler = Tag(b, body + 8);
                            if (handler == "vide") { video = true; width = Math.Max(width, trackW); height = Math.Max(height, trackH); }
                            else if (handler == "soun") audio = true;
                        }
                        break;
                }
                if (size > end - pos) break;
                pos += (int)size;
            }
        }

        try { Walk(0, len); } catch { return null; }
        if (!sawMoov || (!video && !audio)) return null;
        return new Result(video, audio, (int)width, (int)height, total);
    }
}
