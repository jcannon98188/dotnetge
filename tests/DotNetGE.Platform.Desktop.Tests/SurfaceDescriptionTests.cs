using DotNetGE.Hosting;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Platform.Desktop.Tests;

/// <summary>The Surface fields ticket 13 adds to Core (ADR 0033): Orientation and PhysicalDpi, defaulting to "not known" for every older constructor.</summary>
[TestClass]
public sealed class SurfaceDescriptionTests
{
    [TestMethod]
    public void The_original_constructor_leaves_the_orientation_unknown_and_the_density_zero()
    {
        var surface = new SurfaceDescription(640, 480, 2f, 7);

        Assert.AreEqual(SurfaceOrientation.Unknown, surface.Orientation);
        Assert.AreEqual(0f, surface.PhysicalDpi);
        Assert.AreEqual(7u, surface.Generation);
    }

    [TestMethod]
    public void The_full_constructor_carries_orientation_and_physical_density()
    {
        var surface = new SurfaceDescription(1080, 1920, 3f, 2, SurfaceOrientation.PortraitFlipped, 401.5f);

        Assert.AreEqual(1080, surface.Width);
        Assert.AreEqual(1920, surface.Height);
        Assert.AreEqual(3f, surface.DisplayScale);
        Assert.AreEqual(2u, surface.Generation);
        Assert.AreEqual(SurfaceOrientation.PortraitFlipped, surface.Orientation);
        Assert.AreEqual(401.5f, surface.PhysicalDpi);
    }

    [TestMethod]
    public void The_orientation_values_match_SDL3_display_orientations()
    {
        Assert.AreEqual(0, (int)SurfaceOrientation.Unknown);
        Assert.AreEqual(1, (int)SurfaceOrientation.Landscape);
        Assert.AreEqual(2, (int)SurfaceOrientation.LandscapeFlipped);
        Assert.AreEqual(3, (int)SurfaceOrientation.Portrait);
        Assert.AreEqual(4, (int)SurfaceOrientation.PortraitFlipped);
    }

    [TestMethod]
    public void Key_modifiers_are_flags_that_combine()
    {
        var both = KeyModifiers.Shift | KeyModifiers.Alt;

        Assert.IsTrue(both.HasFlag(KeyModifiers.Shift));
        Assert.IsFalse(both.HasFlag(KeyModifiers.Control));
        Assert.AreEqual(5, (int)both);
        Assert.AreEqual(13, (int)InputEventKind.Wheel);
    }
}
