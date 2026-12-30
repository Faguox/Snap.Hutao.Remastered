// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Remastered.UI.Windowing;

/// <summary>
/// Pure geometry helper for centering a window on the active display.
/// Zero WinUI dependencies so it can be unit-tested directly.
/// </summary>
public static class WindowPlacementHelper
{
    private const int MinWindowWidth = 320;
    private const int MinWindowHeight = 240;

    /// <summary>
    /// Computes window bounds whose geometric center matches the center of <paramref name="outerWidth"/>x<paramref name="outerHeight"/>
    /// (the display's full bounds), while clamping size and final position safely inside the display's work area.
    /// </summary>
    public static (int X, int Y, int Width, int Height) CalculateCenteredBounds(
        int outerX,
        int outerY,
        int outerWidth,
        int outerHeight,
        int workX,
        int workY,
        int workWidth,
        int workHeight,
        int desiredWidth,
        int desiredHeight)
    {
        int clampedMinWidth = Math.Min(MinWindowWidth, Math.Max(1, workWidth));
        int clampedMinHeight = Math.Min(MinWindowHeight, Math.Max(1, workHeight));
        int width = Math.Clamp(desiredWidth, clampedMinWidth, Math.Max(clampedMinWidth, workWidth));
        int height = Math.Clamp(desiredHeight, clampedMinHeight, Math.Max(clampedMinHeight, workHeight));

        int centeredX = outerX + ((outerWidth - width) / 2);
        int centeredY = outerY + ((outerHeight - height) / 2);

        int maxX = Math.Max(workX, workX + workWidth - width);
        int maxY = Math.Max(workY, workY + workHeight - height);

        int x = Math.Clamp(centeredX, workX, maxX);
        int y = Math.Clamp(centeredY, workY, maxY);

        return (x, y, width, height);
    }
}
