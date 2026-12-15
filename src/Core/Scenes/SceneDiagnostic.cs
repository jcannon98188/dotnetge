using System;
using System.Collections.Generic;
using DotNetGE.Assets;

namespace DotNetGE.Scenes;

/// <summary>One problem the Scene bake found. Its <see cref="Code"/> names the kind of problem and stays stable, so a build log or a test can match on it.</summary>
[UnstableApi]
public readonly struct SceneDiagnostic : IEquatable<SceneDiagnostic>
{
    /// <summary>The Scene text could not be read: it is not valid JSON with comments, or it does not follow the Scene syntax.</summary>
    public const string SyntaxError = "DNGESC001";

    /// <summary>A Component type the Scene names does not exist in the compiled game.</summary>
    public const string UnknownComponentType = "DNGESC002";

    /// <summary>A field the Scene sets is not a settable field of the Component.</summary>
    public const string UnknownField = "DNGESC003";

    /// <summary>A field value cannot be stored in the field it is for.</summary>
    public const string InvalidValue = "DNGESC004";

    /// <summary>Two Entities of the Scene have the same local name.</summary>
    public const string DuplicateName = "DNGESC005";

    /// <summary>A parent or an Entity field names an Entity the Scene does not have.</summary>
    public const string UnknownEntity = "DNGESC006";

    /// <summary>A nested Scene cannot be found.</summary>
    public const string MissingScene = "DNGESC007";

    /// <summary>Scenes nest each other in a loop.</summary>
    public const string NestingCycle = "DNGESC008";

    /// <summary>An override names something the nested Scene does not have: an Entity, or a Component on it.</summary>
    public const string InvalidOverride = "DNGESC009";

    /// <summary>An Entity lists the same Component type twice.</summary>
    public const string DuplicateComponent = "DNGESC010";

    /// <summary>Entities are each other's ancestors.</summary>
    public const string ParentCycle = "DNGESC011";

    /// <summary>Creates a diagnostic.</summary>
    public SceneDiagnostic(string code, string scene, string message)
    {
        Code = code ?? throw new ArgumentNullException(nameof(code));
        Scene = scene ?? throw new ArgumentNullException(nameof(scene));
        Message = message ?? throw new ArgumentNullException(nameof(message));
    }

    /// <summary>The stable code, such as <c>DNGESC002</c>.</summary>
    public string Code { get; }

    /// <summary>The path of the Scene the problem is in.</summary>
    public string Scene { get; }

    /// <summary>A sentence that says what is wrong and where.</summary>
    public string Message { get; }

    /// <inheritdoc />
    public bool Equals(SceneDiagnostic other) => Code == other.Code && Scene == other.Scene && Message == other.Message;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is SceneDiagnostic other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Code, Scene, Message);

    /// <summary>The diagnostic as the build prints it: <c>DNGESC002: scenes/level.scene: message</c>.</summary>
    public override string ToString() => Code + ": " + Scene + ": " + Message;

    /// <summary>Equality.</summary>
    public static bool operator ==(SceneDiagnostic left, SceneDiagnostic right) => left.Equals(right);

    /// <summary>Inequality.</summary>
    public static bool operator !=(SceneDiagnostic left, SceneDiagnostic right) => !left.Equals(right);
}

/// <summary>What <see cref="SceneBaker.Bake(string, SceneDocument, ComponentCatalog, Func{string, SceneDocument?}?)"/> made of a Scene.</summary>
[UnstableApi]
public sealed class SceneBakeResult
{
    internal SceneBakeResult(byte[] bytes, IReadOnlyList<SceneDiagnostic> diagnostics, IReadOnlyList<AssetId> dataDependencies, IReadOnlyList<AssetId> referenceDependencies)
    {
        Bytes = bytes;
        Diagnostics = diagnostics;
        DataDependencies = dataDependencies;
        ReferenceDependencies = referenceDependencies;
    }

    /// <summary>True when the Scene baked; <see cref="Bytes"/> is empty otherwise.</summary>
    public bool Succeeded => Diagnostics.Count == 0;

    /// <summary>The baked Scene, the same bytes every time the same Scene is baked against the same Components.</summary>
    public byte[] Bytes { get; }

    /// <summary>Every problem found, in the order the Scene lists them. Empty when the bake succeeded.</summary>
    public IReadOnlyList<SceneDiagnostic> Diagnostics { get; }

    /// <summary>The Scene Assets this Scene nests, sorted by id: the dependencies its loader needs Ready before it decodes (ADR 0017).</summary>
    public IReadOnlyList<AssetId> DataDependencies { get; }

    /// <summary>The Assets the Scene's Components refer to, sorted by id: loaded on request, not needed to decode the Scene.</summary>
    public IReadOnlyList<AssetId> ReferenceDependencies { get; }
}
