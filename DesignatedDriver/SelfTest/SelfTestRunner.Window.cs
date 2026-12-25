using DesignatedDriver.Core;

namespace DesignatedDriver.SelfTest;

/// <summary>Window placement checks: the main window is centred on the monitor's work area and never larger than it.</summary>
public static partial class SelfTestRunner
{
    private static void WindowPlacementChecks(Action<bool, string> check)
    {
        // A second monitor to the right of a 1920-wide primary, with a 40-unit taskbar at the bottom.
        var wide = new WindowRect(1920, 0, 2560, 1400);
        var fits = WindowPlacement.CentreAndFit(1180, 820, wide);
        check(fits == new WindowRect(2610, 290, 1180, 820), "Placement: a window that fits keeps its size and is centred on that monitor");

        // A laptop monitor at 150% scaling: 1280 by 720 units, 48 of them taskbar.
        var small = new WindowRect(0, 0, 1280, 672);
        var shrunk = WindowPlacement.CentreAndFit(1180, 820, small);
        check(shrunk == new WindowRect(50, 0, 1180, 672), "Placement: a window taller than the work area is shrunk to it and stays centred across");

        // A portrait monitor to the left of the primary, narrower than the window on both counts.
        var portrait = new WindowRect(-1080, -200, 1080, 1880);
        var both = WindowPlacement.CentreAndFit(1180, 820, portrait);
        check(both == new WindowRect(-1080, 330, 1080, 820), "Placement: a window wider than the work area takes its full width");

        foreach (var (area, result) in new[] { (wide, fits), (small, shrunk), (portrait, both) })
        {
            check(result.Left >= area.Left && result.Top >= area.Top && result.Right <= area.Right && result.Bottom <= area.Bottom,
                $"Placement: the result lies inside the work area at {area.Left},{area.Top}");
        }

        // The difference window, in device pixels (issue 256): a 1920 by 1080 monitor at 100% above a 3456 by 2160 one at 225%.
        var upper = new WindowRect(1674, -1080, 1920, 1032);
        var main = new WindowRect(0, 0, 3456, 2052);
        check(WindowPlacement.CentreOver(900, 640, 1, new WindowRect(2627, -1080, 974, 1039), upper) == new WindowRect(2664, -881, 900, 640),
            "Placement: the difference window is centred over the app at its own size on a 100% monitor (issue 256)");
        check(WindowPlacement.CentreOver(900, 640, 2.25, new WindowRect(300, 100, 2655, 1845), main) == new WindowRect(615, 302, 2025, 1440),
            "Placement: on a 225% monitor the difference window takes 2.25 times the pixels (issue 256)");
        check(WindowPlacement.CentreOver(900, 640, 1, new WindowRect(2620, -548, 974, 800), upper) == new WindowRect(2657, -688, 900, 640)
            && WindowPlacement.CentreOver(900, 640, 1, new WindowRect(1400, -1300, 700, 500), upper) == new WindowRect(1674, -1080, 900, 640),
            "Placement: over an app that hangs off the screen, the difference window is moved inside the work area (issue 256)");
        var laptop = new WindowRect(0, 0, 1280, 672);
        check(WindowPlacement.CentreOver(900, 640, 1.5, laptop, laptop) == laptop,
            "Placement: on a small screen the difference window is shrunk to the work area (issue 256)");
    }
}
