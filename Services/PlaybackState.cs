namespace SurfPlay;

public enum PlayState { Stopped, Full, Floating, Background }

public static class PlaybackState
{
    static readonly object Sync = new();
    static PlayState _current = PlayState.Stopped;
    static PlayState _beforeBackground = PlayState.Stopped;

    public static PlayState Current { get { lock (Sync) return _current; } }

    public static bool Set(PlayState to, string reason)
    {
        lock (Sync)
        {
            var from = _current;
            var ok = from != to && !(from == PlayState.Stopped && to is PlayState.Floating or PlayState.Background);
            Android.Util.Log.Info("SurfPlay.State", $"{from} -> {to} ({reason}) {(ok ? "ok" : "REJECTED")}");
            if (!ok) return false;
            _current = to;
            return true;
        }
    }

    public static void AppStopped()
    {
        lock (Sync)
        {
            if (_current is PlayState.Full or PlayState.Floating) { _beforeBackground = _current; _current = PlayState.Background; }
        }
    }

    public static void AppResumed()
    {
        lock (Sync)
        {
            if (_current == PlayState.Background) _current = _beforeBackground;
        }
    }
}
