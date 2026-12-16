using System;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;

namespace DotNetGE.Tools.DevLauncher;

/// <summary>
/// The collectible load context one build of a Game Module lives in (ADR 0004): the module's assembly and anything private to it are loaded here, and everything the
/// launcher itself also uses (the engine assemblies, the framework) comes from the default context, so the module and the launcher share every engine type. Dropping the context
/// after a Reload unloads the old build once nothing refers to it any more.
/// </summary>
internal sealed class ModuleLoadContext : AssemblyLoadContext
{
    private readonly string _directory;

    public ModuleLoadContext(string modulePath)
        : base("DotNetGE.GameModule:" + Path.GetFileNameWithoutExtension(modulePath), isCollectible: true)
    {
        _directory = Path.GetDirectoryName(Path.GetFullPath(modulePath)) ?? ".";
    }

    /// <summary>
    /// Loads the module from a copy of its bytes in memory, so the file on disk is never locked and a rebuild can replace it while this build runs. The symbols beside it,
    /// when there are any, are loaded too so a debugger attached to the launcher can step into the module.
    /// </summary>
    public Assembly LoadModule(string modulePath)
    {
        using var assembly = new MemoryStream(File.ReadAllBytes(modulePath), writable: false);
        var symbols = Path.ChangeExtension(modulePath, ".pdb");
        if (File.Exists(symbols))
        {
            using var pdb = new MemoryStream(File.ReadAllBytes(symbols), writable: false);
            return LoadFromStream(assembly, pdb);
        }

        return LoadFromStream(assembly);
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        try
        {
            return Default.LoadFromAssemblyName(assemblyName);
        }
        catch (FileNotFoundException)
        {
            // Not something the launcher has: a library private to the module, built next to it.
        }

        var candidate = Path.Combine(_directory, assemblyName.Name + ".dll");
        if (File.Exists(candidate))
        {
            using var stream = new MemoryStream(File.ReadAllBytes(candidate), writable: false);
            return LoadFromStream(stream);
        }

        return null;
    }
}
