using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Shaders.Compiler.Cases;

/// <summary>
/// The "all emitted SPIR-V passes spirv-val" gate over the project's recorded WGSL corpus (tests/corpus/wgsl): every program the front-end accepts
/// is emitted, and every module that comes out is validated. A program the backend declines must say so with one of the registered
/// unsupported-construct diagnostics; anything else (a crash, a module the validator rejects) is a defect.
/// </summary>
public static class SpirvCorpusCases
{
    [Case]
    public static void Every_accepted_own_program_emits_valid_spirv_or_is_declined_with_an_unsupported_diagnostic()
    {
        AssertCorpusIsValid("own");
    }

    [Case]
    public static void Every_accepted_CTS_program_emits_valid_spirv_or_is_declined_with_an_unsupported_diagnostic()
    {
        AssertCorpusIsValid("cts");
    }

    private static readonly HashSet<string> s_declines = new(StringComparer.Ordinal) { "UnsupportedConstruct", "UnsupportedType", "UnsupportedBuiltin", "MissingOverrideDefault" };

    private static void AssertCorpusIsValid(string set)
    {
        if (!Spirv.HasValidator())
        {
            return;
        }

        var root = FindRoot(set);
        var failures = new ConcurrentBag<string>();
        var emitted = 0;
        var declined = 0;
        var rejectedByFrontEnd = 0;
        var withoutEntryPoint = 0;
        var reasons = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        Parallel.ForEach(Directory.EnumerateFiles(root, "*.wgsl").Order(StringComparer.Ordinal), new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount) }, file =>
        {
            var name = Path.GetFileName(file);
            var source = Encoding.UTF8.GetString(File.ReadAllBytes(file));
            var compiled = WgslCompiler.Compile(source);
            if (!compiled.Succeeded)
            {
                System.Threading.Interlocked.Increment(ref rejectedByFrontEnd);
                return;
            }

            if (compiled.Module!.EntryPoints.Count == 0)
            {
                // A program that is only declarations and helper functions has nothing to run, and a module without an entry point is not a Shader.
                System.Threading.Interlocked.Increment(ref withoutEntryPoint);
                return;
            }

            SpirvResult result;
            try
            {
                result = SpirvBackend.Emit(compiled.Module!);
            }
            catch (Exception exception)
            {
                failures.Add(name + ": the backend threw " + exception.GetType().Name + ": " + exception.Message);
                return;
            }

            if (!result.Succeeded)
            {
                if (result.Diagnostics.All(d => s_declines.Contains(d.Name)))
                {
                    System.Threading.Interlocked.Increment(ref declined);
                    reasons.AddOrUpdate(Reason(result), 1, (_, count) => count + 1);
                }
                else
                {
                    failures.Add(name + ": " + Spirv.Describe(result));
                }

                return;
            }

            System.Threading.Interlocked.Increment(ref emitted);
            var error = Spirv.ValidationError(result.Words!);
            if (error is not null)
            {
                failures.Add(name + ": spirv-val rejected the module: " + error.Split('\n')[0].Trim());
            }
        });

        Console.WriteLine($"  {set}: {emitted} programs emitted valid SPIR-V, {declined} were declined as unsupported, {withoutEntryPoint} have no entry point, {rejectedByFrontEnd} are rejected by the front-end");
        foreach (var (reason, count) in reasons.OrderByDescending(r => r.Value).ThenBy(r => r.Key, StringComparer.Ordinal))
        {
            Console.WriteLine($"    declined x{count}: {reason}");
        }

        Assert.True(failures.IsEmpty, failures.Count + " " + set + " programs failed:\n" + string.Join("\n", failures.Order(StringComparer.Ordinal).Take(40)));
        Assert.True(emitted > 0, "no " + set + " program was emitted");
    }

    private static string Reason(SpirvResult result)
    {
        var first = result.Diagnostics.First();
        var message = first.Message;
        var quote = message.IndexOf('\'', StringComparison.Ordinal);
        var end = quote < 0 ? -1 : message.IndexOf('\'', quote + 1);
        return first.Name + (end > quote && quote >= 0 ? " " + message[quote..(end + 1)] : string.Empty);
    }

    private static string FindRoot(string set)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DotNetGE.slnx")))
            {
                return Path.Combine(dir.FullName, "tests", "corpus", "wgsl", set);
            }
        }

        throw new InvalidOperationException("DotNetGE.slnx was not found above " + AppContext.BaseDirectory);
    }
}
