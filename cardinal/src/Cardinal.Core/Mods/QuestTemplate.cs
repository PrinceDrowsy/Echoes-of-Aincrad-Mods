using System.Globalization;
using System.Text.RegularExpressions;
using Cardinal.Scripts;
using CUE4Parse.UE4.Assets.Exports;
using Newtonsoft.Json.Linq;

namespace Cardinal.Mods;

/// <summary>A new side quest: the side quest it copies (its number, as in 20020), its own number, and its name and description.</summary>
public sealed record NewQuest(int From, int Id, string Name, string Description);

/// <summary>
/// The "new quest" template. A side quest is four assets that point at each other: the playable QST_Free_2NNNN, its
/// parent QST_Sub_NNNN, the parent's DA_QuestAsset_Sub_NNNN and that asset's Flow_QST_Sub_NNNN. The copies point at each
/// other in turn, so the new quest runs a story of its own. ✧(•̀ω•́)
/// </summary>
public static partial class QuestTemplate
{
    /// <summary>New quests count from here: past the game's 1-60 and both DLCs' 61-73, with room for more DLC.</summary>
    public const int First = 20900;

    const string Free = "/Game/ROD/DataAssets/Quests/Free/Free_Sub/QST_Free_", Sub = "/Game/ROD/DataAssets/Quests/Sub/QST_Sub_",
        Asset = "/Game/ROD/DataAssets/QuestAssets/Sub/DA_QuestAsset_Sub_", Flow = "/Game/ROD/Flow/FlowGraphs/Quest/Sub/Flow_QST_Sub_";

    // The game reads a quest number's first digit as its type (2 = side quest); its name keys go by the last four digits.
    static string Short(int id) => (id % 10000).ToString("0000", CultureInfo.InvariantCulture);

    /// <summary>The first number from First up that no side quest uses: the game's, its DLCs', or the project's own.</summary>
    public static int NextId(Game game, ModProject project)
    {
        var taken = Taken(game, project);
        var id = First;
        while (taken.Contains(id % 10000))
            id++;
        return id;
    }

    // Taken by last four digits, since two numbers sharing them would share a name: every quest asset the game ships (DLC
    // folders included), the DLC quests GameConfig keeps in ExploreQuests, and the project's own.
    static HashSet<int> Taken(Game game, ModProject project)
    {
        var taken = game.Provider.Files.Keys.Select(f => QuestFile().Match(f)).Where(m => m.Success)
            .Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) % 10000).ToHashSet();
        // GameConfig is a Blueprint, so its values sit on its defaults object.
        var explore = game.Provider.LoadPackage(game.Spelling(AssetCopier.File("/Game/ROD/DataAssets/GameConfig"))).GetExports()
            .First(e => e.Name.StartsWith("Default__")).Properties.FirstOrDefault(p => p.Name.Text == "ExploreQuests")?.Tag?.GenericValue;
        foreach (var number in (explore is null ? null : JToken.FromObject(explore) as JContainer)?.Descendants().OfType<JValue>() ?? [])
            if (number.Type == JTokenType.Integer && (int)number is >= 20000 and < 30000 and var quest)
                taken.Add(quest % 10000);
        taken.UnionWith(project.AddedAssets.Select(a => QuestPackage().Match(a.Package)).Where(m => m.Success)
            .Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) % 10000));
        return taken;
    }

    /// <summary>The side quest a Quests table row stands for: QST_Free_20020 or its parent QST_Sub_0020 are both 20020. Null for other quests.</summary>
    public static int? Number(string row) =>
        row.StartsWith("QST_Free_2") && int.TryParse(row["QST_Free_".Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var free) && free < 30000 ? free
        : row.StartsWith("QST_Sub_") && int.TryParse(row["QST_Sub_".Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var sub) ? 20000 + sub
        : null;

    /// <summary>The project's new quests, by number, with their English names.</summary>
    public static IReadOnlyList<(int Id, string Name)> Made(ModProject project) =>
        project.AddedAssets.Select(a => QuestPackage().Match(a.Package)).Where(m => m.Success && m.Value.StartsWith("/QST_Free_"))
            .Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))
            .Select(id => (id, project.FindAddedText(Game.TextNamespace, "QuestName_Sub_" + Short(id))?.English ?? "")).ToList();

    /// <summary>The side quest a project's quest copies, and its own flow's package, or null when the project has no quest of that number.</summary>
    public static (int From, string Flow)? Made(ModProject project, int quest) =>
        project.FindAsset(Free + quest) is { } playable && QuestPackage().Match(playable.From) is { Success: true } source
            ? (int.Parse(source.Groups[1].Value, CultureInfo.InvariantCulture), Flow + Short(quest))
            : null;

    /// <summary>Adds the quest to the project, after checking it against the unmodded game. Returns notes for the modder.</summary>
    public static IReadOnlyList<string> Add(Game game, Settings settings, ModProject project, NewQuest quest)
    {
        if (quest.From is < 20000 or >= 30000 || quest.Id is < 20000 or >= 30000)
            throw new EditException("Side quests are numbered 20000 to 29999: the game reads the first digit as the quest's type, and 2 is a side quest.");
        if (string.IsNullOrWhiteSpace(quest.Name))
            throw new EditException("The quest needs an English name.");
        var (from, id) = (Short(quest.From), Short(quest.Id));
        if (Taken(game, project).Contains(quest.Id % 10000))
            throw new EditException($"Quest number {quest.Id} is taken, or shares its last four digits ({id}), and so its name, with one that is. The next free one is {NextId(game, project)}.");
        string Source(string prefix, string number) =>
            game.Provider.Files.Keys.FirstOrDefault(f => f.EndsWith($"/{prefix[(prefix.LastIndexOf('/') + 1)..]}{number}.uasset", StringComparison.OrdinalIgnoreCase)) is { } file
                ? "/Game/" + file[Game.ContentRoot.Length..^".uasset".Length]
                : throw new EditException($"There's no side quest {quest.From} to copy ({prefix[(prefix.LastIndexOf('/') + 1)..]}{number} is missing).");

        // New quests live in the base folders whatever they copy: the game builds a quest asset's path from its QST_ name,
        // with DLC1/ in front only for quests that live there.
        var flow = new AssetCopy(Source(Flow, from), Flow + id);
        var asset = new AssetCopy(Source(Asset, from), Asset + id) { Fields = { ["QuestFlowGraph"] = flow.Package } };
        // Start Quest names a quest by the key its data holds, so both quest assets name the new keys, not the copied quest's.
        var named = new Dictionary<string, string> { ["QuestData.NameKey"] = "QuestName_Sub_" + id, ["QuestData.DescriptionKey"] = "QuestDescription_Sub_" + id };
        var parent = new AssetCopy(Source(Sub, from), Sub + id) { Fields = new(named) { ["QuestAsset"] = asset.Package } };
        var playable = new AssetCopy(Source(Free, quest.From.ToString(CultureInfo.InvariantCulture)), Free + quest.Id) { Fields = new(named) { ["ParentData"] = parent.Package } };
        var copies = new[] { flow, asset, parent, playable };
        var registry = AssetRegistry.Read(game.Provider.SaveAsset(AssetRegistry.File));
        foreach (var copy in copies)
            if (AssetCopier.Check(game, settings, registry, copy, copies) is { } problem)
                throw new EditException($"{copy.Name}: {problem}");

        // Steps in the copied flow that name the old quest by number name the new one.
        var number = quest.From.ToString(CultureInfo.InvariantCulture);
        var steps = Script.Load(game, LineTemplate.Find(game, "Flow_QST_Sub_" + from)).Steps;
        var retargets = steps.Select(step => new NodeChange(flow.Package, step.Id, null,
                step.Fields.Descendants().OfType<JValue>().Where(v => v.ToString(CultureInfo.InvariantCulture) == number)
                    .ToDictionary(v => v.Path[step.Fields.Path.Length..].TrimStart('.'), _ => quest.Id.ToString(CultureInfo.InvariantCulture)), []))
            .Where(change => change.Fields.Count > 0).ToList();

        foreach (var copy in copies)
            project.SetAsset(copy);
        retargets.ForEach(project.SetNode);
        project.SetAddedText(new AddedText(Game.TextNamespace, "QuestName_Sub_" + id, new() { [Text.GameText.English] = quest.Name.Trim() }));
        project.SetAddedText(new AddedText(Game.TextNamespace, "QuestDescription_Sub_" + id, new() { [Text.GameText.English] = quest.Description.Trim() }));
        return
        [
            $"Quest {quest.Id} copies side quest {quest.From}: same place, enemies, goal and rewards, running its own copy of the story, Flow_QST_Sub_{id}" +
            (retargets.Count > 0 ? $", where {retargets.Count} {(retargets.Count == 1 ? "step" : "steps")} that named quest {quest.From} now name {quest.Id}." : "."),
            $"Its name and description are QuestName_Sub_{id} and QuestDescription_Sub_{id} in {Game.TextNamespace}. Translate them on the Text tab.",
            $"Change what it asks with asset set on {parent.Package} (enemies in QuestData.MobCharMap, a boss in QuestData.PlacementCharMap, items in QuestData.ClearCondition), and its story on the Scripts tab.",
            $"Nobody hands it out yet: give it to a new NPC (New NPC's Gives a quest, or new npc --gives {quest.Id}), who talks the way the giver of quest {quest.From} does.",
        ];
    }

    [GeneratedRegex(@"/QST_(?:Free|Sub)_(\d+)\.uasset$", RegexOptions.IgnoreCase)]
    private static partial Regex QuestFile();

    [GeneratedRegex(@"/QST_(?:Free|Sub)_(\d+)$", RegexOptions.IgnoreCase)]
    private static partial Regex QuestPackage();
}
