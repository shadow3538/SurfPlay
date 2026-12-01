using Android.App;
using Android.Content;
using Android.Content.PM;
using AndroidX.Media3.Common;
using AndroidX.Media3.ExoPlayer;
using AndroidX.Media3.Session;

namespace SurfPlay;

[Service(Exported = true, ForegroundServiceType = ForegroundService.TypeMediaPlayback)]
[IntentFilter(new[] { "androidx.media3.session.MediaSessionService" })]
public class PlaybackService : MediaSessionService
{
    public static IExoPlayer? Player;
    MediaSession? _session;

    const int WifiMinBufferMs = 20000;
    const int WifiMaxBufferMs = 60000;
    const int MobileMinBufferMs = 15000;
    const int MobileMaxBufferMs = 40000;
    public const int MinBufferMs = WifiMinBufferMs;
    public static int TargetBufferMs => NetworkManager.IsWifi ? WifiMinBufferMs : MobileMinBufferMs;
    public static bool VideoOn = true;
    public static bool AppVisible = true;
    public static bool AudioOnly;
    public static bool BrowserMode;
    public static bool IsLive;
    public static int CurrentQualityHeight;
    public static Action? Next, Prev;

    public static Action? OnEnded;
    public static Action? OnNearEnd;
    static readonly SemaphoreSlim EnsureGate = new(1, 1);

    static Android.OS.Handler? _tickHandler;
    static bool _tickOn, _endedHandled;
    static string? _nearEndFor;
    static Android.OS.PowerManager.WakeLock? _wake;

    public static async Task<IExoPlayer> Ensure()
    {
        if (Player != null) return Player;
        await EnsureGate.WaitAsync();
        try
        {
            if (Player != null) return Player;
            var ctx = Platform.AppContext;
            ctx.StartService(new Intent(ctx, typeof(PlaybackService)));
            for (int i = 0; i < 120 && Player == null; i++) await Task.Delay(50);
            return Player ?? throw new InvalidOperationException(
                "PlaybackService did not initialize its Media3 player within 6 seconds.");
        }
        finally { EnsureGate.Release(); }
    }

    public static void SetAudioOnly(bool a) { AudioOnly = a; SetVideo(AppVisible); }

    public static void SetVideo(bool on)
    {
        on = on && !AudioOnly;
        VideoOn = on;
        var p = Player;
        if (p == null) return;
        var trackParameters = p.TrackSelectionParameters;
        if (trackParameters == null) return;
        p.TrackSelectionParameters = trackParameters.BuildUpon()!.SetTrackTypeDisabled(2, !on)!.Build()!;
    }

    public override void OnCreate()
    {
        base.OnCreate();
        var attrs = new AndroidX.Media3.Common.AudioAttributes.Builder().SetUsage(1)!.SetContentType(3)!.Build()!;

        var onWifi = NetworkManager.IsWifi;
        var minBuffer = onWifi ? WifiMinBufferMs : MobileMinBufferMs;
        var maxBuffer = onWifi ? WifiMaxBufferMs : MobileMaxBufferMs;
        var lc = new DefaultLoadControl.Builder()
            .SetBufferDurationsMs(minBuffer, maxBuffer, 1000, 2500)!
            .SetPrioritizeTimeOverSizeThresholds(true)!
            .Build()!;

        Player = new ExoPlayerBuilder(this).SetLoadControl(lc)!.SetWakeMode(2)!
            .SetAudioAttributes(attrs, true)!.SetHandleAudioBecomingNoisy(true)!.Build();
        var launch = new Android.Content.Intent(this, typeof(MainActivity));
        launch.AddFlags(Android.Content.ActivityFlags.SingleTop | Android.Content.ActivityFlags.ClearTop);
        launch.PutExtra("open_player", true);
        var pi = PendingIntent.GetActivity(this, 7, launch, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        var player = Player ?? throw new InvalidOperationException("Media player initialization failed.");
        _session = new MediaSession.Builder(this, new NavPlayer(player)).SetSessionActivity(pi)!.Build();
        AddSession(_session);
        StartTicker();
    }

    static void StartTicker()
    {
        if (_tickOn) return;
        _tickOn = true;
        _tickHandler = new Android.OS.Handler(Android.OS.Looper.MainLooper!);
        _tickHandler.PostDelayed(Tick, 500);
    }

    static void Tick()
    {
        if (!_tickOn) return;
        try { ReleaseProxyIfNeeded(); Pump(); }
        catch (Exception ex) { Android.Util.Log.Warn("SurfPlay.Playback", ex.GetType().Name); }
        _tickHandler?.PostDelayed(Tick, 500);
    }

    static void ReleaseProxyIfNeeded()
    {
        if (!AppVisible || !BrowserMode) BackgroundPlayer.EndProxy();
    }

    static void Pump()
    {
        var p = Player;
        if (p == null) return;
        var state = p.PlaybackState;

        if (p.PlayWhenReady && (state == 2 || state == 3)) HoldWake();
        else ReleaseWake();

        BackgroundPlayer.Sync();

        var browserPlaylist = BrowserMode && !string.IsNullOrEmpty(BackgroundPlayer.PlaylistId);
        if (state == 3 && (AutoPlay.Enabled || browserPlaylist) && p.RepeatMode == 0)
        {
            var d = p.Duration;
            var left = d > 0 ? d - p.CurrentPosition : long.MaxValue;
            if (BrowserMode && left < 90_000) BackgroundPlayer.QueueNextIfNeeded();
            if (left < 90_000)
            {
                var mid = p.CurrentMediaItem?.MediaId;
                if (mid != _nearEndFor) { _nearEndFor = mid; OnNearEnd?.Invoke(); }
            }
        }

        if (state == 4)
        {
            if (!_endedHandled)
            {
                _endedHandled = true;
                if (AutoPlay.Enabled) OnEnded?.Invoke();
            }
        }
        else _endedHandled = false;
    }

    static void HoldWake()
    {
        try
        {
            var wake = _wake;
            if (wake == null)
            {
                var pm = Platform.AppContext.GetSystemService(Context.PowerService) as Android.OS.PowerManager
                    ?? throw new InvalidOperationException("Android PowerManager is unavailable.");
                wake = pm.NewWakeLock(Android.OS.WakeLockFlags.Partial, "SurfPlay:handover")
                    ?? throw new InvalidOperationException("Could not create wake lock.");
                wake.SetReferenceCounted(false);
                _wake = wake;
            }
            if (!wake.IsHeld) wake.Acquire(60_000);
        }
        catch (Exception ex) { Android.Util.Log.Warn("SurfPlay.Playback", ex.GetType().Name); }
    }

    static void ReleaseWake()
    {
        try
        {
            if (_wake?.IsHeld == true) _wake.Release();
        }
        catch (Exception ex) { Android.Util.Log.Warn("SurfPlay.Playback", "Wake release: " + ex.GetType().Name); }
    }

    public override MediaSession? OnGetSession(MediaSession.ControllerInfo? info) => info != null && (info.IsTrusted || info.PackageName == PackageName) ? _session : null;

    public override void OnTaskRemoved(Android.Content.Intent? rootIntent)
    {
        ReleaseWake();
        try { Player?.Stop(); Player?.ClearMediaItems(); } catch { }
        BackgroundPlayer.ResetForServiceShutdown();
        PlaybackState.Set(PlayState.Stopped, "task-removed");
        StopSelf();
    }

    public override void OnDestroy()
    {
        _tickOn = false;
        BackgroundPlayer.ResetForServiceShutdown();
        ReleaseWake();
        OnEnded = null; OnNearEnd = null;
        _session?.Release(); Player?.Release(); Player = null; _session = null;
        BrowserMode = false; AudioOnly = false; VideoOn = true; CurrentQualityHeight = 0; IsLive = false;
        base.OnDestroy();
    }
}

class NavPlayer : ForwardingPlayer
{
    public NavPlayer(IPlayer p) : base(p) { }
    public override PlayerCommands AvailableCommands => base.AvailableCommands!.BuildUpon()!.Add(7)!.Add(9)!.Build()!;
    public override bool IsCommandAvailable(int command) => command == 7 || command == 9 || base.IsCommandAvailable(command);
    public override void Play() { if (BrowserProxy.Active) BrowserProxy.SetPlaying(true); else base.Play(); }
    public override void Pause() { if (BrowserProxy.Active) BrowserProxy.SetPlaying(false); else base.Pause(); }
    public override void SeekToNext()
    {
        if (BrowserProxy.Active) { BrowserProxy.Next(); return; }
        if (PlaybackService.Next != null) PlaybackService.Next();
        else if (PlaybackService.BrowserMode) BackgroundPlayer.SkipNext();
        else base.SeekToNext();
    }
    public override void SeekToPrevious()
    {
        if (BrowserProxy.Active) { BrowserProxy.Previous(); return; }
        if (PlaybackService.Prev != null) PlaybackService.Prev(); else base.SeekToPrevious();
    }
}
