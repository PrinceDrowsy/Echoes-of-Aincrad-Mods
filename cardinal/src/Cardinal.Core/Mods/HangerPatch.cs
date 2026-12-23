using System.Globalization;
using Cardinal.Tables;
using Cardinal.Text;

namespace Cardinal.Mods;

/// <summary>
/// What Patch did for mod items and dated entries: the number each item got on this PC, the files it wrote (none
/// without either), and whether dated entries found no Cardinal's Errand to show them.
/// </summary>
public sealed record HangerPatchResult(IReadOnlyDictionary<string, int> Numbers, IReadOnlyList<string> Files, bool NoErrand = false);

/// <summary>
/// Mods that add items by name carry them as a manifest, since only the player's own PC knows every mod installed
/// beside them. Patch reads all of them, picks every item's number (Hangers), and builds one more mod from them on
/// top of everything installed, above every other mod, so a table two mods change keeps both. Same mods, same
/// numbers, same bytes, on every PC. That's what co-op checks. (๑•̀ㅂ•́)و
/// Entries only on some calendar days ride in the same manifests, and go to Cardinal's Errand instead of the build.
/// So does the table of every named item, which Errand keeps saves in step with (see named.lua).
/// </summary>
public static class HangerPatch
{
    public const string Name = "CardinalHangers";

    // Above the merged patch's 9999, which also replaces the item tables: equal priorities are left to chance.
    public const int Priority = ModProject.MergedPriority + 1;

    const string ManifestFolder = ModBuilder.DataFolder + "Hangers/";

    /// <summary>Where a mod's build keeps its manifest, under Cardinal's own folder in the .pak.</summary>
    public static string ManifestPath(ModProject project) => ManifestFolder + project.BaseName() + ".json";

    /// <summary>
    /// Rebuilds the mod items' patch from the mods installed now, after removing the old one and the registry patch,
    /// which has to be rebuilt after it (RegistryPatch.Build). With no mod items installed, it leaves none behind.
    /// Needs the mappings only when there are mod items.
    /// </summary>
    public static HangerPatchResult Build(Settings settings)
    {
        var mods = ModBuilder.ModsFolder(settings);
        var patch = new ModProject { Name = Name, Priority = Priority };
        // The registry patch still lists the last Patch's mod items, which would look like the game's own; Patch
        // rebuilds it right after this anyway.
        // Only files that are there: deleting from a ~mods folder that doesn't exist yet throws too, and would pass for a
        // locked file.
        foreach (var file in ModBuilder.Extensions.Select(ext => Path.Combine(mods, patch.FileName() + ext)).Append(Path.Combine(mods, RegistryPatch.FileName + ".pak")).Where(File.Exists))
            try
            {
                File.Delete(file);
            }
            catch (IOException)
            {
                throw new IOException($"{Path.GetFileName(file)} is in use. Close the game and try again.");
            }

        List<ModProject> manifests;
        using (var provider = Game.Mount(settings, true, mappings: false))
            manifests = provider.Files.Keys
                .Where(k => k.StartsWith(ManifestFolder, StringComparison.OrdinalIgnoreCase) && k.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                .Order(StringComparer.OrdinalIgnoreCase)
                .Select(k => ModProject.FromBytes(provider.SaveAsset(k)) ?? throw new EditException($"{Path.GetFileNameWithoutExtension(k)}'s list of mod items can't be read."))
                .ToList();
        if (manifests.Count == 0)
        {
            Dated(settings, []);
            Named(settings, []);
            return new HangerPatchResult(new Dictionary<string, int>(), []);
        }
        if (settings.Problems().FirstOrDefault() is { } setup)
            throw new EditException($"Mods that add items or sell goods only on some days need Cardinal set up for Patch. {setup}");

        using var game = Game.Open(settings, true);
        var numbers = Hangers.Numbers(game, manifests.SelectMany(m => m.Hangers).ToList());
        var numbered = manifests.Select(m => Hangers.Resolve(m, numbers)).ToList();
        var merged = numbered.Count == 1 ? numbered[0] : ModMerge.Merge(numbered).Merged;
        merged.Name = Name;
        merged.Priority = Priority;
        merged.Hangers = [];
        var (dated, built) = merged.Split(CalendarDays.Dated);
        var items = manifests.SelectMany(m => m.Hangers).ToList();
        if (items.Count > 0)
            foreach (var text in Unknown)
                built.SetAddedText(text);
        var errand = Dated(settings, dated.AddedListEntries.Select(e => Lua(game, e)).ToList());
        var table = Named(settings, Table(game, items, numbers));
        var files = built.Changes == 0 ? [] : ModBuilder.Build(game, settings, built, mods, ModConflicts.Scan(settings));
        return new HangerPatchResult(numbers, [.. files, .. new[] { errand, table }.OfType<string>()], dated.AddedListEntries.Count > 0 && errand is null);
    }

    /// <summary>The list of dated entries Cardinal's Errand reads, beside its scripts.</summary>
    public static string DatedFile(Settings settings) =>
        Path.GetFullPath(Path.Combine(settings.PaksFolder!, "..", "..", "Binaries", "Win64", "ue4ss", "Mods", "CardinalsErrand", "dated.lua"));

    static string? Dated(Settings settings, IReadOnlyList<string> entries) => Errand(DatedFile(settings), entries,
        "-- Written by Cardinal's Patch from every installed mod: entries only on some days, which Errand adds and\n" +
        "-- takes as the date turns. Patch writes it again each time, so changes here don't last.\n");

    /// <summary>The table of every named item and its number on this PC, which Errand reads beside its scripts.</summary>
    public static string NamedFile(Settings settings) => Path.Combine(Path.GetDirectoryName(DatedFile(settings))!, "named.lua");

    static string? Named(Settings settings, IReadOnlyList<string> entries) => Errand(NamedFile(settings), entries,
        "-- Written by Cardinal's Patch from every installed mod: each named item's number on this PC, so Errand can\n" +
        "-- move a save's items when a number changes and keep a missing mod's items safe. Patch writes it again each time.\n");

    // Writes one of Errand's lists, or takes an old one away when it's empty. Returns the file, or null when there's
    // nothing to write or no Errand to write it for.
    static string? Errand(string file, IReadOnlyList<string> entries, string header)
    {
        if (!Directory.Exists(Path.GetDirectoryName(file)))
            return null;
        if (entries.Count == 0)
        {
            File.Delete(file);
            return null;
        }
        File.WriteAllText(file, header + "return {\n" + string.Concat(entries.Select(e => "    " + e + ",\n")) + "}\n");
        return file;
    }

    // The name and description every placeholder wears, for a save's items whose mod isn't installed.
    public const string UnknownName = "ItemName_CardinalUnknown", UnknownDescription = "ItemDesc_CardinalUnknown";

    static readonly AddedText[] Unknown =
    [
        new(Game.TextNamespace, UnknownName, new() { [GameText.English] = "Unknown mod item", ["ja-JP"] = "不明なMODアイテム" }),
        new(Game.TextNamespace, UnknownDescription, new()
        {
            [GameText.English] = "This item comes from a mod that isn't installed right now. It waits here safely and turns back into itself when the mod returns.",
            ["ja-JP"] = "いまインストールされていないMODのアイテムです。ここで大事に預かっていて、MODが戻れば元のアイテムに戻ります。",
        }),
    ];

    // One line per piece a named item puts in a save: its category and number, plus what Errand needs to stand in a
    // placeholder for it once its mod is gone. The catalogue map and upgrade map to copy into, an official row to copy
    // (the kind's lowest number), and the pool, so a missing item can be parked on a number nobody claims. Outfits are
    // three pieces on one set number. Sorted, so the same mods write the same bytes.
    static List<string> Table(Game game, IReadOnlyList<HangerItem> items, IReadOnlyDictionary<string, int> numbers)
    {
        var sources = TableCatalog.Discover(game);
        var categories = game.Provider.MappingsForGame!.Enums["EItemCategory"];
        var lines = new List<string>();
        foreach (var item in items.OrderBy(i => i.Name, StringComparer.Ordinal))
        {
            var pool = Hangers.For(item.Kind)!;
            var outfit = item.Kind == "OutfitSet";
            foreach (var table in outfit ? ["UpperItem", "LowerItem", "GloveItem"] : new[] { item.Kind })
            {
                var kind = sources.First(s => s.Id == "Items/" + table);
                var category = categories.First(c => c.Value == ItemTemplate.Category(kind)).Key;
                var template = kind.Load(game).Rows.Select(r => int.TryParse(r.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : int.MaxValue)
                    .Where(n => n > 0 && n < (outfit ? pool.First * 1000 : pool.First)).Min();
                var upgrade = sources.FirstOrDefault(s => s.Id == "Items/" + table.Replace("Item", "Enhancement"))?.Target?.Map;
                var (number, first, last, step) = outfit
                    ? (numbers[item.Name] * 1000 + 1, pool.First * 1000 + 1, pool.Last * 1000 + 1, 1000)
                    : (numbers[item.Name], pool.First, pool.Last, 1);
                lines.Add(string.Create(CultureInfo.InvariantCulture,
                    $"{{ name = {Quoted(item.Name)}, category = {category}, number = {number}, map = {Quoted(kind.Target!.Map!)}, " +
                    $"upgrade = {(upgrade is null ? "nil" : Quoted(upgrade))}, template = {template}, first = {first}, last = {last}, step = {step} }}"));
            }
        }
        return lines;
    }

    // One entry as Lua: where its list is, its fields, and its days. Lua sets an item category by its number, so a
    // category's name becomes the number the mappings give it.
    static string Lua(Game game, ListEntry entry)
    {
        var categories = game.Provider.MappingsForGame!.Enums["EItemCategory"];
        string Value(string text) =>
            long.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var number) ? text
            : categories.FirstOrDefault(c => c.Value == text) is { Value: not null } category ? category.Key.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : Quoted(text);
        var package = TableCatalog.Discover(game).Single(t => t.Id == entry.Table).Source;
        var table = $"{package}.{package[(package.LastIndexOf('/') + 1)..]}";
        return $"{{ table = {Quoted(table)}, row = {Quoted(entry.Row)}, list = {Quoted(entry.List)}, " +
               $"fields = {{ {string.Join(", ", entry.Fields.Select(f => $"{f.Key} = {Value(f.Value)}"))} }}, on = {CalendarDays.Parse(entry.On!).Lua()} }}";
    }

    static string Quoted(string text) => "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
}
