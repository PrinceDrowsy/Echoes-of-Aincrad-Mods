using System.Globalization;
using System.Text.RegularExpressions;
using Cardinal.Tables;
using UAssetAPI.Unversioned;

namespace Cardinal.Mods;

/// <summary>Something a list offers: what the game stores, and what a person reads.</summary>
public sealed record Choice(string Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>How many of an item. Item is the category and number the game points at it by, as in "ItemCategory_Material 17".</summary>
public sealed record Stack(string Item, int Num);

/// <summary>A place in a quest that rolls an enemy group: the value's path, the spot as a person reads it, and the lot it rolls.</summary>
public sealed record Spawn(string Path, string Spot, string Lot);

/// <summary>
/// One of the project's own side quests on a page: the items it asks you to bring, the enemy group rolled at every
/// spawn point and placement, its reward and its completion reward. Only the project's quests, like NPC looks, so
/// no game quest changes behind anyone's back. Changes go on the quest's copies, as values the copies set.
/// </summary>
public sealed record QuestPage(int Id, IReadOnlyList<Stack> Bring, IReadOnlyList<Spawn> Spawns, Stack Reward, Stack Completion);

public static partial class QuestPages
{
    const string Free = "/Game/ROD/DataAssets/Quests/Free/Free_Sub/QST_Free_", Sub = "/Game/ROD/DataAssets/Quests/Sub/QST_Sub_";
    const string Bring = "QuestData.ClearCondition.TargetItems", Reward = "QuestData.BaseReward", Completion = "QuestData.Accomplish";

    /// <summary>The quest as the game will play it: the copies' own values over what they copied.</summary>
    public static QuestPage Read(Settings settings, ModProject project, int id)
    {
        var (playable, parent) = Copies(project, id);
        var mine = Values(settings, project, playable);
        var theirs = Values(settings, project, parent);
        return new QuestPage(id, Stacks(mine), Spawns(theirs), Item(theirs, Reward), Item(theirs, Completion));
    }

    /// <summary>Puts the page on the quest's copies, all or nothing. Throws EditException when a value doesn't fit.</summary>
    public static void Set(Game game, Settings settings, ModProject project, QuestPage page)
    {
        if (page.Bring.Count == 0 && Read(settings, project, page.Id).Bring.Count > 0)
            throw new EditException("The quest needs at least one item to bring; its goal is built around them.");
        var (playable, parent) = Copies(project, page.Id);
        var entries = new List<ListEntry>();
        // Both copies ask for the same items, so the quest board and the quest itself agree.
        var copies = new[] { playable, parent }.Select(copy =>
        {
            var held = Stacks(Values(settings, null, copy)).Count;
            var fields = new Dictionary<string, string>(copy.Fields.Where(f => !f.Key.StartsWith(Bring)));
            foreach (var (stack, i) in page.Bring.Take(held).Select((s, i) => (s, i)))
                Put(fields, $"{Bring}[{i}]", stack);
            if (page.Bring.Count < held)
                fields[Bring] = $"[..{page.Bring.Count}]";
            entries.AddRange(page.Bring.Skip(held).Select(stack => new ListEntry(copy.Package, "", Bring, 0, Put([], "", stack))));
            return copy with { Fields = fields };
        }).ToArray();
        foreach (var spawn in page.Spawns)
            copies[1].Fields[spawn.Path] = spawn.Lot;
        Put(copies[1].Fields, Reward, page.Reward);
        Put(copies[1].Fields, Completion, page.Completion);

        var registry = AssetRegistry.Read(game.Provider.SaveAsset(AssetRegistry.File));
        foreach (var copy in copies)
            if (AssetCopier.Check(game, settings, registry, copy, project.AddedAssets) is { } problem)
                throw new EditException(problem);
        foreach (var old in project.AddedListEntries.Where(e => copies.Any(c => c.Package == e.Table) && e.Row.Length == 0 && e.List == Bring).ToList())
            project.RemoveListEntry(old.Label);
        foreach (var copy in copies)
            project.SetAsset(copy);
        entries.ForEach(project.SetListEntry);
    }

    /// <summary>Every item there is, by name, the project's own new ones last, by the category and number the game points at them by.</summary>
    public static IReadOnlyList<Choice> Items(Game game, ModProject project)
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

    /// <summary>Every enemy group lot, named by the enemies it can roll, as in "Troll Reaver, Ruin Kobold Trooper".</summary>
    public static IReadOnlyList<Choice> Lots(Game game)
    {
        var sources = TableCatalog.Discover(game).Where(s => s.Group == "Enemies").ToList();
        var groups = sources.Where(s => s.Name.StartsWith("DT_CharacterGroupTable_")).SelectMany(s => s.Load(game).Rows)
            .GroupBy(r => r.Key).ToDictionary(g => g.Key, g => g.First());
        string? Enemy(string? path) => path is not null && Blueprint().Match(path) is { Success: true } m ? game.Text("EnemyName_" + m.Groups[1].Value) : null;
        IEnumerable<string> Named(string group) => groups.TryGetValue(group, out var row)
            ? (row.Fields["Characters"] ?? new Newtonsoft.Json.Linq.JArray()).Select(c => Enemy(c["Character"] switch
            {
                Newtonsoft.Json.Linq.JObject reference => (string?)reference["ObjectPath"],
                var path => (string?)path,
            })).OfType<string>()
            : [];
        return sources.Where(s => s.Name.StartsWith("DT_CharacterGroupLotTable_")).SelectMany(s => s.Load(game).Rows)
            .DistinctBy(r => r.Key)
            .Select(r => (r.Key, Names: (r.Fields["CharacterGroupKeyWeights"] ?? new Newtonsoft.Json.Linq.JArray())
                .SelectMany(w => Named((string?)w["LotKey"] ?? "")).Distinct().ToList()))
            .Select(l => new Choice(l.Key, l.Names.Count > 0 ? $"{string.Join(", ", l.Names)} ({l.Key})" : l.Key))
            .OrderBy(c => c.Value, StringComparer.Ordinal).ToList();
    }

    static (AssetCopy Playable, AssetCopy Parent) Copies(ModProject project, int id) =>
        (project.FindAsset(Free + id) ?? throw new EditException($"Quest {id} isn't one of the project's own quests."),
         project.FindAsset(Sub + (id % 10000).ToString("0000", CultureInfo.InvariantCulture))
         ?? throw new EditException($"Quest {id}'s parent isn't in the project."));

    // A copy's values as the build will leave them: what it copied, its own fields over those, its list cut short where
    // it cuts it, and the project's entries on the end.
    static Dictionary<string, string> Values(Settings settings, ModProject? project, AssetCopy copy)
    {
        var source = EditableAsset.Load(settings, new Usmap(settings.MappingsFile!), AssetCopier.File(copy.From));
        var values = source.Values().ToDictionary(v => v.Path, v => v.Value);
        if (project is null)
            return values;
        foreach (var (path, value) in copy.Fields)
            if (ModEdit.Kept(value) is { } kept)
                foreach (var cut in values.Keys.Where(k => k.StartsWith(path + "[") && Index(k, path) >= kept).ToList())
                    values.Remove(cut);
            else
                values[path] = value;
        var next = Stacks(values).Count;
        foreach (var entry in project.AddedListEntries.Where(e => e.Table == copy.Package && e.Row.Length == 0 && e.List == Bring))
        {
            foreach (var (field, value) in entry.Fields)
                values[$"{Bring}[{next}].{field}"] = value;
            next++;
        }
        return values;
    }

    static int Index(string path, string list) =>
        int.Parse(path[(list.Length + 1)..path.IndexOf(']', list.Length)], CultureInfo.InvariantCulture);

    static List<Stack> Stacks(Dictionary<string, string> values) =>
        Enumerable.Range(0, int.MaxValue).TakeWhile(i => values.ContainsKey($"{Bring}[{i}].ItemId")).Select(i => Item(values, $"{Bring}[{i}]")).ToList();

    static Stack Item(Dictionary<string, string> values, string at) =>
        new($"{values.GetValueOrDefault(at + ".Category", "ItemCategory_Invalid")} {values.GetValueOrDefault(at + ".ItemId", "0")}",
            int.TryParse(values.GetValueOrDefault(at + ".Num"), out var num) ? num : 1);

    static Dictionary<string, string> Put(Dictionary<string, string> fields, string at, Stack stack)
    {
        var dot = at.Length == 0 ? "" : at + ".";
        var cut = stack.Item.IndexOf(' ');
        fields[dot + "Category"] = stack.Item[..cut];
        fields[dot + "ItemId"] = stack.Item[(cut + 1)..];
        fields[dot + "Num"] = stack.Num.ToString(CultureInfo.InvariantCulture);
        return fields;
    }

    // Every value that names an enemy group lot: spawn points (normal and rush) and placements, bosses and elites.
    static List<Spawn> Spawns(Dictionary<string, string> values) =>
        values.Select(v => (v.Key, v.Value, Match: LotPath().Match(v.Key))).Where(v => v.Value.Length > 0 && v.Match.Success)
            .Select(v => new Spawn(v.Key, v.Match.Groups["spot"].Value + (v.Match.Groups["rush"].Success ? ", rush" : ""), v.Value))
            .OrderBy(s => s.Spot, StringComparer.Ordinal).ToList();

    static string Short(TableSource kind) => ItemTemplate.Category(kind)["ItemCategory_".Length..];

    [GeneratedRegex(@"^QuestData\.(?:MobCharMap|PlacementCharMap)\[(?<spot>[^\]]+)\]\.(?:(?<rush>Rush)|Normal)?(?:EnemyAssignParams\.FloorCharAssignParams\[\d+\]\.MazeDepthCharGroupLotKeys\[\d+\]|CharGroupLotKey)$")]
    private static partial Regex LotPath();

    [GeneratedRegex(@"(?<=[a-z])([A-Z])")]
    private static partial Regex Words();

    [GeneratedRegex(@"/BP_E(\d{6})\.")]
    private static partial Regex Blueprint();
}
