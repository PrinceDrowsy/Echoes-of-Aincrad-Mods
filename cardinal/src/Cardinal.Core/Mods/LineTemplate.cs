using System.Globalization;
using System.Text.RegularExpressions;
using Cardinal.Scripts;
using Newtonsoft.Json.Linq;

namespace Cardinal.Mods;

/// <summary>
/// A new line of dialogue in Script, spoken by the speaker of the line At (a step number or id, or a line the project
/// added before), right after it, or right in front of it with Before, which keeps a scene's staged beats whole.
/// Voice is the text key of a voiced line whose recording and lip sync it borrows, such as a short bark; a line without
/// one is Silent, and only ever on purpose. Either way it stays up for the game's reading time, so a short bark can
/// carry a long line. Camera cuts to the speaker first, with one of the scene's own shots of them.
/// </summary>
public sealed record NewLine(string Script, string At, string Text, string? Voice = null, bool Before = false, bool Camera = false, bool Silent = false);

/// <summary>
/// A question for the player right after the line At of Script: two to four Answers to pick from, and for each, if
/// Replies are given, what the line's speaker says back. Said gives an answer a player bark (an event from
/// BarkCatalogue.Player, or null), which the player says in their own voice the moment they pick it, and the scene waits
/// for it before going on; with Look, the camera turns to the player while they say it. Every branch then goes on to where
/// the scene was going.
/// </summary>
public sealed record NewChoice(string Script, string At, IReadOnlyList<string> Answers, IReadOnlyList<ChoiceReply>? Replies = null,
    IReadOnlyList<SaidLine?>? Said = null, bool Look = false);

/// <summary>A player bark an answer is said with: its event, and how long its longest voice runs, which the scene waits out.</summary>
public sealed record SaidLine(string Event, double Seconds);

/// <summary>What the speaker says back to one answer: its words, and a bark to voice it or silence on purpose.</summary>
public sealed record ChoiceReply(string Text, string? Voice = null, bool Silent = false);

/// <summary>
/// The "new line" template. A line on screen is three things: its text in the scene's own string table, an entry in the
/// scene's talk data, and a Talk step. The step's entry names the table, and the game reads the key from it spelled
/// its own way (see Spelled), so a new key copies its scene's lines and the modder never picks it. (｀・ω・´)
/// </summary>
public static partial class LineTemplate
{
    const string Talk = "FlowNode_Talk_C", Out = "Completed", TalkInfo = "TalkInfoArray";
    const string Bark = "FlowNode_PlayAkEvent", Shot = "FlowNode_ChangeViewTarget", StepOut = "Out", Choice = "FlowNode_Choice_C", Timer = "FlowNode_RODTimer";

    const string HeroFraming = "/Game/ROD/Blueprints/GeneralEvent/Camera/BP_GeneralEventCamera_4P_BS_R.BP_GeneralEventCamera_4P_BS_R_C";

    // A beat after the player's line before the reply, the way people leave a moment before answering.
    const double Breath = 0.3;

    // New lines count up from here, far above the game's own numbers, so lines a game update adds can't take their keys.
    const int First = 90000, Gap = 10;

    /// <summary>Adds the line to the project and returns its text key. Throws EditException when it can't go where asked.</summary>
    public static string Add(Game game, ModProject project, NewLine line)
    {
        if (line.Voice is not null && line.Silent)
            throw new EditException("A line is either silent or voiced by a bark, not both.");
        var at = Locate(game, project, line.Script, line.At);
        var next = line.Before ? at.Anchor : at.Next ?? throw new EditException($"Step {line.At} leads nowhere, so there's no place after it to put a line.");
        var (key, head) = Write(game, project, at, line.Text, line.Voice, line.Silent, line.Camera, next);
        if (line.Before)
            Redirect(game, project, at.Script, at.Graph, at.Anchor, head);
        else
            Follow(project, at, head);
        return key;
    }

    /// <summary>
    /// Adds the question after the line At and returns the answers' text keys. Each answer can have a reply from the
    /// line's speaker; every branch then goes on to where the scene was going. Throws EditException when it can't.
    /// </summary>
    public static IReadOnlyList<string> Add(Game game, ModProject project, NewChoice choice)
    {
        if (choice.Answers.Count is < 2 or > 4 || choice.Answers.Any(string.IsNullOrWhiteSpace))
            throw new EditException("A choice needs two to four answers, each with its words.");
        if (choice.Replies is { } given && given.Count != choice.Answers.Count)
            throw new EditException("Give one reply per answer, or none at all; an answer without one goes straight on.");
        if (choice.Said is { } spoken && spoken.Count != choice.Answers.Count)
            throw new EditException("Give one player bark per answer, or none at all; leave an answer's empty to keep it unspoken.");
        var at = Locate(game, project, choice.Script, choice.At);
        var next = at.Next ?? throw new EditException($"Step {choice.At} leads nowhere, so there's no place after it for a choice.");
        // Answers are the player's words, so they carry no speaker's label; the game's own say things like "Nod".
        var keys = new List<string>();
        var answers = new Dictionary<string, string>();
        var links = new Dictionary<string, string>();
        for (var i = 0; i < choice.Answers.Count; i++)
        {
            var key = NextKey(at.Lines, project, at.Namespace, at.Prefix);
            project.SetAddedText(new AddedText(at.Namespace, key, new() { [Text.GameText.English] = choice.Answers[i].Trim() }));
            keys.Add(key);
            answers[$"ChoiceText[{i}]"] = $"{at.Table}.{at.Namespace} {key}";
            var branch = choice.Replies?[i] is { } reply
                ? Write(game, project, at, reply.Text, reply.Voice, reply.Silent, false, next).Head
                : next;
            // The player says their answer in the voice they picked in the creator: one event, whichever voice that is. A
            // sound doesn't wait for itself, so a timer as long as its longest voice keeps the reply from talking over it.
            if (choice.Said?[i] is { } said)
            {
                var wait = Math.Round(said.Seconds + Breath, 2).ToString(CultureInfo.InvariantCulture);
                branch = Before(project, at.Script, at.Graph, branch, new AddedNode(at.Graph, "", Timer, new() { ["CompletionTime"] = wait }, []), Out);
                branch = Before(project, at.Script, at.Graph, branch, new AddedNode(at.Graph, "", Bark, new()
                {
                    ["AkEvent"] = said.Event,
                    ["bSpecifyTarget"] = "true",
                    ["Target.Target"] = "EFlowTarget::Hero",
                    ["Target.ID"] = "Speaker",
                }, []));
                if (choice.Look)
                    branch = Before(project, at.Script, at.Graph, branch, HeroShot(game, project, at));
            }
            links[i.ToString(CultureInfo.InvariantCulture)] = branch;
        }
        var id = NewId(at.Script, project, at.Graph);
        project.SetAddedNode(new AddedNode(at.Graph, id, Choice, answers, links));
        Follow(project, at, id);
        return keys;
    }

    // Where a new line or choice goes: after the line At, a Talk step of the game's or one the project added, and what
    // that line's text, talk data and next step are as the project leaves them.
    sealed record Place(Script Script, string Graph, AddedNode? Added, ScriptStep Talk, string Anchor, string? Next, string TextId, string Prefix,
        string Data, List<JToken> Entries, int From, string Table, string Namespace, List<Text.TextLine> Lines);

    static Place Locate(Game game, ModProject project, string name, string at)
    {
        var (source, graph) = Resolve(game, project, name);
        var script = Script.Load(game, source);

        // At is the game's Talk step, or one the project added, which copies one of the game's.
        var added = project.FindAddedNode(graph, at);
        var copied = added?.From ?? Step(script, at).Id;
        var anchor = added?.Node ?? copied;
        var talk = script.Steps.First(s => s.Id == copied);
        if (talk.Kind != Talk)
            throw new EditException($"Step {at} is a {Script.KindName(talk.Kind)}, not a line. New lines and choices go next to one.");
        var next = added is not null
            ? added.Links.GetValueOrDefault(Out)
            : project.FindNode(graph, talk.Id)?.Links?.GetValueOrDefault(Out) ?? talk.Links.FirstOrDefault(l => l.Output == Out)?.To;

        // The step as the project leaves it: a new NPC's copy reads its own talk data and keys, not the scene's.
        var changed = project.FindNode(graph, talk.Id)?.Fields ?? [];
        var textId = changed.GetValueOrDefault("TextID") ?? (string?)talk.Fields["TextID"] ?? throw new EditException($"Step {at} has no line.");
        var prefix = KeyPrefix().Match(Spelled(textId)) is { Success: true } m
            ? m.Groups[1].Value
            : throw new EditException($"Step {at}'s line {textId} isn't named like a scene's lines, so there's no name to give a new one.");
        var data = changed.GetValueOrDefault("EventTalkData") ?? ((string?)talk.Fields["EventTalkData"]?["ObjectPath"])?.Split('.')[0]
                   ?? throw new EditException($"Step {at} has no talk data.");
        var entries = Entries(game, project, data);
        var from = entries.FindIndex(e => (string?)e["TextID"] == textId);
        if (from < 0)
            throw new EditException($"{data} has no entry for {textId} to copy.");
        var table = ((string?)entries[from]["StringTable"]?["ObjectPath"])?.Split('.')[0]
                    ?? throw new EditException($"{data} doesn't say which string table {textId} is in.");
        var ns = table[(table.LastIndexOf('/') + 1)..];
        var lines = Text.GameText.Load(game, Text.GameText.English).Lines.Where(l => l.Namespace == ns).ToList();
        return new Place(script, graph, added, talk, anchor, next, textId, prefix, data, entries, from, table, ns, lines);
    }

    // One line of dialogue said by the speaker of the line at place, leading on to next: its text, its talk data entry
    // and its Talk step, with a bark and a camera cut in front when asked. Returns its key and its first step.
    static (string Key, string Head) Write(Game game, ModProject project, Place at, string text, string? voiceKey, bool silent, bool camera, string next)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new EditException("A new line needs its text.");
        if (voiceKey is not null && silent)
            throw new EditException("A line is either silent or voiced by a bark, not both.");
        var (script, graph, talk, entry) = (at.Script, at.Graph, at.Talk, at.Entries[at.From]);
        var key = NextKey(at.Lines, project, at.Namespace, at.Prefix);
        // The speaker's label comes from the line it follows, the game's or one the project wrote, like a new NPC's own.
        var anchorText = at.Lines.FirstOrDefault(l => l.Key == Spelled(at.TextId))?.Text
                         ?? project.AddedText.FirstOrDefault(t => t.Namespace == at.Namespace && t.Key.Equals(at.TextId, StringComparison.OrdinalIgnoreCase))?.English;
        var english = Speaker(text) is null && Speaker(anchorText) is { } label
            ? $"{label}: {text}"
            : text;

        // The copy keeps the speaker's table and settings but never speaks itself: a voiced line ends with its voice, so
        // a bark would wipe a long line off the screen after a second. Unvoiced, the game holds it for a reading time
        // worked out from its length, while the bark plays beside it and its lip sync still moves the mouth.
        var fields = new Dictionary<string, string> { ["TextID"] = key };
        var voice = voiceKey is { } borrowed ? Recording(game, borrowed) : [];
        if ((bool?)entry["bNoVioce"] != true)
            fields["bNoVioce"] = "true";
        if (entry["Voice"] is { Type: not JTokenType.Null })
            fields["Voice"] = "";
        foreach (var name in new[] { "LipSyncData_Ja", "LipSyncData_En" })
            if (voice.TryGetValue(name, out var lips))
                fields[name] = lips;
            else if (entry[name] is { Type: not JTokenType.Null })
                fields[name] = "";

        var said = new Dictionary<string, string>(project.FindNode(graph, talk.Id)?.Fields ?? []) { ["TextID"] = key };
        // A bark makes a written line sound like the game's own, so going without one is a choice, never a slip.
        if (voiceKey is null && !silent)
            throw new EditException($"Pick a bark for the line with --voice KEY (barks {Audio.BarkCatalogue.VoiceOf(project, said.GetValueOrDefault("Target.ID") ?? (string?)talk.Fields["Target"]?["ID"] ?? "")} lists the speaker's), or make it silent on purpose with --silent.");
        var id = NewId(script, project, graph);
        project.SetAddedText(new AddedText(at.Namespace, key, new() { [Text.GameText.English] = english }));
        project.SetListEntry(new ListEntry(at.Data, "", TalkInfo, at.From, fields));
        // New steps are made before changes land, so the line takes the copied step's changes along: a speaker the
        // project moved to another NPC says the new line too.
        // The speaker and their mood carry over; staging meant for the copied line doesn't. A line that hides the UI
        // (its words shown somewhere else, like a choice) or can't be skipped would make a new line vanish or stick.
        foreach (var setting in new[] { "bHiddenUI", "bDisableSkip" })
            if ((bool?)talk.Fields[setting] == true)
                said[setting] = "false";
        project.SetAddedNode(new AddedNode(graph, id, Talk, said, new() { [Out] = next }) { From = talk.Id });
        var speaker = talk.Fields["Target"] is JObject target
            ? ((string)target["Target"]!, said.GetValueOrDefault("Target.ID") ?? (string)target["ID"]!)
            : ((string, string)?)null;
        var head = id;
        // The bark goes off on the speaker just before the line, as the game's own scenes play a voice on a character,
        // and doesn't wait for itself to finish.
        if (voice.TryGetValue("Voice", out var recording))
        {
            var bark = new Dictionary<string, string> { ["AkEvent"] = recording };
            if (speaker is var (kind, who))
            {
                bark["bSpecifyTarget"] = "true";
                bark["Target.Target"] = kind;
                bark["Target.ID"] = who;
            }
            head = Before(project, script, graph, head, new AddedNode(graph, "", Bark, bark, []));
        }
        if (camera)
            head = Before(project, script, graph, head, Camera(game, project, script, graph, speaker, at.Anchor));
        return (key, head);
    }

    // The line at place goes on to head instead of where it went.
    static void Follow(ModProject project, Place at, string head)
    {
        if (at.Added is { } added)
            project.SetAddedNode(added with { Links = new(added.Links) { [Out] = head } });
        else
        {
            var change = project.FindNode(at.Graph, at.Talk.Id) ?? new NodeChange(at.Graph, at.Talk.Id, null, [], []);
            project.SetNode(change with { Links = new(change.Links ?? []) { [Out] = head } });
        }
    }

    // Adds a step leading into head, through its output, and returns it as the new head.
    static string Before(ModProject project, Script script, string graph, string head, AddedNode step, string output = StepOut)
    {
        var id = NewId(script, project, graph);
        project.SetAddedNode(step with { Node = id, Links = new() { [output] = head } });
        return id;
    }

    // A copy of one of the scene's own shots of the player, as the scene frames them when they react. A scene that never
    // looks at the player lends one of its other shots instead, aimed at the player and framed the way the game frames
    // them most: the mirrored bust shot, since an NPC's framing stands the camera on the NPC's side and finds whoever's
    // near them instead.
    static AddedNode HeroShot(Game game, ModProject project, Place at)
    {
        var shots = Owned(game, project, at.Script, at.Graph).Where(s => s.Kind == Shot && s.Fields["TargetInfo"] is JObject).ToList();
        var hero = shots.FirstOrDefault(s => (string?)s.Fields["TargetInfo"]!["Target"] is null or "EFlowTarget::Hero" && (string?)s.Fields["TargetInfo"]!["ID"] == "Speaker");
        var shot = hero ?? shots.FirstOrDefault()
                   ?? throw new EditException($"{at.Script.Source.Name} has no camera shots at all, so the answer can't turn to the player.");
        var fields = new Dictionary<string, string>(project.FindNode(at.Graph, shot.Id)?.Fields ?? []);
        if (hero is null)
        {
            fields["TargetInfo.Target"] = "EFlowTarget::Hero";
            fields["TargetInfo.ID"] = "Speaker";
            fields["CameraClass"] = HeroFraming;
        }
        return new AddedNode(at.Graph, "", Shot, fields, []) { From = shot.Id };
    }

    // A copy of one of the scene's own shots of the speaker, so the cut looks like the rest of the scene.
    static AddedNode Camera(Game game, ModProject project, Script script, string graph, (string Kind, string Who)? speaker, string at)
    {
        if (speaker is not var (kind, who))
            throw new EditException($"Step {at} has no speaker for the camera to turn to.");
        var shot = Owned(game, project, script, graph).FirstOrDefault(s => s.Kind == Shot && s.Fields["TargetInfo"] is JObject t
                                                                     && (string?)t["Target"] == kind && (string?)t["ID"] == who)
                   ?? throw new EditException($"{script.Source.Name} has no camera shot of its speaker to copy, so the line can't cut to them.");
        return new AddedNode(graph, "", Shot, new(project.FindNode(graph, shot.Id)?.Fields ?? []), []) { From = shot.Id };
    }

    // The scene's own steps as the project leaves them: what a new step can be a copy of. Steps the project added can't
    // be, since a copy is made from the game's file, where they aren't.
    static IEnumerable<ScriptStep> Owned(Game game, ModProject project, Script script, string graph)
    {
        var own = script.Steps.Select(s => s.Id).ToHashSet();
        return script.With(game, project, graph).Steps.Where(s => own.Contains(s.Id));
    }

    // Everything that led into a step leads into head instead.
    static void Redirect(Game game, ModProject project, Script script, string graph, string step, string head)
    {
        var ours = Chain(project, graph, head).ToHashSet();
        foreach (var from in script.With(game, project, graph).Steps.Where(s => !ours.Contains(s.Id)))
            foreach (var link in from.Links.Where(l => l.To == step))
                if (project.FindAddedNode(graph, from.Id) is { } added)
                    project.SetAddedNode(added with { Links = new(added.Links) { [link.Output] = head } });
                else
                {
                    var change = project.FindNode(graph, from.Id) ?? new NodeChange(graph, from.Id, null, [], []);
                    project.SetNode(change with { Links = new(change.Links ?? []) { [link.Output] = head } });
                }
    }

    // The steps a new line brings, from its first (a camera cut or a bark) to the line itself.
    static IEnumerable<string> Chain(ModProject project, string graph, string head)
    {
        for (var step = project.FindAddedNode(graph, head); step is not null; step = step.Kind == Talk ? null : project.FindAddedNode(graph, step.Links[StepOut]))
            yield return step.Node;
    }

    /// <summary>
    /// Takes a line the project added back out of the game's script: its text, its talk data entry, its step and the
    /// camera cut and bark it brought, with everything that led into them leading on to the step after again. A relink
    /// left that the game already has goes too.
    /// </summary>
    public static void Remove(Script script, ModProject project, string id)
    {
        var graph = script.Source.Package;
        var line = project.FindAddedNode(graph, id) is { Kind: Talk } found
            ? found
            : throw new EditException($"Step {id} isn't a line the project added.");
        var key = line.Fields["TextID"];
        var next = line.Links.GetValueOrDefault(Out, "");
        var chain = new List<string> { line.Node };
        while (project.AddedNodes.FirstOrDefault(n => n.Asset.Equals(graph, StringComparison.OrdinalIgnoreCase) && n.Kind is Bark or Shot
                                                      && n.Links.GetValueOrDefault(StepOut) == chain[^1]) is { } brought)
            chain.Add(brought.Node);
        var head = chain[^1];

        foreach (var before in project.AddedNodes.Where(n => n.Asset.Equals(graph, StringComparison.OrdinalIgnoreCase) && n.Links.ContainsValue(head)).ToList())
            project.SetAddedNode(before with { Links = before.Links.ToDictionary(l => l.Key, l => l.Value == head ? next : l.Value) });
        foreach (var change in project.NodeChanges.Where(c => c.Asset.Equals(graph, StringComparison.OrdinalIgnoreCase) && c.Links?.ContainsValue(head) == true).ToList())
        {
            var original = script.Steps.First(s => s.Id == change.Node).Links;
            var links = change.Links!.Where(l => l.Value != head || next != original.FirstOrDefault(o => o.Output == l.Key)?.To)
                .ToDictionary(l => l.Key, l => l.Value == head ? next : l.Value);
            if (change is { Kind: null, Fields.Count: 0, Outputs.Count: 0 } && links.Count == 0)
                project.RemoveNode(graph, change.Node);
            else
                project.SetNode(change with { Links = links });
        }

        chain.ForEach(step => project.RemoveAddedNode(graph, step));
        if (project.AddedText.FirstOrDefault(t => t.Key == key) is { } text)
            project.RemoveAddedText(text.Namespace, text.Key);
        if (project.AddedListEntries.FirstOrDefault(e => e.Row.Length == 0 && e.List == TalkInfo && e.Fields.GetValueOrDefault("TextID") == key) is { } entry)
            project.RemoveListEntry(entry.Label);
    }

    // A script the project copies, like a new NPC's own conversation, has the steps of the one it copies, so those are
    // read while the changes go into the copy.
    static (ScriptSource Source, string Graph) Resolve(Game game, ModProject project, string name)
    {
        if (project.AddedAssets.FirstOrDefault(a => a.Package.Equals(name, StringComparison.OrdinalIgnoreCase) || a.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } copy
            && Script.List(game).FirstOrDefault(s => s.Package.Equals(copy.From, StringComparison.OrdinalIgnoreCase)) is { } copied)
            return (copied, copy.Package);
        var source = Find(game, name);
        return (source, source.Package);
    }

    internal static ScriptSource Find(Game game, string name)
    {
        var matches = Script.List(game).Where(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
                                                    || $"{s.Folder}/{s.Name}".Equals(name, StringComparison.OrdinalIgnoreCase)
                                                    || s.Package.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        return matches.Count switch
        {
            1 => matches[0],
            0 => throw new EditException($"There's no script {name}."),
            _ => throw new EditException($"More than one script is called {name}; give its folder too, as find steps prints it."),
        };
    }

    // By story-order number, as find steps prints it, or by id.
    static ScriptStep Step(Script script, string step) =>
        (int.TryParse(step, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
            ? script.Steps.FirstOrDefault(s => s.Number == number)
            : script.Steps.FirstOrDefault(s => s.Id.Equals(step, StringComparison.OrdinalIgnoreCase)))
        ?? throw new EditException($"{script.Source.Name} has no step {step}.");

    // A voiced line's pieces are all named after its key: VO_<key> plays it, DA_LipSync_<key> moves the lips in an
    // _EN and a _JP folder. Some lines have no English lip sync; theirs stays empty.
    static Dictionary<string, string> Recording(Game game, string key)
    {
        string? Find(string folder, string name) => game.Provider.Files.Keys
            .FirstOrDefault(f => f.Contains(folder, StringComparison.OrdinalIgnoreCase) && f.EndsWith($"/{name}.uasset", StringComparison.OrdinalIgnoreCase)) is { } file
            ? "/Game/" + file[Game.ContentRoot.Length..^".uasset".Length]
            : null;
        var found = new Dictionary<string, string>
        {
            ["Voice"] = Find("/WwiseAudio/Events/VO/", "VO_" + key)
                        ?? throw new EditException($"{key} has no voice line to borrow. Voiced lines have keys like Npc_gev_KLN_00_90000_00100."),
        };
        foreach (var (name, language) in new[] { ("LipSyncData_En", "EN"), ("LipSyncData_Ja", "JP") })
            if (Find($"_{language}/", "DA_LipSync_" + key) is { } lips)
                found[name] = lips;
        return found;
    }

    // A talk data's entries as the project leaves them: a copy reads its source with the copy's own fields laid over.
    static List<JToken> Entries(Game game, ModProject project, string data)
    {
        var copy = project.AddedAssets.FirstOrDefault(a => a.Package.Equals(data, StringComparison.OrdinalIgnoreCase));
        var entries = TalkEntries(game, copy?.From ?? data);
        foreach (var (path, value) in copy?.Fields ?? [])
            if (EntryField().Match(path) is { Success: true } m)
                entries[int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)][m.Groups[2].Value] = value.Length == 0 ? JValue.CreateNull()
                    : value.StartsWith("/Game/") ? new JObject { ["ObjectPath"] = value }
                    : value;
        return entries;
    }

    internal static List<JToken> TalkEntries(Game game, string data)
    {
        var file = game.Spelling(AssetCopier.File(data));
        if (!game.Provider.Files.ContainsKey(file))
            throw new EditException($"There's no talk data {data}.");
        var asset = game.Provider.LoadPackage(file).GetExports().First();
        var list = asset.Properties.FirstOrDefault(p => p.Name.Text == TalkInfo)?.Tag?.GenericValue
                   ?? throw new EditException($"{data} has no {TalkInfo}.");
        return JArray.FromObject(list).ToList();
    }

    static string NextKey(List<Text.TextLine> lines, ModProject project, string ns, string prefix)
    {
        var taken = lines.Select(l => l.Key)
            .Concat(project.AddedText.Where(t => t.Namespace == ns).Select(t => t.Key))
            .Select(k => KeyPrefix().Match(k)).Where(m => m.Success && m.Groups[1].Value == prefix)
            .Select(m => int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
        var number = Math.Max(First, taken.DefaultIfEmpty(0).Max() + Gap);
        return $"{prefix}_{number.ToString("00000", CultureInfo.InvariantCulture)}";
    }

    // Step ids are four hex numbers; a fresh random one can't meet the game's or another mod's.
    static string NewId(Script script, ModProject project, string graph)
    {
        while (true)
        {
            var id = string.Join("-", Enumerable.Range(0, 4).Select(_ => Random.Shared.Next().ToString("X8", CultureInfo.InvariantCulture)));
            if (script.Steps.All(s => s.Id != id) && project.FindAddedNode(graph, id) is null)
                return id;
        }
    }

    // The game looks a line's text up with its key lower-cased and then its first letter capitalised, case and all:
    // TextID Sub_gev_S50_01_01_00100 reads Sub_gev_s50_01_01_00100 from the table, and a key spelled any other way
    // reads nothing, so the line ends the moment it starts. Writing new keys this way from the start keeps the TextID
    // and the table key one and the same. ItemName_Heal_1 would be read as Itemname_heal_1, which is why main-table
    // keys never show. Sneaky! (・_・;)
    static string Spelled(string key) => char.ToUpperInvariant(key[0]) + key[1..].ToLowerInvariant();

    // The speaker label a line starts with, as in "{Rep_PartnerName_IOM}: Spears, huh?", the way subtitles name who talks.
    internal static string? Speaker(string? line) =>
        line?.IndexOf(": ", StringComparison.Ordinal) is > 0 and < 40 and var colon && !line[..colon].Contains('\n') ? line[..colon] : null;

    [GeneratedRegex(@"^(.+)_(\d+)$")]
    private static partial Regex KeyPrefix();

    [GeneratedRegex(@"^TalkInfoArray\[(\d+)\]\.(\w+)$")]
    private static partial Regex EntryField();
}
