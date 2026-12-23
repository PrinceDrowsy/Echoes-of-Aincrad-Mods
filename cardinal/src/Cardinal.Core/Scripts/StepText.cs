using System.Text.RegularExpressions;
using Cardinal.Mods;
using Cardinal.Text;
using Newtonsoft.Json.Linq;

namespace Cardinal.Scripts;

/// <summary>
/// A step told as a sentence, for people who'd rather not read the game's classes. Staging is everything that only moves the
/// camera and the actors (timers, animations, looks, fades); the rest is the story itself: talk, choices, quests, items.
/// </summary>
public sealed record StepSentence(string Text, bool Staging, string? TextKey = null);

/// <summary>A line of the event's own text, by its key in the game's string tables.</summary>
public sealed record EventLine(string Key, string Text);

/// <summary>Turns a script's steps into sentences in one language, with dialogue and names looked up in the game's text.</summary>
public sealed partial class StepText(Game game, Locres language)
{
    // Every line of the language by key; event dialogue lives in one string table per event. Keys go capitals aside, as
    // the game reads them: a step's Sub_gev_S50_01_01_00100 is Sub_gev_s50_01_01_00100 in its table.
    readonly Lazy<Dictionary<string, string>> lines = new(() =>
        language.Lines.GroupBy(l => l.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Text, StringComparer.OrdinalIgnoreCase));

    /// <summary>A mod project's own text for this language by key, shown in place of the game's.</summary>
    public IReadOnlyDictionary<string, string> Edits { get; set; } = new Dictionary<string, string>();

    static readonly HashSet<string> StagingKinds =
    [
        "Reroute", "RODTimer", "PlayAnimation", "LookAt", "ChangeViewTarget", "SetEmotion", "SetActorVisible",
        "SetActorTransform", "SetActorTransformTarget", "SetStandingPreset", "SetCastCharacterMode", "SetCharaLighting",
        "MoveCamera", "AttachSkeletalMesh", "DetachMesh", "ToggleOpacity", "AttachEquipment", "CameraShake",
        "ChangePlayerCamera", "PlayAkEvent", "WidgetFade", "StopAI", "PlayVoice", "CameraFade", "CinematicMode",
        "SpawnCastCharacter", "DestroyCastCharacter", "SpawnMobNPCs", "DestroyMobNPCs", "ExecutionSequence",
        "AddRestrictOperation", "RemoveRestrictOperation", "AdaptGoalMarker", "TestDialog (Blueprint)", "HideScreen2D",
        "ShowScreen2D", "IDGimmickNotify", "GimmickNotify", "DisablePartnerGuide", "CallOwnerUFunc",
    ];

    // What each CinematicMode switch does when it's turned off, and when it's turned back on.
    static readonly (string Field, string Off, string On)[] CinematicSwitches =
    [
        ("CharVisibility", "characters hidden", "characters shown"),
        ("HUDVisibility", "HUD hidden", "HUD shown"),
        ("PlayerInput", "your controls locked", "your controls back"),
        ("EnemyAnimalAI", "enemies and animals paused", "enemies and animals moving again"),
    ];

    /// <summary>
    /// Every step of the script told in a sentence, by step id. A scene often calls someone by a title ("Fencer") before
    /// the story says who they are. No spoilers here: unless names is set, a cast member shows as their number until the
    /// subtitles first show their name as a speaker, and by name from that step on.
    /// </summary>
    public IReadOnlyDictionary<string, StepSentence> Describe(Script script, bool names)
    {
        var named = NamedAt(script);
        return script.Steps.Select((s, i) => (s, i)).ToDictionary(p => p.s.Id, p => Describe(p.s, id =>
            Name(id) is { } name && (names || named.TryGetValue(name, out var at) && p.i >= at) ? $"{name} ({id})" : $"character {id}"));
    }

    // Where, in story order, each name first appears as a speaker in the subtitles. A cutscene's lines come from the
    // event's text, which can't be split between several cutscenes, so they count from the last one.
    Dictionary<string, int> NamedAt(Script script)
    {
        var named = new Dictionary<string, int>();
        var lastCutscene = script.Steps.ToList().FindLastIndex(s => s.Kind.Contains("LevelSequence"));
        if (lastCutscene >= 0)
            foreach (var line in EventLines(script))
                if (Speaker(line.Text) is { } speaker)
                    named.TryAdd(speaker, lastCutscene);
        for (var i = 0; i < script.Steps.Count; i++)
            if (Script.KindName(script.Steps[i].Kind) == "Talk (Blueprint)" && Speaker(Line((string?)script.Steps[i].Fields["TextID"])) is { } speaker)
                named[speaker] = Math.Min(named.GetValueOrDefault(speaker, i), i);
        return named;
    }

    // The speaker label a line of dialogue starts with, as in "Stella: ...". Merely being mentioned in a line doesn't count.
    static string? Speaker(string? line) =>
        line?.IndexOf(':') is > 0 and < 40 and var colon && !line[..colon].Contains('\n') ? line[..colon].Trim() : null;

    StepSentence Describe(ScriptStep step, Func<string, string> Character)
    {
        var kind = Script.KindName(step.Kind);
        var f = step.Fields;
        string Who(JToken? target) => (Enum(target?["Target"]), (string?)target?["ID"]) switch
        {
            ("Hero", _) => "You",
            ("Partner", _) => "Your partner",
            (_, "Speaker") => "The speaker",
            (_, { } id) => Character(id),
            _ => "someone",
        };

        var text = kind switch
        {
            "Start" => "The script starts.",
            "Finish" => "The script ends.",
            "Reroute" => "(connector)",
            "RODTimer" => "Wait a moment.",
            "Talk (Blueprint)" => Line((string?)f["TextID"]) ?? $"{Who(f["Target"])} talks.",
            "TalkChat" => "Chat message: " + (Line((string?)f["TextID"]) ?? "…"),
            "Choice (Blueprint)" => (Line(TextKey(f["MainText"])) is { } asked ? $"Choice: {asked} " : "Choice: ") +
                                    string.Join(" / ", (f["ChoiceText"] as JArray ?? []).Select(c => $"[{Line(TextKey(c))}]")),
            "SetMainStory" => $"The main story moves to step {f["NewProgress"]}.",
            // A mod's remembered pick is a side story under an ID of its own, mod.name, so it reads as the pick it is.
            "SetSubStory" when Pick(f["ID"]) is { } pick => $"Remembers the pick {pick}: option {f["NewProgress"]}.",
            "SetSubStory" => $"Side story {f["ID"]} moves to step {f["NewProgress"]}.",
            "CheckSubStory" when (string?)f["ID"] == CalendarDays.DateEntry && (int?)f["CheckProgress"] is { } date =>
                $"Depending on whether today is before, on or past {CalendarDays.Name(date)}:",
            "CheckSubStory" when (string?)f["ID"] == CalendarDays.WeekdayEntry && (int?)f["CheckProgress"] is { } weekday =>
                $"Depending on whether today is a {CalendarDays.WeekdayName(weekday)}:",
            "CheckSubStory" when Pick(f["ID"]) is { } pick && (string?)f["CheckProgress"] == "0" => $"Depending on whether the pick {pick} was made before:",
            "CheckSubStory" when Pick(f["ID"]) is { } pick => $"Depending on whether the pick {pick} was option {f["CheckProgress"]}:",
            "CheckSubStory" => $"Depending on whether side story {f["ID"]} is before, at or past step {f["CheckProgress"]}:",
            "CheckMainStory" => $"Depending on whether the main story is before, at or past step {f["CheckProgress"]}:",
            "ReceiveQuest" => $"You receive quest {Join(f["QuestIDs"])}.",
            "UpdateQuestProgress" => $"The quest's progress moves on ({f["Message"]}).",
            "QuestSuccess" => "The quest succeeds.",
            "QuestAborted" => "The quest is abandoned.",
            "QuestResult" => "The quest's result is shown.",
            "IsClearQuest" => "Depending on whether the quest is cleared:",
            "BranchPartner" => $"Depending on your partner ({Join(f["PartnerList"])}):",
            "LogicalAND" => "Once all of these have happened:",
            "TakeItem" => $"You get {Item(f["Item"])}.",
            "RemoveItem" => $"{Item(f["Item"])} is taken from you.",
            "TutorialGuide" => $"Tutorial {Tutorial(f)} is added to the Tutorials tab" +
                               ((bool?)f["bShow"] == true ? ", with a hint" : "") +
                               ((bool?)f["bShowInfoMessage"] == true ? " and a message" : "") + ".",
            "ShowTutorialWindow" => $"Tutorial {Tutorial(f)} pops up in a window.",
            "Announce" => "Announcement: " + (Line((string?)f["Key"]) ?? (string?)f["Key"]),
            "StartGeneralEvent" => $"Event {(AssetName(f["Asset"]) is { Length: > 0 } name ? name : "(unnamed)")} plays.",
            "RODSubGraph" => $"Script {AssetName(f["Asset"])} runs.",
            "RODPlayLevelSequence" or "PlayOperatedLevelSequence" => $"Cutscene {(AssetName(f["Sequence"]) is { Length: > 0 } name ? name : "(unnamed)")} plays.",
            "PlayStageAnchorLevelSequence" => $"Cutscene {f["StageAnchorID"]} plays.",
            "SpawnBattleCharacter" => $"Your party joins you: {Join(new JArray(f.Properties().Where(p => p.Name.StartsWith("PartnerID")).Select(p => p.Value)))}.",
            "EnemyDefeatListener" => $"Wait until {f["FinishDeadEnemyCount"] ?? 1} of {Join(f["EnemyLocatorIDs"])} are defeated.",
            "ElapseWorldTime" => $"Time passes until {Enum(f["TimeZone"])}.",
            "ChangeLevel" => $"You travel to {Enum(f["Type"]) ?? "the character creator"}" + (f["QuestId"] is { } quest ? $" for quest {quest}" : "") + ".",
            "CameraFade" => ((bool?)f["bFadeOut"] == true ? "The screen fades out" : "The screen fades in")
                            + ((string?)f["Color"]?["Hex"] is "FFFFFF" ? " to white" : "")
                            + (f["Duration"] is { } seconds ? $" over {seconds} s" : "") + ".",
            "CinematicMode" => "Cutscene mode: " + string.Join(", ", CinematicSwitches
                .Where(s => f[s.Field] is not null)
                .Select(s => Enum(f[s.Field]) == "Disable" ? s.Off : s.On)) + ".",
            // A step left at its class's default number doesn't store it, and that default hides in the game's code.
            "SpawnCastCharacter" => $"{(f["ID"] is { } spawned ? Character(spawned.ToString()) : "Someone")} appears.",
            "DestroyCastCharacter" => $"{(f["ID"] is { } leaving ? Character(leaving.ToString()) : "Someone")} leaves.",
            "PlayAnimation" => $"{Who(f["Target"])} moves ({AssetName(f["Montage"])}).",
            "LookAt" => $"{Who(f["Target"])} looks at {Object(Who(f["LookAtTarget"]))}.",
            "SetEmotion" => $"{Who(f["Target"])} looks {Enum(f["Emotion"])?.TrimEnd('0', '1', '2', '3').ToLowerInvariant()}.",
            "ChangeViewTarget" or "MoveCamera" => $"The camera turns to {Who(f["TargetInfo"])}.",
            "AddRestrictOperation" => "Your controls are limited.",
            "RemoveRestrictOperation" => "Your controls are back.",
            "IDGimmickNotify" => $"Object {f["ID"]} is told \"{f["Message"]}\".",
            "GimmickNotify" => $"The event's object is told \"{f["Message"]}\".",
            _ => null,
        };
        if (!step.Reachable)
            text = $"(Nothing in this script leads here.) {text}";
        var key = kind is "Talk (Blueprint)" or "TalkChat" ? (string?)f["TextID"] : null;
        return new StepSentence(text ?? $"{kind}: {Script.Settings(step)}", StagingKinds.Contains(kind), key);
    }

    readonly Dictionary<string, string?> characters = [];

    // A cast number is a character's own number: NPCData_<number> defines the character, and a partner's entry names
    // its partner code, whose PartnerName_<code> is the name the game shows. Only that chain names anyone; guessing from
    // dialogue is a trap (a talk step's target can be the listener). Extras and partners without a name stay numbers,
    // and the number always shows, so anyone can double-check the name.
    string? Name(string id)
    {
        if (characters.TryGetValue(id, out var known))
            return known;
        var file = game.Provider.Files.Keys.FirstOrDefault(k =>
            k.Contains("/NPC/Data/", StringComparison.OrdinalIgnoreCase) && k.EndsWith($"/NPCData_{id}.uasset", StringComparison.OrdinalIgnoreCase));
        string? name = null;
        if (file is not null)
        {
            var appearance = game.Package(file).GetExports()
                .Select(e => JObject.FromObject(e)["Properties"]?["AppearanceData"])
                .FirstOrDefault(a => a is not null);
            if ((bool?)appearance?["bPartner"] == true && (string?)appearance["PartnerID"] is { Length: > 0 } code)
                name = Line("PartnerName_" + code);
        }
        return characters[id] = name;
    }

    /// <summary>
    /// The lines in the script's own event text, in their numbered order. A cutscene's dialogue lives in its sequence,
    /// not in the script, but its lines are in the event's string table under the script's name (Main_cev_09_02_01_...).
    /// </summary>
    public IReadOnlyList<EventLine> EventLines(Script script)
    {
        var prefix = "Main_" + script.Source.Name.Replace("Flow_", "") + "_";
        return lines.Value.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(k => new EventLine(k, Line(k)!))
            .ToList();
    }

    static string? Pick(JToken? id) => (string?)id is { } text && text.LastIndexOf('.') is > 0 and var dot ? text[(dot + 1)..] : null;

    // A text field's key, whether it reads as the game stores it, {TableId, Key}, or as a project writes it,
    // "Table.Namespace Key": a scene as the mod leaves it holds both.
    static string? TextKey(JToken? text) => text switch
    {
        JObject stored => (string?)stored["Key"],
        JValue { Value: string written } => written[(written.LastIndexOf(' ') + 1)..],
        _ => null,
    };

    /// <summary>
    /// A line of the game's text, or the project's own where it changes it, with its {Rep_...} names filled in as the game
    /// does when it shows it.
    /// </summary>
    public string? Line(string? key)
    {
        if (key is null || !(Edits.TryGetValue(key, out var text) || lines.Value.TryGetValue(key, out text)))
            return null;
        return Replacement().Replace(text, m => lines.Value.GetValueOrDefault(m.Groups[1].Value) ?? m.Value);
    }

    [GeneratedRegex(@"\{Rep_([A-Za-z0-9_]+)\}")]
    private static partial Regex Replacement();

    static string Tutorial(JObject f) =>
        f["Params"] is JArray { Count: > 0 } list && (bool?)f["bUseArray"] == true
            ? string.Join(", ", list.Select(p => $"{Enum(p["Category"])} {p["ID"]}"))
            : $"{Enum(f["TutorialCategory"])} {f["TutorialID"]}";

    static string Item(JToken? item) => item is null ? "an item" : $"item {Enum(item["Category"])?.Replace("ItemCategory_", "")} {item["ItemId"]}";

    // "You" and "The speaker" start a sentence; after a verb they read "you" and "the speaker". Names stay as they are.
    static string Object(string who) => who is "You" || who.StartsWith("Your ") || who.StartsWith("The ")
        ? char.ToLowerInvariant(who[0]) + who[1..]
        : who;

    static string Join(JToken? list) => list is JArray array ? string.Join(", ", array.Select(v => v.ToString())) : list?.ToString() ?? "";

    static string? Enum(JToken? value) => (string?)value is { } text ? text[(text.LastIndexOf(':') + 1)..] : null;

    static string AssetName(JToken? asset)
    {
        var path = asset is JObject reference ? (string?)reference["ObjectPath"] ?? (string?)reference["AssetPathName"] ?? "" : (string?)asset ?? "";
        return path[(path.LastIndexOf('/') + 1)..].Split('.')[0];
    }

    /// <summary>Loads the language's text once; dialogue is looked up in it as steps are described.</summary>
    public static StepText For(Game game, string culture) => new(game, GameText.Load(game, culture));
}
