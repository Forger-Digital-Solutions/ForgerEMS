using ForgerEMS.Linux.Platform;
using Xunit;

namespace ForgerEMS.Linux.Tests;

public sealed class WindowBoundsCalculatorTests
{
    [Fact]
    public void Standard1080pAt100Percent_PreservesRequestedSizeAndCenteredPosition()
    {
        var fit = WindowBoundsCalculator.FitToWorkingArea(
            requestedWidth: 1280,
            requestedHeight: 820,
            minWidth: 760,
            minHeight: 460,
            workX: 0,
            workY: 0,
            workWidthPx: 1920,
            workHeightPx: 1080,
            scaling: 1.0,
            currentX: 320,
            currentY: 130);

        Assert.False(fit.Resized);
        Assert.False(fit.Repositioned);
        Assert.Equal(1280, fit.Width);
        Assert.Equal(820, fit.Height);
        Assert.Equal(320, fit.X);
        Assert.Equal(130, fit.Y);
    }

    [Fact]
    public void FullHdAt200PercentDpi_ClampsSizeAndCentersInsideScreen()
    {
        // Reproduces the exact 1920x1080 @ 200% scaling defect where 1280x820 DIPs = 2560x1640 px
        // previously opened at (-320, -280) with the left rail and modal header clipped off-screen.
        var fit = WindowBoundsCalculator.FitToWorkingArea(
            requestedWidth: 1280,
            requestedHeight: 820,
            minWidth: 760,
            minHeight: 460,
            workX: 0,
            workY: 0,
            workWidthPx: 1920,
            workHeightPx: 1080,
            scaling: 2.0,
            currentX: -320,
            currentY: -280);

        Assert.True(fit.Resized);
        Assert.True(fit.Repositioned);
        Assert.Equal(944, fit.Width);
        Assert.Equal(504, fit.Height);
        Assert.Equal(760, fit.MinWidth);
        Assert.Equal(460, fit.MinHeight);
        Assert.True(fit.X >= 0);
        Assert.True(fit.Y >= 0);
        Assert.True(fit.X + (int)(fit.Width * 2.0) <= 1920);
        Assert.True(fit.Y + (int)(fit.Height * 2.0) <= 1080);
    }

    [Fact]
    public void FullHdAt150PercentDpi_ClampsHeightInsideWorkingArea()
    {
        var fit = WindowBoundsCalculator.FitToWorkingArea(
            requestedWidth: 1280,
            requestedHeight: 820,
            minWidth: 760,
            minHeight: 460,
            workX: 0,
            workY: 28,
            workWidthPx: 1920,
            workHeightPx: 1052,
            scaling: 1.5,
            currentX: 0,
            currentY: -40);

        Assert.True(fit.Resized);
        Assert.True(fit.Repositioned);
        Assert.True(fit.Width * 1.5 <= 1920);
        Assert.True(fit.Height * 1.5 <= 1052);
        Assert.True(fit.Y >= 28);
    }

    [Fact]
    public void CompactDisplayAt200Percent_ClampsMinDimensionsSoWindowStillFits()
    {
        var fit = WindowBoundsCalculator.FitToWorkingArea(
            requestedWidth: 1280,
            requestedHeight: 820,
            minWidth: 760,
            minHeight: 460,
            workX: 0,
            workY: 0,
            workWidthPx: 1280,
            workHeightPx: 720,
            scaling: 2.0,
            currentX: -640,
            currentY: -460);

        Assert.True(fit.Resized);
        Assert.Equal(624, fit.MinWidth);
        Assert.Equal(324, fit.MinHeight);
        Assert.Equal(624, fit.Width);
        Assert.Equal(324, fit.Height);
        Assert.True(fit.X >= 0 && fit.Y >= 0);
    }

    [Fact]
    public void ZeroOrInvalidScaling_DefaultsSafelyToOne()
    {
        var fit = WindowBoundsCalculator.FitToWorkingArea(
            requestedWidth: 1280,
            requestedHeight: 820,
            minWidth: 760,
            minHeight: 460,
            workX: 0,
            workY: 0,
            workWidthPx: 1920,
            workHeightPx: 1080,
            scaling: 0,
            currentX: 320,
            currentY: 130);

        Assert.False(fit.Resized);
        Assert.Equal(1280, fit.Width);
        Assert.Equal(820, fit.Height);
    }
}
