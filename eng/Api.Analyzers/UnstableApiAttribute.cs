using System;

namespace DotNetGE;

/// <summary>
/// Marks the Unstable tier of the public API (ADR 0030): every SPI, the Command Stream and browser message layouts, and the
/// lighting shader modules. Put it on a type, a member or (for a whole assembly) <c>[assembly: UnstableApi]</c>. An Unstable API may break in any
/// minor release; everything else that is public is Stable. The API analyzer (DNGE0301 to DNGE0303) reads this by name.
/// This file is compiled into every package assembly as an internal type, so no package depends on another for it.
/// </summary>
[AttributeUsage(AttributeTargets.All, Inherited = false)]
internal sealed class UnstableApiAttribute : Attribute
{
}
