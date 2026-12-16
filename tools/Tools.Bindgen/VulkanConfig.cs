using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace DotNetGE.Tools.Bindgen;

/// <summary>
/// What to bind from the Vulkan registry (ADR 0007): a pinned subset of <c>vk.xml</c>, everything listed by name. A new registry release
/// changes nothing until the config and the registry are updated together, and regenerating with no input change writes no diff.
/// </summary>
public sealed record VulkanBindgenConfig
{
    /// <summary>The C# namespace of the generated code.</summary>
    public string Namespace { get; init; } = "DotNetGE.Bindings.Vulkan";

    /// <summary>The pinned registry release, written into the header of every generated file.</summary>
    public string Version { get; init; } = "";

    /// <summary>The registry file, relative to the header directory.</summary>
    public string Registry { get; init; } = "vk.xml";

    /// <summary>The core versions (<c>VK_VERSION_1_0</c> and so on) whose enum additions are read. Their commands are required: <c>Load</c> fails when the driver lacks one.</summary>
    public IReadOnlyList<string> Features { get; init; } = [];

    /// <summary>The extensions whose enum additions and constants are read. Their commands are optional: a function the driver lacks stays a null pointer.</summary>
    public IReadOnlyList<string> Extensions { get; init; } = [];

    /// <summary>The commands to bind, by C name. Each must belong to one of <see cref="Features"/> or <see cref="Extensions"/>.</summary>
    public IReadOnlyList<string> Commands { get; init; } = [];

    /// <summary>Commands whose first parameter is a device but that are loaded through the instance (<c>vkGetDeviceProcAddr</c>).</summary>
    public IReadOnlyList<string> InstanceCommands { get; init; } = [];

    /// <summary>Types to bind besides those the commands use, by C name (the structures a <c>pNext</c> chain carries are only reachable this way).</summary>
    public IReadOnlyList<string> Types { get; init; } = [];

    /// <summary>The API constants and extension constants to bind: a name ending in <c>*</c> is a prefix, anything else is exact.</summary>
    public IReadOnlyList<string> Constants { get; init; } = [];

    /// <summary>External type names (platform types the registry does not define) mapped to the C# type they stand for; <c>void</c> makes an opaque type that is only used through pointers.</summary>
    public IReadOnlyDictionary<string, string> TypeOverrides { get; init; } = new Dictionary<string, string>();

    /// <summary>Reads a config from JSON.</summary>
    public static VulkanBindgenConfig Parse(string json) =>
        JsonSerializer.Deserialize<VulkanBindgenConfig>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })
        ?? throw new BindgenException("The config is empty.");

    /// <summary>Reads a config from a file.</summary>
    public static VulkanBindgenConfig Load(string path) => Parse(File.ReadAllText(path));
}
