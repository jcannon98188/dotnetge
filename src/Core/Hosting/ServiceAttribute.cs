using System;

namespace DotNetGE.Hosting;

/// <summary>
/// Marks a class as a Service a <c>[System]</c> method may take as a parameter (ADR 0003 amendment). A Service parameter declares its access in its
/// modifier: <c>in</c> is shared access (the Service may be used by other Systems at the same time, and the System promises to use it read-only or
/// thread-safely) and <c>ref</c> is exclusive access (no other System that takes the Service runs at the same time). A nullable Service parameter
/// (<c>in Foo?</c>) is optional: it is null when the Game has not registered that Service.
/// </summary>
[UnstableApi]
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Interface, AllowMultiple = false, Inherited = true)]
public sealed class ServiceAttribute : Attribute
{
}
