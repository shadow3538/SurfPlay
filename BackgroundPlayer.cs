using AndroidX.Media3.Common;
using AndroidX.Media3.DataSource;
using AndroidX.Media3.ExoPlayer.Source;
using AndroidX.Media3.ExoPlayer.Hls;
using YoutubeExplode.Videos.Streams;

namespace SurfPlay;

public static class BackgroundPlayer
{
    static readonly SemaphoreSlim Gate = new(1, 1);
    static string? _preparedId;
    static string? _preparedMediaId;
    static DateTime _preparedAtUtc;
    public static string? PreparingId { get; private set; }

    public static string? PlaylistId { get; set; }
    static (string forId, string nextId)? _hint;
    static string? _repeatOneVideoId;
    static string? _queuedForMediaId;
    static bool _queueing;
    static string? _skipInProgressFor;
    static readonly Dictionary<string, string> Titles = new();

    public static void SetNextHint(string forId, string nextId) => _hint = (forId, nextId);

    public static void SetRepeatOne(string videoId, bool enabled)
    {
        if (string.IsNullOrWhiteSpace(videoId)) return;
        _repeatOneVideoId = enabled ? videoId : null;
        var p = PlaybackService.Player;
        if (p?.CurrentMediaItem?.MediaId == "bg:" + videoId)
            p.RepeatMode = enabled ? 1 : 0;
    }

    static bool IsRepeatOne(string videoId) => _repeatOneVideoId == videoId;

    public static string? CurrentVideoId
    {
        get
        {
            var id = PlaybackService.Player?.CurrentMediaItem?.MediaId;
            return id != null && id.StartsWith("bg:", StringComparison.Ordinal) ? id.Substring(3) : null;
        }
    }

    public static string TitleOf(string id) => Titles.TryGetValue(id, out var t) ? t : "YouTube";

    static AudioOnlyStreamInfo? PickAudio(StreamManifest manifest)
    {
        var streams = Pick.Audios(manifest).ToList();
        if (streams.Count == 0) return null;
        var target = NetworkManager.IsWifi ? 128_000L : 96_000L;
        return streams.OrderBy(x => Math.Abs(x.Bitrate.BitsPerSecond - target)).FirstOrDefault();
    }

    static MediaItem BuildItem(string id, string url, string title)
    {
        Titles[id] = string.IsNullOrWhiteSpace(title) ? "YouTube" : title;
        var metadataBuilder = new MediaMetadata.Builder();
        metadataBuilder.SetTitle(Titles[id]);
        metadataBuilder.SetArtist("YouTube · SurfPlay Browser");
        var artworkUri = Android.Net.Uri.Parse($"https://i.ytimg.com/vi/{id}/hqdefault.jpg");
        if (artworkUri != null) metadataBuilder.SetArtworkUri(artworkUri);
        var metadata = metadataBuilder.Build();

        var itemBuilder = new MediaItem.Builder();
        itemBuilder.SetUri(url);
        itemBuilder.SetMediaId("bg:" + id);
        itemBuilder.SetCustomCacheKey(VideoStreamCache.Key("bg:" + id, "a"));
        itemBuilder.SetMediaMetadata(metadata);
        return itemBuilder.Build() ?? throw new InvalidOperationException("Media3 could not build the background media item.");
    }

    public static void Sync()
    {
        var mid = PlaybackService.Player?.CurrentMediaItem?.MediaId;
        if (mid == null || !mid.StartsWith("bg:", StringComparison.Ordinal) || _preparedMediaId == mid) return;
        _preparedMediaId = mid;
        VideoStreamCache.KeepOnly(mid);
        _preparedId = mid.Substring(3);
        _preparedAtUtc = DateTime.UtcNow;
        if (!IsRepeatOne(_preparedId))
        {
            _repeatOneVideoId = null;
            try { PlaybackService.Player!.RepeatMode = 0; } catch { }
        }
    }

    public static void QueueNextIfNeeded()
    {
        if (_queueing) return;
        var p = PlaybackService.Player;
        var mid = p?.CurrentMediaItem?.MediaId;
        if (p == null || mid == null || !mid.StartsWith("bg:", StringComparison.Ordinal)) return;
        if (IsRepeatOne(mid.Substring(3))) { p.RepeatMode = 1; return; }
        if (_queuedForMediaId == mid || p.MediaItemCount > p.CurrentMediaItemIndex + 1) return;
        _queueing = true;
        _queuedForMediaId = mid;
        var playlistId = PlaylistId;
        var hint = _hint;
        _ = Task.Run(async () =>
        {
            try { await QueueNextAsync(mid.Substring(3), mid, playlistId, hint); }
            catch (Exception ex)
            {
                Android.Util.Log.Warn("SurfPlay.Playback", ex.GetType().Name);
                if (_queuedForMediaId == mid) _queuedForMediaId = null;
            }
            finally { _queueing = false; }
        });
    }

    static async Task QueueNextAsync(string id, string mid, string? playlistId, (string forId, string nextId)? hint)
    {
        if (IsRepeatOne(id)) return;
        var next = await YtNext.ResolveAsync(id, playlistId, hint);
        if (next == null) return;
        var manifest = await Yt.Man(next);
        var audio = PickAudio(manifest);
        if (audio == null) return;
        var title = await YtNext.TitleAsync(next);
        var item = BuildItem(next, audio.Url, title);
        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            var p = PlaybackService.Player;
            if (p == null || p.CurrentMediaItem?.MediaId != mid) return;
            if (IsRepeatOne(id)) { p.RepeatMode = 1; return; }
            if (p.MediaItemCount > p.CurrentMediaItemIndex + 1) return;
            p.RepeatMode = 0;
            p.AddMediaSource(CreateFactory().CreateMediaSource(item));
        });
    }

    public static void SkipNext()
    {
        var p = PlaybackService.Player;
        var mid = p?.CurrentMediaItem?.MediaId;
        if (p == null || mid == null || !mid.StartsWith("bg:", StringComparison.Ordinal)) return;
        if (_skipInProgressFor == mid) return;
        _skipInProgressFor = mid;
        _repeatOneVideoId = null;
        p.RepeatMode = 0;
        _ = Task.Run(async () =>
        {
            try
            {
                QueueNextIfNeeded();
                for (var attempt = 0; attempt < 120; attempt++)
                {
                    var moved = await MainThread.InvokeOnMainThreadAsync(() =>
                    {
                        var current = PlaybackService.Player;
                        if (current == null || current.CurrentMediaItem?.MediaId != mid) return true;
                        if (current.MediaItemCount <= current.CurrentMediaItemIndex + 1) return false;
                        current.SeekToNextMediaItem();
                        current.PlayWhenReady = true;
                        return true;
                    });
                    if (moved) return;
                    await Task.Delay(100);
                }
                Android.Util.Log.Warn("SurfPlay.Playback", "Notification next timed out waiting for the next stream");
            }
            catch (Exception ex) { Android.Util.Log.Warn("SurfPlay.Playback", "Notification next: " + ex.GetType().Name); }
            finally { if (_skipInProgressFor == mid) _skipInProgressFor = null; }
        });
    }

    public static bool IsActive => PlaybackService.Player?.CurrentMediaItem?.MediaId?.StartsWith("bg", StringComparison.Ordinal) == true;
    public static bool IsPrepared(string id) => _preparedId == id &&
        PlaybackService.Player?.CurrentMediaItem?.MediaId == "bg:" + id;
    static bool IsPreparedMedia(string mediaId) => _preparedMediaId == mediaId &&
        PlaybackService.Player?.CurrentMediaItem?.MediaId == mediaId;

    const string WebUa = "Mozilla/5.0 (Linux; Android 11) AppleWebKit/537.36 Chrome/120 Mobile Safari/537.36";

    static ProgressiveMediaSource.Factory CreateFactory() => new(VideoStreamCache.Factory(WebUa));

    public static async Task<bool> PrepareAsync(string id, string title, long posMs)
    {
        if (IsPrepared(id) && DateTime.UtcNow - _preparedAtUtc < TimeSpan.FromMinutes(3)) return true;
        await Gate.WaitAsync();
        try
        {
            if (IsPrepared(id) && DateTime.UtcNow - _preparedAtUtc < TimeSpan.FromMinutes(3)) return true;

            PreparingId = id;
            var p = await PlaybackService.Ensure();

            if (!PlayerManager.BrowserMayPrepare()) return false;

            var manifest = await Yt.Man(id);

            if (!PlayerManager.BrowserMayPrepare()) return false;

            var audio = PickAudio(manifest);
            if (audio == null) return false;

            PlaybackService.BrowserMode = true;
            PlaybackService.Next = null;
            PlaybackService.Prev = null;
            p.RepeatMode = IsRepeatOne(id) ? 1 : 0;
            var item = BuildItem(id, audio.Url, title);

            _queuedForMediaId = null;
            // PlayWhenReady survives Stop(). If it is still true here, Prepare() takes audio focus
            // and the WebView video (the one being watched) gets paused by the system.
            p.PlayWhenReady = false;
            p.Stop();
            p.SetMediaSource(CreateFactory().CreateMediaSource(item), Math.Max(0, posMs));
            PlayerManager.BeginBrowserSession("bg:" + id);
            p.Prepare();
            p.PlayWhenReady = false;
            _preparedId = id;
            _preparedMediaId = "bg:" + id;
            _preparedAtUtc = DateTime.UtcNow;
            return true;
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("SurfPlay.Playback", ex.GetType().Name);
            _preparedId = null;
            PlaybackService.BrowserMode = false;
            return false;
        }
        finally { PreparingId = null; Gate.Release(); }
    }

    public static async Task<bool> PrepareExternalAsync(string url, string title, long posMs)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)) return false;
        var path = uri.AbsolutePath.ToLowerInvariant();

        if (path.EndsWith(".jpg") || path.EndsWith(".jpeg") || path.EndsWith(".png") ||
            path.EndsWith(".webp") || path.EndsWith(".gif") || path.EndsWith(".avif")) return false;
        var key = "bgweb:" + url.GetHashCode(StringComparison.Ordinal).ToString("X8");
        if (IsPreparedMedia(key) && DateTime.UtcNow - _preparedAtUtc < TimeSpan.FromMinutes(3)) return true;
        await Gate.WaitAsync();
        try
        {
            if (IsPreparedMedia(key) && DateTime.UtcNow - _preparedAtUtc < TimeSpan.FromMinutes(3)) return true;
            var p = await PlaybackService.Ensure();
            if (!PlayerManager.BrowserMayPrepare()) return false;

            var metadata = new MediaMetadata.Builder()
                .SetTitle(string.IsNullOrWhiteSpace(title) ? "Browser media" : title)!
                .SetArtist("SurfPlay Browser")!.Build();
            var item = new MediaItem.Builder().SetUri(url)!.SetMediaId(key)!.SetMediaMetadata(metadata)!.SetCustomCacheKey(VideoStreamCache.Key(key, "m"))!.Build();
            PlaybackService.BrowserMode = true;
            PlaybackService.Next = null; PlaybackService.Prev = null;
            p.PlayWhenReady = false; // before Prepare(): see PrepareAsync
            p.RepeatMode = 0;
            _repeatOneVideoId = null;
            if (path.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase))
            {
                var http = new DefaultHttpDataSource.Factory().SetUserAgent(
                    "Mozilla/5.0 (Linux; Android 11) AppleWebKit/537.36 Chrome/120 Mobile Safari/537.36");
                p.SetMediaSource(new HlsMediaSource.Factory(http).CreateMediaSource(item), Math.Max(0, posMs));
            }
            else p.SetMediaSource(CreateFactory().CreateMediaSource(item), Math.Max(0, posMs));
            PlayerManager.BeginBrowserSession(key);
            p.Prepare();
            p.PlayWhenReady = false;
            _preparedId = null;
            _preparedMediaId = key;
            _preparedAtUtc = DateTime.UtcNow;
            return true;
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("SurfPlay.Playback", ex.GetType().Name);
            _preparedMediaId = null;
            return false;
        }
        finally { Gate.Release(); }
    }

    public static async Task<bool> StartExternal(string url, string title, long posMs)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)) return false;
        var path = uri.AbsolutePath.ToLowerInvariant();
        if (path.EndsWith(".jpg") || path.EndsWith(".jpeg") || path.EndsWith(".png") || path.EndsWith(".webp") || path.EndsWith(".gif")) return false;
        await Gate.WaitAsync();
        try
        {
            var p = await PlaybackService.Ensure();
            if (!PlayerManager.BrowserMayPrepare()) return false;
            var key = "bgweb:" + url.GetHashCode(StringComparison.Ordinal).ToString("X8");
            var metadata = new MediaMetadata.Builder().SetTitle(string.IsNullOrWhiteSpace(title) ? "Browser video" : title)!
                .SetArtist("SurfPlay Browser")!.Build();
            var item = new MediaItem.Builder().SetUri(url)!.SetMediaId(key)!.SetMediaMetadata(metadata)!.SetCustomCacheKey(VideoStreamCache.Key(key, "m"))!.Build();
            PlaybackService.BrowserMode = true;
            PlaybackService.Next = null; PlaybackService.Prev = null;
            p.RepeatMode = 0;
            _repeatOneVideoId = null;
            if (path.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase))
            {
                var http = new DefaultHttpDataSource.Factory().SetUserAgent(
                    "Mozilla/5.0 (Linux; Android 11) AppleWebKit/537.36 Chrome/120 Mobile Safari/537.36");
                var hls = new HlsMediaSource.Factory(http).CreateMediaSource(item);
                p.SetMediaSource(hls, Math.Max(0, posMs));
            }
            else p.SetMediaSource(CreateFactory().CreateMediaSource(item), Math.Max(0, posMs));
            PlayerManager.BeginBrowserSession(key);
            p.Prepare();
            p.PlayWhenReady = true;
            _preparedId = null;
            _preparedMediaId = key;
            _preparedAtUtc = DateTime.UtcNow;
            return true;
        }
        catch { return false; }
        finally { Gate.Release(); }
    }

    public static bool StartPrepared(string id, long posMs)
    {
        try
        {
            var p = PlaybackService.Player;
            if (p == null || !IsPrepared(id) || DateTime.UtcNow - _preparedAtUtc >= TimeSpan.FromMinutes(3))
                return false;
            p.RepeatMode = IsRepeatOne(id) ? 1 : 0;
            p.SeekTo(Math.Max(0, posMs));
            p.PlayWhenReady = true;
            return true;
        }
        catch { return false; }
    }

    public static bool StartPreparedExternal(string url, long posMs)
    {
        try
        {
            var key = "bgweb:" + url.GetHashCode(StringComparison.Ordinal).ToString("X8");
            var p = PlaybackService.Player;
            if (p == null || !IsPreparedMedia(key) || DateTime.UtcNow - _preparedAtUtc >= TimeSpan.FromMinutes(3)) return false;
            p.SeekTo(Math.Max(0, posMs));
            p.PlayWhenReady = true;
            return true;
        }
        catch { return false; }
    }

    static bool _proxy;
    static float _proxyOriginalVolume = 1f;

    static AndroidX.Media3.Common.AudioAttributes ProxyAttributes() =>
        new AndroidX.Media3.Common.AudioAttributes.Builder().SetUsage(1)!.SetContentType(3)!.Build()!;

    public static void SyncForeground(bool pagePlaying, long pageMs)
    {
        try
        {
            var p = PlaybackService.Player;
            var id = p?.CurrentMediaItem?.MediaId;
            if (p == null || id == null || p.PlaybackState == 1) return;
            if (!id.StartsWith("bg:", StringComparison.Ordinal) && !id.StartsWith("bgweb:", StringComparison.Ordinal)) return;
            if (!_proxy)
            {
                _proxyOriginalVolume = p.Volume;
                p.SetAudioAttributes(ProxyAttributes(), false);
                p.Volume = 0f;
                _proxy = true;
            }
            if (p.PlayWhenReady != pagePlaying) p.PlayWhenReady = pagePlaying;
            if (pagePlaying && Math.Abs(p.CurrentPosition - pageMs) > 3000) p.SeekTo(Math.Max(0, pageMs));
        }
        catch { }
    }

    public static void EndProxy()
    {
        if (!_proxy) return;
        _proxy = false;
        var restoreVolume = Math.Clamp(_proxyOriginalVolume, 0f, 1f);
        _proxyOriginalVolume = 1f;
        try
        {
            var p = PlaybackService.Player;
            if (p == null) return;
            p.Volume = restoreVolume;
            p.SetAudioAttributes(ProxyAttributes(), true);
        }
        catch { }
    }

    public static long PauseForForeground()
    {
        var p = PlaybackService.Player;
        if (p == null || !(p.CurrentMediaItem?.MediaId?.StartsWith("bg:", StringComparison.Ordinal) == true ||
            p.CurrentMediaItem?.MediaId?.StartsWith("bgweb:", StringComparison.Ordinal) == true)) return -1;
        var position = p.CurrentPosition;
        p.PlayWhenReady = false;
        return position;
    }

    public static async Task<bool> Start(string id, string title, long posMs)
    {
        if (!IsPrepared(id) || DateTime.UtcNow - _preparedAtUtc >= TimeSpan.FromMinutes(3))
        {
            if (!await PrepareAsync(id, title, posMs)) return false;
        }
        return StartPrepared(id, posMs);
    }

    public static void ResetForServiceShutdown()
    {
        EndProxy();
        _preparedId = null;
        _preparedMediaId = null;
        _preparedAtUtc = DateTime.MinValue;
        PreparingId = null;
        PlaylistId = null;
        _hint = null;
        _repeatOneVideoId = null;
        _queuedForMediaId = null;
        _queueing = false;
        _skipInProgressFor = null;
        Titles.Clear();
        PlaybackService.BrowserMode = false;
        PlaybackService.Next = null;
        PlaybackService.Prev = null;
        PlaybackService.OnEnded = null;
        PlaybackService.OnNearEnd = null;
        PlayerManager.EndBrowserSession();
        PlayerManager.EndNativeSession(stopPlayback: false);
    }

    public static long Stop()
    {
        var p = PlaybackService.Player;
        if (p == null || !(p.CurrentMediaItem?.MediaId?.StartsWith("bg:", StringComparison.Ordinal) == true ||
            p.CurrentMediaItem?.MediaId?.StartsWith("bgweb:", StringComparison.Ordinal) == true))
            return -1;
        var position = p.CurrentPosition;
        p.PlayWhenReady = false;
        p.Stop();
        p.ClearMediaItems();
        _preparedId = null;
        _preparedMediaId = null;
        _queuedForMediaId = null;
        _repeatOneVideoId = null;
        try { p.RepeatMode = 0; } catch { }
        PlaybackService.BrowserMode = false;
        PlayerManager.EndBrowserSession();
        return position;
    }
}
