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
public sealed record NewLine(string Script, string At, string Text, string? Voice = null, bool Before = false, bool Camera = false, bool Silent = false)
{
    /// <summary>Says the line only if the player picked this option when a choice remembered it; otherwise the scene goes on without it.</summary>
    public Remembered? If { get; init; }

    /// <summary>Says the line only on those days of the Aincrad Calendar, as CalendarDays.Parse reads them; never without the calendar.</summary>
    public string? On { get; init; }
}

/// <summary>An earlier pick: the name a choice remembered it by, and the option, counting from 1.</summary>
public sealed record Remembered(string Name, int Pick);

/// <summary>
/// Dialogue options for the player right after the line At of Script: two to four Options to pick from. Each option is said by
/// the player as a line of their own, staged the way the game's choices are, with a player bark from Said (an event from
/// BarkCatalogue.Player) in the voice they picked in the creator, and a gesture; then, if Responses are given, the line's
/// speaker responds. Every branch then goes on to where the scene was going.
/// </summary>
public sealed record NewChoice(string Script, string At, IReadOnlyList<string> Options, IReadOnlyList<ChoiceResponse>? Responses = null,
    IReadOnlyList<string?>? Said = null, IReadOnlyList<Gesture>? Gestures = null)
{
    /// <summary>A name to remember the pick by, for lines later on (NewLine.If), in this scene or any other.</summary>
    public string? Remember { get; init; }
}

/// <summary>How the player moves as they speak: not at all, a nod, or a shake of the head.</summary>
public enum Gesture { None, Nod, Shake }

/// <summary>What the speaker says back to one option: its words, and a bark to voice it or silence on purpose.</summary>
public sealed record ChoiceResponse(string Text, string? Voice = null, bool Silent = false);

/// <summary>
/// The "new line" template. A line on screen is three things: its text in the scene's own string table, an entry in the
/// scene's talk data, and a Talk step. The step's entry names the table, and the game reads the key from it spelled
/// its own way (see Spelled), so a new key copies its scene's lines and the modder never picks it. (｀・ω・´)
/// </summary>
public static partial class LineTemplate
{
    const string Talk = "FlowNode_Talk_C", Out = "Completed", TalkInfo = "TalkInfoArray";
    const string Bark = "FlowNode_PlayAkEvent", Shot = "FlowNode_ChangeViewTarget", StepOut = "Out", Choice = "FlowNode_Choice_C", Timer = "FlowNode_RODTimer";
    const string Check = "FlowNode_CheckSubStory", Equal = "[=] Equal";

    // The game's shots of the player: from the waist up while they choose, closer while they speak.
    const string Choosing = "/Game/ROD/Blueprints/GeneralEvent/Camera/BP_GeneralEventCamera_4P_US_R.BP_GeneralEventCamera_4P_US_R_C",
        Speaking = "/Game/ROD/Blueprints/GeneralEvent/Camera/BP_GeneralEventCamera_4P_BS_R.BP_GeneralEventCamera_4P_BS_R_C";

    // Any of the game's mouth tracks can be the copy a new one is written over; this one stores every field a frame has.
    const string LipSyncs = "/Game/ROD/DataAssets/LipSync/", Lips = "DA_LipSync_Sub_gev_S50_01_01_00400";

    // A beat after the player's line before the response, and the moment the game gives each camera cut to land.
    const string Breath = "0.3", Settle = "0.02";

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
        // Asked about a pick that wasn't that option, or never made, the scene skips the line and goes on.
        if (line.If is { } earlier)
        {
            var check = NewId(at.Script, project, at.Graph);
            project.SetAddedNode(new AddedNode(at.Graph, check, Check,
                new() { ["ID"] = Flag(project, earlier.Name), ["CheckProgress"] = earlier.Pick.ToString(CultureInfo.InvariantCulture) },
                new() { [Equal] = head, ["[<] Less than"] = next, ["[>] Greater than"] = next }));
            head = check;
        }
        if (line.On is { } on)
            head = OnDays(project, at, CalendarDays.Parse(on), head, next);
        if (line.Before)
            Redirect(game, project, at.Script, at.Graph, at.Anchor, head);
        else
            Follow(project, at, head);
        return key;
    }

    // The game's story checks, pointed at the date Cardinal's Errand keeps: a span is "on or past its first day, then on
    // or before its last", and one past New Year is "on or past its first day, or else on or before its last". A save
    // without the calendar has no date entry at all, which reads as before every day, so the line just never comes.
    static string OnDays(ModProject project, Place at, CalendarDays days, string say, string skip)
    {
        string Step(string entry, int value, string less, string equal, string greater)
        {
            var id = NewId(at.Script, project, at.Graph);
            project.SetAddedNode(new AddedNode(at.Graph, id, Check,
                new() { ["ID"] = entry, ["CheckProgress"] = value.ToString(CultureInfo.InvariantCulture) },
                new() { ["[<] Less than"] = less, [Equal] = equal, ["[>] Greater than"] = greater }));
            return id;
        }
        if (days.Weekday is { } weekday)
            return Step(CalendarDays.WeekdayEntry, weekday, skip, say, skip);
        if (days.First == days.Last)
            return Step(CalendarDays.DateEntry, days.First, skip, say, skip);
        if (days.First < days.Last)
        {
            var last = Step(CalendarDays.DateEntry, days.Last, say, say, skip);
            return Step(CalendarDays.DateEntry, days.First, skip, last, last);
        }
        var early = Step(CalendarDays.DateEntry, days.Last, say, say, skip);
        return Step(CalendarDays.DateEntry, days.First, early, say, say);
    }

    /// <summary>
    /// Adds the dialogue options after the line At and returns the options' text keys. Each option can have a response from the
    /// line's speaker; every branch then goes on to where the scene was going. Throws EditException when it can't.
    /// </summary>
    public static IReadOnlyList<string> Add(Game game, ModProject project, NewChoice choice)
    {
        if (choice.Options.Count is < 2 or > 4 || choice.Options.Any(string.IsNullOrWhiteSpace))
            throw new EditException("A choice needs two to four options, each with its words.");
        if (choice.Responses is { } given && given.Count != choice.Options.Count)
            throw new EditException("Give one response per option, or none at all; an option without one goes straight on.");
        if (choice.Said is { } spoken && spoken.Count != choice.Options.Count)
            throw new EditException("Give one player bark per option, or none at all; leave an option's empty to keep it unspoken.");
        if (choice.Gestures is { } moves && moves.Count != choice.Options.Count)
            throw new EditException("Give one gesture per option, or none at all.");
        var at = Locate(game, project, choice.Script, choice.At);
        var next = at.Next ?? throw new EditException($"Step {choice.At} leads nowhere, so there's no place after it for a choice.");
        var npc = Who(project, at) ?? throw new EditException($"Step {choice.At} has no speaker for the player to respond to.");
        var keys = new List<string>();
        var options = new Dictionary<string, string>();
        var links = new Dictionary<string, string>();
        string Lead(string head, AddedNode step, string output = StepOut) => Before(project, at.Script, at.Graph, head, step, output);

        // Chats that only ever film the NPC, like the starter chats, hide the player, and a camera on an invisible
        // player films the wall behind them. The choice brings them out and hides them again where the scene picks up.
        var hidden = Hidden(game, project, at);
        var rejoin = hidden ? Lead(next, Visible(false)) : next;

        // Each option plays the way the game's own choices do (quest 20020's offer, say): the player reacts, looks at
        // whoever's talking, the camera finds them, and they say their option as a line of their own, in their own voice
        // when it has a bark; then the camera goes back and the response comes. The line is what waits for the voice.
        var remembered = choice.Remember is { } name ? Flag(project, name) : null;
        for (var i = 0; i < choice.Options.Count; i++)
        {
            // Options are the player's words, so they carry no speaker's label; the game's own say things like "Nod".
            var key = NextKey(at.Lines, project, at.Namespace, at.Prefix);
            project.SetAddedText(new AddedText(at.Namespace, key, new() { [Text.GameText.English] = choice.Options[i].Trim() }));
            // The game never moves the player's lips, having nothing for them to follow; a bark gives them something.
            var said = choice.Said?[i] is { Length: > 0 } bark ? bark : null;
            var lips = new Dictionary<string, string>();
            if (said is not null)
                foreach (var (field, folder) in new[] { ("LipSyncData_En", "GEV_EN"), ("LipSyncData_Ja", "GEV_JP") })
                {
                    var track = $"{LipSyncs}{folder}/DA_LipSync_{key}";
                    project.SetAsset(new AssetCopy($"{LipSyncs}{folder}/{Lips}", track) { Voice = said });
                    lips[field] = track;
                }
            project.SetListEntry(new ListEntry(at.Data, "", TalkInfo, at.From, Unvoiced(at.Entries[at.From], key, lips)));
            keys.Add(key);
            options[$"ChoiceText[{i}]"] = $"{at.Table}.{at.Namespace} {key}";

            var branch = choice.Responses?[i] is { } response
                ? Write(game, project, at, response.Text, response.Voice, response.Silent, true, rejoin).Head
                : Lead(rejoin, Camera(game, project, at.Script, at.Graph, npc, choice.At));
            branch = Lead(branch, Step(Timer, new() { ["CompletionTime"] = Breath }), Out);
            var gesture = choice.Gestures?[i] ?? Gesture.None;
            var line = new Dictionary<string, string>
            {
                ["TextID"] = key,
                ["EventTalkData"] = at.Data,
                ["bDisableSkip"] = "true",
                ["LookAtMode"] = "EGEVLookAtMode::Nod",
                ["SpeakerLookAtTarget.Target"] = npc.Kind,
                ["SpeakerLookAtTarget.ID"] = npc.Who,
            };
            if (Moods.TryGetValue(gesture, out var mood))
                line["Emotion"] = mood.Emotion;
            branch = Lead(branch, Step(Talk, line), Out);
            if (said is not null)
                branch = Lead(branch, Step(Bark, new()
                {
                    ["AkEvent"] = said,
                    ["bSpecifyTarget"] = "true",
                    ["Target.Target"] = "EFlowTarget::Hero",
                    ["Target.ID"] = "Speaker",
                }));
            branch = Lead(branch, PlayerShot(Speaking));
            branch = Lead(branch, Step(Timer, new() { ["CompletionTime"] = Settle }), Out);
            branch = Lead(branch, LookingAt(npc, nod: true));
            if (Moods.TryGetValue(gesture, out mood))
            {
                branch = Lead(branch, Step("FlowNode_SetEmotion", new() { ["Target.ID"] = "Speaker", ["Emotion"] = mood.Emotion }));
                branch = Lead(branch, Step("FlowNode_PlayAnimation", new() { ["Target.ID"] = "Speaker", ["SwitchAnimationData"] = mood.Moves }));
            }
            if (remembered is not null)
            {
                // The first answer is the one kept. A side story's step never goes back down, so without this a
                // later pick would stick only when it's a higher option, which nobody could guess. (￣▽￣;)
                var set = Lead(branch, Step("FlowNode_SetSubStory", new() { ["ID"] = remembered, ["NewProgress"] = (i + 1).ToString(CultureInfo.InvariantCulture) }));
                var unpicked = NewId(at.Script, project, at.Graph);
                project.SetAddedNode(new AddedNode(at.Graph, unpicked, Check, new() { ["ID"] = remembered, ["CheckProgress"] = "0" },
                    new() { ["[<] Less than"] = set, [Equal] = set, ["[>] Greater than"] = branch }));
                branch = unpicked;
            }
            links[i.ToString(CultureInfo.InvariantCulture)] = branch;
        }

        // Before the options show, the player looks at whoever's talking and the camera finds them, so they see themselves choose.
        var id = NewId(at.Script, project, at.Graph);
        project.SetAddedNode(new AddedNode(at.Graph, id, Choice, options, links));
        var head = Lead(id, PlayerShot(Choosing));
        head = Lead(head, Step(Timer, new() { ["CompletionTime"] = Settle }), Out);
        head = Lead(head, LookingAt(npc, nod: false));
        if (hidden)
            head = Lead(head, Visible(true));
        Follow(project, at, head);
        return keys;

        AddedNode Step(string kind, Dictionary<string, string> fields) => new(at.Graph, "", kind, fields, []);

        // The player, the way the game writes them everywhere: the ID Speaker, and no Target at all.
        AddedNode PlayerShot(string framing) => Step(Shot, new() { ["TargetInfo.ID"] = "Speaker", ["CameraClass"] = framing });

        AddedNode LookingAt((string Kind, string Who) whom, bool nod)
        {
            var look = new Dictionary<string, string> { ["Target.ID"] = "Speaker", ["LookAtTarget.Target"] = whom.Kind, ["LookAtTarget.ID"] = whom.Who };
            if (nod)
                look["LookAtMode"] = "EGEVLookAtMode::Nod";
            return Step("FlowNode_LookAt", look);
        }

        AddedNode Visible(bool shown) => Step("FlowNode_SetActorVisible", new() { ["Target.ID"] = "Speaker", ["bVisible"] = shown ? "true" : "false" });
    }

    // Whether the scene has hidden the player by the line at place: the last word on it before that line, in story order.
    static bool Hidden(Game game, ModProject project, Place at) =>
        Owned(game, project, at.Script, at.Graph)
            .Where(s => s.Number < at.Talk.Number && s.Kind == "FlowNode_SetActorVisible" && s.Fields["Target"] is JObject target
                        && (string?)target["Target"] is null or "EFlowTarget::Hero"
                        && string.Equals((string?)target["ID"], "Speaker", StringComparison.OrdinalIgnoreCase))
            .MaxBy(s => s.Number) is { } last && (bool?)last.Fields["bVisible"] != true;

    // The game's two dialogue options for an offer: a nod with a smile, or a shake of the head with a sad face. The moves are
    // switches, which play the male or the female take to match the player's body.
    static readonly Dictionary<Gesture, (string Moves, string Emotion)> Moods = new()
    {
        [Gesture.Nod] = ("/Game/ROD/DataAssets/Character/Animation/SwitchAnim/DA_SwitchAnim_EvAct_Agree_00", "EEmotionType::Joy00"),
        [Gesture.Shake] = ("/Game/ROD/DataAssets/Character/Animation/SwitchAnim/DA_SwitchAnim_EvAct_Disagree_00", "EEmotionType::Sorrow01"),
    };

    // The speaker of the line at place, as the project leaves it: its kind of target and ID.
    static (string Kind, string Who)? Who(ModProject project, Place at) =>
        at.Talk.Fields["Target"] is JObject target
            ? ((string)target["Target"]!, project.FindNode(at.Graph, at.Talk.Id)?.Fields.GetValueOrDefault("Target.ID") ?? (string)target["ID"]!)
            : null;

    // A talk data entry for a line of its own: a copy of entry, unvoiced, with the borrowed lip sync or none.
    static Dictionary<string, string> Unvoiced(JToken entry, string key, Dictionary<string, string> voice)
    {
        var fields = new Dictionary<string, string> { ["TextID"] = key };
        if ((bool?)entry["bNoVioce"] != true)
            fields["bNoVioce"] = "true";
        if (entry["Voice"] is { Type: not JTokenType.Null })
            fields["Voice"] = "";
        foreach (var name in new[] { "LipSyncData_Ja", "LipSyncData_En" })
            if (voice.TryGetValue(name, out var lips))
                fields[name] = lips;
            else if (entry[name] is { Type: not JTokenType.Null })
                fields[name] = "";
        return fields;
    }

    // Where a new line or choice goes: after the line At, a Talk step of the game's or one the project added, and what
    // that line's text, talk data and next step are as the project leaves them.
    sealed record Place(Script Script, string Graph, AddedNode? Added, ScriptStep Talk, string Anchor, string? Next, string TextId, string Prefix,
        string Data, List<JToken> Entries, int From, string Table, string Namespace, List<Text.TextLine> Lines);

    static Place Locate(Game game, ModProject project, string name, string at)
    {
        var (source, graph) = Resolve(game, project, name);
        var script = Script.Load(game, source);

        // At is the game's Talk step, or one the project added, which copies one of the game's: by its number, its ID,
        // or the text key of its line as the project leaves it, so a new NPC's reworded lines work by their new keys.
        var added = project.FindAddedNode(graph, at)
                    ?? project.AddedNodes.FirstOrDefault(n => n.Asset.Equals(graph, StringComparison.OrdinalIgnoreCase) && n.Kind == Talk
                                                              && at.Equals(n.Fields.GetValueOrDefault("TextID"), StringComparison.OrdinalIgnoreCase));
        var copied = added?.From ?? Step(script, project, graph, name, at).Id;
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
        var voice = voiceKey is { } borrowed ? Recording(game, borrowed) : [];
        var fields = Unvoiced(entry, key, voice);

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
        var speaker = Who(project, at);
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
        {
            // A line with a condition skips to where it went, and a line put after it has to be asked about either way.
            var went = added.Links.GetValueOrDefault(Out);
            foreach (var check in Brought(project, at.Graph, added).Where(n => n.Kind == Check))
                project.SetAddedNode(check with { Links = check.Links.ToDictionary(l => l.Key, l => l.Value == went ? head : l.Value) });
            project.SetAddedNode(added with { Links = new(added.Links) { [Out] = head } });
        }
        else
        {
            var change = project.FindNode(at.Graph, at.Talk.Id) ?? new NodeChange(at.Graph, at.Talk.Id, null, [], []);
            project.SetNode(change with { Links = new(change.Links ?? []) { [Out] = head } });
        }
    }

    // Everything a line brought along leads into it: its bark and camera, a pick's check, a date's one or two checks
    // (both of a span past New Year say the line), the line itself first. Only a check's [=] counts: another line's
    // check can skip over this one with [<] or [>], and that one isn't this line's.
    static List<AddedNode> Brought(ModProject project, string graph, AddedNode line)
    {
        var chain = new List<AddedNode> { line };
        while (project.AddedNodes.FirstOrDefault(n => n.Asset.Equals(graph, StringComparison.OrdinalIgnoreCase) && !chain.Contains(n)
                                                      && (n.Kind is Bark or Shot && chain.Any(c => c.Node == n.Links.GetValueOrDefault(StepOut))
                                                          || n.Kind == Check && chain.Any(c => c.Node == n.Links.GetValueOrDefault(Equal)))) is { } brought)
            chain.Add(brought);
        return chain;
    }

    // Adds a step leading into head, through its output, and returns it as the new head.
    static string Before(ModProject project, Script script, string graph, string head, AddedNode step, string output = StepOut)
    {
        var id = NewId(script, project, graph);
        project.SetAddedNode(step with { Node = id, Links = new() { [output] = head } });
        return id;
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
        for (var step = project.FindAddedNode(graph, head); step is not null;
             step = step.Kind == Talk ? null : project.FindAddedNode(graph, step.Links[step.Kind == Check ? Equal : StepOut]))
            yield return step.Node;
    }

    /// <summary>The picks the project's choices remember, by name, with how many options each choice offers.</summary>
    public static IReadOnlyList<(string Name, int Options)> Picks(ModProject project) =>
        project.AddedNodes.Where(n => n.Kind == "FlowNode_SetSubStory" && n.Fields.GetValueOrDefault("ID")?.StartsWith(project.BaseName() + ".") == true)
            .GroupBy(n => n.Fields["ID"][(project.BaseName().Length + 1)..])
            .Select(g => (g.Key, g.Max(n => int.TryParse(n.Fields.GetValueOrDefault("NewProgress"), out var pick) ? pick : 0)))
            .OrderBy(p => p.Key, StringComparer.Ordinal).ToList();

    // A pick is remembered the way the game keeps its own story flags: as a side story's step, under an ID of the
    // mod's own, so no other mod's flag or game story can ever share it.
    static string Flag(ModProject project, string name) =>
        FlagName().IsMatch(name) ? $"{project.BaseName()}.{name}" : throw new EditException($"\"{name}\" can't name a pick. Use letters, digits and underscores.");

    [GeneratedRegex(@"^[A-Za-z0-9_]+$")]
    private static partial Regex FlagName();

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
        var chain = Brought(project, graph, line);
        var head = chain.Single(c => !chain.Any(o => o.Links.ContainsValue(c.Node))).Node;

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

        chain.ForEach(step => project.RemoveAddedNode(graph, step.Node));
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
    static ScriptStep Step(Script script, ModProject project, string graph, string name, string step) =>
        (int.TryParse(step, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
            ? script.Steps.FirstOrDefault(s => s.Number == number)
            : script.Steps.FirstOrDefault(s => s.Id.Equals(step, StringComparison.OrdinalIgnoreCase))
              ?? script.Steps.FirstOrDefault(s => step.Equals(project.FindNode(graph, s.Id)?.Fields?.GetValueOrDefault("TextID")
                                                              ?? (string?)s.Fields["TextID"], StringComparison.OrdinalIgnoreCase)))
        ?? throw new EditException($"{name} has no step {step}. Give its number, as the Scripts tab shows it, or its line's text key.");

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
