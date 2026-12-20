using System.Globalization;
using System.Text.RegularExpressions;
using Cardinal.Scripts;
using Cardinal.Tables;
using CUE4Parse.UE4.Assets.Exports;
using Newtonsoft.Json.Linq;
using UAssetAPI.Unversioned;

namespace Cardinal.Mods;

/// <summary>
/// A new NPC: the NPC whose look it copies, its ID, where it stands (X Y Z), which way it faces (a turn in degrees, or
/// the copied NPC's) and the script it plays when talked to, or Cardinal's starter conversation without one.
/// </summary>
public sealed record NewNpc(string From, int Id, string At, double? Turn, string? Script = null);

/// <summary>
/// The "new npc" template. An NPC is an NPCData asset (its look and when it shows), an NPCAction asset (where it stands
/// and what it does there) and its ID on its town's list. Talking goes through a side story with the same ID, whose one
/// step names the conversation. Nothing in the game ever starts a modded story, so Cardinal's Errand does. (ง •̀_•́)ง
/// </summary>
public static partial class NpcTemplate
{
    /// <summary>New NPCs and their side stories count from here. Cardinal's Errand starts every story from here up, so the two must agree.</summary>
    public const int First = 90000;

    const string Root = "/Game/ROD/DataAssets/Character/NPC/", Stories = "Story/SubStories";

    // Side story 2004's first step is just its giver talking in Horunka, no quest strings attached, so it's the copy.
    const string Story = "2004";

    // A partner's little chat in town: speaker and hero face each other, the camera finds the speaker, two lines, done.
    // No quest, no choice, no story step to undo, which is just what a new NPC's first words want. Its lines are
    // Kirito's recordings, so the NPC gets words of their own in the main table and keeps none of his voice.
    const string Starter = "Event/Gev/PartnerStory/1001/Flow_gev_KRT_00_56000";
    static readonly string[] StarterLines = ["Hm? Oh, hello there.", "Take care out there."];
    const string Talk = "FlowNode_Talk_C", MainTable = "/Game/ROD/DataAssets/StringTable/ST_GeneralLocalizeList";

    sealed record Npc(int Id, string Town, string Folder, string Package);

    // Every NPCData_ asset in a numbered folder. The number is the town's: 002_Hornca's NPCs are on DT_NPC_002 and their
    // story steps say ERODTown 2. Folders past the towns (009_FacialCheck) hold NPCs no town lists.
    static IEnumerable<Npc> All(Game game) =>
        game.Provider.Files.Keys.Select(f => DataFile().Match(f)).Where(m => m.Success).Select(m => new Npc(
            int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture), m.Groups[2].Value, m.Groups[1].Value,
            $"{Root}Data/{m.Groups[1].Value}/NPCData_{m.Groups[3].Value}"));

    static IEnumerable<int> Taken(Game game, ModProject project) =>
        All(game).Select(n => n.Id).Concat(project.AddedAssets.Select(a => DataPackage().Match(a.Package)).Where(m => m.Success)
            .Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)));

    /// <summary>The first ID from First up that no NPC uses, the project's own new ones included.</summary>
    public static int NextId(Game game, ModProject project) =>
        Math.Max(First, Taken(game, project).DefaultIfEmpty(0).Max() + 1);

    /// <summary>
    /// Adds the NPC to the project, after checking it against the unmodded game. Returns notes for the modder about what
    /// the copy keeps. Throws EditException when the NPC can't be added as given.
    /// </summary>
    public static IReadOnlyList<string> Add(Game game, Settings settings, ModProject project, IReadOnlyList<TableSource> sources, NewNpc npc)
    {
        var from = All(game).FirstOrDefault(n => n.Id.ToString(CultureInfo.InvariantCulture) == npc.From)
                   ?? throw new EditException($"There's no NPC {npc.From}. An NPC's ID is the number in its NPCData_ asset, as in 2004.");
        var list = sources.FirstOrDefault(s => s.Id == $"Other/DT_NPC_{from.Town}")
                   ?? throw new EditException($"NPC {npc.From} doesn't stand in a town, so there's no town for a copy to stand in. Pick one who does.");
        if (npc.Id < First)
            throw new EditException($"New NPCs start at ID {First}, clear of the game's, and Cardinal's Errand only starts stories from there up.");
        var id = npc.Id.ToString(CultureInfo.InvariantCulture);
        var stories = sources.Single(s => s.Id == Stories);
        var storyRows = stories.Load(game).Rows;
        if (Taken(game, project).Contains(npc.Id) || storyRows.Any(r => r.Key == id) || project.FindRow(Stories, id) is not null)
            throw new EditException($"NPC ID {id} is already taken. The next free one is {NextId(game, project)}.");
        var script = LineTemplate.Find(game, npc.Script ?? Starter);
        var steps = Script.Load(game, script).Steps;
        var lines = steps.Where(s => s.Kind == Talk).ToList();
        // The NPC the script talks through: the copied one when they speak in it, else whoever says most of its lines.
        var speaker = lines.Any(s => Names((s.Fields["Target"] as JObject)!, npc.From)) ? npc.From
            : lines.Select(s => (string?)s.Fields["Target"]?["ID"]).OfType<string>().GroupBy(who => who).MaxBy(g => g.Count())?.Key
              ?? throw new EditException($"{script.Name} has no lines for the NPC to say.");

        var source = Fields(game, from.Package);
        var place = Place(source) ?? throw new EditException($"NPC {npc.From} has no place to stand. Pick one who does.");
        var data = $"{Root}Data/{from.Folder}/NPCData_{id}";
        var action = $"{Root}Action/{from.Folder}/NPCAction_{id}_1";

        // The game finds an NPC's data by NameKey NPC<id>, so a copy that kept the original's would stand in for it.
        // One place, from the start of the story, whatever its own story's step: the copied NPC's comings and goings
        // belong to the copied NPC.
        var look = new AssetCopy(from.Package, data)
        {
            Fields =
            {
                ["NameKey"] = "NPC" + id,
                ["SubStoryID"] = id,
                ["Role"] = "Quest",
                ["SequenceData"] = "[..1]",
                ["SequenceData[0].Min"] = "0",
                ["SequenceData[0].Max"] = "-1",
                ["SequenceData[0].MultiMain"] = "[]",
                ["SequenceData[0].SubMin"] = "-1",
                ["SequenceData[0].SubMax"] = "-1",
                ["SequenceData[0].OtherSub"] = "[]",
                ["SequenceData[0].Actions"] = action,
            },
        };
        var stand = new AssetCopy(place, action) { Fields = { ["RootData"] = "[..1]", ["RootData[0].Location"] = npc.At } };
        if (npc.Turn is { } turn)
            stand.Fields["RootData[0].Rotator"] = $"0 {turn.ToString(CultureInfo.InvariantCulture)} 0";

        // Its own copy of the conversation and of the talk data its lines read, so lines added to it never touch a game
        // scene or another mod's NPC. Wherever the copy names its speaker, as a speaker, a cast member or by their side
        // story, it names the new NPC instead.
        var talk = new AssetCopy(script.Package, $"/Game/ROD/Flow/FlowGraphs/SubStory/{id}/Flow_npc_{id}");
        var talkData = lines.Select(s => ((string?)s.Fields["EventTalkData"]?["ObjectPath"])?.Split('.')[0]).OfType<string>()
            .Select(from => AssetCopier.Spelled(game, from)).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select((from, i) => new AssetCopy(from, $"/Game/ROD/DataAssets/EventTalk/Npc/{id}/DA_npc_{id}" + (i == 0 ? "" : $"_v{i + 1}")))
            .ToList();
        var story = (string?)source["SubStoryID"];
        var first = storyRows.Single(r => r.Key == Story).Fields["ProgressInfo"]![0]!["Progress"]!.ToString();
        var said = new List<(string Key, string Text)>();
        var retargets = steps.Select(step =>
            {
                var fields = Mentions(step, speaker, story, id, first).ToDictionary();
                if (step.Kind == Talk && talkData.FirstOrDefault(d => d.From.Equals(((string?)step.Fields["EventTalkData"]?["ObjectPath"])?.Split('.')[0], StringComparison.OrdinalIgnoreCase)) is { } own)
                {
                    fields["EventTalkData"] = own.Package;
                    if (npc.Script is null)
                        fields["TextID"] = Starting(game, own, (string)step.Fields["TextID"]!, id, said);
                }
                return new NodeChange(talk.Package, step.Id, null, fields, []);
            })
            .Where(change => change.Fields.Count > 0).ToList();
        var pinned = retargets.Count(change => change.Fields.ContainsKey("NewProgress"));

        var registry = AssetRegistry.Read(game.Provider.SaveAsset(AssetRegistry.File));
        foreach (var copy in new[] { look, stand, talk }.Concat(talkData))
            if (AssetCopier.Check(game, settings, registry, copy) is { } problem)
                throw new EditException($"{copy.Name}: {problem}");

        var mappings = new Usmap(settings.MappingsFile!);
        var town = mappings.EnumMap["ERODTown"].Values[int.Parse(from.Town, CultureInfo.InvariantCulture)];
        var rows = list.Load(game).Rows;
        var key = (rows.Select(r => int.TryParse(r.Key, CultureInfo.InvariantCulture, out var n) ? n : 0)
            .Concat(project.AddedRows.Where(r => r.Table == list.Id).Select(r => int.TryParse(r.Key, CultureInfo.InvariantCulture, out var n) ? n : 0))
            .DefaultIfEmpty(-1).Max() + 1).ToString(CultureInfo.InvariantCulture);
        var added = new[]
        {
            (list, new RowAddition(list.Id, key, rows.First().Key, new() { ["ID"] = id })),
            (stories, new RowAddition(Stories, id, Story, new()
            {
                ["ProgressInfo"] = "[..1]",
                ["ProgressInfo[0].Town"] = "ERODTown::" + town,
                ["ProgressInfo[0].TalkFlowGraph"] = talk.Package,
            })),
        };
        foreach (var (table, row) in added)
            if (EditableAsset.Load(settings, mappings, table.Target!.File).Check(table.Target, row) is { } problem)
                throw new EditException(problem);

        project.SetAsset(look);
        project.SetAsset(stand);
        project.SetAsset(talk);
        talkData.ForEach(project.SetAsset);
        foreach (var change in retargets)
            project.SetNode(change);
        foreach (var (line, text) in said)
            project.SetAddedText(new AddedText(Game.TextNamespace, line, new() { [Text.GameText.English] = text }));
        foreach (var (_, row) in added)
            project.SetRow(row);

        var shown = TownTemplate.Shown(game, sources.Single(s => s.Id == TownTemplate.Table).Load(game), from.Town) ?? town;
        var spoken = npc.Script is null
            ? $"Cardinal's starter conversation, {said.Count} lines of its own ({string.Join(", ", said.Select(s => s.Key))} in {Game.TextNamespace}; change them with text set)"
            : $"its own copy of {script.Name}: its steps that named NPC {speaker} now name it";
        if (pinned > 0)
            spoken += $", and its story stays at step {first} wherever the conversation moved it on, so it can be talked to again";
        return
        [
            $"It looks like NPC {npc.From} and stands in {shown} from the start of the story. Change SequenceData[0].Min in {data} to bring it in later.",
            $"Talking to it plays Flow_npc_{id}, {spoken}. Its lines go in its own talk data, {talkData[0].Package}. Add more with new line --script Flow_npc_{id}.",
            $"Its side story {id} only starts with Cardinal's Errand installed, so list that mod as a requirement.",
            "Players need the registry patch for the game to find it. Installing from Cardinal updates it; otherwise press Patch new assets.",
        ];
    }

    /// <summary>Where an NPC of the game first stands, X Y Z, and which way it faces, so a new one can stand beside it. Null when it has none.</summary>
    public static (double X, double Y, double Z, double Turn)? Spot(Game game, string npc)
    {
        if (All(game).FirstOrDefault(n => n.Id.ToString(CultureInfo.InvariantCulture) == npc) is not { } found
            || Place(Fields(game, found.Package)) is not { } place
            || Fields(game, place)["RootData"]?[0] is not JObject root)
            return null;
        return ((double)root["Location"]!["X"]!, (double)root["Location"]!["Y"]!, (double)root["Location"]!["Z"]!, (double?)root["Rotator"]?["Yaw"] ?? 0);
    }

    static JObject Fields(Game game, string package) =>
        JObject.FromObject(game.Load<UObject>(AssetCopier.File(package)).Properties.ToDictionary(p => p.Name.Text, p => p.Tag?.GenericValue));

    // The NPC's first place, the NPCAction its story starts it at.
    static string? Place(JObject data) =>
        ((string?)data["SequenceData"]?[0]?["Actions"]?["AssetPathName"])?.Split('.')[0] is { Length: > 0 } place ? place : null;

    /// <summary>True for a town's list of NPCs, Other/DT_NPC_002 and the like, whose rows a new NPC can be copied from.</summary>
    public static bool IsTownList(string table) => TownList().IsMatch(table);

    static bool Names(JObject target, string npc) =>
        (string?)target["Target"] is "EFlowTarget::NPC" or "EFlowTarget::Cast" && (string?)target["ID"] == npc;

    // One of the starter's lines made the NPC's own: a key of their own in the main table, spelled the way the game reads
    // keys, and the talk data's entry for it silent, with nothing of the recording or its lip sync left.
    static string Starting(Game game, AssetCopy own, string textId, string id, List<(string Key, string Text)> said)
    {
        var key = $"Npc_{id}_{(said.Count + 1) * 100:00000}";
        var entry = LineTemplate.TalkEntries(game, own.From).FindIndex(e => (string?)e["TextID"] == textId);
        own.Fields[$"TalkInfoArray[{entry}].TextID"] = key;
        own.Fields[$"TalkInfoArray[{entry}].StringTable"] = MainTable;
        own.Fields[$"TalkInfoArray[{entry}].bNoVioce"] = "true";
        foreach (var name in new[] { "Voice", "LipSyncData_Ja", "LipSyncData_En" })
            own.Fields[$"TalkInfoArray[{entry}].{name}"] = "";
        said.Add((key, StarterLines[Math.Min(said.Count, StarterLines.Length - 1)]));
        return key;
    }

    // Field paths in a step that name the NPC, and what they say instead: a target of kind NPC or Cast with its ID (a
    // cast number is an NPC's number) gets the new ID. A side story step moving the NPC's own story moves the new one,
    // but only ever to its one step, since a story moved past its last step leaves the NPC with nothing to say. (´・ω・`)
    static IEnumerable<KeyValuePair<string, string>> Mentions(ScriptStep step, string npc, string? story, string id, string first)
    {
        if (Script.KindName(step.Kind) == "SetSubStory" && story is not null && (string?)step.Fields["ID"] == story)
        {
            yield return new("ID", id);
            yield return new("NewProgress", first);
        }
        foreach (var target in step.Fields.Descendants().OfType<JObject>().Where(t => Names(t, npc)))
            yield return new(target.Path[step.Fields.Path.Length..].TrimStart('.') + ".ID", id);
    }

    [GeneratedRegex(@"/NPC/Data/((\d{3})_[^/]+)/NPCData_(\d+)\.uasset$", RegexOptions.IgnoreCase)]
    private static partial Regex DataFile();

    [GeneratedRegex(@"^Other/DT_NPC_\d{3}$")]
    private static partial Regex TownList();

    [GeneratedRegex(@"/NPC/Data/[^/]+/NPCData_(\d+)$", RegexOptions.IgnoreCase)]
    private static partial Regex DataPackage();
}
