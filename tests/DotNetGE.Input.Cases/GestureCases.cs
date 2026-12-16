using System;
using System.Linq;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Input.Cases;

/// <summary>Gesture recognition in physical units: a finger travels the same distance on a phone as on a tablet (ADR 0031, ADR 0033).</summary>
public static class GestureCases
{
    private static int Under(double millimetres, float dpi) => (int)Math.Floor(millimetres * dpi / 25.4);

    [Case]
    public static void Millimetres_become_pixels_with_the_display_density()
    {
        Assert.Near(9.4488, GestureSettings.ToPixels(2.5, 96), 0.001);
        Assert.Near(39.3701, GestureSettings.ToPixels(2.5, 400), 0.001);
        Assert.Near(25.4, GestureSettings.ToPixels(25.4, 25.4), 0.0001);
    }

    [Case]
    public static void A_drag_starts_when_the_finger_has_travelled_the_threshold_in_millimetres_at_any_density()
    {
        foreach (var dpi in new[] { 96f, 160f, 326f, 460f })
        {
            using var rig = new Rig();
            rig.Layer.SetPhysicalDpi(dpi);
            var notQuite = Under(2.5, dpi);

            rig.Step(0);
            rig.TouchDown(10, 1, 100, 100);
            rig.TouchMove(30, 1, 100 + notQuite, 100);
            rig.Step(20, 2);
            Assert.False(rig.Host.Gestures.Any(g => g.Kind == GestureKind.Drag), $"{notQuite} px is not farther than 2.5 mm at {dpi} dpi");

            rig.TouchMove(50, 1, 100 + notQuite + 1, 100);
            rig.Step(20);
            var began = rig.Host.Gestures.Single(g => g.Kind == GestureKind.Drag && g.Phase == GesturePhase.Began);
            Assert.Equal(1, began.Pointer);
            Assert.True(began.TranslationX > notQuite, $"at {dpi} dpi");
        }
    }

    [Case]
    public static void The_same_swipe_in_pixels_is_a_drag_on_a_sparse_display_and_not_on_a_dense_one()
    {
        var kinds = new System.Collections.Generic.Dictionary<float, bool>();
        foreach (var dpi in new[] { 96f, 460f })
        {
            using var rig = new Rig();
            rig.Layer.SetPhysicalDpi(dpi);
            rig.Step(0);
            rig.TouchDown(10, 1, 100, 100);
            rig.TouchMove(30, 1, 120, 100);
            rig.TouchUp(50, 1, 120, 100);
            rig.Step(20, 3);
            kinds[dpi] = rig.Host.Gestures.Any(g => g.Kind == GestureKind.Drag);
        }

        Assert.True(kinds[96f], "20 px is 5.3 mm at 96 dpi");
        Assert.False(kinds[460f], "20 px is 1.1 mm at 460 dpi");
    }

    [Case]
    public static void A_drag_reports_its_phases_and_the_total_translation()
    {
        using var rig = new Rig();
        rig.Layer.SetPhysicalDpi(96f);

        rig.Step(0);
        rig.TouchDown(10, 1, 100, 100);
        rig.TouchMove(30, 1, 130, 100);
        rig.TouchMove(50, 1, 160, 120);
        rig.TouchUp(70, 1, 160, 120);
        rig.Step(20, 4);

        var drags = rig.Host.Gestures.Where(g => g.Kind == GestureKind.Drag).ToList();
        Assert.SequenceEqual(new[] { GesturePhase.Began, GesturePhase.Changed, GesturePhase.Ended }, drags.Select(g => g.Phase));
        Assert.Equal(60f, drags[^1].TranslationX);
        Assert.Equal(20f, drags[^1].TranslationY);
    }

    [Case]
    public static void A_mouse_drag_with_the_primary_button_is_a_Gesture_of_pointer_minus_one()
    {
        using var rig = new Rig();
        rig.Layer.SetPhysicalDpi(96f);

        rig.Step(0);
        rig.PointerMove(5, 100, 100);
        rig.PointerButton(10, 1, true, 100, 100);
        rig.PointerMove(30, 160, 100);
        rig.PointerButton(50, 1, false, 160, 100);
        rig.Step(20, 3);

        Assert.True(rig.Host.Gestures.Any(g => g.Kind == GestureKind.Drag && g.Pointer == -1 && g.Phase == GesturePhase.Began));
    }

    [Case]
    public static void A_pinch_needs_the_fingers_to_change_their_distance_by_the_threshold_in_millimetres()
    {
        var pinched = new System.Collections.Generic.Dictionary<float, bool>();
        foreach (var dpi in new[] { 160f, 460f })
        {
            using var rig = new Rig();
            rig.Layer.SetPhysicalDpi(dpi);
            rig.Step(0);
            rig.TouchDown(10, 1, 100, 100);
            rig.TouchDown(10, 2, 200, 100);
            rig.TouchMove(30, 2, 230, 100);
            rig.Step(20, 2);
            pinched[dpi] = rig.Host.Gestures.Any(g => g.Kind == GestureKind.Pinch);
            if (pinched[dpi])
            {
                Assert.Near(1.3f, rig.Host.Gestures.First(g => g.Kind == GestureKind.Pinch).Scale, 0.01f);
            }
        }

        Assert.True(pinched[160f], "30 px is 4.8 mm at 160 dpi, more than the 3 mm of a pinch");
        Assert.False(pinched[460f], "30 px is 1.7 mm at 460 dpi");
    }

    [Case]
    public static void A_long_press_is_a_contact_that_stays_put_for_the_duration_and_the_duration_is_a_setting()
    {
        using var slow = new Rig();
        slow.Step(0);
        slow.TouchDown(10, 1, 100, 100);
        slow.TouchMove(150, 1, 101, 100);
        slow.Step(20);
        slow.Step(200);
        Assert.False(slow.Host.Gestures.Any(g => g.Kind == GestureKind.LongPress), "500 ms is the default");

        using var quick = new Rig();
        quick.Input.Gestures.LongPressDuration = TimeSpan.FromMilliseconds(100);
        quick.Step(0);
        quick.TouchDown(10, 1, 100, 100);
        quick.TouchMove(150, 1, 101, 100);
        quick.Step(20);
        quick.Step(200);
        var press = quick.Host.Gestures.Single(g => g.Kind == GestureKind.LongPress);
        Assert.Equal(GesturePhase.Instant, press.Phase);
        Assert.Equal(100f, press.X);
    }

    [Case]
    public static void Moving_too_far_cancels_a_long_press()
    {
        using var rig = new Rig();
        rig.Layer.SetPhysicalDpi(96f);
        rig.Step(0);
        rig.TouchDown(10, 1, 100, 100);
        rig.TouchMove(100, 1, 200, 100);
        rig.TouchMove(700, 1, 200, 101);
        rig.Step(20);
        rig.Step(800);

        Assert.False(rig.Host.Gestures.Any(g => g.Kind == GestureKind.LongPress));
        Assert.True(rig.Host.Gestures.Any(g => g.Kind == GestureKind.Drag));
    }

    [Case]
    public static void A_double_tap_is_what_the_platform_counts()
    {
        using var rig = new Rig();
        rig.Step(0);
        rig.TouchDown(10, 1, 100, 100);
        rig.TouchUp(30, 1, 100, 100, taps: 1);
        rig.TouchDown(50, 1, 100, 100);
        rig.TouchUp(70, 1, 100, 100, taps: 2);
        rig.Step(20, 4);

        var tap = rig.Host.Gestures.Single(g => g.Kind == GestureKind.DoubleTap);
        Assert.Equal(GesturePhase.Instant, tap.Phase);
        Assert.Equal(100f, tap.X);
        Assert.Equal(100f, tap.Y);
    }

    [Case]
    public static void A_Gesture_in_the_Frame_it_is_recognised_is_in_the_Frames_Gesture_list_only_once()
    {
        using var rig = new Rig();
        rig.Layer.SetPhysicalDpi(96f);
        rig.Step(0);
        rig.TouchDown(10, 1, 100, 100);
        rig.TouchMove(30, 1, 200, 100);
        rig.Step(20, 2);
        var seen = rig.Host.Gestures.Count(g => g.Kind == GestureKind.Drag && g.Phase == GesturePhase.Began);
        rig.Step(20, 3);

        Assert.Equal(1, seen);
        Assert.Equal(1, rig.Host.Gestures.Count(g => g.Kind == GestureKind.Drag && g.Phase == GesturePhase.Began), "the list is emptied for every Frame");
    }
}
