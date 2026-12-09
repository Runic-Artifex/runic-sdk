using RunicArtifex.Platform;

namespace RunicArtifex.Desktop.Internal;

// The one conversion between AppKit's screen coordinates and Runic Artifex's on macOS (B-3, D045.3). AppKit measures points
// right and up from the bottom-left corner of the primary screen (NSScreen.screens[0], the one with the menu bar, whose
// frame origin is always 0,0); Runic Artifex, like Windows, GTK, Electron and Tauri, measures right and down from its top-left
// corner. X stays; a rectangle's top is primaryHeight - (bottom + height). Screens above the primary get negative
// tops, screens left of it negative lefts, and screens of another height need nothing else: only the primary screen's
// height defines the flip. The flip is its own inverse. The macOS host converts at its boundary only: positions it
// takes (MoveAsync, X and Y, a placement) and rectangles it reports (window state, monitors); everything between, such
// as fitting a placement to the visible frames, stays in AppKit's coordinates. Portable, so Linux CI tests it.
internal static class MacOsCoordinates
{
    // A rectangle's AppKit bottom edge to its Runic Artifex top edge, and back.
    internal static double FlipY(double y, double height, double primaryHeight) => primaryHeight - (y + height);

    // An AppKit rectangle (a screen's frame or visible frame) in Runic Artifex's coordinates, rounded to whole points.
    internal static DesktopRect ToTopLeft(double x, double y, double width, double height, double primaryHeight) =>
        new(Round(x), Round(FlipY(y, height, primaryHeight)), Round(width), Round(height));

    // Whether X and Y of a placement are AppKit's bottom-left corner of the frame: saved by Runic Artifex 0.11 or earlier
    // (no origin) or marked so. Unknown values count as top-left, as the enum's documentation says.
    internal static bool IsBottomLeft(DesktopWindowPlacement? placement) =>
        placement is { Origin: null or DesktopCoordinateOrigin.BottomLeft };

    // The AppKit y of the frame's bottom edge (setFrameOrigin:) for a requested y: the top-left corner's y of a frame
    // frameHeight high (title bar included), or, for a legacy placement, already the bottom edge.
    internal static double FrameBottom(int y, double frameHeight, double primaryHeight, bool bottomLeft) =>
        bottomLeft ? y : FlipY(y, frameHeight, primaryHeight);

    // The AppKit bottom edge of a frame that a move gives the window (MoveAsync, SetBoundsAsync): a frame whose top would
    // be behind a menu bar, or above the top of a screen it overlaps without reaching another screen there, moves down
    // until its top touches that screen's visible frame, just below the menu bar, where the title bar stays reachable;
    // setFrameOrigin: and setFrame:display: would take such a frame as it is. (The window that went back to the frame it
    // had opened at in #1000 was shown while a closed full-screen window's space animated out, and went back as well
    // from a frame below the menu bar.) A screen whose visible frame reaches its top (the menu bar hidden) keeps a frame
    // at the screen's top. Screens are frames and visible frames in AppKit's coordinates; the frame keeps its position
    // where no screen is above or below it.
    internal static double BottomBelowMenuBar(double x, double bottom, double width, double height,
        IReadOnlyList<(Rect Frame, Rect Visible)> screens)
    {
        const double tolerance = 0.5;
        var top = bottom + height;
        bool Overlaps(Rect screen) => x < screen.X + screen.Width && x + width > screen.X;
        // The top on a screen below its menu bar, the Dock's strip included: the title bar is reachable there.
        foreach (var (frame, visible) in screens)
        {
            if (Overlaps(frame) && top > frame.Y + tolerance && top <= visible.Top + tolerance) return bottom;
        }
        double? limit = null;
        foreach (var (frame, visible) in screens)
        {
            // A screen the frame overlaps whose visible top is below the frame's top.
            if (!Overlaps(frame) || bottom >= frame.Top || top <= visible.Top + tolerance) continue;
            if (limit is not { } current || visible.Top > current) limit = visible.Top;
        }
        return limit is { } visibleTop ? visibleTop - height : bottom;
    }

    // A rectangle in AppKit's coordinates: origin bottom-left, y up.
    internal readonly record struct Rect(double X, double Y, double Width, double Height)
    {
        internal double Top => Y + Height;
    }

    // The position a window host reports for an AppKit frame: its top-left corner, rounded to whole points.
    internal static (int X, int Y) FrameTopLeft(double x, double y, double frameHeight, double primaryHeight) =>
        (Round(x), Round(FlipY(y, frameHeight, primaryHeight)));

    private static int Round(double value) =>
        (int)Math.Clamp(Math.Round(value), int.MinValue, int.MaxValue);
}
