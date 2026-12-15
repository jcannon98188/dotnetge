using System.Runtime.CompilerServices;
using DotNetGE;

// The bindings follow one pinned Vulkan registry version and change with it, so they are the Unstable tier (ADR 0030).
[assembly: UnstableApi]

// Every struct is blittable and every call is a function pointer: runtime marshalling is off, so nothing is generated at run time (ADR 0007).
[assembly: DisableRuntimeMarshalling]
