using System;
using DotNetGE.Ecs;

namespace DotNetGE.Systems;

/// <summary>
/// Marks a static method as a System that runs in <see cref="Phase"/> (ADR 0003). The source generator in <c>DotNetGE.Core.Generators</c>
/// derives the System's declared access from its parameters and registers it in the assembly's <c>GeneratedSystems.All</c>:
/// <list type="bullet">
/// <item><c>ref T</c> is write access to Component <c>T</c> and <c>in T</c> is read access; the method runs once per matching Entity.</item>
/// <item><see cref="Entity"/> is the Entity being visited; <see cref="CommandBuffer"/> records structural changes the scheduler applies at a sync point.</item>
/// <item><see cref="World"/> alone makes the System an Exclusive System that gets the whole World and runs alone.</item>
/// <item><see cref="WithAttribute{T}"/> and <see cref="WithoutAttribute{T}"/> narrow the Query without touching the Component's data.</item>
/// </list>
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class SystemAttribute : Attribute
{
    /// <summary>Marks a System that runs in <paramref name="phase"/>.</summary>
    public SystemAttribute(Phase phase)
    {
        Phase = phase;
    }

    /// <summary>The Phase the System runs in.</summary>
    public Phase Phase { get; }
}

/// <summary>
/// Orders this System before another. <c>target</c> names a System by its full name (<c>Namespace.Type.Method</c>) or by any trailing part of it
/// that identifies it (<c>Type.Method</c>), or a System Set by name; the constraint applies to every match in the same Phase.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
public sealed class BeforeAttribute : Attribute
{
    /// <summary>Orders this System before <paramref name="target"/>.</summary>
    public BeforeAttribute(string target)
    {
        Target = target;
    }

    /// <summary>The System or System Set that must run after this System.</summary>
    public string Target { get; }
}

/// <summary>Orders this System after another; see <see cref="BeforeAttribute"/> for how <c>target</c> is resolved.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
public sealed class AfterAttribute : Attribute
{
    /// <summary>Orders this System after <paramref name="target"/>.</summary>
    public AfterAttribute(string target)
    {
        Target = target;
    }

    /// <summary>The System or System Set that must run before this System.</summary>
    public string Target { get; }
}

/// <summary>Makes this System a member of the System Set <c>name</c>, which ordering constraints can name as one.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
public sealed class InSetAttribute : Attribute
{
    /// <summary>Adds the System to the Set called <paramref name="name"/>.</summary>
    public InSetAttribute(string name)
    {
        Name = name;
    }

    /// <summary>The Set's name.</summary>
    public string Name { get; }
}

/// <summary>Narrows a System's Query to Entities that have <typeparamref name="T"/>. It adds no data access: use a <c>ref</c> or <c>in</c> parameter to read or write the value.</summary>
/// <typeparam name="T">A Component or Tag.</typeparam>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
public sealed class WithAttribute<T> : Attribute
    where T : unmanaged, IComponent
{
}

/// <summary>
/// Narrows a System's Query to chunks whose <typeparamref name="T"/> column was written since this System last ran (ADR 0013). It is a
/// chunk-granular, conservative hint: it can report a chunk that did not really change, never miss one, and a System that itself writes
/// <typeparamref name="T"/> always sees its own chunks as changed. It also requires the Component, like <see cref="WithAttribute{T}"/>, and adds no
/// data access: use a <c>ref</c> or <c>in</c> parameter to read or write the value. The Component must have data, not be a Tag.
/// </summary>
/// <typeparam name="T">A Component.</typeparam>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
public sealed class ChangedAttribute<T> : Attribute
    where T : unmanaged, IComponent
{
}

/// <summary>Narrows a System's Query to Entities that do not have <typeparamref name="T"/>.</summary>
/// <typeparam name="T">A Component or Tag.</typeparam>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
public sealed class WithoutAttribute<T> : Attribute
    where T : unmanaged, IComponent
{
}
