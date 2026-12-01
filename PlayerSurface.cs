using AndroidX.Media3.UI;
using Microsoft.Maui.Handlers;

namespace SurfPlay;

public class PlayerSurface : View
{
    static readonly List<WeakReference<PlayerSurface>> All = new();
    public PlayerSurface() { lock (All) All.Add(new(this)); }
    public bool Suspended;
    public PlayerView? Native => (Handler as PlayerSurfaceHandler)?.PlatformView;

    public Action? OnSwipeUp, OnSwipeDown, OnTap;

    public static void ReattachAll()
    {
        lock (All)
            foreach (var w in All)
                if (w.TryGetTarget(out var s) && s.IsVisible && !s.Suspended && s.Native is not null) PlayerManager.Attach(s);
    }
}

public class PlayerSurfaceHandler : ViewHandler<PlayerSurface, PlayerView>
{
    public PlayerSurfaceHandler() : base(ViewMapper) { }
    protected override PlayerView CreatePlatformView()
    {
        var v = new PlayerView(Context) { UseController = true };
        v.SetShowNextButton(false);
        v.SetShowPreviousButton(false);
        v.SetShowRewindButton(false);
        v.SetShowFastForwardButton(false);
        PlayerGestures.Attach(v, () => VirtualView?.OnSwipeUp, () => VirtualView?.OnSwipeDown, () => VirtualView?.OnTap);
        return v;
    }
}

public static class LiveUi
{
    static readonly string[] Names = { "exo_progress", "exo_position", "exo_duration", "exo_time" };

    public static void Apply(PlayerView? v)
    {
        try
        {
            if (v?.Context is not { } ctx) return;
            var live = PlaybackService.IsLive;
            foreach (var name in Names)
            {
                var id = ctx.Resources?.GetIdentifier(name, "id", ctx.PackageName) ?? 0;
                if (id == 0) continue;
                var child = v.FindViewById(id);
                if (child != null) child.Visibility = live ? Android.Views.ViewStates.Gone : Android.Views.ViewStates.Visible;
            }
        }
        catch (Exception ex) { Android.Util.Log.Warn("SurfPlay.LiveUi", ex.GetType().Name); }
    }
}

public static class PlayerGestures
{
    public static void Attach(PlayerView v, Func<Action?> up, Func<Action?> down, Func<Action?> tap)
    {
        var gd = new Android.Views.GestureDetector(v.Context!, new DoubleTapSeek(v, tap));
        float x0 = 0, y0 = 0;
        var dens = v.Context!.Resources!.DisplayMetrics!.Density;
        v.Touch += (_, e) =>
        {
            var ev = e.Event!;
            if (ev.ActionMasked == Android.Views.MotionEventActions.Down) { x0 = ev.GetX(); y0 = ev.GetY(); }
            else if (ev.ActionMasked == Android.Views.MotionEventActions.Up)
            {
                var dy = ev.GetY() - y0; var dx = ev.GetX() - x0;
                if (Math.Abs(dy) > 60 * dens && Math.Abs(dy) > Math.Abs(dx) * 1.5f)
                {
                    var cb = dy < 0 ? up() : down();
                    if (cb != null) { cb(); e.Handled = true; return; }
                }
            }
            gd.OnTouchEvent(ev);
            e.Handled = true;
        };
    }
}

class DoubleTapSeek : Android.Views.GestureDetector.SimpleOnGestureListener
{
    readonly PlayerView _v;
    readonly Func<Action?> _tap;
    public DoubleTapSeek(PlayerView v, Func<Action?> tap) { _v = v; _tap = tap; }

    public override bool OnDown(Android.Views.MotionEvent? e) => true;

    public override bool OnSingleTapConfirmed(Android.Views.MotionEvent? e)
    {
        var t = _tap();
        if (t != null) { t(); return true; }
        if (_v.IsControllerFullyVisible) _v.HideController(); else _v.ShowController();
        return true;
    }

    public override bool OnDoubleTap(Android.Views.MotionEvent? e)
    {
        if (_tap() != null || PlaybackService.IsLive) return false;
        var p = PlaybackService.Player;
        if (p == null || e == null) return false;
        var pos = p.CurrentPosition;
        p.SeekTo(Math.Max(0, e.GetX() < _v.Width / 2f ? pos - 10000 : pos + 10000));
        return true;
    }
}
