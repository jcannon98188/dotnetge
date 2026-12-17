using DotNetGE.Hosting;
using System;
using System.Collections.Generic;

namespace DotNetGE.Assets;

/// <summary>
/// The request-based, non-blocking Asset loader over a <see cref="IContentArea"/> (ADR 0017, ADR 0023). A game asks for Assets and Asset Sets with
/// <see cref="Load{T}(AssetRef{T})"/> and lets go with <see cref="Unload{T}(AssetRef{T})"/>; every request counts, and an Asset stays loaded exactly as long as
/// something holds it: a direct request, a Set that lists it, or a loaded Asset that depends on it. Nothing is ever evicted on its own, not even
/// under a Memory Warning: unloading is the game's decision.
/// <para>
/// Requests are queued, and everything they cause happens in <see cref="Pump"/>, which the Game calls once at the start of every Frame before the
/// first Fixed Update. So a Frame sees one consistent set of states and <see cref="Events"/>, whatever the Systems do while it runs. A pump reads, decodes and
/// uploads at most what its <see cref="AssetBudget"/> allows and never blocks on the Content Area.
/// </para>
/// The service belongs to the Game thread.
/// </summary>
[UnstableApi]
[Service]
public sealed partial class AssetService
{
    /// <summary>The name of the manifest in the Content Area.</summary>
    public const string ManifestName = ContentPackFormat.DefaultManifestName;

    private readonly IContentArea _area;
    private readonly AssetBudget _budget;
    private readonly ulong? _expectedBuildId;
    private readonly Dictionary<string, IAssetLoader> _loaders = new(StringComparer.Ordinal);
    private readonly Dictionary<ulong, Node> _nodes = [];
    private readonly Dictionary<ulong, IndexEntry> _index = [];
    private readonly Dictionary<ulong, SetInfo> _sets = [];
    private readonly Dictionary<ulong, int> _requests = [];
    private readonly Dictionary<ulong, int> _setRequests = [];
    private readonly Dictionary<ulong, int> _setApplied = [];
    private readonly List<Op> _ops = [];
    private readonly List<Node> _active = [];
    private readonly List<AssetEvent> _events = [];
    private readonly AssetDecodeContext _decodeContext;

    private MountStage _mountStage;
    private IContentRead? _manifestRead;
    private ContentPackFormat.Manifest? _manifest;
    private List<IContentRead> _headReads = [];
    private AssetStatus _mountStatus = new(AssetState.NotLoaded, AssetFailure.None, string.Empty);
    private int _loadingCount;
    private long _pumpDecodedBytes;
    private int _pumpDecodedCount;
    private int _pumpUploads;

    /// <summary>Creates a service over <paramref name="area"/>. Call <see cref="Mount"/> to start reading its manifest.</summary>
    /// <param name="area">Where the Content Packs live.</param>
    /// <param name="budget">What one pump may do; null means the defaults.</param>
    /// <param name="expectedBuildId">The build id the game was built for; packs of another build are refused. Null accepts whatever build the manifest names.</param>
    public AssetService(IContentArea area, AssetBudget? budget = null, ulong? expectedBuildId = null)
    {
        ArgumentNullException.ThrowIfNull(area);
        _area = area;
        _budget = budget ?? new AssetBudget();
        _expectedBuildId = expectedBuildId;
        _decodeContext = new AssetDecodeContext(this);
    }

    private enum MountStage
    {
        NotStarted,
        Manifest,
        Heads,
        Done,
        Failed,
    }

    private enum Stage
    {
        Resolve,
        NeedRead,
        Reading,
        HaveBytes,
        Decoded,
        Done,
    }

    /// <summary>The Assets published by the latest <see cref="Pump"/>, in the order they changed.</summary>
    public IReadOnlyList<AssetEvent> Events => _events;

    /// <summary>The number of Assets that are Loading.</summary>
    public int LoadingCount => _loadingCount;

    /// <summary>True when the mount is not in progress: it has finished, failed, or was never started.</summary>
    public bool IsMountSettled => _mountStage is MountStage.NotStarted or MountStage.Done or MountStage.Failed;

    /// <summary>The state of the mount: Loading while the manifest and pack indexes are read, Ready once Assets can be found, Failed with the reason otherwise.</summary>
    public AssetStatus MountStatus => _mountStatus;

    /// <summary>How many Memory Warnings the platform has reported.</summary>
    public int MemoryWarningCount { get; private set; }

    /// <summary>Registers the runtime loader of an Asset kind.</summary>
    /// <exception cref="ArgumentException">A loader for that kind is already registered.</exception>
    public void RegisterLoader<T>(AssetLoader<T> loader)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(loader);
        if (!_loaders.TryAdd(loader.Kind, loader))
        {
            throw new ArgumentException($"A loader for the Asset kind '{loader.Kind}' is already registered.", nameof(loader));
        }
    }

    /// <summary>Replaces the loader of an Asset kind (a Reload gives the Scene loader the new Game Module's Components, ADR 0004). Assets already loaded stay as they are.</summary>
    internal void ReplaceLoader<T>(AssetLoader<T> loader)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(loader);
        _loaders[loader.Kind] = loader;
    }

    /// <summary>Starts reading the manifest of the Content Area. Asset requests made before it is read wait for it.</summary>
    /// <exception cref="InvalidOperationException">The service is already mounted.</exception>
    public void Mount()
    {
        if (_mountStage != MountStage.NotStarted)
        {
            throw new InvalidOperationException("The Asset Service is already mounted.");
        }

        _mountStage = MountStage.Manifest;
        _mountStatus = new AssetStatus(AssetState.Loading, AssetFailure.None, string.Empty);
        try
        {
            _manifestRead = _area.Read(ManifestName, 0, -1);
        }
        catch (Exception exception)
        {
            FailMount(AssetFailure.MountFailed, $"The Content Area could not start reading '{ManifestName}': {exception.Message}");
        }
    }

    /// <summary>Asks for an Asset. The request counts: every Load needs one Unload. Nothing changes until the next <see cref="Pump"/>.</summary>
    public void Load<T>(AssetRef<T> reference)
        where T : class
    {
        ThrowIfNull(reference);
        Request(_requests, _ops, reference.Id.Value, false, +1);
    }

    /// <summary>Lets go of one request for an Asset. The Asset is released when nothing else holds it.</summary>
    /// <exception cref="InvalidOperationException">The Asset has no outstanding request.</exception>
    public void Unload<T>(AssetRef<T> reference)
        where T : class
    {
        ThrowIfNull(reference);
        if (GetReferenceCount(reference.Id) == 0)
        {
            throw new InvalidOperationException($"Asset {reference.Id} was unloaded more often than it was loaded.");
        }

        Request(_requests, _ops, reference.Id.Value, false, -1);
    }

    /// <summary>Asks for every Asset of an Asset Set. The request counts like an Asset's.</summary>
    public void Load(AssetSetRef set)
    {
        Request(_setRequests, _ops, set.Id.Value, true, +1);
    }

    /// <summary>Lets go of one request for an Asset Set.</summary>
    /// <exception cref="InvalidOperationException">The Set has no outstanding request.</exception>
    public void Unload(AssetSetRef set)
    {
        if (GetReferenceCount(set) == 0)
        {
            throw new InvalidOperationException($"Asset Set {set.Id} was unloaded more often than it was loaded.");
        }

        Request(_setRequests, _ops, set.Id.Value, true, -1);
    }

    /// <summary>The number of outstanding direct requests for an Asset, counted at once and not at the next pump.</summary>
    public int GetReferenceCount(AssetId id) => _requests.TryGetValue(id.Value, out var count) ? count : 0;

    /// <summary>The number of outstanding requests for an Asset Set.</summary>
    public int GetReferenceCount(AssetSetRef set) => _setRequests.TryGetValue(set.Id.Value, out var count) ? count : 0;

    /// <summary>The published state of an Asset.</summary>
    public AssetStatus GetStatus(AssetId id) =>
        _nodes.TryGetValue(id.Value, out var node) ? new AssetStatus(node.State, node.Failure, node.Message) : new AssetStatus(AssetState.NotLoaded, AssetFailure.None, string.Empty);

    /// <summary>The published state of an Asset.</summary>
    public AssetStatus GetStatus<T>(AssetRef<T> reference)
        where T : class => GetStatus(reference.Id);

    /// <summary>
    /// The published state of an Asset Set: Ready when every Asset it holds is, Failed when one failed or the manifest declares no such Set, Loading
    /// otherwise, and NotLoaded when no request for it has been published.
    /// </summary>
    public AssetStatus GetSetStatus(AssetSetRef set)
    {
        if (!_setApplied.TryGetValue(set.Id.Value, out var applied) || applied == 0)
        {
            return new AssetStatus(AssetState.NotLoaded, AssetFailure.None, string.Empty);
        }

        if (_mountStage == MountStage.Failed)
        {
            return _mountStatus;
        }

        if (_mountStage != MountStage.Done)
        {
            return new AssetStatus(AssetState.Loading, AssetFailure.None, string.Empty);
        }

        if (!_sets.TryGetValue(set.Id.Value, out var info))
        {
            return new AssetStatus(AssetState.Failed, AssetFailure.Missing, $"The manifest declares no Asset Set {set.Id}.");
        }

        var allReady = true;
        foreach (var member in info.Members)
        {
            var status = GetStatus(new AssetId(member));
            if (status.State == AssetState.Failed)
            {
                return status;
            }

            allReady &= status.State == AssetState.Ready;
        }

        return new AssetStatus(allReady ? AssetState.Ready : AssetState.Loading, AssetFailure.None, string.Empty);
    }

    /// <summary>The loaded Asset, when it is Ready and a <typeparamref name="T"/>.</summary>
    public bool TryGet<T>(AssetRef<T> reference, out T? asset)
        where T : class
    {
        if (_nodes.TryGetValue(reference.Id.Value, out var node) && node.State == AssetState.Ready && node.Instance is T typed)
        {
            asset = typed;
            return true;
        }

        asset = null;
        return false;
    }

    /// <summary>
    /// Records that the platform reported a Memory Warning. The service evicts nothing in response: which Assets to give up is the game's choice, made
    /// by unloading them (ADR 0017).
    /// </summary>
    public void NotifyMemoryWarning() => MemoryWarningCount++;

    /// <summary>
    /// Does one step of loading: applies the requests made since the last pump, advances the mount, collects finished reads, decodes and uploads within
    /// the <see cref="AssetBudget"/> and starts the reads that are now needed. It publishes what changed in <see cref="Events"/>. The Game calls it once at
    /// the start of every Frame.
    /// </summary>
    public void Pump()
    {
        _events.Clear();
        _pumpDecodedBytes = 0;
        _pumpDecodedCount = 0;
        _pumpUploads = 0;
        ApplyRequests();
        PumpMount();
        PollReads();
        DecodeAndUpload();
        PumpReload();
        IssueReads();
        _active.RemoveAll(static node =>
        {
            if (node.State == AssetState.Loading)
            {
                return false;
            }

            node.Queued = false;
            return true;
        });
    }

    internal TDependency GetDependencyInstance<TDependency>(AssetId requester, IReadOnlyList<AssetId> declared, AssetId dependency)
        where TDependency : class
    {
        var found = false;
        foreach (var id in declared)
        {
            found |= id == dependency;
        }

        if (!found)
        {
            throw new InvalidOperationException($"Asset {dependency} is not a dependency of Asset {requester}.");
        }

        if (_job is not null && _job.TryGetReloaded(dependency.Value, out var reloaded) && reloaded is TDependency replacement)
        {
            return replacement;
        }

        if (_nodes.TryGetValue(dependency.Value, out var node) && node.State == AssetState.Ready && node.Instance is TDependency instance)
        {
            return instance;
        }

        throw new InvalidOperationException($"Dependency {dependency} of Asset {requester} is not loaded, or is not the type that was asked for.");
    }

    private static void ThrowIfNull<T>(AssetRef<T> reference)
        where T : class
    {
        if (reference.IsNull)
        {
            throw new ArgumentException("The Asset Reference is null.", nameof(reference));
        }
    }

    private static void Request(Dictionary<ulong, int> counts, List<Op> ops, ulong id, bool isSet, int delta)
    {
        counts[id] = (counts.TryGetValue(id, out var count) ? count : 0) + delta;
        ops.Add(new Op(isSet, id, delta));
    }

    private void ApplyRequests()
    {
        if (_ops.Count == 0)
        {
            return;
        }

        // Everything requested this frame is retained before anything is released, so a Frame that unloads and loads the same Asset does not throw its work away.
        var ops = _ops.ToArray();
        _ops.Clear();
        foreach (var op in ops)
        {
            if (op.Delta > 0)
            {
                Apply(op);
            }
        }

        foreach (var op in ops)
        {
            if (op.Delta < 0)
            {
                Apply(op);
            }
        }
    }

    private void Apply(Op op)
    {
        if (!op.IsSet)
        {
            Adjust(GetNode(op.Id), op.Delta);
            return;
        }

        _setApplied[op.Id] = (_setApplied.TryGetValue(op.Id, out var applied) ? applied : 0) + op.Delta;
        if (_mountStage == MountStage.Done && _sets.TryGetValue(op.Id, out var info))
        {
            foreach (var member in info.Members)
            {
                Adjust(GetNode(member), op.Delta);
            }
        }
    }

    private Node GetNode(ulong id)
    {
        if (!_nodes.TryGetValue(id, out var node))
        {
            node = new Node(id);
            _nodes.Add(id, node);
        }

        return node;
    }

    private void Adjust(Node node, int delta)
    {
        var before = node.Holds;
        node.Holds += delta;
        if (node.Holds < 0)
        {
            throw new InvalidOperationException($"Asset {new AssetId(node.Id)} was released more often than it was held; this is a bug in the Asset Service.");
        }

        if (before == 0 && node.Holds > 0)
        {
            Activate(node);
        }
        else if (before > 0 && node.Holds == 0)
        {
            Deactivate(node);
        }
    }

    private void Activate(Node node)
    {
        node.Stage = Stage.Resolve;
        SetState(node, AssetState.Loading, AssetFailure.None, string.Empty);
        if (!node.Queued)
        {
            node.Queued = true;
            _active.Add(node);
        }

        if (_mountStage == MountStage.Failed)
        {
            Fail(node, _mountStatus.Failure, _mountStatus.Message);
        }
        else if (_mountStage == MountStage.Done)
        {
            Resolve(node);
        }
    }

    private void Deactivate(Node node)
    {
        Discard(node);
        ReleaseDependencies(node);
        node.Entry = null;
        node.Loader = null;
        node.Dependencies = Array.Empty<AssetId>();
        SetState(node, AssetState.NotLoaded, AssetFailure.None, string.Empty);
    }

    private void Resolve(Node node)
    {
        var id = new AssetId(node.Id);
        if (!_index.TryGetValue(node.Id, out var entry))
        {
            if (_indexStale)
            {
                // The index is about to be replaced; the Asset may be one the new content adds.
                return;
            }

            Fail(node, AssetFailure.Missing, $"Asset {id} is not in any mounted Content Pack.");
            return;
        }

        if (!_loaders.TryGetValue(entry.Kind, out var loader))
        {
            Fail(node, AssetFailure.NoLoader, $"No loader is registered for the Asset kind '{entry.Kind}' (Asset {id}).");
            return;
        }

        if (entry.Codec != ContentPackFormat.CodecNone)
        {
            Fail(node, AssetFailure.DecodeFailed, $"Asset {id} is stored with compression codec {entry.Codec}, which this build cannot read.");
            return;
        }

        node.Entry = entry;
        node.Loader = loader;
        var dependencies = new AssetId[entry.Dependencies.Length];
        for (var i = 0; i < dependencies.Length; i++)
        {
            dependencies[i] = new AssetId(entry.Dependencies[i]);
        }

        node.Dependencies = dependencies;
        node.DependenciesHeld = true;
        node.Stage = Stage.NeedRead;
        foreach (var dependency in dependencies)
        {
            Adjust(GetNode(dependency.Value), +1);
        }
    }

    private void ReleaseDependencies(Node node)
    {
        if (!node.DependenciesHeld)
        {
            return;
        }

        node.DependenciesHeld = false;
        foreach (var dependency in node.Dependencies)
        {
            Adjust(GetNode(dependency.Value), -1);
        }
    }

    /// <summary>Drops the read, bytes, decoded and loaded instance of a node, releasing the instance through its loader.</summary>
    private void Discard(Node node)
    {
        node.Read = null;
        node.Bytes = null;
        var decoded = node.Decoded;
        var instance = node.Instance;
        node.Decoded = null;
        node.Instance = null;
        if (node.Loader is not null)
        {
            if (decoded is not null)
            {
                node.Loader.Release(decoded);
            }

            if (instance is not null)
            {
                node.Loader.Release(instance);
            }
        }
    }

    private void Fail(Node node, AssetFailure failure, string message)
    {
        if (node.State == AssetState.Failed)
        {
            return;
        }

        Discard(node);
        ReleaseDependencies(node);
        SetState(node, AssetState.Failed, failure, message);
    }

    private void SetState(Node node, AssetState state, AssetFailure failure, string message)
    {
        if (node.State == state && node.Failure == failure)
        {
            return;
        }

        if (node.State == AssetState.Loading)
        {
            _loadingCount--;
        }

        if (state == AssetState.Loading)
        {
            _loadingCount++;
        }

        node.State = state;
        node.Failure = failure;
        node.Message = message;
        _events.Add(new AssetEvent(new AssetId(node.Id), state, failure));
    }

    private void FailMount(AssetFailure failure, string message)
    {
        _mountStage = MountStage.Failed;
        _mountStatus = new AssetStatus(AssetState.Failed, failure, message);
        _manifestRead = null;
        _headReads = [];
        var count = _active.Count;
        for (var i = 0; i < count; i++)
        {
            if (_active[i].State == AssetState.Loading)
            {
                Fail(_active[i], failure, message);
            }
        }
    }

    private void PumpMount()
    {
        switch (_mountStage)
        {
            case MountStage.Manifest:
                PumpManifest();
                break;
            case MountStage.Heads:
                PumpHeads();
                break;
        }
    }

    private void PumpManifest()
    {
        var read = _manifestRead!;
        switch (read.Poll())
        {
            case ContentReadStatus.Pending:
                return;
            case ContentReadStatus.Failed:
                FailMount(AssetFailure.MountFailed, $"The manifest '{ManifestName}' could not be read: {read.Error}");
                return;
        }

        ContentPackFormat.Manifest manifest;
        try
        {
            manifest = ContentPackFormat.ParseManifest(read.Data);
        }
        catch (ContentPackFormat.FormatException exception)
        {
            FailMount(AssetFailure.MountFailed, $"The manifest '{ManifestName}' cannot be read: {exception.Message}.");
            return;
        }

        if (_expectedBuildId is { } expected && manifest.BuildId != expected)
        {
            FailMount(AssetFailure.BuildMismatch, $"The Content Area holds build 0x{manifest.BuildId:x16} and this game was built for 0x{expected:x16}.");
            return;
        }

        _manifest = manifest;
        _manifestRead = null;
        _headReads = new List<IContentRead>(manifest.Packs.Count);
        foreach (var pack in manifest.Packs)
        {
            _headReads.Add(_area.Read(pack.Name, 0, pack.HeadAndIndexLength));
        }

        _mountStage = MountStage.Heads;
    }

    /// <summary>Reads the pack indexes of a manifest, whose head reads have all completed, into one index of every Asset.</summary>
    private static bool TryBuildIndex(ContentPackFormat.Manifest manifest, IReadOnlyList<IContentRead> heads, out Dictionary<ulong, IndexEntry> index, out AssetFailure failure, out string message)
    {
        index = new Dictionary<ulong, IndexEntry>();
        failure = AssetFailure.None;
        message = string.Empty;
        for (var i = 0; i < manifest.Packs.Count; i++)
        {
            var name = manifest.Packs[i].Name;
            try
            {
                var head = heads[i].Data;
                var header = ContentPackFormat.ParseHeader(head);
                if (header.BuildId != manifest.BuildId)
                {
                    failure = AssetFailure.BuildMismatch;
                    message = $"The Content Pack '{name}' is from build 0x{header.BuildId:x16} and the manifest is from build 0x{manifest.BuildId:x16}.";
                    return false;
                }

                foreach (var entry in ContentPackFormat.ParseIndex(head, header))
                {
                    if (!index.TryAdd(entry.Id, new IndexEntry(name, entry)))
                    {
                        failure = AssetFailure.MountFailed;
                        message = $"Asset {new AssetId(entry.Id)} is in more than one Content Pack, including '{name}'.";
                        return false;
                    }
                }
            }
            catch (ContentPackFormat.FormatException exception)
            {
                failure = AssetFailure.MountFailed;
                message = $"The Content Pack '{name}' cannot be read: {exception.Message}.";
                return false;
            }
        }

        return true;
    }

    private void PumpHeads()
    {
        var manifest = _manifest!;
        var pending = false;
        for (var i = 0; i < _headReads.Count; i++)
        {
            var status = _headReads[i].Poll();
            if (status == ContentReadStatus.Failed)
            {
                FailMount(AssetFailure.MountFailed, $"The Content Pack '{manifest.Packs[i].Name}' could not be read: {_headReads[i].Error}");
                return;
            }

            pending |= status == ContentReadStatus.Pending;
        }

        if (pending)
        {
            return;
        }

        if (!TryBuildIndex(manifest, _headReads, out var index, out var failure, out var message))
        {
            FailMount(failure, message);
            return;
        }

        foreach (var pair in index)
        {
            _index.Add(pair.Key, pair.Value);
        }

        foreach (var set in manifest.Sets)
        {
            _sets[set.Id] = new SetInfo(set.Members);
        }

        _headReads = [];
        _mountStage = MountStage.Done;
        _mountStatus = new AssetStatus(AssetState.Ready, AssetFailure.None, string.Empty);

        // Assets requested while the mount was reading can now be found, and the Sets requested then can now name their members.
        var count = _active.Count;
        for (var i = 0; i < count; i++)
        {
            var node = _active[i];
            if (node.State == AssetState.Loading && node.Stage == Stage.Resolve)
            {
                Resolve(node);
            }
        }

        foreach (var (setId, applied) in new List<KeyValuePair<ulong, int>>(_setApplied))
        {
            if (applied > 0 && _sets.TryGetValue(setId, out var info))
            {
                foreach (var member in info.Members)
                {
                    Adjust(GetNode(member), applied);
                }
            }
        }
    }

    private void PollReads()
    {
        var count = _active.Count;
        for (var i = 0; i < count; i++)
        {
            var node = _active[i];
            if (node.State != AssetState.Loading || node.Stage != Stage.Reading)
            {
                continue;
            }

            var read = node.Read!;
            switch (read.Poll())
            {
                case ContentReadStatus.Pending:
                    break;
                case ContentReadStatus.Failed:
                    Fail(node, AssetFailure.ReadFailed, $"Reading Asset {new AssetId(node.Id)} from '{node.Entry!.Pack}' failed: {read.Error}");
                    break;
                default:
                    if (read.Data.Length != node.Entry!.ReadLength(node.Loader!))
                    {
                        Fail(node, AssetFailure.ReadFailed, $"Reading Asset {new AssetId(node.Id)} from '{node.Entry.Pack}' returned {read.Data.Length} bytes and the index says {node.Entry.ReadLength(node.Loader!)}.");
                        break;
                    }

                    node.Bytes = read.Data;
                    node.Read = null;
                    node.Stage = Stage.HaveBytes;
                    break;
            }
        }
    }

    private void DecodeAndUpload()
    {
        var count = _active.Count;
        for (var i = 0; i < count; i++)
        {
            var node = _active[i];
            if (node.State != AssetState.Loading)
            {
                continue;
            }

            if (node.Stage == Stage.HaveBytes)
            {
                switch (DependencyOutcome(node))
                {
                    case AssetState.Failed:
                    case AssetState.Loading:
                        continue;
                }

                var length = node.Bytes!.Length;
                if (_pumpDecodedCount > 0 && _pumpDecodedBytes + length > _budget.MaxDecodeBytesPerPump)
                {
                    continue;
                }

                if (!Decode(node))
                {
                    continue;
                }

                _pumpDecodedBytes += length;
                _pumpDecodedCount++;
            }

            if (node.Stage == Stage.Decoded)
            {
                if (_pumpUploads >= _budget.MaxUploadsPerPump)
                {
                    continue;
                }

                _pumpUploads++;
                Upload(node);
            }
        }
    }

    /// <summary>Failed when a dependency failed (and fails the node), Loading when one is still on its way, Ready when all are Ready.</summary>
    private AssetState DependencyOutcome(Node node)
    {
        var waiting = false;
        foreach (var dependency in node.Dependencies)
        {
            var other = _nodes[dependency.Value];
            if (other.State == AssetState.Failed)
            {
                Fail(node, AssetFailure.DependencyFailed, $"Asset {new AssetId(node.Id)} needs Asset {dependency}, which failed: {other.Message}");
                return AssetState.Failed;
            }

            waiting |= other.State != AssetState.Ready;
        }

        return waiting ? AssetState.Loading : AssetState.Ready;
    }

    private bool Decode(Node node)
    {
        var id = new AssetId(node.Id);
        object decoded;
        _decodeContext.Begin(id, node.Bytes!, node.Dependencies, node.Entry!.ContentRange, _area);
        try
        {
            decoded = node.Loader!.Decode(_decodeContext);
        }
        catch (Exception exception)
        {
            // A loader is game or engine code; whatever it throws fails that one Asset and never the Frame.
            Fail(node, AssetFailure.DecodeFailed, $"Decoding Asset {id} (kind '{node.Entry!.Kind}') failed: {exception.Message}");
            return false;
        }
        finally
        {
            _decodeContext.End();
        }

        node.Bytes = null;
        node.Decoded = decoded;
        node.Stage = Stage.Decoded;
        return true;
    }

    private void Upload(Node node)
    {
        var decoded = node.Decoded!;
        try
        {
            node.Loader!.Upload(decoded);
        }
        catch (Exception exception)
        {
            Fail(node, AssetFailure.UploadFailed, $"Uploading Asset {new AssetId(node.Id)} (kind '{node.Entry!.Kind}') failed: {exception.Message}");
            return;
        }

        node.Decoded = null;
        node.Instance = decoded;
        node.Stage = Stage.Done;
        SetState(node, AssetState.Ready, AssetFailure.None, string.Empty);
    }

    private void IssueReads()
    {
        // Between the launcher putting new files in the Content Area and the new index being read, the offsets this service holds point into the wrong files (ADR 0017).
        if (_indexStale)
        {
            return;
        }

        var count = _active.Count;
        for (var i = 0; i < count; i++)
        {
            var node = _active[i];
            if (node.State != AssetState.Loading || node.Stage != Stage.NeedRead)
            {
                continue;
            }

            var entry = node.Entry!;
            try
            {
                node.Read = _area.Read(entry.Pack, entry.Offset, entry.ReadLength(node.Loader!));
                node.Stage = Stage.Reading;
            }
            catch (Exception exception)
            {
                Fail(node, AssetFailure.ReadFailed, $"The Content Area could not start reading Asset {new AssetId(node.Id)} from '{entry.Pack}': {exception.Message}");
            }
        }
    }

    private readonly struct Op
    {
        public Op(bool isSet, ulong id, int delta)
        {
            IsSet = isSet;
            Id = id;
            Delta = delta;
        }

        public bool IsSet { get; }

        public ulong Id { get; }

        public int Delta { get; }
    }

    private sealed class IndexEntry
    {
        public IndexEntry(string pack, ContentPackFormat.Entry entry)
        {
            Pack = pack;
            Offset = entry.Offset;
            Stored = entry.StoredLength;
            Kind = entry.Kind;
            Codec = entry.Codec;
            Dependencies = entry.Dependencies;
        }

        public string Pack { get; }

        public long Offset { get; }

        public int Stored { get; }

        public AssetContentRange ContentRange => new(Pack, Offset, Stored);

        /// <summary>How many bytes of the entry the service reads for a loader: all of them, or only the head a loader with a <see cref="IAssetLoader.ReadLimit"/> asks for.</summary>
        public int ReadLength(IAssetLoader loader) => loader.ReadLimit >= 0 ? Math.Min(loader.ReadLimit, Stored) : Stored;

        public string Kind { get; }

        public uint Codec { get; }

        public ulong[] Dependencies { get; }
    }

    private sealed class SetInfo
    {
        public SetInfo(IReadOnlyList<ulong> members)
        {
            Members = members;
        }

        public IReadOnlyList<ulong> Members { get; }
    }

    private sealed class Node
    {
        public Node(ulong id)
        {
            Id = id;
        }

        public ulong Id { get; }

        public int Holds { get; set; }

        public AssetState State { get; set; }

        public AssetFailure Failure { get; set; }

        public string Message { get; set; } = string.Empty;

        public Stage Stage { get; set; }

        public bool Queued { get; set; }

        public IndexEntry? Entry { get; set; }

        public IAssetLoader? Loader { get; set; }

        public IReadOnlyList<AssetId> Dependencies { get; set; } = Array.Empty<AssetId>();

        public bool DependenciesHeld { get; set; }

        public IContentRead? Read { get; set; }

        public byte[]? Bytes { get; set; }

        public object? Decoded { get; set; }

        public object? Instance { get; set; }
    }
}
