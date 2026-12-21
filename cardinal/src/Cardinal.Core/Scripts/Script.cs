using Cardinal.Mods;
using Cardinal.Tables;
using CUE4Parse.UE4.Assets.Exports;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Cardinal.Scripts;

/// <summary>One of the game's Flow graphs: the scripts behind story events, quests and tutorials.</summary>
public sealed record ScriptSource(string Folder, string Name, string File, string? Copy = null)
{
    /// <summary>The /Game path step changes in a project refer to it by: the script's own, or the project's copy of it.</summary>
    public string Package => Copy ?? "/Game/" + File[Game.ContentRoot.Length..^".uasset".Length];
}

/// <summary>Where one of a step's outputs leads: the next step's id and the input it arrives at.</summary>
public sealed record ScriptLink(string Output, string To, string Input);

/// <summary>
/// A step of a script. Kind is its class, Id its NodeGuid, Fields its own settings, and Text the English for any text
/// keys among them. Number is its place in story order, counted from the start step. A step that isn't Reachable has
/// nothing in the script leading to it, so it just sits there and never runs as the script stands.
/// </summary>
public sealed record ScriptStep(int Number, string Kind, string Id, JObject Fields, IReadOnlyList<ScriptLink> Links,
    IReadOnlyDictionary<string, string> Text, bool Reachable);

public sealed class Script
{
    public const string Folder = "ROD/Flow/FlowGraphs/";

    // Every step stores these; they're shown as the step's id and links instead of as settings.
    static readonly HashSet<string> Bookkeeping = ["GraphNode", "NodeGuid", "Connections"];
    static readonly JsonSerializer Json = JsonSerializer.CreateDefault();

    public ScriptSource Source { get; }
    public IReadOnlyList<ScriptStep> Steps { get; }

    Script(ScriptSource source, IReadOnlyList<ScriptStep> steps)
    {
        Source = source;
        Steps = steps;
    }

    // DLC 1 keeps its scripts beside its other content, so they're listed under a DLC1/ folder of their own.
    const string DlcFolder = "ROD/DLC1/FlowGraphs/";

    public static IReadOnlyList<ScriptSource> List(Game game) =>
        game.FindFiles(Folder, ".uasset").Select(file => Listed(file, Folder, ""))
            .Concat(game.FindFiles(DlcFolder, ".uasset").Select(file => Listed(file, DlcFolder, "DLC1/"))).ToList();

    static ScriptSource Listed(string file, string folder, string group)
    {
        var inside = group + file[(Game.ContentRoot + folder).Length..^".uasset".Length];
        var cut = inside.LastIndexOf('/');
        return new ScriptSource(cut < 0 ? "" : inside[..cut], inside[(cut + 1)..], file);
    }

    /// <summary>The project's own copies of scripts, such as a new NPC's conversations: each reads its game script, and its changes go under the copy.</summary>
    public static IReadOnlyList<ScriptSource> Copies(IReadOnlyList<ScriptSource> scripts, ModProject project)
    {
        var byPackage = scripts.Where(s => s.Copy is null).ToDictionary(s => s.Package, StringComparer.OrdinalIgnoreCase);
        return project.AddedAssets.Where(a => byPackage.ContainsKey(a.From))
            .Select(a => byPackage[a.From] with { Folder = YourMod, Name = a.Name, Copy = a.Package }).ToList();
    }

    /// <summary>The folder the Scripts tab lists a project's copies under.</summary>
    public const string YourMod = "Your mod";

    public static Script Load(Game game, ScriptSource source)
    {
        var found = new List<(string Kind, string Id, JObject Fields, List<ScriptLink> Links)>();
        foreach (var export in game.Package(source.File).GetExports())
        {
            var properties = (JObject.FromObject(export, Json)["Properties"] as JObject) ?? [];
            if (properties["NodeGuid"]?.ToString() is not { Length: > 0 } id)
                continue;
            var links = (properties["Connections"] as JArray ?? [])
                .Select(c => new ScriptLink((string)c["Key"]!, (string)c["Value"]!["NodeGuid"]!, (string)c["Value"]!["PinName"]!))
                .ToList();
            var fields = new JObject(properties.Properties().Where(p => !Bookkeeping.Contains(p.Name)));
            found.Add((export.ExportType, id, fields, links));
        }
        return Ordered(game, source, found);
    }

    /// <summary>
    /// The script as a project leaves it: its new steps in place, with their links and the fields they copy or set, and
    /// the steps it changes by hand. Step rules aren't applied, and a step turned into another kind keeps the fields it had.
    /// Package is where the changes are filed: the script's own, or a copy of it the project makes, like an NPC's own talk.
    /// </summary>
    public Script With(Game game, ModProject project, string? package = null)
    {
        bool Here(string asset) => asset.Equals(package ?? Source.Package, StringComparison.OrdinalIgnoreCase);
        var steps = Steps.Select(s => (Kind: s.Kind, s.Id, Fields: (JObject)s.Fields.DeepClone(), Links: s.Links.ToList())).ToList();
        foreach (var added in project.AddedNodes.Where(n => Here(n.Asset)))
        {
            var copied = added.From is { } from ? Steps.FirstOrDefault(s => s.Id == from)?.Fields.DeepClone() as JObject : null;
            steps.Add((added.Kind, added.Node, copied ?? [], []));
            Change(steps[^1], added.Fields, [], added.Links);
        }
        foreach (var change in project.NodeChanges.Where(c => Here(c.Asset)))
        {
            var at = steps.FindIndex(s => s.Id == change.Node);
            if (at < 0)
                continue;
            if (change.Kind is { } kind)
                steps[at] = steps[at] with { Kind = kind };
            Change(steps[at], change.Fields, change.Outputs, change.Links);
        }
        return Ordered(game, Source, steps);
    }

    // Links are "id" or "id:Pin" as projects write them, and an empty one cuts the output loose.
    static void Change((string Kind, string Id, JObject Fields, List<ScriptLink> Links) step, Dictionary<string, string> fields,
        Dictionary<string, string> outputs, Dictionary<string, string>? links)
    {
        // A path like TargetInfo.ID or Members[0].ID lands inside its group, the way a build sets it.
        foreach (var (name, value) in fields)
            if (step.Fields.SelectToken(name) is { } held)
                held.Replace(value);
            else if (name.IndexOfAny(['.', '[']) < 0)
                step.Fields[name] = value;
            else
                Place(step.Fields, name.Replace("[", ".[").Split('.'), value);
        for (var i = 0; i < step.Links.Count; i++)
            if (outputs.TryGetValue(step.Links[i].Output, out var renamed))
                step.Links[i] = step.Links[i] with { Output = renamed };
        foreach (var (output, to) in links ?? [])
        {
            step.Links.RemoveAll(l => l.Output == output);
            if (to.Length == 0)
                continue;
            var cut = to.IndexOf(':');
            step.Links.Add(cut < 0 ? new ScriptLink(output, to, "In") : new ScriptLink(output, to[..cut], to[(cut + 1)..]));
        }
    }

    // Makes the groups a path walks through that the step doesn't hold yet, as a brand-new step gets them.
    static void Place(JObject fields, string[] parts, string value)
    {
        JToken at = fields;
        for (var i = 0; i < parts.Length; i++)
        {
            var last = i == parts.Length - 1;
            if (parts[i].StartsWith('['))
            {
                var list = (JArray)at;
                var index = int.Parse(parts[i][1..^1]);
                while (list.Count <= index)
                    list.Add(new JObject());
                at = last ? list[index] = value : list[index];
            }
            else if (last)
                ((JObject)at)[parts[i]] = value;
            else
                at = ((JObject)at)[parts[i]] ??= parts[i + 1].StartsWith('[') ? new JArray() : new JObject();
        }
    }

    static Script Ordered(Game game, ScriptSource source, List<(string Kind, string Id, JObject Fields, List<ScriptLink> Links)> found)
    {
        // Story order: breadth first from the start steps along their links, then the orphans nothing leads to.
        var byId = found.ToDictionary(s => s.Id);
        var order = new List<string>();
        var queue = new Queue<string>(found.Where(s => s.Kind.EndsWith("_Start")).Select(s => s.Id));
        while (queue.Count > 0)
        {
            var id = queue.Dequeue();
            if (order.Contains(id) || !byId.TryGetValue(id, out var step))
                continue;
            order.Add(id);
            foreach (var link in step.Links)
                queue.Enqueue(link.To);
        }
        var reachable = order.ToHashSet();
        order.AddRange(found.Select(s => s.Id).Where(id => !reachable.Contains(id)));

        var steps = order.Select((id, i) =>
        {
            var step = byId[id];
            return new ScriptStep(i + 1, step.Kind, id, step.Fields, step.Links, Table.FindText(game, step.Fields),
                reachable.Contains(id));
        }).ToList();
        return new Script(source, steps);
    }

    /// <summary>A step's kind the way humans say it: FlowNode_ShowTutorialWindow becomes plain ShowTutorialWindow.</summary>
    public static string KindName(string kind)
    {
        var name = kind.StartsWith("FlowNode_") ? kind["FlowNode_".Length..] : kind;
        return name.EndsWith("_C") ? name[..^2] + " (Blueprint)" : name;
    }

    /// <summary>A step's settings on one line, with the English after any text key.</summary>
    public static string Settings(ScriptStep step) =>
        string.Join("; ", step.Fields.Properties().Select(p =>
            $"{p.Name} {Table.Cell(p.Value)}" + (step.Text.TryGetValue(p.Name, out var english) ? $" ({english})" : "")));

    /// <summary>
    /// Where a step leads when only some steps are shown: each output followed through hidden steps to the shown ones it
    /// reaches, numbered as shown. Plain continuations read "then 7"; branches name their output, as in "if True: 7".
    /// </summary>
    public string Then(ScriptStep step, Func<ScriptStep, bool> shown, Func<ScriptStep, int> number)
    {
        var byId = Steps.ToDictionary(s => s.Id);
        var parts = new List<string>();
        foreach (var group in step.Links.GroupBy(l => l.Output))
        {
            var reached = new SortedSet<int>();
            var seen = new HashSet<string>();
            var queue = new Queue<string>(group.Select(l => l.To));
            while (queue.Count > 0)
            {
                var id = queue.Dequeue();
                if (!seen.Add(id) || !byId.TryGetValue(id, out var next))
                    continue;
                if (shown(next))
                    reached.Add(number(next));
                else
                    foreach (var link in next.Links)
                        queue.Enqueue(link.To);
            }
            if (reached.Count == 0)
                continue;
            var numbers = string.Join(", ", reached);
            parts.Add(group.Key switch
            {
                "Out" or "Completed" or "Spawned" or "Finish" or "Finished" => $"then {numbers}",
                "Started" => $"as it starts: {numbers}",
                _ => $"if {group.Key}: {numbers}",
            });
        }
        return string.Join("; ", parts);
    }

    /// <summary>Where a step leads, by the numbers of the steps its outputs reach.</summary>
    public string Leads(ScriptStep step) =>
        string.Join("; ", step.Links.Select(l =>
            $"{l.Output} → {(Steps.FirstOrDefault(s => s.Id == l.To) is { } next ? $"{next.Number} {KindName(next.Kind)}" : l.To)}"));
}
