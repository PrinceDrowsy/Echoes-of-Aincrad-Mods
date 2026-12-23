using System.Globalization;
using Cardinal.Tables;
using UAssetAPI;
using UAssetAPI.ExportTypes;
using UAssetAPI.PropertyTypes.Objects;
using UAssetAPI.PropertyTypes.Structs;
using UAssetAPI.UnrealTypes;
using UAssetAPI.Unversioned;

namespace Cardinal.Mods;

/// <summary>
/// A game asset loaded with UAssetAPI, so its values can be changed and written back.
/// CUE4Parse does all the reading for browsing; this side only wakes up for the files a mod actually edits.
/// </summary>
public sealed class EditableAsset
{
    readonly UAsset asset;

    /// <summary>Why this asset can't be edited, or null when it can.</summary>
    public string? Problem { get; }

    public string File { get; }

    /// <summary>
    /// The class of the object a package holds, or null when there's no such package, for object fields to point at.
    /// The builder knows the game and the project's copies; unset, anything goes.
    /// </summary>
    public Func<string, (string Package, string Name)?>? ClassOf { get; set; }

    /// <summary>
    /// For a Blueprint step kind the mappings don't list, such as FlowNode_Choice_C: its package and the nearest native
    /// class up its family, whose fields it has. Unset, such steps can only be copies of ones already in the graph.
    /// </summary>
    public Func<string, (string Package, string Native)?>? BlueprintKind { get; set; }

    // Each Blueprint class met while loading, and the class it extends, so a Blueprint's defaults can be read through
    // the nearest class the mappings know.
    readonly Dictionary<string, string> parents;

    CurveRows? curves;

    internal EditableAsset(string file, UAsset asset, string? problem, Dictionary<string, string>? parents = null)
    {
        File = file;
        this.asset = asset;
        Problem = problem;
        this.parents = parents ?? [];
    }

    static void Parents(UAsset asset, Dictionary<string, string> into)
    {
        foreach (var cls in asset.Exports.OfType<ClassExport>().Where(c => c.SuperIndex.IsImport()))
            into[cls.ObjectName.ToString()] = cls.SuperIndex.ToImport(asset).ObjectName.ToString();
    }

    /// <summary>
    /// Extracts the unmodded asset with retoc and parses it. A file UAssetAPI can't decode comes back read-only instead
    /// of blowing up. With over, a file an installed mod replaces comes from that mod's copy, as the game would load it.
    /// </summary>
    public static EditableAsset Load(Settings settings, Usmap mappings, string file, ModConflicts? over = null)
    {
        var work = WorkFolder();
        string Extract(string wanted) => Installed(settings, over, wanted) is { } container
            ? Retoc.ExtractFrom(settings, container, wanted, work)
            : Retoc.Extract(settings, wanted, work);
        try
        {
            var path = Extract(file);
            var asset = new UAsset(path, EngineVersion.VER_UE5_3, mappings);
            // The mappings only know native classes. For a Blueprint's fields, UAssetAPI peeks at the Blueprint's own
            // package when it sits beside the asset, and conversation steps can't live without that.
            // A Blueprint's own defaults (a potion's effect) need every Blueprint it grows from, all the way up the family.
            var blueprints = new Queue<string>(asset.Exports.OfType<RawExport>().Select(e => BlueprintPackage(asset, e.ClassIndex)).OfType<string>().Distinct());
            var fetched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var parents = new Dictionary<string, string>();
            Parents(asset, parents);
            while (blueprints.TryDequeue(out var package))
            {
                if (!fetched.Add(package))
                    continue;
                var parent = new UAsset(Extract(Game.ContentRoot + package["/Game/".Length..] + ".uasset"), EngineVersion.VER_UE5_3, mappings);
                Parents(parent, parents);
                foreach (var grand in parent.Exports.OfType<ClassExport>().Select(c => BlueprintPackage(parent, c.SuperIndex)).OfType<string>())
                    blueprints.Enqueue(grand);
            }
            if (fetched.Count > 0)
                asset = new UAsset(path, EngineVersion.VER_UE5_3, mappings);
            // An export UAssetAPI can't decode goes back byte for byte, untouched, so it only blocks changes made inside it.
            // Change checks its own step instead.
            var raw = asset.Exports.OfType<RawExport>().FirstOrDefault();
            return new EditableAsset(file, asset, raw is null
                ? null
                : $"Cardinal can't decode {Path.GetFileName(file)} with the current mappings, so it's read-only. " +
                  "Mappings made for your exact game version (Cardinal Mappings writes them) may fix this.", parents);
        }
        finally
        {
            Directory.Delete(work, true);
        }
    }

    /// <summary>A copy's source, loaded and reborn under the copy's path, so the project can change its steps and lists like the game's own.</summary>
    public static EditableAsset Copy(Settings settings, Usmap mappings, AssetCopy copy, ModConflicts? over = null)
    {
        var source = Load(settings, mappings, AssetCopier.File(copy.From), over);
        AssetCopier.Rename(source.asset, copy);
        return new EditableAsset(AssetCopier.File(copy.Package), source.asset, source.Problem, source.parents);
    }

    // The container of the installed mod whose copy of a file the game loads, or null when that's the game's own.
    static string? Installed(Settings settings, ModConflicts? over, string file) =>
        over?.Owners(Path.ChangeExtension(file, null).Replace('\\', '/')) switch
        {
            null or { Winner.Installed: false } => null,
            { Winner: null } owners => throw new EditException($"{string.Join(" and ", owners.Holders.TakeWhile(h => h.Order == owners.Holders[0].Order))} both replace {file} at the same priority, so nobody can say which one the game loads. Give one a higher priority."),
            { Winner: var winner } when System.IO.File.Exists(Path.Combine(settings.PaksFolder!, winner.Name + ".utoc")) => Path.Combine(settings.PaksFolder!, winner.Name + ".utoc"),
            { Winner: var winner } => throw new EditException($"{winner.Name} replaces {file} in an old-style .pak, which Cardinal can't build on top of yet."),
        };

    // The package of the Blueprint class an index names. Defaults whose class sits beside them in the same package take
    // their fields from the class it extends, so that's the one to fetch.
    static string? BlueprintPackage(UAsset asset, FPackageIndex index) =>
        (index.IsExport() && index.ToExport(asset) is ClassExport own ? own.SuperIndex : index) is var cls
        && cls.IsImport() && cls.ToImport(asset) is { ClassName.Value.Value: "BlueprintGeneratedClass" } import
        && import.OuterIndex.IsImport() && import.OuterIndex.ToImport(asset).ObjectName.ToString() is { } package
        && package.StartsWith("/Game/")
            ? package
            : null;

    public static string WorkFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "Cardinal", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    /// <summary>Checks that an edit fits the field it targets without changing anything. Returns why not, or null.</summary>
    public string? Check(EditTarget target, ModEdit edit)
    {
        try
        {
            Set(target, edit, false);
            return null;
        }
        catch (EditException e)
        {
            return e.Message;
        }
    }

    public void Apply(EditTarget target, ModEdit edit) => Set(target, edit, true);

    public void Write(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        curves?.Store();
        asset.Write(path);
    }

    void Set(EditTarget target, ModEdit edit, bool commit)
    {
        if (Problem is not null)
            throw new EditException(Problem);
        SetField(RowFields(target, edit.Row), edit.Field, edit.Value, commit);
    }

    void SetField(List<PropertyData> fields, string field, string value, bool commit) =>
        SetValue(Find(fields, field), value, commit);

    // A path walks groups of fields by name, lists by index and maps by key, as in RewardParams[1].RewardLotParams[0].Weight
    // or ProgressConditionMap[Defeat].Num: the same paths Used by, Game updates and asset show print.
    static PropertyData Find(List<PropertyData> fields, string field)
    {
        var parts = field.Split('.');
        PropertyData? property = null;
        for (var i = 0; i < parts.Length; i++)
        {
            var (name, key) = Part(parts[i]);
            property = fields.FirstOrDefault(p => p.Name.ToString() == name)
                       ?? throw new EditException($"{field} isn't stored here. Fields left at their default value can't be edited yet.");
            if (key is not null)
                property = property switch
                {
                    MapPropertyData map => map.Value.FirstOrDefault(e => KeyText(e.Key) == key).Value
                                           ?? throw new EditException($"{field} can't be edited: {name} has no entry {key}."),
                    ArrayPropertyData list when int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var at) =>
                        at < list.Value.Length ? list.Value[at]
                            : throw new EditException($"{field} can't be edited: {name} has {list.Value.Length} entries, so there's no [{at}]."),
                    ArrayPropertyData => throw new EditException($"{parts[i]} needs a whole number between the brackets, as in ItemLotParams[0]."),
                    _ => throw new EditException($"{field} can't be edited: {name} isn't a list or a map."),
                };
            if (i < parts.Length - 1)
                fields = property is StructPropertyData nested
                    ? Fields(nested)
                    : throw new EditException($"{field} can't be edited: {parts[i]} isn't a plain group of fields.");
        }
        return property!;
    }

    // A curve key is saved natively, so its struct holds one value that holds the fields.
    static List<PropertyData> Fields(StructPropertyData group) =>
        group.Value is [SimpleCurveKeyPropertyData key] ? key.Value : group.Value;

    static (string Name, string? Key) Part(string part)
    {
        var open = part.IndexOf('[');
        return open < 0 || !part.EndsWith(']') ? (part, null) : (part[..open], part[(open + 1)..^1]);
    }

    /// <summary>Checks that a row can be added without changing anything. Returns why not, or null.</summary>
    public string? Check(EditTarget target, RowAddition row)
    {
        try
        {
            Add(target, row, false);
            return null;
        }
        catch (EditException e)
        {
            return e.Message;
        }
    }

    public void Apply(EditTarget target, RowAddition row) => Add(target, row, true);

    // A deep copy of From wearing its own key, so every field the game leaves at its default stays that way too.
    void Add(EditTarget target, RowAddition row, bool commit)
    {
        if (Problem is not null)
            throw new EditException(Problem);
        if (target.Map is null)
        {
            var rows = Rows();
            if (rows.Any(r => r.Name.ToString() == row.Key))
                throw new EditException($"The game already has a row {row.Key}.");
            var copy = Copy(rows.FirstOrDefault(r => r.Name.ToString() == row.From)
                            ?? throw new EditException($"There's no row {row.From} to copy."));
            copy.Name = Name(row.Key);
            foreach (var (field, text) in row.Fields)
                SetField(copy.Value, field, text, true);
            if (commit)
                rows.Add(copy);
            return;
        }

        var map = Map(target);
        if (map.Value.Keys.Any(k => KeyText(k) == row.Key))
            throw new EditException($"The game already has a row {row.Key}.");
        var (fromKey, fromValue) = map.Value.FirstOrDefault(e => KeyText(e.Key) == row.From);
        if (fromKey is null)
            throw new EditException($"There's no row {row.From} to copy.");
        if (fromValue is not StructPropertyData entry)
            throw new EditException($"Row {row.From} isn't a group of fields.");
        var key = (PropertyData)fromKey.Clone();
        SetValue(key, row.Key, true);
        var value = Copy(entry);
        foreach (var (field, text) in row.Fields)
            SetField(value.Value, field, text, true);
        if (commit)
            map.Value.Add(key, value);
    }

    /// <summary>Checks that an entry can be added to a row's list without changing anything. Returns why not, or null.</summary>
    public string? Check(EditTarget target, ListEntry entry)
    {
        try
        {
            Add(target, entry, false);
            return null;
        }
        catch (EditException e)
        {
            return e.Message;
        }
    }

    public void Apply(EditTarget target, ListEntry entry) => Add(target, entry, true);

    /// <summary>Checks that an entry can be added to a list in the asset's own fields, for an entry without a row. Returns why not, or null.</summary>
    public string? Check(ListEntry entry)
    {
        try
        {
            Add(null, entry, false);
            return null;
        }
        catch (EditException e)
        {
            return e.Message;
        }
    }

    public void Apply(ListEntry entry) => Add(null, entry, true);

    // The new entry starts as a deep copy of one the game already has, so its layout and every default it leaves out match.
    // Without a target, the list is one of the asset's own fields, like a scene's talk lines.
    void Add(EditTarget? target, ListEntry entry, bool commit)
    {
        if (Problem is not null)
            throw new EditException(Problem);
        var owner = target is null ? MainFields() : RowFields(target, entry.Row);
        if (Find(owner, entry.List) is not ArrayPropertyData list)
            throw new EditException($"{entry.List} isn't a list.");
        if (entry.From < 0 || entry.From >= list.Value.Length)
            throw new EditException(list.Value.Length == 0
                ? $"{entry.List} is empty{(target is null ? "" : " in this row")}, so there's no entry to copy."
                : $"{entry.List} has {list.Value.Length} entries, so there's no [{entry.From}] to copy.");
        var copy = Copy(list.Value[entry.From]);
        foreach (var (field, text) in entry.Fields)
        {
            // The empty path is the entry itself, for lists of plain values such as names.
            if (field.Length == 0)
                SetValue(copy, text, true);
            else if (copy is not StructPropertyData fields)
                throw new EditException($"{entry.List} holds plain values, which have no fields to set. Set the value itself with an empty path.");
            else
                SetValue(Grow(Fields(fields), field, Lineage(Schema(fields.StructType.ToString())).SelectMany(s => s.Properties.Values).ToDictionary(p => p.Name)), text, true);
        }
        if (commit)
            list.Value = [.. list.Value, copy];
    }

    // UAssetAPI's Clone copies a list but shares its entries, so editing a copied row's entry would quietly edit the game's
    // row too. This copies lists, groups and maps all the way down, since a path can reach into any of them.
    static T Copy<T>(T property) where T : PropertyData
    {
        var copy = (T)property.Clone();
        switch (copy)
        {
            case ArrayPropertyData list:
                list.Value = list.Value.Select(Copy).ToArray();
                break;
            case StructPropertyData group:
                group.Value = group.Value.Select(Copy).ToList();
                break;
            case MapPropertyData map:
                var entries = map.Value.ToList();
                map.Value = new UAssetAPI.UnrealTypes.TMap<PropertyData, PropertyData>();
                foreach (var (key, value) in entries)
                    map.Value.Add(Copy(key), Copy(value));
                break;
        }
        return copy;
    }

    /// <summary>Checks that a copy's fields can be set, on the asset it copies, without changing anything. Returns why not, or null.</summary>
    public string? Check(AssetCopy copy)
    {
        try
        {
            Set(copy, false);
            return null;
        }
        catch (EditException e)
        {
            return e.Message;
        }
    }

    public void Apply(AssetCopy copy) => Set(copy.Fields, true);

    /// <summary>Swaps a lip sync's mouth track for frames.</summary>
    public void Mouth(IReadOnlyList<Audio.LipFrame> frames)
    {
        var track = MainFields().OfType<ArrayPropertyData>().FirstOrDefault(p => p.Name.ToString() == "LipSyncParams")
                    ?? throw new EditException($"{Path.GetFileName(File)} isn't a lip sync.");
        // Fields at zero aren't stored at all, so the frame and the shape every new one copies are ones that store all
        // of theirs.
        static bool Whole(PropertyData p, params string[] names) =>
            p is StructPropertyData s && names.All(n => s.Value.Any(f => f.Name.ToString() == n));
        var shape = track.Value.SelectMany(f => f is StructPropertyData s && s.Value.FirstOrDefault(v => v.Name.ToString() == "Vowels") is ArrayPropertyData vowels
                ? vowels.Value : []).FirstOrDefault(v => Whole(v, "VowelIndex", "Power"))
            ?? throw new EditException($"{Path.GetFileName(File)} has no mouth shape to copy.");
        var frame = track.Value.FirstOrDefault(f => Whole(f, "MSec", "Tongue", "Vowels"))
                    ?? throw new EditException($"{Path.GetFileName(File)} has no whole frame to copy.");
        track.Value = frames.Select(PropertyData (f) =>
        {
            var made = (StructPropertyData)Copy(frame);
            SetField(made.Value, "MSec", f.MSec.ToString(CultureInfo.InvariantCulture), true);
            SetField(made.Value, "Tongue", "0", true);
            ((ArrayPropertyData)Find(made.Value, "Vowels")).Value = f.Vowels.Select(PropertyData (v) =>
            {
                var open = (StructPropertyData)Copy(shape);
                SetField(open.Value, "VowelIndex", v.Vowel.ToString(CultureInfo.InvariantCulture), true);
                SetField(open.Value, "Power", v.Power.ToString("R", CultureInfo.InvariantCulture), true);
                return open;
            }).ToArray();
            return made;
        }).ToArray();
    }

    void Set(AssetCopy copy, bool commit) => Set(copy.Fields, commit);

    /// <summary>Checks that a field of the asset can be set, without changing anything it stores. Returns why not, or null.</summary>
    public string? Check(FieldEdit edit)
    {
        try
        {
            Set(new Dictionary<string, string> { [edit.Field] = edit.Value }, false);
            return null;
        }
        catch (EditException e)
        {
            return e.Message;
        }
    }

    public void Apply(FieldEdit edit) => Set(new Dictionary<string, string> { [edit.Field] = edit.Value }, true);

    void Set(IReadOnlyDictionary<string, string> values, bool commit)
    {
        if (Problem is not null)
            throw new EditException(Problem);
        var main = MainFields();
        var fields = MainKind();
        // Fields an asset leaves at their default grow from the mappings, the way an NPC copy gets a hat its original never
        // wore, or a potion's effect gets a number the game never bothered to write down. A grown field is empty until the
        // value lands, which happens in the same build. A list grows by one entry at its end, never with gaps.
        foreach (var (field, value) in values)
            SetValue(Grow(main, field, fields), value, commit);
    }

    /// <summary>
    /// The asset's own plain fields it doesn't store, left at the game's default: a number, a switch, a name, a text or an
    /// asset path, which a field edit can still set.
    /// </summary>
    public IEnumerable<string> Unset()
    {
        if (Problem is not null)
            throw new EditException(Problem);
        var stored = MainFields().Select(p => p.Name.ToString()).ToHashSet();
        return MainKind().Values.Where(p => !stored.Contains(p.Name) && p.PropertyData.Type is EPropertyType.BoolProperty or EPropertyType.IntProperty
                or EPropertyType.FloatProperty or EPropertyType.NameProperty or EPropertyType.StrProperty
                or EPropertyType.EnumProperty or EPropertyType.SoftObjectProperty)
            .Select(p => p.Name).Order();
    }

    /// <summary>Every value the asset's own fields hold, by the path a field edit takes, as in Modifiers[0].Attribute.AttributeName.</summary>
    public IEnumerable<(string Path, string Value)> Values() =>
        Problem is not null ? throw new EditException(Problem) : MainFields().SelectMany(p => Values(p, p.Name.ToString()));

    IEnumerable<(string, string)> Values(PropertyData property, string path) => property switch
    {
        StructPropertyData { Value: [VectorPropertyData or RotatorPropertyData or LinearColorPropertyData or SoftObjectPathPropertyData] } single =>
            [(path, Text(single.Value[0]))],
        StructPropertyData group => group.Value.SelectMany(p => Values(p, $"{path}.{p.Name}")),
        ArrayPropertyData list => list.Value.SelectMany((p, i) => Values(p, $"{path}[{i}]")),
        MapPropertyData map => map.Value.SelectMany(e => Values(e.Value, $"{path}[{KeyText(e.Key)}]")),
        _ => [(path, Text(property))],
    };

    // Written the way SetValue reads them back, so a listed value can be pasted straight into an edit.
    string Text(PropertyData property)
    {
        var invariant = CultureInfo.InvariantCulture;
        return property switch
        {
            BoolPropertyData b => b.Value ? "true" : "false",
            FloatPropertyData f => f.Value.ToString(invariant),
            DoublePropertyData d => d.Value.ToString(invariant),
            VectorPropertyData v => string.Create(invariant, $"{v.Value.X} {v.Value.Y} {v.Value.Z}"),
            RotatorPropertyData r => string.Create(invariant, $"{r.Value.Pitch} {r.Value.Yaw} {r.Value.Roll}"),
            LinearColorPropertyData c => string.Concat(new[] { c.Value.R, c.Value.G, c.Value.B }.Select(v => Srgb(v).ToString("X2"))) + (c.Value.A < 1 ? ((int)Math.Round(c.Value.A * 255)).ToString("X2") : ""),
            SoftObjectPropertyData s => s.Value.AssetPath.PackageName?.ToString() is { } package and not "None" ? package : "",
            SoftObjectPathPropertyData s => s.Value.AssetPath.PackageName?.ToString() is { } package and not "None" ? package : "",
            ObjectPropertyData { Value: var index } when index.IsImport() && index.ToImport(asset) is var import =>
                import.OuterIndex.IsImport() ? $"{import.OuterIndex.ToImport(asset).ObjectName}.{import.ObjectName}" : import.ObjectName.ToString(),
            FieldPathPropertyData path => string.Join(".", path.Value.Path.Select(p => p.ToString())),
            ObjectPropertyData { Value: var index } when index.IsExport() => index.ToExport(asset).ObjectName.ToString(),
            ObjectPropertyData => "",
            _ when property.RawValue is System.Collections.IEnumerable many and not string => string.Join(", ", many.Cast<object>()),
            _ => Convert.ToString(property.RawValue, invariant) ?? "",
        };
    }

    static int Srgb(float linear)
    {
        var s = linear <= 0.0031308f ? linear * 12.92f : 1.055f * MathF.Pow(linear, 1 / 2.4f) - 0.055f;
        return (int)Math.Round(Math.Clamp(s, 0, 1) * 255);
    }

    Dictionary<string, UsmapProperty> MainKind()
    {
        var export = Main()!;
        var kind = export.ClassIndex.IsImport() ? export.ClassIndex.ToImport(asset).ObjectName.ToString()
            : export.ClassIndex.IsExport() ? export.ClassIndex.ToExport(asset).ObjectName.ToString() : "";
        // A Blueprint class the mappings don't list is read as the nearest one up its family they do, like GameplayEffect
        // for a potion's effect. Variables the Blueprints add themselves stay out of reach.
        while (!asset.Mappings.Schemas.ContainsKey(kind) && parents.TryGetValue(kind, out var parent))
            kind = parent;
        return asset.Mappings.Schemas.TryGetValue(kind, out var schema)
            // A family can declare one name twice (materials keep two PhysicalMaterialMaps); the class's own comes first and wins.
            ? Lineage(schema).SelectMany(s => s.Properties.Values).DistinctBy(p => p.Name).ToDictionary(p => p.Name)
            : [];
    }

    // An asset's own fields are those of its one top-level object. A Blueprint's top level also holds its class, which
    // counts as a NormalExport too but keeps no values; its defaults object is the one with fields.
    List<PropertyData> MainFields() =>
        Main()?.Data ?? throw new EditException($"{Path.GetFileName(File)} has no fields Cardinal can set.");

    NormalExport? Main() => asset.Exports.OfType<NormalExport>().FirstOrDefault(e => e.OuterIndex.IsNull() && e is not StructExport);

    /// <summary>Checks that an item can be added to a list without changing anything. Returns why not, or null.</summary>
    public string? Check(ListItem item)
    {
        try
        {
            Add(item, false);
            return null;
        }
        catch (EditException e)
        {
            return e.Message;
        }
    }

    public void Apply(ListItem item) => Add(item, true);

    // I copy the list's last item and set the value, so the new one is stored exactly like the game's own. No guessing at layouts.
    void Add(ListItem item, bool commit)
    {
        if (Problem is not null)
            throw new EditException(Problem);
        var list = asset.Exports.OfType<NormalExport>().SelectMany(e => e.Data).OfType<ArrayPropertyData>()
                       .FirstOrDefault(a => a.Name.ToString() == item.Field)
                   ?? throw new EditException($"{Path.GetFileName(File)} has no list {item.Field}.");
        if (list.Value.Length == 0)
            throw new EditException($"{item.Field} is empty, so there's no item to copy the layout of.");
        var copy = Copy(list.Value[^1]);
        SetValue(copy, item.Value, true);
        if (list.Value.Any(v => v.ToString() == copy.ToString()))
            throw new EditException($"{item.Field} already has {item.Value}.");
        if (commit)
            list.Value = [.. list.Value, copy];
    }

    /// <summary>Whether a string table already has a key. Only for string table assets.</summary>
    public bool HasText(string key) => StringTable().ContainsKey(new FString(key));

    /// <summary>Adds a key to a string table, with English as its text: the source every language's line translates.</summary>
    public void AddText(string key, string english)
    {
        var table = StringTable();
        if (table.ContainsKey(new FString(key)))
            throw new EditException($"The game already has text with the key {key}.");
        table.Add(new FString(key), new FString(english));
    }

    /// <summary>Checks that a Flow step can be changed as asked without changing anything. Returns why not, or null.</summary>
    public string? Check(NodeChange change)
    {
        try
        {
            Change(change, false);
            return null;
        }
        catch (EditException e)
        {
            return e.Message;
        }
    }

    public void Apply(NodeChange change) => Change(change, true);

    // Same export, new outfit: the graph's map of steps and every connection into it still find it.
    void Change(NodeChange change, bool commit)
    {
        var guid = UnrealGuid(change.Node);
        var node = asset.Exports.OfType<NormalExport>().FirstOrDefault(e => NodeGuid(e) == guid)
                   ?? throw new EditException(asset.Exports.OfType<RawExport>().Any()
                       ? $"There's no step {change.Node} that Cardinal can read in {Path.GetFileName(File)}. A few steps made in Blueprint, like the test dialogs, can't be changed yet."
                       : $"There's no step {change.Node} in {Path.GetFileName(File)}.");
        var kind = change.Kind ?? Import(node.ClassIndex).ObjectName.ToString();
        var fields = StepFields(kind);

        var kept = change.Kind is null
            ? node.Data.ToList()
            : node.Data.Where(p => fields.TryGetValue(p.Name.ToString(), out var field)
                                   && field.PropertyData.Type.ToString() == p.PropertyType.ToString()).ToList();
        SetFields(kept, kind, fields, change.Fields, commit);

        var connections = Connections(kept);
        var renamed = new List<(NamePropertyData Pin, string To)>();
        foreach (var (from, to) in change.Outputs)
        {
            var pin = connections?.Value.Keys.OfType<NamePropertyData>().FirstOrDefault(k => k.Value.ToString() == from)
                      ?? throw new EditException($"Step {change.Node} has no connected output {from}.");
            renamed.Add((pin, to));
        }
        var links = Targets(change.Links);
        if (!commit)
            return;

        foreach (var (pin, to) in renamed)
            pin.Value = Name(to);
        Link(kept, links);
        node.Data = kept;
        if (change.Kind is not null)
            (node.ClassIndex, node.TemplateIndex) = KindImports(kind);
    }

    /// <summary>
    /// Reserves an added step's id before any step is checked, so changes and other new steps can link to it. Returns
    /// why it can't be added, or null.
    /// </summary>
    public string? Reserve(AddedNode added)
    {
        try
        {
            var id = UnrealGuid(added.Node);
            if (StepIds().Contains(id) || !reserved.Add(id))
                throw new EditException($"{Path.GetFileName(File)} already has a step {added.Node}.");
            return null;
        }
        catch (EditException e)
        {
            return e.Message;
        }
    }

    /// <summary>Checks that a reserved step can be added as asked without changing anything. Returns why not, or null.</summary>
    public string? Check(AddedNode added)
    {
        try
        {
            Add(added, false);
            return null;
        }
        catch (EditException e)
        {
            return e.Message;
        }
    }

    public void Apply(AddedNode added) => Add(added, true);

    readonly HashSet<Guid> reserved = [];

    // A brand-new export inside the graph, dressed like the game's own steps: the graph is its outer, the graph's map of
    // steps points to it, and the graph lists it among the exports to create before the graph itself is read. A copy
    // takes everything but its id and links from the step it copies, the objects it must load first included.
    void Add(AddedNode added, bool commit)
    {
        var (graphIndex, graph) = Graph();
        var steps = (MapPropertyData)graph.Data.First(p => p.Name.ToString() == "Nodes");
        // A Blueprint kind is fine fresh too, once its layout is known: from the Blueprint sitting beside the graph, like
        // Talk's, or vouched for, like Choice's.
        var source = added.From is { } from ? Copied(from, added.Kind) : null;
        var sibling = source ?? asset.Exports.OfType<NormalExport>().First(e => NodeGuid(e) is not null);
        var fields = StepFields(added.Kind);
        var data = source?.Data.Where(p => p.Name.ToString() is not ("NodeGuid" or "Connections"))
            .Select(p => (PropertyData)p.Clone()).ToList() ?? [];
        SetFields(data, added.Kind, fields, added.Fields, true, grow: true);
        var links = Targets(added.Links);
        if (!commit)
            return;

        var id = UnrealGuid(added.Node);
        var guid = (StructPropertyData)sibling.Data.First(p => p.Name.ToString() == "NodeGuid").Clone();
        ((GuidPropertyData)guid.Value[0]).Value = id;
        data.Add(guid);
        Link(data, links);

        var (classIndex, templateIndex) = source is null ? KindImports(added.Kind) : (source.ClassIndex, source.TemplateIndex);
        var export = new NormalExport(asset, sibling.Extras.ToArray())
        {
            ObjectName = UniqueName(added.Kind),
            ClassIndex = classIndex,
            TemplateIndex = templateIndex,
            OuterIndex = FPackageIndex.FromExport(graphIndex),
            SuperIndex = FPackageIndex.FromRawIndex(0),
            ObjectFlags = sibling.ObjectFlags,
            PackageGuid = sibling.PackageGuid,
            Data = data,
            SerializationBeforeSerializationDependencies = [.. source?.SerializationBeforeSerializationDependencies ?? []],
            CreateBeforeSerializationDependencies = [.. (source?.CreateBeforeSerializationDependencies ?? []).UnionBy(Objects(data), d => d.Index)],
            SerializationBeforeCreateDependencies = [classIndex, templateIndex],
            CreateBeforeCreateDependencies = [FPackageIndex.FromExport(graphIndex)],
        };
        asset.Exports.Add(export);
        var index = FPackageIndex.FromExport(asset.Exports.Count - 1);

        var (key, value) = steps.Value.First();
        var newKey = (StructPropertyData)key.Clone();
        ((GuidPropertyData)newKey.Value[0]).Value = id;
        var newValue = (ObjectPropertyData)value.Clone();
        newValue.Value = index;
        steps.Value.Add(newKey, newValue);
        graph.CreateBeforeSerializationDependencies.Add(index);
    }

    NormalExport Copied(string from, string kind)
    {
        var guid = UnrealGuid(from);
        var step = asset.Exports.OfType<NormalExport>().FirstOrDefault(e => NodeGuid(e) == guid)
                   ?? throw new EditException($"There's no step {from} to copy in {Path.GetFileName(File)}.");
        var stepKind = Import(step.ClassIndex).ObjectName.ToString();
        return stepKind == kind ? step : throw new EditException($"Step {from} is a {stepKind}, not a {kind}.");
    }

    (int Index, NormalExport Graph) Graph()
    {
        for (var i = 0; i < asset.Exports.Count; i++)
            if (asset.Exports[i] is NormalExport e && e.Data.Any(p => p.Name.ToString() == "Nodes" && p is MapPropertyData))
                return (i, e);
        throw new EditException($"{Path.GetFileName(File)} isn't a Flow graph Cardinal can read.");
    }

    HashSet<Guid> StepIds() =>
        asset.Exports.OfType<NormalExport>().Select(NodeGuid).OfType<Guid>().ToHashSet();

    // Numbered after the game's own steps of the kind, as in FlowNode_Finish_0, FlowNode_Finish_1.
    FName UniqueName(string kind)
    {
        var taken = asset.Exports.Select(e => e.ObjectName.ToString()).ToHashSet();
        var number = 0;
        while (taken.Contains($"{kind}_{number}"))
            number++;
        return Name($"{kind}_{number}");
    }

    Dictionary<string, UsmapProperty> StepFields(string kind)
    {
        var schema = Schema(kind);
        if (!Lineage(schema).Any(s => s.Name == "FlowNode"))
            throw new EditException($"{kind} isn't a kind of Flow step.");
        return Lineage(schema).SelectMany(s => s.Properties.Values).ToDictionary(p => p.Name);
    }

    // Fields already on the step only change on commit; new ones are fresh objects, so setting them early can't hurt anyone.
    // A brand-new step grows the groups a path walks through, so it can be given Target.ID; the game's own steps don't,
    // since a check mustn't leave them changed.
    void SetFields(List<PropertyData> data, string kind, Dictionary<string, UsmapProperty> fields, Dictionary<string, string> values, bool commit, bool grow = false)
    {
        foreach (var (name, text) in values)
        {
            // A brand-new step grows its lists too, an entry at a time, as in ChoiceText[0], ChoiceText[1].
            if (grow && ListIndex.Match(name) is { Success: true } entry)
            {
                SetValue(GrowList(data, entry.Groups[1].Value, int.Parse(entry.Groups[2].Value, CultureInfo.InvariantCulture), fields), text, commit);
                continue;
            }
            // A path reaches into a stored field, as in Target.ID or Members[0].ID.
            if (name.IndexOfAny(['.', '[']) >= 0)
            {
                SetValue(grow && !name.Contains('[') ? Grow(data, name, fields) : Find(data, name), text, commit);
                continue;
            }
            var property = data.FirstOrDefault(p => p.Name.ToString() == name);
            if (property is not null)
            {
                SetValue(property, text, commit);
                continue;
            }
            property = NewProperty(fields.GetValueOrDefault(name) ?? throw new EditException($"{kind} has no field {name}."));
            SetValue(property, text, true);
            data.Add(property);
        }
    }

    // The kind's class and its default object, imported from the module the mappings list for it. A step made in
    // Blueprint, like Talk, lives in its own /Game package, and its class is a BlueprintGeneratedClass, as the game's own
    // graphs import it.
    (FPackageIndex Class, FPackageIndex Template) KindImports(string kind)
    {
        var module = Schema(kind).ModulePath;
        var package = FindOrAddImport("/Script/CoreUObject", "Package", FPackageIndex.FromRawIndex(0), module);
        var (classPackage, className) = module.StartsWith("/Game/") ? ("/Script/Engine", "BlueprintGeneratedClass") : ("/Script/CoreUObject", "Class");
        return (FindOrAddImport(classPackage, className, package, kind),
            FindOrAddImport(module, kind, package, "Default__" + kind));
    }

    static MapPropertyData? Connections(List<PropertyData> data) =>
        data.OfType<MapPropertyData>().FirstOrDefault(m => m.Name.ToString() == "Connections");

    // A link is "step id" or "step id:Pin"; an empty one removes the output's link.
    List<(string Output, Guid? To, string Pin)> Targets(Dictionary<string, string>? links)
    {
        var targets = new List<(string, Guid?, string)>();
        if (links is null)
            return targets;
        var known = StepIds();
        foreach (var (output, text) in links)
        {
            if (text.Length == 0)
            {
                targets.Add((output, null, ""));
                continue;
            }
            var cut = text.IndexOf(':');
            var id = UnrealGuid(cut < 0 ? text : text[..cut]);
            if (!known.Contains(id) && !reserved.Contains(id))
                throw new EditException($"Output {output} leads to {text}, but {Path.GetFileName(File)} has no step {(cut < 0 ? text : text[..cut])}.");
            targets.Add((output, id, cut < 0 ? "In" : text[(cut + 1)..]));
        }
        return targets;
    }

    void Link(List<PropertyData> data, List<(string Output, Guid? To, string Pin)> targets)
    {
        if (targets.Count == 0)
            return;
        var connections = Connections(data);
        if (connections is null)
        {
            connections = (MapPropertyData)Template().Clone();
            connections.Value.Clear();
            data.Add(connections);
        }
        var (templateKey, templateValue) = Template().Value.First();
        foreach (var (output, to, pin) in targets)
        {
            var old = connections.Value.Keys.FirstOrDefault(k => k is NamePropertyData n && n.Value.ToString() == output);
            if (old is not null)
                connections.Value.Remove(old);
            if (to is null)
                continue;
            var key = (NamePropertyData)templateKey.Clone();
            key.Value = Name(output);
            var value = (StructPropertyData)templateValue.Clone();
            var target = (StructPropertyData)value.Value.First(p => p.Name.ToString() == "NodeGuid");
            ((GuidPropertyData)target.Value[0]).Value = to.Value;
            ((NamePropertyData)value.Value.First(p => p.Name.ToString() == "PinName")).Value = Name(pin);
            connections.Value.Add(key, value);
        }
    }

    // Any link in the graph will do as the pattern for new ones, and every graph has at least its start step's.
    MapPropertyData Template() =>
        asset.Exports.OfType<NormalExport>().Select(e => Connections(e.Data)).FirstOrDefault(m => m is { Value.Count: > 0 })
        ?? throw new EditException($"{Path.GetFileName(File)} has no links to copy the layout of.");

    // Projects write a step's NodeGuid the way the game's tools show it: four hex numbers, as in 3FC7D895-4BFD1ED9-8EF446A4-A5C5CCEA.
    static Guid UnrealGuid(string text)
    {
        var parts = text.Split('-');
        if (parts.Length != 4 || !parts.All(p => uint.TryParse(p, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _)))
            throw new EditException($"{text} isn't a step id, which is written as four hex numbers like 3FC7D895-4BFD1ED9-8EF446A4-A5C5CCEA.");
        var bytes = parts.SelectMany(p => BitConverter.GetBytes(uint.Parse(p, NumberStyles.HexNumber, CultureInfo.InvariantCulture))).ToArray();
        return new Guid(bytes);
    }

    static Guid? NodeGuid(NormalExport export) =>
        export.Data.FirstOrDefault(p => p.Name.ToString() == "NodeGuid") is StructPropertyData { Value: [GuidPropertyData id] }
            ? id.Value
            : null;

    Import Import(FPackageIndex index) =>
        index.IsImport() ? index.ToImport(asset) : throw new EditException("That step's kind isn't one Cardinal can change.");

    UsmapSchema Schema(string name) =>
        asset.Mappings.Schemas.TryGetValue(name, out var schema) || Vouch(name) && asset.Mappings.Schemas.TryGetValue(name, out schema)
            ? schema
            : throw new EditException($"The game has no kind of step called {name}.");

    // A Blueprint kind the mappings don't list gets a layout of its own that adds nothing to the native class it grows
    // from, under its short name and its full path, the two ways UAssetAPI asks for it. Only kinds whose Blueprint
    // keeps no fields of its own fit that, like FlowNode_Choice_C over FlowNode_ChoiceBase.
    bool Vouch(string kind)
    {
        if (BlueprintKind?.Invoke(kind) is not { } blueprint || !asset.Mappings.Schemas.TryGetValue(blueprint.Native, out var native))
            return false;
        var layout = new UsmapSchema(kind, native.Name, 0, new System.Collections.Concurrent.ConcurrentDictionary<int, UsmapProperty>(), false, native.ModulePath, true)
        {
            ModulePath = blueprint.Package,
        };
        asset.Mappings.Schemas[kind] = layout;
        asset.Mappings.Schemas[$"{blueprint.Package}.{kind}"] = layout;
        return true;
    }

    IEnumerable<UsmapSchema> Lineage(UsmapSchema schema)
    {
        for (var s = schema; s is not null; s = s.SuperType is not null && asset.Mappings.Schemas.TryGetValue(s.SuperType, out var super) ? super : null)
            yield return s;
    }

    PropertyData NewProperty(UsmapProperty field) => NewProperty(field.Name, field.PropertyData);

    PropertyData NewProperty(string field, UsmapPropertyData kind)
    {
        var name = Name(field);
        return kind switch
        {
            { Type: EPropertyType.TextProperty } => new TextPropertyData(name),
            UsmapArrayData list => new ArrayPropertyData(name) { ArrayType = Name(list.InnerType.Type.ToString()), Value = [] },
            { Type: EPropertyType.BoolProperty } => new BoolPropertyData(name),
            { Type: EPropertyType.IntProperty } => new IntPropertyData(name),
            { Type: EPropertyType.FloatProperty } => new FloatPropertyData(name),
            { Type: EPropertyType.NameProperty } => new NamePropertyData(name),
            { Type: EPropertyType.StrProperty } => new StrPropertyData(name),
            UsmapEnumData e => new EnumPropertyData(name) { EnumType = Name(e.Name), InnerType = Name(e.InnerType.Type.ToString()) },
            { Type: EPropertyType.ObjectProperty } => new ObjectPropertyData(name),
            { Type: EPropertyType.SoftObjectProperty } => new SoftObjectPropertyData(name),
            UsmapStructData s => new StructPropertyData(name, Name(s.StructType)) { Value = [] },
            _ => throw new EditException($"{field} is a {kind.Type} field, which Cardinal can't set where it isn't stored yet."),
        };
    }

    static readonly System.Text.RegularExpressions.Regex ListIndex = new(@"^(\w+)\[(\d+)\]$");

    // A new step's list, made if need be, with entries added up to index, each a fresh value of the list's kind.
    PropertyData GrowList(List<PropertyData> data, string name, int index, Dictionary<string, UsmapProperty> fields)
    {
        var field = fields.GetValueOrDefault(name) ?? throw new EditException($"There's no list {name} here.");
        if (field.PropertyData is not UsmapArrayData kind)
            throw new EditException($"{name} isn't a list.");
        if (data.FirstOrDefault(p => p.Name.ToString() == name) is not ArrayPropertyData list)
            data.Add(list = (ArrayPropertyData)NewProperty(field));
        while (list.Value.Length <= index)
            list.Value = [.. list.Value, NewProperty(name, kind.InnerType)];
        return list.Value[index];
    }

    // Down a path of plain groups, making each part the step doesn't store yet from the mappings, as in Target.ID.
    PropertyData Grow(List<PropertyData> data, string path, Dictionary<string, UsmapProperty> fields)
    {
        var parts = path.Split('.');
        for (var i = 0; ; i++)
        {
            var (name, key) = Part(parts[i]);
            var property = data.FirstOrDefault(p => p.Name.ToString() == name);
            if (property is null)
            {
                property = NewProperty(fields.GetValueOrDefault(name) ?? throw new EditException($"{path} can't be set: there's no {name} here."));
                data.Add(property);
            }
            if (key is not null)
                property = property switch
                {
                    MapPropertyData map => map.Value.FirstOrDefault(e => KeyText(e.Key) == key).Value
                                           ?? throw new EditException($"{path} can't be set: {name} has no entry {key}."),
                    // Right at the end, a list takes one more entry, fresh from the mappings, as an NPC's empty OtherSub does.
                    ArrayPropertyData list when int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var at) =>
                        at < list.Value.Length ? list.Value[at]
                        : at == list.Value.Length && fields.GetValueOrDefault(name)?.PropertyData is UsmapArrayData kind
                            ? (list.Value = [.. list.Value, NewProperty(name, kind.InnerType)])[^1]
                            : throw new EditException($"{path} can't be set: {name} has {list.Value.Length} entries, so there's no [{at}] to add."),
                    ArrayPropertyData => throw new EditException($"{parts[i]} needs a whole number between the brackets, as in ItemLotParams[0]."),
                    _ => throw new EditException($"{path} can't be set: {name} isn't a list or a map."),
                };
            if (i == parts.Length - 1)
                return property;
            if (property is not StructPropertyData nested)
                throw new EditException($"{path} can't be set: {parts[i]} isn't a plain group of fields.");
            data = nested.Value;
            fields = Lineage(Schema(nested.StructType.ToString())).SelectMany(s => s.Properties.Values).ToDictionary(p => p.Name);
        }
    }

    // Every object a step's fields point at, which it needs loaded before it's read.
    static IEnumerable<FPackageIndex> Objects(IEnumerable<PropertyData> data) => data.SelectMany(p => p switch
    {
        ObjectPropertyData { Value: { } index } when index.IsImport() => [index],
        StructPropertyData s => Objects(s.Value),
        ArrayPropertyData a => Objects(a.Value),
        _ => [],
    });

    FPackageIndex FindOrAddImport(string classPackage, string className, FPackageIndex outer, string objectName)
    {
        for (var i = 0; i < asset.Imports.Count; i++)
        {
            var import = asset.Imports[i];
            if (import.ClassPackage.ToString() == classPackage && import.ClassName.ToString() == className
                && import.OuterIndex.Index == outer.Index && import.ObjectName.ToString() == objectName)
                return FPackageIndex.FromImport(i);
        }
        return asset.AddImport(new Import(Name(classPackage), Name(className), outer, Name(objectName), false));
    }

    FStringTable StringTable() =>
        (Problem is null ? asset.Exports.OfType<StringTableExport>().FirstOrDefault()?.Table : null)
        ?? throw new EditException(Problem ?? $"{Path.GetFileName(File)} isn't a string table.");

    // A data table's rows, or a curve table's: both are named groups of fields.
    List<StructPropertyData> Rows() =>
        asset.Exports.OfType<DataTableExport>().FirstOrDefault()?.Table.Data
        ?? (curves ??= CurveRows.Of(asset))?.Rows
        ?? throw new EditException($"{Path.GetFileName(File)} isn't a data table or a curve table.");

    MapPropertyData Map(EditTarget target) =>
        asset.Exports.OfType<NormalExport>().SelectMany(e => e.Data).OfType<MapPropertyData>()
            .FirstOrDefault(m => m.Name.ToString() == target.Map)
        ?? throw new EditException($"{target.Map} wasn't found in {Path.GetFileName(File)}.");

    List<PropertyData> RowFields(EditTarget target, string row)
    {
        if (target.Map is null)
            return Rows().FirstOrDefault(r => r.Name.ToString() == row)?.Value
                   ?? throw new EditException($"There's no row {row}.");

        foreach (var (key, value) in Map(target).Value)
            if (KeyText(key) == row)
                return value is StructPropertyData entry
                    ? entry.Value
                    : throw new EditException($"Row {row} isn't a group of fields.");
        throw new EditException($"There's no row {row}.");
    }

    // Matches how CUE4Parse writes map keys, which is where the row keys in the browser come from.
    static string? KeyText(PropertyData key) => key switch
    {
        IntPropertyData i => i.Value.ToString(CultureInfo.InvariantCulture),
        NamePropertyData n => n.Value.ToString(),
        StrPropertyData s => s.Value?.Value,
        EnumPropertyData e => e.Value.ToString(),
        _ => null,
    };

    void SetValue(PropertyData property, string text, bool commit)
    {
        var invariant = CultureInfo.InvariantCulture;
        switch (property)
        {
            case BoolPropertyData b:
                var flag = bool.TryParse(text, out var parsed) ? parsed : throw Expected("true or false", property);
                if (commit) b.Value = flag;
                break;
            case IntPropertyData i:
                var whole = int.TryParse(text, NumberStyles.Integer, invariant, out var n) ? n : throw Expected("a whole number", property);
                if (commit) i.Value = whole;
                break;
            case Int64PropertyData l:
                var big = long.TryParse(text, NumberStyles.Integer, invariant, out var n64) ? n64 : throw Expected("a whole number", property);
                if (commit) l.Value = big;
                break;
            case UInt32PropertyData u:
                var positive = uint.TryParse(text, NumberStyles.Integer, invariant, out var u32) ? u32 : throw Expected("a whole number of 0 or more", property);
                if (commit) u.Value = positive;
                break;
            case FloatPropertyData f:
                var single = float.TryParse(text, NumberStyles.Float, invariant, out var f32) ? f32 : throw Expected("a number", property);
                if (commit) f.Value = single;
                break;
            case DoublePropertyData d:
                var precise = double.TryParse(text, NumberStyles.Float, invariant, out var f64) ? f64 : throw Expected("a number", property);
                if (commit) d.Value = precise;
                break;
            case NamePropertyData name:
                if (commit) name.Value = Name(text);
                break;
            // Places and turns, such as where an NPC stands, as three numbers: X Y Z, or pitch, yaw and roll.
            case VectorPropertyData or StructPropertyData { Value: [VectorPropertyData] }:
                var (x, y, z) = Three(text, property);
                if (commit) Inner<VectorPropertyData>(property).Value = new FVector(x, y, z);
                break;
            case RotatorPropertyData or StructPropertyData { Value: [RotatorPropertyData] }:
                var (pitch, yaw, roll) = Three(text, property);
                if (commit) Inner<RotatorPropertyData>(property).Value = new FRotator(pitch, yaw, roll);
                break;
            case StrPropertyData str:
                if (commit) str.Value = new FString(text);
                break;
            // A line of text from a string table, written as the table's path and the key: TABLE KEY.
            case TextPropertyData line:
                var cut = text.LastIndexOf(' ');
                if (cut <= 0 || !text.StartsWith("/Game/"))
                    throw Expected("a string table's path and a key, as in /Game/ROD/DataAssets/StringTable/ST_GeneralLocalizeList.ST_GeneralLocalizeList Npc_90000_00100", property);
                if (commit)
                {
                    line.HistoryType = TextHistoryType.StringTableEntry;
                    line.TableId = Name(text[..cut]);
                    line.Value = new FString(text[(cut + 1)..]);
                }
                break;
            case EnumPropertyData enumeration:
                var value = EnumValue(enumeration.EnumType?.ToString(), text, property);
                // A byte-backed enum is written as its index in the mappings, which name values without the type; others
                // as the full EType::Value name. The value already held says which, even inside a list, where the inner
                // type can claim a byte while the game really stores names. Sneaky! (・_・;)
                var byIndex = enumeration.Value?.ToString() is { } held
                    ? !held.Contains("::")
                    : enumeration.InnerType?.ToString() == "ByteProperty";
                if (commit) enumeration.Value = Name(byIndex ? value[(value.IndexOf("::") + 2)..] : value);
                break;
            case BytePropertyData { ByteType: BytePropertyType.FName } byteEnum:
                var byteValue = EnumValue(byteEnum.EnumType?.ToString(), text, property);
                if (commit) byteEnum.EnumValue = Name(byteValue);
                break;
            case BytePropertyData plainByte:
                var small = byte.TryParse(text, NumberStyles.Integer, invariant, out var b8) ? b8 : throw Expected("a whole number from 0 to 255", property);
                if (commit) plainByte.Value = small;
                break;
            // Empty clears it, as in an NPC with no hat: None is the same nothing the game stores for an unset path.
            case SoftObjectPropertyData soft:
                var path = text.Length == 0 ? ("None", "None") : AssetPath(text, property);
                if (commit) soft.Value = SoftPath(path);
                break;
            case LinearColorPropertyData or StructPropertyData { Value: [LinearColorPropertyData] }:
            case StructPropertyData { Value: [] } fresh when fresh.StructType?.ToString() == "LinearColor":
                var color = Color(text) ?? throw Expected("a colour in hex, as in 704A30, or 704A30FF with its alpha", property);
                if (!commit)
                    break;
                if (property is StructPropertyData { Value: [] } empty)
                    empty.Value = [new LinearColorPropertyData(property.Name)];
                Inner<LinearColorPropertyData>(property).Value = color;
                break;
            case StructPropertyData { Value: [SoftObjectPathPropertyData softPath] }:
                var structPath = AssetPath(text, property);
                if (commit) softPath.Value = SoftPath(structPath);
                break;
            // An import needs the object's class as well as its path, so a field can only switch to another object of
            // the kind it already holds: one voice event for another, one lip sync for another.
            case ObjectPropertyData reference:
                if (text.Length == 0)
                {
                    if (commit) reference.Value = FPackageIndex.FromRawIndex(0);
                    break;
                }
                var target = AssetPath(text, property);
                var found = ClassOf?.Invoke(target.Package);
                if (ClassOf is not null && found is null)
                    throw new EditException($"{property.Name} points at {target.Package}, which the game doesn't have.");
                // A field that holds something keeps its kind; an empty one takes the kind of whatever it's pointed at.
                var kind = reference.Value.IsImport() && reference.Value.ToImport(asset) is { } current
                    ? (current.ClassPackage.ToString(), current.ClassName.ToString())
                    : found ?? throw Expected("an asset Cardinal can look up, since it holds nothing now and so has no kind of object to switch to", property);
                if (commit) reference.Value = Point(reference.Value, kind, target);
                break;
            // Cutting from the end only: a story step or an NPC's place is found by its index, so the ones kept stay put.
            case ArrayPropertyData list:
                var kept = ModEdit.Kept(text) ?? throw Expected("[] to empty it, or [..N] to keep its first N entries", property);
                if (kept > list.Value.Length)
                    throw new EditException($"{property.Name} has {list.Value.Length} entries, so it can't keep {kept}.");
                if (commit) list.Value = list.Value[..kept];
                break;
            default:
                throw new EditException($"{property.Name} is a {property.PropertyType} field, which Cardinal can't edit yet.");
        }
    }

    // Hex as any colour picker shows it, which is sRGB; the game keeps colours linear, so 704A30 is stored as 0.162 0.068 0.030.
    static FLinearColor? Color(string text)
    {
        if (text.Length is not (6 or 8) || !uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex))
            return null;
        if (text.Length == 6)
            hex = hex << 8 | 0xFF;
        static float Linear(uint c)
        {
            var s = c / 255f;
            return s <= 0.04045f ? s / 12.92f : MathF.Pow((s + 0.055f) / 1.055f, 2.4f);
        }
        return new FLinearColor(Linear(hex >> 24), Linear(hex >> 16 & 0xFF), Linear(hex >> 8 & 0xFF), (hex & 0xFF) / 255f);
    }

    // A vector or rotator sits either on its own or wrapped in a struct of the same name, as RootData's Location is.
    static T Inner<T>(PropertyData property) where T : PropertyData =>
        property as T ?? (T)((StructPropertyData)property).Value[0];

    static (double, double, double) Three(string text, PropertyData property)
    {
        var parts = text.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
        var numbers = parts.Select(p => double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : double.NaN).ToArray();
        return numbers.Length == 3 && !numbers.Any(double.IsNaN)
            ? (numbers[0], numbers[1], numbers[2])
            : throw Expected("three numbers, as in -71650 150700 24100", property);
    }

    FName Name(string text)
    {
        asset.AddNameReference(new FString(text));
        return FName.FromString(asset, text);
    }

    // Enum values are stored as EType::Value, but nobody wants to type that. The value part alone is fine; the mappings list the allowed ones.
    string EnumValue(string? enumType, string text, PropertyData property)
    {
        if (string.IsNullOrWhiteSpace(enumType) || enumType == "None")
            return text.Contains("::") ? text : throw Expected("a value written as EType::Value", property);
        var value = text.Contains("::") ? text : $"{enumType}::{text}";
        if (asset.Mappings.EnumMap.TryGetValue(enumType, out var known))
        {
            var allowed = known.Values.Values.Select(v => v.Contains("::") ? v : $"{enumType}::{v}").ToList();
            if (!allowed.Contains(value))
                throw new EditException($"{property.Name} must be one of: {string.Join(", ", allowed.Select(a => a[(a.IndexOf("::") + 2)..]))}.");
        }
        return value;
    }

    // An asset path as tables show it, /Game/Folder/Name.Name, or without the .Name. The game keeps the package and the
    // asset's name apart, so they get split here.
    static (string Package, string Name) AssetPath(string text, PropertyData property)
    {
        if (!text.StartsWith("/Game/") || text.EndsWith('/'))
            throw Expected("an asset path like /Game/ROD/CHR/Humans/Heads/PUP/SK_CHR_PUP001", property);
        var dot = text.LastIndexOf('.');
        var package = dot < 0 ? text : text[..dot];
        return (package, dot < 0 ? package[(package.LastIndexOf('/') + 1)..] : text[(dot + 1)..]);
    }

    FSoftObjectPath SoftPath((string Package, string Name) path) => new(Name(path.Package), Name(path.Name), null);

    // The new object gets the old one's class, and every export that waited on the old one loading waits on it too,
    // or the game reads the field before its object exists.
    FPackageIndex Point(FPackageIndex old, (string Package, string Name) kind, (string Package, string Name) target)
    {
        var package = FindOrAddImport("/Script/CoreUObject", "Package", FPackageIndex.FromRawIndex(0), target.Package);
        var index = FindOrAddImport(kind.Package, kind.Name, package, target.Name);
        foreach (var export in asset.Exports)
            if (export.CreateBeforeSerializationDependencies.Any(d => d.Index == old.Index) && export.CreateBeforeSerializationDependencies.All(d => d.Index != index.Index))
                export.CreateBeforeSerializationDependencies.Add(index);
        return index;
    }

    static EditException Expected(string what, PropertyData property) => new($"{property.Name} needs {what}.");
}

public sealed class EditException(string message) : Exception(message);
