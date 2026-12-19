using System.Text.Json;
using System.Text.RegularExpressions;
using Cardinal.Tables;
using Cardinal.Text;
using CUE4Parse.Encryption.Aes;
using CUE4Parse.FileProvider;
using CUE4Parse.UE4.Objects.Core.Misc;
using CUE4Parse.UE4.Versions;
using UAssetAPI.Unversioned;

namespace Cardinal.Mods;

/// <summary>
/// What importing a mod made: the project, what couldn't become a change and why, the mod's other files, split into
/// game files it replaces whole and files of its own, and the game version it was compared with (null for the game as
/// it is now).
/// </summary>
public sealed record ModImportResult(ModProject Project, IReadOnlyList<string> Skipped, IReadOnlyList<string> Replaced,
    IReadOnlyList<string> Added, string? ComparedWith);

/// <summary>
/// Turns a mod made with any tool into a Cardinal project, so it can be merged and rebuilt after game updates: every
/// table it ships is compared with the game's, and each difference becomes the change a project would make, checked the
/// way a build checks it. Files that aren't tables or text can't become changes, so the mod stays installed for those,
/// and the project outranks it so its tables are the ones that count.
/// </summary>
public static partial class ModImport
{
    /// <summary>
    /// Imports the mod in folder. A mod made for an older version still carries that version's tables, so it's compared
    /// with a snapshot of it: madeFor when given, otherwise the saved one its build stamp names, if any.
    /// </summary>
    public static ModImportResult Import(Settings settings, string folder, string name, Snapshot? madeFor = null)
    {
        using var plain = Game.Open(settings);
        using var modded = Game.Open(settings, mod: folder);
        var (files, stamp) = Read(settings, folder);
        if (madeFor is null && stamp is { } built && built.Game != Snapshot.GameVersion(settings) && File.Exists(Snapshot.PathFor(built.Game)))
            madeFor = Snapshot.Load(Snapshot.PathFor(built.Game));
        var project = new ModProject
        {
            Name = name,
            Description = $"Imported by Cardinal from {Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)))}",
            // A pak ships whole tables, so the mod's own copies would hide every change here if it ranked higher.
            Priority = Math.Min(ModProject.MaxPriority, Game.Containers(folder)
                .Select(c => Priority().Match(Path.GetFileName(c)))
                .Where(m => m.Success)
                .Select(m => int.Parse(m.Groups[1].Value) + 1)
                .Append(ModProject.DefaultPriority)
                .Max()),
        };
        var skipped = new List<string>();
        // The stamp only ever spoke to Cardinal, so it's no reason to keep the mod installed.
        var used = files.Where(f => f.StartsWith(ModBuilder.StampFolder, StringComparison.OrdinalIgnoreCase)).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var mappings = new Usmap(settings.MappingsFile!);
        var assets = new Dictionary<string, EditableAsset>(StringComparer.OrdinalIgnoreCase);
        EditableAsset Asset(string file) =>
            assets.TryGetValue(file, out var asset) ? asset : assets[file] = EditableAsset.Load(settings, mappings, file);

        var games = TableCatalog.Discover(plain).ToDictionary(s => s.Id);
        foreach (var source in TableCatalog.Discover(modded))
        {
            if (source.Target is not { } target || !files.Contains(target.File) || !games.TryGetValue(source.Id, out var original))
                continue;
            used.Add(target.File);
            var before = Rows(original.Load(plain));
            var after = Rows(source.Load(modded));
            if (madeFor?.Tables.GetValueOrDefault(source.Id) is { } old)
            {
                after = Rebase(before, after, old.ToDictionary(r => r.Key, r => Snapshot.AsEdits(r.Value)), out var taken);
                skipped.AddRange(taken.Select(key => $"{source.Id} / {key}: the mod added this row, and the update has since added " +
                                                     "its own under the same key. Give the mod's row a key of its own."));
            }
            var table = new RowDiff(source.Id, before, after);
            table.Compare(project, skipped, change => change switch
            {
                ModEdit edit => Asset(target.File).Check(target, edit),
                RowAddition row => Asset(target.File).Check(target, row),
                ListEntry entry => Asset(target.File).Check(target, ModBuilder.Checkable(project, entry)),
                _ => throw new ArgumentException("Not a table change.", nameof(change)),
            });
        }

        ImportText(plain, modded, files, used, project, skipped, madeFor);

        var mine = files.Where(f => !used.Contains(f)).Order(StringComparer.OrdinalIgnoreCase).ToList();
        return new ModImportResult(project, skipped,
            mine.Where(f => plain.Provider.Files.ContainsKey(f)).ToList(),
            mine.Where(f => !plain.Provider.Files.ContainsKey(f)).ToList(),
            madeFor?.Version);
    }

    static Dictionary<string, Dictionary<string, string>> Rows(Table table) =>
        table.Rows.ToDictionary(r => r.Key, r => Snapshot.Flatten(r.Fields, asEdits: true));

    // The mod's table as if it had been made on the game as it is now. Whatever it still has as the version it was made
    // for had it takes today's value, so an update's changes come through and only the mod's own changes are left.
    // Rows the update added are kept, since an older mod can't have heard of them. A row both added under the same key
    // is the update's, and comes back in taken: read as edits, the mod's would quietly turn it into something else.
    // Lists the update reshuffled can come out mixed; a value is all a snapshot knows. ┐(￣ヘ￣)┌
    static Dictionary<string, Dictionary<string, string>> Rebase(Dictionary<string, Dictionary<string, string>> game,
        Dictionary<string, Dictionary<string, string>> mod, Dictionary<string, Dictionary<string, string>> made, out List<string> taken)
    {
        var rebased = new Dictionary<string, Dictionary<string, string>>();
        taken = [];
        foreach (var (key, values) in mod)
        {
            if (!made.TryGetValue(key, out var was))
            {
                if (game.TryGetValue(key, out var theirs) && !Same(values, theirs))
                {
                    rebased[key] = theirs;
                    taken.Add(key);
                }
                else
                    rebased[key] = values;
            }
            else if (game.TryGetValue(key, out var now))
                rebased[key] = Rebase(now, values, was);
            else if (!Same(values, was))
                rebased[key] = values;
        }
        foreach (var (key, values) in game)
            if (!made.ContainsKey(key) && !mod.ContainsKey(key))
                rebased[key] = values;
        return rebased;
    }

    static bool Same(Dictionary<string, string> a, Dictionary<string, string> b) =>
        a.Count == b.Count && a.All(v => b.TryGetValue(v.Key, out var other) && ModEdit.Same(v.Value, other));

    static Dictionary<string, string> Rebase(Dictionary<string, string> now, Dictionary<string, string> mod, Dictionary<string, string> was)
    {
        var row = new Dictionary<string, string>(now);
        foreach (var (path, value) in mod)
            if (!was.TryGetValue(path, out var old) || !ModEdit.Same(value, old))
                row[path] = value;
        foreach (var path in was.Keys.Where(p => !mod.ContainsKey(p)))
            row.Remove(path);
        return row;
    }

    // Every file in the mod's own containers, mounted alone so nothing of the game's sneaks in, and the build stamp
    // Cardinal left in it, if it made the mod.
    static (HashSet<string> Files, BuildStamp? Stamp) Read(Settings settings, string folder)
    {
        using var provider = new DefaultFileProvider(folder, SearchOption.AllDirectories, new VersionContainer(EGame.GAME_UE5_3));
        provider.Initialize();
        provider.SubmitKey(new FGuid(), new FAesKey(settings.HexKey()));
        var stamp = provider.Files.Values.FirstOrDefault(f => f.Path.StartsWith(ModBuilder.StampFolder, StringComparison.OrdinalIgnoreCase)) is { } file
            ? JsonSerializer.Deserialize<BuildStamp>(file.Read(), new JsonSerializerOptions(JsonSerializerDefaults.Web))
            : null;
        return (provider.Files.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase), stamp);
    }

    // The main string table's new keys become added text, and each language's changed lines text edits. A line only
    // counts as the player sees it, so a string table edit hidden behind the game's own English line is left out. Against
    // a snapshot, a line the mod has just as that version had it is the old game talking, not the mod.
    static void ImportText(Game plain, Game modded, HashSet<string> files, HashSet<string> used, ModProject project, List<string> skipped, Snapshot? madeFor)
    {
        var added = new Dictionary<string, Dictionary<string, string>>();
        if (files.Contains(Game.TextTablePath))
        {
            used.Add(Game.TextTablePath);
            foreach (var key in modded.TextKeys.Where(k => !plain.HasText(k)))
                added[key] = new() { [GameText.English] = modded.SourceText(key)! };
        }

        var englishLines = GameText.Load(plain, GameText.English);
        foreach (var key in modded.TextKeys.Where(k => plain.HasText(k) && plain.SourceText(k) != modded.SourceText(k)
                                                       && englishLines.Get(Game.TextNamespace, k) is null))
            project.SetText(new TextEdit(GameText.English, Game.TextNamespace, key, modded.SourceText(key)!, plain.SourceText(key)));

        foreach (var culture in GameText.Cultures(modded))
        {
            var file = GameText.FilePath(culture);
            if (!files.Contains(file))
                continue;
            used.Add(file);
            var before = GameText.Load(plain, culture);
            var after = GameText.Load(modded, culture);
            var old = madeFor?.Text.GetValueOrDefault(culture);
            string? Old(string space, string key) => old?.GetValueOrDefault(space)?.GetValueOrDefault(key);
            foreach (var line in after.Lines)
            {
                var was = before.Get(line.Namespace, line.Key);
                if (line.Namespace == Game.TextNamespace && added.TryGetValue(line.Key, out var lines))
                    lines[culture] = line.Text;
                else if (was != line.Text && Old(line.Namespace, line.Key) != line.Text)
                    project.SetText(new TextEdit(culture, line.Namespace, line.Key, line.Text, was));
            }
            var removed = before.Lines.Count(l => after.Get(l.Namespace, l.Key) is null && (old is null || Old(l.Namespace, l.Key) is not null));
            if (removed > 0)
                skipped.Add($"{culture}: {removed} lines the mod's text leaves out show in English or as their key, which a project can't do.");
        }

        foreach (var (key, lines) in added)
            project.SetAddedText(new AddedText(Game.TextNamespace, key, lines));
    }

    [GeneratedRegex(@"_(\d+)_P\.(pak|utoc)$", RegexOptions.IgnoreCase)]
    private static partial Regex Priority();

    // One table's rows before and after the mod, each a field path to its value as Snapshot flattens them.
    sealed class RowDiff(string id, Dictionary<string, Dictionary<string, string>> before, Dictionary<string, Dictionary<string, string>> after)
    {
        public void Compare(ModProject project, List<string> skipped, Func<object, string?> check)
        {
            void Add(object change, string label, Action set)
            {
                if (check(change) is { } problem)
                    skipped.Add($"{label}: {problem}");
                else
                    set();
            }

            foreach (var (key, values) in after)
            {
                if (!before.TryGetValue(key, out var was))
                {
                    // Its lists can run longer than the copy's: the extra entries go on after the row is added.
                    var (from, fields, missing, entries) = Closest(before.Select(r => (r.Key, r.Value)), values, growLists: true);
                    if (from is null || missing.Count > 0)
                        skipped.Add($"{id} / {key}: no row of the game's is close enough to copy" + (missing.Count > 0 ? $" ({Paths(missing)} would differ)." : "."));
                    else
                    {
                        var row = new RowAddition(id, key, from, fields);
                        var copied = new Dictionary<string, string>(before[from]);
                        foreach (var (path, value) in fields)
                            copied[path] = value;
                        Add(row, $"{id} / {key}", () =>
                        {
                            project.SetRow(row);
                            AddEntries(key, copied, entries, project, skipped, Add);
                        });
                    }
                    continue;
                }
                CompareRow(key, was, values, project, skipped, Add);
            }
            foreach (var key in before.Keys.Where(k => !after.ContainsKey(k)))
                skipped.Add($"{id} / {key}: the mod removes this row, which a project can't do.");
        }

        void CompareRow(string key, Dictionary<string, string> was, Dictionary<string, string> now, ModProject project,
            List<string> skipped, Action<object, string, Action> add)
        {
            var label = $"{id} / {key}";
            var existing = Prefixes(was.Keys);
            var entries = Entries();
            var emptied = now.Where(v => v.Value == "[]" && was.Keys.Any(k => k.StartsWith(v.Key + "["))).Select(v => v.Key).ToList();

            foreach (var (path, value) in now)
            {
                if (NewEntry(path, existing) is { } entry)
                {
                    if (!entries.TryGetValue(entry, out var fields))
                        entries[entry] = fields = [];
                    fields[path[entry.Length..].TrimStart('.')] = value;
                }
                else if (was.GetValueOrDefault(path) is var old && (old is null || !ModEdit.Same(value, old)))
                {
                    var edit = new ModEdit(id, key, path, value, old);
                    add(edit, $"{label} / {path}", () => project.Set(edit));
                }
            }

            // A list the game left empty shows as [] before, so filling it isn't dropping anything.
            var kept = Prefixes(now.Keys);
            foreach (var (path, old) in was.Where(v => !now.ContainsKey(v.Key) && !emptied.Any(e => v.Key.StartsWith(e + "["))
                                                       && !(v.Value == "[]" && now.Keys.Any(k => k.StartsWith(v.Key + "[")))))
            {
                if (Default(old) is { } value && !IsNewEntry(path, kept))
                {
                    var edit = new ModEdit(id, key, path, value, old);
                    add(edit, $"{label} / {path}", () => project.Set(edit));
                }
                else
                    skipped.Add($"{label} / {path}: the mod drops this value or shortens its list, which a project can't do.");
            }

            // A build appends entries after the edits, so a new entry copies an entry as the mod left it, not as the game had it.
            AddEntries(key, now.Where(v => !IsNewEntry(v.Key, existing)).ToDictionary(), entries, project, skipped, add);
        }

        // New entries on the end of a row's lists, each a copy of the row's closest entry in the same list.
        void AddEntries(string key, Dictionary<string, string> was, IDictionary<string, Dictionary<string, string>> entries,
            ModProject project, List<string> skipped, Action<object, string, Action> add)
        {
            var label = $"{id} / {key}";
            foreach (var (entry, fields) in entries)
            {
                var list = entry[..entry.LastIndexOf('[')];
                var copies = was.Keys.Select(k => EntryOf(k, list)).OfType<string>().Distinct()
                    .Select(e => (Key: e, Values: Within(was, e)));
                var (from, set, missing, _) = Closest(copies, fields);
                if (from is null)
                    skipped.Add($"{label} / {entry}: the game's {list} is empty, so there's no entry to copy.");
                else if (missing.Count > 0)
                    skipped.Add($"{label} / {entry}: no entry of the game's is close enough to copy.");
                else
                {
                    var copy = new ListEntry(id, key, list, Index(from), set);
                    add(copy, $"{label} / {entry}", () => project.SetListEntry(copy));
                }
            }
        }
    }

    // The existing row or entry that needs the fewest values set to become the wanted one. Values it has that the wanted
    // one doesn't would leak into the copy: a number or a switch can be set back to its default, anything else can't.
    // A value it leaves at its default isn't stored at all, and setting one of those is a long shot, so a row that stores
    // the field with another value is the much better copy. With growLists, entries past the end of the copy's lists come
    // back to be added after it, as long as each list has an entry to copy.
    static (string? From, Dictionary<string, string> Fields, List<string> Missing, SortedDictionary<string, Dictionary<string, string>> Entries) Closest(
        IEnumerable<(string Key, Dictionary<string, string> Values)> candidates, Dictionary<string, string> wanted, bool growLists = false)
    {
        var wantedPrefixes = Prefixes(wanted.Keys);
        (string? From, Dictionary<string, string> Fields, List<string> Missing, SortedDictionary<string, Dictionary<string, string>> Entries) best = (null, [], [], Entries());
        var bestScore = int.MaxValue;
        foreach (var (key, values) in candidates)
        {
            var prefixes = Prefixes(values.Keys);
            var fields = new Dictionary<string, string>();
            var missing = new List<string>();
            var entries = Entries();
            var unstored = 0;
            foreach (var (path, value) in wanted)
            {
                if (NewEntry(path, prefixes) is { } entry)
                {
                    if (growLists && prefixes.Contains(entry[..entry.LastIndexOf('[')] + "[0]"))
                    {
                        if (!entries.TryGetValue(entry, out var entryFields))
                            entries[entry] = entryFields = [];
                        entryFields[path[entry.Length..].TrimStart('.')] = value;
                    }
                    else
                        missing.Add(path);
                }
                else if (!values.TryGetValue(path, out var has))
                    (fields[path], unstored) = (value, unstored + 1);
                else if (!ModEdit.Same(value, has))
                    fields[path] = value;
            }
            foreach (var (path, value) in values.Where(v => !wanted.ContainsKey(v.Key)))
            {
                if (Default(value) is { } reset && !IsNewEntry(path, wantedPrefixes))
                    fields[path] = reset;
                else
                    missing.Add(path);
            }
            var score = missing.Count * 1000 + entries.Count * 20 + unstored * 10 + fields.Count;
            if (score < bestScore)
                (best, bestScore) = ((key, fields, missing, entries), score);
        }
        return best;
    }

    // Cooked assets leave values at their defaults out, so a value that vanished was set back to its default. Numbers and
    // switches have an obvious one; an enum's or a name's isn't knowable from here.
    static string? Default(string value) =>
        value is "True" or "False" ? "False"
        : double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _) ? "0"
        : null;

    // Every path and every list entry inside it, as in A[1] and A[1].B[0] for A[1].B[0].C.
    static HashSet<string> Prefixes(IEnumerable<string> paths)
    {
        var prefixes = new HashSet<string>();
        foreach (var path in paths)
        {
            prefixes.Add(path);
            for (var at = path.IndexOf(']'); at >= 0; at = path.IndexOf(']', at + 1))
                prefixes.Add(path[..(at + 1)]);
        }
        return prefixes;
    }

    // The first list entry along a path that the other side doesn't have, or null when every one exists.
    static string? NewEntry(string path, HashSet<string> existing)
    {
        for (var at = path.IndexOf(']'); at >= 0; at = path.IndexOf(']', at + 1))
            if (!existing.Contains(path[..(at + 1)]))
                return path[..(at + 1)];
        return null;
    }

    static bool IsNewEntry(string path, HashSet<string> existing) => NewEntry(path, existing) is not null;

    // The entry of list a path is in, as in Drops[2] for Drops[2].Weight, or null when it isn't in that list.
    static string? EntryOf(string path, string list)
    {
        if (!path.StartsWith(list + "["))
            return null;
        var close = path.IndexOf(']', list.Length);
        return path[..(close + 1)];
    }

    // An entry's values by their paths inside it; a list of plain values has one, at the empty path.
    static Dictionary<string, string> Within(Dictionary<string, string> values, string entry) =>
        values.Where(v => v.Key == entry || v.Key.StartsWith(entry + ".") || v.Key.StartsWith(entry + "["))
            .ToDictionary(v => v.Key[entry.Length..].TrimStart('.'), v => v.Value);

    // New entries go on in the mod's order, so Drops[10] comes after Drops[9], not after Drops[1].
    static int EntryOrder(string a, string b)
    {
        var (listA, listB) = (a[..a.LastIndexOf('[')], b[..b.LastIndexOf('[')]);
        var byList = string.CompareOrdinal(listA, listB);
        return byList != 0 ? byList : Index(a).CompareTo(Index(b));
    }

    static SortedDictionary<string, Dictionary<string, string>> Entries() => new(Comparer<string>.Create(EntryOrder));

    static int Index(string entry) => int.Parse(entry[(entry.LastIndexOf('[') + 1)..^1]);

    static string Paths(List<string> paths) => string.Join(", ", paths.Take(3)) + (paths.Count > 3 ? $" and {paths.Count - 3} more" : "");
}
