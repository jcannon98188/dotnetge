using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using DotNetGE.Audio.Browser.Host;

[assembly: SupportedOSPlatform("browser")]

// The WebAudio Backend's Cases against the real thing: a WebAudioBackend over BrowserAudioHost in the Mono runtime in a Worker, the engine and an AudioContext in the page
// of headless Chromium behind it (main.mjs, page.mjs, worker.mjs). The Cases are async, because the engine's answers reach the Worker only when its event loop runs, so
// this is a small runner of its own with the NDJSON of the shared one: run-start, one case event each, run-end; and --expect-count, --case and --list.
var all = ChromiumCases.All;
var flag = (string name) => Array.IndexOf(args, name);
if (flag("--list") >= 0)
{
    foreach (var c in all)
    {
        Console.Out.WriteLine(Line(w =>
        {
            w.WriteString("event", "list");
            w.WriteString("name", c.Name);
            w.WriteStartArray("capabilities");
            w.WriteEndArray();
        }));
    }

    return 0;
}

var only = flag("--case");
var selected = only < 0 ? all : all.Where(c => c.Name == args[only + 1] || c.Name.EndsWith("." + args[only + 1], StringComparison.Ordinal)).ToList();
var expected = flag("--expect-count");
Console.Out.WriteLine(Line(w =>
{
    w.WriteString("event", "run-start");
    w.WriteNumber("registered", all.Count);
    if (expected >= 0)
    {
        w.WriteNumber("expected", int.Parse(args[expected + 1], System.Globalization.CultureInfo.InvariantCulture));
    }
}));

var passed = 0;
var failed = 0;
foreach (var c in selected)
{
    var clock = Stopwatch.StartNew();
    string? failure = null;
    try
    {
        await c.Run();
    }
    catch (Exception e)
    {
        failure = e.ToString();
    }

    if (failure is null)
    {
        passed++;
    }
    else
    {
        failed++;
    }

    Console.Out.WriteLine(Line(w =>
    {
        w.WriteString("event", "case");
        w.WriteString("name", c.Name);
        w.WriteStartArray("capabilities");
        w.WriteEndArray();
        w.WriteString("outcome", failure is null ? "passed" : "failed");
        w.WriteNumber("durationMs", Math.Round(clock.Elapsed.TotalMilliseconds, 3));
        if (failure is not null)
        {
            w.WriteString("message", failure);
        }
    }));
}

var countOk = expected < 0 || int.Parse(args[expected + 1], System.Globalization.CultureInfo.InvariantCulture) == all.Count;
if (!countOk)
{
    Console.Out.WriteLine(Line(w =>
    {
        w.WriteString("event", "error");
        w.WriteString("message", $"expected {args[expected + 1]} Cases but {all.Count} are registered");
    }));
}

var ok = failed == 0 && countOk;
Console.Out.WriteLine(Line(w =>
{
    w.WriteString("event", "run-end");
    w.WriteNumber("total", selected.Count);
    w.WriteNumber("passed", passed);
    w.WriteNumber("failed", failed);
    w.WriteNumber("skipped", 0);
    w.WriteBoolean("ok", ok);
}));

// The browser's own errors (a node that would not connect, a clip it could not decode) are not Audio Backend completions, so the Cases do not see them.
// A Backend that left one has not conformed whatever the Cases said.
var errors = await Page.ErrorsAsync();
foreach (var message in errors)
{
    Console.Error.WriteLine("browser error: " + message);
    Console.Out.WriteLine(Line(w =>
    {
        w.WriteString("event", "error");
        w.WriteString("message", "browser error: " + message);
    }));
}

return ok && errors.Count == 0 ? 0 : 1;

static string Line(Action<Utf8JsonWriter> write)
{
    using var stream = new System.IO.MemoryStream();
    using (var writer = new Utf8JsonWriter(stream))
    {
        writer.WriteStartObject();
        write(writer);
        writer.WriteEndObject();
    }

    return Encoding.UTF8.GetString(stream.ToArray());
}
