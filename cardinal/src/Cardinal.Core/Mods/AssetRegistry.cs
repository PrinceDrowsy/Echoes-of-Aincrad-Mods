using System.Text;

namespace Cardinal.Mods;

/// <summary>
/// The game's AssetRegistry.bin. A cooked game never scans its folders, so this little index is the only way it finds
/// primary assets (towns, worlds, quests). I only read the layout this game ships: version 17, text-first tag store. The
/// parts an addition touches go into lists and the rest stays exactly as stored, so an unchanged file writes back byte for byte.
/// </summary>
public sealed class AssetRegistry
{
    public const string File = "EchoesofAincrad/AssetRegistry.bin";

    const int SupportedVersion = 17;
    const uint TextFirstMagic = 0x12345679u, EndMagic = 0x87654321u, NumberedBit = 0x80000000u;
    // A value ID keeps its type in the low 3 bits and its index into that type's list above them.
    const uint NumberlessNameValue = 2, NameValue = 3;

    readonly record struct Name(uint Index, uint Number);

    sealed record Asset(Name PackagePath, Name ClassPackage, Name ClassName, Name PackageName, Name AssetName, ulong TagMap, byte[] Rest);

    byte[] header = [];
    ulong hashVersion;
    readonly List<string> names = [];
    readonly List<bool> wide = [];
    readonly List<ulong> hashes = [];
    readonly Dictionary<string, int> nameIndex = [];

    uint storeMagic;
    readonly int[] counts = new int[11];
    byte[] texts = [];
    readonly List<uint> numberlessNames = [];
    readonly List<Name> storeNames = [];
    byte[] exportPathsToStrings = [];
    readonly List<(uint Key, uint Value)> numberlessPairs = [];
    byte[] numberedPairs = [];

    readonly List<Asset> assets = [];
    readonly Dictionary<string, int> assetIndex = [];
    byte[] tail = [];

    public int Count => assets.Count;

    public bool Contains(string package) => assetIndex.ContainsKey(package);

    /// <summary>
    /// Finds an asset by name, such as AvatarParts_Mace_00038, in any folder, or null. The game only ever asks what a primary
    /// asset is called, and the registry quietly lists DLC the player doesn't own, so that name is taken either way ( ˘ω˘ )
    /// </summary>
    public string? Named(string name)
    {
        var (plain, number) = Split(name);
        if (!nameIndex.TryGetValue(plain, out var index))
            return null;
        var wanted = new Name((uint)index, number);
        return assetIndex.FirstOrDefault(p => assets[p.Value].AssetName == wanted).Key;
    }

    /// <summary>Every package whose asset's class name passes the test, such as every kind of Blueprint, by package path.</summary>
    public IEnumerable<string> OfClass(Func<string, bool> className) =>
        assetIndex.Where(p => className(Text(assets[p.Value].ClassName))).Select(p => p.Key);

    /// <summary>
    /// Adds an entry for package (such as /Game/ROD/DataAssets/Town/Town_011), cloned from an existing one: it keeps that
    /// asset's class, tags and chunk, and only takes its own name as its PrimaryAssetName.
    /// </summary>
    public void AddCopy(string from, string package)
    {
        if (!assetIndex.TryGetValue(from, out var index))
            throw new EditException($"The game has no asset {from} to copy.");
        if (Contains(package))
            throw new EditException($"The game already has an asset {package}.");
        var name = package[(package.LastIndexOf('/') + 1)..];
        if (Named(name) is { } other)
            throw new EditException($"The game already has an asset named {name}, {other}, which it would load instead.");
        var source = assets[index];
        var assetName = Add(name);
        // Scripts and plenty else have no tags at all: a zero handle, and the copy has none either.
        if (source.TagMap == 0)
        {
            assetIndex[package] = assets.Count;
            assets.Add(source with { PackageName = Add(package), AssetName = assetName });
            return;
        }
        // Every map this game ships has numberless keys, so the handle packs it all: the top bit, then the pair count and first pair.
        if (source.TagMap >> 63 == 0)
            throw new EditException($"{from} keeps its tags in a way Cardinal can't copy yet.");
        var count = (int)((source.TagMap >> 32) & 0xFFFF);
        var begin = (int)(uint)source.TagMap;

        var pairs = numberlessPairs.GetRange(begin, count).Select(pair =>
        {
            if (names[(int)pair.Key] != "PrimaryAssetName")
                return pair;
            if ((pair.Value & 7) is not (NumberlessNameValue or NameValue))
                throw new EditException($"{from}'s PrimaryAssetName isn't stored as a name.");
            // A numbered name like QST_Free_20061 won't fit the numberless list, so it goes in as a full name.
            if (assetName.Number == 0)
            {
                numberlessNames.Add(assetName.Index);
                return (pair.Key, ((uint)(numberlessNames.Count - 1) << 3) | NumberlessNameValue);
            }
            storeNames.Add(assetName);
            return (pair.Key, ((uint)(storeNames.Count - 1) << 3) | NameValue);
        }).ToList();
        var first = numberlessPairs.Count;
        numberlessPairs.AddRange(pairs);

        assetIndex[package] = assets.Count;
        assets.Add(source with
        {
            PackageName = Add(package),
            AssetName = assetName,
            TagMap = (1UL << 63) | ((ulong)count << 32) | (uint)first,
        });
    }

    // The engine snips a trailing _123 off into the name's number, stored plus one (of course it is), so QST_Free_20061
    // is QST_Free with number 20062. Town_011 stays whole: its leading zero saves it.
    Name Add(string text)
    {
        var (plain, number) = Split(text);
        if (!nameIndex.TryGetValue(plain, out var index))
        {
            nameIndex[plain] = index = names.Count;
            names.Add(plain);
            wide.Add(plain.Any(c => c > 0x7F));
            hashes.Add(NameHash(plain));
        }
        return new Name((uint)index, number);
    }

    internal static (string Plain, uint Number) Split(string text)
    {
        var digits = 0;
        while (digits < text.Length && char.IsAsciiDigit(text[^(digits + 1)]))
            digits++;
        if (digits == 0 || digits == text.Length || digits > 10 || text[^(digits + 1)] != '_' || (digits > 1 && text[^digits] == '0')
            || !long.TryParse(text.AsSpan(text.Length - digits), out var value) || value >= int.MaxValue)
            return (text, 0);
        return (text[..^(digits + 1)], (uint)value + 1);
    }

    // The engine's FNameHash, to the bit: CityHash64 of the name with only ASCII lower-cased, as single bytes or UTF-16 like the name.
    internal static ulong NameHash(string text)
    {
        var lower = string.Create(text.Length, text, (span, s) =>
        {
            for (var i = 0; i < s.Length; i++)
                span[i] = s[i] < 0x80 ? char.ToLowerInvariant(s[i]) : s[i];
        });
        return CUE4Parse.Utils.CityHash.CityHash64(lower.Any(c => c > 0x7F) ? Encoding.Unicode.GetBytes(lower) : Encoding.Latin1.GetBytes(lower));
    }

    internal bool HashesMatch() => names.Select((n, i) => NameHash(n) == hashes[i]).All(x => x);

    public static AssetRegistry Read(byte[] data)
    {
        var r = new AssetRegistry();
        using var reader = new BinaryReader(new MemoryStream(data));
        // A version GUID, the version, and bFilterEditorOnlyData stored as 4 bytes.
        r.header = reader.ReadBytes(24);
        var version = BitConverter.ToInt32(r.header, 16);
        if (version != SupportedVersion)
            throw new InvalidDataException($"This AssetRegistry.bin is version {version}; Cardinal reads version {SupportedVersion}.");

        var nameCount = reader.ReadInt32();
        reader.ReadUInt32(); // total string bytes, recounted on write
        r.hashVersion = reader.ReadUInt64();
        for (var i = 0; i < nameCount; i++)
            r.hashes.Add(reader.ReadUInt64());
        var lengths = new int[nameCount];
        for (var i = 0; i < nameCount; i++)
        {
            var high = reader.ReadByte();
            r.wide.Add((high & 0x80) != 0);
            lengths[i] = ((high & 0x7F) << 8) | reader.ReadByte();
        }
        for (var i = 0; i < nameCount; i++)
        {
            var text = r.wide[i] ? Encoding.Unicode.GetString(reader.ReadBytes(lengths[i] * 2)) : Encoding.Latin1.GetString(reader.ReadBytes(lengths[i]));
            r.names.Add(text);
            r.nameIndex.TryAdd(text, i);
        }

        r.storeMagic = reader.ReadUInt32();
        if (r.storeMagic != TextFirstMagic)
            throw new InvalidDataException("This AssetRegistry.bin's tag store isn't in the layout Cardinal reads.");
        for (var i = 0; i < r.counts.Length; i++)
            r.counts[i] = reader.ReadInt32();
        var start = reader.BaseStream.Position;
        reader.ReadUInt32(); // the texts' byte size
        for (var i = 0; i < r.counts[4]; i++)
            SkipString(reader);
        r.texts = data[(int)start..(int)reader.BaseStream.Position];
        for (var i = 0; i < r.counts[0]; i++)
            r.numberlessNames.Add(reader.ReadUInt32());
        for (var i = 0; i < r.counts[1]; i++)
            r.storeNames.Add(ReadName(reader));
        start = reader.BaseStream.Position;
        reader.BaseStream.Position += r.counts[2] * 16L; // numberless export paths: four name indices each
        for (var i = 0; i < r.counts[3] * 4; i++)
            SkipName(reader); // export paths: class package, class, object, package
        reader.BaseStream.Position += r.counts[5] * 4L + r.counts[6] * 4L + r.counts[7] + r.counts[8] * 2L;
        r.exportPathsToStrings = data[(int)start..(int)reader.BaseStream.Position];
        for (var i = 0; i < r.counts[9]; i++)
            r.numberlessPairs.Add((reader.ReadUInt32(), reader.ReadUInt32()));
        start = reader.BaseStream.Position;
        for (var i = 0; i < r.counts[10]; i++)
        {
            SkipName(reader);
            reader.ReadUInt32();
        }
        r.numberedPairs = data[(int)start..(int)reader.BaseStream.Position];
        if (reader.ReadUInt32() != EndMagic)
            throw new InvalidDataException("This AssetRegistry.bin's tag store doesn't end where expected.");

        var assetCount = reader.ReadInt32();
        for (var i = 0; i < assetCount; i++)
        {
            var path = ReadName(reader);
            var classPackage = ReadName(reader);
            var className = ReadName(reader);
            var package = ReadName(reader);
            var asset = ReadName(reader);
            var tags = reader.ReadUInt64();
            start = reader.BaseStream.Position;
            var bundles = reader.ReadInt32();
            for (var b = 0; b < bundles; b++)
            {
                SkipName(reader);
                var paths = reader.ReadInt32();
                for (var p = 0; p < paths; p++)
                {
                    SkipName(reader);
                    SkipName(reader);
                    SkipString(reader);
                }
            }
            var chunks = reader.ReadInt32();
            reader.BaseStream.Position += chunks * 4L + 4; // chunk IDs, then package flags
            r.assetIndex.TryAdd(r.Text(package), r.assets.Count);
            r.assets.Add(new Asset(path, classPackage, className, package, asset, tags, data[(int)start..(int)reader.BaseStream.Position]));
        }
        // The dependency section and package data: both empty in this game's file, and an addition doesn't care about either.
        r.tail = data[(int)reader.BaseStream.Position..];
        return r;
    }

    public byte[] Write()
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write(header);
        w.Write(names.Count);
        w.Write((uint)names.Select((n, i) => wide[i] ? n.Length * 2 : n.Length).Sum());
        w.Write(hashVersion);
        hashes.ForEach(w.Write);
        for (var i = 0; i < names.Count; i++)
        {
            w.Write((byte)((wide[i] ? 0x80 : 0) | (names[i].Length >> 8)));
            w.Write((byte)names[i].Length);
        }
        for (var i = 0; i < names.Count; i++)
            w.Write(wide[i] ? Encoding.Unicode.GetBytes(names[i]) : Encoding.Latin1.GetBytes(names[i]));

        w.Write(storeMagic);
        counts[0] = numberlessNames.Count;
        counts[1] = storeNames.Count;
        counts[9] = numberlessPairs.Count;
        foreach (var count in counts)
            w.Write(count);
        w.Write(texts);
        numberlessNames.ForEach(w.Write);
        foreach (var name in storeNames)
            WriteName(w, name);
        w.Write(exportPathsToStrings);
        foreach (var (key, value) in numberlessPairs)
        {
            w.Write(key);
            w.Write(value);
        }
        w.Write(numberedPairs);
        w.Write(EndMagic);

        w.Write(assets.Count);
        foreach (var a in assets)
        {
            foreach (var name in new[] { a.PackagePath, a.ClassPackage, a.ClassName, a.PackageName, a.AssetName })
                WriteName(w, name);
            w.Write(a.TagMap);
            w.Write(a.Rest);
        }
        w.Write(tail);
        return stream.ToArray();
    }

    string Text(Name name) => name.Number == 0 ? names[(int)name.Index] : $"{names[(int)name.Index]}_{name.Number - 1}";

    static Name ReadName(BinaryReader reader)
    {
        var index = reader.ReadUInt32();
        return (index & NumberedBit) != 0 ? new Name(index & ~NumberedBit, reader.ReadUInt32()) : new Name(index, 0);
    }

    static void WriteName(BinaryWriter writer, Name name)
    {
        if (name.Number == 0)
            writer.Write(name.Index);
        else
        {
            writer.Write(name.Index | NumberedBit);
            writer.Write(name.Number);
        }
    }

    static void SkipName(BinaryReader reader)
    {
        if ((reader.ReadUInt32() & NumberedBit) != 0)
            reader.ReadUInt32();
    }

    // An FString: a positive length counts single bytes, a negative one UTF-16 characters.
    static void SkipString(BinaryReader reader)
    {
        var length = reader.ReadInt32();
        reader.BaseStream.Position += length < 0 ? -length * 2L : length;
    }
}
