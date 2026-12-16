using System;
using System.Collections.Generic;
using System.Linq;

namespace DotNetGE.Assets;

/// <summary>
/// The dev launcher's reload of Assets (ADR 0004, ADR 0017). The launcher bakes again, puts the new files into the Content Area and calls <c>Reload</c> with the Asset Ids that
/// changed. The service reads the new manifest and pack indexes beside the old ones, then reads, decodes and uploads a new instance of every changed Asset something holds
/// within the same per-pump budget as loading, and swaps them all in at one pump, so a Frame sees the old Assets or the new ones and never a mixture. An Asset stays
/// <see cref="AssetState.Ready"/> throughout and keeps its reference counts and its <see cref="AssetRef{T}"/>: only the instance behind the Id changes. A reload that fails at any
/// step leaves the previous instance in place and is reported by an <see cref="AssetReloadOutcome.Failed"/> event and <see cref="GetReloadFailure"/>.
/// </summary>
public sealed partial class AssetService
{
    private readonly HashSet<ulong> _reloadQueue = [];
    private readonly Dictionary<ulong, string> _reloadFailures = [];
    private ReloadJob? _job;
    private bool _indexStale;
    private int _reloadCalls;

    private enum ReloadPhase
    {
        Manifest,
        Heads,
        Items,
    }

    private enum ItemStage
    {
        Reading,
        HaveBytes,
        Decoded,
        Finished,
    }

    /// <summary>True from a request to <c>Reload</c> until every Asset of it has been swapped in or has failed, and while a request is waiting its turn.</summary>
    public bool IsReloading => _job is not null || _reloadQueue.Count > 0;

    /// <summary>Why the latest reload of an Asset failed; empty when it did not, or when the Asset has been reloaded successfully since.</summary>
    public string GetReloadFailure(AssetId id) => _reloadFailures.TryGetValue(id.Value, out var message) ? message : string.Empty;

    /// <summary>
    /// Says that the Content Area now holds new content in which the Assets <paramref name="changed"/> differ. Call it right after the new files are in place, between two Frames: from here
    /// until the new index has been read the service starts no new read of an Asset, because the offsets it holds belong to the old files. Reads that were already started finish
    /// against the old content. Nothing a Frame sees changes before the pump that swaps the new instances in.
    /// </summary>
    internal void Reload(IReadOnlyCollection<AssetId> changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        if (changed.Count == 0)
        {
            return;
        }

        _reloadCalls++;
        _indexStale = true;
        foreach (var id in changed)
        {
            _reloadQueue.Add(id.Value);
        }

        if (_job is { Phase: ReloadPhase.Manifest or ReloadPhase.Heads } job)
        {
            // The job is still reading the old files' index: start it again over the new ones.
            job.Ids.UnionWith(_reloadQueue);
            _reloadQueue.Clear();
            job.StartedAtCall = _reloadCalls;
            BeginStaging(job);
        }
        else if (_job is null && _mountStage == MountStage.Done)
        {
            StartJob();
        }
    }

    private void StartJob()
    {
        var job = new ReloadJob(_reloadQueue, _reloadCalls);
        _reloadQueue.Clear();
        _job = job;
        BeginStaging(job);
    }

    private void BeginStaging(ReloadJob job)
    {
        job.Phase = ReloadPhase.Manifest;
        job.Manifest = null;
        job.HeadReads.Clear();
        try
        {
            job.ManifestRead = _area.Read(ManifestName, 0, -1);
        }
        catch (Exception exception)
        {
            FailJob(job, $"The Content Area could not start reading '{ManifestName}': {exception.Message}");
        }
    }

    private void PumpReload()
    {
        if (_job is null && _reloadQueue.Count > 0)
        {
            if (_mountStage == MountStage.Done)
            {
                StartJob();
            }
            else if (_mountStage is MountStage.Failed or MountStage.NotStarted)
            {
                var ids = _reloadQueue.OrderBy(static id => id).ToArray();
                _reloadQueue.Clear();
                _indexStale = false;
                foreach (var id in ids)
                {
                    PublishReloadFailure(id, "The Asset Service has no mounted Content Area, so there is nothing to reload.");
                }
            }
        }

        var job = _job;
        if (job is null)
        {
            return;
        }

        if (job.Phase == ReloadPhase.Manifest)
        {
            PollReloadManifest(job);
        }

        if (ReferenceEquals(_job, job) && job.Phase == ReloadPhase.Heads)
        {
            PollReloadHeads(job);
        }

        if (ReferenceEquals(_job, job) && job.Phase == ReloadPhase.Items)
        {
            PumpReloadItems(job);
        }

        if (_job is null && _reloadQueue.Count > 0 && _mountStage == MountStage.Done)
        {
            StartJob();
        }
    }

    private void PollReloadManifest(ReloadJob job)
    {
        var read = job.ManifestRead!;
        switch (read.Poll())
        {
            case ContentReadStatus.Pending:
                return;
            case ContentReadStatus.Failed:
                FailJob(job, $"The new manifest '{ManifestName}' could not be read: {read.Error}");
                return;
        }

        ContentPackFormat.Manifest manifest;
        try
        {
            manifest = ContentPackFormat.ParseManifest(read.Data);
        }
        catch (ContentPackFormat.FormatException exception)
        {
            FailJob(job, $"The new manifest '{ManifestName}' cannot be read: {exception.Message}.");
            return;
        }

        job.Manifest = manifest;
        job.ManifestRead = null;
        try
        {
            foreach (var pack in manifest.Packs)
            {
                job.HeadReads.Add(_area.Read(pack.Name, 0, pack.HeadAndIndexLength));
            }
        }
        catch (Exception exception)
        {
            FailJob(job, $"The Content Area could not start reading a new Content Pack: {exception.Message}");
            return;
        }

        job.Phase = ReloadPhase.Heads;
    }

    private void PollReloadHeads(ReloadJob job)
    {
        var manifest = job.Manifest!;
        var pending = false;
        for (var i = 0; i < job.HeadReads.Count; i++)
        {
            var status = job.HeadReads[i].Poll();
            if (status == ContentReadStatus.Failed)
            {
                FailJob(job, $"The new Content Pack '{manifest.Packs[i].Name}' could not be read: {job.HeadReads[i].Error}");
                return;
            }

            pending |= status == ContentReadStatus.Pending;
        }

        if (pending)
        {
            return;
        }

        if (!TryBuildIndex(manifest, job.HeadReads, out var index, out _, out var message))
        {
            FailJob(job, "The new content is not readable: " + message);
            return;
        }

        job.HeadReads.Clear();
        SwapIndex(job, index);
    }

    /// <summary>Makes the new index the one the service reads by, moves everything that waited on it over to it and starts a reload of each changed Asset that is held.</summary>
    private void SwapIndex(ReloadJob job, Dictionary<ulong, IndexEntry> index)
    {
        var oldSets = new Dictionary<ulong, SetInfo>(_sets);
        _index.Clear();
        foreach (var pair in index)
        {
            _index.Add(pair.Key, pair.Value);
        }

        _sets.Clear();
        foreach (var set in job.Manifest!.Sets)
        {
            _sets[set.Id] = new SetInfo(set.Members);
        }

        // Another Reload since this job started means the files moved again: the index just read is already out of date, and ordinary reads wait for the next one.
        _indexStale = job.StartedAtCall != _reloadCalls;

        var count = _active.Count;
        for (var i = 0; i < count; i++)
        {
            var node = _active[i];
            if (node.State != AssetState.Loading)
            {
                continue;
            }

            if (node.Stage == Stage.Resolve)
            {
                Resolve(node);
            }
            else if (job.Ids.Contains(node.Id))
            {
                // Still on its way with the old bytes: start over from the new content.
                Restart(node);
            }
            else if (node.Stage == Stage.NeedRead)
            {
                if (_index.TryGetValue(node.Id, out var entry) && node.Entry is not null && entry.Kind == node.Entry.Kind)
                {
                    node.Entry = entry;
                }
                else
                {
                    Restart(node);
                }
            }
        }

        // An Asset Set whose members changed holds the new members and lets go of the old.
        foreach (var (setId, applied) in new List<KeyValuePair<ulong, int>>(_setApplied))
        {
            if (applied <= 0)
            {
                continue;
            }

            var before = oldSets.TryGetValue(setId, out var oldInfo) ? new HashSet<ulong>(oldInfo.Members) : [];
            var after = _sets.TryGetValue(setId, out var newInfo) ? new HashSet<ulong>(newInfo.Members) : [];
            foreach (var member in after.Where(m => !before.Contains(m)).OrderBy(static m => m))
            {
                Adjust(GetNode(member), applied);
            }

            foreach (var member in before.Where(m => !after.Contains(m)).OrderBy(static m => m))
            {
                Adjust(GetNode(member), -applied);
            }
        }

        foreach (var id in job.Ids.OrderBy(static id => id))
        {
            if (!_nodes.TryGetValue(id, out var node) || node.Holds == 0)
            {
                continue;
            }

            if (node.State == AssetState.Failed)
            {
                Restart(node);
            }
            else if (node.State == AssetState.Ready)
            {
                job.Items.Add(StartItem(job, node));
            }
        }

        job.Phase = ReloadPhase.Items;
    }

    /// <summary>Puts a Loading or Failed Asset back at the start of loading, against the current index.</summary>
    private void Restart(Node node)
    {
        Discard(node);
        ReleaseDependencies(node);
        node.Stage = Stage.Resolve;
        if (node.State != AssetState.Loading)
        {
            SetState(node, AssetState.Loading, AssetFailure.None, string.Empty);
        }

        if (!node.Queued)
        {
            node.Queued = true;
            _active.Add(node);
        }

        Resolve(node);
    }

    private ReloadItem StartItem(ReloadJob job, Node node)
    {
        var item = new ReloadItem(node);
        job.ItemsById[node.Id] = item;
        var id = new AssetId(node.Id);
        if (!_index.TryGetValue(node.Id, out var entry))
        {
            item.Fail($"Asset {id} is no longer in any Content Pack. Removing an Asset changes the catalog, which needs the Game Module rebuilt.");
        }
        else if (node.Entry is not null && entry.Kind != node.Entry.Kind)
        {
            item.Fail($"Asset {id} was kind '{node.Entry.Kind}' and is now '{entry.Kind}'. Changing the kind of an Asset needs the Game restarted.");
        }
        else if (!_loaders.TryGetValue(entry.Kind, out var loader))
        {
            item.Fail($"No loader is registered for the Asset kind '{entry.Kind}' (Asset {id}).");
        }
        else if (entry.Codec != ContentPackFormat.CodecNone)
        {
            item.Fail($"Asset {id} is stored with compression codec {entry.Codec}, which this build cannot read.");
        }
        else
        {
            item.Entry = entry;
            item.Loader = loader;
            item.Dependencies = new AssetId[entry.Dependencies.Length];
            for (var i = 0; i < item.Dependencies.Length; i++)
            {
                item.Dependencies[i] = new AssetId(entry.Dependencies[i]);
            }

            foreach (var dependency in item.Dependencies)
            {
                Adjust(GetNode(dependency.Value), +1);
            }

            item.DependenciesHeld = true;
            try
            {
                item.Read = _area.Read(entry.Pack, entry.Offset, entry.ReadLength(loader));
            }
            catch (Exception exception)
            {
                item.Fail($"The Content Area could not start reading Asset {id} from '{entry.Pack}': {exception.Message}");
            }
        }

        return item;
    }

    private void PumpReloadItems(ReloadJob job)
    {
        foreach (var item in job.Items)
        {
            if (item.Stage == ItemStage.Reading)
            {
                PollItemRead(item);
            }
        }

        bool progress;
        do
        {
            progress = false;
            foreach (var item in job.Items)
            {
                var before = item.Stage;
                if (item.Stage == ItemStage.HaveBytes)
                {
                    DecodeItem(job, item);
                }

                if (item.Stage == ItemStage.Decoded)
                {
                    UploadItem(item);
                }

                progress |= item.Stage != before;
            }
        }
        while (progress);

        foreach (var item in job.Items)
        {
            if (item.Stage != ItemStage.Finished)
            {
                return;
            }
        }

        CommitJob(job);
    }

    private static void PollItemRead(ReloadItem item)
    {
        var read = item.Read!;
        switch (read.Poll())
        {
            case ContentReadStatus.Pending:
                return;
            case ContentReadStatus.Failed:
                item.Fail($"Reading the new Asset {new AssetId(item.Node.Id)} from '{item.Entry!.Pack}' failed: {read.Error}");
                return;
        }

        if (read.Data.Length != item.Entry!.ReadLength(item.Loader!))
        {
            item.Fail($"Reading the new Asset {new AssetId(item.Node.Id)} from '{item.Entry.Pack}' returned {read.Data.Length} bytes and the index says {item.Entry.ReadLength(item.Loader!)}.");
            return;
        }

        item.Bytes = read.Data;
        item.Read = null;
        item.Stage = ItemStage.HaveBytes;
    }

    private void DecodeItem(ReloadJob job, ReloadItem item)
    {
        var id = new AssetId(item.Node.Id);
        foreach (var dependency in item.Dependencies)
        {
            if (job.ItemsById.TryGetValue(dependency.Value, out var other))
            {
                if (other.Stage != ItemStage.Finished)
                {
                    return;
                }

                continue;
            }

            var node = _nodes[dependency.Value];
            if (node.State == AssetState.Failed)
            {
                item.Fail($"The new Asset {id} needs Asset {dependency}, which failed: {node.Message}");
                return;
            }

            if (node.State != AssetState.Ready)
            {
                return;
            }
        }

        var length = item.Bytes!.Length;
        if (_pumpDecodedCount > 0 && _pumpDecodedBytes + length > _budget.MaxDecodeBytesPerPump)
        {
            return;
        }

        object decoded;
        _decodeContext.Begin(id, item.Bytes, item.Dependencies, item.Entry!.ContentRange, _area);
        try
        {
            decoded = item.Loader!.Decode(_decodeContext);
        }
        catch (Exception exception)
        {
            item.Fail($"Decoding the new Asset {id} (kind '{item.Entry!.Kind}') failed: {exception.Message}");
            return;
        }
        finally
        {
            _decodeContext.End();
        }

        _pumpDecodedBytes += length;
        _pumpDecodedCount++;
        item.Bytes = null;
        item.Decoded = decoded;
        item.Stage = ItemStage.Decoded;
    }

    private void UploadItem(ReloadItem item)
    {
        if (_pumpUploads >= _budget.MaxUploadsPerPump)
        {
            return;
        }

        _pumpUploads++;
        var decoded = item.Decoded!;
        try
        {
            item.Loader!.Upload(decoded);
        }
        catch (Exception exception)
        {
            item.Fail($"Uploading the new Asset {new AssetId(item.Node.Id)} (kind '{item.Entry!.Kind}') failed: {exception.Message}");
            return;
        }

        item.Decoded = null;
        item.Instance = decoded;
        item.Stage = ItemStage.Finished;
    }

    /// <summary>The swap: every Asset whose new instance is ready takes it, the rest stay as they were, and all of it is published by this pump.</summary>
    private void CommitJob(ReloadJob job)
    {
        _job = null;
        foreach (var item in job.Items)
        {
            var node = item.Node;
            var id = new AssetId(node.Id);
            var usable = item.Error is null && node.State == AssetState.Ready && node.Holds > 0 && node.Instance is not null;
            if (!usable)
            {
                if (item.Error is null)
                {
                    // Unloaded, or sent back to loading, while its new instance was being made: whatever loads next reads the new content anyway.
                    ReleaseItem(item);
                    continue;
                }

                ReleaseItem(item);
                PublishReloadFailure(node.Id, item.Error);
                continue;
            }

            var oldLoader = node.Loader!;
            var oldInstance = node.Instance!;
            ReleaseDependencies(node);
            node.Instance = item.Instance;
            node.Entry = item.Entry;
            node.Loader = item.Loader;
            node.Dependencies = item.Dependencies;
            node.DependenciesHeld = true;
            item.DependenciesHeld = false;
            item.Instance = null;
            oldLoader.Release(oldInstance);
            _reloadFailures.Remove(node.Id);
            _events.Add(new AssetEvent(id, AssetState.Ready, AssetFailure.None, AssetReloadOutcome.Reloaded));
        }

        foreach (var id in job.Ids.Where(i => !job.ItemsById.ContainsKey(i)))
        {
            _reloadFailures.Remove(id);
        }
    }

    /// <summary>Gives back what an item that is not being committed holds: the dependencies it took and an instance it made.</summary>
    private void ReleaseItem(ReloadItem item)
    {
        if (item.DependenciesHeld)
        {
            item.DependenciesHeld = false;
            foreach (var dependency in item.Dependencies)
            {
                Adjust(GetNode(dependency.Value), -1);
            }
        }

        if (item.Loader is not null)
        {
            if (item.Decoded is not null)
            {
                item.Loader.Release(item.Decoded);
            }

            if (item.Instance is not null)
            {
                item.Loader.Release(item.Instance);
            }
        }

        item.Decoded = null;
        item.Instance = null;
    }

    private void FailJob(ReloadJob job, string message)
    {
        _job = null;
        _indexStale = job.StartedAtCall != _reloadCalls;
        foreach (var id in job.Ids.OrderBy(static id => id))
        {
            PublishReloadFailure(id, message);
        }
    }

    private void PublishReloadFailure(ulong id, string message)
    {
        _reloadFailures[id] = message;
        var state = _nodes.TryGetValue(id, out var node) ? node.State : AssetState.NotLoaded;
        _events.Add(new AssetEvent(new AssetId(id), state, AssetFailure.None, AssetReloadOutcome.Failed));
    }

    private sealed class ReloadItem
    {
        public ReloadItem(Node node)
        {
            Node = node;
        }

        public Node Node { get; }

        public ItemStage Stage { get; set; } = ItemStage.Reading;

        public IndexEntry? Entry { get; set; }

        public IAssetLoader? Loader { get; set; }

        public AssetId[] Dependencies { get; set; } = [];

        public bool DependenciesHeld { get; set; }

        public IContentRead? Read { get; set; }

        public byte[]? Bytes { get; set; }

        public object? Decoded { get; set; }

        public object? Instance { get; set; }

        public string? Error { get; private set; }

        public void Fail(string message)
        {
            Error = message;
            Bytes = null;
            Read = null;
            Stage = ItemStage.Finished;
        }
    }

    private sealed class ReloadJob
    {
        public ReloadJob(IEnumerable<ulong> ids, int startedAtCall)
        {
            Ids = [.. ids];
            StartedAtCall = startedAtCall;
        }

        public HashSet<ulong> Ids { get; }

        public int StartedAtCall { get; set; }

        public ReloadPhase Phase { get; set; }

        public IContentRead? ManifestRead { get; set; }

        public ContentPackFormat.Manifest? Manifest { get; set; }

        public List<IContentRead> HeadReads { get; } = [];

        public List<ReloadItem> Items { get; } = [];

        public Dictionary<ulong, ReloadItem> ItemsById { get; } = [];

        /// <summary>The new instance of an Asset of this job, once it is made and uploaded, so an Asset decoded after it sees it.</summary>
        public bool TryGetReloaded(ulong id, out object? instance)
        {
            if (ItemsById.TryGetValue(id, out var item) && item.Stage == ItemStage.Finished && item.Error is null && item.Instance is not null)
            {
                instance = item.Instance;
                return true;
            }

            instance = null;
            return false;
        }
    }
}
