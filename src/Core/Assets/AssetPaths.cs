namespace DotNetGE.Assets;

/// <summary>
/// The rules for the path an Asset Id is derived from (ADR 0017): forward slashes, Unicode NFC, case preserved, the full file name with its extension,
/// rooted at the content folder (or at a package's namespace prefix for package content). A sub-asset adds a fragment after <c>#</c> (ADR 0023).
/// Tools and tests use these; game code names Assets through the generated catalog.
/// </summary>
public static class AssetPaths
{
    /// <summary>The character that separates a path from a fragment in the text form <c>path#fragment</c>.</summary>
    public const char FragmentSeparator = AssetIdentity.FragmentSeparator;

    /// <summary>
    /// Normalises <paramref name="path"/>: backslashes become forward slashes, leading <c>./</c> and <c>/</c> are dropped (the path is rooted at the
    /// content folder) and non-ASCII text is converted to Unicode NFC. Case is preserved. It does not decide validity; see <see cref="Validate"/>.
    /// </summary>
    public static string Normalize(string path) => AssetIdentity.Normalize(path);

    /// <summary>
    /// Checks a normalised path against what every V1 platform can store: it returns the reason the path is invalid, or null when it is fine.
    /// The reasons are the ones the build reports, so a rename that breaks a platform is a build error rather than a silent break.
    /// </summary>
    public static string? Validate(string normalizedPath) => AssetIdentity.Validate(normalizedPath);

    /// <summary>The 64-bit FNV-1a hash of the UTF-8 bytes of <paramref name="normalizedPath"/>, or of <c>path#fragment</c> when <paramref name="fragment"/> is given.</summary>
    public static ulong Hash(string normalizedPath, string? fragment = null) => AssetIdentity.Hash(normalizedPath, fragment);
}
