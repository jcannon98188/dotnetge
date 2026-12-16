using System.IO;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>
/// The image tolerances (ADR 0020), read by name from <c>tolerances.json</c>: for each scene <c>&lt;scene&gt;-channel</c> is the largest per-channel difference (0 to 255) a texel may have
/// from the golden and still match, and <c>&lt;scene&gt;-edge-fraction</c> is the fraction of texels that may exceed it. Loosening either needs a reason in the file (checked by <c>eng/Build</c>).
/// </summary>
internal static class ImageTolerances
{
    /// <summary>Reads <c>tolerances.json</c> from the Cases project's directory.</summary>
    public static ToleranceFile Load() => ToleranceFile.Load(Path.Combine(ImageRepo.Project, "tolerances.json"));
}
