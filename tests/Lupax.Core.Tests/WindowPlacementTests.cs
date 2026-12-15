namespace Lupax.Core.Tests;

public class WindowPlacementTests
{
    static ScreenArea Primary => new(0, 0, 1920, 1040, true, @"\\.\DISPLAY1");
    static ScreenArea Secondary => new(1920, 0, 1600, 900, false, @"\\.\DISPLAY2");

    [Fact]
    public void NoSavedPosition_UsesBottomRightOfPreferredOrPrimary()
    {
        var screens = new[] { Primary, Secondary };
        var r = WindowPlacement.Resolve(null, null, 340, 400, screens, preferredFallback: Secondary, margin: 12);
        Assert.False(r.FromSaved);
        Assert.Equal(1920 + 1600 - 340 - 12, r.X);
        Assert.Equal(0 + 900 - 400 - 12, r.Y);

        var r2 = WindowPlacement.Resolve(null, null, 340, 400, screens, margin: 12);
        Assert.Equal(1920 - 340 - 12, r2.X);
        Assert.Equal(1040 - 400 - 12, r2.Y);
    }

    [Fact]
    public void SavedMonitorPresent_RestoresAndDoesNotJumpToPrimary()
    {
        var screens = new[] { Primary, Secondary };
        int sx = 1920 + 100, sy = 50;
        var r = WindowPlacement.Resolve(sx, sy, 340, 400, screens, savedDeviceName: Secondary.DeviceName);
        Assert.True(r.FromSaved);
        Assert.Equal(sx, r.X);
        Assert.Equal(sy, r.Y);
    }

    [Fact]
    public void SavedMonitorGone_FallsBackToPrimaryBottomRight()
    {
        var screens = new[] { Primary }; // Secondary disconnected
        var r = WindowPlacement.Resolve(2000, 100, 340, 400, screens, savedDeviceName: @"\\.\DISPLAY2", margin: 12);
        Assert.False(r.FromSaved);
        Assert.Equal(1920 - 340 - 12, r.X);
        Assert.Equal(1040 - 400 - 12, r.Y);
    }

    [Fact]
    public void PartiallyOffScreen_ClampsIntoSameMonitor()
    {
        var screens = new[] { Primary, Secondary };
        // Fenster hängt rechts unten über den Rand von Secondary
        int sx = 1920 + 1600 - 100; // nur 100px auf dem Monitor
        int sy = 900 - 50;
        var r = WindowPlacement.Resolve(sx, sy, 340, 400, screens, savedDeviceName: Secondary.DeviceName);
        Assert.True(r.FromSaved);
        Assert.Equal(1920 + 1600 - 340, r.X);
        Assert.Equal(900 - 400, r.Y);
        // Nicht auf Primary gesprungen
        Assert.True(r.X >= Secondary.X);
    }

    [Fact]
    public void HeaderFullyVisible_FindsHostWithoutDeviceName()
    {
        var screens = new[] { Primary, Secondary };
        int sx = 1920 + 20, sy = 10;
        Assert.True(WindowPlacement.HeaderFullyVisible(Secondary, sx, sy, 340, 28));
        var host = WindowPlacement.FindHost(screens, sx, sy, 340, 400, 28);
        Assert.Equal(Secondary.DeviceName, host!.Value.DeviceName);
        var r = WindowPlacement.Resolve(sx, sy, 340, 400, screens);
        Assert.Equal(sx, r.X);
        Assert.Equal(sy, r.Y);
    }

    [Fact]
    public void BackwardsCompatible_MissingSettings_IsDefaultPlacement()
    {
        var r = WindowPlacement.Resolve(null, null, 340, 380, new[] { Primary });
        Assert.False(r.FromSaved);
    }
}
