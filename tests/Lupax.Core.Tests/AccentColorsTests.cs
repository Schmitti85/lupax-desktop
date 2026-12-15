using System.Text.Json;
using Lupax.Core;

namespace Lupax.Core.Tests;

public class AccentColorsTests
{
    [Fact]
    public void Normalize_And_Parse()
    {
        Assert.Null(AccentColors.Normalize(null));
        Assert.Null(AccentColors.Normalize(""));
        Assert.Null(AccentColors.Normalize("   "));
        Assert.Null(AccentColors.Normalize("not-a-color"));
        Assert.Equal("#0078D4", AccentColors.Normalize("#0078d4"));
        Assert.Equal("#0078D4", AccentColors.Normalize("0078D4"));
        Assert.Equal("#112233", AccentColors.Normalize("#123")); // short form
        Assert.True(AccentColors.TryParseRgb("#E81123", out int r, out int g, out int b));
        Assert.Equal(0xE8, r);
        Assert.Equal(0x11, g);
        Assert.Equal(0x23, b);
        Assert.Equal("#E81123", AccentColors.ToHex(r, g, b));
    }

    [Fact]
    public void ContrastText_LightAndDarkBackgrounds()
    {
        Assert.Equal("#000000", AccentColors.ContrastTextHex("#FFB900")); // gelb → schwarz
        Assert.Equal("#000000", AccentColors.ContrastTextHex("#7FBA00")); // lime
        Assert.Equal("#FFFFFF", AccentColors.ContrastTextHex("#0078D4")); // blau → weiß
        Assert.Equal("#FFFFFF", AccentColors.ContrastTextHex("#E81123")); // rot
        Assert.Equal("#FFFFFF", AccentColors.ContrastTextHex("#10893E")); // grün
        Assert.True(AccentColors.UseDarkTextOn(255, 185, 0));
        Assert.False(AccentColors.UseDarkTextOn(0, 120, 212));
    }

    [Fact]
    public void Presets_AreValidHex()
    {
        Assert.True(AccentColors.Presets.Length >= 8);
        foreach (var (_, hex) in AccentColors.Presets)
        {
            Assert.Equal(hex, AccentColors.Normalize(hex));
            Assert.True(AccentColors.IsPreset(hex));
        }
        Assert.False(AccentColors.IsPreset("#ABCDEF"));
        Assert.False(AccentColors.IsPreset(null));
    }

    [Fact]
    public void Settings_RoundTrip_AccentColor()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lupax-accent-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = new AppStore(dir, new PlainProtector());
            Assert.Null(store.Settings.AccentColor);

            store.Settings.AccentColor = AccentColors.Normalize("#00b7c3");
            store.Settings.CustomAccentColors = new List<string> { "#112233", "#AABBCC" };
            store.SaveSettings();

            var again = new AppStore(dir, new PlainProtector());
            Assert.Equal("#00B7C3", again.Settings.AccentColor);
            Assert.Equal(new[] { "#112233", "#AABBCC" }, again.Settings.CustomAccentColors);

            again.Settings.AccentColor = null; // wieder Windows
            again.SaveSettings();
            var third = new AppStore(dir, new PlainProtector());
            Assert.Null(third.Settings.AccentColor);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void ColorDialogCustoms_RoundTrip()
    {
        var hex = new[] { "#0078D4", "#E81123" };
        var customs = AccentColors.ToColorDialogCustoms(hex);
        Assert.Equal(16, customs.Length);
        var back = AccentColors.FromColorDialogCustoms(customs);
        Assert.Contains("#0078D4", back);
        Assert.Contains("#E81123", back);
    }

    [Fact]
    public void Settings_MissingAccent_IsBackwardsCompatible()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lupax-accent-old-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // Alte settings.json ohne AccentColor
            File.WriteAllText(Path.Combine(dir, "settings.json"), """{"Email":"a@b.c","ThemeMode":"dark","CompactMode":false}""");
            var store = new AppStore(dir, new PlainProtector());
            Assert.Null(store.Settings.AccentColor);
            Assert.Equal("dark", store.Settings.ThemeMode);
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
