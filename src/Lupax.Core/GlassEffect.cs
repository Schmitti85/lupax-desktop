namespace Lupax.Core;

/// <summary>
/// Glas-Design: Intensität 0–100 (0 = aus / deckend). Reine Logik für Tests und UI.
/// </summary>
public static class GlassEffect
{
    public const int MinIntensity = 0;
    public const int MaxIntensity = 100;
    public const int DefaultIntensity = 0;

    public static int Clamp(int intensity) => Math.Clamp(intensity, MinIntensity, MaxIntensity);

    public static bool IsEnabled(int intensity) => Clamp(intensity) > 0;

    /// <summary>
    /// Alpha des DWM-Acrylic-Tints (0–255). Intensität hoch → Tint schwächer (gläserner).
    /// Bei 0 irrelevant (Glas aus).
    /// </summary>
    public static byte AcrylicTintAlpha(int intensity)
    {
        int i = Clamp(intensity);
        if (i <= 0) return 255;
        // 1 % → ~220, 100 % → ~55 (Blur bleibt sichtbar, UI lesbar)
        return (byte)Math.Clamp(220 - (i * 165 / 100), 55, 220);
    }

    /// <summary>
    /// Deckkraft der gezeichneten Flächen über dem Glas (0–255). Höhere Intensität → etwas transparentere Panels.
    /// </summary>
    public static byte PanelAlpha(int intensity)
    {
        int i = Clamp(intensity);
        if (i <= 0) return 255;
        return (byte)Math.Clamp(245 - (i * 70 / 100), 160, 245);
    }

    /// <summary>Kurztext für Slider, z. B. „45 %“.</summary>
    public static string PercentLabel(int intensity) => Clamp(intensity) + " %";
}
