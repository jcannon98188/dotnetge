using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.Intrinsics;
using System.Runtime.InteropServices;
using DotNetGE.Graphics;
using DotNetGE.Transforms;

namespace DotNetGE.Renderer2D;

/// <summary>
/// One sprite as the batcher sees it: the world matrix to draw it at (already blended between Fixed Updates for an Interpolated Entity), the loaded sprite and the Sprite Component's
/// settings. The Render System makes one per Entity that has a <see cref="Sprite"/> whose image is loaded.
/// </summary>
/// <param name="Entity">The Entity's value, the last thing sprites at the same layer and depth are ordered by.</param>
/// <param name="World">Where, how turned and how large the sprite is drawn.</param>
/// <param name="Asset">The loaded sprite.</param>
/// <param name="Tint">The colour multiplied into the image, linear red, green, blue and alpha.</param>
/// <param name="SortLayer">The sort layer.</param>
/// <param name="RenderLayer">The render layer, 0 to 31.</param>
/// <param name="Flags">The mirroring.</param>
/// <param name="PixelsPerUnit">Image pixels to a world unit; 0 or less means <see cref="Sprite.DefaultPixelsPerUnit"/>.</param>
[UnstableApi]
public readonly record struct SpriteCandidate(ulong Entity, Matrix4x4 World, SpriteAsset Asset, Vector4 Tint, int SortLayer, byte RenderLayer, SpriteFlags Flags, float PixelsPerUnit);

/// <summary>
/// What the GPU reads for one sprite, 112 bytes: the model matrix, the quad's corners in the sprite's own space (left, bottom, right, top, in world units, Y up), the texture rectangle
/// (left, top, right, bottom, with V growing downward like the page's rows) and the tint. The vertex shader makes the six vertices of the quad from them; there is no vertex buffer.
/// </summary>
[UnstableApi]
[StructLayout(LayoutKind.Sequential)]
public struct SpriteInstance
{
    /// <summary>The size in bytes, which the shader's structure and the buffer's stride agree on.</summary>
    public const int Size = 112;

    /// <summary>The sprite's world matrix, in <see cref="Matrix4x4"/>'s row-vector layout.</summary>
    public Matrix4x4 Model;

    /// <summary>Left, bottom, right and top of the quad in the sprite's own space.</summary>
    public Vector4 Rect;

    /// <summary>Left U, top V, right U and bottom V of the texels the quad shows.</summary>
    public Vector4 Uv;

    /// <summary>The tint.</summary>
    public Vector4 Tint;
}

/// <summary>
/// One tilemap as the batcher sees it: the world matrix its top-left corner is placed by, the loaded map and the Tilemap Component's settings. The Render System makes one per Entity that has a
/// <see cref="Tilemap"/> whose asset is loaded.
/// </summary>
/// <param name="Entity">The Entity's value, which orders it among sprites and maps at the same layer and depth.</param>
/// <param name="World">Where the map's top-left corner is, and how its pixels are turned and scaled into the world.</param>
/// <param name="Map">The loaded map.</param>
/// <param name="Tint">The colour multiplied into every tile, linear red, green, blue and alpha.</param>
/// <param name="SortLayer">The sort layer of the whole map.</param>
/// <param name="RenderLayer">The render layer, 0 to 31.</param>
/// <param name="PixelsPerUnit">Tile pixels to a world unit; 0 or less means <see cref="Sprite.DefaultPixelsPerUnit"/>.</param>
[UnstableApi]
public readonly record struct TilemapCandidate(ulong Entity, Matrix4x4 World, TilemapAsset Map, Vector4 Tint, int SortLayer, byte RenderLayer, float PixelsPerUnit);

/// <summary>A run of quads drawn together: consecutive in drawing order and sampling the same page, so one bind of the page and one draw call covers them.</summary>
/// <param name="Pages">The atlas or tilemap whose page the quads sample.</param>
/// <param name="Page">The page: of an atlas, one of its pages; of a tilemap, one of its tilesets.</param>
/// <param name="FirstInstance">The index of the first quad of the run in the batcher's instances.</param>
/// <param name="InstanceCount">How many quads are in the run.</param>
[UnstableApi]
public readonly record struct SpriteBatch(ISampledPages Pages, int Page, int FirstInstance, int InstanceCount);

/// <summary>What the batcher needs to know about a camera: its view matrix (for depth), its view-projection matrix (for culling) and the render layers it shows.</summary>
/// <param name="View">The view matrix.</param>
/// <param name="ViewProjection">The matrix from world to clip space.</param>
/// <param name="LayerMask">Bit n set shows render layer n.</param>
[UnstableApi]
public readonly record struct SpriteCameraView(Matrix4x4 View, Matrix4x4 ViewProjection, uint LayerMask)
{
    /// <summary>The view of <paramref name="camera"/> at <paramref name="world"/> drawing into a target of the given size, with the camera's own viewport mapped into clip space.</summary>
    public static SpriteCameraView Create(in Camera camera, in WorldTransform world, uint targetWidth, uint targetHeight) =>
        new(CameraMath.View(world), SpriteBatcher.ClipMatrix(camera, world, targetWidth, targetHeight), camera.LayerMask);
}

/// <summary>
/// The pure half of the 2D Renderer: from the sprites in a World and one camera it decides which are drawn, in what order, and as how many batches, and writes what the GPU reads for each.
/// Sprites on a render layer the camera does not show, sprites whose quad is wholly outside the camera's view and sprites with no alpha are left out. The rest draw in increasing sort
/// layer; within one layer the sprite farther along the camera's view direction draws first; sprites level with each other draw in Entity order. Consecutive sprites that sample the same
/// atlas page share a batch. The result depends only on the input, so a Case holds it by value.
/// </summary>
[UnstableApi]
public sealed class SpriteBatcher
{
    private const int QuadMemoSize = 64;

    private SpriteInstance[] _instances = new SpriteInstance[64];
    private SpriteInstance[] _staged = new SpriteInstance[64];
    private SpriteSortEntry[] _entries = new SpriteSortEntry[64];
    private SpriteSortEntry[] _scratch = new SpriteSortEntry[64];
    private int[] _histograms = [];
    private readonly List<SpriteBatch> _batches = [];
    private readonly List<MapState> _maps = [];
    private readonly List<LayerRef> _layers = [];
    private readonly List<PageKey> _pageTable = [];
    private readonly QuadMemo[] _quads = new QuadMemo[QuadMemoSize];
    private ISampledPages? _openPages;
    private int _openPage;
    private int _openStart;
    private int _openCount;
    private int _count;
    private long _cullTicks;
    private long _sortTicks;
    private long _emitTicks;

    /// <summary>
    /// Whether a build times its cull, sort and emit parts into <see cref="Ticks"/>. It is off, and the clock is then not read at all: it is a measurement hook of the frame-time harness
    /// (showcase-demos/18) and nothing in a Game turns it on.
    /// </summary>
    internal bool MeasureParts { get; set; }

    /// <summary>The ticks the last builds spent in the cull, the sort and the emit, when <see cref="MeasureParts"/> is on; zero otherwise.</summary>
    internal (long Cull, long Sort, long Emit) Ticks => (_cullTicks, _sortTicks, _emitTicks);

    /// <summary>The quads of the last <see cref="Build(in SpriteCameraView, ReadOnlySpan{SpriteCandidate}, ReadOnlySpan{TilemapCandidate})"/> in drawing order.</summary>
    public ReadOnlySpan<SpriteInstance> Instances => _instances.AsSpan(0, _count);

    /// <summary>How many cells of tile layers the last build looked at: the cells of the rows and columns that the view can reach, which is close to the cells in view however big the maps are.</summary>
    public int TilesConsidered { get; private set; }

    /// <summary>The batches of the last <see cref="Build"/>, in drawing order; each indexes <see cref="Instances"/>.</summary>
    public IReadOnlyList<SpriteBatch> Batches => _batches;

    /// <summary>
    /// The matrix from world to clip space for <paramref name="camera"/>: its view and projection followed by the map that squeezes clip space into the camera's viewport of the target, so
    /// a camera that covers part of the target draws there and the fragment stage cuts off what overflows.
    /// </summary>
    public static Matrix4x4 ClipMatrix(in Camera camera, in WorldTransform world, uint targetWidth, uint targetHeight)
    {
        var viewProjection = CameraMath.ViewProjection(camera, world, targetWidth, targetHeight);
        var scaleX = camera.ViewportWidth;
        var scaleY = camera.ViewportHeight;
        var shiftX = (2 * camera.ViewportX) + camera.ViewportWidth - 1;
        var shiftY = 1 - (2 * camera.ViewportY) - camera.ViewportHeight;
        var remap = new Matrix4x4(
            scaleX, 0, 0, 0,
            0, scaleY, 0, 0,
            0, 0, 1, 0,
            shiftX, shiftY, 0, 1);
        return viewProjection * remap;
    }

    /// <summary>The quad of a sprite in its own space: left, bottom, right and top in world units, after the trim, the pivot, the scale of the image and the mirroring.</summary>
    public static Vector4 QuadRect(in SpriteFrame frame, float pixelsPerUnit, SpriteFlags flags)
    {
        var perUnit = pixelsPerUnit > 0 ? pixelsPerUnit : Sprite.DefaultPixelsPerUnit;
        var pivotX = frame.PivotX * frame.OriginalWidth;
        var pivotY = frame.PivotY * frame.OriginalHeight;
        var left = (frame.TrimX - pivotX) / perUnit;
        var right = (frame.TrimX + frame.Width - pivotX) / perUnit;
        var top = (frame.OriginalHeight - frame.TrimY - pivotY) / perUnit;
        var bottom = (frame.OriginalHeight - frame.TrimY - frame.Height - pivotY) / perUnit;
        if ((flags & SpriteFlags.FlipX) != 0)
        {
            (left, right) = (-right, -left);
        }

        if ((flags & SpriteFlags.FlipY) != 0)
        {
            (bottom, top) = (-top, -bottom);
        }

        return new Vector4(left, bottom, right, top);
    }

    /// <summary>The texture rectangle of a sprite: left U, top V, right U and bottom V, with the columns or rows swapped for a mirrored sprite.</summary>
    public static Vector4 QuadUv(in SpriteFrame frame, SpriteFlags flags)
    {
        var (u0, u1) = (flags & SpriteFlags.FlipX) != 0 ? (frame.U1, frame.U0) : (frame.U0, frame.U1);
        var (v0, v1) = (flags & SpriteFlags.FlipY) != 0 ? (frame.V1, frame.V0) : (frame.V0, frame.V1);
        return new Vector4(u0, v0, u1, v1);
    }

    /// <summary>Works out what <paramref name="camera"/> draws of <paramref name="sprites"/>; returns how many quads that is.</summary>
    public int Build(in SpriteCameraView camera, ReadOnlySpan<SpriteCandidate> sprites) => Build(camera, sprites, default);

    /// <summary>
    /// Works out what <paramref name="camera"/> draws of <paramref name="sprites"/> and of the tile layers of <paramref name="maps"/>; returns how many quads that is. Each visible tile layer is one item in
    /// the drawing order, sorted like a sprite by its map's sort layer and depth, and the layers of a map keep their order. A layer draws its filled cells in the map's render order, and only the
    /// cells the view can reach are looked at (<see cref="TilesConsidered"/>).
    /// </summary>
    public int Build(in SpriteCameraView camera, ReadOnlySpan<SpriteCandidate> sprites, ReadOnlySpan<TilemapCandidate> maps)
    {
        Reset();
        return BuildAppending(camera, sprites, maps);
    }

    /// <summary>Forgets everything built, so the next <see cref="BuildAppending"/> starts at the first instance and the first batch.</summary>
    internal void Reset()
    {
        _batches.Clear();
        _count = 0;
        _openCount = 0;
        _cullTicks = _sortTicks = _emitTicks = 0;
    }

    /// <summary>
    /// <see cref="Build(in SpriteCameraView, ReadOnlySpan{SpriteCandidate}, ReadOnlySpan{TilemapCandidate})"/> without forgetting the earlier builds: the quads and batches of this camera follow those of the cameras before it
    /// (a batch never spans two cameras), and <see cref="SpriteBatch.FirstInstance"/> counts from the first quad of all of them. Returns how many quads this camera adds. It saves the renderer copying each camera's quads into its own storage.
    /// </summary>
    internal int BuildAppending(in SpriteCameraView camera, ReadOnlySpan<SpriteCandidate> sprites, ReadOnlySpan<TilemapCandidate> maps)
    {
        _maps.Clear();
        _layers.Clear();
        _pageTable.Clear();
        var first = _count;
        TilesConsidered = 0;

        var layerCapacity = 0;
        foreach (var map in maps)
        {
            layerCapacity += map.Map?.Layers.Count ?? 0;
        }

        EnsureCapacity(sprites.Length, sprites.Length + layerCapacity);

        // Cull: a sprite that is shown makes its quad (staged in the order they are found, which is the order of the sprites) and one sort entry.
        var measure = MeasureParts;
        var t0 = measure ? Stopwatch.GetTimestamp() : 0;
        var staged = _staged;
        var entries = _entries;
        var viewProjection = camera.ViewProjection;
        Array.Clear(_quads);
        var kept = 0;
        for (var n = 0; n < sprites.Length; n++)
        {
            ref readonly var sprite = ref sprites[n];
            var asset = sprite.Asset;
            if (asset is null || sprite.Tint.W <= 0f || (uint)sprite.RenderLayer >= 32 || ((camera.LayerMask >> sprite.RenderLayer) & 1) == 0)
            {
                continue;
            }

            ref var quad = ref Quad(asset, sprite.PixelsPerUnit, sprite.Flags);

            // The quad lies in z = 0 of the sprite's own space, so only the rows of the sprite-to-clip matrix that x, y and the translation pick are needed: three row transforms instead of a matrix product.
            var world = sprite.World;
            if (IsOutside(
                quad.Rect,
                Vector4.Transform(new Vector4(world.M11, world.M12, world.M13, world.M14), viewProjection),
                Vector4.Transform(new Vector4(world.M21, world.M22, world.M23, world.M24), viewProjection),
                Vector4.Transform(new Vector4(world.M41, world.M42, world.M43, world.M44), viewProjection)))
            {
                continue;
            }

            var viewZ = Vector4.Transform(new Vector4(world.Translation, 1), camera.View).Z;
            ref var instance = ref staged[kept];
            instance.Model = world;
            instance.Rect = quad.Rect;
            instance.Uv = quad.Uv;
            instance.Tint = sprite.Tint;
            ref var entry = ref entries[kept];
            entry.Key = SpriteSort.Key(sprite.SortLayer, -viewZ);
            entry.Entity = sprite.Entity;
            entry.Source = kept;
            entry.PageId = quad.PageId;
            kept++;
        }

        var items = kept;
        foreach (var candidate in maps)
        {
            if (candidate.Map is null || candidate.Tint.W <= 0f || (uint)candidate.RenderLayer >= 32 || ((camera.LayerMask >> candidate.RenderLayer) & 1) == 0)
            {
                continue;
            }

            var viewZ = Vector4.Transform(new Vector4(candidate.World.Translation, 1), camera.View).Z;
            var mapIndex = _maps.Count;
            _maps.Add(new MapState(candidate, camera.ViewProjection));
            var layers = candidate.Map.Layers;
            for (var layer = 0; layer < layers.Count; layer++)
            {
                if (layers[layer].Visible && layers[layer].Opacity > 0f)
                {
                    // The layers of one map are sorted by their position in the map: they tie on everything else, and the order of a tie is the order they were added in.
                    ref var entry = ref entries[items++];
                    entry.Key = SpriteSort.Key(candidate.SortLayer, -viewZ);
                    entry.Entity = candidate.Entity;
                    entry.Source = kept + _layers.Count;
                    entry.PageId = 0;
                    _layers.Add(new LayerRef(mapIndex, layer));
                }
            }
        }

        var t1 = measure ? Stopwatch.GetTimestamp() : 0;
        var sorted = SpriteSort.Sort(entries, _scratch, items, ref _histograms);
        var t2 = measure ? Stopwatch.GetTimestamp() : 0;

        // Emit: the staged quads in drawing order, batched by the page they sample; a tile layer emits its own cells where it falls.
        EnsureInstances(_count + kept);
        var runId = -1;
        for (var i = 0; i < items; i++)
        {
            ref var entry = ref sorted[i];
            var source = entry.Source;
            if (source >= kept)
            {
                var layer = _layers[source - kept];
                EmitLayer(camera, _maps[layer.Map], layer.Layer);
                runId = -1;
                continue;
            }

            if (entry.PageId != runId)
            {
                runId = entry.PageId;
                ContinueRun(_pageTable[runId]);
            }

            _instances[_count++] = staged[source];
            _openCount++;
        }

        CloseRun();
        if (measure)
        {
            var t3 = Stopwatch.GetTimestamp();
            _cullTicks += t1 - t0;
            _sortTicks += t2 - t1;
            _emitTicks += t3 - t2;
        }

        _maps.Clear();
        _layers.Clear();
        return _count - first;
    }

    private void Append(in SpriteInstance instance, ISampledPages pages, int page) => Next(pages, page) = instance;

    /// <summary>Takes the next quad of the drawing order, counting it into the batch it belongs to, and returns where to write it.</summary>
    private ref SpriteInstance Next(ISampledPages pages, int page)
    {
        EnsureInstances(_count + 1);
        var index = _count++;
        if (_openCount > 0 && ReferenceEquals(_openPages, pages) && _openPage == page)
        {
            _openCount++;
        }
        else
        {
            CloseRun();
            _openPages = pages;
            _openPage = page;
            _openStart = index;
            _openCount = 1;
        }

        return ref _instances[index];
    }

    /// <summary>Makes the open run the one that the next quad, written at <see cref="_count"/>, is counted into: the open run when it samples the same page, otherwise a new one.</summary>
    private void ContinueRun(PageKey key)
    {
        if (_openCount > 0 && ReferenceEquals(_openPages, key.Pages) && _openPage == key.Page)
        {
            return;
        }

        CloseRun();
        _openPages = key.Pages;
        _openPage = key.Page;
        _openStart = _count;
    }

    /// <summary>Ends the open run: it becomes a batch.</summary>
    private void CloseRun()
    {
        if (_openCount > 0)
        {
            _batches.Add(new SpriteBatch(_openPages!, _openPage, _openStart, _openCount));
            _openCount = 0;
        }
    }

    /// <summary>
    /// The quad of <paramref name="asset"/> at <paramref name="pixelsPerUnit"/> and <paramref name="flags"/>: its rect, its texture rectangle and the number its page goes by in this build. They are worked out once
    /// per asset, scale and mirroring (the cache is emptied at the start of each build) instead of once per sprite.
    /// </summary>
    private ref QuadMemo Quad(SpriteAsset asset, float pixelsPerUnit, SpriteFlags flags)
    {
        ref var memo = ref _quads[System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(asset) & (QuadMemoSize - 1)];
        if (!ReferenceEquals(memo.Asset, asset) || memo.PixelsPerUnit != pixelsPerUnit || memo.Flags != flags)
        {
            var frame = asset.Frame;
            memo.Asset = asset;
            memo.PixelsPerUnit = pixelsPerUnit;
            memo.Flags = flags;
            memo.Rect = QuadRect(frame, pixelsPerUnit, flags);
            memo.Uv = QuadUv(frame, flags);
            memo.PageId = PageId(asset.Atlas, frame.Page);
        }

        return ref memo;
    }

    private struct QuadMemo
    {
        public SpriteAsset? Asset;
        public float PixelsPerUnit;
        public SpriteFlags Flags;
        public int PageId;
        public Vector4 Rect;
        public Vector4 Uv;
    }

    /// <summary>The number the page of a sprite goes by in this build, so the quads of a run are told apart by comparing two integers.</summary>
    private int PageId(ISampledPages pages, int page)
    {
        // A build samples a handful of pages, and this runs once per distinct image (the quad cache), so a scan of the numbers given so far is cheaper than a hash and allocates nothing (a Dictionary keyed on this struct boxed it on WebAssembly).
        for (var id = 0; id < _pageTable.Count; id++)
        {
            var known = _pageTable[id];
            if (ReferenceEquals(known.Pages, pages) && known.Page == page)
            {
                return id;
            }
        }

        _pageTable.Add(new PageKey(pages, page));
        return _pageTable.Count - 1;
    }

    private void EnsureInstances(int count)
    {
        if (_instances.Length < count)
        {
            Array.Resize(ref _instances, Math.Max(count, _instances.Length * 2));
        }
    }

    private void EmitLayer(in SpriteCameraView camera, in MapState state, int layerIndex)
    {
        var map = state.Candidate.Map;
        var layer = map.Layers[layerIndex];
        var tint = state.Candidate.Tint * layer.Tint;
        tint.W *= layer.Opacity;
        if (tint.W <= 0f)
        {
            return;
        }

        // The layer is shifted by its offset, which is the same as looking at the grid through a view shifted the other way.
        var offsetX = layer.OffsetX;
        var offsetY = layer.OffsetY;
        var view = new Vector4(state.View.X - offsetX, state.View.Y - offsetY, state.View.Z - offsetX, state.View.W - offsetY);
        var grid = state.Grid;
        var tilesets = map.Tilesets;

        // The render order is Tiled's, which only an orthogonal map has; the other projections always draw left to right and top to bottom.
        var order = grid.Orientation == TilemapOrientation.Orthogonal ? map.RenderOrder : TilemapRenderOrder.RightDown;
        var rowsDown = order is TilemapRenderOrder.RightDown or TilemapRenderOrder.LeftDown;
        var columnsRight = order is TilemapRenderOrder.RightDown or TilemapRenderOrder.RightUp;
        for (var n = 0; n < grid.Height; n++)
        {
            var row = rowsDown ? n : grid.Height - 1 - n;
            if (!TileGeometry.VisibleColumns(grid, row, state.Reach, view, out var first, out var last))
            {
                continue;
            }

            TilesConsidered += last - first + 1;
            for (var k = first; k <= last; k++)
            {
                var column = columnsRight ? k : first + last - k;
                if (!map.TryResolve(layer.GidAt(column, row), out var tile))
                {
                    continue;
                }

                var tileset = tilesets[tile.Tileset];
                var origin = grid.CellOrigin(column, row);

                // The tile hangs from the bottom of its cell, so its bottom-left corner is the cell's origin plus the cell's height down, moved by the layer's and the tileset's offsets; y is negated
                // because the map's pixels run down and the world's run up.
                var model = new Matrix4x4(TileGeometry.FlipMatrix(tile.Flip, tileset.TileWidth, tileset.TileHeight))
                    * Matrix4x4.CreateTranslation(origin.X + offsetX + tileset.OffsetX, -(origin.Y + offsetY + grid.TileHeight + tileset.OffsetY), 0)
                    * state.PixelsToWorld;
                var rect = new Vector4(0, 0, tileset.TileWidth, tileset.TileHeight);
                if (IsOutside(rect, model * camera.ViewProjection))
                {
                    continue;
                }

                Append(new SpriteInstance { Model = model, Rect = rect, Uv = tileset.TileUv(tile.LocalId), Tint = tint }, map, tile.Tileset);
            }
        }
    }

    private static bool IsOutside(in Vector4 rect, in Matrix4x4 toClip) =>
        IsOutside(
            rect,
            new Vector4(toClip.M11, toClip.M12, toClip.M13, toClip.M14),
            new Vector4(toClip.M21, toClip.M22, toClip.M23, toClip.M24),
            new Vector4(toClip.M41, toClip.M42, toClip.M43, toClip.M44));

    /// <summary>
    /// Whether the quad is wholly outside the view volume. <paramref name="xRow"/>, <paramref name="yRow"/> and <paramref name="origin"/> are the rows of the quad-to-clip matrix that a point (x, y, 0, 1) of the quad
    /// is made of: its clip position is x * xRow + y * yRow + origin.
    /// </summary>
    private static bool IsOutside(in Vector4 rect, in Vector4 xRow, in Vector4 yRow, in Vector4 origin)
    {
        // The four corners go to clip space; the sprite is culled when all of them are beyond the same plane of the view volume (x or y outside -w..w, depth outside 0..w). Each corner's six tests are
        // two vector compares and the bits of the result, so there is no branch per plane; a NaN fails every compare, as it did one by one.
        var below = Corner(rect.X, rect.Y, xRow, yRow, origin);
        below &= Corner(rect.Z, rect.Y, xRow, yRow, origin);
        below &= Corner(rect.X, rect.W, xRow, yRow, origin);
        below &= Corner(rect.Z, rect.W, xRow, yRow, origin);
        return below != 0;
    }

    private static int Corner(float x, float y, in Vector4 xRow, in Vector4 yRow, in Vector4 origin)
    {
        var clip = ((xRow * x) + (yRow * y) + origin).AsVector128();
        var w = Vector128.Shuffle(clip, Vector128.Create(3, 3, 3, 3));

        // Lanes x and y are below -w or above w; lane z is below 0 or above w; lane w is not tested.
        var low = Vector128.ConditionalSelect(ZLane, Vector128<float>.Zero, -w);
        var lowBits = Vector128.LessThan(clip, low).ExtractMostSignificantBits() & 0b111u;
        var highBits = Vector128.GreaterThan(clip, w).ExtractMostSignificantBits() & 0b111u;
        return (int)(lowBits | (highBits << 3));
    }

    private static Vector128<float> ZLane => Vector128.Create(0, 0, -1, 0).AsSingle();

    private void EnsureCapacity(int sprites, int items)
    {
        if (_staged.Length < sprites)
        {
            _staged = new SpriteInstance[Math.Max(sprites, _staged.Length * 2)];
        }

        if (_entries.Length < items)
        {
            var length = Math.Max(items, _entries.Length * 2);
            _entries = new SpriteSortEntry[length];
            _scratch = new SpriteSortEntry[length];
        }
    }

    /// <summary>A page of an atlas or a tileset of a map, compared by reference, as a key for the numbers a build gives pages.</summary>
    private readonly struct PageKey(ISampledPages pages, int page) : IEquatable<PageKey>
    {
        public ISampledPages Pages { get; } = pages;

        public int Page { get; } = page;

        public bool Equals(PageKey other) => ReferenceEquals(Pages, other.Pages) && Page == other.Page;

        public override bool Equals(object? obj) => obj is PageKey other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Pages), Page);
    }

    private readonly record struct LayerRef(int Map, int Layer);

    /// <summary>What the batcher works out once about a map for one camera: its grid, how far its tiles reach, which part of it the camera sees and how its pixels become world units.</summary>
    private readonly struct MapState
    {
        public MapState(in TilemapCandidate candidate, in Matrix4x4 viewProjection)
        {
            Candidate = candidate;
            var map = candidate.Map;
            var pixelsPerUnit = candidate.PixelsPerUnit > 0 ? candidate.PixelsPerUnit : Sprite.DefaultPixelsPerUnit;
            Grid = new TileGrid(map.Orientation, map.StaggerAxis, map.StaggerIndex, map.Width, map.Height, map.TileWidth, map.TileHeight, map.HexSideLength);
            var reach = new TileReach(0, 0, 0, 0);
            var tilesets = map.Tilesets;
            for (var i = 0; i < tilesets.Count; i++)
            {
                var tileset = tilesets[i];
                var each = TileGeometry.Reach(map.TileHeight, tileset.TileWidth, tileset.TileHeight, tileset.OffsetX, tileset.OffsetY);
                reach = i == 0 ? each : reach.Union(each);
            }

            Reach = reach;
            PixelsToWorld = Matrix4x4.CreateScale(1f / pixelsPerUnit) * candidate.World;
            View = ViewInPixels(viewProjection, candidate.World, pixelsPerUnit);
        }

        public TilemapCandidate Candidate { get; }

        public TileGrid Grid { get; }

        public TileReach Reach { get; }

        /// <summary>Tile pixels (x right, y up from the tile's own origin) into world units: scaled by the pixels per unit, then moved by the entity's world matrix.</summary>
        public Matrix4x4 PixelsToWorld { get; }

        /// <summary>The part of the map the camera can see, in the map's pixels with y down: left, top, right, bottom; infinite when it cannot be told.</summary>
        public Vector4 View { get; }

        private static Vector4 ViewInPixels(in Matrix4x4 viewProjection, in Matrix4x4 world, float pixelsPerUnit)
        {
            // The eight corners of the view volume are taken back to the map's pixels; the box around them holds every point of the volume, so the plane of the map inside it too.
            var everything = new Vector4(float.NegativeInfinity, float.NegativeInfinity, float.PositiveInfinity, float.PositiveInfinity);
            if (!Matrix4x4.Invert(viewProjection, out var inverseViewProjection) || !Matrix4x4.Invert(world, out var inverseWorld))
            {
                return everything;
            }

            var min = new Vector2(float.MaxValue);
            var max = new Vector2(float.MinValue);
            for (var corner = 0; corner < 8; corner++)
            {
                var clip = new Vector4((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? 0 : 1, 1);
                var point = Vector4.Transform(clip, inverseViewProjection);
                if (!(MathF.Abs(point.W) > 1e-12f))
                {
                    return everything;
                }

                var local = Vector3.Transform(new Vector3(point.X, point.Y, point.Z) / point.W, inverseWorld);
                var pixel = new Vector2(local.X * pixelsPerUnit, -local.Y * pixelsPerUnit);
                if (!float.IsFinite(pixel.X) || !float.IsFinite(pixel.Y))
                {
                    return everything;
                }

                min = Vector2.Min(min, pixel);
                max = Vector2.Max(max, pixel);
            }

            return new Vector4(min.X, min.Y, max.X, max.Y);
        }
    }
}
