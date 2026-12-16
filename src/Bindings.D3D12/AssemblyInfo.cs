using System.Runtime.CompilerServices;
using DotNetGE;

// The bindings follow the Direct3D 12 interfaces of Windows 10 and later and change with them, so they are the Unstable tier (ADR 0030).
[assembly: UnstableApi]

// Every struct is blittable and every call is a function pointer: runtime marshalling is off, so nothing is generated at run time (ADR 0007).
[assembly: DisableRuntimeMarshalling]
