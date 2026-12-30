// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Remastered.UI.Windowing;

namespace Snap.Hutao.Remastered.Test.RuntimeBehavior;

[TestClass]
public sealed class WindowPlacementHelperTest
{
    [TestMethod]
    public void CalculateCenteredBoundsAlignsGeometricCenterOnPrimaryDisplay()
    {
        (int x, int y, int width, int height) = WindowPlacementHelper.CalculateCenteredBounds(
            outerX: 0,
            outerY: 0,
            outerWidth: 1920,
            outerHeight: 1080,
            workX: 0,
            workY: 0,
            workWidth: 1920,
            workHeight: 1032,
            desiredWidth: 1200,
            desiredHeight: 740);

        Assert.AreEqual(1200, width);
        Assert.AreEqual(740, height);
        Assert.AreEqual(360, x);
        Assert.AreEqual(170, y);
        Assert.AreEqual(960, x + (width / 2));
        Assert.AreEqual(540, y + (height / 2));
    }

    [TestMethod]
    public void CalculateCenteredBoundsHandlesNegativeCoordinateSecondaryDisplay()
    {
        (int x, int y, int width, int height) = WindowPlacementHelper.CalculateCenteredBounds(
            outerX: -2560,
            outerY: 0,
            outerWidth: 2560,
            outerHeight: 1440,
            workX: -2560,
            workY: 0,
            workWidth: 2560,
            workHeight: 1392,
            desiredWidth: 1200,
            desiredHeight: 740);

        Assert.AreEqual(-1880, x);
        Assert.AreEqual(350, y);
        Assert.AreEqual(-1280, x + (width / 2));
        Assert.AreEqual(720, y + (height / 2));
    }

    [TestMethod]
    public void CalculateCenteredBoundsClampsInsideWorkAreaWhenWindowExceedsSmallDisplay()
    {
        (int x, int y, int width, int height) = WindowPlacementHelper.CalculateCenteredBounds(
            outerX: 0,
            outerY: 0,
            outerWidth: 1366,
            outerHeight: 768,
            workX: 0,
            workY: 0,
            workWidth: 1366,
            workHeight: 720,
            desiredWidth: 1200,
            desiredHeight: 741);

        Assert.AreEqual(1200, width);
        Assert.AreEqual(720, height);
        Assert.AreEqual(83, x);
        Assert.AreEqual(0, y);
    }
}
