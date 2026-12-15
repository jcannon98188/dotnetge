namespace DotNetGE.Text.Fonts;

/// <summary>One lookup of a GSUB or GPOS table, with extension subtables already unwrapped.</summary>
internal sealed class Lookup
{
    public const int IgnoreBaseGlyphs = 0x02;
    public const int IgnoreLigatures = 0x04;
    public const int IgnoreMarks = 0x08;
    public const int IgnoreFlags = 0x0E;
    public const int UseMarkFilteringSet = 0x10;
    public const int MarkAttachmentTypeMask = 0xFF00;

    public Lookup(int type, int flag, int markFilteringSet, int[] subtables, int[] subtableTypes)
    {
        Type = type;
        Flag = flag;
        MarkFilteringSet = markFilteringSet;
        Subtables = subtables;
        SubtableTypes = subtableTypes;
    }

    /// <summary>The effective lookup type (the wrapped type for an extension lookup).</summary>
    public int Type { get; }

    public int Flag { get; }

    public int MarkFilteringSet { get; }

    /// <summary>Absolute offsets of the subtables.</summary>
    public int[] Subtables { get; }

    public int[] SubtableTypes { get; }

    /// <summary>The lookup flag with the mark filtering set in the high 16 bits, as the matcher consumes it.</summary>
    public uint Props => (uint)Flag | ((Flag & UseMarkFilteringSet) != 0 ? (uint)MarkFilteringSet << 16 : 0);
}

/// <summary>The shared structure of GSUB and GPOS: scripts, language systems, features and lookups.</summary>
internal sealed class LayoutTable
{
    public const int NoFeature = 0xFFFF;

    private readonly byte[] _d;
    private readonly int _scripts;
    private readonly int _features;
    private readonly int _lookups;
    private readonly Lookup?[] _cache;

    public LayoutTable(byte[] data, int offset, bool isGsub)
    {
        _d = data;
        IsGsub = isGsub;
        _scripts = offset + Be.U16(data, offset + 4);
        _features = offset + Be.U16(data, offset + 6);
        _lookups = offset + Be.U16(data, offset + 8);
        LookupCount = Be.U16(data, _lookups);
        _cache = new Lookup?[LookupCount];
    }

    public bool IsGsub { get; }

    public byte[] Data => _d;

    public int LookupCount { get; }

    public int ScriptCount => Be.U16(_d, _scripts);

    /// <summary>Finds a script by tag; returns its absolute offset, or -1.</summary>
    public int FindScript(uint tag)
    {
        var n = ScriptCount;
        for (var i = 0; i < n; i++)
        {
            var r = _scripts + 2 + i * 6;
            if (Be.U32(_d, r) == tag)
            {
                return _scripts + Be.U16(_d, r + 4);
            }
        }

        return -1;
    }

    /// <summary>Finds a language system of a script by tag; returns its absolute offset, or -1.</summary>
    public int FindLangSys(int script, uint tag)
    {
        var n = Be.U16(_d, script + 2);
        for (var i = 0; i < n; i++)
        {
            var r = script + 4 + i * 6;
            if (Be.U32(_d, r) == tag)
            {
                return script + Be.U16(_d, r + 4);
            }
        }

        return -1;
    }

    /// <summary>The default language system of a script, or -1 when it has none.</summary>
    public int DefaultLangSys(int script)
    {
        var off = Be.U16(_d, script);
        return off == 0 ? -1 : script + off;
    }

    public int RequiredFeature(int langSys) => langSys < 0 ? NoFeature : Be.U16(_d, langSys + 2);

    public int LangSysFeatureCount(int langSys) => langSys < 0 ? 0 : Be.U16(_d, langSys + 4);

    public int LangSysFeature(int langSys, int i) => Be.U16(_d, langSys + 6 + i * 2);

    public uint FeatureTag(int index) => Be.U32(_d, _features + 2 + index * 6);

    private int FeatureOffset(int index) => _features + Be.U16(_d, _features + 2 + index * 6 + 4);

    public int FeatureLookupCount(int index) => Be.U16(_d, FeatureOffset(index) + 2);

    public int FeatureLookup(int index, int i) => Be.U16(_d, FeatureOffset(index) + 4 + i * 2);

    public Lookup GetLookup(int index)
    {
        var cached = _cache[index];
        if (cached is not null)
        {
            return cached;
        }

        var l = _lookups + Be.U16(_d, _lookups + 2 + index * 2);
        var type = Be.U16(_d, l);
        var flag = Be.U16(_d, l + 2);
        var count = Be.U16(_d, l + 4);
        var markSet = (flag & Lookup.UseMarkFilteringSet) != 0 ? Be.U16(_d, l + 6 + count * 2) : 0;
        var subtables = new int[count];
        var types = new int[count];
        var extension = IsGsub ? 7 : 9;
        var effective = type;
        for (var i = 0; i < count; i++)
        {
            var s = l + Be.U16(_d, l + 6 + i * 2);
            var t = type;
            if (type == extension)
            {
                t = Be.U16(_d, s + 2);
                s += (int)Be.U32(_d, s + 4);
            }

            subtables[i] = s;
            types[i] = t;
            if (i == 0)
            {
                effective = t;
            }
        }

        var lookup = new Lookup(effective, flag, markSet, subtables, types);
        _cache[index] = lookup;
        return lookup;
    }
}
