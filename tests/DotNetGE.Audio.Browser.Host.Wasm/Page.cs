using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Threading.Tasks;

namespace DotNetGE.Audio.Browser.Host;

/// <summary>What the page reports of the AudioContext and of the engine's output.</summary>
internal readonly record struct PageState(string State, double Time, double Peak, double Rms, int Voices, bool Locked, bool HasEngine);

/// <summary>The things only the page can do: say what the context is doing, send the user gesture, and render a scene on an OfflineAudioContext.</summary>
[SupportedOSPlatform("browser")]
internal static partial class Page
{
    public static async Task<PageState> StateAsync()
    {
        using var document = JsonDocument.Parse(await Call("state", string.Empty));
        var root = document.RootElement;
        var probe = root.GetProperty("probe");
        return probe.ValueKind == JsonValueKind.Object
            ? new PageState(root.GetProperty("state").GetString()!, root.GetProperty("time").GetDouble(), probe.GetProperty("peak").GetDouble(), probe.GetProperty("rms").GetDouble(), probe.GetProperty("voices").GetInt32(), probe.GetProperty("locked").GetBoolean(), true)
            : new PageState(root.GetProperty("state").GetString()!, root.GetProperty("time").GetDouble(), 0, 0, 0, false, false);
    }

    public static async Task<IReadOnlyList<string>> ErrorsAsync()
    {
        using var document = JsonDocument.Parse(await Call("state", string.Empty));
        var errors = new List<string>();
        foreach (var error in document.RootElement.GetProperty("errors").EnumerateArray())
        {
            errors.Add(error.GetString()!);
        }

        return errors;
    }

    /// <summary>Has the driver send a real click to the page, which a browser counts as the user's gesture.</summary>
    public static async Task GestureAsync() => await Call("gesture", string.Empty);

    /// <summary>Plays the messages on an OfflineAudioContext of <paramref name="channels"/> channels with the page's engine and returns <paramref name="frames"/> interleaved frames.</summary>
    public static async Task<float[]> RenderAsync(int channels, int frames, IEnumerable<byte[]> messages)
    {
        var request = JsonSerializer.Serialize(new RenderRequest(channels, frames, [.. System.Linq.Enumerable.Select(messages, Convert.ToBase64String)]), PageJson.Default.RenderRequest);
        var bytes = Convert.FromBase64String(await Call("render", request));
        var samples = new float[bytes.Length / sizeof(float)];
        Buffer.BlockCopy(bytes, 0, samples, 0, bytes.Length);
        return samples;
    }

    [JSImport("call", "dotnetge-audio-test")]
    [return: JSMarshalAs<JSType.Promise<JSType.String>>]
    private static partial Task<string> Call(string name, string argument);
}

internal sealed record RenderRequest(int Channels, int Frames, string[] Messages);

[System.Text.Json.Serialization.JsonSourceGenerationOptions(PropertyNamingPolicy = System.Text.Json.Serialization.JsonKnownNamingPolicy.CamelCase)]
[System.Text.Json.Serialization.JsonSerializable(typeof(RenderRequest))]
internal sealed partial class PageJson : System.Text.Json.Serialization.JsonSerializerContext
{
}
