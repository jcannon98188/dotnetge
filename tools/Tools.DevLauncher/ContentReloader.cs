using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Graphics.Assets;
using DotNetGE.Shaders.Compiler;

namespace DotNetGE.Tools.DevLauncher;

/// <summary>The content folder could not be baked the first time, so there is nothing to run against.</summary>
public sealed class ContentBuildException : Exception
{
    internal ContentBuildException(string message)
        : base(message)
    {
    }
}

/// <summary>How a bake of the content folder went (ADR 0004).</summary>
public sealed class ContentReloadResult
{
    internal ContentReloadResult(IReadOnlyList<AssetId> changed, IReadOnlyList<string> problems, bool applied)
    {
        Changed = changed;
        Problems = problems;
        Applied = applied;
    }

    /// <summary>The Assets and Asset Sets whose baked content is different now; the Asset Service was asked to reload them.</summary>
    public IReadOnlyList<AssetId> Changed { get; }

    /// <summary>
    /// What went wrong with a source and what the Game keeps using instead: a Shader that does not compile (every diagnostic, with file and line), a texture that cannot be baked. A source with
    /// a problem keeps the content it had before, so a problem never stops the other sources from reloading.
    /// </summary>
    public IReadOnlyList<string> Problems { get; }

    /// <summary>True when the new bake replaced the content the Game reads; false when the bake itself failed and the Game still has the previous one.</summary>
    public bool Applied { get; }
}

/// <summary>
/// Bakes a content folder for the dev launcher and bakes it again when a file in it changes (ADR 0004, ADR 0017). Files are Assets by extension: <c>.png</c> a texture, <c>.wgsl</c> a
/// Shader (compiled here, in process, by the Shader Compiler) and <c>.set</c> an Asset Set; the Asset Id is the path relative to the folder. After a change the new bake goes into the
/// <see cref="ReloadableContentArea"/> and the Asset Service is told which Assets differ, so every holder of an <see cref="AssetRef{T}"/> sees the new data at the next Frame.
/// A source that cannot be built (a Shader with errors, a texture that is not a readable PNG) is reported and keeps the content it last built, so the previous Shader stays active.
/// </summary>
public sealed class ContentReloader : IDisposable
{
    private const string BootSetName = "boot.set";

    private readonly string _directory;
    private readonly string _targetProfile;
    private readonly FileSystemWatcher _watcher;
    private readonly TimeSpan _settle;
    private readonly object _gate = new();
    private readonly Dictionary<string, byte[]> _built = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _sets = new(StringComparer.Ordinal);
    private DateTime _lastChange;
    private bool _pending;

    /// <summary>Bakes the folder once and starts watching it.</summary>
    /// <param name="directory">The content folder.</param>
    /// <param name="settle">How long the folder must stay quiet before a change is reported; a save of several files is one change.</param>
    /// <param name="targetProfile">The Target Profile the content is baked for.</param>
    /// <exception cref="ContentBuildException">The folder does not exist or cannot be baked.</exception>
    public ContentReloader(string directory, TimeSpan settle, string targetProfile = "win-x64")
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        _directory = Path.GetFullPath(directory);
        if (!Directory.Exists(_directory))
        {
            throw new ContentBuildException($"The content folder '{_directory}' does not exist.");
        }

        _settle = settle;
        _targetProfile = targetProfile;
        Area = new ReloadableContentArea();
        var first = Rebuild(null);
        if (!first.Applied || first.Problems.Count > 0)
        {
            throw new ContentBuildException("The content could not be built:" + Environment.NewLine + string.Join(Environment.NewLine, first.Problems));
        }

        _watcher = new FileSystemWatcher(_directory)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.CreationTime,
        };
        _watcher.Changed += OnChange;
        _watcher.Created += OnChange;
        _watcher.Deleted += OnChange;
        _watcher.Renamed += OnChange;
        _watcher.EnableRaisingEvents = true;
    }

    /// <summary>The Content Area to give the Game; it serves the latest successful bake.</summary>
    public ReloadableContentArea Area { get; }

    /// <summary>True once, when the folder changed and then stayed quiet for the settle time.</summary>
    public bool TakeChange()
    {
        lock (_gate)
        {
            if (_pending && DateTime.UtcNow - _lastChange >= _settle)
            {
                _pending = false;
                return true;
            }

            return false;
        }
    }

    /// <summary>
    /// Bakes the folder again, puts the result in the <see cref="Area"/> and asks <paramref name="assets"/> to reload what changed. Call it between two Frames, on the thread that runs them.
    /// </summary>
    public ContentReloadResult Reload(AssetService? assets)
    {
        return Rebuild(assets);
    }

    /// <summary>Stops watching.</summary>
    public void Dispose()
    {
        _watcher.EnableRaisingEvents = false;
        _watcher.Dispose();
    }

    private void OnChange(object sender, FileSystemEventArgs args)
    {
        lock (_gate)
        {
            _pending = true;
            _lastChange = DateTime.UtcNow;
        }
    }

    private ContentReloadResult Rebuild(AssetService? assets)
    {
        var problems = new List<string>();
        var files = ReadFolder(problems);
        if (files is null)
        {
            return new ContentReloadResult([], problems, applied: false);
        }

        var texts = files.Where(f => f.Key.EndsWith(".wgsl", StringComparison.Ordinal)).ToDictionary(f => f.Key, f => Encoding.UTF8.GetString(f.Value), StringComparer.Ordinal);
        var next = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var kinds = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (path, bytes) in files.OrderBy(f => f.Key, StringComparer.Ordinal))
        {
            if (path.EndsWith(".wgsl", StringComparison.Ordinal))
            {
                kinds[path] = ShaderAssetFormat.Kind;
                var baked = BuildShader(path, texts, problems);
                if (baked is not null)
                {
                    next[path] = baked;
                }
                else if (_built.TryGetValue(path, out var lastGood))
                {
                    next[path] = lastGood;
                }
            }
            else if (path.EndsWith(".png", StringComparison.Ordinal))
            {
                kinds[path] = "texture";
                var changed = !_built.TryGetValue(path, out var before) || !before.AsSpan().SequenceEqual(bytes);
                if (!changed)
                {
                    next[path] = bytes;
                }
                else if (TryBakeTexture(path, bytes, _targetProfile, out var failure))
                {
                    next[path] = bytes;
                }
                else
                {
                    problems.Add(failure);
                    if (_built.TryGetValue(path, out var lastGood))
                    {
                        next[path] = lastGood;
                    }
                }
            }
        }

        var sets = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (path, bytes) in files)
        {
            if (path.EndsWith(".set", StringComparison.Ordinal))
            {
                sets[path] = Encoding.UTF8.GetString(bytes);
            }
        }

        var request = new BakeRequest { TargetProfile = _targetProfile, EngineVersion = "dev", BootSet = sets.ContainsKey(BootSetName) ? BootSetName : null };
        request.Importers.Add(new TextureImporter());
        request.Importers.Add(new PassThroughImporter(ShaderAssetFormat.Kind));
        foreach (var (path, bytes) in next)
        {
            request.Sources.Add(new ContentSource(path, bytes, kinds[path]));
        }

        foreach (var (path, text) in sets)
        {
            request.Sets.Add(new AssetSetSource(path, text));
        }

        BakeResult bake;
        try
        {
            bake = ContentBaker.Bake(request);
        }
        catch (BakeException exception)
        {
            problems.Add("The content could not be baked, so the previous bake stays in use: " + exception.Message);
            return new ContentReloadResult([], problems, applied: false);
        }

        var changedIds = new List<AssetId>();
        foreach (var path in next.Keys.Concat(_built.Keys).Distinct(StringComparer.Ordinal).OrderBy(p => p, StringComparer.Ordinal))
        {
            var had = _built.TryGetValue(path, out var old);
            var has = next.TryGetValue(path, out var current);
            if (had != has || (had && !old!.AsSpan().SequenceEqual(current)))
            {
                changedIds.Add(AssetId.FromPath(path));
            }
        }

        foreach (var path in sets.Keys.Concat(_sets.Keys).Distinct(StringComparer.Ordinal).OrderBy(p => p, StringComparer.Ordinal))
        {
            if (!_sets.TryGetValue(path, out var old) || !sets.TryGetValue(path, out var current) || !string.Equals(old, current, StringComparison.Ordinal))
            {
                changedIds.Add(AssetId.FromPath(path));
            }
        }

        _built.Clear();
        foreach (var (path, bytes) in next)
        {
            _built[path] = bytes;
        }

        _sets.Clear();
        foreach (var (path, text) in sets)
        {
            _sets[path] = text;
        }

        Area.Replace(bake.Files);
        if (assets is not null && changedIds.Count > 0)
        {
            assets.Reload(changedIds);
        }

        return new ContentReloadResult(changedIds, problems, applied: true);
    }

    private Dictionary<string, byte[]>? ReadFolder(List<string> problems)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        try
        {
            foreach (var full in Directory.EnumerateFiles(_directory, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(_directory, full).Replace('\\', '/');
                if (relative.EndsWith(".wgsl", StringComparison.Ordinal) || relative.EndsWith(".png", StringComparison.Ordinal) || relative.EndsWith(".set", StringComparison.Ordinal))
                {
                    files[relative] = File.ReadAllBytes(full);
                }
            }
        }
        catch (IOException exception)
        {
            // A save in progress: the next change reports it again once the folder is quiet.
            problems.Add("The content folder could not be read, so the previous bake stays in use: " + exception.Message);
            return null;
        }

        return files;
    }

    private static byte[]? BuildShader(string path, IReadOnlyDictionary<string, string> sources, List<string> problems)
    {
        var options = new ShaderBuildOptions
        {
            Imports = name => sources.TryGetValue(name, out var text) ? text : sources.TryGetValue(name + ".wgsl", out var withExtension) ? withExtension : null,
        };
        ShaderBuildResult result;
        try
        {
            result = ShaderBuilder.Build(path, sources[path], options);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            problems.Add($"{path}: the Shader Compiler failed: {exception.Message}");
            return null;
        }

        if (!result.Succeeded)
        {
            foreach (var diagnostic in result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error))
            {
                var (file, line) = result.Locate(diagnostic.Span);
                problems.Add($"{(file == "<shader>" ? path : file)}({line}): {diagnostic.Code} {diagnostic.Message}");
            }

            return null;
        }

        var variants = new List<ShaderVariantModule>();
        foreach (var variant in result.Variants)
        {
            var spirv = variant.Spirv?.ToBytes();
            if (spirv is null)
            {
                problems.Add($"{path}: the Variant '{variant.Name}' produced no SPIR-V module.");
                return null;
            }

            variants.Add(new ShaderVariantModule(variant.Name, variant.Features, spirv));
        }

        return ShaderAssetFormat.Write(new ShaderAsset(variants));
    }

    private static bool TryBakeTexture(string path, byte[] bytes, string targetProfile, out string failure)
    {
        var trial = new BakeRequest { TargetProfile = targetProfile, EngineVersion = "dev" };
        trial.Importers.Add(new TextureImporter());
        trial.Sources.Add(new ContentSource(path, bytes, "texture"));
        try
        {
            ContentBaker.Bake(trial);
            failure = string.Empty;
            return true;
        }
        catch (BakeException exception)
        {
            failure = $"{path}: the texture could not be baked: {exception.Message}";
            return false;
        }
    }

    private sealed class PassThroughImporter : IAssetImporter
    {
        public PassThroughImporter(string kind)
        {
            Kind = kind;
        }

        public string Kind { get; }

        public int Version => 1;

        public byte[] Import(ImportContext context) => context.Source;
    }
}
