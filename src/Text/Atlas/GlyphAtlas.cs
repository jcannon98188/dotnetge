using System;
using System.Collections.Generic;

namespace DotNetGE.Text.Atlas;

/// <summary>The two Glyph Atlas modes of ADR 0015.</summary>
internal enum AtlasMode : byte
{
    /// <summary>Coverage at the exact physical pixel size, one byte per texel (the baseline format r8unorm).</summary>
    Bitmap = 0,

    /// <summary>A multi-channel signed distance field for text that scales, four bytes per texel (the baseline format rgba8unorm).</summary>
    Mtsdf = 1,
}

/// <summary>What a Glyph Atlas stores a glyph under: the font, the glyph index and the size in pixels (the physical size for a bitmap atlas, the generation size for an MTSDF atlas).</summary>
internal readonly record struct GlyphKey(int Font, uint Glyph, float Size);

/// <summary>One glyph image from an <see cref="IGlyphSource"/>, positioned as <see cref="Rasterization.GlyphBitmap"/> is.</summary>
internal sealed class GlyphImage
{
    public GlyphImage(int left, int top, int width, int height, byte[] pixels)
    {
        Left = left;
        Top = top;
        Width = width;
        Height = height;
        Pixels = pixels;
    }

    public int Left { get; }

    public int Top { get; }

    public int Width { get; }

    public int Height { get; }

    /// <summary>Row-major from the top row; <c>Width * Height * BytesPerPixel</c> bytes.</summary>
    public byte[] Pixels { get; }
}

/// <summary>Where a Glyph Atlas gets glyph images from: the rasteriser or the MTSDF generator in the product, anything deterministic in a test (an internal seam in V1, ADR 0015).</summary>
internal interface IGlyphSource
{
    /// <summary>Produces the image of one glyph for <paramref name="mode"/>; an empty image (width or height 0) for a glyph that draws nothing.</summary>
    GlyphImage Generate(GlyphKey key, AtlasMode mode);
}

/// <summary>Where a glyph lives in an atlas: the texel rectangle on a page, and the glyph's placement relative to its origin.</summary>
internal readonly record struct AtlasEntry(int PageId, int X, int Y, int Width, int Height, int Left, int Top);

/// <summary>A texel rectangle of a page that changed since it was last taken for upload.</summary>
internal readonly record struct PageUpload(AtlasPage Page, int X, int Y, int Width, int Height);

/// <summary>One fixed-size page of a Glyph Atlas. A page never changes size; the atlas grows by adding pages.</summary>
internal sealed class AtlasPage
{
    private readonly List<Shelf> _shelves = [];
    private int _usedHeight;

    internal AtlasPage(int id, int size, int bytesPerPixel)
    {
        Id = id;
        Size = size;
        BytesPerPixel = bytesPerPixel;
        Pixels = new byte[size * size * bytesPerPixel];
        DirtyLeft = size;
        DirtyTop = size;
    }

    /// <summary>The page id, unique for the life of the atlas (a page that replaces a released one gets a new id).</summary>
    public int Id { get; }

    /// <summary>The page width and height in texels.</summary>
    public int Size { get; }

    /// <summary>The bytes per texel.</summary>
    public int BytesPerPixel { get; }

    /// <summary>The texels, row-major; null once the page was released.</summary>
    public byte[]? Pixels { get; private set; }

    /// <summary>True once <see cref="GlyphAtlas.NotifyMemoryWarning"/> gave the page's memory back.</summary>
    public bool IsReleased => Pixels is null;

    /// <summary>The Frame in which a glyph of this page was last looked up.</summary>
    public long LastUsedFrame { get; internal set; }

    /// <summary>The number of glyphs stored on the page.</summary>
    public int GlyphCount { get; internal set; }

    internal int DirtyLeft { get; set; }

    internal int DirtyTop { get; set; }

    internal int DirtyRight { get; set; }

    internal int DirtyBottom { get; set; }

    internal bool IsDirty => DirtyRight > DirtyLeft && DirtyBottom > DirtyTop;

    internal void Release() => Pixels = null;

    internal void MarkDirty(int x, int y, int width, int height)
    {
        DirtyLeft = Math.Min(DirtyLeft, x);
        DirtyTop = Math.Min(DirtyTop, y);
        DirtyRight = Math.Max(DirtyRight, x + width);
        DirtyBottom = Math.Max(DirtyBottom, y + height);
    }

    internal void ClearDirty()
    {
        DirtyLeft = Size;
        DirtyTop = Size;
        DirtyRight = 0;
        DirtyBottom = 0;
    }

    /// <summary>Finds room for a cell of <paramref name="width"/> by <paramref name="height"/> texels, shelf by shelf; false when the page is full.</summary>
    internal bool TryAllocate(int width, int height, out int x, out int y)
    {
        Shelf? best = null;
        foreach (var shelf in _shelves)
        {
            if (height <= shelf.Height && shelf.Cursor + width <= Size && (best is null || shelf.Height < best.Height))
            {
                best = shelf;
            }
        }

        if (best is null)
        {
            if (_usedHeight + height > Size || width > Size)
            {
                x = y = 0;
                return false;
            }

            best = new Shelf { Top = _usedHeight, Height = height };
            _usedHeight += height;
            _shelves.Add(best);
        }

        x = best.Cursor;
        y = best.Top;
        best.Cursor += width;
        return true;
    }

    private sealed class Shelf
    {
        public int Top;
        public int Height;
        public int Cursor;
    }
}

/// <summary>
/// A Glyph Atlas (ADR 0015): glyph images packed into fixed-size pages and filled on demand, in one of two modes. Callers ask for the glyphs a Frame
/// needs with <see cref="Request"/> and read them with <see cref="TryGet"/>; <see cref="Generate"/> then fills the atlas for the next Frame within a
/// budget, so a Frame that needs a thousand new glyphs spreads their cost over several Frames (single-threaded Mono WASM keeps its Frame time).
/// The atlas grows only by adding pages and never moves a glyph, so entries stay valid until their page is released. A Memory Warning releases
/// the pages the current Frame did not use and does nothing else.
/// </summary>
internal sealed class GlyphAtlas
{
    private readonly IGlyphSource _source;
    private readonly int _padding;
    private readonly int _budgetPixels;
    private readonly Dictionary<GlyphKey, AtlasEntry> _entries = [];
    private readonly HashSet<GlyphKey> _rejected = [];
    private readonly HashSet<GlyphKey> _queued = [];
    private readonly Queue<GlyphKey> _pending = new();
    private readonly List<AtlasPage> _pages = [];
    private readonly List<int> _releasedIds = [];
    private int _nextPageId;
    private long _frame;

    /// <summary>Creates an atlas.</summary>
    /// <param name="mode">Bitmap or MTSDF.</param>
    /// <param name="source">Where glyph images come from.</param>
    /// <param name="pageSize">The width and height of every page, in texels.</param>
    /// <param name="padding">The empty gutter kept around every glyph so filtering never reads a neighbour (1 for a bitmap atlas, the field range for MTSDF).</param>
    /// <param name="budgetPixelsPerFrame">How many texels of new glyph images one <see cref="Generate"/> call may produce; at least one glyph is always produced when any is pending.</param>
    public GlyphAtlas(AtlasMode mode, IGlyphSource source, int pageSize = 512, int padding = 1, int budgetPixelsPerFrame = 16384)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 16);
        ArgumentOutOfRangeException.ThrowIfNegative(padding);
        ArgumentOutOfRangeException.ThrowIfLessThan(budgetPixelsPerFrame, 1);
        Mode = mode;
        _source = source;
        PageSize = pageSize;
        _padding = padding;
        _budgetPixels = budgetPixelsPerFrame;
        BytesPerPixel = mode == AtlasMode.Bitmap ? 1 : 4;
    }

    /// <summary>The atlas mode.</summary>
    public AtlasMode Mode { get; }

    /// <summary>The bytes per texel: 1 for the Baseline format r8unorm, 4 for rgba8unorm.</summary>
    public int BytesPerPixel { get; }

    /// <summary>The width and height of every page.</summary>
    public int PageSize { get; }

    /// <summary>The live pages, oldest first.</summary>
    public IReadOnlyList<AtlasPage> Pages => _pages;

    /// <summary>How many glyphs are stored.</summary>
    public int ResidentCount => _entries.Count;

    /// <summary>Every stored glyph and where it is.</summary>
    public IReadOnlyDictionary<GlyphKey, AtlasEntry> Entries => _entries;

    /// <summary>How many requested glyphs are waiting to be generated.</summary>
    public int PendingCount => _pending.Count;

    /// <summary>How many glyphs were too large for a page and were dropped (they are never retried).</summary>
    public int RejectedCount => _rejected.Count;

    /// <summary>How many pages were released over the life of the atlas.</summary>
    public int ReleasedPageCount { get; private set; }

    /// <summary>The Frame counter, advanced by <see cref="BeginFrame"/>.</summary>
    public long Frame => _frame;

    /// <summary>Starts a new Frame: glyphs looked up from now on count as used in it.</summary>
    public void BeginFrame() => _frame++;

    /// <summary>Looks a glyph up. A stored glyph marks its page as used this Frame; a missing one is queued for generation and false is returned.</summary>
    public bool TryGet(GlyphKey key, out AtlasEntry entry)
    {
        if (_entries.TryGetValue(key, out entry))
        {
            if (entry.PageId >= 0)
            {
                PageById(entry.PageId)!.LastUsedFrame = _frame;
            }

            return true;
        }

        Request(key);
        return false;
    }

    /// <summary>Queues a glyph for generation unless it is stored, queued or was rejected.</summary>
    public void Request(GlyphKey key)
    {
        if (!_entries.ContainsKey(key) && !_rejected.Contains(key) && _queued.Add(key))
        {
            _pending.Enqueue(key);
        }
    }

    /// <summary>Generates queued glyphs, oldest request first, until the per-Frame budget of texels is spent. Returns how many glyphs were stored.</summary>
    public int Generate()
    {
        var spent = 0;
        var generated = 0;
        while (_pending.Count > 0 && (generated == 0 || spent < _budgetPixels))
        {
            var key = _pending.Dequeue();
            _queued.Remove(key);
            var image = _source.Generate(key, Mode);
            spent += Math.Max(1, image.Width * image.Height);
            if (Store(key, image))
            {
                generated++;
            }
        }

        return generated;
    }

    /// <summary>Takes the texel rectangles written since the last call, one per page, for the renderer to upload.</summary>
    public List<PageUpload> TakeUploads()
    {
        var uploads = new List<PageUpload>();
        foreach (var page in _pages)
        {
            if (page.IsDirty)
            {
                uploads.Add(new PageUpload(page, page.DirtyLeft, page.DirtyTop, page.DirtyRight - page.DirtyLeft, page.DirtyBottom - page.DirtyTop));
                page.ClearDirty();
            }
        }

        return uploads;
    }

    /// <summary>Takes the ids of the pages released since the last call, so the renderer can destroy their textures.</summary>
    public List<int> TakeReleasedPageIds()
    {
        var ids = new List<int>(_releasedIds);
        _releasedIds.Clear();
        return ids;
    }

    /// <summary>
    /// The platform reported a Memory Warning (ADR 0015: releasing atlas pages is the only action text takes). Pages that no glyph lookup touched in the
    /// current Frame give their memory back and their glyphs are forgotten, to be generated again if they are needed. Returns how many pages were released.
    /// </summary>
    public int NotifyMemoryWarning()
    {
        var released = 0;
        for (var i = _pages.Count - 1; i >= 0; i--)
        {
            var page = _pages[i];
            if (page.LastUsedFrame >= _frame && page.GlyphCount > 0)
            {
                continue;
            }

            page.Release();
            _pages.RemoveAt(i);
            _releasedIds.Add(page.Id);
            released++;
        }

        if (released > 0)
        {
            var live = new HashSet<int>();
            foreach (var page in _pages)
            {
                live.Add(page.Id);
            }

            var gone = new List<GlyphKey>();
            foreach (var (key, entry) in _entries)
            {
                if (entry.PageId >= 0 && !live.Contains(entry.PageId))
                {
                    gone.Add(key);
                }
            }

            foreach (var key in gone)
            {
                _entries.Remove(key);
            }

            ReleasedPageCount += released;
        }

        return released;
    }

    private bool Store(GlyphKey key, GlyphImage image)
    {
        if (image.Width == 0 || image.Height == 0)
        {
            // A glyph that draws nothing needs no texels, only the fact that it was generated.
            _entries[key] = new AtlasEntry(-1, 0, 0, 0, 0, image.Left, image.Top);
            return true;
        }

        var cellWidth = image.Width + (2 * _padding);
        var cellHeight = image.Height + (2 * _padding);
        if (cellWidth > PageSize || cellHeight > PageSize)
        {
            _rejected.Add(key);
            return false;
        }

        AtlasPage? page = null;
        int x = 0;
        int y = 0;
        foreach (var candidate in _pages)
        {
            if (candidate.TryAllocate(cellWidth, cellHeight, out x, out y))
            {
                page = candidate;
                break;
            }
        }

        if (page is null)
        {
            page = new AtlasPage(_nextPageId++, PageSize, BytesPerPixel) { LastUsedFrame = _frame };
            _pages.Add(page);
            page.TryAllocate(cellWidth, cellHeight, out x, out y);
        }

        var left = x + _padding;
        var top = y + _padding;
        var stride = image.Width * BytesPerPixel;
        for (var row = 0; row < image.Height; row++)
        {
            Buffer.BlockCopy(image.Pixels, row * stride, page.Pixels!, (((top + row) * PageSize) + left) * BytesPerPixel, stride);
        }

        page.MarkDirty(left, top, image.Width, image.Height);
        page.GlyphCount++;
        page.LastUsedFrame = _frame;
        _entries[key] = new AtlasEntry(page.Id, left, top, image.Width, image.Height, image.Left, image.Top);
        return true;
    }

    private AtlasPage? PageById(int id)
    {
        foreach (var page in _pages)
        {
            if (page.Id == id)
            {
                return page;
            }
        }

        return null;
    }
}
