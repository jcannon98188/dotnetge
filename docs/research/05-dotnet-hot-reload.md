# .NET hot reload mechanics and limits

Ticket: `engine-architecture/05`. Researched 2026-12-10 against .NET 11 (GA 2026-11-10; runtime tag `v11.0.0` and `main`). Facts and constraints only; no engine design decisions.

Citation convention: `[runtime]` = dotnet/runtime, `[sdk]` = dotnet/sdk, `[roslyn]` = dotnet/roslyn, `[learn]` = Microsoft Learn (first-party docs). Where a claim is read from source, the file path is given. "Not verified" marks anything I could not confirm from a primary source.

## 1. Summary of constraints relevant to a code-centric engine

1. Hot reload is a JIT-only, debug-build-only, dev-time feature on CoreCLR. It needs unoptimized assemblies and `DOTNET_MODIFIABLE_ASSEMBLIES=debug` (or an attached debugger). On NativeAOT `MetadataUpdater.IsSupported` is hard-coded `false`. This is consistent with the "dev-time HMR only" standing constraint.
2. Edits are method-body-level patches plus a limited set of structural additions. Renames, type-shape changes, base type/interface changes, abstract/virtual/override additions, and edits inside active statements are "rude edits". `dotnet watch` answers a rude edit by restarting the process, which discards all in-memory state.
3. Heap and static state is preserved across a supported edit (the process keeps running). Running frames keep executing their old IL; only new invocations use the new IL.
4. Collectible `AssemblyLoadContext` (ALC) reload is a separate, runtime-supported mechanism: unload and reload whole assemblies. It preserves nothing that lives inside the ALC. Unload is cooperative and is blocked by any outside reference. R2R code is ignored in collectible ALCs.
5. Combining the two (hot-reload deltas into a collectible ALC) has open, unfixed runtime bugs as of 2026-12-10 (section 6).
6. The Roslyn delta generator that `dotnet watch` and Visual Studio use is not a general public API. Its package restricts `InternalsVisibleTo` to two named assemblies (section 7).
7. Browser: .NET 11 browser-wasm defaults to Mono. Blazor WebAssembly hot reload works on that path through an SDK-supplied agent. CoreCLR-on-WASM is not the default in .NET 11 (targeted for .NET 12); debugger-free hot reload on it merged 2026-10-26 (section 9).

## 2. How hot reload works (CoreCLR, .NET 11)

### 2.1 The runtime API

`System.Reflection.Metadata.MetadataUpdater` (public, `System.Runtime.Loader`):

- `static void ApplyUpdate(Assembly assembly, ReadOnlySpan<byte> metadataDelta, ReadOnlySpan<byte> ilDelta, ReadOnlySpan<byte> pdbDelta)`
- `static bool IsSupported { get; }`, annotated `[FeatureSwitchDefinition("System.Reflection.Metadata.MetadataUpdater.IsSupported")]` (trim/feature-switch aware).
- `internal static string GetCapabilities()` (not public; `dotnet watch` reads it by reflection).

Source: [runtime] `src/coreclr/System.Private.CoreLib/src/System/Reflection/Metadata/MetadataUpdater.cs` at `v11.0.0` and `main`.

Documented contract (XML doc remarks in that file): "Currently executing methods will continue to use the existing IL. New executions of modified methods will use the new IL. Different runtimes may have different limitations on what kinds of changes are supported, and runtimes make no guarantees as to the state of the assembly and process if the delta includes unsupported changes." Documented exceptions: `ArgumentException` (not a runtime assembly), `ArgumentNullException`, `InvalidOperationException` (assembly not editable), `NotSupportedException` (update could not be applied).

Capabilities string returned by CoreCLR at `v11.0.0` (same on `main`):

`Baseline AddMethodToExistingType AddStaticFieldToExistingType AddInstanceFieldToExistingType NewTypeDefinition ChangeCustomAttributes UpdateParameters GenericUpdateMethod GenericAddMethodToExistingType GenericAddFieldToExistingType AddFieldRva`

Roslyn defines these flags in [roslyn] `src/Features/Core/Portable/EditAndContinue/EditAndContinueCapabilities.cs`. One flag, `AddExplicitInterfaceImplementation`, exists in Roslyn but is absent from CoreCLR's string, so edits needing it are rude edits on CoreCLR. Roslyn uses the capability string to decide, per edit, whether the runtime can take it.

### 2.2 Runtime enablement and preconditions

From [runtime] `src/coreclr/inc/clrconfigvalues.h`, `src/coreclr/vm/eeconfig.cpp`, `src/coreclr/vm/ceeload.cpp`, `src/coreclr/vm/assemblynative.cpp`:

- `DOTNET_MODIFIABLE_ASSEMBLIES` accepts `debug` ("Enables hot reload on debug built assemblies") or `none` ("explicitly disables it even when debugger is attached").
- `MetadataUpdater.IsSupported` = modifiable-assemblies is not `none` AND (a debugger is attached OR modifiable-assemblies is `debug`).
- A module is EnC-capable unless its assembly has the "allow JIT optimizations" debug bit set, or it is a system assembly, or it is reflection-emit. So: optimized assemblies, framework assemblies and `Reflection.Emit` assemblies cannot be hot reloaded. (I did not trace where the JIT-optimization bit is derived from; it is presumably the assembly's `DebuggableAttribute`.)
- EnC is enabled for a module when the debugger sets it, or when modifiable-assemblies is `debug` and JIT optimizations are disabled for that assembly.
- `ApplyUpdate` throws `NotSupportedException` if a debugger is attached (the debugger path is used instead, see 2.4), and `InvalidOperationException` if the module is not EnC-enabled or the runtime's apply fails.
- Visual Studio docs list trimming (`PublishTrimmed`) and ReadyToRun (`PublishReadyToRun`) in the Debug profile as unsupported for hot reload, and require the `Debug` configuration. [learn] "Write and debug code by using Hot Reload", updated 2026-10-08.

### 2.3 What `dotnet watch` does (the reference out-of-process host)

From [sdk] `src/Dotnet.Watch/` (sources read on `main`, 2026-12-10), and [learn] `dotnet watch` page (updated 2026-03-30):

1. `dotnet watch` watches `Compile`/`EmbeddedResource` items (plus project references), runs a design-time build, and drives Roslyn through `Microsoft.CodeAnalysis.ExternalAccess.HotReload` to compute deltas (`CompilationHandler`). Unsupported edits fall back to a full rebuild and restart (`src/Dotnet.Watch/AGENTS.md`).
2. It launches the app with `DOTNET_STARTUP_HOOKS` pointing at an agent assembly, `DOTNET_MODIFIABLE_ASSEMBLIES=debug`, and a transport endpoint (`DOTNET_WATCH_HOTRELOAD_NAMEDPIPE_NAME`, or `DOTNET_WATCH_HOTRELOAD_WEBSOCKET_ENDPOINT` plus `DOTNET_WATCH_HOTRELOAD_WEBSOCKET_KEY` for mobile) (`HotReloadAgent.Data/AgentEnvironmentVariables.cs`).
3. The in-process agent (`HotReloadAgent.Host/StartupHook.cs`, `HotReloadAgent/HotReloadAgent.cs`) is a startup hook. It finds `MetadataUpdater.ApplyUpdate` and `GetCapabilities` by reflection, reports capabilities to the host, and for each update calls `ApplyUpdate` on every loaded assembly whose module MVID matches. It also caches deltas and re-applies them to matching assemblies loaded later (`AssemblyLoad` event). It then invokes metadata update handlers (2.5).
4. Wire protocol: .NET Core apps use a binary named-pipe protocol; mobile uses the same binary protocol over WebSocket; Blazor WASM uses JSON over WebSocket (`AGENTS.md`; `documentation/specs/dotnet-watch-for-maui.md`).
5. Rude edits: `dotnet watch` prompts to restart (Yes/No/Always/Never); `--non-interactive` or `DOTNET_WATCH_RESTART_ON_RUDE_EDIT=1` restarts automatically; `--no-hot-reload` disables the feature ([learn] dotnet watch page). The agent also installs a handler on the compiler-emitted `System.Runtime.CompilerServices.HotReloadException`: when edited code executes a construct that needs restart ("runtime rude edit"), the app is parked and the host is notified to restart it (`StartupHook.cs`).
6. .NET 11 additions to `dotnet watch`: Aspire app host integration, crash recovery (relaunch on next relevant change), Windows desktop Ctrl+C handling, device selection for MAUI/mobile ([learn] "What's new in the SDK for .NET 11", updated 2026-12-01).

### 2.4 Debugger-driven path

Visual Studio and debuggers drive EnC through the debugger interface rather than `MetadataUpdater.ApplyUpdate`. The agent notes that "When the debugger is attached the delta is empty. The client only calls to trigger metadata update handlers" (`HotReloadAgent.cs`). Runtime and Roslyn are the same either way; [learn] states "the types of edits you can make with Hot Reload are determined by the runtime and compiler version, not by the method you used to start the application". Not needed for a custom host unless it wants frame remapping for active statements; I found no evidence that the non-debugger `ApplyUpdate` path remaps active frames (the docs say running frames keep old IL).

### 2.5 Metadata update handlers (in-process notification)

`[assembly: MetadataUpdateHandler(typeof(T))]` ([runtime] `src/libraries/System.Private.CoreLib/src/System/Reflection/Metadata/MetadataUpdateHandlerAttribute.cs`). `T` may declare static `ClearCache(Type[]? updatedTypes)` and/or `UpdateApplication(Type[]? updatedTypes)` (any visibility). After an update, all `ClearCache` methods run first, then all `UpdateApplication` methods; `updatedTypes` is the set of affected types, or `null` meaning "any type may have been updated". The attribute's constructor is annotated `DynamicallyAccessedMembers(PublicMethods | NonPublicMethods)` and handlers are discovered by reflection, so this is a dev-time, reflection-based hook (the SDK agent suppresses trim warnings with the justification "Hot reload is only expected to work when trimming is disabled").

## 3. Supported and unsupported edits

Authoritative lists: [roslyn] `docs/wiki/EnC-Supported-Edits.md` (last commit 2024-05-08; page title says ".NET 8") and [learn] "Supported Code Changes (C# and Visual Basic)" (updated 2026-10-08), which links to the Roslyn page as the current source. The Roslyn page may lag the compiler; the ground truth is `RudeEditKind.cs` and the capability flags in [roslyn] `src/Features/Core/Portable/EditAndContinue/`.

Supported (per the Roslyn page):
- Method body changes, including iterator and async methods; changing a regular method to iterator/async.
- Adding to an existing non-interface type: methods, fields, constructors, properties, events, indexers, field/property initializers, nested types; adding new top-level types (delegates, enums, interfaces, abstract/generic types, anonymous types).
- Lambdas: add if static, or capturing an already-captured `this`, or capturing variables from a single scope; modify without changing signature or the captured-variable set/scope. LINQ expressions follow lambda rules.
- Generic code edits (enabled in .NET 8 / VS 17.7); partial class edits; source-generated file edits.
- Delete (non-field) members; rename members (non-field) and parameters; change parameter types and return types (VS 17.3 to 17.4 era).
- Add/modify custom attributes; add using directives; namespace changes.

Unsupported ("rude") per the Roslyn and Learn pages:
- Modifying interfaces; adding abstract/virtual/override members; making an abstract method concrete by adding a body; changing a type parameter, base type, or delegate type; adding a destructor; deleting types.
- Changing enum members of an existing enum; adding to an existing interface.
- Modifying a catch block or try-catch-finally whose finally contains an active statement; any change to an active statement.
- Editing a member that references an embedded interop type; modifying a static member after it has already been accessed (Learn); changes to members containing `stackalloc` in unsafe code (Learn).
- Projects with wildcard assembly versions (`1.0.*`); nondeterministic assembly versions (Learn).
- From `RudeEditKind.cs` (enum names; messages in `FeaturesResources.resx` confirm several): adding or moving a member of a type with explicit/sequential layout or a COM interface; adding a method with an explicit interface specifier; changing type parameters/constraints; modifying a member with a static local variable; adding a constructor to a type whose initializers contain lambdas; changing lambda parameters/return types; `SourceFileTooBig`/`MemberBodyTooBig`.
- F#: not supported ([learn] hot-reload page).

Stability note: the set shifts with compiler/runtime versions. For instance the runtime test suite ([runtime] `src/libraries/System.Runtime.Loader/tests/ApplyUpdate/`) covers add static field, add instance field, add nested class, add lambdas, async method change, custom attribute add/update/delete, generic add field, field RVA, and reflection visibility of added/deleted members.

## 4. Runtime behaviours relevant to state

- Existing frames keep executing old IL; new calls get new IL ([runtime] XML doc above; same statement for WASM in dotnet/runtime#135496).
- Fields added to existing types: CoreCLR resolves EnC-added fields through a side table rather than a fixed object offset ("EnC added fields aren't just at some static offset in the object like normal fields are", [runtime] `src/coreclr/vm/encee.cpp`; `EnCSyncBlockInfo`). Existing heap instances therefore gain the new field. Whether initializers for added fields run on existing instances: not verified (I did not find an explicit statement; the Roslyn page does not say).
- Since .NET 11, EnC is implemented as a code version in the runtime's code versioning system (dotnet/runtime PR #130159, merged 2026-07-28: "Implement existing runtime and cDAC functionality with EnC as a code version... EnC remains incompatible with ReJIT"). Known .NET 11 regression: `ICorProfilerInfo::GetILFunctionBody` fails for hot-reload-edited methods (dotnet/runtime#136432, open).
- CoreCLR reflection caches are cleared by a runtime-internal handler (`RuntimeTypeMetadataUpdateHandler.cs` exists beside `MetadataUpdater.cs`); user code that caches reflection results should use `ClearCache` (section 2.5).
- What plausibly survives a supported edit: all heap objects, statics, threads, native handles and GPU resources (the process is not restarted). What does not survive: anything in a process restarted after a rude edit; state that depended on code that ran only once (static constructors, `Awake`-style initializers) is not re-run for new code unless the app re-triggers it via a handler. These last two are inferences from the documented semantics, not statements from a source.

## 5. Collectible AssemblyLoadContext reload (alternative mechanism)

Sources: [learn] "How to use and debug assembly unloadability in .NET" (updated 2026-03-30); [learn] "About AssemblyLoadContext" (updated 2026-03-30); [learn] "Collectible assemblies" (updated 2024-05-07); [runtime] `docs/design/features/unloadability.md`.

Mechanics:
- `new AssemblyLoadContext(name, isCollectible: true)`; load assemblies into it; call `Unload()`. Unload is cooperative: it completes only when no thread has frames from the contexts' assemblies on its stack and nothing outside the ALC holds strong references to its types, instances or assemblies (weak references are fine). Completion depends on GC; typical code loops `GC.Collect(); GC.WaitForPendingFinalizers();` on a `WeakReference` to the ALC.
- A fresh ALC loading a rebuilt DLL gives a new, independent copy of the types. `AssemblyLoadContext.Default` cannot be unloaded; the runtime assemblies and frameworks must be shared from Default.
- Things that block unload (Learn): references from stack slots/registers (including JIT-introduced), static variables outside the ALC, strong/pinned `GCHandle`s, threads running ALC code, non-collectible ALC types created inside, pending `RegisteredWaitHandle`s with callbacks in the ALC, and fields on the custom ALC subclass that reference ALC types (the runtime holds a strong handle to the ALC during unload).
- Restrictions: C++/CLI (IJW) assemblies are not supported; ReadyToRun code is ignored in collectible ALCs (assemblies load as plain IL); `FixedAddressValueType` statics are supported since .NET 9; forceful unload (thread abort) is an explicit non-goal ([runtime] unloadability.md). Interop, thread statics and delegate marshaling for collectible assemblies are enabled in .NET (Core); the legacy "no platform invoke / no marshaling" restrictions apply to .NET Framework only ([learn] collectible-assemblies).
- Type identity: two ALCs containing a same-named type produce different types unless they share the same `Assembly` instance; the documented pattern is to share contracts (e.g. interfaces) via an assembly loaded in Default and have the ALC's `Load` return `null` for it ([learn] "About AssemblyLoadContext"). Reaching statics across the boundary requires reflection or a shared contract.
- Consequence for state: everything allocated from types inside the ALC dies with it. State can only cross a reload as (a) objects whose types come from a shared (Default-context) assembly, (b) serialized data, or (c) native/unmanaged memory not owned by ALC types. This follows from the unload rules above; no source says it in one sentence.
- .NET 11 fix: "Generic virtual method dispatch no longer hangs after repeated AssemblyLoadContext unloads" ([learn] "What's new in .NET 11 runtime", updated 2026-12-10).
- NativeAOT: dynamic assembly loading is not available (no JIT); `MetadataUpdater.IsSupported` is a constant `false` and `ApplyUpdate` throws `PlatformNotSupportedException` ([runtime] `src/coreclr/nativeaot/System.Private.CoreLib/src/System/Reflection/Metadata/MetadataUpdater.cs`). I did not research whether `AssemblyLoadContext.LoadFromAssemblyPath` is supported on NativeAOT.

Comparison facts (not a recommendation):
- Hot reload granularity: method/member deltas inside a live process, bounded by rude edits. ALC reload granularity: whole assembly, no edit restrictions on the source (any recompile loads), but the host must rebuild all state held in the ALC.
- Hot reload needs Roslyn delta generation (section 7). ALC reload needs only a normal compile and file load.

## 6. Interaction: hot reload deltas in a collectible ALC (open bugs, 2026-12-10)

- dotnet/runtime#136199 (open, filed on .NET 10.0.10): a hot-reload delta that adds a static field (including via a new non-capturing lambda's cached delegate field) to a type loaded in a collectible ALC makes JIT'd code read/write the wrong address (AccessViolation or silent corruption). The same edit works in the default ALC and in a non-collectible custom ALC. Reporter's workaround: `isCollectible: !(MetadataUpdater.IsSupported || Debugger.IsAttached)`.
- dotnet/runtime#138256 (open, 2026-11-25): with `DOTNET_MODIFIABLE_ASSEMBLIES=debug`, calling into an assembly in a collectible ALC trips `CodeVersionManager::IsMethodSupported` on checked runtimes (release builds compile the assert out). Cause per the reporter: since #130159 EnC uses code versioning, which "doesn't properly handle the lifetime semantics of collectible code", yet collectible modules are still EnC-capable. Maintainers have not decided whether collectible modules stay EnC-capable.

## 7. Driving hot reload from a custom host

What exists:
- The runtime half is public and small: call `MetadataUpdater.ApplyUpdate(assembly, metadata, il, pdb)`; read capabilities via the non-public `GetCapabilities` (reflection); set `DOTNET_MODIFIABLE_ASSEMBLIES=debug`; run on CoreCLR with JIT.
- `dotnet watch` is the supported driver (CLI). Its core library `Microsoft.DotNet.HotReload.Watch` "also runs headless, for example from Aspire" ([sdk] `src/Dotnet.Watch/AGENTS.md`), and `HotReloadAgent`/`HotReloadClient` are shipped as source packages `Microsoft.DotNet.HotReload.Agent` and `Microsoft.DotNet.HotReload.Client` (`IsSourcePackage`, "Package containing sources of Hot Reload agent/client"; client is used in VS and VS Code in-proc). I did not check whether these are published to nuget.org or their API stability.
- The delta generator: Roslyn's `Microsoft.CodeAnalysis.ExternalAccess.HotReload` package ("A supporting package for dotnet-watch and HotReloadUtils") lists `InternalsVisibleTo` for only `Microsoft.DotNet.HotReload.Watch` and `Microsoft.DotNet.HotReload.Utils.Generator`, with a comment that only those assemblies may be added ([roslyn] `src/Features/ExternalAccess/HotReload/Microsoft.CodeAnalysis.ExternalAccess.HotReload.csproj`). Its `PublicAPI.Shipped.txt` and `PublicAPI.Unshipped.txt` came back empty from the API read, so the supported public surface looks empty (not verified beyond that). [sdk]/dotnet-watch consume it through its internal access.
- `dotnet/hotreload-utils` (repo pushed 2026-12-01) provides `Microsoft.DotNet.HotReload.Utils.Generator` ("a library for creating tools that generate hot reload deltas"), `hotreload-delta-gen` (script-driven `dotnet tool`, "mostly useful for experimentation"), and an MSBuild integration; the README calls these "Testing utilities".
- Therefore a custom host has three routes visible in primary sources: (1) run under `dotnet watch` and use `MetadataUpdateHandler`s to react; (2) reuse the SDK's Watch/Client/Agent sources; (3) generate deltas itself via the hotreload-utils generator library, with the stability caveats above. I did not verify (2) or (3) end to end.
- `dotnet watch` file change detection default includes `**/*.cs`, `*.csproj`, `**/*.resx`, `wwwroot/**`; `.json` and `.config` do not trigger restarts by default ([learn] dotnet watch page).

Transport reference: [sdk] `documentation/specs/dotnet-watch-for-maui.md` describes WebSocket transport (RSA-OAEP-SHA256 key exchange, `HotReloadWebSockets` project capability) for Android/iOS, since named pipes cannot cross device boundaries.

## 8. Source generators

- Roslyn's EnC session treats source-generated documents as first-class: it diffs generated document states between snapshots and reports changed/added/removed generated documents as edits ([roslyn] `src/Features/Core/Portable/EditAndContinue/EditSession.cs`, `GetSourceGeneratedDocumentStatesAsync`; `GetDocumentAsync(..., includeSourceGenerated: true)`).
- Assumption encoded there: "a source generator will not produce different outputs if the project state and content of all input documents are the same"; in non-diagnostic mode generated documents are not recomputed unless a non-generated input (documents, additional files, analyzer config, project-level properties) changed. A nondeterministic generator is logged as "The generator is faulty".
- Practical effect: editing a generator's inputs regenerates its output and the resulting generated-file delta is applied by the same mechanism. Editing the generator assembly itself (an analyzer reference) is not shown to be handled by this path; I found no source for it, so treat it as needing a rebuild/restart (not verified).
- Open correctness issues in Roslyn as of 2026-12-10: #86639 (open; changing `EmitCompilerGeneratedFiles`/`CompilerGeneratedFilesOutputPath` leaves stale generated-file paths and hot reload fails), #86062 (open; filtered generator runs can omit shared post-init sources and poison the compilation cache), #86045 (open; async lambda awaiting `dynamic` throws in the delta writer). Recently closed: #86336 (stale source-generator diagnostics, closed 2026-11-13), #84560/#84569 (deleting/re-editing a delta-added generated method, closed 2026-07-24).
- Generated code is subject to the same rude-edit rules as hand-written code (e.g. a generator that changes a type's base type or adds a virtual member produces a rude edit).
- Engine-relevant note: whatever a generator emits that changes types' shape, interface lists, or adds abstract/virtual members will force restarts; additive members, new types and body changes will not.

## 9. Browser WebAssembly status (.NET 11)

- Default runtime: Mono. dotnet/runtime#134337 ("Run WebAssembly applications using CoreCLR", open, updated 2026-10-14) states the goal "Run WebAssembly applications on CoreCLR in .NET 12" and still lists "Set CoreCLR as the default runtime for Debug, Release, and CI" unchecked. The .NET 11 runtime "What's new" lists CoreCLR-on-WASM improvements (WebCIL V1, native re-link, "runs the libraries test suite end to end") without declaring it the default ([learn] updated 2026-12-10).
- Blazor WebAssembly hot reload (Mono path): supported since .NET 6 per VS docs ([learn] hot-reload page: "Blazor WebAssembly: .NET 6" for F5 and Ctrl+F5). On .NET 10+ the SDK's WASM initializer loads the SDK Hot Reload agent assembly in the browser and applies managed deltas; .NET 8/9 used older runtime-embedded paths; the initializer sets `DOTNET_MODIFIABLE_ASSEMBLIES` and `__DOTNET_WATCH_BROWSER_TOOLS` in the runtime config ([sdk] `src/Dotnet.Watch/AGENTS.md`). The browser protocol is JSON over an authenticated WebSocket; the host never serves executable browser code. Updates arriving before WASM start are queued and replayed.
- The Mono runtime has its own hot reload component (`src/mono/mono/component/hot_reload.c`, plus a browser functional test at `src/tests/FunctionalTests/WebAssembly/Browser/HotReload`).
- CoreCLR-on-WASM hot reload: dotnet/runtime#135496 (merged 2026-10-26) "Enable debugger-free Hot Reload on CoreCLR browser WebAssembly". Browser uses the existing `dotnet watch` integration; WASI supports `MetadataUpdater.ApplyUpdate` but no watch transport. Updates affect subsequent calls; active frames keep their original code. Validation reported: Debug browser/WASI `clr+libs` passed (23 passed, two existing skips), real browser `dotnet watch` with two updates preserved state and page identity. Not repeated: Release/R2R, Windows/Linux execution, attached-profiler/debugger scenarios. Cost: always-present about +41.9 KB raw / +15.1 KB gzip native wasm on the older base, 8 to 16 bytes per `MethodDescCodeData`. The #134337 checklist still shows "Enable debugger-free Hot Reload in #135496" unchecked (list not updated after merge, as far as I can tell) and "Enable Hot Reload with an attached debugger" unchecked.
- WASM NativeAOT: NativeAOT has no `ApplyUpdate` (section 5). The .NET 11 docs mention NativeAOT publish for WASM, so a NativeAOT/trim-safe browser build has no hot reload by construction.
- Browser debug builds with trimming/R2R: the VS docs mark trimming and ReadyToRun in the Debug profile as unsupported for hot reload; the CoreCLR WASM PR notes "Use prebuilt framework R2R in browser CoreCLR Debug builds" (dotnet/runtime#136462, closed 2026-11-26) so interaction between prebuilt R2R framework and user-assembly EnC on that path exists; details not verified.

## 10. Other platforms (for the "must not preclude" check)

- Apple platforms: Apple disallows JIT; non-precompiled code runs in the CoreCLR interpreter in .NET 11 (InfoQ, a secondary source; I did not find the equivalent first-party page). The .NET 11 runtime notes separately say cached interface dispatch was added "on platforms that lack JIT support, such as iOS" ([learn] runtime what's new). `dotnet watch` has iOS/Android support using WebSocket transport, `MtouchLink=None` is required for iOS simulator projects, and a UIKit-synchronization-context deadlock was fixed in .NET 11 ([learn] SDK what's new). MAUI 11 incremental XAML hot reload is "still in preview" (same source).
- macOS desktop, mobile, console: whether the EnC runtime feature works for each CoreCLR/interpreter combination is not covered by a primary source I found. Consoles: no information; consoles typically require NativeAOT/AOT, where `ApplyUpdate` does not exist.

## 11. Things I could not verify

- Whether initializers of fields added by a delta run for existing instances.
- Where CoreCLR derives the "allow JIT optimizations" bit (assumed `DebuggableAttribute`).
- Whether `Microsoft.DotNet.HotReload.Agent`/`Client` source packages are published to nuget.org and stable; whether `hotreload-utils` is supported for production tooling.
- Whether editing a source generator's own assembly is handled by hot reload.
- NativeAOT `AssemblyLoadContext.LoadFromAssemblyPath` behavior.
- Current exact state of Roslyn's `EnC-Supported-Edits.md` versus the compiler (the page was last committed 2024-05-08).
- CoreCLR-WASM hot reload in Release/R2R.
- macOS/iOS/Android CoreCLR (non-Mono) hot reload specifics beyond the MAUI `dotnet watch` spec.

## Sources

- dotnet/runtime: `src/coreclr/System.Private.CoreLib/src/System/Reflection/Metadata/MetadataUpdater.cs`; `src/coreclr/nativeaot/System.Private.CoreLib/.../MetadataUpdater.cs`; `src/libraries/System.Private.CoreLib/.../MetadataUpdateHandlerAttribute.cs`; `src/coreclr/inc/clrconfigvalues.h`; `src/coreclr/vm/eeconfig.cpp`, `ceeload.cpp`, `assemblynative.cpp`, `encee.cpp`; `docs/design/features/unloadability.md`; issues/PRs #130159, #134337, #135496, #136199, #136432, #138256, #136462.
- dotnet/sdk: `src/Dotnet.Watch/AGENTS.md`; `HotReloadAgent/HotReloadAgent.cs`; `HotReloadAgent.Host/StartupHook.cs`; `HotReloadAgent.Data/AgentEnvironmentVariables.cs`; `HotReloadAgent/*.Package.csproj`; `HotReloadClient/*.Package.csproj`; `documentation/specs/dotnet-watch-for-maui.md`.
- dotnet/roslyn: `docs/wiki/EnC-Supported-Edits.md`; `src/Features/Core/Portable/EditAndContinue/EditAndContinueCapabilities.cs`, `RudeEditKind.cs`, `EditSession.cs`; `src/Features/ExternalAccess/HotReload/*.csproj`; issues #84560, #84569, #86045, #86062, #86336, #86639.
- dotnet/hotreload-utils README.
- Microsoft Learn: dotnet watch (updated 2026-03-30); Hot Reload in Visual Studio (2026-10-08); Supported code changes (2026-10-08); What's new in the SDK for .NET 11 (2026-12-01); What's new in the .NET 11 runtime (2026-12-10); Assembly unloadability (2026-03-30); About AssemblyLoadContext (2026-03-30); Collectible assemblies (2024-05-07).
- InfoQ, ".NET MAUI 11 CoreCLR hot reload", 2026-11 (secondary; used only for the MAUI preview note).
