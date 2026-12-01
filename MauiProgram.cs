namespace SurfPlay;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp() =>
        MauiApp.CreateBuilder()
            .UseMauiApp<App>()
            .ConfigureMauiHandlers(h => h.AddHandler<PlayerSurface, PlayerSurfaceHandler>())
            .Build();
}
