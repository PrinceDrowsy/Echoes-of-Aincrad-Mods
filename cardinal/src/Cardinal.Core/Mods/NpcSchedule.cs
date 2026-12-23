using System.Globalization;
using Cardinal.Tables;
using CUE4Parse.UE4.Assets.Exports;
using Newtonsoft.Json.Linq;

namespace Cardinal.Mods;

/// <summary>
/// One stop in an NPC's schedule: from which main story step until which it's there (Until -1 for the end of the
/// story), only while its own side story is between SideFrom and SideUntil (-1 for any), and where it stands, X Y Z,
/// facing Turn degrees (null keeps the facing it copied). On keeps it to some days of the Aincrad Calendar, as
/// CalendarDays.Parse reads them, checked by the game itself against the date Errand keeps.
/// </summary>
public sealed record Stop(int From, int Until, int SideFrom, int SideUntil, string At, double? Turn, string? On = null);

/// <summary>
/// When and where one of the project's own NPCs shows up, the way the game's do it: a list of story windows, each
/// with a place of its own. The first stop is the one New NPC made; more stops copy it, each with its own place asset.
/// </summary>
public static class NpcSchedules
{
    const string Sequence = "SequenceData";

    /// <summary>The NPC's stops, in order.</summary>
    public static IReadOnlyList<Stop> Read(ModProject project, int id)
    {
        var data = Data(project, id);
        var windows = new[] { data.Fields.Where(f => f.Key.StartsWith(Sequence + "[0].")).ToDictionary(f => f.Key[(Sequence.Length + 4)..], f => f.Value) }
            .Concat(project.AddedListEntries.Where(e => Of(e, data)).Select(e => e.Fields));
        return windows.Select(w =>
        {
            var place = project.FindAsset(w["Actions"]) ?? throw new EditException($"NPC {id} stands at {w["Actions"]}, which isn't in the project.");
            return new Stop(Number(w, "Min"), Number(w, "Max"), Number(w, "SubMin"), Number(w, "SubMax"),
                place.Fields.GetValueOrDefault("RootData[0].Location", ""),
                place.Fields.TryGetValue("RootData[0].Rotator", out var turn) ? double.Parse(turn.Split(' ')[1], CultureInfo.InvariantCulture) : null,
                Days(w));
        }).ToList();
    }

    /// <summary>Replaces the NPC's schedule, all or nothing. Throws EditException when a stop doesn't fit.</summary>
    public static void Set(Game game, Settings settings, ModProject project, int id, IReadOnlyList<Stop> stops)
    {
        if (stops.Count == 0)
            throw new EditException("An NPC needs at least one stop, or it never shows up at all.");
        if (stops.FirstOrDefault(s => s.Until >= 0 && s.Until < s.From || s.SideUntil >= 0 && s.SideUntil < s.SideFrom) is { } odd)
            throw new EditException($"A stop can't end before it starts ({odd.From} to {odd.Until}).");
        // The game asks every condition of a stop at once, so it can't say "Holly 30 or Pine 1": two stops can.
        if (stops.FirstOrDefault(s => s.On is { } on && CalendarDays.Parse(on) is { Weekday: null } days && days.Last < days.First) is { } wraps)
            throw new EditException($"A stop's days can't run past New Year ({wraps.On}). Give it one stop until Holly 31 and another from Pine 1.");
        var old = Data(project, id);
        var first = project.FindAsset(old.Fields[Sequence + "[0].Actions"])!;
        var stem = first.Package[..(first.Package.LastIndexOf('_') + 1)];
        // Each stop stands in a place asset of its own, as the game's own NPCs that move around do.
        var places = stops.Select((stop, i) => new AssetCopy(first.From, stem + (i + 1))
        {
            Fields = Place(i == 0 ? first.Fields : [], stop),
        }).ToList();
        // A first stop that had days and now doesn't would keep them otherwise.
        var data = old with { Fields = old.Fields.Where(f => !f.Key.StartsWith(Sequence + "[0].OtherSub[", StringComparison.Ordinal)).ToDictionary() };
        foreach (var (field, value) in Window(stops[0], places[0].Package))
            data.Fields[$"{Sequence}[0].{field}"] = value;
        var entries = stops.Skip(1).Select((stop, i) => new ListEntry(data.Package, "", Sequence, 0, Window(stop, places[i + 1].Package))).ToList();

        var registry = AssetRegistry.Read(game.Provider.SaveAsset(AssetRegistry.File));
        foreach (var copy in places.Append(data))
            if (AssetCopier.Check(game, settings, registry, copy, project.AddedAssets) is { } problem)
                throw new EditException(problem);
        foreach (var gone in project.AddedListEntries.Where(e => Of(e, data)).ToList())
            project.RemoveListEntry(gone.Label);
        foreach (var gone in project.AddedAssets.Where(a => a.Package.StartsWith(stem) && places.All(p => p.Package != a.Package)).ToList())
            project.RemoveAsset(gone.Package);
        project.SetAsset(data);
        places.ForEach(project.SetAsset);
        entries.ForEach(project.SetListEntry);
    }

    /// <summary>
    /// Every main story step, as in "13000, Town of Beginnings: Speak with the Item Seller.", with the start and the end
    /// of the story at either end, for picking a stop's window by what happens then.
    /// </summary>
    public static IReadOnlyList<Choice> Steps(Game game)
    {
        var towns = TableCatalog.Discover(game).Single(s => s.Id == "Other/DT_TownList").Load(game).Rows
            .ToDictionary(r => (string?)r.Fields["ID"] ?? "", r => game.Text("AreaTitle_" + (string?)r.Fields["Name"]));
        var steps = game.Provider.Files.Keys.Where(f => f.Contains("/Story/Main/MainStory_") && f.EndsWith(".uasset"))
            .Select(f => (File: f, Number: int.TryParse(Path.GetFileNameWithoutExtension(f)["MainStory_".Length..], out var n) ? n : -1))
            .Where(s => s.Number > 0).OrderBy(s => s.Number)
            .Select(s =>
            {
                var step = JObject.FromObject(game.Load<UObject>(s.File).Properties.ToDictionary(p => p.Name.Text, p => p.Tag?.GenericValue));
                var town = ((string?)step["TownDataAsset"]?["ObjectPath"])?.Split('_').LastOrDefault()?.Split('.')[0];
                var log = (string?)step["TargetMarkerSpecs"]?["TargetMarkerSpecs"]?.FirstOrDefault()?["LogKey"];
                var where = town is not null && towns.GetValueOrDefault(town) is { } name ? $", {name}" : "";
                return new Choice(s.Number.ToString(CultureInfo.InvariantCulture), $"{s.Number}{where}{(log is not null && game.Text(log) is { } said ? ": " + said : "")}");
            });
        return [new Choice("0", "The start of the game"), .. steps, new Choice("-1", "The end of the story")];
    }

    static AssetCopy Data(ModProject project, int id) =>
        project.AddedAssets.FirstOrDefault(a => a.Name == $"NPCData_{id}")
        ?? throw new EditException($"NPC {id} isn't one of the project's own NPCs.");

    static bool Of(ListEntry entry, AssetCopy data) => entry.Table == data.Package && entry.Row.Length == 0 && entry.List == Sequence;

    static int Number(IReadOnlyDictionary<string, string> window, string field) =>
        int.TryParse(window.GetValueOrDefault(field), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : -1;

    static Dictionary<string, string> Window(Stop stop, string place)
    {
        var window = new Dictionary<string, string>
        {
            ["Min"] = stop.From.ToString(CultureInfo.InvariantCulture),
            ["Max"] = stop.Until.ToString(CultureInfo.InvariantCulture),
            ["SubMin"] = stop.SideFrom.ToString(CultureInfo.InvariantCulture),
            ["SubMax"] = stop.SideUntil.ToString(CultureInfo.InvariantCulture),
            ["Actions"] = place,
            // More stops are copies of the first, so one without days has to say so, or it takes the first's.
            ["OtherSub"] = "[]",
        };
        if (stop.On is { } on)
        {
            // A side story range like any other, on the entry Errand keeps today in, in the list just emptied.
            var days = CalendarDays.Parse(on);
            window["OtherSub[0].ID"] = days.Weekday is null ? CalendarDays.DateEntry : CalendarDays.WeekdayEntry;
            window["OtherSub[0].Min"] = (days.Weekday ?? days.First).ToString(CultureInfo.InvariantCulture);
            window["OtherSub[0].Max"] = (days.Weekday ?? days.Last).ToString(CultureInfo.InvariantCulture);
        }
        return window;
    }

    // A stop's days back from its window, when it has them.
    static string? Days(IReadOnlyDictionary<string, string> window) => window.GetValueOrDefault("OtherSub[0].ID") switch
    {
        CalendarDays.DateEntry => new CalendarDays(Number(window, "OtherSub[0].Min"), Number(window, "OtherSub[0].Max"), null).Text(),
        CalendarDays.WeekdayEntry => new CalendarDays(0, 0, Number(window, "OtherSub[0].Min")).Text(),
        _ => null,
    };

    static Dictionary<string, string> Place(IReadOnlyDictionary<string, string> kept, Stop stop)
    {
        var fields = new Dictionary<string, string>(kept) { ["RootData"] = "[..1]", ["RootData[0].Location"] = stop.At };
        if (stop.Turn is { } turn)
            fields["RootData[0].Rotator"] = $"0 {turn.ToString(CultureInfo.InvariantCulture)} 0";
        return fields;
    }
}
