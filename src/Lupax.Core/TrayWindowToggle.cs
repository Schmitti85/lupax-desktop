namespace Lupax.Core;

public enum TrayClickAction { Show, Hide }

/// <summary>
/// Entscheidung für den Tray-Linksklick: Vordergrund-Fenster ausblenden,
/// sonst anzeigen/nach vorne holen. Berücksichtigt, dass der Tray-Klick das
/// Fenster oft zuerst deaktiviert (~300 ms).
/// </summary>
public static class TrayWindowToggle
{
    public const int DefaultDeactivateGraceMs = 300;

    /// <param name="windowVisible">Fenster ist Visible.</param>
    /// <param name="isForeground">Fenster ist gerade das aktive Vordergrundfenster.</param>
    /// <param name="msSinceDeactivate">Millisekunden seit Deactivate; null wenn unbekannt/nicht sichtbar.</param>
    /// <param name="deactivateGraceMs">Zeitfenster, in dem Deactivate als „war im Vordergrund“ gilt (Tray-Klick).</param>
    public static TrayClickAction Decide(
        bool windowVisible,
        bool isForeground,
        double? msSinceDeactivate,
        int deactivateGraceMs = DefaultDeactivateGraceMs)
    {
        if (!windowVisible) return TrayClickAction.Show;
        if (isForeground) return TrayClickAction.Hide;
        if (msSinceDeactivate is double ms && ms >= 0 && ms <= deactivateGraceMs)
            return TrayClickAction.Hide;
        return TrayClickAction.Show;
    }
}
