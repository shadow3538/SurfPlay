using AndroidX.Core.View;

namespace SurfPlay;

public static class SystemUi
{
    public const string HideNavKey = "hide_navbar";

    public static void Apply()
    {
        try
        {
            var window = Platform.CurrentActivity?.Window;
            var decor = window?.DecorView;
            if (window == null || decor == null) return;
            var controller = WindowCompat.GetInsetsController(window, decor);
            if (controller == null) return;
            var bars = WindowInsetsCompat.Type.NavigationBars();
            if (Preferences.Get(HideNavKey, false))
            {
                controller.SystemBarsBehavior = WindowInsetsControllerCompat.BehaviorShowTransientBarsBySwipe;
                controller.Hide(bars);
            }
            else controller.Show(bars);
        }
        catch {   }
    }
}
