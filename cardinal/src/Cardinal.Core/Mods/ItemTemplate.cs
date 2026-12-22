using System.Globalization;
using System.Text.RegularExpressions;
using Cardinal.Tables;
using Cardinal.Text;
using CUE4Parse.UE4.Objects.UObject;
using Newtonsoft.Json.Linq;
using UAssetAPI.Unversioned;

namespace Cardinal.Mods;

/// <summary>A new item: its kind (an item table such as Items/UseItem), the item it starts as a copy of, its ID and its text.</summary>
public sealed record NewItem(string Kind, string From, int Id, string Name, string Description)
{
    /// <summary>Names and descriptions in other languages, by language code. Languages left out show the English.</summary>
    public Dictionary<string, (string Name, string Description)> Translations { get; init; } = [];

    /// <summary>For a weapon or shield: show a mesh named for the new ID, which the modder ships, instead of the copied item's.</summary>
    public bool OwnMesh { get; init; }

    /// <summary>
    /// A name for the item instead of an ID, as in author.mod:frost_mace: Patch gives it a number on each player's PC
    /// that no other mod or game update can take (see Hangers). Id is ignored then.
    /// </summary>
    public string? Hanger { get; init; }
}

/// <summary>
/// The "new item" template. An item is just a row in one of the item asset's maps, keyed by its ID, with text keys for
/// its name and description. The new row is a copy of an existing item, so it borrows that item's icon, model, rarity and
/// prices until they're changed, and its text moves into the game's main string table as new keys.
/// </summary>
public static partial class ItemTemplate
{
    /// <summary>The item kinds a new item can be: one table per kind in the item asset, such as Items/UseItem.</summary>
    public static IReadOnlyList<TableSource> Kinds(IEnumerable<TableSource> sources) =>
        sources.Where(s => s.Group == "Items" && s.Target?.Map is not null && s.Name.EndsWith("Item") && !Pickups.Contains(s.Name)).ToList();

    // One row each, and each is a field pickup used on the spot, so a copy would never make it into a chest. No point.
    static readonly string[] Pickups = ["HealItem", "ColItem", "SphereItem", "SkillPointItem"];

    /// <summary>
    /// The highest ID a craftable item can have. Saves and shop lists keep known recipes as uint16, and a recipe's key is
    /// the ID of the item it makes, so anything past this would come back as some other recipe (or none at all).
    /// </summary>
    public const int MaxCraftableId = ushort.MaxValue;

    /// <summary>The recipe table for a kind of item, as in Items/MaceWeaponRecipe for Items/MaceWeaponItem. UseItem breaks the pattern with UsableRecipe.</summary>
    public static string RecipeTable(TableSource kind) =>
        $"{kind.Group}/{(kind.Name == "UseItem" ? "Usable" : kind.Name[..^"Item".Length])}Recipe";

    public static bool Craftable(IEnumerable<TableSource> sources, TableSource kind) => sources.Any(s => s.Id == RecipeTable(kind));

    /// <summary>
    /// The item category a kind's items carry wherever the game points at one (a reward, a recipe's result), as in
    /// ItemCategory_Mace. Usables are Cost and gloves Gloves; key items keep their whole name.
    /// </summary>
    public static string Category(TableSource kind) => "ItemCategory_" + kind.Name switch
    {
        "UseItem" => "Cost",
        "GloveItem" => "Gloves",
        "KeyItem" => "KeyItem",
        var name when name.EndsWith("WeaponItem") => name[..^"WeaponItem".Length],
        var name => name[..^"Item".Length],
    };

    /// <summary>Every item there is, by name, the project's own new ones last, by the category and number the game points at them by.</summary>
    public static IReadOnlyList<Choice> Choices(Game game, ModProject project)
    {
        var kinds = TableCatalog.Discover(game).Where(s => s.Group == "Items" && s.Target?.Map is not null && s.Name.EndsWith("Item")).ToList();
        var items = new List<Choice>();
        // Skill points and the like have no name of their own in the game's text, so they go by their kind.
        foreach (var kind in kinds)
            foreach (var row in kind.Load(game).Rows)
                items.Add(new Choice($"{ItemTemplate.Category(kind)} {row.Key}",
                    $"{row.Text.GetValueOrDefault("ItemKey") ?? Words().Replace(Short(kind), " $1")} ({Short(kind)} {row.Key})"));
        items.Sort((a, b) => string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase));
        foreach (var row in project.AddedRows.Where(r => kinds.Any(k => k.Id == r.Table)))
        {
            var kind = kinds.First(k => k.Id == row.Table);
            var name = row.Fields.GetValueOrDefault("ItemKey") is { } key ? project.FindAddedText(Game.TextNamespace, key)?.English : null;
            items.Add(new Choice($"{ItemTemplate.Category(kind)} {row.Key}", $"{name ?? row.Key} ({Short(kind)}, your mod)"));
        }
        return items;
    }

    static string Short(TableSource kind) => Category(kind)["ItemCategory_".Length..];

    [GeneratedRegex(@"(?<=[a-z])([A-Z])")]
    private static partial Regex Words();

    /// <summary>Whether items of a kind can have a name instead of an ID.</summary>
    public static bool Nameable(TableSource kind) => Hangers.For(kind.Name is "UpperItem" or "LowerItem" or "GloveItem" ? "OutfitSet" : kind.Name) is not null;

    /// <summary>
    /// The first ID after every ID the kind already has, counting the project's own new items. For weapons and shields it
    /// also skips IDs the game keeps for DLC, whose model assets sit in the registry even when the DLC doesn't. Craftable
    /// kinds only count IDs up to MaxCraftableId, since an official outlier above it (LowerItem 99001) mustn't push new ones past it.
    /// </summary>
    public static int NextId(Game game, TableSource kind, ModProject project)
    {
        var table = kind.Load(game);
        if (Outfits.TryGetValue(kind.Name, out var outfit))
        {
            var registry = AssetRegistry.Read(game.Provider.SaveAsset(AssetRegistry.File));
            var taken = table.Rows.Select(r => Id(r.Key) / 1000).Concat(project.AddedRows.Where(r => r.Table == kind.Id).Select(r => Id(r.Key) / 1000)).ToHashSet();
            var set = 1;
            while (taken.Contains(set) || registry.Named(SetName(outfit, set.ToString("000", CultureInfo.InvariantCulture))) is not null)
                set++;
            return set * 1000 + 1;
        }
        var limit = Craftable(TableCatalog.Discover(game), kind) ? MaxCraftableId : int.MaxValue;
        var id = table.Rows.Select(r => Id(r.Key)).Concat(project.AddedRows.Where(r => r.Table == kind.Id).Select(r => Id(r.Key)))
            .Where(n => n <= limit).DefaultIfEmpty(0).Max() + 1;
        if (table.Rows.FirstOrDefault() is { } row && HasModel(game, kind, row))
        {
            var registry = AssetRegistry.Read(game.Provider.SaveAsset(AssetRegistry.File));
            while (registry.Named(PartsName(kind, id)) is not null)
                id++;
        }
        return id;
    }

    static int Id(string key) => int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : 0;

    /// <summary>
    /// Adds the item to the project, after checking it against the unmodded game. Returns notes for the modder about
    /// what the copy keeps. Throws EditException when the item can't be added as given.
    /// </summary>
    public static IReadOnlyList<string> Add(Game game, Settings settings, ModProject project, IReadOnlyList<TableSource> sources, NewItem item)
    {
        var kind = Kinds(sources).FirstOrDefault(s => s.Id.Equals(item.Kind, StringComparison.OrdinalIgnoreCase))
                   ?? throw new EditException($"{item.Kind} isn't an item kind. Item kinds are the Items tables ending in Item, such as Items/UseItem, apart from the field pickups (heal, Col, sphere and skill point).");
        var number = item.Hanger is { } hanger ? Named(kind, hanger, project) : Numbered(sources, kind, item.Id);
        if (string.IsNullOrWhiteSpace(item.Name) || string.IsNullOrWhiteSpace(item.Description))
            throw new EditException("The item needs an English name and description.");

        var table = kind.Load(game);
        var from = table.Rows.FirstOrDefault(r => r.Key == item.From)
                   ?? throw new EditException($"{kind.Id} has no item {item.From} to copy.");
        var key = number.Key;
        if (table.Rows.Any(r => r.Key == key))
            throw new EditException($"{kind.Id} already has an item with ID {key}. The next free ID is {NextId(game, kind, project)}.");
        if (project.FindRow(kind.Id, key) is not null)
            throw new EditException($"This project already adds an item with ID {key} to {kind.Id}.");

        var nameKey = TextKey(from.Fields, "ItemKey", number.Text);
        var descriptionKey = TextKey(from.Fields, "DescriptionKey", number.Text);
        foreach (var textKey in new[] { nameKey, descriptionKey })
            if (game.HasText(textKey) || project.FindAddedText(Game.TextNamespace, textKey) is not null)
                throw new EditException(item.Hanger is null
                    ? $"The text key {textKey} is already taken, so ID {key} can't be used. Try another ID."
                    : $"The text key {textKey} is already taken. Try another name.");

        var row = new RowAddition(kind.Id, key, item.From, new Dictionary<string, string>
        {
            ["ID"] = key,
            ["ItemKey"] = nameKey,
            ["DescriptionKey"] = descriptionKey,
        });
        var asset = EditableAsset.Load(settings, new Usmap(settings.MappingsFile!), kind.Target!.File);
        if (asset.Check(kind.Target, number.Sample(row)) is { } problem)
            throw new EditException(problem);

        var rows = new List<RowAddition> { row };
        rows.AddRange(Pictures(game, sources, project, kind, from, key, item.Hanger is not null));
        if (Enhancement(game, sources, kind, from, key) is { } enhancement)
            rows.Add(enhancement);
        var parts = Parts(game, kind, from, item, number.Padded) ?? Set(game, kind, from, item);
        if (parts is null && item.OwnMesh)
            throw new EditException($"A mesh of its own only works for weapons, shields and outfits so far, not {kind.Id}.");
        if (parts is not null && AssetCopier.Check(game, settings, AssetRegistry.Read(game.Provider.SaveAsset(AssetRegistry.File)), number.Sample(parts)) is { } partsProblem)
            throw new EditException(partsProblem);

        if (item.Hanger is { } named)
            project.SetHanger(new HangerItem(named, number.Pool.Kind));
        foreach (var added in rows)
            project.SetRow(added);
        if (parts is not null)
            project.SetAsset(parts);
        project.SetAddedText(Text(nameKey, item.Name, item.Translations.ToDictionary(t => t.Key, t => t.Value.Name)));
        project.SetAddedText(Text(descriptionKey, item.Description, item.Translations.ToDictionary(t => t.Key, t => t.Value.Description)));

        var source = from.Text.GetValueOrDefault("ItemKey", item.From);
        var notes = new List<string>();
        if (item.Hanger is not null)
            notes.Add("It has a name instead of a number. Patch gives it a number on each player's PC, the same with the same mods, so no other mod or game update can take it. Installing from Cardinal runs Patch; players press it after installing, as for any mod with new assets.");
        notes.AddRange(new List<string>
        {
            $"It starts as a copy of {source}, so it has that item's icon, rarity, prices and effects until you change them. An icon of its own is a new texture, which The Seed can make (see the README).",
        });
        if (rows.Count > 1)
            notes.Add($"It also copies {source}'s rows in {string.Join(", ", rows.Skip(1).Select(r => r.Table).Distinct())}, which the game looks up by ID.");
        if (parts is not null && Outfits.ContainsKey(kind.Name))
            notes.Add(item.OwnMesh
                ? $"It wears {string.Join(" and ", parts.Fields.Where(f => f.Key.EndsWith("[0]")).Select(f => f.Value[..f.Value.LastIndexOf('.')]))} (one for each body), for your mod to ship, each with its MorphData. The Seed makes both from a .glb (see the README); without them the outfit has nothing to show."
                : $"It wears {source}'s look through an outfit set of its own, a copy of {parts.From}, so meshes of its own can be set there later.");
        else if (parts is not null)
            notes.Add(item.OwnMesh
                ? $"Its model is {parts.Fields.Single().Value}, for your mod to ship. Without it the item has no model to show."
                : $"It shows {source}'s model through its own copy of {parts.From}, so a mesh of its own can be set there later.");
        if (parts is not null && item.Hanger is null)
            notes.Add("Players need the registry patch for the game to find its model. Installing from Cardinal updates it; otherwise press Patch new assets.");
        notes.Add($"To hand it out, sell it in a shop (Shops... on the Mod tab), add it to a chest or an enemy's drops with a list entry, or point a recipe's result at it (its ItemData.ItemId, as {key}).");
        return notes;
    }

    // An item's number as the project writes it: a plain ID, or a mod item's name for Patch to fill in. Text is what
    // its text keys end in, which for a mod item is its name, since the game never builds a text key from a number.
    sealed record Number(string Key, string Text, string Padded, string? Hanger = null, Hangers.Pool? Pool = null)
    {
        // A change as it'd look with a number, for checks that need one: the pool's first does.
        public RowAddition Sample(RowAddition row) => Hanger is null ? row : Resolved(p => p.SetRow(row)).AddedRows[0];

        public AssetCopy Sample(AssetCopy copy) => Hanger is null ? copy : Resolved(p => p.SetAsset(copy)).AddedAssets[0];

        ModProject Resolved(Action<ModProject> add)
        {
            var probe = new ModProject();
            add(probe);
            return Hangers.Resolve(probe, new Dictionary<string, int> { [Hanger!] = Pool!.First });
        }
    }

    static Number Numbered(IReadOnlyList<TableSource> sources, TableSource kind, int id)
    {
        if (id <= 0)
            throw new EditException("The ID must be a whole number above 0.");
        if (id > MaxCraftableId && Craftable(sources, kind))
            throw new EditException($"{kind.Name} can be crafted, and the game keeps recipes as 16-bit numbers, so its ID can't go above {MaxCraftableId}.");
        var key = id.ToString(CultureInfo.InvariantCulture);
        return new Number(key, key, id.ToString("00000", CultureInfo.InvariantCulture));
    }

    // Outfits are numbered by set, the three pieces sharing one: item = set × 1000 + 1.
    static Number Named(TableSource kind, string hanger, ModProject project)
    {
        if (!Hangers.Named(hanger))
            throw new EditException($"{hanger} can't name a mod item. Names look like author.mod:item, in lower case.");
        if (project.Hangers.Any(h => h.Name == hanger))
            throw new EditException($"This project already adds {hanger}.");
        var outfit = kind.Name is "UpperItem" or "LowerItem" or "GloveItem";
        if (!Nameable(kind))
            throw new EditException($"{kind.Name} can't be a mod item with a name yet. Give it an ID instead.");
        var pool = Hangers.For(outfit ? "OutfitSet" : kind.Name)!;
        var token = $"{{@{hanger}}}";
        return new Number(outfit ? token + "001" : token, HangerText().Replace(hanger, "_"), $"{{@{hanger}:00000}}", hanger, pool);
    }

    [GeneratedRegex(@"[.:\-]")]
    private static partial Regex HangerText();

    // The game's own keys end in the item's ID, as in ItemName_Heal_1, so the new key just swaps in the new one.
    static string TextKey(JObject fields, string field, string number)
    {
        var key = fields[field]?.ToString();
        if (string.IsNullOrEmpty(key) || key == "None")
            throw new EditException($"The item to copy has no {field}, so Cardinal can't give the new one its own text.");
        return TrailingNumber().IsMatch(key) ? TrailingNumber().Replace(key, "_" + number) : $"{key}_{number}";
    }

    [GeneratedRegex(@"_\d+$")]
    private static partial Regex TrailingNumber();

    static AddedText Text(string key, string english, Dictionary<string, string> translations)
    {
        var lines = translations.Where(t => !string.IsNullOrWhiteSpace(t.Value) && t.Key != GameText.English)
            .ToDictionary(t => t.Key, t => t.Value);
        lines[GameText.English] = english;
        return new AddedText(Game.TextNamespace, key, lines);
    }

    // MaceWeaponItem is Mace and ShieldItem is Shield, as the tables and assets named after each kind spell it.
    static string Stem(TableSource kind) =>
        kind.Name.EndsWith("WeaponItem") ? kind.Name[..^"WeaponItem".Length] : kind.Name[..^"Item".Length];

    const string PartsFolder = "/Game/ROD/DataAssets/AvatarParts/Equipment/";

    static string PartsName(TableSource kind, int id) => $"AvatarParts_{Stem(kind)}_{id:00000}";

    static string PartsPackage(TableSource kind, string padded) => $"{PartsFolder}{Stem(kind)}/AvatarParts_{Stem(kind)}_{padded}";

    /// <summary>Whether the item finds its model through an asset of its own, as weapons and shields do, so a copy can have its own mesh.</summary>
    public static bool HasModel(Game game, TableSource kind, TableRow from) =>
        game.Provider.Files.ContainsKey(AssetCopier.File(PartsPackage(kind, Id(from.Fields["ID"]?.ToString() ?? "").ToString("00000", CultureInfo.InvariantCulture))));

    // Weapons and shields find their model through an asset named by item ID, like AvatarParts_Mace_00002 for mace 2,
    // so the new item needs a copy of its own. Meshes are numbered by ID too (SK_ITM_WH004002), so a mesh of its own just
    // takes the same name with the new ID. Tidy!
    static AssetCopy? Parts(Game game, TableSource kind, TableRow from, NewItem item, string padded)
    {
        if (!HasModel(game, kind, from))
            return null;
        var fromId = Id(from.Fields["ID"]!.ToString());
        var source = PartsPackage(kind, fromId.ToString("00000", CultureInfo.InvariantCulture));
        var copy = new AssetCopy(source, PartsPackage(kind, padded));
        if (!item.OwnMesh)
            return copy;
        if (item.Hanger is not null)
            throw new EditException("A mesh of its own for an item with a name comes with mesh import. For now it shows the copied item's model.");

        if (item.Id > 999)
            throw new EditException("Meshes are numbered with three digits, so an item with a mesh of its own needs an ID up to 999.");
        var export = game.Package(AssetCopier.File(source)).GetExports().First(e => source.EndsWith("/" + e.Name));
        var field = export.Properties.Select(p => p.Name.Text).FirstOrDefault(n => n.EndsWith("Mesh"))
                    ?? throw new EditException($"{source} names no mesh to replace.");
        var mesh = export.GetOrDefault<FSoftObjectPath>(field).AssetPathName.Text;
        var own = MeshNumber(fromId).Replace(mesh, item.Id.ToString("000", CultureInfo.InvariantCulture));
        if (own == mesh)
            throw new EditException($"{source}'s mesh, {mesh}, isn't numbered by item ID, so Cardinal can't name one for the new item.");
        if (game.Provider.Files.ContainsKey(AssetCopier.File(own[..own.LastIndexOf('.')])))
            throw new EditException($"The game already has a mesh {own}. Try another ID.");
        return copy with { Fields = new() { [field] = own } };
    }

    // Outfits find their look through a set numbered by ID ÷ 1000 (AvatarMesh_Upper001 for top 1001) that holds a mesh and
    // its MorphData for each body. A new outfit gets a set of its own: otherwise it shows someone else's, or, for a set
    // that doesn't exist, locks the menu the moment it's equipped (╥﹏╥)
    sealed record OutfitKind(string Folder, string Male, string Female);

    static readonly Dictionary<string, OutfitKind> Outfits = new()
    {
        ["UpperItem"] = new("Upper", "UM", "UF"),
        ["LowerItem"] = new("Lower", "LM", "LF"),
        ["GloveItem"] = new("Gloves", "GM", "GF"),
    };

    static string SetName(OutfitKind outfit, string set) => $"AvatarMesh_{outfit.Folder}{set}";

    static AssetCopy? Set(Game game, TableSource kind, TableRow from, NewItem item)
    {
        if (!Outfits.TryGetValue(kind.Name, out var outfit))
            return null;
        var fromSet = (Id(from.Fields["ID"]?.ToString() ?? "") / 1000).ToString("000", CultureInfo.InvariantCulture);
        // DLC sets live under ROD/DLC1, so the set is looked up by name rather than built from a path.
        var source = game.Provider.Files.Keys.FirstOrDefault(f => f.EndsWith($"/{SetName(outfit, fromSet)}.uasset", StringComparison.OrdinalIgnoreCase))
                     ?? throw new EditException($"{kind.Id} {from.Key} has no outfit set {SetName(outfit, fromSet)} to copy.");
        var set = item.Hanger is { } named ? $"{{@{named}:000}}" : (item.Id / 1000).ToString("000", CultureInfo.InvariantCulture);
        if (item.Hanger is null && (item.Id % 1000 != 1 || game.Provider.Files.Keys.Any(f => f.EndsWith($"/{SetName(outfit, set)}.uasset", StringComparison.OrdinalIgnoreCase))))
            throw new EditException($"Outfits are numbered by set, as set × 1000 + 1, and each needs a set of its own, so {item.Id} won't do. The next free ID is {NextId(game, kind, new ModProject())}.");
        var copy = new AssetCopy(AssetCopier.Spelled(game, "/Game/" + source[Game.ContentRoot.Length..^".uasset".Length]),
            $"/Game/ROD/DataAssets/AvatarParts/Costumes/{outfit.Folder}/{SetName(outfit, set)}");
        if (!item.OwnMesh)
            return copy;
        if (item.Hanger is not null)
            throw new EditException("An outfit with a name can't have meshes of its own yet: they're named after its set, which Patch only numbers on each PC. Give it an ID instead.");
        string Mesh(string body) => $"/Game/ROD/CHR/Humans/Costumes/{outfit.Folder}/{body}{set}001/SK_CHR_{body}{set}001";
        return copy with
        {
            Fields = new()
            {
                ["MaleAvatarMeshes[0]"] = $"{Mesh(outfit.Male)}.SK_CHR_{outfit.Male}{set}001",
                ["MaleMorphToolsRuntimeData"] = $"{Mesh(outfit.Male)}_MorphData.SK_CHR_{outfit.Male}{set}001_MorphData",
                ["FemaleAvatarMeshes[0]"] = $"{Mesh(outfit.Female)}.SK_CHR_{outfit.Female}{set}001",
                ["FemaleMorphToolsRuntimeData"] = $"{Mesh(outfit.Female)}_MorphData.SK_CHR_{outfit.Female}{set}001_MorphData",
            },
        };
    }

    // The last three digits of a mesh's number, as in the 002 of WH004002, in both its folder and its name.
    static Regex MeshNumber(int id) => new($@"(?<=[A-Z]{{2}}\d{{3}}){id:000}(?=[/.]|$)");

    // Every weapon needs an upgrade row under its ID, its attack at each level. Forget it and the game crashes the instant
    // you equip it: EXCEPTION_ACCESS_VIOLATION reading 0x18, no log, no goodbye (；´Д｀)
    static RowAddition? Enhancement(Game game, IReadOnlyList<TableSource> sources, TableSource kind, TableRow from, string id) =>
        sources.FirstOrDefault(s => s.Group == kind.Group && s.Target is not null && s.Name == kind.Name[..^"Item".Length] + "Enhancement") is { } table
        && table.Load(game).Rows.Any(r => r.Key == from.Key)
            ? new RowAddition(table.Id, id, from.Key, [])
            : null;

    // Weapons and gear look up their menu pictures by ID in tables like DT_OneHandedSwordThumbnail, so the copy gets rows there too.
    // A mod item's rows go under its name too, so two mods never both take the same next free row.
    static IEnumerable<RowAddition> Pictures(Game game, IReadOnlyList<TableSource> sources, ModProject project, TableSource kind, TableRow from, string id, bool named)
    {
        var stem = Stem(kind);
        var names = new[] { $"DT_{stem}Thumbnail", $"DT_Gendered{stem}Thumbnail", $"DT_{stem}Impostor" };
        var fromId = from.Fields["ID"]?.ToString();
        foreach (var source in sources.Where(s => s.Target is not null && names.Contains(s.Name)))
        {
            var table = source.Load(game);
            var match = table.Rows.FirstOrDefault(r => r.Fields["ID"]?.ToString() == fromId);
            if (match is null)
                continue;
            var next = table.Rows.Select(r => Id(r.Key))
                .Concat(project.AddedRows.Where(r => r.Table == source.Id).Select(r => Id(r.Key)))
                .DefaultIfEmpty(-1).Max() + 1;
            yield return new RowAddition(source.Id, named ? id : next.ToString(CultureInfo.InvariantCulture), match.Key,
                new Dictionary<string, string> { ["ID"] = id });
        }
    }
}
