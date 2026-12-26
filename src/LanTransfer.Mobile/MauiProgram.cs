using Microsoft.Extensions.Logging;

namespace LanTransfer.Mobile;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .ConfigureMauiHandlers(_ => { })
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("Manrope-Regular.ttf", "Manrope");
                fonts.AddFont("Manrope-Medium.ttf", "ManropeMedium");
                fonts.AddFont("Manrope-SemiBold.ttf", "ManropeSemiBold");
                fonts.AddFont("Manrope-Bold.ttf", "ManropeBold");
                fonts.AddFont("Manrope-ExtraBold.ttf", "ManropeExtraBold");
                fonts.AddFont("SpaceMono-Regular.ttf", "SpaceMono");
                fonts.AddFont("SpaceMono-Bold.ttf", "SpaceMonoBold");
                fonts.AddFont("VT323-Regular.ttf", "VT323");
                fonts.AddFont("PressStart2P-Regular.ttf", "PressStart2P");
                fonts.AddFont("Doto-Medium.ttf", "DotoMedium");
                fonts.AddFont("Doto-Bold.ttf", "DotoBold");
                fonts.AddFont("Doto-Black.ttf", "DotoBlack");
            });

#if DEBUG
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }
}
