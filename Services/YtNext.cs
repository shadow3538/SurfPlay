using System.Text.RegularExpressions;
using YoutubeExplode.Playlists;

namespace SurfPlay;

public static class YtNext
{
    const string DesktopUa = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36";
    static readonly HttpClient Http = new(new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(8) };
    static string? _plId;
    static List<string>? _plIds;

    public static async Task<string?> ResolveAsync(string currentId, string? playlistId, (string forId, string nextId)? hint)
    {
        if (!string.IsNullOrEmpty(playlistId))
        {
            var (known, next) = await FromPlaylist(playlistId, currentId);
            if (known) return next;
            var panel = await FromPlaylistPanel(playlistId, currentId);
            if (panel.known) return panel.next;
            if (hint is { } ph && ph.forId == currentId && ph.nextId != currentId) return ph.nextId;
            return null;
        }
        if (hint is { } h && h.forId == currentId && h.nextId != currentId) return h.nextId;
        return await FromWatchPage(currentId);
    }

    static async Task<(bool known, string? next)> FromPlaylist(string playlistId, string currentId)
    {
        try
        {
            if (_plId != playlistId || _plIds == null)
            {
                var pid = PlaylistId.TryParse(playlistId);
                if (pid == null) return (false, null);
                var ids = new List<string>();
                await foreach (var v in Yt.C.Playlists.GetVideosAsync(pid.Value))
                {
                    ids.Add(v.Id.Value);
                    if (ids.Count >= 1000) break;
                }
                _plId = playlistId; _plIds = ids;
            }
            var i = _plIds.IndexOf(currentId);
            if (i < 0) return (false, null);
            return (true, i + 1 < _plIds.Count ? _plIds[i + 1] : null);
        }
        catch { return (false, null); }
    }

    static async Task<(bool known, string? next)> FromPlaylistPanel(string playlistId, string currentId)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://www.youtube.com/watch?v={currentId}&list={playlistId}");
            req.Headers.TryAddWithoutValidation("User-Agent", DesktopUa);
            req.Headers.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9");
            req.Headers.TryAddWithoutValidation("Cookie", "CONSENT=YES+1; SOCS=CAI");
            using var res = await Http.SendAsync(req);
            var html = await res.Content.ReadAsStringAsync();
            var ids = new List<string>();
            foreach (Match m in Regex.Matches(html, "\"playlistPanelVideoRenderer\":\\{.{0,3000}?\"videoId\":\"([A-Za-z0-9_-]{11})\"", RegexOptions.Singleline))
                if (!ids.Contains(m.Groups[1].Value)) ids.Add(m.Groups[1].Value);
            var i = ids.IndexOf(currentId);
            if (i < 0) return (false, null);
            return (true, i + 1 < ids.Count ? ids[i + 1] : null);
        }
        catch { return (false, null); }
    }

    static async Task<string?> FromWatchPage(string id)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://www.youtube.com/watch?v=" + id);
            req.Headers.TryAddWithoutValidation("User-Agent", DesktopUa);
            req.Headers.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9");
            req.Headers.TryAddWithoutValidation("Cookie", "CONSENT=YES+1; SOCS=CAI");
            using var res = await Http.SendAsync(req);
            var html = await res.Content.ReadAsStringAsync();

            var i = html.IndexOf("\"autoplay\":{\"autoplay\"", StringComparison.Ordinal);
            if (i >= 0)
            {
                var m = Regex.Match(html.Substring(i, Math.Min(4000, html.Length - i)), "\"videoId\":\"([A-Za-z0-9_-]{11})\"");
                if (m.Success && m.Groups[1].Value != id) return m.Groups[1].Value;
            }

            foreach (Match m in Regex.Matches(html, "\"compactVideoRenderer\":\\{\"videoId\":\"([A-Za-z0-9_-]{11})\""))
                if (m.Groups[1].Value != id) return m.Groups[1].Value;
            foreach (Match m in Regex.Matches(html, "\"lockupViewModel\":\\{\"contentImage\".{0,1500}?\"contentId\":\"([A-Za-z0-9_-]{11})\""))
                if (m.Groups[1].Value != id) return m.Groups[1].Value;
        }
        catch { }
        return null;
    }

    public static async Task<string> TitleAsync(string id)
    {
        try
        {
            var t = Yt.C.Videos.GetAsync(id).AsTask();
            if (await Task.WhenAny(t, Task.Delay(5000)) == t) return (await t).Title;
        }
        catch { }
        return "YouTube";
    }
}
