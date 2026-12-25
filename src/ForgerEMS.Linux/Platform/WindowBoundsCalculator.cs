using System;

namespace ForgerEMS.Linux.Platform;

public readonly record struct WindowFitResult(
    double Width,
    double Height,
    double MinWidth,
    double MinHeight,
    int X,
    int Y,
    bool Resized,
    bool Repositioned);

/// <summary>
/// Clamps initial window dimensions and coordinates to the active screen's working area in DIPs
/// so high-DPI displays (such as 1920x1080 at 150% or 200% scaling) never open clipped off-screen.
/// </summary>
public static class WindowBoundsCalculator
{
    public const double HorizontalChromeMarginDip = 16;
    public const double VerticalChromeMarginDip = 36;
    public const double MinimumClampWidthDip = 320;
    public const double MinimumClampHeightDip = 240;

    public static WindowFitResult FitToWorkingArea(
        double requestedWidth,
        double requestedHeight,
        double minWidth,
        double minHeight,
        int workX,
        int workY,
        int workWidthPx,
        int workHeightPx,
        double scaling,
        int currentX,
        int currentY)
    {
        var effectiveScale = scaling > 0 && double.IsFinite(scaling) ? scaling : 1.0;
        var safeWorkWidthPx = Math.Max(1, workWidthPx);
        var safeWorkHeightPx = Math.Max(1, workHeightPx);

        var workDipWidth = safeWorkWidthPx / effectiveScale;
        var workDipHeight = safeWorkHeightPx / effectiveScale;

        var maxWidth = Math.Max(MinimumClampWidthDip, workDipWidth - HorizontalChromeMarginDip);
        var maxHeight = Math.Max(MinimumClampHeightDip, workDipHeight - VerticalChromeMarginDip);

        var effectiveMinWidth = Math.Min(minWidth, maxWidth);
        var effectiveMinHeight = Math.Min(minHeight, maxHeight);

        var targetWidth = Math.Clamp(requestedWidth, effectiveMinWidth, maxWidth);
        var targetHeight = Math.Clamp(requestedHeight, effectiveMinHeight, maxHeight);

        var resized = Math.Abs(targetWidth - requestedWidth) > 0.5 ||
                      Math.Abs(targetHeight - requestedHeight) > 0.5;

        var winPxWidth = (int)Math.Round(targetWidth * effectiveScale);
        var winPxHeight = (int)Math.Round(targetHeight * effectiveScale);

        var workRight = workX + safeWorkWidthPx;
        var workBottom = workY + safeWorkHeightPx;

        var outOfBounds = currentX < workX ||
                          currentY < workY ||
                          currentX + winPxWidth > workRight ||
                          currentY + winPxHeight > workBottom;

        if (!resized && !outOfBounds)
        {
            return new WindowFitResult(
                targetWidth,
                targetHeight,
                effectiveMinWidth,
                effectiveMinHeight,
                currentX,
                currentY,
                Resized: false,
                Repositioned: false);
        }

        var centeredX = workX + Math.Max(0, (safeWorkWidthPx - winPxWidth) / 2);
        var centeredY = workY + Math.Max(0, (safeWorkHeightPx - winPxHeight) / 2);

        return new WindowFitResult(
            targetWidth,
            targetHeight,
            effectiveMinWidth,
            effectiveMinHeight,
            centeredX,
            centeredY,
            Resized: resized,
            Repositioned: centeredX != currentX || centeredY != currentY);
    }
}
