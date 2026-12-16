using Lupax.Core;

namespace Lupax.Core.Tests;

public class GlassEffectTests
{
    [Fact]
    public void Clamp_And_Enabled()
    {
        Assert.Equal(0, GlassEffect.Clamp(-5));
        Assert.Equal(100, GlassEffect.Clamp(150));
        Assert.Equal(40, GlassEffect.Clamp(40));
        Assert.False(GlassEffect.IsEnabled(0));
        Assert.True(GlassEffect.IsEnabled(1));
        Assert.Equal("0 %", GlassEffect.PercentLabel(0));
        Assert.Equal("100 %", GlassEffect.PercentLabel(999));
    }

    [Fact]
    public void AcrylicTintAlpha_DecreasesWithIntensity_StronglyTransparentAt100()
    {
        Assert.Equal(255, GlassEffect.AcrylicTintAlpha(0));
        byte low = GlassEffect.AcrylicTintAlpha(10);
        byte mid = GlassEffect.AcrylicTintAlpha(50);
        byte high = GlassEffect.AcrylicTintAlpha(100);
        Assert.True(low > mid && mid > high);
        Assert.InRange(high, 20, 45);   // sehr transparent → Blur sichtbar
        Assert.InRange(mid, 70, 100);
        Assert.InRange(low, 120, 150);
    }

    [Fact]
    public void CardAlpha_StrongerThanTint_StaysReadable()
    {
        Assert.Equal(255, GlassEffect.CardAlpha(0));
        Assert.True(GlassEffect.CardAlpha(20) > GlassEffect.CardAlpha(80));
        Assert.True(GlassEffect.CardAlpha(100) >= 175);
        // Karten deckender als der Fenstertint
        Assert.True(GlassEffect.CardAlpha(50) > GlassEffect.AcrylicTintAlpha(50));
        Assert.True(GlassEffect.CardAlpha(100) > GlassEffect.AcrylicTintAlpha(100));
    }

    [Fact]
    public void Settings_RoundTrip_GlassIntensity()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lupax-glass-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = new AppStore(dir, new PlainProtector());
            Assert.Equal(0, store.Settings.GlassIntensity);

            store.Settings.GlassIntensity = 55;
            store.SaveSettings();
            var again = new AppStore(dir, new PlainProtector());
            Assert.Equal(55, again.Settings.GlassIntensity);

            File.WriteAllText(Path.Combine(dir, "settings.json"), """{"Email":"a@b.c"}""");
            var old = new AppStore(dir, new PlainProtector());
            Assert.Equal(0, old.Settings.GlassIntensity);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    sealed class PlainProtector : ISecretProtector
    {
        public byte[] Protect(byte[] data) => data;
        public byte[] Unprotect(byte[] data) => data;
    }
}
