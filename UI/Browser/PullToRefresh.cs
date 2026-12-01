using Android.Views;

namespace SurfPlay;

public static class PullToRefresh
{
    public static void Attach(Android.Webkit.WebView wv, Func<bool> enabled, Action<double> onPull, Action<bool> onEnd)
    {
        var density = wv.Context!.Resources!.DisplayMetrics!.Density;
        var threshold = 96 * density;
        float x0 = 0, y0 = 0;
        bool armed = false, pulling = false;

        wv.Touch += (_, e) =>
        {
            e.Handled = false;
            var ev = e.Event;
            if (ev == null) return;
            switch (ev.ActionMasked)
            {
                case MotionEventActions.Down:
                    x0 = ev.GetX(); y0 = ev.GetY(); pulling = false;
                    armed = enabled() && wv.ScrollY == 0 && !wv.CanScrollVertically(-1);
                    break;

                case MotionEventActions.Move:
                    if (!armed) break;
                    if (wv.ScrollY != 0 || ev.PointerCount > 1)
                    {
                        armed = false;
                        if (pulling) { pulling = false; onEnd(false); }
                        break;
                    }
                    var dy = ev.GetY() - y0;
                    var dx = Math.Abs(ev.GetX() - x0);
                    if (!pulling)
                    {
                        if (dy > 24 * density && dy > dx * 1.5f) pulling = true;
                        else if (dy < -12 * density) armed = false;
                    }
                    if (pulling) onPull(Math.Clamp(dy / threshold, 0d, 1.6d));
                    break;

                case MotionEventActions.Up:
                    if (pulling)
                    {
                        var trigger = ev.GetY() - y0 >= threshold && wv.ScrollY == 0;
                        pulling = false;
                        onEnd(trigger);
                    }
                    armed = false;
                    break;

                case MotionEventActions.Cancel:
                    if (pulling) { pulling = false; onEnd(false); }
                    armed = false;
                    break;
            }
        };
    }
}
