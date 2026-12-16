using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Build.Tests;

/// <summary>ADR 0027's banned-API list and ADR 0033's additions, as enforced on every project under src/ (and, via the Sdk, every Game Module).</summary>
[TestClass]
public sealed class BannedApiTests
{
    // (file, diagnostic id, text the message must contain, source). One build covers every case.
    private static readonly (string File, string Id, string Mentions, string Source)[] Cases =
    [
        ("Reflection.cs", "RS0030", "System.Reflection", "public class C_@@ { public object? M(System.Reflection.MethodInfo m) => m.Invoke(null, null); }"),
        ("ReflectionEmit.cs", "RS0030", "System.Reflection.Emit", "public class C_@@ { public void M(System.Reflection.Emit.ILGenerator g) { g.Emit(System.Reflection.Emit.OpCodes.Nop); } }"),
        ("DynamicMethod.cs", "RS0030", "DynamicMethod", "public class C_@@ { public object M() => new System.Reflection.Emit.DynamicMethod(\"x\", typeof(void), null); }"),
        ("Activator.cs", "RS0030", "Activator", "public class C_@@ { public object? M() => System.Activator.CreateInstance(typeof(C_@@)); }"),
        ("TypeGetType.cs", "RS0030", "Type.GetType", "public class C_@@ { public System.Type? M() => System.Type.GetType(\"System.String\"); }"),
        ("ExpressionCompile.cs", "RS0030", "Compile", "public class C_@@ { public object M() => System.Linq.Expressions.Expression.Lambda<System.Func<int>>(System.Linq.Expressions.Expression.Constant(1)).Compile(); }"),
        ("Dynamic.cs", "CS0656", "Microsoft.CSharp", "public class C_@@ { public int M(dynamic d) => d.Foo(); }"),
        ("MarshalDelegate.cs", "RS0030", "GetDelegateForFunctionPointer", "public class C_@@ { public System.Delegate M(System.IntPtr p) => System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer(p, typeof(System.Action)); }"),
        ("NativeLibraryLoad.cs", "RS0030", "NativeLibrary", "public class C_@@ { public System.IntPtr M() => System.Runtime.InteropServices.NativeLibrary.Load(\"x\"); }"),
        ("AssemblyLoadContext.cs", "RS0030", "AssemblyLoadContext", "public class C_@@ { public object M() => System.Runtime.Loader.AssemblyLoadContext.Default; }"),
        ("JsImport.cs", "RS0030", "JavaScript", "public class C_@@ { [System.Runtime.InteropServices.JavaScript.JSImport(\"f\")] public static void F() { } }"),
    ];

    [TestMethod]
    public void Every_banned_api_fails_the_build_with_a_named_diagnostic()
    {
        using var fixture = new FixtureBuild();
        foreach (var c in Cases)
        {
            fixture.AddSource(c.File, c.Source.Replace("C_@@", "C_" + System.IO.Path.GetFileNameWithoutExtension(c.File)));
        }

        var result = fixture.Build();

        Assert.AreNotEqual(0, result.ExitCode, result.ToString());
        foreach (var c in Cases)
        {
            var errors = result.ErrorsIn(c.File).ToArray();
            Assert.IsTrue(
                errors.Any(e => e.Contains("error " + c.Id, System.StringComparison.Ordinal) && e.Contains(c.Mentions, System.StringComparison.Ordinal)),
                $"{c.File}: expected {c.Id} mentioning '{c.Mentions}' but got:{System.Environment.NewLine}{string.Join(System.Environment.NewLine, errors)}{System.Environment.NewLine}{result}");
        }
    }

    [TestMethod]
    public void Code_that_uses_none_of_them_builds_clean()
    {
        using var fixture = new FixtureBuild();
        fixture.AddSource("Clean.cs", "namespace Fixture; public static class Clean { public static int Add(int a, int b) => a + b; }");

        var result = fixture.Build();

        Assert.AreEqual(0, result.ExitCode, result.ToString());
    }

    [TestMethod]
    public void A_reasoned_exemption_lets_a_project_use_reflection()
    {
        using var fixture = new FixtureBuild("<DotNetGEAllowReflection>true</DotNetGEAllowReflection><DotNetGEExemptionReason>Dev launcher runs the HMR host.</DotNetGEExemptionReason>");
        fixture.AddSource("Reflection.cs", "namespace Fixture; public class Exempt { public System.Reflection.MethodInfo? M; }");

        var result = fixture.Build();

        Assert.AreEqual(0, result.ExitCode, result.ToString());
    }

    [TestMethod]
    public void A_reasoned_exemption_lets_the_dev_launcher_use_AssemblyLoadContext_and_nothing_else_it_did_not_ask_for()
    {
        using var fixture = new FixtureBuild("<DotNetGEAllowAssemblyLoadContext>true</DotNetGEAllowAssemblyLoadContext><DotNetGEExemptionReason>Dev launcher hosts the Game Module in a collectible context.</DotNetGEExemptionReason>");
        fixture.AddSource("Load.cs", "namespace Fixture; public class Hosted : System.Runtime.Loader.AssemblyLoadContext { public Hosted() : base(\"module\", isCollectible: true) { } }");
        fixture.AddSource("Activator.cs", "namespace Fixture; public class StillBanned { public object? M() => System.Activator.CreateInstance(typeof(StillBanned)); }");

        var result = fixture.Build();

        Assert.AreNotEqual(0, result.ExitCode, result.ToString());
        Assert.IsFalse(result.ErrorsIn("Load.cs").Any(), "AssemblyLoadContext is allowed: " + result);
        Assert.IsTrue(result.ErrorsIn("Activator.cs").Any(e => e.Contains("error RS0030", System.StringComparison.Ordinal)), "the other banned APIs stay banned: " + result);
    }

    [TestMethod]
    public void An_exemption_without_a_reason_is_rejected_as_DNGE0101()
    {
        using var fixture = new FixtureBuild("<DotNetGEAllowReflection>true</DotNetGEAllowReflection>");
        fixture.AddSource("Clean.cs", "namespace Fixture; public static class Clean { }");

        var result = fixture.Build();

        Assert.AreNotEqual(0, result.ExitCode, result.ToString());
        Assert.IsTrue(result.Lines.Any(l => l.Contains("DNGE0101", System.StringComparison.Ordinal)), result.ToString());
    }

    [TestMethod]
    public void A_trim_or_AOT_unsafe_call_fails_the_build()
    {
        using var fixture = new FixtureBuild();
        fixture.AddSource("Trim.cs", "using System.Diagnostics.CodeAnalysis; namespace Fixture; public static class T { [RequiresUnreferencedCode(\"no\")] public static void Bad() { } public static void Caller() { Bad(); } }");

        var result = fixture.Build();

        Assert.AreNotEqual(0, result.ExitCode, result.ToString());
        Assert.IsTrue(result.Lines.Any(l => l.Contains("error IL2026", System.StringComparison.Ordinal)), result.ToString());
    }
}
