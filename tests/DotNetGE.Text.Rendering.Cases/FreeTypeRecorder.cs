using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace DotNetGE.Text.Rendering.Cases;

/// <summary>
/// Records the FreeType Oracle (ADR 0020): loads the pinned FreeType library the <c>oracles fetch</c> command put in the Oracle cache, renders every
/// glyph of <see cref="RasterCorpus"/> with <c>FT_LOAD_NO_HINTING | FT_LOAD_NO_BITMAP</c> and <c>FT_RENDER_MODE_NORMAL</c>, and writes the recording
/// the Cases compare with. The Cases never load FreeType; this is the only code that does, and it only runs for the <c>record-freetype</c> Host
/// command (<c>--check</c> reruns it and fails when the committed recording drifted).
/// </summary>
public static unsafe class FreeTypeRecorder
{
    private const int LoadNoHinting = 0x2;
    private const int LoadNoBitmap = 0x8;
    private const int RenderModeNormal = 0;

    /// <summary>Runs the <c>record-freetype [--check] [repo root]</c> command; returns the process exit code.</summary>
    public static int Run(string[] args, TextWriter output)
    {
        var check = false;
        string? root = null;
        foreach (var a in args)
        {
            if (a == "--check")
            {
                check = true;
            }
            else
            {
                root = a;
            }
        }

        root ??= RasterCorpus.FindRepoRoot(AppContext.BaseDirectory);
        string text;
        try
        {
            text = Record(root);
        }
        catch (Exception e) when (e is IOException or DllNotFoundException or BadImageFormatException or InvalidOperationException)
        {
            output.WriteLine("error: " + e.Message);
            return 1;
        }

        var path = Path.Combine(root, RasterCorpus.RecordingPath.Replace('/', Path.DirectorySeparatorChar));
        if (check)
        {
            var committed = File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal);
            if (committed != text)
            {
                output.WriteLine("error: the live FreeType no longer produces the committed recording " + RasterCorpus.RecordingPath + "; if the change is intended, re-record it and review the diff.");
                return 1;
            }

            output.WriteLine("The FreeType recording has not drifted.");
            return 0;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, new UTF8Encoding(false));
        output.WriteLine("recorded " + RasterCorpus.RecordingPath);
        return 0;
    }

    private static string Record(string root)
    {
        var libDirectory = Path.Combine(root, "eng", "oracles", ".cache", "freetype", "freetype");
        string? libPath = null;
        if (Directory.Exists(libDirectory))
        {
            foreach (var file in Directory.EnumerateFiles(libDirectory, "libfreetype*"))
            {
                if (file.EndsWith(".dll", StringComparison.Ordinal) || file.Contains(".so", StringComparison.Ordinal))
                {
                    libPath = file;
                    break;
                }
            }
        }

        if (libPath is null)
        {
            throw new InvalidOperationException("FreeType is not in the Oracle cache. Fetch it with: dotnet run --project eng/Build -- oracles fetch freetype");
        }

        var lib = NativeLibrary.Load(libPath);
        try
        {
            var initFreeType = (delegate* unmanaged[Cdecl]<nint*, int>)NativeLibrary.GetExport(lib, "FT_Init_FreeType");
            var doneFreeType = (delegate* unmanaged[Cdecl]<nint, int>)NativeLibrary.GetExport(lib, "FT_Done_FreeType");
            var newMemoryFace = (delegate* unmanaged[Cdecl]<nint, byte*, nint, nint, nint*, int>)NativeLibrary.GetExport(lib, "FT_New_Memory_Face");
            var doneFace = (delegate* unmanaged[Cdecl]<nint, int>)NativeLibrary.GetExport(lib, "FT_Done_Face");
            var setPixelSizes = (delegate* unmanaged[Cdecl]<nint, uint, uint, int>)NativeLibrary.GetExport(lib, "FT_Set_Pixel_Sizes");
            var getCharIndex = (delegate* unmanaged[Cdecl]<nint, nuint, uint>)NativeLibrary.GetExport(lib, "FT_Get_Char_Index");
            var loadGlyph = (delegate* unmanaged[Cdecl]<nint, uint, int, int>)NativeLibrary.GetExport(lib, "FT_Load_Glyph");
            var renderGlyph = (delegate* unmanaged[Cdecl]<nint, int, int>)NativeLibrary.GetExport(lib, "FT_Render_Glyph");
            var libraryVersion = (delegate* unmanaged[Cdecl]<nint, int*, int*, int*, void>)NativeLibrary.GetExport(lib, "FT_Library_Version");

            nint library;
            Check(initFreeType(&library), "FT_Init_FreeType");
            try
            {
                int major, minor, patch;
                libraryVersion(library, &major, &minor, &patch);

                // The structure layouts of the 64-bit ABI: FT_Long is 32 bits on Windows and 64 bits elsewhere.
                var l = OperatingSystem.IsWindows() ? 4 : 8;
                var faceGlyphOffset = Align(Align(5 * l, 8) + 64 + (4 * l) + 16, 8);
                var bitmapOffset = Align(48 + (12 * l) + 4, 8);

                var header = new StringBuilder();
                header.Append(FreeTypeRecording.Title).Append('\n');
                header.Append("# freetype ").Append(major).Append('.').Append(minor).Append('.').Append(patch).Append('\n');
                header.Append("# load FT_LOAD_NO_HINTING | FT_LOAD_NO_BITMAP, render FT_RENDER_MODE_NORMAL, integer pixel sizes\n");
                var body = new StringBuilder();
                foreach (var (name, cacheFile) in RasterCorpus.Fonts)
                {
                    var fontBytes = File.ReadAllBytes(Path.Combine(root, "eng", "oracles", ".cache", cacheFile.Replace('/', Path.DirectorySeparatorChar)));
                    header.Append("# font ").Append(name).Append(' ').Append(FreeTypeRecording.Sha256(fontBytes)).Append('\n');
                    fixed (byte* fontPtr = fontBytes)
                    {
                        nint face;
                        Check(newMemoryFace(library, fontPtr, fontBytes.Length, 0, &face), "FT_New_Memory_Face " + name);
                        try
                        {
                            var slot = *(nint*)((byte*)face + faceGlyphOffset);
                            foreach (var size in RasterCorpus.Sizes)
                            {
                                Check(setPixelSizes(face, 0, (uint)size), "FT_Set_Pixel_Sizes");
                                foreach (var ch in RasterCorpus.Characters)
                                {
                                    var index = getCharIndex(face, ch);
                                    Check(loadGlyph(face, index, LoadNoHinting | LoadNoBitmap), "FT_Load_Glyph " + ch);
                                    Check(renderGlyph(slot, RenderModeNormal), "FT_Render_Glyph " + ch);
                                    var bitmap = (byte*)slot + bitmapOffset;
                                    var rows = *(uint*)bitmap;
                                    var width = *(uint*)(bitmap + 4);
                                    var pitch = *(int*)(bitmap + 8);
                                    var buffer = *(byte**)(bitmap + 16);
                                    var pixelMode = *(bitmap + 26);
                                    var left = *(int*)(bitmap + 40);
                                    var top = *(int*)(bitmap + 44);
                                    if (rows > 0 && width > 0 && (pixelMode != 2 || pitch < width || buffer == null))
                                    {
                                        throw new InvalidOperationException("Unexpected FreeType bitmap layout for " + name + " U+" + ((int)ch).ToString("X4", System.Globalization.CultureInfo.InvariantCulture) + ".");
                                    }

                                    var pixels = new byte[rows * width];
                                    for (var y = 0; y < rows; y++)
                                    {
                                        new ReadOnlySpan<byte>(buffer + ((long)y * pitch), (int)width).CopyTo(pixels.AsSpan((int)(y * width), (int)width));
                                    }

                                    body.Append(FreeTypeRecording.FormatGlyph(new RecordedGlyph(name, size, ch, (int)index, left, top, (int)width, (int)rows, pixels))).Append('\n');
                                }
                            }
                        }
                        finally
                        {
                            doneFace(face);
                        }
                    }
                }

                header.Append("# body-sha256 ").Append(FreeTypeRecording.Sha256(Encoding.UTF8.GetBytes(body.ToString()))).Append('\n');
                return header.Append(body).ToString();
            }
            finally
            {
                doneFreeType(library);
            }
        }
        finally
        {
            NativeLibrary.Free(lib);
        }
    }

    private static int Align(int value, int alignment) => (value + alignment - 1) / alignment * alignment;

    private static void Check(int error, string what)
    {
        if (error != 0)
        {
            throw new InvalidOperationException(what + " failed with FreeType error " + error + ".");
        }
    }
}
