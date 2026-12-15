namespace Lupax.Core;

/// <summary>Arbeitsbereich eines Monitors (WorkingArea), testbar ohne WinForms.</summary>
public readonly record struct ScreenArea(int X, int Y, int Width, int Height, bool IsPrimary, string? DeviceName = null)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
}

/// <summary>Ergebnis der Fensterplatzierung.</summary>
public readonly record struct PlaceResult(int X, int Y, bool FromSaved);

/// <summary>
/// Ermittelt die Fensterposition: gespeicherte Position wiederherstellen, auf den Monitor klemmen,
/// oder unten rechts auf dem Fallback-/Primary-Monitor, wenn der Speicher-Monitor weg ist.
/// </summary>
public static class WindowPlacement
{
    /// <summary>Höhe der Kopfzeile (Titel/Status), die vollständig auf dem Monitor sichtbar sein sollte.</summary>
    public const int DefaultHeaderHeight = 28;

    public static PlaceResult Resolve(
        int? savedLeft,
        int? savedTop,
        int windowWidth,
        int windowHeight,
        IReadOnlyList<ScreenArea> screens,
        ScreenArea? preferredFallback = null,
        string? savedDeviceName = null,
        int margin = 12,
        int headerHeight = DefaultHeaderHeight)
    {
        if (screens == null || screens.Count == 0)
            return new PlaceResult(savedLeft ?? 0, savedTop ?? 0, savedLeft != null && savedTop != null);

        var fallback = PickFallback(screens, preferredFallback);

        if (savedLeft is not int sx || savedTop is not int sy)
            return BottomRight(fallback, windowWidth, windowHeight, margin);

        var host = FindHost(screens, sx, sy, windowWidth, windowHeight, headerHeight, savedDeviceName);
        if (host == null)
            return BottomRight(fallback, windowWidth, windowHeight, margin);

        var clamped = Clamp(sx, sy, windowWidth, windowHeight, host.Value);
        return new PlaceResult(clamped.X, clamped.Y, true);
    }

    static ScreenArea PickFallback(IReadOnlyList<ScreenArea> screens, ScreenArea? preferred)
    {
        if (preferred is ScreenArea p)
        {
            foreach (var s in screens)
            {
                if (SameScreen(s, p)) return s;
            }
        }
        foreach (var s in screens)
            if (s.IsPrimary) return s;
        return screens[0];
    }

    static bool SameScreen(ScreenArea a, ScreenArea b)
    {
        if (!string.IsNullOrEmpty(a.DeviceName) && a.DeviceName == b.DeviceName) return true;
        return a.X == b.X && a.Y == b.Y && a.Width == b.Width && a.Height == b.Height;
    }

    /// <summary>
    /// Monitor finden: gespeicherter Gerätename, sonst Kopfzeile vollständig sichtbar,
    /// sonst größte Schnittmenge mit dem Fensterechteck. Null = kein brauchbarer Monitor (weg).
    /// </summary>
    public static ScreenArea? FindHost(
        IReadOnlyList<ScreenArea> screens,
        int left, int top, int width, int height, int headerHeight,
        string? savedDeviceName = null)
    {
        if (!string.IsNullOrEmpty(savedDeviceName))
        {
            foreach (var s in screens)
                if (s.DeviceName == savedDeviceName) return s;
        }

        foreach (var s in screens)
            if (HeaderFullyVisible(s, left, top, width, headerHeight)) return s;

        int best = 0;
        ScreenArea? bestS = null;
        foreach (var s in screens)
        {
            int a = IntersectionArea(left, top, width, height, s);
            if (a > best) { best = a; bestS = s; }
        }
        // Mindestens ein Stück Schnittmenge – sonst gilt der Monitor als weg.
        return best > 0 ? bestS : null;
    }

    public static bool HeaderFullyVisible(ScreenArea s, int left, int top, int width, int headerHeight)
        => left >= s.X && top >= s.Y
           && left + width <= s.Right
           && top + headerHeight <= s.Bottom
           && width > 0 && headerHeight > 0;

    public static int IntersectionArea(int left, int top, int width, int height, ScreenArea s)
    {
        int x1 = Math.Max(left, s.X);
        int y1 = Math.Max(top, s.Y);
        int x2 = Math.Min(left + width, s.Right);
        int y2 = Math.Min(top + height, s.Bottom);
        int w = x2 - x1, h = y2 - y1;
        return w > 0 && h > 0 ? w * h : 0;
    }

    public static PlaceResult Clamp(int left, int top, int width, int height, ScreenArea wa)
    {
        int x = left, y = top;
        if (width >= wa.Width) x = wa.X;
        else x = Math.Max(wa.X, Math.Min(left, wa.Right - width));
        if (height >= wa.Height) y = wa.Y;
        else y = Math.Max(wa.Y, Math.Min(top, wa.Bottom - height));
        return new PlaceResult(x, y, true);
    }

    public static PlaceResult BottomRight(ScreenArea wa, int width, int height, int margin = 12)
    {
        int x = wa.Right - width - margin;
        int y = wa.Bottom - height - margin;
        x = Math.Max(wa.X, Math.Min(x, wa.Right - Math.Min(width, wa.Width)));
        y = Math.Max(wa.Y, Math.Min(y, wa.Bottom - Math.Min(height, wa.Height)));
        return new PlaceResult(x, y, false);
    }
}
