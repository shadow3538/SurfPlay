using System.Collections.Concurrent;
using System.Net;
using System.Text.RegularExpressions;
using Bitmap = Android.Graphics.Bitmap;
using BitmapFactory = Android.Graphics.BitmapFactory;

namespace SurfPlay;

public static class Favicons
{
    const int MaxIconBytes = 512 * 1024;
    const int MaxHtmlBytes = 96 * 1024;
    const int MaxPx = 128;
    static readonly TimeSpan Fresh = TimeSpan.FromDays(14);
    static readonly TimeSpan NegativeFresh = TimeSpan.FromDays(3);

    static readonly ConcurrentDictionary<string, Task<string?>> InFlight = new();
    static readonly ConcurrentDictionary<string, string> Memory = new();
    const int MaxMemoryEntries = 128;
    static readonly SemaphoreSlim Gate = new(3, 3);

    public static void TrimMemory() => Memory.Clear();

    static void Remember(string host, string path)
    {
        Memory[host] = path;

        if (Memory.Count > MaxMemoryEntries)
        {
            foreach (var key in Memory.Keys.Take(Memory.Count - MaxMemoryEntries / 2))
            {
                if (!string.Equals(key, host, StringComparison.OrdinalIgnoreCase))
                    Memory.TryRemove(key, out _);
            }
        }
    }
    static readonly Lazy<HttpClient> Http = new(() =>
    {
        var h = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 4, ConnectTimeout = TimeSpan.FromSeconds(5) })
        { Timeout = TimeSpan.FromSeconds(8) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Linux; Android 11) AppleWebKit/537.36 Chrome/120 Mobile Safari/537.36");
        return h;
    });

    static string Dir
    {
        get
        {
            var d = CacheManager.IconDir;
            Directory.CreateDirectory(d);
            return d;
        }
    }

    static string KeyFor(string host) =>
        Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(host.ToLowerInvariant())))[..16];

    public static async Task<ImageSource?> GetAsync(string pageUrl)
    {
        try
        {
            if (!Uri.TryCreate(pageUrl, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps)) return null;
            var path = await FindAsync(u).ConfigureAwait(false);
            if (path == null || !File.Exists(path)) return null;

            return ImageSource.FromStream(() => File.OpenRead(path));
        }
        catch { return null; }
    }

    public static void Load(string pageUrl, Action<ImageSource> show)
    {
        _ = Task.Run(async () =>
        {
            var src = await GetAsync(pageUrl).ConfigureAwait(false);
            if (src != null) MainThread.BeginInvokeOnMainThread(() => { try { show(src); } catch { } });
        });
    }

    static Task<string?> FindAsync(Uri site)
    {
        var host = site.Host;
        if (Memory.TryGetValue(host, out var known) && File.Exists(known)) return Task.FromResult<string?>(known);
        var key = KeyFor(host);
        var png = Path.Combine(Dir, key + ".png");
        var none = Path.Combine(Dir, key + ".none");
        if (File.Exists(png) && DateTime.UtcNow - File.GetLastWriteTimeUtc(png) < Fresh) { Remember(host, png); return Task.FromResult<string?>(png); }
        if (File.Exists(none) && DateTime.UtcNow - File.GetLastWriteTimeUtc(none) < NegativeFresh)
            return Task.FromResult<string?>(File.Exists(png) ? png : null);
        return InFlight.GetOrAdd(key, _ => Task.Run(async () =>
        {
            try { return await DownloadAsync(site, png, none).ConfigureAwait(false); }
            finally { InFlight.TryRemove(key, out Task<string?>? _); }
        }));
    }

    static async Task<string?> DownloadAsync(Uri site, string png, string none)
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var candidates = new List<Uri>();
            foreach (var c in await DeclaredIconsAsync(site).ConfigureAwait(false)) if (!candidates.Contains(c)) candidates.Add(c);
            var standard = new Uri(site, "/favicon.ico");
            if (!candidates.Contains(standard)) candidates.Add(standard);

            var tried = 0;
            foreach (var c in candidates)
            {
                if (++tried > 4) break;
                var bytes = await FetchBytesAsync(c, MaxIconBytes).ConfigureAwait(false);
                if (bytes == null) continue;
                if (SavePng(bytes, png)) { Remember(site.Host, png); TryDelete(none); return png; }
            }
            try { File.WriteAllBytes(none, Array.Empty<byte>()); } catch { }
            return File.Exists(png) ? png : null;
        }
        catch { return File.Exists(png) ? png : null; }
        finally { Gate.Release(); }
    }

    static readonly Regex LinkTag = new(@"<link\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex Attr = new(@"([a-zA-Z\-:]+)\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))", RegexOptions.Compiled);

    static async Task<List<Uri>> DeclaredIconsAsync(Uri site)
    {
        var found = new List<(Uri Uri, int Size)>();
        try
        {
            using var resp = await Http.Value.GetAsync(new Uri(site, "/"), HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return new();
            var baseUri = resp.RequestMessage?.RequestUri ?? site;
            await using var s = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false);
            var buf = new byte[MaxHtmlBytes];
            var n = 0;
            while (n < buf.Length) { var r = await s.ReadAsync(buf.AsMemory(n, buf.Length - n)).ConfigureAwait(false); if (r <= 0) break; n += r; }
            var html = System.Text.Encoding.UTF8.GetString(buf, 0, n);
            var head = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
            if (head > 0) html = html[..head];
            foreach (Match m in LinkTag.Matches(html))
            {
                string rel = "", href = "", sizes = "";
                foreach (Match a in Attr.Matches(m.Value))
                {
                    var v = a.Groups[2].Success ? a.Groups[2].Value : a.Groups[3].Success ? a.Groups[3].Value : a.Groups[4].Value;
                    switch (a.Groups[1].Value.ToLowerInvariant()) { case "rel": rel = v.ToLowerInvariant(); break; case "href": href = WebUtility.HtmlDecode(v); break; case "sizes": sizes = v; break; }
                }
                if (href.Length == 0 || !rel.Contains("icon") || rel.Contains("mask-icon")) continue;
                if (href.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) continue;
                if (!Uri.TryCreate(baseUri, href, out var abs) || (abs.Scheme != Uri.UriSchemeHttp && abs.Scheme != Uri.UriSchemeHttps)) continue;
                if (abs.AbsolutePath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) continue;
                var size = 0;
                var sm = Regex.Match(sizes, @"(\d+)x\d+");
                if (sm.Success) int.TryParse(sm.Groups[1].Value, out size);
                else if (rel.Contains("apple-touch")) size = 180;
                found.Add((abs, size));
            }
        }
        catch { }

        return found.OrderByDescending(f => f.Size is >= 32 and <= 192 ? 1000 + f.Size : f.Size).Select(f => f.Uri).ToList();
    }

    static async Task<byte[]?> FetchBytesAsync(Uri uri, int max)
    {
        try
        {
            using var resp = await Http.Value.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            var type = resp.Content.Headers.ContentType?.MediaType ?? "";
            if (type.Contains("html", StringComparison.OrdinalIgnoreCase) || type.Contains("svg", StringComparison.OrdinalIgnoreCase)) return null;
            if (resp.Content.Headers.ContentLength is > 0 and var len && len > max) return null;
            await using var s = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false);
            using var ms = new MemoryStream();
            var buf = new byte[16 * 1024];
            int r;
            while ((r = await s.ReadAsync(buf).ConfigureAwait(false)) > 0)
            {
                ms.Write(buf, 0, r);
                if (ms.Length > max) return null;
            }
            return ms.Length >= 16 ? ms.ToArray() : null;
        }
        catch { return null; }
    }

    static bool SavePng(byte[] data, string png)
    {
        Bitmap? bmp = null, scaled = null;
        try
        {
            var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
            BitmapFactory.DecodeByteArray(data, 0, data.Length, bounds);
            if (bounds.OutWidth < 8 || bounds.OutHeight < 8) return false;
            var sample = 1;
            while (Math.Max(bounds.OutWidth, bounds.OutHeight) / (sample * 2) >= MaxPx) sample *= 2;
            bmp = BitmapFactory.DecodeByteArray(data, 0, data.Length, new BitmapFactory.Options { InSampleSize = sample });
            if (bmp == null) return false;
            var big = Math.Max(bmp.Width, bmp.Height);
            if (big > MaxPx)
            {
                var f = (float)MaxPx / big;
                scaled = Bitmap.CreateScaledBitmap(bmp, Math.Max(1, (int)(bmp.Width * f)), Math.Max(1, (int)(bmp.Height * f)), true);
            }
            var tmp = png + ".tmp";
            using (var fs = File.Create(tmp)) (scaled ?? bmp).Compress(Bitmap.CompressFormat.Png!, 100, fs);
            File.Move(tmp, png, true);
            return true;
        }
        catch { return false; }
        finally { scaled?.Dispose(); bmp?.Dispose(); }
    }

    static void TryDelete(string path) { try { if (File.Exists(path)) File.Delete(path); } catch { } }
}
