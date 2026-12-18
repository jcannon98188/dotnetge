using System;
using System.Numerics;
using DotNetGE.Testing.Cases;
using DotNetGE.Transforms;

namespace DotNetGE.Graphics.Cases;

/// <summary>
/// The Camera of the render foundation (ADR 0010, ADR 0011): the view and projection it builds and the screen position it gives a world point, against a model written
/// out by hand in double precision. The world is right-handed with Y up and the camera looks down its own -Z; screen space is pixels with the origin top-left and Y down.
/// </summary>
public static class CameraCases
{
    private static double Range(ref SeededRandom rng, double low, double high) => low + (rng.NextDouble() * (high - low));

    /// <summary>A random camera Transform: any rotation, position within 30 m, a random scale the Camera must ignore.</summary>
    private static (WorldTransform World, double[] Position, double[] Rotation) RandomPose(ref SeededRandom rng)
    {
        var position = new[] { Range(ref rng, -30, 30), Range(ref rng, -30, 30), Range(ref rng, -30, 30) };
        var rotation = CameraReference.RandomRotation(ref rng);
        var scale = new Vector3((float)Range(ref rng, 0.5, 3), (float)Range(ref rng, 0.5, 3), (float)Range(ref rng, 0.5, 3));
        var matrix = TransformMath.Compose(
            new Vector3((float)position[0], (float)position[1], (float)position[2]),
            new Quaternion((float)rotation[0], (float)rotation[1], (float)rotation[2], (float)rotation[3]),
            scale);
        return (new WorldTransform { Matrix = matrix }, position, rotation);
    }

    private static double[] AsDoubles(Vector3 v) => [v.X, v.Y, v.Z];

    [Case]
    public static void The_view_matrix_puts_world_points_where_the_camera_sees_them()
    {
        var seed = CaseSeed.Use();
        var rng = new SeededRandom(seed);
        var tolerance = GraphicsTolerances.Get("camera-clip-position");
        for (var trial = 0; trial < 500; trial++)
        {
            var (world, position, rotation) = RandomPose(ref rng);
            var point = new[] { Range(ref rng, -40, 40), Range(ref rng, -40, 40), Range(ref rng, -40, 40) };
            var view = CameraMath.View(world);

            var actual = Vector3.Transform(new Vector3((float)point[0], (float)point[1], (float)point[2]), view);
            var expected = CameraReference.ToCameraSpace(position, rotation, point);
            Assert.Near(expected[0], actual.X, tolerance * Math.Max(1, Math.Abs(expected[0])), $"x, trial {trial}, seed {seed}");
            Assert.Near(expected[1], actual.Y, tolerance * Math.Max(1, Math.Abs(expected[1])), $"y, trial {trial}, seed {seed}");
            Assert.Near(expected[2], actual.Z, tolerance * Math.Max(1, Math.Abs(expected[2])), $"z, trial {trial}, seed {seed}");
        }
    }

    [Case]
    public static void A_perspective_camera_projects_points_to_the_closed_form_clip_position()
    {
        var seed = CaseSeed.Use();
        var rng = new SeededRandom(seed);
        var tolerance = GraphicsTolerances.Get("camera-clip-position");
        for (var trial = 0; trial < 500; trial++)
        {
            var fov = Range(ref rng, 0.3, 2.2);
            var aspect = Range(ref rng, 0.5, 3);
            var near = Range(ref rng, 0.05, 2);
            var far = near + Range(ref rng, 10, 500);
            var camera = Camera.Perspective((float)fov, (float)near, (float)far);
            var projection = CameraMath.Projection(camera, (float)aspect);

            // A point in camera space in front of the camera: clip = projection applied to (x, y, z, 1) with the row-vector convention.
            var depth = Range(ref rng, near * 1.01, far * 0.99);
            var viewPoint = new[] { Range(ref rng, -1, 1) * depth * 0.8, Range(ref rng, -1, 1) * depth * 0.8, -depth };
            var clip = Vector4.Transform(new Vector4((float)viewPoint[0], (float)viewPoint[1], (float)viewPoint[2], 1), projection);
            var ndc = new[] { clip.X / clip.W, clip.Y / clip.W, clip.Z / clip.W };

            var tan = Math.Tan(fov / 2);
            var expected = new[] { viewPoint[0] / (aspect * tan * depth), viewPoint[1] / (tan * depth), far * (depth - near) / (depth * (far - near)) };
            Assert.Near(expected[0], ndc[0], tolerance * Math.Max(1, Math.Abs(expected[0])), $"x, trial {trial}, seed {seed}");
            Assert.Near(expected[1], ndc[1], tolerance * Math.Max(1, Math.Abs(expected[1])), $"y, trial {trial}, seed {seed}");
            Assert.Near(expected[2], ndc[2], tolerance * 20, $"depth, trial {trial}, seed {seed}: depth {depth}, near {near}, far {far}");
        }
    }

    [Case]
    public static void An_orthographic_camera_projects_points_to_the_closed_form_clip_position()
    {
        var seed = CaseSeed.Use();
        var rng = new SeededRandom(seed);
        var tolerance = GraphicsTolerances.Get("camera-clip-position");
        for (var trial = 0; trial < 500; trial++)
        {
            var size = Range(ref rng, 0.5, 40);
            var aspect = Range(ref rng, 0.5, 3);
            var near = Range(ref rng, -50, 5);
            var far = near + Range(ref rng, 5, 300);
            var camera = Camera.Orthographic((float)size, (float)near, (float)far);
            var projection = CameraMath.Projection(camera, (float)aspect);

            var depth = Range(ref rng, near, far);
            var viewPoint = new[] { Range(ref rng, -1, 1) * size * aspect, Range(ref rng, -1, 1) * size, -depth };
            var clip = Vector4.Transform(new Vector4((float)viewPoint[0], (float)viewPoint[1], (float)viewPoint[2], 1), projection);

            Assert.Near(1.0, clip.W, 1e-6, "an orthographic projection keeps w at 1");
            Assert.Near(viewPoint[0] / (size * aspect), clip.X, tolerance, $"x, trial {trial}, seed {seed}");
            Assert.Near(viewPoint[1] / size, clip.Y, tolerance, $"y, trial {trial}, seed {seed}");
            Assert.Near((depth - near) / (far - near), clip.Z, tolerance, $"depth, trial {trial}, seed {seed}");
        }
    }

    [Case]
    public static void The_viewport_is_a_fraction_of_the_surface_with_its_origin_at_the_top_left()
    {
        var camera = Camera.Orthographic(5);
        camera.ViewportX = 0.25f;
        camera.ViewportY = 0.5f;
        camera.ViewportWidth = 0.5f;
        camera.ViewportHeight = 0.5f;

        var rect = CameraMath.ViewportPixels(camera, 800, 600);

        Assert.Equal(200f, rect.X, "x");
        Assert.Equal(300f, rect.Y, "y, measured from the top");
        Assert.Equal(400f, rect.Width, "width");
        Assert.Equal(300f, rect.Height, "height");
        Assert.Equal(new CameraViewport(0f, 0f, 800f, 600f), CameraMath.ViewportPixels(Camera.Orthographic(5), 800, 600), "the default camera covers the whole surface");
    }

    [Case]
    public static void World_points_land_on_the_pixels_the_hand_worked_numbers_say()
    {
        // An orthographic camera 4 units tall at the origin looking down -Z, on an 800 by 400 surface: 100 pixels per unit, the origin at pixel (400, 200), +Y world is up the screen.
        var camera = Camera.Orthographic(2, -10, 10);
        var world = new WorldTransform { Matrix = Matrix4x4.Identity };

        var center = CameraMath.WorldToScreen(camera, world, 800, 400, new Vector3(0, 0, 0));
        Assert.Near(400f, center.X, 1e-3f, "the origin is the middle column");
        Assert.Near(200f, center.Y, 1e-3f, "the origin is the middle row");
        Assert.Near(0.5f, center.Z, 1e-5f, "depth 0 sits halfway between near -10 and far 10");

        var upRight = CameraMath.WorldToScreen(camera, world, 800, 400, new Vector3(1, 1, 0));
        Assert.Near(500f, upRight.X, 1e-3f, "one unit right is 100 pixels right");
        Assert.Near(100f, upRight.Y, 1e-3f, "one unit up is 100 pixels up, which is a smaller row");

        var nearer = CameraMath.WorldToScreen(camera, world, 800, 400, new Vector3(0, 0, 5));
        Assert.Near(0.25f, nearer.Z, 1e-5f, "a point 5 units toward the camera has depth 5 below the plane: (-5 + 10) / 20");
    }

    [Case]
    public static void The_screen_position_of_a_point_follows_the_camera_Transform_and_viewport()
    {
        var seed = CaseSeed.Use();
        var rng = new SeededRandom(seed);
        var tolerance = GraphicsTolerances.Get("camera-screen-pixel");
        for (var trial = 0; trial < 300; trial++)
        {
            var (world, position, rotation) = RandomPose(ref rng);
            var camera = Camera.Perspective((float)Range(ref rng, 0.5, 1.8), 0.1f, 500f);
            camera.ViewportX = (float)Range(ref rng, 0, 0.4);
            camera.ViewportY = (float)Range(ref rng, 0, 0.4);
            camera.ViewportWidth = (float)Range(ref rng, 0.3, 0.6);
            camera.ViewportHeight = (float)Range(ref rng, 0.3, 0.6);
            const uint width = 1280;
            const uint height = 720;

            // Choose the point from a camera-space position in front of the camera, so it is always in range, and carry it to the world with the reference.
            var depth = Range(ref rng, 1, 100);
            var fov = camera.VerticalFov;
            var aspect = (camera.ViewportWidth * width) / (camera.ViewportHeight * height);
            var halfH = Math.Tan(fov / 2) * depth;
            var cameraSpace = new[] { Range(ref rng, -1, 1) * halfH * aspect, Range(ref rng, -1, 1) * halfH, -depth };
            var point = CameraReference.ToWorldSpace(position, rotation, cameraSpace);

            var screen = CameraMath.WorldToScreen(camera, world, width, height, new Vector3((float)point[0], (float)point[1], (float)point[2]));

            var ndcX = cameraSpace[0] / (aspect * Math.Tan(fov / 2) * depth);
            var ndcY = cameraSpace[1] / (Math.Tan(fov / 2) * depth);
            var expectedX = (camera.ViewportX * width) + ((ndcX * 0.5) + 0.5) * (camera.ViewportWidth * width);
            var expectedY = (camera.ViewportY * height) + (0.5 - (ndcY * 0.5)) * (camera.ViewportHeight * height);
            Assert.Near(expectedX, screen.X, tolerance, $"x, trial {trial}, seed {seed}");
            Assert.Near(expectedY, screen.Y, tolerance, $"y, trial {trial}, seed {seed}");
        }
    }

    [Case]
    public static void A_camera_sees_a_layer_only_when_its_mask_has_the_layers_bit()
    {
        var camera = Camera.Orthographic(5);
        Assert.True(CameraMath.Sees(camera, 0) && CameraMath.Sees(camera, 31), "a new camera sees every layer");

        camera.LayerMask = (1u << 3) | (1u << 31);
        Assert.True(CameraMath.Sees(camera, 3), "layer 3");
        Assert.True(CameraMath.Sees(camera, 31), "layer 31");
        Assert.False(CameraMath.Sees(camera, 0), "layer 0");
        Assert.False(CameraMath.Sees(camera, 4), "layer 4");
    }

    [Case]
    public static void A_new_camera_has_an_exposure_of_zero_stops_which_leaves_the_light_as_it_is()
    {
        Assert.Equal(0f, Camera.Perspective(1f).ExposureStops);
        Assert.Equal(0f, Camera.Orthographic(5).ExposureStops);
        Assert.Equal(0f, default(Camera).ExposureStops, "a default camera needs no exposure to be set");
    }
}
