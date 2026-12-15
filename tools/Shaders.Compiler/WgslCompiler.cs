using System.Collections.Generic;

namespace DotNetGE.Shaders.Compiler;

/// <summary>The outcome of compiling one WGSL module: a verdict, the diagnostics, and the typed IR when accepted.</summary>
public sealed class CompileResult
{
    internal CompileResult(IReadOnlyList<ShaderDiagnostic> diagnostics, IrModule? module)
    {
        Diagnostics = diagnostics;
        Module = module;
    }

    /// <summary>True when the Shader is accepted (no error diagnostics).</summary>
    public bool Succeeded => Module is not null;

    /// <summary>Every diagnostic reported, in source order of discovery.</summary>
    public IReadOnlyList<ShaderDiagnostic> Diagnostics { get; }

    /// <summary>The typed IR of an accepted Shader; <c>null</c> when rejected.</summary>
    public IrModule? Module { get; }
}

/// <summary>
/// The WGSL front-end: parse, validate and lower WGSL text to the typed IR (ADR 0009). It decides accept or reject the way the WebGPU
/// specification does; it runs as build and dev tooling only, on CoreCLR.
/// </summary>
public static class WgslCompiler
{
    /// <summary>Compiles one WGSL module.</summary>
    public static CompileResult Compile(string source)
    {
        var text = new SourceText(source);
        var bag = new DiagnosticBag();
        var tokens = Lexer.Tokenize(text, bag);
        if (bag.HasErrors)
        {
            return new CompileResult(bag.Items, null);
        }

        var tree = Parser.Parse(text, tokens, bag);
        if (tree is null || bag.HasErrors)
        {
            return new CompileResult(bag.Items, null);
        }

        var module = Checker.Check(text, tree, bag);
        return new CompileResult(bag.Items, bag.HasErrors ? null : module);
    }
}
