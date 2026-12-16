using System.Collections.Generic;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Graphics.Cases;

/// <summary>
/// The order the 2D, 3D and Particle Renderers draw their cameras in (ADR 0010): ascending <see cref="Camera.Order"/>, ties broken by the Entity, cameras with an empty viewport left out.
/// One shared <see cref="CameraOrder"/> gives it to all three, so a camera is never drawn in a different order by two Renderers.
/// </summary>
public static class CameraOrderCases
{
    private readonly record struct Input(Camera Camera, ulong Entity) : ICameraInput;

    private static Input Cam(int order, ulong entity, float width = 100, float height = 100) =>
        new(new Camera { Order = order, ViewportWidth = width, ViewportHeight = height }, entity);

    private static ulong[] Entities(List<Input> sorted) => [.. sorted.ConvertAll(c => c.Entity)];

    [Case]
    public static void Cameras_are_drawn_in_ascending_order()
    {
        var sorted = new List<Input>();

        CameraOrder.Collect<Input>([Cam(2, 1), Cam(-1, 2), Cam(0, 3)], sorted);

        Assert.SequenceEqual(new ulong[] { 2, 3, 1 }, Entities(sorted));
    }

    [Case]
    public static void Cameras_of_the_same_order_are_drawn_in_ascending_Entity_order()
    {
        var sorted = new List<Input>();

        CameraOrder.Collect<Input>([Cam(5, 9), Cam(5, 2), Cam(5, 7), Cam(4, 100)], sorted);

        Assert.SequenceEqual(new ulong[] { 100, 2, 7, 9 }, Entities(sorted));
    }

    [Case]
    public static void A_camera_with_an_empty_viewport_is_left_out()
    {
        var sorted = new List<Input>();

        CameraOrder.Collect<Input>([Cam(0, 1, width: 0), Cam(1, 2), Cam(2, 3, height: 0), Cam(3, 4, width: -1)], sorted);

        Assert.SequenceEqual(new ulong[] { 2 }, Entities(sorted));
    }

    [Case]
    public static void Collecting_replaces_what_the_list_held_and_no_cameras_leave_it_empty()
    {
        var sorted = new List<Input> { Cam(0, 99) };

        CameraOrder.Collect<Input>([Cam(0, 1)], sorted);
        Assert.SequenceEqual(new ulong[] { 1 }, Entities(sorted));

        CameraOrder.Collect<Input>([], sorted);
        Assert.Equal(0, sorted.Count);
    }

    [Case]
    public static void Many_cameras_come_out_sorted_whatever_order_they_went_in()
    {
        var seed = CaseSeed.Use();
        var rng = new SeededRandom(seed);
        var input = new Input[64];
        for (var i = 0; i < input.Length; i++)
        {
            input[i] = Cam((int)(rng.NextDouble() * 6) - 3, (ulong)i);
        }

        var sorted = new List<Input>();
        CameraOrder.Collect<Input>(input, sorted);

        Assert.Equal(input.Length, sorted.Count, $"seed {seed}");
        for (var i = 1; i < sorted.Count; i++)
        {
            var a = sorted[i - 1];
            var b = sorted[i];
            Assert.True(a.Camera.Order < b.Camera.Order || (a.Camera.Order == b.Camera.Order && a.Entity < b.Entity), $"{a} before {b}, seed {seed}");
        }
    }
}
