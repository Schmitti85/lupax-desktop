namespace Lupax.Core.Tests;

public class TrayWindowToggleTests
{
    [Fact]
    public void Hidden_Shows()
        => Assert.Equal(TrayClickAction.Show, TrayWindowToggle.Decide(false, false, null));

    [Fact]
    public void Foreground_Hides()
        => Assert.Equal(TrayClickAction.Hide, TrayWindowToggle.Decide(true, true, null));

    [Fact]
    public void RecentlyDeactivated_ByTrayClick_Hides()
    {
        Assert.Equal(TrayClickAction.Hide, TrayWindowToggle.Decide(true, false, 50));
        Assert.Equal(TrayClickAction.Hide, TrayWindowToggle.Decide(true, false, 300));
    }

    [Fact]
    public void CoveredBehindOthers_Shows()
    {
        Assert.Equal(TrayClickAction.Show, TrayWindowToggle.Decide(true, false, 1000));
        Assert.Equal(TrayClickAction.Show, TrayWindowToggle.Decide(true, false, null));
    }

    [Fact]
    public void GraceBoundary()
    {
        Assert.Equal(TrayClickAction.Hide, TrayWindowToggle.Decide(true, false, 0));
        Assert.Equal(TrayClickAction.Show, TrayWindowToggle.Decide(true, false, 301));
    }
}
