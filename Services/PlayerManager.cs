namespace SurfPlay;

public static class PlayerManager
{
    public enum Owner { None, Browser, Native }

    public sealed record PlaybackSnapshot(
        Owner Source,
        string MediaId,
        string Title,
        long PositionMs,
        long DurationMs,
        bool IsPlaying,
        bool IsBackground,
        bool AudioOnly,
        int QualityHeight,
        string NetworkProfile);

    static readonly object Sync = new();
    static Owner _owner;
    static string? _mediaId;

    public static Owner CurrentOwner
    {
        get
        {
            var player = PlaybackService.Player;
            var id = player?.CurrentMediaItem?.MediaId;
            lock (Sync)
            {
                if (string.IsNullOrEmpty(id)) { _mediaId = null; return _owner = Owner.None; }
                if (id.StartsWith("yt:", StringComparison.Ordinal)) { _mediaId = id; return _owner = Owner.Native; }
                if (id.StartsWith("bg:", StringComparison.Ordinal) || id.StartsWith("bgweb:", StringComparison.Ordinal))
                { _mediaId = id; return _owner = Owner.Browser; }
                _mediaId = id;
                return _owner = Owner.None;
            }
        }
    }

    public static bool IsNativeSession => CurrentOwner == Owner.Native;
    public static bool IsBrowserSession => CurrentOwner == Owner.Browser;

    public static PlaybackSnapshot Snapshot
    {
        get
        {
            var player = PlaybackService.Player;
            var source = CurrentOwner;
            var mediaId = player?.CurrentMediaItem?.MediaId ?? "";
            var title = player?.CurrentMediaItem?.MediaMetadata?.Title?.ToString() ?? "";
            var position = player == null ? 0 : Math.Max(0, player.CurrentPosition);
            var duration = player == null ? 0 : Math.Max(0, player.Duration);
            var playing = player != null && player.PlayWhenReady && player.PlaybackState == 3;
            var background = !PlaybackService.VideoOn && !PlaybackService.AudioOnly;
            return new PlaybackSnapshot(source, mediaId, title, position, duration, playing,
                background, PlaybackService.AudioOnly, PlaybackService.CurrentQualityHeight,
                NetworkManager.Profile);
        }
    }

    public static void BeginNativeSession(string mediaId)
    {
        VideoStreamCache.KeepOnly(mediaId);
        lock (Sync)
        {
            _owner = Owner.Native;
            _mediaId = mediaId;
        }
        PlaybackService.BrowserMode = false;
    }

    public static void BeginBrowserSession(string mediaId)
    {
        VideoStreamCache.KeepOnly(mediaId);
        lock (Sync)
        {
            _owner = Owner.Browser;
            _mediaId = mediaId;
        }
        PlaybackService.BrowserMode = true;
        PlaybackService.CurrentQualityHeight = 0;
    }

    public static void Attach(PlayerSurface surface)
    {
        var native = surface.Native;
        if (native == null) return;
        var player = PlaybackService.Player;
        native.Player = null;
        native.Player = player;
        LiveUi.Apply(native);
        if (player?.CurrentMediaItem?.MediaId is { } id && id.StartsWith("yt:", StringComparison.Ordinal))
            BeginNativeSession(id);
    }

    public static void Detach(PlayerSurface surface)
    {
        if (surface.Native is { } native) native.Player = null;
    }

    public static void EndNativeSession(bool stopPlayback)
    {
        lock (Sync)
        {
            if (_owner != Owner.Native && !IsNativeMediaId(_mediaId)) return;
            _owner = Owner.None;
            _mediaId = null;
        }

        PlaybackService.Next = null;
        PlaybackService.Prev = null;
        PlaybackService.OnEnded = null;
        PlaybackService.OnNearEnd = null;
        if (stopPlayback && PlaybackService.Player is { } player)
        {
            player.Stop();
            player.ClearMediaItems();
            PlaybackService.SetAudioOnly(false);
            PlaybackService.CurrentQualityHeight = 0;
            PlaybackService.BrowserMode = false;
        }
    }

    public static void EndBrowserSession()
    {
        lock (Sync)
        {
            if (_owner != Owner.Browser) return;
            _owner = Owner.None;
            _mediaId = null;
        }
        PlaybackService.CurrentQualityHeight = 0;
    }

    public static bool BrowserMayPrepare()
    {
        var id = PlaybackService.Player?.CurrentMediaItem?.MediaId;
        return string.IsNullOrEmpty(id) || id.StartsWith("bg:", StringComparison.Ordinal) || id.StartsWith("bgweb:", StringComparison.Ordinal);
    }

    static bool IsNativeMediaId(string? id) => id?.StartsWith("yt:", StringComparison.Ordinal) == true;
}
