using System.Text.Json;
using System.Text.RegularExpressions;
using Cardinal.Tables;
using Cardinal.Text;
using Newtonsoft.Json.Linq;
using UAssetAPI.Unversioned;

namespace Cardinal.Mods;

/// <summary>Something wrong with one change, named by what it changes. A blocking problem stops the build; the rest are warnings.</summary>
/// <summary>
/// What a Cardinal mod was built from, kept inside it. A built mod carries whole tables from that game build, so after an
/// update it hides the update's changes to them until it's rebuilt.
/// </summary>
public sealed record BuildStamp(string Game, string Cardinal);

public sealed record EditProblem(string Change, string Problem, bool Blocks)
{
    public EditProblem(ModEdit edit, string problem, bool blocks) : this(edit.Label, problem, blocks) { }

    public EditProblem(TextEdit edit, string problem, bool blocks) : this($"text {edit.Label}", problem, blocks) { }

    public EditProblem(RowAddition row, string problem) : this($"new row {row.Label}", problem, true) { }

    public EditProblem(AddedText text, string problem) : this($"new text {text.Label}", problem, true) { }

    public EditProblem(AssetCopy copy, string problem) : this($"new asset {copy.Label}", problem, true) { }

    public EditProblem(NodeChange change, string problem) : this($"step {change.Label}", problem, true) { }

    public EditProblem(ListItem item, string problem) : this($"new list item {item.Label}", problem, true) { }

    public EditProblem(FieldEdit edit, string problem) : this($"field {edit.Label}", problem, true) { }

    public EditProblem(ListEntry entry, string problem) : this($"new list entry {entry.Label}", problem, true) { }

    public EditProblem(AddedNode added, string problem) : this($"new step {added.Label}", problem, true) { }

    public EditProblem(NodeRule rule, string problem, bool blocks = true) : this($"rule {rule.Label}", problem, blocks) { }

    public EditProblem(ValueRule rule, string problem, bool blocks = true) : this($"rule {rule.Label}", problem, blocks) { }

    public override string ToString() => $"{Change}: {Problem}";
}

/// <summary>Turns a mod project into the files the game loads from Paks\~mods.</summary>
public static class ModBuilder
{
    /// <summary>Where Cardinal keeps its own files inside mods, registry lists and build stamps. None of them is a game file.</summary>
    public const string DataFolder = "EchoesofAincrad/Cardinal/";

    public const string StampFolder = DataFolder + "Builds/";

    /// <summary>
    /// Applies every change to freshly extracted, unmodded files and packs them as project.FileName() in output:
    /// value changes and copied assets into a .utoc and .ucas container, text and the list of copies into the .pak
    /// beside it. A text-only mod is just the .pak. Every change is checked first, so one bad change and nothing gets built at all.
    /// With over, the files installed mods replace start from their copies instead, for a build that goes on top of them.
    /// </summary>
    public static IReadOnlyList<string> Build(Game game, Settings settings, ModProject project, string output, ModConflicts? over = null)
    {
        if (project.Changes == 0)
            throw new EditException("The project has no changes to build.");
        // retoc and repak run from Cardinal's own folder, so a relative output would wander off and land there.
        output = Path.GetFullPath(output);

        // Changes that name mod items wait for Patch, which picks their numbers on each player's PC, and so do entries
        // only on some calendar days, which Errand adds in the running game. They ride along as a manifest, checked
        // here all the same, numbered as this game alone would number them.
        var (named, plain) = Waiting(project);
        var (plan, problems) = Plan(game, settings, plain, over);
        if (named is not null)
            problems.AddRange(Plan(game, settings, Hangers.Provisional(game, named), over).Problems);
        var (text, textProblems) = PlanText(game, plain, true);
        problems.AddRange(textProblems);
        if (problems.Any(p => p.Blocks))
            throw new EditException(string.Join(Environment.NewLine, problems.Where(p => p.Blocks)));

        // A previous build can leave a container behind that this one, with no value changes, would never replace. Stale files are sneaky.
        Directory.CreateDirectory(output);
        foreach (var ext in Extensions)
            File.Delete(Path.Combine(output, project.FileName() + ext));
        var stage = EditableAsset.WorkFolder();
        try
        {
            var files = new List<string>();
            if (plan.Assets.Count > 0)
            {
                var assets = Path.Combine(stage, "assets");
                plan.Steps.ForEach(step => step());
                foreach (var asset in plan.Assets)
                    asset.Write(Path.Combine(assets, asset.File));
                files.AddRange(Retoc.Pack(assets, output, project.FileName()));
            }

            var loose = Path.Combine(stage, "pak");
            foreach (var (culture, file) in text)
                Write(Path.Combine(loose, GameText.FilePath(culture)), file.Write());
            if (plain.AddedAssets.Count > 0)
                Write(Path.Combine(loose, RegistryPatch.ListPath(project)), RegistryPatch.List(plain.AddedAssets));
            if (named is not null)
                Write(Path.Combine(loose, HangerPatch.ManifestPath(project)), named.ToBytes());
            Write(Path.Combine(loose, StampFolder + project.BaseName() + ".json"), JsonSerializer.SerializeToUtf8Bytes(
                new BuildStamp(Snapshot.GameVersion(settings), Diagnostics.Version), new JsonSerializerOptions(JsonSerializerDefaults.Web)));
            if (Directory.Exists(loose))
            {
                var pak = Repak.Pack(loose, output, project.FileName());
                if (!files.Contains(pak))
                    files.Add(pak);
            }
            return files;
        }
        finally
        {
            Directory.Delete(stage, true);
        }
    }

    /// <summary>
    /// The project in two: what waits for Patch (changes that name mod items, and entries only on some calendar days),
    /// with the mod items they name; and the rest, which builds now. Named is null when nothing waits.
    /// </summary>
    public static (ModProject? Named, ModProject Plain) Waiting(ModProject project)
    {
        var (named, plain) = project.Split(text => Hangers.Names(text) || CalendarDays.Dated(text));
        named.Hangers = [.. project.Hangers];
        plain.Hangers = [];
        return named.Hangers.Count == 0 && named.Changes == 0 ? (null, plain) : (named, plain);
    }

    /// <summary>
    /// Checks every change against the current unmodded game: changes that can no longer be made block a build, and
    /// changes whose original value has changed since they were made (usually after a game update) are warnings.
    /// </summary>
    public static IReadOnlyList<EditProblem> Check(Game game, Settings settings, ModProject project)
    {
        project = Hangers.Provisional(game, project);
        var (_, problems) = Plan(game, settings, project);
        var broken = problems.Select(p => p.Change).ToHashSet();
        var sources = TableCatalog.Discover(game).ToDictionary(s => s.Id, StringComparer.OrdinalIgnoreCase);
        var tables = new Dictionary<string, Table>();
        foreach (var edit in project.Edits.Where(e => e.Original is not null && !broken.Contains(e.Label)))
        {
            if (!tables.TryGetValue(edit.Table, out var table))
                tables[edit.Table] = table = sources[edit.Table].Load(game);
            var row = table.Rows.ToList().FindIndex(r => r.Key == edit.Row);
            var current = row >= 0 && table.Field(row, edit.Field) is JValue value ? Table.Cell(value) : null;
            if (current is not null && !ModEdit.Same(current, edit.Original))
                problems.Add(new EditProblem(edit,
                    $"the unmodded game now has {current} here, not {edit.Original} as when this change was made. Your value {edit.Value} still applies.",
                    false));
        }

        var (text, textProblems) = PlanText(game, project, false);
        problems.AddRange(textProblems);
        foreach (var edit in project.TextEdits.Where(e => e.Original is not null))
            if (text.TryGetValue(edit.Culture, out var file) && Original(file, edit) is { } current && current != edit.Original)
                problems.Add(new EditProblem(edit,
                    $"the unmodded game's text here has changed since this edit was made (now \"{current}\"). Your text still applies.",
                    false));
        return problems;
    }

    /// <summary>The game assets a project changes, and the steps that change them, in the order they run.</summary>
    sealed record AssetPlan(List<EditableAsset> Assets, List<Action> Steps);

    // Added rows go in before value edits, so a new row always copies the game's own row, never one the mod already poked at.
    static (AssetPlan Plan, List<EditProblem> Problems) Plan(Game game, Settings settings, ModProject project, ModConflicts? over = null)
    {
        var problems = new List<EditProblem>();
        var plan = new AssetPlan([], []);
        var copies = new List<AssetCopy>();
        if (project.AddedAssets.Count > 0)
        {
            var registry = AssetRegistry.Read(game.Provider.SaveAsset(AssetRegistry.File));
            foreach (var copy in project.AddedAssets)
                if (AssetCopier.Check(game, settings, registry, copy, project.AddedAssets, over) is { } problem)
                    problems.Add(new EditProblem(copy, problem));
                else
                    copies.Add(copy);
        }
        if (project.AssetChanges + copies.Count == 0)
            return (plan, problems);

        var sources = TableCatalog.Discover(game).ToDictionary(s => s.Id, StringComparer.OrdinalIgnoreCase);
        var mappings = new Usmap(settings.MappingsFile!);
        // Paths load case-insensitively, so two spellings of one file have to share one copy, or they'd quietly overwrite each other.
        var assets = new Dictionary<string, EditableAsset>(StringComparer.OrdinalIgnoreCase);
        // A copy holds what its source holds.
        (string, string)? ClassOf(string package) => AssetCopier.ClassOf(game, package, copies);
        // Copies go in first, so the rest of the project can change their steps and lists as if the game had them.
        Audio.VoiceLines? voices = null;
        foreach (var copy in copies)
        {
            var asset = EditableAsset.Copy(settings, mappings, copy, over);
            asset.ClassOf = ClassOf;
            asset.BlueprintKind = kind => AssetCopier.BlueprintKind(game, kind);
            assets[asset.File] = asset;
            plan.Assets.Add(asset);
            if (copy.Fields.Count > 0)
                plan.Steps.Add(() => asset.Apply(copy));
            if (copy.Voice is { } voice)
            {
                voices ??= new Audio.VoiceLines(game, settings);
                var language = copy.From.Contains("_JP/", StringComparison.OrdinalIgnoreCase) ? "Japanese" : "English";
                plan.Steps.Add(() => asset.Mouth(Audio.LipSync.Track(voices.PlayerTakes(voice, language))));
            }
        }
        EditableAsset Asset(string file)
        {
            if (!assets.TryGetValue(file, out var asset))
            {
                assets[file] = asset = EditableAsset.Load(settings, mappings, file, over);
                asset.ClassOf = ClassOf;
                asset.BlueprintKind = kind => AssetCopier.BlueprintKind(game, kind);
                plan.Assets.Add(asset);
            }
            return asset;
        }
        EditTarget? Target(string table, Action<string> fail)
        {
            if (!sources.TryGetValue(table, out var source))
                fail("no such table.");
            else if (source.Target is null)
                fail("this table is read-only.");
            return sources.GetValueOrDefault(table)?.Target;
        }

        foreach (var row in project.AddedRows)
        {
            if (Target(row.Table, p => problems.Add(new EditProblem(row, p))) is not { } target)
                continue;
            if (row.Table.EndsWith("Recipe") && int.TryParse(row.Key, out var recipe) && recipe > ItemTemplate.MaxCraftableId)
            {
                problems.Add(new EditProblem(row, $"the game keeps recipes as 16-bit numbers, so a recipe above {ItemTemplate.MaxCraftableId} would turn into another one."));
                continue;
            }
            var asset = Asset(target.File);
            if (asset.Check(target, row) is { } problem)
                problems.Add(new EditProblem(row, problem));
            else
                plan.Steps.Add(() => asset.Apply(target, row));
        }

        foreach (var edit in project.Edits)
        {
            if (Target(edit.Table, p => problems.Add(new EditProblem(edit, p, true))) is not { } target)
                continue;
            var asset = Asset(target.File);
            if (asset.Check(target, edit) is { } problem)
                problems.Add(new EditProblem(edit, problem, true));
            else
                plan.Steps.Add(() => asset.Apply(target, edit));
        }

        // Same as step rules: a rule that matches no row still builds, but it deserves a raised eyebrow.
        var (valued, valueProblems, unvalued) = ValueRules.Expand(game, sources, project);
        problems.AddRange(valueProblems.Select(p => new EditProblem(p.Rule, p.Problem)));
        problems.AddRange(unvalued.Select(rule => new EditProblem(rule, "it matches no row in the game as it is now.", false)));
        foreach (var (rule, edit) in valued)
        {
            if (Target(edit.Table, p => problems.Add(new EditProblem(rule, p))) is not { } target)
                continue;
            var asset = Asset(target.File);
            if (asset.Check(target, edit) is { } problem)
                problems.Add(new EditProblem(rule, $"row {edit.Row}: {problem}"));
            else
                plan.Steps.Add(() => asset.Apply(target, edit));
        }

        // Entries go on the end after every edit. Each copies an entry the game has, so a list the mod empties has none to copy.
        foreach (var entry in project.AddedListEntries)
        {
            if (entry.Row.Length == 0)
            {
                if (Package(entry.Table, p => problems.Add(new EditProblem(entry, p))) is not { } owner)
                    continue;
                if (owner.Check(entry) is { } problem)
                    problems.Add(new EditProblem(entry, problem));
                else
                    plan.Steps.Add(() => owner.Apply(entry));
                continue;
            }
            if (Target(entry.Table, p => problems.Add(new EditProblem(entry, p))) is not { } target)
                continue;
            var asset = Asset(target.File);
            if (project.Edits.FirstOrDefault(e => e.Table == entry.Table && e.Row == entry.Row && e.Field == entry.List && ModEdit.Kept(e.Value) <= entry.From) is { } cut)
                problems.Add(new EditProblem(entry, ModEdit.Kept(cut.Value) == 0
                    ? "the mod empties this list, so there's nothing left to copy. Change its entries instead."
                    : $"the mod keeps only the first {ModEdit.Kept(cut.Value)} entries of this list, so there's no [{entry.From}] left to copy."));
            else if (asset.Check(target, Checkable(project, entry)) is { } problem)
                problems.Add(new EditProblem(entry, problem));
            else
                plan.Steps.Add(() => asset.Apply(target, entry));
        }

        EditableAsset? Package(string package, Action<string> fail)
        {
            // Scripts name assets in their own case, which isn't always the files' (EventTalk/Pev for EventTalk/PEV).
            var file = package.StartsWith("/Game/") ? game.Spelling(AssetCopier.File(package)) : null;
            if (file is not null && (game.Provider.Files.ContainsKey(file) || assets.ContainsKey(file)))
                return Asset(file);
            fail("no such asset. Write it as a /Game path, as in /Game/ROD/Flow/FlowGraphs/Tutorial/Flow_Tutorial_Chest.");
            return null;
        }

        // Every new step's id is reserved before anything is checked, so steps can link to new steps listed after them.
        var reserved = new List<(AddedNode Added, EditableAsset Asset)>();
        foreach (var added in project.AddedNodes)
        {
            if (Package(added.Asset, p => problems.Add(new EditProblem(added, p))) is not { } asset)
                continue;
            if (asset.Reserve(added) is { } problem)
                problems.Add(new EditProblem(added, problem));
            else
                reserved.Add((added, asset));
        }
        foreach (var (added, asset) in reserved)
        {
            if (asset.Check(added) is { } problem)
                problems.Add(new EditProblem(added, problem));
            else
                plan.Steps.Add(() => asset.Apply(added));
        }

        foreach (var change in project.NodeChanges)
        {
            if (Package(change.Asset, p => problems.Add(new EditProblem(change, p))) is not { } asset)
                continue;
            if (asset.Check(change) is { } problem)
                problems.Add(new EditProblem(change, problem));
            else
                plan.Steps.Add(() => asset.Apply(change));
        }

        // A rule that matches nothing still builds, since a game update can retire steps, but it deserves a second look.
        var (ruled, ruleProblems, unmatched) = NodeRules.Expand(game, project);
        problems.AddRange(ruleProblems.Select(p => new EditProblem(p.Rule, p.Problem)));
        problems.AddRange(unmatched.Select(rule => new EditProblem(rule, "it matches no step in the game as it is now.", false)));
        foreach (var (rule, change) in ruled)
        {
            var asset = Asset(AssetCopier.File(change.Asset));
            if (asset.Check(change) is { } problem)
                problems.Add(new EditProblem(rule, $"step {change.Node} in {change.Asset}: {problem}"));
            else
                plan.Steps.Add(() => asset.Apply(change));
        }

        foreach (var edit in project.FieldEdits)
        {
            if (Package(edit.Asset, p => problems.Add(new EditProblem(edit, p))) is not { } asset)
                continue;
            if (asset.Check(edit) is { } problem)
                problems.Add(new EditProblem(edit, problem));
            else
                plan.Steps.Add(() => asset.Apply(edit));
        }

        foreach (var item in project.AddedListItems)
        {
            if (Package(item.Asset, p => problems.Add(new EditProblem(item, p))) is not { } asset)
                continue;
            if (asset.Check(item) is { } problem)
                problems.Add(new EditProblem(item, problem));
            else
                plan.Steps.Add(() => asset.Apply(item));
        }

        foreach (var text in project.AddedText)
        {
            if (string.IsNullOrWhiteSpace(text.English))
                problems.Add(new EditProblem(text, "it has no English text. Every language without its own falls back to the English."));
            else if (game.StringTablePath(text.Namespace) is not { } path)
                problems.Add(new EditProblem(text, $"the game has no string table called {text.Namespace}."));
            else
            {
                var table = Asset(path);
                if (table.HasText(text.Key))
                    problems.Add(new EditProblem(text, "the game already has text with this key, so the mod would hide the game's own."));
                else
                    plan.Steps.Add(() => table.AddText(text.Key, text.English));
            }
        }
        return (plan, problems);
    }

    /// <summary>
    /// Each touched language's whole text file from the unmodded game, with the project's edits applied when apply is set
    /// and nothing is wrong. A mod replaces a language's file whole, so it carries every single line, not only the changed ones.
    /// </summary>
    static (Dictionary<string, Locres> Files, List<EditProblem> Problems) PlanText(Game game, ModProject project, bool apply)
    {
        var files = new Dictionary<string, Locres>(StringComparer.OrdinalIgnoreCase);
        var problems = new List<EditProblem>();
        // English needs no line for added text: the string table holds the English, and it shows wherever a language has no line.
        var translations = project.AddedText
            .SelectMany(t => t.Text.Where(l => l.Key != GameText.English).Select(l => (Added: t, Culture: l.Key, Line: l.Value)))
            .ToList();
        if (project.TextEdits.Count + translations.Count == 0)
            return (files, problems);

        var cultures = GameText.Cultures(game);
        Locres? Language(string code, Action<string> fail)
        {
            var culture = cultures.FirstOrDefault(c => c.Equals(code, StringComparison.OrdinalIgnoreCase));
            if (culture is null)
            {
                fail($"the game has no text in {code}.");
                return null;
            }
            if (!files.TryGetValue(culture, out var file))
                files[culture] = file = GameText.Load(game, culture);
            return file;
        }

        foreach (var edit in project.TextEdits)
            if (Language(edit.Culture, p => problems.Add(new EditProblem(edit, p, true))) is { } file && Original(file, edit) is null)
                problems.Add(new EditProblem(edit, "the game has no line with this key in this language.", true));
        foreach (var (added, culture, _) in translations)
            Language(culture, p => problems.Add(new EditProblem(added, p)));

        if (apply && problems.Count == 0)
        {
            foreach (var edit in project.TextEdits)
                files[edit.Culture].Set(edit.Namespace, edit.Key, edit.Value);
            foreach (var (added, culture, line) in translations)
                files[culture].Add(added.Namespace, added.Key, line, added.English);
        }
        return (files, problems);
    }

    static string? Original(Locres file, TextEdit edit) => file.Get(edit.Namespace, edit.Key);

    static void Write(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    internal static readonly string[] Extensions = [".utoc", ".ucas", ".pak"];

    /// <summary>
    /// The entry as it can be checked before anything is built. A row the project adds doesn't exist until then, so an
    /// entry on one is checked on the row it copies, whose lists the new row starts out with.
    /// </summary>
    public static ListEntry Checkable(ModProject project, ListEntry entry) =>
        project.FindRow(entry.Table, entry.Row) is { } added ? entry with { Row = added.From } : entry;

    public static string ModsFolder(Settings settings) => Path.Combine(settings.PaksFolder!, "~mods");

    /// <summary>The project's builds in ~mods, at any priority, since a build from before a priority change would still load.</summary>
    public static IReadOnlyList<string> Installed(Settings settings, ModProject project)
    {
        if (!Directory.Exists(ModsFolder(settings)))
            return [];
        var build = new Regex($@"^{Regex.Escape(project.BaseName())}_\d+_P$", RegexOptions.IgnoreCase);
        return Directory.EnumerateFiles(ModsFolder(settings))
            .Where(file => Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)
                           && build.IsMatch(Path.GetFileNameWithoutExtension(file)))
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Builds straight into ~mods. Refuses to replace an earlier build unless overwrite is set, and then removes
    /// it first, so a build that no longer has value changes doesn't leave an old container behind.
    /// </summary>
    public static IReadOnlyList<string> Install(Game game, Settings settings, ModProject project, bool overwrite) =>
        Install(settings, project, overwrite, stage => Build(game, settings, project, stage));

    /// <summary>Installs what build makes in the folder it's given under project's name, as Install does for a project.</summary>
    public static IReadOnlyList<string> Install(Settings settings, ModProject project, bool overwrite, Func<string, IReadOnlyList<string>> build)
    {
        var earlier = Installed(settings, project);
        if (!overwrite && earlier.Count > 0)
            throw new IOException($"{Builds(earlier)} {(earlier.Count == 1 ? "is" : "are")} already in {ModsFolder(settings)}. Replace them to install this build.");
        var stage = EditableAsset.WorkFolder();
        try
        {
            // Build off to the side first, so a failed build can't take the working install down with it.
            var built = build(stage);
            foreach (var file in earlier)
                File.Delete(file);
            Directory.CreateDirectory(ModsFolder(settings));
            return built.Select(file =>
            {
                var target = Path.Combine(ModsFolder(settings), Path.GetFileName(file));
                File.Move(file, target, true);
                return target;
            }).ToList();
        }
        finally
        {
            Directory.Delete(stage, true);
        }
    }

    /// <summary>Installed build files by name, such as "MyMod_1000_P (.pak, .ucas, .utoc)".</summary>
    public static string Builds(IEnumerable<string> files) =>
        string.Join(", ", files.GroupBy(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase)
            .Select(g => $"{g.Key} ({string.Join(", ", g.Select(Path.GetExtension))})"));
}
