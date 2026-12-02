using System.Globalization;
using Cardinal.Scripts;
using Cardinal.Tables;
using Newtonsoft.Json.Linq;

namespace Cardinal;

/// <summary>
/// One place that refers to something: a table row or a script step, the field there, and the row's name or the
/// step's kind. Field is written the way project edits write it, as in RecipeItems[1].ItemId.
/// </summary>
public sealed record Use(string Place, string Row, string Field, string Note);

/// <summary>
/// What the game's tables and scripts refer to, read once so each search is instant. Items are found by the category
/// and ID pairs that shops, drops, recipes and quests store; anything else by its exact text, such as a text key, a
/// character's ID, a row name or an asset's path. Reading takes a while, since it opens every table and script.
/// </summary>
public sealed class UsedBy
{
    const string ItemEnum = "EItemCategory";

    readonly Dictionary<(string Category, long Id), List<Use>> items = [];
    readonly Dictionary<string, List<Use>> values = new(StringComparer.OrdinalIgnoreCase);

    public static UsedBy Build(Game game, IEnumerable<TableSource> tables, IEnumerable<ScriptSource> scripts)
    {
        var index = new UsedBy();
        foreach (var source in tables)
            foreach (var row in source.Load(game).Rows)
                index.Add(row.Fields, "", new Use(source.Id, row.Key, "", row.Text.Values.FirstOrDefault() ?? ""));
        foreach (var source in scripts)
            foreach (var step in Script.Load(game, source).Steps)
                index.Add(step.Fields, "", new Use($"{source.Folder}/{source.Name}",
                    step.Number.ToString(CultureInfo.InvariantCulture), "", Script.KindName(step.Kind)));
        return index;
    }

    /// <summary>Where an item is referred to, by its category as the game spells it, such as ItemCategory_Mace.</summary>
    public IReadOnlyList<Use> Item(string category, long id) => items.GetValueOrDefault((category, id)) ?? [];

    /// <summary>Where a value is used, ignoring case. An asset path matches with or without its object name.</summary>
    public IReadOnlyList<Use> Value(string value) => values.GetValueOrDefault(Key(value.Trim())) ?? [];

    /// <summary>
    /// Where a row is used: an item by its category and ID, anything else by its key, as with a character group's.
    /// </summary>
    public IReadOnlyList<Use> Row(Game game, TableSource source, TableRow row) =>
        Category(game, source, row) is { } category && long.TryParse(row.Key, CultureInfo.InvariantCulture, out var id)
            ? Item(category, id)
            : Value(row.Key);

    /// <summary>
    /// The category other rows refer to an item row by, or null for rows that aren't items. Item rows store it as a
    /// number in the game's item category list; recipes don't store one, and go by the category of what they make.
    /// </summary>
    public static string? Category(Game game, TableSource source, TableRow row)
    {
        if (source.Group != "Items")
            return null;
        var names = game.Provider.MappingsForGame!.Enums[ItemEnum];
        if (row.Fields["Category"] is JValue { Type: JTokenType.Integer } number)
            return names.GetValueOrDefault((int)number);
        if (source.Name.EndsWith("Recipe") && row.Fields["ItemData"]?["Category"] is JValue { Type: JTokenType.String } made)
            return names.Values.FirstOrDefault(n => n == Enum((string)made!) + "Recipe");
        return null;
    }

    void Add(JToken token, string path, Use at)
    {
        switch (token)
        {
            case JObject obj:
                foreach (var (name, child) in obj)
                {
                    // {Category, ItemId} as in shops and drops, or a prefixed pair such as WeaponCategory and WeaponID.
                    if (name.EndsWith("Category") && child is JValue { Type: JTokenType.String } category
                        && ((string)category!).StartsWith(ItemEnum + "::") && Id(obj, name[..^"Category".Length]) is { } id)
                        Add(items, (Enum((string)category!), (long)id.Value), at with { Field = Join(path, id.Name) });
                    Add(child!, Join(path, name), at);
                }
                break;
            case JArray array:
                for (var i = 0; i < array.Count; i++)
                    Add(array[i], $"{path}[{i}]", at);
                break;
            case JValue { Type: JTokenType.String } value when Worth((string)value!):
                Add(values, Key((string)value!), at with { Field = path });
                break;
        }
    }

    static JProperty? Id(JObject obj, string prefix) =>
        new[] { prefix + "ItemId", prefix + "ID", prefix + "Id" }
            .Select(obj.Property)
            .FirstOrDefault(p => p?.Value.Type == JTokenType.Integer);

    static void Add<TKey>(Dictionary<TKey, List<Use>> index, TKey key, Use use) where TKey : notnull
    {
        if (!index.TryGetValue(key, out var uses))
            index[key] = uses = [];
        uses.Add(use);
    }

    // Enum values and empty names are everywhere, and nobody ever searches for them. Pure noise.
    static bool Worth(string value) => value.Length > 0 && value != "None" && !value.Contains("::");

    // /Game/Folder/Name.Name and /Game/Folder/Name.Name_C both mean the package /Game/Folder/Name.
    static string Key(string value)
    {
        var dot = value.LastIndexOf('.');
        return value.StartsWith('/') && dot > value.LastIndexOf('/') ? value[..dot] : value;
    }

    static string Enum(string value) => value[(value.LastIndexOf(':') + 1)..];

    static string Join(string path, string name) => path.Length == 0 ? name : $"{path}.{name}";
}
