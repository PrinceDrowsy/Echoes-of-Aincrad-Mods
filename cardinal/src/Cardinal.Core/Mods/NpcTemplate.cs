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
/// the copied NPC's) and the script it plays when talked to, or Cardinal's starter conversation without one. Gives makes
/// it the giver of one of the project's new quests, talking the way the quest's own giver does.
/// </summary>
public sealed record NewNpc(string From, int Id, string At, double? Turn, string? Script = null, int? Gives = null, string? Name = null);

/// <summary>A spot the modder stood on in game, saved by Cardinal Mappings' spot key: feet as X Y Z, facing, town and when.</summary>
public sealed record GameSpot(string At, double Turn, string Town, DateTime Saved);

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
        if (npc.Gives is not null && npc.Script is not null)
            throw new EditException("An NPC who gives a quest talks like the quest's own giver, so it takes no script of its own.");
        var talks = npc.Gives is { } quest ? Giving(game, project, storyRows, quest, id) : [Talking.Of(game, LineTemplate.Find(game, npc.Script ?? Starter), $"/Game/ROD/Flow/FlowGraphs/SubStory/{id}/Flow_npc_{id}")];
        var lines = talks.SelectMany(t => t.Steps).Where(s => s.Kind == Talk).ToList();
        // The NPC the script talks through: the copied one when they speak in it, else whoever says most of its lines.
        var speaker = lines.Any(s => s.Fields["Target"] is JObject target && Names(target, npc.From)) ? npc.From
            : lines.Select(s => (string?)s.Fields["Target"]?["ID"]).OfType<string>().GroupBy(who => who).MaxBy(g => g.Count())?.Key
              ?? throw new EditException($"{talks[0].From} has no lines for the NPC to say.");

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

        // Its own copy of each conversation and of the talk data its lines read, so lines added to it never touch a game
        // scene or another mod's NPC. Wherever a copy names its speaker, as a speaker, a cast member or by their side
        // story, it names the new NPC instead.
        var talkData = lines.Select(s => ((string?)s.Fields["EventTalkData"]?["ObjectPath"])?.Split('.')[0]).OfType<string>()
            .Select(from => AssetCopier.Spelled(game, from)).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select((from, i) => new AssetCopy(from, $"/Game/ROD/DataAssets/EventTalk/Npc/{id}/DA_npc_{id}" + (i == 0 ? "" : $"_v{i + 1}")))
            .ToList();
        var story = npc.Gives is not null ? talks[0].Story : (string?)source["SubStoryID"];
        var first = npc.Gives is not null ? null : storyRows.Single(r => r.Key == Story).Fields["ProgressInfo"]![0]!["Progress"]!.ToString();
        var said = new List<(string Key, string Text)>();
        var owned = new Dictionary<(string, string), string>();
        var english = npc.Gives is null ? null : StepText.For(game, Text.GameText.English);
        var retargets = talks.SelectMany(talk => talk.Steps.Select(step =>
            {
                var fields = Mentions(step, speaker, story, id, first).ToDictionary();
                if (npc.Gives is { } given)
                    foreach (var (field, value) in Handing(game, project, step, speaker, id, talks[0].Quest, given, said))
                        fields[field] = value;
                if (step.Kind == Talk && talkData.FirstOrDefault(d => d.From.Equals(((string?)step.Fields["EventTalkData"]?["ObjectPath"])?.Split('.')[0], StringComparison.OrdinalIgnoreCase)) is { } own)
                {
                    fields["EventTalkData"] = own.Package;
                    // A giver's lines become the NPC's own words, the giver's English to start from; the starter has its own.
                    if ((npc.Script is null || npc.Gives is not null) && (string?)step.Fields["TextID"] is { Length: > 0 } textId)
                        fields["TextID"] = owned.TryGetValue((own.Package, textId), out var key) ? key : owned[(own.Package, textId)] =
                            Starting(game, own, textId, id, said, Labelled(english?.Line(textId) ?? StarterLines[Math.Min(said.Count, StarterLines.Length - 1)],
                                step.Fields["Target"] is JObject target && (string?)target["ID"] == speaker ? npc.Name : null));
                }
                return new NodeChange(talk.Package, step.Id, null, fields, []);
            }))
            .Where(change => change.Fields.Count > 0).ToList();
        var pinned = retargets.Count(change => change.Fields.ContainsKey("NewProgress") && first is not null);

        var registry = AssetRegistry.Read(game.Provider.SaveAsset(AssetRegistry.File));
        var copies = new[] { look, stand }.Concat(talks.Select(t => new AssetCopy(t.From, t.Package))).Concat(talkData).ToList();
        foreach (var copy in copies)
            if (AssetCopier.Check(game, settings, registry, copy, copies) is { } problem)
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
            (stories, npc.Gives is not null ? new RowAddition(Stories, id, talks[0].Story, Steps(talks, "ERODTown::" + town))
                : new RowAddition(Stories, id, Story, new()
                {
                    ["ProgressInfo"] = "[..1]",
                    ["ProgressInfo[0].Town"] = "ERODTown::" + town,
                    ["ProgressInfo[0].TalkFlowGraph"] = talks[0].Package,
                })),
        };
        foreach (var (table, row) in added)
            if (EditableAsset.Load(settings, mappings, table.Target!.File).Check(table.Target, row) is { } problem)
                throw new EditException(problem);

        copies.ForEach(project.SetAsset);
        foreach (var change in retargets)
            project.SetNode(change);
        if (npc.Gives is { } handed)
            Finishing(game, project, handed, talks[0].Story, id);
        foreach (var (line, text) in said)
            project.SetAddedText(new AddedText(Game.TextNamespace, line, new() { [Text.GameText.English] = text }));
        foreach (var (_, row) in added)
            project.SetRow(row);

        var shown = TownTemplate.Shown(game, sources.Single(s => s.Id == TownTemplate.Table).Load(game), from.Town) ?? town;
        var spoken = npc.Gives is { } gives
            ? $"its own copies of the {talks.Count} conversations side story {talks[0].Story} has, from offering quest {gives} to thanking you for it, with {said.Count} lines of its own words (the giver's English for now, as {said[0].Key} on; rewrite them on the Text tab or with text set), and finishing the quest moves its story on as it did the giver's"
            : npc.Script is null
                ? $"Cardinal's starter conversation, {said.Count} lines of its own ({string.Join(", ", said.Select(s => s.Key))} in {Game.TextNamespace}; change them with text set)"
                : $"its own copy of {talks[0].From}: its steps that named NPC {speaker} now name it";
        if (pinned > 0)
            spoken += $", and its story stays at step {first} wherever the conversation moved it on, so it can be talked to again";
        // Scenes walk cast characters to named spots of their own town's map, which another town's map doesn't have.
        var giverTown = npc.Gives is null ? null : (string?)storyRows.Single(r => r.Key == talks[0].Story).Fields["ProgressInfo"]?[0]?["Town"];
        var walks = giverTown is not null && giverTown != "ERODTown::" + town
            ? talks.SelectMany(t => t.Steps).Where(s => Script.KindName(s.Kind) == "SetCastCharacterMode")
                .SelectMany(s => s.Fields["DestinationTargetIDList"] ?? new JArray()).Select(t => t.ToString()).Distinct().ToList()
            : [];
        string[] away = walks.Count > 0
            ? [$"One of its scenes walks it to {string.Join(", ", walks)}, a spot in {giverTown![(giverTown.IndexOf("::") + 2)..]}'s map, where the giver it copies lives. In {shown} there's no such spot, so check that scene in game, or take the walk out on the Scripts tab."]
            : [];
        return
        [.. away,
            $"It looks like NPC {npc.From} and stands in {shown} from the start of the story. NPC schedule... on the Mod tab brings it in later, or has it move around over the story.",
            $"Talking to it plays {string.Join(", ", talks.Select(t => t.Package[(t.Package.LastIndexOf('/') + 1)..]))}: {spoken}. Its lines go in its own talk data, {talkData[0].Package}. Add more with new line --script {talks[0].Package[(talks[0].Package.LastIndexOf('/') + 1)..]}.",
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

    /// <summary>The last spot saved in game with Cardinal Mappings' spot key, or null when there's none.</summary>
    public static GameSpot? LastSpot(string? paks)
    {
        if (paks is null)
            return null;
        var file = Path.GetFullPath(Path.Combine(paks, "..", "..", "Binaries", "Win64", "ue4ss", "Mods", "CardinalMappings", "Scripts", "spot.txt"));
        if (!File.Exists(file) || File.ReadAllText(file).Split('\t') is not [var at, var turn, var town])
            return null;
        return double.TryParse(turn, NumberStyles.Float, CultureInfo.InvariantCulture, out var yaw)
            ? new GameSpot(at.Trim(), yaw, town.Trim(), File.GetLastWriteTime(file))
            : null;
    }

    /// <summary>Why a spot can't hold a copy of NPC, or null when it can: an NPC stands in its own town's map only.</summary>
    public static string? Fits(Game game, GameSpot spot, string npc) =>
        All(game).FirstOrDefault(n => n.Id.ToString(CultureInfo.InvariantCulture) == npc) is { } found && spot.Town.Length > 0 && spot.Town != found.Town
            ? $"That spot is in town {spot.Town}, but NPC {npc} and so its copy stand in town {found.Town}. Take a spot there, or copy an NPC of that town."
            : null;

    /// <summary>True for a town's list of NPCs, Other/DT_NPC_002 and the like, whose rows a new NPC can be copied from.</summary>
    public static bool IsTownList(string table) => TownList().IsMatch(table);

    static bool Names(JObject target, string npc) =>
        (string?)target["Target"] is "EFlowTarget::NPC" or "EFlowTarget::Cast" && (string?)target["ID"] == npc;

    // Subtitles name who talks at the start of the line, as in "Merchant: Welcome!", so a named NPC's own lines say its
    // name there, in place of whoever's they were.
    static string Labelled(string text, string? name) =>
        name is null ? text : LineTemplate.Speaker(text) is { } old ? name + text[old.Length..] : $"{name}: {text}";

    // One of the starter's lines made the NPC's own: a key of their own in the main table, spelled the way the game reads
    // keys, and the talk data's entry for it silent, with nothing of the recording or its lip sync left.
    static string Starting(Game game, AssetCopy own, string textId, string id, List<(string Key, string Text)> said, string text)
    {
        var key = $"Npc_{id}_{(said.Count + 1) * 100:00000}";
        var entry = LineTemplate.TalkEntries(game, own.From).FindIndex(e => (string?)e["TextID"] == textId);
        own.Fields[$"TalkInfoArray[{entry}].TextID"] = key;
        own.Fields[$"TalkInfoArray[{entry}].StringTable"] = MainTable;
        own.Fields[$"TalkInfoArray[{entry}].bNoVioce"] = "true";
        foreach (var name in new[] { "Voice", "LipSyncData_Ja", "LipSyncData_En" })
            own.Fields[$"TalkInfoArray[{entry}].{name}"] = "";
        said.Add((key, text));
        return key;
    }

    // Field paths in a step that name the NPC, and what they say instead: a target of kind NPC or Cast with its ID (a
    // cast number is an NPC's number), or a cast character step's own ID, gets the new ID. A side story step moving the
    // NPC's own story moves the new one. With one step to its story (first), only ever to that step, since a story moved
    // past its last step leaves the NPC with nothing to say. (´・ω・`)
    static IEnumerable<KeyValuePair<string, string>> Mentions(ScriptStep step, string npc, string? story, string id, string? first)
    {
        var kind = Script.KindName(step.Kind);
        if (kind == "SetSubStory" && story is not null && (string?)step.Fields["ID"] == story)
        {
            yield return new("ID", id);
            if (first is not null)
                yield return new("NewProgress", first);
        }
        else if (kind.Contains("CastCharacter") && (string?)step.Fields["ID"] == npc)
            yield return new("ID", id);
        foreach (var target in step.Fields.Descendants().OfType<JObject>().Where(t => Names(t, npc)))
            yield return new(target.Path[step.Fields.Path.Length..].TrimStart('.') + ".ID", id);
    }

    /// <summary>One conversation the NPC gets a copy of: the game's script, the copy's package, and its steps. Story and Quest are the giver's side story and the quest it gives.</summary>
    sealed record Talking(string From, string Package, IReadOnlyList<ScriptStep> Steps, string? Story = null, int? Quest = null, int? Progress = null, bool Starts = false)
    {
        public static Talking Of(Game game, ScriptSource script, string package) => new(script.Package, package, Script.Load(game, script).Steps);
    }

    // A giver's whole side story, conversation by conversation: the one offering the quest, again after a no, and the
    // ones after it's done. The giver is whoever hands out the quest the new one copies.
    static List<Talking> Giving(Game game, ModProject project, IReadOnlyList<TableRow> stories, int quest, string id)
    {
        var (source, _) = QuestTemplate.Made(project, quest)
                          ?? throw new EditException($"The project has no quest {quest}. Make it first with new quest; a quest the game already has belongs to its own giver.");
        var scripts = Script.List(game).ToDictionary(s => s.Package, StringComparer.OrdinalIgnoreCase);
        static string? Flow(JToken? path) => ((path as JObject)?["AssetPathName"] ?? path)?.ToString().Split('.')[0] is { Length: > 0 } flow ? flow : null;
        foreach (var row in stories.Where(r => int.TryParse(r.Key, CultureInfo.InvariantCulture, out var n) && n < First))
        {
            var steps = (row.Fields["ProgressInfo"] as JArray ?? []).Select((step, i) => (Index: i, Progress: (int?)step["Progress"],
                Talk: Flow(step["TalkFlowGraph"]), Start: Flow(step["GameStartFlowGraph"]))).ToList();
            var talks = steps.SelectMany(s => new[] { (s.Index, s.Progress, Flow: s.Talk, Starts: false), (s.Index, s.Progress, Flow: s.Start, Starts: true) })
                .Where(s => s.Flow is not null && scripts.ContainsKey(s.Flow))
                .Select(s => new Talking(scripts[s.Flow!].Package, $"/Game/ROD/Flow/FlowGraphs/SubStory/{id}/Flow_npc_{id}_{s.Progress}" + (s.Starts ? "_start" : ""),
                    Script.Load(game, scripts[s.Flow!]).Steps, row.Key, source, s.Index, s.Starts))
                .ToList();
            if (talks.Any(t => t.Steps.Any(step => Script.KindName(step.Kind) == "ReceiveQuest"
                    && step.Fields["QuestIDs"]?.Any(q => (int?)q == source) == true)))
                return talks;
        }
        throw new EditException($"No side story's giver hands out quest {source}, the one quest {quest} copies, so there's no giver to talk like.");
    }

    // The hand-over itself: the quest the giver gave becomes the new one, and its announcement names it.
    static IEnumerable<KeyValuePair<string, string>> Handing(Game game, ModProject project, ScriptStep step, string npc, string id, int? source, int quest, List<(string Key, string Text)> said)
    {
        var kind = Script.KindName(step.Kind);
        if (kind == "ReceiveQuest")
            foreach (var (number, i) in (step.Fields["QuestIDs"] ?? new JArray()).Select((q, i) => ((int?)q, i)))
                if (number == source)
                    yield return new($"QuestIDs[{i}]", quest.ToString(CultureInfo.InvariantCulture));
        if (kind == "Announce" && (string?)step.Fields["Key"] == $"GameAnnouncement_QuestReceived_{source}")
        {
            var key = $"GameAnnouncement_QuestReceived_{quest}";
            var name = project.FindAddedText(Game.TextNamespace, $"QuestName_Sub_{quest % 10000:0000}")?.English ?? "";
            var old = game.SourceText($"QuestName_Sub_{source % 10000:0000}");
            var text = game.SourceText($"GameAnnouncement_QuestReceived_{source}") is { } line && old is { Length: > 0 } && line.Contains(old)
                ? line.Replace(old, name)
                : $"You accepted the side quest {name}.";
            project.SetAddedText(new AddedText(Game.TextNamespace, key, new() { [Text.GameText.English] = text }));
            yield return new("Key", key);
        }
    }

    // The side story row's steps, as the giver's, in the NPC's town and playing the NPC's own conversations.
    static Dictionary<string, string> Steps(List<Talking> talks, string town)
    {
        var fields = new Dictionary<string, string>();
        foreach (var talk in talks)
        {
            fields[$"ProgressInfo[{talk.Progress}].Town"] = town;
            fields[$"ProgressInfo[{talk.Progress}].{(talk.Starts ? "GameStartFlowGraph" : "TalkFlowGraph")}"] = talk.Package;
        }
        return fields;
    }

    // Finishing the quest moves the giver's story on to its thank-you; in the copy it moves the NPC's.
    static void Finishing(Game game, ModProject project, int quest, string? story, string id)
    {
        var (source, flow) = QuestTemplate.Made(project, quest)!.Value;
        foreach (var step in Script.Load(game, LineTemplate.Find(game, $"Flow_QST_Sub_{source % 10000:0000}")).Steps)
            if (Script.KindName(step.Kind) == "SetSubStory" && (string?)step.Fields["ID"] == story)
            {
                var old = project.FindNode(flow, step.Id);
                project.SetNode(new NodeChange(flow, step.Id, null, new(old?.Fields ?? []) { ["ID"] = id }, old?.Outputs ?? []));
            }
    }

    [GeneratedRegex(@"/NPC/Data/((\d{3})_[^/]+)/NPCData_(\d+)\.uasset$", RegexOptions.IgnoreCase)]
    private static partial Regex DataFile();

    [GeneratedRegex(@"^Other/DT_NPC_\d{3}$")]
    private static partial Regex TownList();

    [GeneratedRegex(@"/NPC/Data/[^/]+/NPCData_(\d+)$", RegexOptions.IgnoreCase)]
    private static partial Regex DataPackage();
}
