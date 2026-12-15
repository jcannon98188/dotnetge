using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace DotNetGE.Tools.Bindgen;

/// <summary>A problem with the config or the headers it names. The message names the declaration at fault.</summary>
public sealed class BindgenException : Exception
{
    /// <summary>Creates the exception.</summary>
    public BindgenException(string message)
        : base(message)
    {
    }
}

/// <summary>
/// What to bind: a pinned subset of the C headers of one library (ADR 0007). Everything is listed by name, so a new SDL3 release changes
/// nothing until the config says so, and regenerating with no input change writes no diff.
/// </summary>
public sealed record BindgenConfig
{
    /// <summary>The C# namespace of the generated code.</summary>
    public string Namespace { get; init; } = "DotNetGE.Bindings.Sdl3";

    /// <summary>The name of the static class that holds the functions and constants.</summary>
    public string ClassName { get; init; } = "Sdl3";

    /// <summary>The pinned version of the library the headers are from, written into the header of every generated file.</summary>
    public string Version { get; init; } = "";

    /// <summary>The header files to read, relative to the header directory, in the order they are read.</summary>
    public IReadOnlyList<string> Headers { get; init; } = [];

    /// <summary>The functions to bind, by C name.</summary>
    public IReadOnlyList<string> Functions { get; init; } = [];

    /// <summary>
    /// Extra C declarations for functions whose header is too preprocessor-heavy to read (SDL_stdinc.h). Each is one declaration
    /// as the header would write it.
    /// </summary>
    public IReadOnlyList<string> Declarations { get; init; } = [];

    /// <summary>Types to bind, by C name, besides those the bound functions and types use: enums and structs are emitted with everything they need.</summary>
    public IReadOnlyList<string> Types { get; init; } = [];

    /// <summary>The object-like <c>#define</c> constants to bind: a name ending in <c>*</c> is a prefix, anything else is exact.</summary>
    public IReadOnlyList<string> Constants { get; init; } = [];

    /// <summary>C typedef names whose header is not read, mapped to the C# primitive they stand for (such as SDL_JoystickID to uint).</summary>
    public IReadOnlyDictionary<string, string> TypeOverrides { get; init; } = new Dictionary<string, string>();

    /// <summary>For a union, the members to bind (by C name); a union not listed keeps all its members.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> UnionMembers { get; init; } = new Dictionary<string, IReadOnlyList<string>>();

    /// <summary>Reads a config from JSON.</summary>
    public static BindgenConfig Parse(string json) =>
        JsonSerializer.Deserialize<BindgenConfig>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })
        ?? throw new BindgenException("The config is empty.");

    /// <summary>Reads a config from a file.</summary>
    public static BindgenConfig Load(string path) => Parse(File.ReadAllText(path));
}
