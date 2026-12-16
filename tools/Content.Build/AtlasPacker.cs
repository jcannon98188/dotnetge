using System;
using System.Collections.Generic;

namespace DotNetGE.Content.Build;

/// <summary>Raised when an atlas cannot be built: an image that does not fit, two images with one name, a definition that does not parse. The message names the cause and what to change.</summary>
public sealed class AtlasException : Exception
{
    /// <summary>Creates the exception.</summary>
    public AtlasException(string message)
        : base(message)
    {
    }
}

/// <summary>One image to pack, under the name its sprite will have.</summary>
public sealed class AtlasImage
{
    /// <summary>Names an image.</summary>
    public AtlasImage(string name, RgbaImage image)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
        Image = image ?? throw new ArgumentNullException(nameof(image));
    }

    /// <summary>The name, unique within an atlas.</summary>
    public string Name { get; }

    /// <summary>The pixels.</summary>
    public RgbaImage Image { get; }
}

/// <summary>How the packer lays frames out (ADR 0023).</summary>
public sealed class AtlasPackOptions
{
    /// <summary>The largest page side, a power of two. No page is larger; the Baseline's <c>maxTextureDimension2D</c> is 8192. 2048 by default.</summary>
    public int MaxSize { get; set; } = 2048;

    /// <summary>The pixels kept clear (or bled into) around every frame, so filtering and mips never reach a neighbour. 2 by default.</summary>
    public int Padding { get; set; } = 2;

    /// <summary>The grid every frame's slot starts and ends on: 4 for block-compressed pages, 1 for uncompressed ones. 4 by default.</summary>
    public int Alignment { get; set; } = 4;

    /// <summary>Whether transparent borders are cut from each image and recorded as a trim offset. True by default.</summary>
    public bool Trim { get; set; } = true;

    /// <summary>Whether the padding repeats the frame's edge pixels (right for filtered art) instead of staying transparent (right for pixel art). True by default.</summary>
    public bool Bleed { get; set; } = true;
}

/// <summary>Where one image ended up: its trimmed pixels' rectangle in a page and what was cut away.</summary>
public sealed class PackedFrame
{
    internal PackedFrame(string name, int page, int x, int y, int width, int height, int trimX, int trimY, int originalWidth, int originalHeight)
    {
        Name = name;
        Page = page;
        X = x;
        Y = y;
        Width = width;
        Height = height;
        TrimX = trimX;
        TrimY = trimY;
        OriginalWidth = originalWidth;
        OriginalHeight = originalHeight;
    }

    /// <summary>The image's name.</summary>
    public string Name { get; }

    /// <summary>The index of the page that holds it.</summary>
    public int Page { get; }

    /// <summary>The left edge of its pixels in the page.</summary>
    public int X { get; }

    /// <summary>The top edge of its pixels in the page.</summary>
    public int Y { get; }

    /// <summary>The width of its (trimmed) pixels.</summary>
    public int Width { get; }

    /// <summary>The height of its (trimmed) pixels.</summary>
    public int Height { get; }

    /// <summary>How far its pixels sit from the left of the original image.</summary>
    public int TrimX { get; }

    /// <summary>How far its pixels sit from the top of the original image.</summary>
    public int TrimY { get; }

    /// <summary>The original image's width.</summary>
    public int OriginalWidth { get; }

    /// <summary>The original image's height.</summary>
    public int OriginalHeight { get; }
}

/// <summary>The pages and frames of a packed atlas. The frames are in ordinal order of their names.</summary>
public sealed class PackedAtlas
{
    internal PackedAtlas(IReadOnlyList<RgbaImage> pages, IReadOnlyList<PackedFrame> frames)
    {
        Pages = pages;
        Frames = frames;
    }

    /// <summary>The page images (the top mip level), each a power of two on each side.</summary>
    public IReadOnlyList<RgbaImage> Pages { get; }

    /// <summary>The frames, ordered by name.</summary>
    public IReadOnlyList<PackedFrame> Frames { get; }
}

/// <summary>
/// Packs images into pages (ADR 0023). The packer is a pure function of its inputs: the same images give the same pages whatever order they arrive in, because the order
/// it packs in comes from sizes and names only. It uses MaxRects (best short side fit), puts each frame's slot (its pixels plus padding all round, rounded up to the
/// block grid) wholly inside one page, starts a new page when the last one is full and trims every page to the power of two that holds what is on it. A frame is never
/// rotated.
/// </summary>
public static class AtlasPacker
{
    /// <summary>The smallest side of a page: one block, a multiple of every alignment the packer uses.</summary>
    private const int MinimumPageSide = 4;

    /// <summary>Packs <paramref name="images"/>.</summary>
    /// <exception cref="AtlasException">Two images share a name, an option is out of range, or an image does not fit in one page.</exception>
    public static PackedAtlas Pack(IReadOnlyList<AtlasImage> images, AtlasPackOptions options)
    {
        if (images is null)
        {
            throw new ArgumentNullException(nameof(images));
        }

        if (options is null)
        {
            throw new ArgumentNullException(nameof(options));
        }

        CheckOptions(options);
        var items = Prepare(images, options);
        var pages = new List<PageBin>();
        foreach (var item in items)
        {
            Placement? placed = null;
            foreach (var page in pages)
            {
                placed = page.TryPlace(item);
                if (placed is not null)
                {
                    break;
                }
            }

            if (placed is null)
            {
                var page = new PageBin(pages.Count, options.MaxSize);
                pages.Add(page);
                placed = page.TryPlace(item) ?? throw new AtlasException("The image '" + item.Name + "' needs a " + item.SlotWidth + "x" + item.SlotHeight + " slot and does not fit an empty " + options.MaxSize + " page.");
            }
        }

        var pageImages = new List<RgbaImage>();
        foreach (var page in pages)
        {
            var width = PowerOfTwoAtLeast(Math.Max(page.UsedWidth, MinimumPageSide));
            var height = PowerOfTwoAtLeast(Math.Max(page.UsedHeight, MinimumPageSide));
            var pixels = new byte[width * height * 4];
            foreach (var placement in page.Placements)
            {
                Draw(pixels, width, placement, options);
            }

            pageImages.Add(new RgbaImage(width, height, pixels));
        }

        var frames = new List<PackedFrame>();
        foreach (var page in pages)
        {
            foreach (var placement in page.Placements)
            {
                var item = placement.Item;
                frames.Add(new PackedFrame(item.Name, page.Index, placement.X + options.Padding, placement.Y + options.Padding, item.Width, item.Height, item.TrimX, item.TrimY, item.Source.Width, item.Source.Height));
            }
        }

        frames.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        return new PackedAtlas(pageImages, frames);
    }

    private static void CheckOptions(AtlasPackOptions options)
    {
        if (options.MaxSize < MinimumPageSide || (options.MaxSize & (options.MaxSize - 1)) != 0)
        {
            throw new AtlasException("The page size limit " + options.MaxSize + " must be a power of two of at least " + MinimumPageSide + ".");
        }

        if (options.Padding < 0)
        {
            throw new AtlasException("The padding " + options.Padding + " cannot be negative.");
        }

        if (options.Alignment < 1 || options.MaxSize % options.Alignment != 0)
        {
            throw new AtlasException("The alignment " + options.Alignment + " must be at least 1 and divide the page size limit " + options.MaxSize + ".");
        }
    }

    private static List<Item> Prepare(IReadOnlyList<AtlasImage> images, AtlasPackOptions options)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var items = new List<Item>(images.Count);
        foreach (var input in images)
        {
            if (!names.Add(input.Name))
            {
                throw new AtlasException("More than one image is called '" + input.Name + "'; the name of a sprite is the path of its image without the extension, so two images with one name clash.");
            }

            var item = new Item(input.Name, input.Image, options);
            if (item.SlotWidth > options.MaxSize || item.SlotHeight > options.MaxSize)
            {
                throw new AtlasException(
                    "The image '" + input.Name + "' is " + input.Image.Width + "x" + input.Image.Height + " (" + item.Width + "x" + item.Height + " after trimming, " + options.Padding + " padding all round) and does not fit a page of " +
                    options.MaxSize + "x" + options.MaxSize + "; make it smaller or raise the atlas's maxSize.");
            }

            items.Add(item);
        }

        items.Sort(Compare);
        return items;
    }

    private static int Compare(Item a, Item b)
    {
        var byLongSide = Math.Max(b.SlotWidth, b.SlotHeight).CompareTo(Math.Max(a.SlotWidth, a.SlotHeight));
        if (byLongSide != 0)
        {
            return byLongSide;
        }

        var byHeight = b.SlotHeight.CompareTo(a.SlotHeight);
        if (byHeight != 0)
        {
            return byHeight;
        }

        var byWidth = b.SlotWidth.CompareTo(a.SlotWidth);
        return byWidth != 0 ? byWidth : string.CompareOrdinal(a.Name, b.Name);
    }

    private static int PowerOfTwoAtLeast(int value)
    {
        var result = 1;
        while (result < value)
        {
            result <<= 1;
        }

        return result;
    }

    private static int RoundUp(int value, int multiple) => ((value + multiple - 1) / multiple) * multiple;

    /// <summary>Copies a frame's pixels into its page and fills the padding around it: with the edge pixels when bleeding, otherwise left transparent.</summary>
    private static void Draw(byte[] page, int pageWidth, Placement placement, AtlasPackOptions options)
    {
        var item = placement.Item;
        var originX = placement.X + options.Padding;
        var originY = placement.Y + options.Padding;
        var bleed = options.Bleed ? options.Padding : 0;
        for (var y = -bleed; y < item.Height + bleed; y++)
        {
            var sourceY = Math.Min(Math.Max(y, 0), item.Height - 1) + item.TrimY;
            for (var x = -bleed; x < item.Width + bleed; x++)
            {
                var sourceX = Math.Min(Math.Max(x, 0), item.Width - 1) + item.TrimX;
                var from = ((sourceY * item.Source.Width) + sourceX) * 4;
                var to = (((originY + y) * pageWidth) + originX + x) * 4;
                Buffer.BlockCopy(item.Source.Pixels, from, page, to, 4);
            }
        }
    }

    private sealed class Item
    {
        public Item(string name, RgbaImage source, AtlasPackOptions options)
        {
            Name = name;
            Source = source;
            var left = 0;
            var top = 0;
            var right = source.Width;
            var bottom = source.Height;
            if (options.Trim)
            {
                OpaqueBounds(source, out left, out top, out right, out bottom);
            }

            TrimX = left;
            TrimY = top;
            Width = right - left;
            Height = bottom - top;
            SlotWidth = RoundUp(Width + (2 * options.Padding), options.Alignment);
            SlotHeight = RoundUp(Height + (2 * options.Padding), options.Alignment);
        }

        public string Name { get; }

        public RgbaImage Source { get; }

        public int TrimX { get; }

        public int TrimY { get; }

        public int Width { get; }

        public int Height { get; }

        public int SlotWidth { get; }

        public int SlotHeight { get; }

        /// <summary>The smallest rectangle holding every pixel with any alpha; one transparent pixel for an image with none, so a frame always has a size.</summary>
        private static void OpaqueBounds(RgbaImage image, out int left, out int top, out int right, out int bottom)
        {
            left = image.Width;
            top = image.Height;
            right = 0;
            bottom = 0;
            for (var y = 0; y < image.Height; y++)
            {
                for (var x = 0; x < image.Width; x++)
                {
                    if (image.Pixels[(((y * image.Width) + x) * 4) + 3] == 0)
                    {
                        continue;
                    }

                    left = Math.Min(left, x);
                    top = Math.Min(top, y);
                    right = Math.Max(right, x + 1);
                    bottom = Math.Max(bottom, y + 1);
                }
            }

            if (right <= left || bottom <= top)
            {
                left = 0;
                top = 0;
                right = 1;
                bottom = 1;
            }
        }
    }

    private sealed class Placement
    {
        public Placement(Item item, int x, int y)
        {
            Item = item;
            X = x;
            Y = y;
        }

        public Item Item { get; }

        public int X { get; }

        public int Y { get; }
    }

    private struct Rect
    {
        public int X;
        public int Y;
        public int Width;
        public int Height;

        public Rect(int x, int y, int width, int height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        public readonly bool Intersects(Rect other) =>
            X < other.X + other.Width && other.X < X + Width && Y < other.Y + other.Height && other.Y < Y + Height;

        public readonly bool Contains(Rect other) =>
            other.X >= X && other.Y >= Y && other.X + other.Width <= X + Width && other.Y + other.Height <= Y + Height;
    }

    /// <summary>One page being filled: the MaxRects free list over a square of the size limit.</summary>
    private sealed class PageBin
    {
        private readonly List<Rect> _free = new List<Rect>();

        public PageBin(int index, int size)
        {
            Index = index;
            _free.Add(new Rect(0, 0, size, size));
        }

        public int Index { get; }

        public List<Placement> Placements { get; } = new List<Placement>();

        public int UsedWidth { get; private set; }

        public int UsedHeight { get; private set; }

        public Placement? TryPlace(Item item)
        {
            var best = -1;
            var bestShort = int.MaxValue;
            var bestLong = int.MaxValue;
            for (var i = 0; i < _free.Count; i++)
            {
                var free = _free[i];
                if (free.Width < item.SlotWidth || free.Height < item.SlotHeight)
                {
                    continue;
                }

                var leftoverX = free.Width - item.SlotWidth;
                var leftoverY = free.Height - item.SlotHeight;
                var shortSide = Math.Min(leftoverX, leftoverY);
                var longSide = Math.Max(leftoverX, leftoverY);
                if (shortSide < bestShort || (shortSide == bestShort && longSide < bestLong))
                {
                    best = i;
                    bestShort = shortSide;
                    bestLong = longSide;
                }
            }

            if (best < 0)
            {
                return null;
            }

            var slot = new Rect(_free[best].X, _free[best].Y, item.SlotWidth, item.SlotHeight);
            Split(slot);
            Prune();
            var placement = new Placement(item, slot.X, slot.Y);
            Placements.Add(placement);
            UsedWidth = Math.Max(UsedWidth, slot.X + slot.Width);
            UsedHeight = Math.Max(UsedHeight, slot.Y + slot.Height);
            return placement;
        }

        /// <summary>Removes the part of every free rectangle that the new slot covers, keeping the up to four maximal pieces left over.</summary>
        private void Split(Rect used)
        {
            var count = _free.Count;
            for (var i = 0; i < count; i++)
            {
                var free = _free[i];
                if (!free.Intersects(used))
                {
                    continue;
                }

                if (used.X > free.X)
                {
                    _free.Add(new Rect(free.X, free.Y, used.X - free.X, free.Height));
                }

                if (used.X + used.Width < free.X + free.Width)
                {
                    _free.Add(new Rect(used.X + used.Width, free.Y, free.X + free.Width - (used.X + used.Width), free.Height));
                }

                if (used.Y > free.Y)
                {
                    _free.Add(new Rect(free.X, free.Y, free.Width, used.Y - free.Y));
                }

                if (used.Y + used.Height < free.Y + free.Height)
                {
                    _free.Add(new Rect(free.X, used.Y + used.Height, free.Width, free.Y + free.Height - (used.Y + used.Height)));
                }

                _free[i] = new Rect(0, 0, 0, 0);
            }

            _free.RemoveAll(rect => rect.Width == 0 || rect.Height == 0);
        }

        /// <summary>Drops every free rectangle that lies wholly inside another.</summary>
        private void Prune()
        {
            for (var i = 0; i < _free.Count; i++)
            {
                for (var j = i + 1; j < _free.Count; j++)
                {
                    if (_free[i].Contains(_free[j]))
                    {
                        _free.RemoveAt(j);
                        j--;
                    }
                    else if (_free[j].Contains(_free[i]))
                    {
                        _free.RemoveAt(i);
                        i--;
                        break;
                    }
                }
            }
        }
    }
}
