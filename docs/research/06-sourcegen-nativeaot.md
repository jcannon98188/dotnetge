# Research 06: Source generators and NativeAOT constraints in .NET 11

Ticket: `engine-architecture/06`. Researched 2026-12-10. Facts and constraints only; no design decisions.

Source convention: every claim cites the page that owns it. Microsoft Learn pages are cited with their `updated_at` stamp as served on 2026-12-10. "GA" means .NET 11 general availability (Learn's "What's new in .NET 11" is "last updated for the general availability (GA) release", page stamp 2026-12-01).

## 0. Version baseline

- .NET 11 is GA. C# 15 is the default language version for `net11.0`. Source: [What's new in .NET 11](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/overview) (2026-12-01).
- C# 15 features: collection expression arguments (`with(...)`), union types (`union` keyword), closed hierarchies (`closed` modifier), extension indexers, labeled `break`/`continue`, non-virtual static interface members on older runtimes, and a **preview-only** memory safety model (needs `LangVersion=preview`). Source: [What's new in C# 15](https://learn.microsoft.com/en-us/dotnet/csharp/whats-new/csharp-15) (2026-11-19).
- .NET 11 raises the minimum hardware baseline to x86-64-v2 on x86/x64 (R2R target x86-64-v3 on Windows/Linux), and adds `LSE` to the Windows Arm64 baseline. Source: [What's new in .NET 11 runtime](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/runtime) (2026-12-10).

## 1. Incremental source generators: model and constraints

Primary sources: Roslyn docs [incremental-generators.md](https://github.com/dotnet/roslyn/blob/main/docs/features/incremental-generators.md), [incremental-generators.cookbook.md](https://github.com/dotnet/roslyn/blob/main/docs/features/incremental-generators.cookbook.md), [source-generators.md](https://github.com/dotnet/roslyn/blob/main/docs/features/source-generators.md) (all `main` branch, fetched 2026-12-10; GitHub pages carry no version stamp).

### Capabilities and hard limits

- Generators are **additive only**: they "may not modify existing user code". They are not a mechanism for IL weaving, rewriting or adding language features (cookbook).
- Generators run **unordered**; each sees the same input compilation and **cannot see files produced by other generators** (source-generators.md, cookbook).
- `ISourceGenerator` is **deprecated** in favour of `IIncrementalGenerator` (source-generators.md).
- A generator cannot build the assembly it is defined in; it is loaded from an external assembly via the analyzer mechanism (source-generators.md).
- Generators must be **deterministic**; incremental generators "actively require this property" (incremental-generators.md).
- Cookbook recommends reporting diagnostics from a separate analyzer rather than the generator.
- Non-C# inputs come in via `AdditionalTextsProvider` (`AdditionalFiles` items); settings via `CompilerVisibleProperty` / `CompilerVisibleItemMetadata` read through `AnalyzerConfigOptionsProvider` (cookbook).
- Packaging: generator goes in `analyzers/dotnet/cs`; runtime dependencies as public package references, generation-time dependencies private and packaged manually (cookbook).
- An experimental "pre-compilation source output" exists (requires suppressing `RSEXPERIMENTAL007`): it can read additional files, parse options and analyzer config but not `CompilationProvider` or `SyntaxProvider` (cookbook).
- Cookbook lists "breaking changes: None currently".

### Pipeline model

- `Initialize` is called once for the host lifetime; it builds an immutable pipeline whose transformations re-run only when their inputs change (incremental-generators.md).
- Inputs are providers: `CompilationProvider`, `AdditionalTextsProvider`, `AnalyzerConfigOptionsProvider`, `MetadataReferencesProvider`, `ParseOptionsProvider`, and `SyntaxProvider` (the last is created through `CreateSyntaxProvider` / `ForAttributeWithMetadataName`).
- `RegisterPostInitializationOutput` takes no inputs and runs before the pipeline; output is visible to the semantic model. Typical use: emit marker attributes. Mark them with `Microsoft.CodeAnalysis.EmbeddedAttribute` (via `AddEmbeddedAttributeDefinition`) to avoid duplicate-type warnings across `InternalsVisibleTo` projects (cookbook).
- Output registration methods are terminal. `RegisterImplementationSourceOutput` marks output as having no semantic impact so a host such as the IDE may skip it.

### Incrementality and caching rules

- Results are compared with `EqualityComparer<T>` by default (custom via `WithComparer`); comparers run only when the source item changed.
- Models must be value-equatable: use records; wrap arrays, `ImmutableArray<T>` and `List<T>` in a type with value equality because they use reference equality (cookbook).
- Do not put `ISymbol`, `Compilation`, `SyntaxNode` or `Location` in pipeline models. Syntax nodes and locations become non-equatable after any edit in their file; extract strings/value types early (both docs).
- Do not `Combine` the raw `Compilation` with other inputs; select the needed property (for example assembly name) first, or unrelated edits re-run output (incremental-generators.md).
- Use many small transformation steps; each is a cache checkpoint.

### Performance guidance (as stated by Roslyn docs)

- Prefer `ForAttributeWithMetadataName` over `CreateSyntaxProvider`: the two docs state "usually 99x more efficient" and "at least 99x more efficient" respectively. The `transform` still re-runs on every change so semantic changes are seen; pass the fully qualified metadata name without assembly (generic arity as `` `1 ``).
- Keep the syntactic `predicate` cheap; it is skipped for unchanged trees. `transform` re-runs for all selected nodes even in unchanged files.
- Do not build output as `SyntaxNode`s; use an indented text writer. `NormalizeWhitespace` is "often quite expensive" (cookbook).
- Avoid scanning for indirect markers (types indirectly implementing an interface, inheriting a base type, or inheriting a marker attribute): "expensive and cannot be done incrementally". Prefer a sealed marker attribute plus an analyzer to flag misuse (cookbook).
- Forward `CancellationToken`; call `ThrowIfCancellationRequested()` in loops.
- Test with the `Microsoft.CodeAnalysis.Testing` source generator packages (cookbook).

Not verified: the target framework generators must be built for. The Roslyn docs fetched do not state it (Learn's [Roslyn SDK overview](https://learn.microsoft.com/en-us/dotnet/csharp/roslyn-sdk/), 2026-10-29, also does not). The widely known `netstandard2.0` requirement was not confirmed from a primary page in this pass.

## 2. Interceptors

Source: Roslyn [interceptors.md](https://github.com/dotnet/roslyn/blob/main/docs/features/interceptors.md) (`main`, fetched 2026-12-10).

- Status: "first shipped experimentally in .NET 8, with stable support in .NET 9.0.2xx SDK and later." Therefore stable on .NET 11.
- Mechanism: `[InterceptsLocation(version, data)]` on a method; version 1 data = base64 of a 16-byte xxHash128 file checksum + position + display name. "The compiler may introduce new encodings ... with corresponding new version numbers." Generators should call `GetInterceptableLocation` on the semantic model instead of computing it.
- Only ordinary member method calls can be intercepted. Not interceptable: constructors, delegates, properties, local functions, operators, conversions to delegate types, address-of usages. `receiver?.M()` and `ptr->M()` are interceptable.
- Interceptor may not be declared inside a generic type; it must be non-generic or have arity = containing types' arities + the method's arity. Arity need not match the intercepted method, so a generic method can be intercepted by a non-generic one.
- Signature must match on return type, parameter types and ref kinds (including the `this` parameter). Names, defaults, `params` need not match. `[CallerLineNumber]`-style attributes on the interceptor are ignored.
- Two interceptors for one location is a compile error. The interceptor must be accessible at the call site (a file-local interceptor can intercept other files).
- User opt-in: the consuming project must list allowed namespaces in `<InterceptorsNamespaces>` (`<InterceptorsPreviewNamespaces>` is a compatibility alias). Each generator should use its own namespace and declare `InterceptsLocationAttribute` file-local.
- Editor behaviour: diagnostics mostly appear in command-line builds; the editor treats interception as a post-compilation step.

## 3. Generator-emitted code vs reflection replacements

### Serialization (System.Text.Json)

Sources: [STJ source generation](https://learn.microsoft.com/en-us/dotnet/standard/serialization/system-text-json/source-generation) (2026-03-30); [Known trimming incompatibilities](https://learn.microsoft.com/en-us/dotnet/core/deploying/trimming/incompatibilities) (2025-12-03).

- Mechanism: partial class deriving `JsonSerializerContext` + `[JsonSerializable(typeof(T))]`; call overloads taking `JsonTypeInfo<T>`, the context, or options with `TypeInfoResolver = Context.Default`. Two modes: metadata-based and serialization-optimization (fast path).
- Members declared `object` need their runtime types registered with `[JsonSerializable]`.
- Fast-path mode is not supported for asynchronous serialization.
- Reflection is the default fallback and "can break Native AOT apps". `JsonSerializerIsReflectionEnabledByDefault=false` makes reflection-based use throw `InvalidOperationException`; it is automatically disabled when `PublishTrimmed` is on and the property is unset. `JsonSerializer.IsReflectionEnabledByDefault` is a link-time constant.
- The non-generic `JsonStringEnumConverter` is not supported on Native AOT; use `JsonStringEnumConverter<TEnum>`.
- Learn lists reflection-based serializers as trim-incompatible with alternatives: Newtonsoft.Json -> source-generated STJ; `ConfigurationManager` -> configuration-binding source generator; `BinaryFormatter` -> migrate away (incompatibilities page).
- .NET 11 STJ adds C#/F# union support, JSONL and "expanded polymorphism and source generation" ([.NET 11 overview](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/overview)).

### P/Invoke marshalling

Sources: [P/Invoke source generation](https://learn.microsoft.com/en-us/dotnet/standard/native-interop/pinvoke-source-generation) (2025-12-04); [Disabled runtime marshalling](https://learn.microsoft.com/en-us/dotnet/standard/native-interop/disabled-marshalling) (2026-10-21).

- `[LibraryImport]` on a `static partial` method triggers compile-time marshalling generation, removing the runtime IL stub (not available to AOT/trimming), and allowing inlining. Requires `AllowUnsafeBlocks`. Enabled by default since .NET 7 SDK.
- Differences from `DllImport`: `CharSet` -> `StringMarshalling` (ANSI removed, UTF-8 added); calling convention via `UnmanagedCallConv`; no `BestFitMapping`, `ThrowOnUnmappableChar`, `ExactSpelling`, `PreserveSig`; some `MarshalAs` settings unsupported (generator emits errors).
- `DisableRuntimeMarshallingAttribute` (assembly level): `SetLastError=true`, `LCIDConversion`, varargs, and `in`/`ref`/`out` parameters have no effect or throw; only blittable primitives, `nint`/`nuint`, and `unmanaged` structs without `LayoutKind.Auto` fields are allowed; managed types such as delegates are rejected for P/Invoke.
- Under the updated C# 15 memory safety preview, every `extern` member (including `LibraryImport` partial methods) must be marked `safe` or `unsafe` ([Unsafe code](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/unsafe-code), 2026-10-26).

### Dependency injection

- Learn's trim guide labels "complex DI containers" as often incompatible and suggests "source-generated DI or registering services explicitly" ([Fixing trim warnings](https://learn.microsoft.com/en-us/dotnet/core/deploying/trimming/fixing-warnings), 2025-11-19). It does not name a first-party DI source generator.
- `Microsoft.Extensions.DependencyInjection` relies on constructor selection by DI-resolvable parameters and on open generics (`ILogger<T>`) ([DI overview](https://learn.microsoft.com/en-us/dotnet/core/extensions/dependency-injection/overview), 2026-04-23). The runtime feature switch `VerifyDependencyInjectionOpenGenericServiceTrimmability` verifies trimming annotations on open generic services ([feature-switches.md](https://github.com/dotnet/runtime/blob/main/docs/workflow/trimming/feature-switches.md)).
- Not verified: whether the stock Microsoft container is fully Native AOT-clean for value-type open generics. Not researched in primary detail; no engine-relevant first-party DI generator was found.

### Configuration, query generation

- The configuration-binding source generator is cited as the replacement for reflection-based binding (incompatibilities page). Query-generation (LINQ/EF-style) generators were not researched in primary sources in this pass.

## 4. Trimming and NativeAOT: what remains unsupported or unsafe

Sources: [Native AOT overview](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/) (2026-12-03); [Known trimming incompatibilities](https://learn.microsoft.com/en-us/dotnet/core/deploying/trimming/incompatibilities) (2025-12-03); [Fixing trim warnings](https://learn.microsoft.com/en-us/dotnet/core/deploying/trimming/fixing-warnings) (2025-11-19); [IL3050](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/warnings/il3050) (2025-12-03); [Intrinsic RequiresDynamicCode APIs](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/intrinsic-requiresdynamiccode-apis) (2025-12-03).

Native AOT limitations as listed by Learn:
- No dynamic loading (`Assembly.LoadFile`).
- No runtime code generation (`System.Reflection.Emit`).
- No C++/CLI; on Windows no built-in COM.
- Requires trimming (and implies single-file).
- `System.Linq.Expressions` always uses the **interpreted** form (slower).
- Generics over struct type arguments get specialised code per instantiation; in Native AOT all instantiations are pre-generated, which can significantly affect size. "Generic virtual methods and generic instance methods will also have an instantiation for every implementing or overriding type."
- Not all runtime libraries are fully annotated; some warnings are not actionable.
- Diagnostics/debugging and profiling have limitations.
- Self-contained only, RID-specific; no portable (`any`) runtime.

Trimming:
- Incompatible: runtime codegen via JIT/Reflection.Emit; dynamic assembly loading/plugins; WPF/WinForms (trimming disabled in SDK); C++/CLI; built-in COM marshalling.
- Fix order per Learn: (1) eliminate reflection (compile-time generics instead of `Activator.CreateInstance(Type)`; source generators), (2) `DynamicallyAccessedMembers`, (3) `RequiresUnreferencedCode`, (4) suppress with `UnconditionalSuppressMessage` only (not `#pragma`/`SuppressMessage`).
- `DynamicallyAccessedMemberTypes.All` preserves all members of a type and nested types and can cause unfixable cascading warnings.
- "An app that uses trimming shouldn't produce any trim warnings."

`RequiresDynamicCode` (IL3050):
- Warns on `MakeGenericType`, etc. Since .NET 9, `Type.MakeGenericType` and `MethodInfo.MakeGenericMethod` do not warn when the generic definition **and** the arguments are statically visible in the calling method body, or when the definition is visible and all its type parameters are `class`-constrained.
- `Enum.GetValues(Type)`, `Marshal.SizeOf(Type)`, `Marshal.PtrToStructure(IntPtr, Type)` and similar do not warn if the concrete type is statically visible; they do for `typeof(T)` or unknown types.
- `RuntimeFeature.IsDynamicCodeSupported` can be forced false via the `DynamicCodeSupport` feature switch to test AOT fallbacks without publishing AOT ([feature-switches.md](https://github.com/dotnet/runtime/blob/main/docs/workflow/trimming/feature-switches.md)).

Analyzers/metadata:
- `IsAotCompatible=true` enables `IsTrimmable`, `EnableTrimAnalyzer`, `EnableSingleFileAnalyzer`, `EnableAotAnalyzer`. AOT analysis needs `net8.0`+. `IsAotCompatible` assembly metadata was introduced in .NET 10; `VerifyReferenceAotCompatibility` (warning IL3058) is opt-in. `PublishAot=true` also turns on dynamic-code analysis at build/edit time.

.NET 11 NativeAOT-specific changes:
- Faster interface dispatch via a shared dispatch helper; generic virtual method dispatch also uses shared dispatch-cell infrastructure. `Assembly.GetCallingAssembly()` now works on NativeAOT when stack trace data is available. Runtime Async supports NativeAOT. ([.NET 11 runtime](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/runtime))
- The JIT can devirtualize generic virtual methods (JIT only; not an AOT guarantee). Same page.
- Default comparers (`Comparer<T>.Default`, `EqualityComparer<T>.Default`) are specialised in R2R images, "mirroring the NativeAOT approach".

Not verified: a complete current list of types/members for which NativeAOT reflection still works without metadata (the `reflection-in-aot-mode` Learn page returned 404). Treat reflection metadata availability as unverified; the Learn guidance above (no reflection, source generators) stands.

## 5. Unmanaged-callable, function pointers, native exports, interop

Sources: [UnmanagedCallersOnlyAttribute](https://learn.microsoft.com/en-us/dotnet/api/system.runtime.interopservices.unmanagedcallersonlyattribute?view=net-11.0) (2026-09-02); [Native interop with Native AOT](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/interop) (2026-11-04); [Unsafe code, pointers and function pointers](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/unsafe-code) (2026-10-26).

- `[UnmanagedCallersOnly]`: method must be `static`; must not be called from managed code; only blittable arguments; no generic type parameters and not inside a generic class. Optional `CallConvs`; optional `EntryPoint` (if omitted, no named export). The attribute also lists an `AssociatedSourceType` field (no description on the page).
- Function pointers: `delegate*` (`managed`, `unmanaged`, `unmanaged[Cdecl|Stdcall|Fastcall|Thiscall]`) compile to `calli`; `&Method` only for static methods or static local functions; declaring and calling require `unsafe`. Pass `&UcoMethod` as `delegate* unmanaged[Cdecl]<...>` to native code.
- Native AOT exports: methods marked `UnmanagedCallersOnly` with a non-empty `EntryPoint` in the **published assembly** are exported as C entry points (methods from project/package references are not exported).
- New in .NET 11: when runtime marshalling is enabled, Native AOT throws `InvalidProgramException` (fail fast, uncatchable) if native calls a `UnmanagedCallersOnly` method with a non-blittable signature (for example `bool` return, `char` parameter). Remedy: blittable types or disable runtime marshalling in the declaring assembly.
- Direct P/Invoke: AOT binds P/Invokes lazily by default. `<DirectPInvoke Include="lib"/>` or `lib!entry` (and `<DirectPInvokeList>`) generate direct calls bound by the OS loader at startup, enabling static linking via `<NativeLibrary Include=".lib/.a"/>`; missing libraries/entry points fail startup; `DefaultDllImportSearchPaths` is not respected; extra linker flags via `<LinkerArg>`.
- Updated memory safety (C# 15 preview): pointer declaration/`&`/`fixed`/`stackalloc`-to-pointer/`sizeof` become safe-context operations; dereference, member/element access, function-pointer invocation and fixed-buffer element access still require `unsafe`. Needs `LangVersion=preview` and, for the full rules, the `updated-memory-safety-rules` feature flag. Preview; not stable.

## 6. Ref structs, Span, generic math, other language features relevant to data-oriented code

Sources: [ref struct](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/builtin-types/ref-struct) (2026-10-21); [What's new in C# 13](https://learn.microsoft.com/en-us/dotnet/csharp/whats-new/csharp-13) (2026-12-01); [Generic math](https://learn.microsoft.com/en-us/dotnet/standard/generics/math) (2026-03-30).

- `ref struct` restrictions: not an array element type; not a field of a class or non-ref struct; no boxing; not captured by lambdas/local functions; since C# 13 usable in `async`/iterator methods but not across `await`/`yield return`.
- C# 13: `allows ref struct` anti-constraint lets `Span<T>`/`ReadOnlySpan<T>` be generic arguments; `ref struct` may implement interfaces but cannot be converted to the interface (boxing); explicit interface members on a ref struct are reachable only through a type parameter with `allows ref struct`; a ref struct must implement all instance interface members even when defaults exist (source/binary-break risk when an external interface adds default members).
- C# 13 also: `params` collections (including `ReadOnlySpan<T>`), partial properties/indexers, overload resolution priority.
- `ref` fields in ref structs; `readonly ref`, `ref readonly`; `Unsafe.IsNullRef`.
- Generic math (`INumber<T>` etc., static abstract/virtual interface members, C# 11/.NET 7) is available; runtime support is required for `static abstract`/`static virtual` ("still require runtime support" per the C# 15 page). New in .NET 11: `Complex<T>`, `Decimal32/64/128`, `INumberBase<T>.TryParsePartial`, generic `Random.NextInteger<T>`.
- .NET 11 SIMD: lane construction/composition APIs (`CreateGeometricSequence`, `CreateAlternatingSequence`, `CreateHarmonicSequence`, `Zip`, `Unzip`, `Concat*`, `Reverse`) on `Vector64/128/256/512<T>` and `Vector<T>`; AVX-VNNI-512; hardware FP16 for `Half`; Arm SVE2 additions. Source: [.NET 11 runtime](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/runtime).
- JIT improvements relevant to span-heavy loops: bounds-check elimination for `i + cns < len` and index-from-end, empty-span guards, switch folding, constant-folded `SequenceEqual` (same page). These are JIT behaviours; NativeAOT uses the same codegen family but the page does not state AOT parity per item.
- Cross-platform caveat: .NET 11 raises minimum CPU baselines (see section 0), which also sets the default AOT target.
- Also new in C# 15 (relevant to modelling): `union` types, `closed` hierarchies (exhaustive switch). `System.Runtime.CompilerServices.UnionAttribute`/`IUnion` exist in the BCL.

## 7. Platform support relevant to V1 and later targets

Sources: [Native AOT overview](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/) (2026-12-03); [iOS-like platforms](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/ios-like-platforms) (2026-12-04); [.NET 11 runtime](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/runtime) (2026-12-10).

Native AOT supported targets (".NET 9+" column): Windows x64/Arm64/x86; Linux x64/Arm64/Arm; macOS x64/Arm64; iOS arm64, iOS simulator, tvOS, tvOS simulator, MacCatalyst; Android x64/Arm64/Arm marked "Experimental, no built-in Java interop". The Linux build must be produced on a same-or-older libc system than the target ("only going to work on same or newer Linux version"). Windows prerequisites: VS C++ workload; Linux: clang. Cross-architecture on Windows needs target C++ build tools.

iOS-like: supported since .NET 9. For non-OS-specific TFMs set `<PublishAot>true</PublishAot>` and `<PublishAotUsingRuntimePack>true</PublishAotUsingRuntimePack>`, publish with an iOS/tvOS/MacCatalyst RID. iOS does not allow JIT; .NET 11 adds cached interface dispatch for "platforms that lack JIT support, such as iOS" (up to 200x on interface-heavy code).

Browser WASM (important for the V1 constraint):
- **Official NativeAOT for WebAssembly is not shipped in .NET 11.** The tracking epic [dotnet/runtime#132798](https://github.com/dotnet/runtime/issues/132798) ("NativeAOT support for WASM") is open with milestone **12.0.0** (opened 2026-08-26; last activity seen 2026-11-17). Related merged work carries the `12.0-preview1` milestone ([PR #136270](https://github.com/dotnet/runtime/pull/136270), merged 2026-10-22). The epic's checklist includes unblocking the NativeAOT WASM CoreLib and runtime builds and validating the `[JSExport]` experience.
- Blazor/browser WebAssembly **stays on Mono in .NET 11**; "Blazor WebAssembly is not affected" by the MAUI move to CoreCLR ([.NET MAUI/CoreCLR devblog](https://devblogs.microsoft.com/dotnet/coreclr-progress-and-mono-timeline-dotnet-maui/), 2026-07-14).
- CoreCLR on WebAssembly: .NET 11 "now runs the libraries test suite end to end"; WebCIL V1 default; native re-link works; NativeAOT publish for WASM "no longer drops package satellites" (the .NET 11 runtime page lists the last item under WebAssembly improvements, although the epic indicates NativeAOT WASM is not yet shipped; the two statements are not reconciled in the sources read).
- The experimental `dotnet/runtimelab` branch `feature/NativeAOT-LLVM` is a separate, WebAssembly-only experiment ([runtimelab NativeAOT-LLVM branch](https://github.com/dotnet/runtimelab/tree/feature/NativeAOT-LLVM); page not fetched directly here: the claim that maintainers are "not investing work" into non-WASM targets comes only from a web search snippet and is unverified). A third-party report (unverified, [ParadiseSamples#10](https://github.com/ParadiseEngine/ParadiseSamples/issues/10), 2026-11-28) says the newest published `Microsoft.DotNet.ILCompiler.LLVM` is `10.0.0-rc.1.26357.1`, there is no `browser-wasm` ILCompiler package in the SDK 11 feeds, and recommends Mono AOT (`RunAOTCompilation`) until .NET 12.
- Consequence for the standing "NativeAOT and trim-safe" constraint on WASM: trim-safety (ILLink) applies in the browser today; NativeAOT as a compilation mode for browser-wasm is a .NET 12 target, not a .NET 11 capability. Reflection-free code remains compatible with either route.
- Float marshalling across the JS boundary is cheaper in .NET 11 (`float[]`, `Span<float>`, `ArraySegment<float>`).

## 8. Gaps and unverified items

1. Required target framework for source generator assemblies (the widely cited `netstandard2.0`): not stated on any primary page fetched.
2. Reflection that still functions in NativeAOT without rd.xml/annotations (page `reflection-in-aot-mode` not found at the URL tried).
3. First-party DI container's exact Native AOT behaviour for value-type open generics: not verified.
4. LINQ/EF query-generation source generators: not researched here.
5. NativeAOT WASM: .NET 11 runtime page wording versus epic status (see section 7); treat the epic (milestone 12.0.0) as the authoritative statement of shipping status, and the ParadiseSamples report as third-party.
6. Generator throughput numbers beyond the "99x" claim in Roslyn docs: no measurements found in primary sources.
7. `UnmanagedCallersOnly.AssociatedSourceType`: present in the .NET 11 API listing without description.
