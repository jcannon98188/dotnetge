using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using DotNetGE.Ecs;
using DotNetGE.Systems;

namespace DotNetGE.Tools.DevLauncher;

/// <summary>The body of an authored converter, bound to its method in a module.</summary>
internal delegate void ConverterInvoker(in ComponentConversion conversion);

/// <summary>An authored converter found in a module: the Component it converts to, the old name it converts from (null for the same name), and the method to call.</summary>
internal sealed record ConverterBinding(string Component, string? From, string Method, ConverterInvoker Invoke);

/// <summary>The module could not be loaded or is not a Game Module.</summary>
public sealed class ModuleLoadException : Exception
{
    public ModuleLoadException(string message)
        : base(message)
    {
    }

    public ModuleLoadException(string message, Exception inner)
        : base(message, inner)
    {
    }
}

/// <summary>
/// One loaded build of a Game Module (ADR 0004): its Systems and Components, found through the registries the generators wrote into it (<c>GeneratedSystems.All</c>,
/// <c>GeneratedComponents.All</c>), and the converters its authors wrote. Disposing it unloads the build's load context.
/// </summary>
internal sealed class GameModule : IDisposable
{
    private ModuleLoadContext? _context;

    private GameModule(ModuleLoadContext context, Assembly assembly, IReadOnlyList<SystemDescriptor> systems, IReadOnlyList<ComponentDescriptor> components, IReadOnlyList<ConverterBinding> converters)
    {
        _context = context;
        Assembly = assembly;
        Systems = systems;
        Components = components;
        Converters = converters;
        Name = assembly.GetName().Name ?? "(unnamed)";
    }

    public string Name { get; }

    public Assembly Assembly { get; }

    public IReadOnlyList<SystemDescriptor> Systems { get; private set; }

    public IReadOnlyList<ComponentDescriptor> Components { get; private set; }

    public IReadOnlyList<ConverterBinding> Converters { get; private set; }

    /// <summary>A reference to the load context that does not keep it alive; once it reports dead, the build has been unloaded.</summary>
    public WeakReference ContextReference => new(_context ?? throw new ObjectDisposedException(nameof(GameModule)), trackResurrection: true);

    /// <summary>Loads the module at <paramref name="path"/> into a new collectible context.</summary>
    /// <exception cref="ModuleLoadException">The file is missing, is not a .NET assembly, or holds no generated registries.</exception>
    public static GameModule Load(string path)
    {
        if (!File.Exists(path))
        {
            throw new ModuleLoadException($"The Game Module {path} does not exist. Build it first.");
        }

        var context = new ModuleLoadContext(path);
        try
        {
            var assembly = context.LoadModule(path);
            var components = ReadRegistry<ComponentDescriptor>(assembly, "GeneratedComponents", out var hasComponents);
            var systems = ReadRegistry<SystemDescriptor>(assembly, "GeneratedSystems", out var hasSystems);
            if (!hasComponents && !hasSystems)
            {
                throw new ModuleLoadException($"{assembly.GetName().Name} has no generated registries (GeneratedComponents, GeneratedSystems). A Game Module references DotNetGE.Core.Generators so its Components and Systems are registered.");
            }

            return new GameModule(context, assembly, systems, components, FindConverters(assembly));
        }
        catch (ModuleLoadException)
        {
            context.Unload();
            throw;
        }
        catch (Exception exception) when (exception is BadImageFormatException or FileLoadException or FileNotFoundException or ReflectionTypeLoadException or TargetInvocationException)
        {
            context.Unload();
            throw new ModuleLoadException($"The Game Module {path} could not be loaded: {exception.Message}", exception);
        }
    }

    /// <summary>Drops every reference into the build and unloads its context. The memory goes when the garbage collector has seen that nothing else refers to the build.</summary>
    public void Dispose()
    {
        var context = _context;
        _context = null;
        Systems = [];
        Components = [];
        Converters = [];
        context?.Unload();
    }

    private static IReadOnlyList<T> ReadRegistry<T>(Assembly assembly, string typeName, out bool found)
    {
        found = false;
        foreach (var type in assembly.GetTypes())
        {
            if (type.Name != typeName || !type.IsAbstract || !type.IsSealed)
            {
                continue;
            }

            var property = type.GetProperty("All", BindingFlags.Public | BindingFlags.Static);
            if (property?.GetValue(null) is IReadOnlyList<T> all)
            {
                found = true;
                return all;
            }
        }

        return [];
    }

    private static List<ConverterBinding> FindConverters(Assembly assembly)
    {
        var found = new List<ConverterBinding>();
        const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (var type in assembly.GetTypes())
        {
            foreach (var method in type.GetMethods(Flags))
            {
                var attribute = method.GetCustomAttribute<ComponentConverterAttribute>();
                if (attribute is null)
                {
                    continue;
                }

                var where = $"{type.FullName}.{method.Name}";
                var parameters = method.GetParameters();
                if (method.ReturnType != typeof(void) || parameters.Length != 1 || !parameters[0].ParameterType.IsByRef || parameters[0].ParameterType.GetElementType() != typeof(ComponentConversion) || !parameters[0].IsIn)
                {
                    throw new ModuleLoadException($"The converter {where} must be a static void method taking one 'in ComponentConversion'.");
                }

                foreach (var other in found)
                {
                    if (other.Component == attribute.Component)
                    {
                        throw new ModuleLoadException($"{where} and {other.Method} both convert Component {attribute.Component}; a Component has one converter.");
                    }
                }

                found.Add(new ConverterBinding(attribute.Component, attribute.From, where, method.CreateDelegate<ConverterInvoker>()));
            }
        }

        return found;
    }
}
