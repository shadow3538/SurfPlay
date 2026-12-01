using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;

namespace SurfPlay;

public enum ToastKind { Info, Success, Warning, Error }

public static class AppToast
{
    static Android.Views.View? _current;
    static int _version;

    public static void Show(string message, ToastKind kind = ToastKind.Info) =>
        MainThread.BeginInvokeOnMainThread(() => ShowCore(message, kind));

    static void ShowCore(string message, ToastKind kind)
    {
        var activity = Platform.CurrentActivity;
        var decor = activity?.Window?.DecorView as FrameLayout;
        if (activity == null || decor == null)
        {
            Android.Widget.Toast.MakeText(Platform.AppContext, message, ToastLength.Long)?.Show();
            return;
        }

        var version = ++_version;
        RemoveCurrent();

        var density = activity.Resources?.DisplayMetrics?.Density ?? 3f;
        int Dp(float v) => (int)(v * density);

        var (glyph, accent) = kind switch
        {
            ToastKind.Success => ("✓", "#3CBFAE"),
            ToastKind.Warning => ("!", "#F2B544"),
            ToastKind.Error => ("✕", "#F06A6A"),
            _ => ("i", "#648BFF")
        };

        var badge = new TextView(activity) { Text = glyph, Gravity = GravityFlags.Center, TextSize = 13f };
        badge.SetTextColor(Android.Graphics.Color.White);
        badge.SetTypeface(null, TypefaceStyle.Bold);
        var badgeBg = new GradientDrawable();
        badgeBg.SetShape(ShapeType.Oval);
        badgeBg.SetColor(Android.Graphics.Color.ParseColor(accent));
        badge.Background = badgeBg;

        var text = new TextView(activity) { Text = message, TextSize = 14f };
        text.SetTextColor(Android.Graphics.Color.ParseColor("#F3F5FC"));
        text.SetMaxWidth(Dp(280));

        var row = new LinearLayout(activity) { Orientation = Android.Widget.Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(Dp(12), Dp(10), Dp(16), Dp(10));
        var pill = new GradientDrawable();
        pill.SetCornerRadius(Dp(16));
        pill.SetColor(Android.Graphics.Color.ParseColor("#F2262A38"));
        row.Background = pill;
        row.Elevation = Dp(8);
        row.AddView(badge, new LinearLayout.LayoutParams(Dp(24), Dp(24)) { RightMargin = Dp(10) });
        row.AddView(text, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        row.Clickable = true;
        row.Click += (_, _) => { if (version == _version) RemoveCurrent(); };

        var lp = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Bottom | GravityFlags.CenterHorizontal)
        {
            BottomMargin = Dp(92), LeftMargin = Dp(16), RightMargin = Dp(16)
        };
        row.Alpha = 0f;
        row.TranslationY = Dp(14);
        decor.AddView(row, lp);
        _current = row;
        row.Animate()?.Alpha(1f)?.TranslationY(0f)?.SetDuration(280)?.SetInterpolator(new Android.Views.Animations.DecelerateInterpolator())?.Start();

        var duration = Math.Clamp(1800 + message.Length * 35, 2200, 6000);
        _ = Task.Delay(duration).ContinueWith(_ => MainThread.BeginInvokeOnMainThread(() =>
        {
            if (version != _version || !ReferenceEquals(_current, row)) return;
            row.Animate()?.Alpha(0f)?.TranslationY(Dp(12))?.SetDuration(220)?.SetInterpolator(new Android.Views.Animations.AccelerateInterpolator())?.Start();
            _ = Task.Delay(180).ContinueWith(__ => MainThread.BeginInvokeOnMainThread(() => { if (ReferenceEquals(_current, row)) RemoveCurrent(); }));
        }));
    }

    public static void Banner(string title, string detail, ToastKind kind = ToastKind.Info, Action? onTap = null) =>
        MainThread.BeginInvokeOnMainThread(() => BannerCore(title, detail, kind, onTap));

    static void BannerCore(string title, string detail, ToastKind kind, Action? onTap)
    {
        var activity = Platform.CurrentActivity;
        var decor = activity?.Window?.DecorView as FrameLayout;
        if (activity == null || decor == null)
        {
            Android.Widget.Toast.MakeText(Platform.AppContext, title + ": " + detail, ToastLength.Long)?.Show();
            return;
        }
        var version = ++_version;
        RemoveCurrent();
        var density = activity.Resources?.DisplayMetrics?.Density ?? 3f;
        int Dp(float v) => (int)(v * density);
        var (glyph, accent) = kind switch
        {
            ToastKind.Success => ("✓", "#3CBFAE"),
            ToastKind.Warning => ("!", "#F2B544"),
            ToastKind.Error => ("✕", "#F06A6A"),
            _ => ("↓", "#648BFF")
        };
        var badge = new TextView(activity) { Text = glyph, Gravity = GravityFlags.Center, TextSize = 17f };
        badge.SetTextColor(Android.Graphics.Color.White);
        badge.SetTypeface(null, TypefaceStyle.Bold);
        var badgeBg = new GradientDrawable();
        badgeBg.SetShape(ShapeType.Oval);
        badgeBg.SetColor(Android.Graphics.Color.ParseColor(accent));
        badge.Background = badgeBg;

        var titleView = new TextView(activity) { Text = title, TextSize = 15f };
        titleView.SetTextColor(Android.Graphics.Color.White);
        titleView.SetTypeface(null, TypefaceStyle.Bold);
        var detailView = new TextView(activity) { Text = detail, TextSize = 12.5f };
        detailView.SetTextColor(Android.Graphics.Color.ParseColor("#B8C0D8"));
        detailView.SetSingleLine(true);
        detailView.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        var texts = new LinearLayout(activity) { Orientation = Android.Widget.Orientation.Vertical };
        texts.AddView(titleView);
        if (!string.IsNullOrWhiteSpace(detail)) texts.AddView(detailView);

        var row = new LinearLayout(activity) { Orientation = Android.Widget.Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(Dp(12), Dp(11), Dp(20), Dp(11));
        var card = new GradientDrawable();
        card.SetCornerRadius(Dp(22));
        card.SetColor(Android.Graphics.Color.ParseColor("#F2181C2B"));
        card.SetStroke(Dp(1), Android.Graphics.Color.ParseColor("#66" + accent[1..]));
        row.Background = card;
        row.Elevation = Dp(12);
        row.AddView(badge, new LinearLayout.LayoutParams(Dp(38), Dp(38)) { RightMargin = Dp(12) });
        row.AddView(texts, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        row.Clickable = true;
        row.Click += (_, _) => { if (version == _version) RemoveCurrent(); onTap?.Invoke(); };

        var res = activity.Resources;
        var statusId = res?.GetIdentifier("status_bar_height", "dimen", "android") ?? 0;
        var statusBar = statusId > 0 ? res!.GetDimensionPixelSize(statusId) : Dp(28);
        var lp = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.CenterHorizontal)
        {
            TopMargin = statusBar + Dp(10), LeftMargin = Dp(14), RightMargin = Dp(14)
        };
        row.SetMinimumWidth(Dp(250));
        row.Alpha = 0f;
        row.TranslationY = -Dp(70);
        decor.AddView(row, lp);
        _current = row;
        row.Animate()?.Alpha(1f)?.TranslationY(0f)?.SetDuration(340)?.SetInterpolator(new Android.Views.Animations.DecelerateInterpolator())?.Start();

        _ = Task.Delay(kind == ToastKind.Error ? 6000 : 4200).ContinueWith(_ => MainThread.BeginInvokeOnMainThread(() =>
        {
            if (version != _version || !ReferenceEquals(_current, row)) return;
            row.Animate()?.Alpha(0f)?.TranslationY(-Dp(60))?.SetDuration(260)?.SetInterpolator(new Android.Views.Animations.AccelerateInterpolator())?.Start();
            _ = Task.Delay(240).ContinueWith(__ => MainThread.BeginInvokeOnMainThread(() => { if (ReferenceEquals(_current, row)) RemoveCurrent(); }));
        }));
    }

    static void RemoveCurrent()
    {
        var view = _current;
        _current = null;
        if (view?.Parent is ViewGroup parent)
        {
            try { parent.RemoveView(view); } catch { }
        }
    }
}
