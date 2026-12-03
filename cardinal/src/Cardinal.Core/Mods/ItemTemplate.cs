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
    /// The first ID after every ID the kind already has, counting the project's own new items. For weapons and shields it
    /// also skips IDs the game keeps for DLC, whose model assets sit in the registry even when the DLC doesn't. Craftable
    /// kinds only count IDs up to MaxCraftableId, since an official outlier above it (LowerItem 99001) mustn't push new ones past it.
    /// </summary>
    public static int NextId(Game game, TableSource kind, ModProject project)
    {
        var table = kind.Load(game);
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
        if (item.Id <= 0)
            throw new EditException("The ID must be a whole number above 0.");
        if (item.Id > MaxCraftableId && Craftable(sources, kind))
            throw new EditException($"{kind.Name} can be crafted, and the game keeps recipes as 16-bit numbers, so its ID can't go above {MaxCraftableId}.");
        if (string.IsNullOrWhiteSpace(item.Name) || string.IsNullOrWhiteSpace(item.Description))
            throw new EditException("The item needs an English name and description.");

        var table = kind.Load(game);
        var from = table.Rows.FirstOrDefault(r => r.Key == item.From)
                   ?? throw new EditException($"{kind.Id} has no item {item.From} to copy.");
        var key = item.Id.ToString(CultureInfo.InvariantCulture);
        if (table.Rows.Any(r => r.Key == key))
            throw new EditException($"{kind.Id} already has an item with ID {key}. The next free ID is {NextId(game, kind, project)}.");
        if (project.FindRow(kind.Id, key) is not null)
            throw new EditException($"This project already adds an item with ID {key} to {kind.Id}.");

        var nameKey = TextKey(from.Fields, "ItemKey", item.Id);
        var descriptionKey = TextKey(from.Fields, "DescriptionKey", item.Id);
        foreach (var textKey in new[] { nameKey, descriptionKey })
            if (game.HasText(textKey) || project.FindAddedText(Game.TextNamespace, textKey) is not null)
                throw new EditException($"The text key {textKey} is already taken, so ID {key} can't be used. Try another ID.");

        var row = new RowAddition(kind.Id, key, item.From, new Dictionary<string, string>
        {
            ["ID"] = key,
            ["ItemKey"] = nameKey,
            ["DescriptionKey"] = descriptionKey,
        });
        var asset = EditableAsset.Load(settings, new Usmap(settings.MappingsFile!), kind.Target!.File);
        if (asset.Check(kind.Target, row) is { } problem)
            throw new EditException(problem);

        var rows = new List<RowAddition> { row };
        rows.AddRange(Pictures(game, sources, project, kind, from, key));
        if (Enhancement(game, sources, kind, from, key) is { } enhancement)
            rows.Add(enhancement);
        var parts = Parts(game, kind, from, item);
        if (parts is null && item.OwnMesh)
            throw new EditException($"A mesh of its own only works for weapons and shields so far, not {kind.Id}.");
        if (parts is not null && AssetCopier.Check(game, settings, AssetRegistry.Read(game.Provider.SaveAsset(AssetRegistry.File)), parts) is { } partsProblem)
            throw new EditException(partsProblem);

        foreach (var added in rows)
            project.SetRow(added);
        if (parts is not null)
            project.SetAsset(parts);
        project.SetAddedText(Text(nameKey, item.Name, item.Translations.ToDictionary(t => t.Key, t => t.Value.Name)));
        project.SetAddedText(Text(descriptionKey, item.Description, item.Translations.ToDictionary(t => t.Key, t => t.Value.Description)));

        var source = from.Text.GetValueOrDefault("ItemKey", item.From);
        var notes = new List<string>
        {
            $"It starts as a copy of {source}, so it has that item's icon, rarity, prices and effects until you change them. An icon of its own is a new texture, which The Seed can make (see the README).",
        };
        if (rows.Count > 1)
            notes.Add($"It also copies {source}'s rows in {string.Join(", ", rows.Skip(1).Select(r => r.Table).Distinct())}, which the game looks up by ID.");
        if (parts is not null)
            notes.Add(item.OwnMesh
                ? $"Its model is {parts.Fields.Single().Value}, for your mod to ship. Without it the item has no model to show."
                : $"It shows {source}'s model through its own copy of {parts.From}, so a mesh of its own can be set there later.");
        if (parts is not null)
            notes.Add("Players need the registry patch for the game to find its model. Installing from Cardinal updates it; otherwise press Patch new assets.");
        notes.Add("The game can't hand it out yet: Cardinal can't add it to a shop, chest or drop list. Point an existing recipe's result at it (its ItemData.ItemId), or give it to yourself with a dev mod to test it.");
        return notes;
    }

    // The game's own keys end in the item's ID, as in ItemName_Heal_1, so the new key just swaps in the new one.
    static string TextKey(JObject fields, string field, int id)
    {
        var key = fields[field]?.ToString();
        if (string.IsNullOrEmpty(key) || key == "None")
            throw new EditException($"The item to copy has no {field}, so Cardinal can't give the new one its own text.");
        var number = id.ToString(CultureInfo.InvariantCulture);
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

    static string PartsPackage(TableSource kind, int id) => $"{PartsFolder}{Stem(kind)}/{PartsName(kind, id)}";

    /// <summary>Whether the item finds its model through an asset of its own, as weapons and shields do, so a copy can have its own mesh.</summary>
    public static bool HasModel(Game game, TableSource kind, TableRow from) =>
        game.Provider.Files.ContainsKey(AssetCopier.File(PartsPackage(kind, Id(from.Fields["ID"]?.ToString() ?? ""))));

    // Weapons and shields find their model through an asset named by item ID, like AvatarParts_Mace_00002 for mace 2,
    // so the new item needs a copy of its own. Meshes are numbered by ID too (SK_ITM_WH004002), so a mesh of its own just
    // takes the same name with the new ID. Tidy!
    static AssetCopy? Parts(Game game, TableSource kind, TableRow from, NewItem item)
    {
        if (!HasModel(game, kind, from))
            return null;
        var fromId = Id(from.Fields["ID"]!.ToString());
        var source = PartsPackage(kind, fromId);
        var copy = new AssetCopy(source, PartsPackage(kind, item.Id));
        if (!item.OwnMesh)
            return copy;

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
    static IEnumerable<RowAddition> Pictures(Game game, IReadOnlyList<TableSource> sources, ModProject project, TableSource kind, TableRow from, string id)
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
            yield return new RowAddition(source.Id, next.ToString(CultureInfo.InvariantCulture), match.Key,
                new Dictionary<string, string> { ["ID"] = id });
        }
    }
}
