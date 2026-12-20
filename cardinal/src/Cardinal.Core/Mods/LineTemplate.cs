using System.Globalization;
using System.Text.RegularExpressions;
using Cardinal.Scripts;
using Newtonsoft.Json.Linq;

namespace Cardinal.Mods;

/// <summary>
/// A new line of dialogue in Script, spoken right after its Talk step After (a step number or id) by the same speaker.
/// After can also be a line the project added before, to write several in a row.
/// Voice is the text key of a voiced line whose recording and lip sync it borrows, such as a short bark; without one it
/// shows silently. Either way the line stays up for the game's reading time, so a short bark can carry a long line.
/// </summary>
public sealed record NewLine(string Script, string After, string Text, string? Voice = null);

/// <summary>
/// The "new line" template. A line on screen is three things: its text in the scene's own string table, an entry in the
/// scene's talk data, and a Talk step. The step's entry names the table, and the game reads the key from it spelled
/// its own way (see Spelled), so a new key copies its scene's lines and the modder never picks it. (｀・ω・´)
/// </summary>
public static partial class LineTemplate
{
    const string Talk = "FlowNode_Talk_C", Out = "Completed", TalkInfo = "TalkInfoArray";
    const string Bark = "FlowNode_PlayAkEvent", BarkOut = "Out";

    // New lines count up from here, far above the game's own numbers, so lines a game update adds can't take their keys.
    const int First = 90000, Gap = 10;

    /// <summary>Adds the line to the project and returns its text key. Throws EditException when it can't go where asked.</summary>
    public static string Add(Game game, ModProject project, NewLine line)
    {
        if (string.IsNullOrWhiteSpace(line.Text))
            throw new EditException("A new line needs its text.");
        var (source, graph) = Resolve(game, project, line.Script);
        var script = Script.Load(game, source);

        // After is the game's Talk step, or one the project added, which copies one of the game's.
        var added = project.FindAddedNode(graph, line.After);
        var copied = added?.From ?? Step(script, line.After).Id;
        var talk = script.Steps.First(s => s.Id == copied);
        if (talk.Kind != Talk)
            throw new EditException($"Step {line.After} is a {Script.KindName(talk.Kind)}, not a line. A new line goes after one.");
        var next = (added is not null
                       ? added.Links.GetValueOrDefault(Out)
                       : project.FindNode(graph, talk.Id)?.Links?.GetValueOrDefault(Out) ?? talk.Links.FirstOrDefault(l => l.Output == Out)?.To)
                   ?? throw new EditException($"Step {line.After} leads nowhere, so there's no place after it to put a line.");

        var textId = (string?)talk.Fields["TextID"] ?? throw new EditException($"Step {line.After} has no line.");
        var prefix = KeyPrefix().Match(Spelled(textId)) is { Success: true } m
            ? m.Groups[1].Value
            : throw new EditException($"Step {line.After}'s line {textId} isn't named like a scene's lines, so there's no name to give a new one.");
        var data = ((string?)talk.Fields["EventTalkData"]?["ObjectPath"])?.Split('.')[0]
                   ?? throw new EditException($"Step {line.After} has no talk data.");
        var entries = TalkEntries(game, data);
        var from = entries.FindIndex(e => (string?)e["TextID"] == textId);
        if (from < 0)
            throw new EditException($"{data} has no entry for {textId} to copy.");
        var entry = entries[from];
        var table = ((string?)entry["StringTable"]?["ObjectPath"])?.Split('.')[0]
                    ?? throw new EditException($"{data} doesn't say which string table {textId} is in.");
        var ns = table[(table.LastIndexOf('/') + 1)..];

        var lines = Text.GameText.Load(game, Text.GameText.English).Lines.Where(l => l.Namespace == ns).ToList();
        var key = NextKey(lines, project, ns, prefix);
        var english = Speaker(line.Text) is null && Speaker(lines.FirstOrDefault(l => l.Key == Spelled(textId))?.Text) is { } speaker
            ? $"{speaker}: {line.Text}"
            : line.Text;

        // The copy keeps the speaker's table and settings but never speaks itself: a voiced line ends with its voice, so
        // a bark would wipe a long line off the screen after a second. Unvoiced, the game holds it for a reading time
        // worked out from its length, while the bark plays beside it and its lip sync still moves the mouth.
        var fields = new Dictionary<string, string> { ["TextID"] = key };
        var voice = line.Voice is { } borrowed ? Recording(game, borrowed) : [];
        if ((bool?)entry["bNoVioce"] != true)
            fields["bNoVioce"] = "true";
        if (entry["Voice"] is { Type: not JTokenType.Null })
            fields["Voice"] = "";
        foreach (var name in new[] { "LipSyncData_Ja", "LipSyncData_En" })
            if (voice.TryGetValue(name, out var lips))
                fields[name] = lips;
            else if (entry[name] is { Type: not JTokenType.Null })
                fields[name] = "";

        var id = NewId(script, project, graph);
        project.SetAddedText(new AddedText(ns, key, new() { [Text.GameText.English] = english }));
        project.SetListEntry(new ListEntry(data, "", TalkInfo, from, fields));
        // New steps are made before changes land, so the line takes the copied step's changes along: a speaker the
        // project moved to another NPC says the new line too.
        var said = new Dictionary<string, string>(project.FindNode(graph, talk.Id)?.Fields ?? []) { ["TextID"] = key };
        project.SetAddedNode(new AddedNode(graph, id, Talk, said, new() { [Out] = next }) { From = talk.Id });
        // The bark goes off on the speaker just before the line, as the game's own scenes play a voice on a character,
        // and doesn't wait for itself to finish.
        var head = id;
        if (voice.TryGetValue("Voice", out var recording))
        {
            head = NewId(script, project, graph);
            var bark = new Dictionary<string, string> { ["AkEvent"] = recording };
            if (talk.Fields["Target"] is JObject target)
            {
                bark["bSpecifyTarget"] = "true";
                bark["Target.Target"] = (string)target["Target"]!;
                bark["Target.ID"] = said.GetValueOrDefault("Target.ID") ?? (string)target["ID"]!;
            }
            project.SetAddedNode(new AddedNode(graph, head, Bark, bark, new() { [BarkOut] = id }));
        }
        if (added is not null)
            project.SetAddedNode(added with { Links = new(added.Links) { [Out] = head } });
        else
        {
            var change = project.FindNode(graph, talk.Id) ?? new NodeChange(graph, talk.Id, null, [], []);
            project.SetNode(change with { Links = new(change.Links ?? []) { [Out] = head } });
        }
        return key;
    }

    /// <summary>
    /// Takes a line the project added back out of the game's script: its text, its talk data entry, its step and its
    /// bark, with the step before them leading on to the step after again. A relink left that the game already has goes too.
    /// </summary>
    public static void Remove(Script script, ModProject project, string id)
    {
        var graph = script.Source.Package;
        var line = project.FindAddedNode(graph, id) is { Kind: Talk } found
            ? found
            : throw new EditException($"Step {id} isn't a line the project added.");
        var key = line.Fields["TextID"];
        var next = line.Links.GetValueOrDefault(Out, "");
        if (project.AddedNodes.FirstOrDefault(n => n.Asset.Equals(graph, StringComparison.OrdinalIgnoreCase) && n.Kind == Bark && n.Links.GetValueOrDefault(BarkOut) == id) is { } bark)
        {
            project.RemoveAddedNode(graph, bark.Node);
            id = bark.Node;
        }

        if (project.AddedNodes.FirstOrDefault(n => n.Asset.Equals(graph, StringComparison.OrdinalIgnoreCase) && n.Links.GetValueOrDefault(Out) == id) is { } before)
            project.SetAddedNode(before with { Links = new(before.Links) { [Out] = next } });
        else if (project.NodeChanges.FirstOrDefault(c => c.Asset.Equals(graph, StringComparison.OrdinalIgnoreCase) && c.Links?.GetValueOrDefault(Out) == id) is { } change)
        {
            var links = new Dictionary<string, string>(change.Links!) { [Out] = next };
            var original = script.Steps.First(s => s.Id == change.Node).Links.FirstOrDefault(l => l.Output == Out)?.To;
            if (next == original)
                links.Remove(Out);
            if (change is { Kind: null, Fields.Count: 0, Outputs.Count: 0 } && links.Count == 0)
                project.RemoveNode(graph, change.Node);
            else
                project.SetNode(change with { Links = links });
        }

        project.RemoveAddedNode(graph, line.Node);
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

    static List<JToken> TalkEntries(Game game, string data)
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
    static string? Speaker(string? line) =>
        line?.IndexOf(": ", StringComparison.Ordinal) is > 0 and < 40 and var colon && !line[..colon].Contains('\n') ? line[..colon] : null;

    [GeneratedRegex(@"^(.+)_(\d+)$")]
    private static partial Regex KeyPrefix();
}
