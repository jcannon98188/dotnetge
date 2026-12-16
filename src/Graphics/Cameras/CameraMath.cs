using System;
using System.Numerics;
using DotNetGE.Transforms;

namespace DotNetGE.Graphics;

/// <summary>A camera's viewport in pixels of its target: the origin is the top-left corner and Y grows downward.</summary>
[UnstableApi]
public readonly record struct CameraViewport(float X, float Y, float Width, float Height);

/// <summary>
/// What a <see cref="Camera"/> and its Transform give the Renderers (ADR 0010, ADR 0011): the view and projection matrices, the viewport in pixels and the screen position of a
/// world point. The world is right-handed with Y up and 1 unit a metre, the camera looks down its own -Z, clip space is WebGPU's (X and Y in -1..1 with +Y up, depth in 0..1), and screen
/// space is pixels with the origin top-left and Y down. Matrices follow <see cref="Matrix4x4"/>'s row-vector convention: <c>clip = point * view * projection</c>.
/// </summary>
[UnstableApi]
public static class CameraMath
{
    /// <summary>The view matrix of a camera whose Entity has the world Transform <paramref name="world"/>: the inverse of the Transform with its scale removed, so a scaled parent never zooms the view.</summary>
    public static Matrix4x4 View(in WorldTransform world)
    {
        TransformMath.Decompose(world.Matrix, out var position, out var rotation, out _);
        var inverseRotation = Quaternion.Conjugate(rotation);
        return Matrix4x4.CreateTranslation(-position) * Matrix4x4.CreateFromQuaternion(inverseRotation);
    }

    /// <summary>The projection matrix of <paramref name="camera"/> for a viewport whose width over height is <paramref name="aspect"/>, mapping depth to 0..1.</summary>
    public static Matrix4x4 Projection(in Camera camera, float aspect) => camera.Projection == CameraProjection.Orthographic
        ? Matrix4x4.CreateOrthographic(2 * camera.OrthographicSize * aspect, 2 * camera.OrthographicSize, camera.NearPlane, camera.FarPlane)
        : Matrix4x4.CreatePerspectiveFieldOfView(camera.VerticalFov, aspect, camera.NearPlane, camera.FarPlane);

    /// <summary>The viewport of <paramref name="camera"/> in pixels of a target <paramref name="targetWidth"/> by <paramref name="targetHeight"/>.</summary>
    public static CameraViewport ViewportPixels(in Camera camera, uint targetWidth, uint targetHeight) => new(
        camera.ViewportX * targetWidth,
        camera.ViewportY * targetHeight,
        camera.ViewportWidth * targetWidth,
        camera.ViewportHeight * targetHeight);

    /// <summary>The width over height of the camera's viewport on a target <paramref name="targetWidth"/> by <paramref name="targetHeight"/>; 1 for an empty viewport.</summary>
    public static float Aspect(in Camera camera, uint targetWidth, uint targetHeight)
    {
        var rect = ViewportPixels(camera, targetWidth, targetHeight);
        return rect.Height > 0 && rect.Width > 0 ? rect.Width / rect.Height : 1f;
    }

    /// <summary>The matrix that takes a world point to clip space for <paramref name="camera"/> at <paramref name="world"/> drawing into a target of the given size.</summary>
    public static Matrix4x4 ViewProjection(in Camera camera, in WorldTransform world, uint targetWidth, uint targetHeight) =>
        View(world) * Projection(camera, Aspect(camera, targetWidth, targetHeight));

    /// <summary>
    /// Where a world point lands: X and Y in pixels of the target (origin top-left, Y down) and Z the depth in 0..1, below 0 in front of the near plane and above 1 beyond the far plane.
    /// A point behind a perspective camera has no meaningful position; its X and Y are those of its mirror image, so check the depth against 0 and 1 first.
    /// </summary>
    public static Vector3 WorldToScreen(in Camera camera, in WorldTransform world, uint targetWidth, uint targetHeight, Vector3 point)
    {
        var clip = Vector4.Transform(new Vector4(point, 1), ViewProjection(camera, world, targetWidth, targetHeight));
        var inverseW = 1f / clip.W;
        var rect = ViewportPixels(camera, targetWidth, targetHeight);
        return new Vector3(
            rect.X + (((clip.X * inverseW * 0.5f) + 0.5f) * rect.Width),
            rect.Y + ((0.5f - (clip.Y * inverseW * 0.5f)) * rect.Height),
            clip.Z * inverseW);
    }

    /// <summary>True when <paramref name="camera"/> shows render layer <paramref name="layer"/> (0 to 31).</summary>
    public static bool Sees(in Camera camera, int layer) => (uint)layer < 32 && ((camera.LayerMask >> layer) & 1) != 0;
}
