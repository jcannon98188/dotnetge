---
kind: ticket
title: Source generators and NativeAOT constraints in .NET 11
status: resolved
type: research
created: 2026-12-11
updated: 2026-12-11T02:05:55Z
---

## Question

What can and cannot be done with source generators and NativeAOT/trimming in .NET 11 / current C#? Cover incremental generator constraints and performance, interceptors, generator-emitted code vs reflection replacements (serialization, DI, query generation), what remains trim-unsafe (dynamic code, Expression trees, generic virtual methods, Reflection.Emit), unmanaged-callable/function-pointer support, and ref-struct/Span/generic-math features relevant to a data-oriented engine. Primary sources only. Facts only.

## Answer

Researched 2026-12-10 against primary sources (Roslyn docs, Microsoft Learn, dotnet/runtime GitHub). Detail: branch `research/sourcegen-nativeaot`, file `docs/research/06-sourcegen-nativeaot.md` (pushed, no PR).

Key facts and constraints:
- Baseline: .NET 11 is GA; C# 15 is default for net11.0. C# 15 adds unions, closed hierarchies, collection-expression args, extension indexers; the new memory-safety model is preview only (LangVersion=preview).
- Incremental generators: additive only (cannot modify user code), unordered, cannot see other generators' output; ISourceGenerator is deprecated in favour of IIncrementalGenerator; must be deterministic. Pipeline models must be value-equatable (records; wrap arrays/ImmutableArray), and must not hold ISymbol/Compilation/SyntaxNode/Location. ForAttributeWithMetadataName is documented as ~99x more efficient than CreateSyntaxProvider; avoid indirect-marker scanning and NormalizeWhitespace; emit text, not SyntaxNodes. Diagnostics are better reported from a separate analyzer.
- Interceptors: stable since .NET 9.0.2xx SDK. Only ordinary member method calls are interceptable; interceptors cannot live in generic types; the consumer must opt in via InterceptorsNamespaces; location encoding is versioned.
- Reflection replacements that exist: System.Text.Json source gen (set JsonSerializerIsReflectionEnabledByDefault=false; non-generic JsonStringEnumConverter unsupported on AOT; object-typed members need registered runtime types), LibraryImport (compile-time marshalling, needs AllowUnsafeBlocks), configuration-binding generator. No first-party DI generator found.
- NativeAOT/trim limits: no dynamic loading, no Reflection.Emit/runtime codegen, no C++/CLI, no built-in COM; System.Linq.Expressions is interpreted only; struct generic instantiations and generic virtual methods are fully pre-generated (size cost); MakeGenericType/MakeGenericMethod only warn-free when statically visible (or class-constrained); some runtime libs not fully annotated. Trim warnings should be zero; suppress only via UnconditionalSuppressMessage.
- Interop: UnmanagedCallersOnly must be static, non-generic, blittable, not called from managed. AOT exports only from the published assembly with EntryPoint. New in .NET 11: a non-blittable UCO signature called from native fails fast (InvalidProgramException) unless runtime marshalling is disabled. delegate* unmanaged[...] is supported; DirectPInvoke plus NativeLibrary enables static linking; DisableRuntimeMarshalling restricts to blittable types and no SetLastError/ref/out.
- Language features for data-oriented code: C# 13 allows ref struct generics (allows ref struct) and ref struct interfaces (no conversion to the interface); ref struct cannot be a class field or cross await/yield; generic math (INumber etc.) available; .NET 11 adds SIMD lane APIs, Complex<T>, FP16, AVX-VNNI-512, plus JIT bounds-check and devirtualization improvements.
- Platforms: NativeAOT supports Windows x64/arm64/x86, Linux x64/arm64/arm, macOS, iOS/tvOS/MacCatalyst (since .NET 9), Android experimental. IMPORTANT for the WASM V1 target: official NativeAOT for browser-wasm is NOT in .NET 11; the tracking epic dotnet/runtime#132798 is milestone 12.0.0, and browser WASM stays on Mono in .NET 11 (CoreCLR-on-WASM is progressing but not the shipping path). Trimming/reflection-free code applies today; NativeAOT as the browser compile mode is a .NET 12 target.

Unverified: required TFM for generator assemblies (netstandard2.0 not confirmed on any fetched primary page); what NativeAOT reflection still works without annotations (Learn page 404); stock DI container behaviour for value-type open generics under AOT; LINQ/EF query-generation generators; runtimelab NativeAOT-LLVM status beyond third-party report; wording conflict between the .NET 11 runtime page (mentions NativeAOT WASM publish fix) and the epic (not shipped).
