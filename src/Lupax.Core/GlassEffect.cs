namespace Lupax.Core;

/// <summary>
/// Glas-Design: Intensität 0–100 (0 = aus / deckend). Reine Logik für Tests und UI.
/// Acrylic-Tint-Alpha steuert die DWM-/Composition-Tint-Deckkraft (niedriger = mehr Blur sichtbar).
/// </summary>
public static class GlassEffect
{
    public const int MinIntensity = 0;
    public const int MaxIntensity = 100;
    public const int DefaultIntensity = 0;

    public static int Clamp(int intensity) => Math.Clamp(intensity, MinIntensity, MaxIntensity);

    public static bool IsEnabled(int intensity) => Clamp(intensity) > 0;

    /// <summary>
    /// Alpha des Acrylic-Tints (0–255) für GradientColor / Backdrop.
    /// Intensität hoch → Tint sehr schwach, Blur klar sichtbar.
    /// 1 % ≈ 150, 50 % ≈ 85, 100 % ≈ 28.
    /// </summary>
    public static byte AcrylicTintAlpha(int intensity)
    {
        int i = Clamp(intensity);
        if (i <= 0) return 255;
        // Linear: 150 → 28
        return (byte)Math.Clamp(150 - (i * 122 / 100), 28, 150);
    }

    /// <summary>
    /// Empfohlene Deckkraft für Karten/Zeilen über dem Glas (stärker als der Fenstertint, Lesbarkeit).
    /// 1 % ≈ 230, 100 % ≈ 175.
    /// </summary>
    public static byte CardAlpha(int intensity)
    {
        int i = Clamp(intensity);
        if (i <= 0) return 255;
        return (byte)Math.Clamp(230 - (i * 55 / 100), 175, 230);
    }

    /// <summary>Kurztext für Slider, z. B. „45 %“.</summary>
    public static string PercentLabel(int intensity) => Clamp(intensity) + " %";
}
