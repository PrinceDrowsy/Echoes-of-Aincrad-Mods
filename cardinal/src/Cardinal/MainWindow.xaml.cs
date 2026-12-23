using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using Cardinal.Hooks;
using Cardinal.Maps;
using Cardinal.Mods;
using Cardinal.Scripts;
using Cardinal.Seed;
using Cardinal.Tables;
using Cardinal.Text;
using Microsoft.Win32;
using Newtonsoft.Json.Linq;
using UAssetAPI.Unversioned;

namespace Cardinal;

public partial class MainWindow : Window
{
    static readonly Color[] Palette =
    [
        Color.FromRgb(214, 190, 90), Color.FromRgb(60, 140, 70), Color.FromRgb(170, 110, 70), Color.FromRgb(100, 80, 140),
        Color.FromRgb(200, 120, 60), Color.FromRgb(120, 170, 210), Color.FromRgb(40, 105, 55), Color.FromRgb(140, 85, 60),
        Color.FromRgb(110, 170, 90), Color.FromRgb(180, 90, 120), Color.FromRgb(90, 140, 160), Color.FromRgb(160, 160, 80),
        Color.FromRgb(70, 90, 170), Color.FromRgb(200, 200, 200), Color.FromRgb(150, 60, 60), Color.FromRgb(60, 160, 140),
        Color.FromRgb(210, 150, 190), Color.FromRgb(120, 100, 60),
    ];
    static readonly Brush DeveloperBrush = new SolidColorBrush(Color.FromRgb(255, 140, 40));
    static readonly Brush ChangedBrush = new SolidColorBrush(Color.FromRgb(255, 236, 150));
    static readonly Brush TieBrush = new SolidColorBrush(Color.FromRgb(220, 40, 40));
    static readonly Brush OutrankedBrush = new SolidColorBrush(Color.FromRgb(60, 60, 66));

    Settings settings = Settings.Load();
    Game? game;
    IReadOnlyList<TableSource> sources = [];
    TableSource? source;
    Table? table;
    List<GridRow> rows = [];
    FloorMap? floor;
    readonly Dictionary<(string Floor, string Layer), IReadOnlyList<MapMarker>> markerCache = [];
    readonly SemaphoreSlim gate = new(1, 1);

    // Assets parsed for editing, by game file. Several item tables share one asset.
    readonly Dictionary<string, EditableAsset> assets = [];
    Usmap? mappings;

    // The last scan of Paks\~mods, shared by the Installed mods tab and the map. Null until somebody asks.
    ModConflicts? installed;

    // Whether The Seed tab has listed its project since the game was opened.
    bool seedShown;

    // The unmodded game's text by culture, read when a language is first shown.
    readonly Dictionary<string, Locres> texts = new(StringComparer.OrdinalIgnoreCase);
    string? culture;
    List<TextRow> textRows = [];

    Script? script;
    // Gathered the first time a line asks for one, and again for another game.
    IReadOnlyList<Audio.Bark>? barks;
    List<string>? assetPaths;
    IReadOnlyList<ScriptSource> gameScripts = [];
    IReadOnlyList<ScriptSource>? shownCopies;
    string? shownAsset;
    StepText? stepText;
    ScriptIndex? scriptIndex;
    bool indexing;

    // Read once, the first time Used by is asked for; null again when the game is reopened.
    Task<UsedBy?>? usedBy;
    // Where a double-click in the Used by list goes once the table or script it opens has loaded.
    (TableSource Table, string Row)? jumpToRow;
    (ScriptSource Script, string Step)? jumpToStep;

    // The last comparison on the Game updates tab; null until one is made.
    IReadOnlyList<GameChange>? changes;

    // Every hook, read the first time the Hooks tab opens.
    HookIndex? hooks;

    ModProject project = new();
    string? projectPath;
    bool dirty;
    bool showingProject;

    public MainWindow()
    {
        InitializeComponent();
        PaksBox.Text = settings.PaksFolder ?? "";
        KeyBox.Text = settings.AesKey ?? "";
        MappingsBox.Text = settings.MappingsFile ?? "";
        OodleBox.Text = settings.OodleFile ?? "";
        choosingLanguage = true;
        LanguageBox.ItemsSource = GameText.Shipped.Append(settings.TextLanguage).Distinct()
            .Select(c => new CultureItem(c, GameText.NativeName(c))).ToList();
        LanguageBox.SelectedIndex = GameText.Shipped.Append(settings.TextLanguage).Distinct().ToList().IndexOf(settings.TextLanguage);
        choosingLanguage = false;
        HookKindBox.ItemsSource = Enum.GetValues<HookKind>().Select(k => k.ToString().ToLowerInvariant()).Prepend("all").ToList();
        HookKindBox.SelectedIndex = 0;
        WikiSortBox.SelectedIndex = 0;
        Map.Hover += text => Status.Text = text;
        Closing += ConfirmClose;
        Closed += (_, _) => game?.Dispose();
        ShowProject();
    }

    // Game reads run one at a time off the UI thread; clicks made meanwhile politely wait their turn.
    async Task<T?> Run<T>(string message, Func<T> work)
    {
        await gate.WaitAsync();
        Cursor = System.Windows.Input.Cursors.Wait;
        Status.Text = message;
        try
        {
            return await Task.Run(work);
        }
        catch (Exception e)
        {
            Status.Text = e.Message.Split(Environment.NewLine)[0];
            MessageBox.Show(this, e.Message, "Cardinal", MessageBoxButton.OK, MessageBoxImage.Warning);
            return default;
        }
        finally
        {
            Cursor = null;
            gate.Release();
        }
    }

    void DetectPaks(object sender, RoutedEventArgs e)
    {
        var found = Settings.FindPaksFolder();
        if (found is null)
            Status.Text = "Echoes of Aincrad wasn't found in your Steam libraries. Choose the folder by hand.";
        else
            PaksBox.Text = found;
    }

    void BrowsePaks(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose EchoesofAincrad\\Content\\Paks" };
        if (dialog.ShowDialog(this) == true)
            PaksBox.Text = dialog.FolderName;
    }

    void BrowseMappings(object sender, RoutedEventArgs e) => Browse(MappingsBox, "Mappings|*.usmap");

    void BrowseOodle(object sender, RoutedEventArgs e) => Browse(OodleBox, "Oodle library|*.dll");

    void Browse(TextBox box, string filter)
    {
        var dialog = new OpenFileDialog { Filter = filter };
        if (dialog.ShowDialog(this) == true)
            box.Text = dialog.FileName;
    }

    async void DownloadOodle(object sender, RoutedEventArgs e)
    {
        if (await Run("Downloading Oodle...", () => Settings.DownloadOodle().GetAwaiter().GetResult()) is { } path)
        {
            OodleBox.Text = path;
            Status.Text = "Oodle downloaded.";
        }
    }

    void SaveSetup()
    {
        settings.PaksFolder = PaksBox.Text.Trim();
        settings.AesKey = KeyBox.Text.Trim();
        settings.MappingsFile = MappingsBox.Text.Trim();
        settings.OodleFile = OodleBox.Text.Trim();
        settings.Save();
    }

    // The registry patch copies files and reads no table, so players get it without mappings or opening the game.
    async void PatchFromSetup(object sender, RoutedEventArgs e)
    {
        SaveSetup();
        SetupProblems.Text = string.Join(Environment.NewLine, settings.Problems(mappings: false));
        if (SetupProblems.Text.Length == 0)
            await Patch(null);
    }

    async void OpenGame(object sender, RoutedEventArgs e)
    {
        SaveSetup();
        SetupProblems.Text = string.Join(Environment.NewLine, settings.Problems());
        if (SetupProblems.Text.Length > 0)
            return;

        var opened = await Run("Opening the game files...", () =>
        {
            var g = Game.Open(settings);
            return (Game: g, Tables: TableCatalog.Discover(g), Floors: FloorMap.Floors(g), Cultures: GameText.Cultures(g),
                Scripts: Script.List(g));
        });
        if (opened.Game is null)
            return;

        game?.Dispose();
        game = opened.Game;
        barks = null;
        assetPaths = null;
        markerCache.Clear();
        assets.Clear();
        mappings = null;
        installed = null;
        texts.Clear();
        culture = null;
        ModCellsBox.IsChecked = false;
        sources = opened.Tables;
        var view = new ListCollectionView(opened.Tables.ToList());
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(TableSource.Group)));
        TableList.ItemsSource = view;
        gameScripts = opened.Scripts;
        shownCopies = null;
        ShowScriptList();
        StepGrid.ItemsSource = null;
        script = null;
        stepText = null;
        scriptIndex = null;
        usedBy = null;
        hooks = null;
        HookGrid.ItemsSource = null;
        UsesGrid.ItemsSource = null;
        UsesPanel.Visibility = Visibility.Collapsed;
        FloorBox.ItemsSource = opened.Floors;
        FloorBox.SelectedIndex = 0;
        var cultures = opened.Cultures.Select(c => new CultureItem(c, GameText.NativeName(c))).ToList();
        CultureBox.ItemsSource = cultures;
        CultureBox.SelectedIndex = opened.Cultures.ToList().FindIndex(c => c == game.Language);
        choosingLanguage = true;
        LanguageBox.ItemsSource = cultures;
        LanguageBox.SelectedIndex = CultureBox.SelectedIndex;
        choosingLanguage = false;
        AssetsTab.IsEnabled = TablesTab.IsEnabled = ScriptsTab.IsEnabled = TextTab.IsEnabled = MapTab.IsEnabled = ModTab.IsEnabled = MergeTab.IsEnabled = InstalledTab.IsEnabled = UpdatesTab.IsEnabled = HooksTab.IsEnabled = SeedTab.IsEnabled = true;
        ShowMergeList();
        ShowUnreal();
        seedShown = false;
        Status.Text = $"Opened. {opened.Tables.Count} tables, {opened.Scripts.Count} scripts and {opened.Floors.Count} floors found.";
        Tabs.SelectedItem = TablesTab;

        var current = game;
        var saved = await Run("Saving a snapshot of this version of the game for Game updates, the first time only...",
            () => Snapshot.SaveOnce(current, settings));
        if (current != game)
            return;
        ShowSnapshots();
        if (saved && FromBox.Items.Count > 1)
            Status.Text = UpdatesInfo.Text = $"The game has changed since {((SnapshotItem)FromBox.SelectedItem).Name}. Compare them in Game updates to see what changed.";
        else if (saved)
            Status.Text = "Saved a snapshot of this version of the game, so Game updates can show what the next update changes.";
    }

    void ShowUnreal() =>
        UnrealInfo.Text = SeedProject.EditorFile(settings) is null ? SeedProject.UnrealMissing : $"Unreal Engine 5.3: {settings.UnrealFolder}";

    // Listing never pops a dialog: a stray image is shown right here, since the tab is the place to fix it.
    async Task ShowSeed()
    {
        SeedGrid.ItemsSource = null;
        if (game is null || settings.SeedFolder is not { } folder || !SeedProject.IsProject(folder))
        {
            SeedInfo.Text = "No Seed project open. Make one with New project, or open one.";
            return;
        }
        var current = game;
        var (textures, meshes, problem) = await Run("Reading the Seed project...", () =>
        {
            try
            {
                return (SeedProject.Textures(current, folder), SeedProject.Meshes(current, folder), (string?)null);
            }
            catch (EditException e)
            {
                return ([], [], e.Message);
            }
        });
        static string Leaf(string package) => package[(package.LastIndexOf('/') + 1)..];
        SeedGrid.ItemsSource = (textures ?? []).Select(t => new SeedRow(Path.GetRelativePath(folder, t.File), t.Package,
                t.Like is null ? "Replaces the game's" : $"New, set up like {Leaf(t.Like)}", $"{t.Width}x{t.Height}"))
            .Concat((meshes ?? []).Select(m => new SeedRow(Path.GetRelativePath(folder, m.File), m.Package,
                m.Donor == m.Package ? "Replaces the game's" : $"New, borrows from {Leaf(m.Donor)}", "")))
            .ToList();
        Status.Text = SeedInfo.Text = problem ?? $"{folder}: {textures?.Count ?? 0} images, {meshes?.Count ?? 0} meshes. " +
            (textures is { Count: > 0 } || meshes is { Count: > 0 } ? "" : "Put images in the Textures folder or meshes in the Meshes folder, then press Refresh.");
    }

    async void NewSeed(object sender, RoutedEventArgs e)
    {
        if (ChooseFolder("Choose an empty folder for the new Seed project") is not { } folder)
            return;
        if (SeedProject.IsProject(folder))
        {
            Status.Text = $"{folder} already has a Seed project, so it's open now.";
        }
        else
        {
            SeedProject.Create(folder);
            Status.Text = $"Made a Seed project in {folder}. Put your images in its Textures folder and meshes in its Meshes folder.";
        }
        settings.SeedFolder = folder;
        settings.Save();
        await ShowSeed();
    }

    async void OpenSeed(object sender, RoutedEventArgs e)
    {
        if (ChooseFolder("Open a Seed project folder") is not { } folder)
            return;
        if (!SeedProject.IsProject(folder))
        {
            Status.Text = $"{folder} isn't a Seed project. Choose the folder with EchoesofAincrad.uproject in it, or make one with New project.";
            return;
        }
        settings.SeedFolder = folder;
        settings.Save();
        await ShowSeed();
    }

    void OpenSeedTextures(object sender, RoutedEventArgs e)
    {
        if (settings.SeedFolder is not { } folder || !SeedProject.IsProject(folder))
            return;
        var textures = Directory.CreateDirectory(Path.Combine(folder, SeedProject.TexturesFolder)).FullName;
        Process.Start("explorer.exe", textures);
    }

    void OpenSeedMeshes(object sender, RoutedEventArgs e)
    {
        if (settings.SeedFolder is not { } folder || !SeedProject.IsProject(folder))
            return;
        Process.Start("explorer.exe", Directory.CreateDirectory(Path.Combine(folder, SeedProject.MeshesFolder)).FullName);
    }

    // The export lands beside Meshes rather than in it: it's a starting point to reshape, and only what's renamed and put
    // in Meshes gets built.
    async void ExportSeedMesh(object sender, RoutedEventArgs e)
    {
        if (game is null || settings.SeedFolder is not { } folder || !SeedProject.IsProject(folder) || SeedExportName.Text.Trim() is not { Length: > 0 } mesh)
            return;
        var current = game;
        var exports = Path.Combine(folder, SeedProject.ExportsFolder);
        if (await Run($"Exporting {mesh}...", () => Seed.Glb.Export(current, mesh, exports)) is not { } file)
            return;
        Status.Text = $"Exported {Path.GetFileName(file)} into {exports}. Reshape it in Blender, then put it in the Meshes folder at the path of the mesh it becomes.";
        Process.Start("explorer.exe", $"/select,\"{file}\"");
    }

    async void RefreshSeed(object sender, RoutedEventArgs e) => await ShowSeed();

    async void BuildSeedToFolder(object sender, RoutedEventArgs e)
    {
        if (game is null || settings.SeedFolder is not { } folder || !SeedProject.IsProject(folder) || ChooseFolder("Build the mod into") is not { } output)
            return;
        var current = game;
        if (await Run("Building with Unreal, which takes a few minutes...", () => SeedProject.Build(current, settings, folder, output)) is { } build)
            SeedBuilt(build, $"Built {string.Join(", ", build.Files.Select(Path.GetFileName))} into {output}.");
    }

    async void InstallSeed(object sender, RoutedEventArgs e)
    {
        if (game is null || settings.SeedFolder is not { } folder || !SeedProject.IsProject(folder) || !ReplaceOk(SeedProject.Mod(folder)))
            return;
        var current = game;
        if (await Run("Building with Unreal and installing, which takes a few minutes...", () => SeedProject.Install(current, settings, folder, true)) is not { } build)
            return;
        SeedBuilt(build, $"Installed {string.Join(", ", build.Files.Select(Path.GetFileName))}. Start the game to see it.");
        await InstalledChanged();
    }

    void SeedBuilt(SeedBuild build, string done)
    {
        Status.Text = done;
        SeedNotes.Text = string.Join(Environment.NewLine, build.Notes);
        SeedNotes.Visibility = build.Notes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void ChooseUnreal(object sender, RoutedEventArgs e)
    {
        if (ChooseFolder("Choose Unreal Engine 5.3's folder, usually UE_5.3 in Epic Games") is not { } folder)
            return;
        var before = settings.UnrealFolder;
        settings.UnrealFolder = folder;
        if (SeedProject.EditorFile(settings) is null)
        {
            settings.UnrealFolder = before;
            Status.Text = $"{folder} has no Engine\\Binaries\\Win64\\UnrealEditor-Cmd.exe. Choose the UE_5.3 folder itself.";
            return;
        }
        settings.Save();
        ShowUnreal();
    }

    void ShowSnapshots()
    {
        var saved = Snapshot.Saved()
            .Select(path => new SnapshotItem($"{Path.GetFileName(path)[..^".json.gz".Length]} (saved {File.GetLastWriteTime(path):yyyy-MM-dd})", path))
            .ToList();
        FromBox.ItemsSource = ToBox.ItemsSource = saved;
        ToBox.SelectedIndex = saved.Count > 0 ? 0 : -1;
        FromBox.SelectedIndex = Math.Min(1, saved.Count - 1);
        UpdatesInfo.Text = saved.Count switch
        {
            0 => "No snapshots yet. This copy of the game doesn't say which version it is, so Cardinal can't tell its updates apart. "
                 + "The command line's snapshot and changes still work.",
            1 => "One version saved so far. After the game's next update, open the game files in Cardinal again to see what it changed.",
            _ => "Pick two versions and press Compare.",
        };
    }

    async void CompareVersions(object sender, RoutedEventArgs e)
    {
        if (FromBox.SelectedItem is not SnapshotItem from || ToBox.SelectedItem is not SnapshotItem to)
        {
            Status.Text = "Pick two versions to compare.";
            return;
        }
        if (await Run($"Comparing {from.Name} with {to.Name}...", () => Snapshot.Load(from.Path).Compare(Snapshot.Load(to.Path))) is not { } found)
            return;
        changes = found;
        ShowChanges();
        Status.Text = UpdatesInfo.Text;
    }

    void ChangeSearchChanged(object sender, TextChangedEventArgs e) => ShowChanges();

    List<GameChange> ShownChanges()
    {
        var search = ChangeSearchBox.Text.Trim();
        return (changes ?? []).Where(c => search.Length == 0
            || new[] { c.Place, c.Row, c.Field, c.Old, c.New }.Any(v => v?.Contains(search, StringComparison.OrdinalIgnoreCase) == true)).ToList();
    }

    void ShowChanges()
    {
        if (changes is null)
            return;
        var shown = ShownChanges();
        ChangeGrid.ItemsSource = shown.Select(c => new UpdateRow(c.In, c.Place, c.Row, c.Field, c.Old ?? "(new)", c.New ?? "(removed)")).ToList();
        UpdatesInfo.Text = changes.Count == 0
            ? "Nothing changed between these two versions."
            : $"{shown.Count} of {changes.Count} changes: {changes.Count(c => c.In == "Table")} in tables and {changes.Count(c => c.In == "Text")} in text.";
    }

    void ExportChanges(object sender, RoutedEventArgs e)
    {
        if (changes is null)
        {
            Status.Text = "Compare two versions first.";
            return;
        }
        var dialog = new SaveFileDialog { Filter = "CSV|*.csv", FileName = "game update.csv" };
        if (dialog.ShowDialog(this) != true)
            return;
        var shown = ShownChanges();
        Export.Changes(shown, dialog.FileName);
        Status.Text = $"Saved {shown.Count} changes to {dialog.FileName}";
    }

    async void TableSelected(object sender, SelectionChangedEventArgs e)
    {
        if (game is null || TableList.SelectedItem is not TableSource selected)
            return;
        if (await Run($"Reading {selected.Name}...", () => selected.Load(game)) is not { } loaded)
            return;
        source = selected;
        table = loaded;
        Grid.Columns.Clear();
        for (var i = 0; i < loaded.Columns.Count; i++)
            Grid.Columns.Add(Column(loaded.Columns[i], i));
        ShowTable();
        if (jumpToRow is { } jump && jump.Table == selected)
            SelectRow(jump.Row);
        jumpToRow = null;
        NewItemButton.Visibility = ItemTemplate.Kinds([selected]).Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        NewTownButton.Visibility = selected.Id == TownTemplate.Table ? Visibility.Visible : Visibility.Collapsed;
        NewNpcButton.Visibility = NpcTemplate.IsTownList(selected.Id) ? Visibility.Visible : Visibility.Collapsed;
        NewQuestButton.Visibility = selected.Id == "Quests/Quests" ? Visibility.Visible : Visibility.Collapsed;
        Status.Text = $"{selected.Group} / {selected.Name}";
        await CheckEditable(selected);
    }

    bool choosingLanguage;

    // Before the game files are open this only remembers the choice; once they are, it opens them again in it.
    void LanguageSelected(object sender, SelectionChangedEventArgs e)
    {
        if (choosingLanguage || LanguageBox.SelectedItem is not CultureItem selected || selected.Code == settings.TextLanguage)
            return;
        settings.TextLanguage = selected.Code;
        if (game is null)
            settings.Save();
        else
            OpenGame(sender, e);
    }

    async void ScriptSelected(object sender, SelectionChangedEventArgs e)
    {
        if (game is null || ScriptList.SelectedItem is not ScriptSource selected)
            return;
        var current = game;
        var known = stepText;
        var loaded = await Run($"Reading {selected.Name}...",
            () => (Script: Script.Load(current, selected), Text: known ?? StepText.For(current, current.Language)));
        if (loaded.Script is null)
            return;
        script = loaded.Script;
        stepText = loaded.Text;
        ShowSteps();
        if (jumpToStep is { } jump && jump.Script == selected)
            SelectStep(jump.Step);
        jumpToStep = null;
        Status.Text = $"{selected.Folder} / {selected.Name}";
    }

    void ScriptViewChanged(object sender, RoutedEventArgs e) => FilterScripts();

    // The names switch only counts where the story view uses it, so Find never spoils a name the view is still hiding.
    bool RealNames => NamesBox.IsChecked == true && NamesBox.IsEnabled;

    bool FindingInside => InsideBox.IsChecked == true && ScriptSearchBox.Text.Trim().Length > 0;

    // The story view tells each step in a sentence and keeps the staging backstage unless asked; the technical view shows every step raw.
    void ShowSteps()
    {
        if (script is null || stepText is null)
            return;
        // The scene as the project leaves it, so new lines show where they'll play.
        var scene = script.With(game!, project);
        var technical = TechnicalBox.IsChecked == true;
        // The names switch only changes rows where Cardinal names a character itself, which are staging rows.
        NamesBox.IsEnabled = StagingBox.IsChecked == true && !technical;
        stepText.Edits = project.TextEdits.Where(t => t.Culture == game!.Language).Select(t => (t.Key, t.Value))
            .Concat(project.AddedText.Select(t => (t.Key, Value: t.Text.GetValueOrDefault(game!.Language, t.English))))
            .ToDictionary(t => t.Key, t => t.Value);
        var sentences = stepText.Describe(scene, RealNames);
        var words = FindingInside ? ScriptIndex.Words(ScriptSearchBox.Text) : [];
        bool Match(ScriptStep step) => words.Length > 0
            && ScriptIndex.Matches(words, sentences[step.Id].Text, Script.KindName(step.Kind), Script.Settings(step), step.Id, sentences[step.Id].TextKey);
        // A matching step shows even when it only stages the scene, so Find never points at a hidden row.
        bool Shown(ScriptStep step) => technical || StagingBox.IsChecked == true || !sentences[step.Id].Staging || Match(step);
        var shown = scene.Steps.Where(Shown).ToList();
        // Shown steps are numbered 1, 2, 3 as listed, so "then" points at a row that's on screen.
        var numbers = shown.Select((s, i) => (s.Id, i + 1)).ToDictionary();
        int Number(ScriptStep step) => technical ? step.Number : numbers[step.Id];
        var cutscenes = shown.Where(s => s.Kind.Contains("LevelSequence")).ToList();
        var eventLines = technical || cutscenes.Count == 0 ? [] : stepText.EventLines(script);
        var rows = new List<StepRow>();
        foreach (var s in shown)
        {
            var sentence = sentences[s.Id];
            rows.Add(new StepRow(Number(s).ToString(), OneLine(sentence.Text), scene.Then(s, Shown, Number), Script.KindName(s.Kind),
                Script.Settings(s), scene.Leads(s), s.Id, sentence.TextKey, Edited(sentence.TextKey) || Changed(s.Id), Match(s)));
            // With one cutscene the event's lines are its dialogue; with several, there's no telling who says what (´・ω・`)
            if (cutscenes is [var only] && only == s)
                rows.AddRange(eventLines.Select(line =>
                    new StepRow("", "      " + OneLine(line.Text), "", "", "", "", "", line.Key, Edited(line.Key),
                        words.Length > 0 && ScriptIndex.Matches(words, line.Text, line.Key))));
        }
        StepGrid.ItemsSource = rows;
        foreach (var column in new[] { WhatColumn, ThenColumn })
            column.Visibility = technical ? Visibility.Collapsed : Visibility.Visible;
        foreach (var column in new[] { KindColumn, SettingsColumn, LeadsColumn, IdColumn })
            column.Visibility = technical ? Visibility.Visible : Visibility.Collapsed;
        ScriptInfo.Text = (shown.Count == scene.Steps.Count
            ? $"{scene.Source.Package}: {scene.Steps.Count} steps."
            : $"{scene.Source.Package}: {shown.Count} of {scene.Steps.Count} steps; the rest only stage the scene.")
            + (cutscenes.Count > 1 && eventLines.Count > 0 ? $" Its {cutscenes.Count} cutscenes share {eventLines.Count} lines of dialogue." : "")
            + (words.Length > 0 ? $" Find marks {Rows(rows.Count(r => r.Match))}." : "");
    }

    static string Rows(int count) => count == 1 ? "1 row" : $"{count} rows";

    // Subtitles break lines for the screen; in a row they read better as one.
    static string OneLine(string text) => text.Replace("\r\n", " ").Replace('\n', ' ');

    bool Edited(string? key) => key is not null && project.TextEdits.Any(t => t.Culture == game!.Language && t.Key == key);

    bool Changed(string step) =>
        project.FindNode(script!.Source.Package, step) is not null || project.FindAddedNode(script.Source.Package, step) is not null;

    // Dialogue is edited where all the text lives, so a line changed here and in the Text tab is one change, not two
    // fighting ones, in every language.
    void EditLine(object sender, RoutedEventArgs e)
    {
        if (StepGrid.SelectedItem is not StepRow { TextKey: { } key })
        {
            Status.Text = "Pick a line of dialogue to edit.";
            return;
        }
        TextSearchBox.Text = key;
        Tabs.SelectedItem = TextTab;
        Status.Text = $"{key}: double-click its text to change it, then come back to Scripts to see it in the scene.";
    }

    // The window writes lines through the same template as new line on the command line, so the two can't drift apart.
    async void AddLine(object sender, RoutedEventArgs e)
    {
        if (game is null || script is null || StepGrid.SelectedItem is not StepRow { Id.Length: > 0 } row)
        {
            Status.Text = "Pick a line of dialogue to add one after.";
            return;
        }
        var current = game;
        barks ??= await Run("Gathering every character's barks...", () => Audio.BarkCatalogue.Build(current, settings));
        if (barks is null)
            return;
        var step = script.Steps.FirstOrDefault(s => s.Id == row.Id);
        var who = project.FindNode(script.Source.Package, row.Id)?.Fields.GetValueOrDefault("Target.ID") ?? (string?)step?.Fields["Target"]?["ID"] ?? "";
        var voice = Audio.BarkCatalogue.VoiceOf(project, who);
        var theirs = barks.Where(b => b.Voice == voice).ToList();
        var speaker = theirs.FirstOrDefault()?.Speaker ?? (who.Length > 0 ? "NPC " + who : "the speaker");
        var dialog = new NewLineWindow(row.Text.Trim(), speaker, theirs, PlayBark, LineTemplate.Picks(project).Select(p => p.Name).ToList()) { Owner = this };
        if (dialog.ShowDialog() != true)
            return;
        var (adding, line) = (project, new NewLine(script.Source.Package, row.Id, dialog.Line, dialog.Voice, dialog.Before, dialog.Camera, dialog.IsSilent) { If = dialog.If, On = dialog.On });
        if (await Run("Adding the line...", () => LineTemplate.Add(current, adding, line)) is not { } key)
            return;
        MarkDirty();
        ShowSteps();
        ShowText();
        Status.Text = $"Added {key}, highlighted in the scene. Translate it on the Text tab like any other line.";
    }

    // Dialogue options go through the same template as new choice on the command line, like a new line does.
    async void AddOptions(object sender, RoutedEventArgs e)
    {
        if (game is null || script is null || StepGrid.SelectedItem is not StepRow { Id.Length: > 0 } row)
        {
            Status.Text = "Pick a line of dialogue to put dialogue options after.";
            return;
        }
        var current = game;
        barks ??= await Run("Gathering every character's barks...", () => Audio.BarkCatalogue.Build(current, settings));
        if (barks is null)
            return;
        var step = script.Steps.FirstOrDefault(s => s.Id == row.Id);
        var who = project.FindNode(script.Source.Package, row.Id)?.Fields.GetValueOrDefault("Target.ID") ?? (string?)step?.Fields["Target"]?["ID"] ?? "";
        var voice = Audio.BarkCatalogue.VoiceOf(project, who);
        var theirs = barks.Where(b => b.Voice == voice).ToList();
        var speaker = theirs.FirstOrDefault()?.Speaker ?? (who.Length > 0 ? "NPC " + who : "the speaker");
        var dialog = new NewChoiceWindow(row.Text.Trim(), speaker, theirs, Audio.BarkCatalogue.Player(current), PlayBark, PlayPlayerBark) { Owner = this };
        if (dialog.ShowDialog() != true)
            return;
        var (adding, choice) = (project, new NewChoice(script.Source.Package, row.Id, dialog.Options, dialog.Responses, dialog.Said, dialog.Gestures) { Remember = dialog.Remember });
        if (await Run("Adding the dialogue options...", () => LineTemplate.Add(current, adding, choice)) is not { } keys)
            return;
        MarkDirty();
        ShowSteps();
        ShowText();
        Status.Text = $"Added {keys.Count} dialogue options, highlighted in the scene. Translate them on the Text tab like any other line.";
    }

    // A player bark in one of the creator's twelve voices, the first, since nobody here has picked one.
    async void PlayPlayerBark(string voiceEvent)
    {
        if (game is not { } current)
            return;
        var wav = Path.Combine(Path.GetTempPath(), $"cardinal-bark-{voiceEvent[(voiceEvent.LastIndexOf('/') + 1)..]}.wav");
        if (!File.Exists(wav) && await Run("Fetching the bark...", () =>
            {
                Audio.VoiceLines.Decode(new Audio.VoiceLines(current, settings).PlayerVoices(voiceEvent)[0].Recording, wav);
                return true;
            }) != true)
            return;
        new System.Media.SoundPlayer(wav).Play();
        Status.Text = $"Playing {voiceEvent[(voiceEvent.LastIndexOf('/') + 1)..]} in one of the twelve player voices.";
    }

    // A bark heard as the game plays it: its English recording, decoded beside the temp files and played by Windows.
    async void PlayBark(string key)
    {
        if (game is not { } current)
            return;
        var wav = Path.Combine(Path.GetTempPath(), $"cardinal-bark-{key}.wav");
        if (!File.Exists(wav) && await Run($"Fetching {key}...", () =>
            {
                var recordings = new Audio.VoiceLines(current, settings).Recordings(key);
                Audio.VoiceLines.Decode(recordings.FirstOrDefault(r => r.Language.StartsWith("English")) ?? recordings[0], wav);
                return true;
            }) != true)
            return;
        new System.Media.SoundPlayer(wav).Play();
        Status.Text = $"Playing {key}.";
    }

    void RemoveLine(object sender, RoutedEventArgs e)
    {
        if (script is null || StepGrid.SelectedItem is not StepRow row || project.FindAddedNode(script.Source.Package, row.Id) is null)
        {
            Status.Text = "Pick a line your mod added to remove it.";
            return;
        }
        try
        {
            LineTemplate.Remove(script, project, row.Id);
        }
        catch (EditException ex)
        {
            Status.Text = ex.Message;
            return;
        }
        MarkDirty();
        ShowSteps();
        ShowText();
        Status.Text = "Removed the line. The scene runs on as it did before it.";
    }

    void WikiSearchChanged(object sender, TextChangedEventArgs e) => ShowWikiPages();

    void WikiViewChanged(object sender, RoutedEventArgs e) => ShowWikiPages();

    // Wiki order is the only one in sections; A–Z and story time are one flat list, as sections would split them back up.
    void ShowWikiPages()
    {
        var hits = Wiki.Find(WikiSearchBox.Text, WikiSpoilersBox.IsChecked == true);
        var sorted = WikiSortBox.SelectedIndex switch
        {
            1 => hits.OrderBy(h => h.Page.Title, StringComparer.CurrentCultureIgnoreCase),
            2 => hits.OrderBy(h => h.Page.When.Length == 0).ThenBy(h => h.Page.When, StringComparer.Ordinal),
            _ => hits,
        };
        var view = new ListCollectionView(sorted.ToList());
        if (WikiSortBox.SelectedIndex == 0)
            view.GroupDescriptions.Add(new PropertyGroupDescription("Page.Section"));
        var open = (WikiPages.SelectedItem as Wiki.Hit)?.Page;
        WikiPages.ItemsSource = view;
        var hit = view.Cast<Wiki.Hit>().FirstOrDefault(h => h.Page == open) ?? view.Cast<Wiki.Hit>().FirstOrDefault();
        WikiPages.SelectedItem = hit;
        if (hit is null)
            WikiView.Document = null;
    }

    void WikiPageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (WikiPages.SelectedItem is not Wiki.Hit hit)
            return;
        var (document, mark) = Wiki.Render(hit.Page, OpenWikiLink, hit.Marks, WikiSpoilersBox.IsChecked == true);
        WikiView.Document = document;
        // The page has to be laid out before there's anywhere to scroll to.
        if (mark is not null)
            Dispatcher.InvokeAsync(mark.BringIntoView, DispatcherPriority.Loaded);
    }

    void ShowGitHubGuide(object sender, RoutedEventArgs e)
    {
        OpenWikiLink("github");
        Tabs.SelectedItem = WikiTab;
    }

    void OpenWikiLink(string target)
    {
        if (Wiki.Pages.FirstOrDefault(p => p.Name == target) is { } page)
        {
            // A link to a page Find has filtered out clears the search, or there'd be nothing to select.
            if (!WikiPages.Items.Cast<Wiki.Hit>().Any(h => h.Page == page))
                WikiSearchBox.Text = "";
            WikiPages.SelectedItem = WikiPages.Items.Cast<Wiki.Hit>().First(h => h.Page == page);
        }
        else
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
    }

    async void TabChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource != Tabs)
            return;
        if (Tabs.SelectedItem == ScriptsTab)
            ShowSteps();
        // Reading the project loads game textures, so it waits until someone actually opens the tab.
        else if (Tabs.SelectedItem == SeedTab && !seedShown)
        {
            seedShown = true;
            await ShowSeed();
        }
        else if (Tabs.SelectedItem == HooksTab && hooks is null)
            await ShowHooks();
    }

    async Task ShowHooks()
    {
        if (game is not { } current)
            return;
        var folder = HookIndex.Find(settings.PaksFolder);
        if (await Run("Reading the hooks...", () => HookIndex.Load(folder, current)) is not { } read)
            return;
        if (current != game)
            return;
        hooks = read;
        Status.Text = folder is null
            ? $"Read {hooks.Hooks.Count:N0} Blueprint hooks. Native code needs the header dump: set HOOKS = true in Cardinal Mappings' config.lua and start the game once."
            : $"Read {hooks.Hooks.Count:N0} hooks, native ones from {folder}";
        FilterHooks();
    }

    void HookFilterChanged(object sender, RoutedEventArgs e) => FilterHooks();

    // An empty search lists everything, unlike find hooks: 20,000 rows are nothing for a virtualized grid.
    void FilterHooks()
    {
        if (hooks is null)
            return;
        HookKind? kind = HookKindBox.SelectedIndex > 0 ? Enum.GetValues<HookKind>()[HookKindBox.SelectedIndex - 1] : null;
        var search = HookSearchBox.Text.Trim();
        var shown = (search.Length == 0 ? hooks.Hooks.Where(h => kind is null || h.Kind == kind) : hooks.Find(search, kind)).ToList();
        HookGrid.ItemsSource = shown;
        HooksInfo.Text = $"{shown.Count:N0} of {hooks.Hooks.Count:N0} hooks.";
    }

    void CopyHookPath(object sender, RoutedEventArgs e)
    {
        if (HookGrid.SelectedItem is Hook hook)
        {
            Clipboard.SetText(hook.Path);
            Status.Text = $"Copied {hook.Path}";
        }
    }

    void FindHookHandlers(object sender, RoutedEventArgs e)
    {
        if (hooks is null || HookGrid.SelectedItem is not Hook hook)
            return;
        if (hook.Kind is not (HookKind.Delegate or HookKind.Dispatcher))
        {
            Status.Text = "Handlers are for delegates and dispatchers. Pick one of those.";
            return;
        }
        var found = hooks.Handlers(hook);
        HookGrid.ItemsSource = found;
        HooksInfo.Text = found.Count == 0
            ? $"No function takes the same parameters as {hook.Name}."
            : $"{found.Count} functions take the same parameters as {hook.Name}, so they very likely run when it fires. "
              + "A hint, not proof: the headers don't say who listens to what. Change the search to go back.";
    }

    void CopyStepId(object sender, RoutedEventArgs e)
    {
        if (StepGrid.SelectedItem is StepRow row)
        {
            Clipboard.SetText(row.Id);
            Status.Text = $"Copied the id of step {row.Number}.";
        }
    }

    void ScriptSearchChanged(object sender, TextChangedEventArgs e) => FilterScripts();

    void InsideChanged(object sender, RoutedEventArgs e) => FilterScripts();

    // Names filter as you type. Inside scripts, the first search reads every script once, and later ones use what it read.
    async void FilterScripts()
    {
        if (game is null || ScriptList.ItemsSource is not ListCollectionView view)
            return;
        if (FindingInside && scriptIndex is null)
        {
            if (indexing)
                return;
            indexing = true;
            var current = game;
            var sources = view.SourceCollection.Cast<ScriptSource>().ToList();
            var built = await Run("Reading every script for Find, the first time only...",
                () => ScriptIndex.Build(current, StepText.For(current, current.Language), sources));
            indexing = false;
            if (built is null || current != game)
                return;
            scriptIndex = built;
            Status.Text = $"Read {sources.Count} scripts for Find.";
        }

        var find = ScriptSearchBox.Text.Trim();
        var inside = FindingInside && scriptIndex is not null
            ? scriptIndex.Find(find, RealNames).Select(s => s.Source.File).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : null;
        view.Filter = find.Length == 0
            ? null
            : item => item is ScriptSource s && ((s.Folder + "/" + s.Name).Contains(find, StringComparison.OrdinalIgnoreCase)
                                                 || inside?.Contains(s.File) == true);
        ShowSteps();
    }

    static DataGridTextColumn Column(string header, int index)
    {
        var changed = new DataTrigger { Binding = new Binding($"Changed[{index}]"), Value = true };
        changed.Setters.Add(new Setter(DataGridCell.BackgroundProperty, ChangedBrush));
        changed.Setters.Add(new Setter(DataGridCell.ForegroundProperty, Brushes.Black));
        var style = new Style(typeof(DataGridCell));
        style.Triggers.Add(changed);
        return new DataGridTextColumn
        {
            Header = header.Replace("_", "__"),
            // Two-way only because WPF won't let anyone edit a one-way column. CellEdited has the final say on what gets written back.
            Binding = new Binding($"Cells[{index}]"),
            CellStyle = style,
            MaxWidth = 420,
        };
    }

    // Rebuilds the grid rows from the unmodded table, then lays the project's changes on top.
    void ShowTable()
    {
        if (table is null || source is null)
            return;
        rows = table.Cells.Select((cells, i) => new GridRow(i, (string[])cells.Clone())).ToList();
        foreach (var edit in project.Edits.Where(e => e.Table == source.Id).Concat(ValueRules.Edits(table, source.Id, project)))
            ShowEdit(edit, true);
        foreach (var added in project.AddedRows.Where(r => r.Table == source.Id))
            if (AddedRow(added) is { } row)
                rows.Add(row);
        ShowRows();
    }

    // A row the project adds, shown as the game row it copies with the key and the project's values on top, all highlighted
    // so it can't hide in the crowd.
    GridRow? AddedRow(RowAddition added)
    {
        var from = table!.Rows.ToList().FindIndex(r => r.Key == added.From);
        if (from < 0)
            return null;
        var cells = (string[])table.Cells[from].Clone();
        cells[0] = added.Key;
        var columns = table.Columns.ToList();
        foreach (var (field, value) in added.Fields)
        {
            if (columns.IndexOf(field) is var column and > 0)
                cells[column] = value;
            if (columns.IndexOf(field + " (text)") is var textColumn and > 0)
                cells[textColumn] = project.FindAddedText(Game.TextNamespace, value)?.English ?? game?.Text(value) ?? "";
        }
        var row = new GridRow(from, cells) { Added = added };
        for (var column = 0; column < cells.Length; column++)
            row.Changed[column] = true;
        return row;
    }

    void ShowEdit(ModEdit edit, bool applied)
    {
        if (table is null || source?.Id != edit.Table)
            return;
        var column = table.Columns.ToList().IndexOf(edit.Field);
        var row = rows.FirstOrDefault(r => r.Added is null && table.Rows[r.Index].Key == edit.Row);
        if (column > 0 && row is not null)
            row.Set(column, applied ? edit.Value : table.Cells[row.Index][column], applied);
    }

    async Task CheckEditable(TableSource selected)
    {
        if (selected.Target is not { } target)
        {
            EditInfo.Text = "Read-only: Cardinal can't write this kind of table back yet.";
            return;
        }
        EditInfo.Text = "Checking whether this table can be edited...";
        if (!assets.ContainsKey(target.File))
        {
            var checkedAsset = await Run("Checking whether this table can be edited...", () =>
            {
                try
                {
                    return (Asset: EditableAsset.Load(settings, Mappings(), target.File), Error: (string?)null);
                }
                catch (Exception e)
                {
                    return (Asset: (EditableAsset?)null, Error: e.Message);
                }
            });
            if (checkedAsset.Asset is null)
            {
                if (source == selected)
                    EditInfo.Text = $"Read-only for now: {checkedAsset.Error}";
                return;
            }
            assets[target.File] = checkedAsset.Asset;
        }
        if (source == selected)
            EditInfo.Text = assets[target.File].Problem
                            ?? "Double-click a value to change it. Changed values are highlighted and collect in the Mod tab.";
    }

    Usmap Mappings() => mappings ??= new Usmap(settings.MappingsFile!);

    string? CantEdit(GridRow row, int column)
    {
        if (source?.Target is not { } target || table is null)
            return "This table is read-only.";
        if (!assets.TryGetValue(target.File, out var asset))
            return "Still checking whether this table can be edited.";
        if (asset.Problem is { } problem)
            return problem;
        if (column <= 0)
            return row.Added is null ? "The row key can't be changed." : "A new row's key can't be changed. Revert it in the Mod tab and add it again.";
        var name = table.Columns[column];
        if (table.Field(row.Index, name) is not JValue { Type: not JTokenType.Null })
            return table.Field(row.Index, name) is JArray or JObject
                ? $"{name} holds more than one value. Right-click it and choose List entries to change or add entries."
                : $"{name} can't be edited here. Only single values can be: numbers, text, true or false, and choices.";
        return null;
    }

    void CellEditStarting(object sender, DataGridBeginningEditEventArgs e)
    {
        if (CantEdit((GridRow)e.Row.Item, Grid.Columns.IndexOf(e.Column)) is { } reason)
        {
            e.Cancel = true;
            Status.Text = reason;
        }
    }

    void CellEdited(object sender, DataGridCellEditEndingEventArgs e)
    {
        if (e.EditAction != DataGridEditAction.Commit || source?.Target is not { } target || table is null
            || e.EditingElement is not TextBox box)
            return;
        var row = (GridRow)e.Row.Item;
        var column = Grid.Columns.IndexOf(e.Column);
        var text = box.Text.Trim();
        if (text == row.Cells[column])
            return;
        if (row.Added is { } added)
        {
            EditAdded(row, added, target, column, text, box);
            return;
        }

        // The editor's text is what the binding writes into the row after this, so it's set to the value that should stay.
        var original = table.Cells[row.Index][column];
        var edit = new ModEdit(source.Id, table.Rows[row.Index].Key, table.Columns[column], text, original);
        if (ModEdit.Same(text, original))
        {
            project.Remove(edit.Table, edit.Row, edit.Field);
            box.Text = original;
            row.Set(column, original, false);
        }
        else if (assets[target.File].Check(target, edit) is { } problem)
        {
            box.Text = row.Cells[column];
            Status.Text = problem;
            MessageBox.Show(this, problem, "Cardinal", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        else
        {
            project.Set(edit);
            box.Text = text;
            row.Set(column, text, true);
        }
        MarkDirty();
        Status.Text = $"{edit.Field} in row {edit.Row}: {original} -> {text}";
    }

    // A value of a row the project adds goes into the addition itself, checked against a fresh copy of the row it starts from.
    void EditAdded(GridRow row, RowAddition added, EditTarget target, int column, string text, TextBox box)
    {
        var field = table!.Columns[column];
        var changed = added with { Fields = new Dictionary<string, string>(added.Fields) { [field] = text } };
        if (assets[target.File].Check(target, changed) is { } problem)
        {
            box.Text = row.Cells[column];
            Status.Text = problem;
            MessageBox.Show(this, problem, "Cardinal", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        project.SetRow(changed);
        row.Added = changed;
        box.Text = text;
        row.Set(column, text, true);
        MarkDirty();
        Status.Text = $"{field} in new row {added.Key}: {text}";
    }

    async void NewItemClicked(object sender, RoutedEventArgs e)
    {
        if (game is null || source is null || table is null)
            return;
        var cell = Grid.CurrentCell.IsValid ? Grid.CurrentCell : Grid.SelectedCells.FirstOrDefault();
        if (cell.Item is not GridRow { Added: null } selected)
        {
            Status.Text = "Select a cell in the item to copy first (one of the game's own, not a new one).";
            return;
        }
        var from = table.Rows[selected.Index];
        var copying = from.Text.GetValueOrDefault("ItemKey", $"item {from.Key}");
        var dialog = new NewItemWindow(source.Name, copying, ItemTemplate.NextId(game, source, project), ItemTemplate.HasModel(game, source, from),
            ItemTemplate.Nameable(source) ? HangerPrefix(project) : null) { Owner = this };
        if (dialog.ShowDialog() != true)
            return;

        var (current, adding, kind) = (game, project, source.Id);
        var item = new NewItem(kind, from.Key, dialog.Id, dialog.ItemName, dialog.Description) { OwnMesh = dialog.OwnMesh, Hanger = dialog.Hanger };
        if (await Run("Adding the item...", () => ItemTemplate.Add(current, settings, adding, sources, item)) is not { } notes)
            return;
        MarkDirty();
        ShowTable();
        ShowText();
        Status.Text = dialog.Hanger is { } named
            ? $"Added {dialog.ItemName} as {named}, which Patch numbers on each player's PC. Its new row is highlighted at the bottom of the table."
            : $"Added {dialog.ItemName} as {kind} {dialog.Id}. Its new row is highlighted at the bottom of the table.";
        MessageBox.Show(this, string.Join(Environment.NewLine + Environment.NewLine, notes), "Cardinal", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    // A mod item's name starts with its author and mod, as in someone.frost:, so two mods never pick the same one.
    static string HangerPrefix(ModProject project)
    {
        static string Part(string text, string fallback) =>
            System.Text.RegularExpressions.Regex.Replace(text.ToLowerInvariant(), "[^a-z0-9]+", "_").Trim('_') is { Length: > 0 } part ? part : fallback;
        return $"{Part(project.Author, "someone")}.{Part(project.Name, "mod")}:";
    }

    async void NewTownClicked(object sender, RoutedEventArgs e)
    {
        if (game is null || table is null)
            return;
        var cell = Grid.CurrentCell.IsValid ? Grid.CurrentCell : Grid.SelectedCells.FirstOrDefault();
        if (cell.Item is not GridRow { Added: null } selected)
        {
            Status.Text = "Select a cell in the town to copy first (one of the game's own, not a new one).";
            return;
        }
        var from = table.Rows[selected.Index];
        var copying = game.Text("AreaTitle_" + from.Fields["Name"]) ?? $"town {from.Fields["ID"]}";
        var dialog = new NewTownWindow(copying, TownTemplate.NextId(table, project)) { Owner = this };
        if (dialog.ShowDialog() != true)
            return;

        var (current, adding) = (game, project);
        var town = new NewTown(from.Key, dialog.Id, dialog.TownName);
        if (await Run("Adding the town...", () => TownTemplate.Add(current, settings, adding, sources, town)) is not { } notes)
            return;
        MarkDirty();
        ShowTable();
        ShowText();
        Status.Text = $"Added {dialog.TownName} as town {dialog.Id:000}. Its new row is highlighted at the bottom of the table.";
        MessageBox.Show(this, string.Join(Environment.NewLine + Environment.NewLine, notes), "Cardinal", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    async void NewQuestClicked(object sender, RoutedEventArgs e)
    {
        if (game is null || table is null)
            return;
        var cell = Grid.CurrentCell.IsValid ? Grid.CurrentCell : Grid.SelectedCells.FirstOrDefault();
        // Either half of a side quest will do: the playable QST_Free_20020 or its parent QST_Sub_0020.
        if (cell.Item is not GridRow { Added: null } selected || QuestTemplate.Number(table.Rows[selected.Index].Key) is not { } from)
        {
            Status.Text = "Select a cell in the side quest to copy first, a QST_Free_2NNNN or QST_Sub_NNNN row.";
            return;
        }
        var current = game;
        var dialog = new NewQuestWindow(from, current.SourceText($"QuestName_Sub_{from % 10000:0000}") ?? "", QuestTemplate.NextId(current, project)) { Owner = this };
        if (dialog.ShowDialog() != true)
            return;

        var adding = project;
        var quest = new NewQuest(from, dialog.Id, dialog.QuestName, dialog.Description);
        if (await Run("Adding the quest...", () => QuestTemplate.Add(current, settings, adding, quest)) is not { } notes)
            return;
        MarkDirty();
        ShowTable();
        ShowText();
        Status.Text = $"Added quest {dialog.Id}, {dialog.QuestName}. Give it to an NPC with New NPC on a town's NPC table.";
        MessageBox.Show(this, string.Join(Environment.NewLine + Environment.NewLine, notes), "Cardinal", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    async void NewNpcClicked(object sender, RoutedEventArgs e)
    {
        if (game is null || table is null)
            return;
        var cell = Grid.CurrentCell.IsValid ? Grid.CurrentCell : Grid.SelectedCells.FirstOrDefault();
        if (cell.Item is not GridRow { Added: null } selected || (string?)table.Rows[selected.Index].Fields["ID"] is not { } from)
        {
            Status.Text = "Select a cell in the NPC to copy first (one of the game's own, not a new one).";
            return;
        }
        var current = game;
        var dialog = new NewNpcWindow(from, NpcTemplate.NextId(current, project), NpcTemplate.Spot(current, from), QuestTemplate.Made(project),
            () => NpcTemplate.LastSpot(settings.PaksFolder), spot => NpcTemplate.Fits(current, spot, from)) { Owner = this };
        if (dialog.ShowDialog() != true)
            return;

        var adding = project;
        var npc = new NewNpc(from, dialog.Id, dialog.At, dialog.Turn, dialog.Gives is null ? dialog.Script : null, dialog.Gives, dialog.NpcName);
        if (await Run("Adding the NPC...", () => NpcTemplate.Add(current, settings, adding, sources, npc)) is not { } notes)
            return;
        MarkDirty();
        ShowTable();
        ShowText();
        Status.Text = $"Added NPC {dialog.Id}. Its new row is highlighted at the bottom of the table; change its look with NPC look... on the Mod tab.";
        MessageBox.Show(this, string.Join(Environment.NewLine + Environment.NewLine, notes), "Cardinal", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    void SearchChanged(object sender, TextChangedEventArgs e) => ShowRows();

    void ShowRows()
    {
        if (table is null)
            return;
        var search = SearchBox.Text.Trim();
        var shown = search.Length == 0
            ? rows
            : rows.Where(r => r.Cells.Any(c => c.Contains(search, StringComparison.OrdinalIgnoreCase))).ToList();
        Grid.ItemsSource = shown;
        TableInfo.Text = $"{table.Source}  |  {shown.Count} of {table.Rows.Count} rows, {table.Columns.Count} columns";
    }

    // Entries change through the same project edits and checks as cells; a new entry is a ListEntry the build appends.
    void EditListEntries(object sender, RoutedEventArgs e)
    {
        if (game is null || table is null || source is null || Grid.CurrentCell is not { Item: GridRow row, Column: { } column })
        {
            Status.Text = "Pick a cell holding a list first.";
            return;
        }
        if (row.Added is not null)
        {
            Status.Text = "Entries go into the game's own rows. A new row's lists are set through its copied row's values.";
            return;
        }
        if (source.Target is not { } target || !assets.TryGetValue(target.File, out var asset) || asset.Problem is not null)
        {
            Status.Text = CantEdit(row, Grid.Columns.IndexOf(column)) ?? "This table can't be edited.";
            return;
        }
        var field = table.Columns[Grid.Columns.IndexOf(column)];
        // A list spread into columns, as a curve table's Keys[2].Value, opens whole from any of its cells.
        if (table.Field(row.Index, field) is JValue && System.Text.RegularExpressions.Regex.Match(field, @"^[^\[]+(?=\[\d+\])") is { Success: true } spread)
            field = spread.Value;
        var key = table.Rows[row.Index].Key;
        var dialog = new ListEntryWindow(source.Name, key, field, table.Field(row.Index, field) ?? JValue.CreateNull()) { Owner = this };
        if (!dialog.HasLists)
        {
            Status.Text = $"{field} holds no list. Pick a cell that shows a list, like [{{...}}].";
            return;
        }
        if (dialog.ShowDialog() != true)
            return;

        string? problem;
        if (dialog.Adding)
        {
            var entry = new ListEntry(source.Id, key, dialog.List, dialog.Index, dialog.Changed);
            if ((problem = asset.Check(target, entry)) is null)
            {
                project.SetListEntry(entry);
                Status.Text = $"Added {entry.Label}. It goes on the end of the list when the mod is built.";
            }
        }
        else
        {
            var edits = dialog.Fields.Where(f => dialog.Changed.ContainsKey(f.Field)).Select(f => new ModEdit(source.Id, key,
                f.Field.Length == 0 ? $"{dialog.List}[{dialog.Index}]" : $"{dialog.List}[{dialog.Index}].{f.Field}", f.Value.Trim(), f.Game)).ToList();
            problem = edits.Select(edit => asset.Check(target, edit)).FirstOrDefault(p => p is not null);
            if (problem is null)
            {
                edits.ForEach(project.Set);
                Status.Text = $"Changed {edits.Count} values in {dialog.List}[{dialog.Index}] of row {key}.";
            }
        }
        if (problem is not null)
        {
            Status.Text = problem;
            MessageBox.Show(this, problem, "Cardinal", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        MarkDirty();
    }

    async void AddValueRule(object sender, RoutedEventArgs e)
    {
        if (game is null || table is null || source is null || Grid.CurrentCell is not { Item: GridRow row, Column: { } column })
        {
            Status.Text = "Pick a cell in the column to change first.";
            return;
        }
        var columns = table.Columns.ToList();
        var field = columns[Grid.Columns.IndexOf(column)];
        if (field == "Key" || field.EndsWith(" (text)"))
        {
            Status.Text = "Keys can't change, and text changes in the Text tab. Pick a column of values.";
            return;
        }
        var dialog = new ValueRuleWindow(source.Name, field, columns.Where(c => c != "Key" && !c.EndsWith(" (text)")),
            c => row.Cells[columns.IndexOf(c)]) { Owner = this };
        if (dialog.ShowDialog() != true)
            return;
        var (current, adding, kind, where, change) = (game, project, source.Id, dialog.Where, dialog.Change);
        var tables = sources.ToDictionary(s => s.Id, StringComparer.OrdinalIgnoreCase);
        var checkedRule = await Run("Checking the rule against the game...", () =>
        {
            var parsed = ValueRules.Parse(kind, field, where, change);
            return (Rule: parsed, Count: ValueRules.Check(current, settings, tables, adding, parsed));
        });
        if (checkedRule.Rule is not { } rule)
            return;
        var count = checkedRule.Count;
        project.SetValueRule(rule);
        MarkDirty();
        ShowTable();
        Status.Text = $"{rule.Label}: {rule.Change}, changing {count} values. Values you change by hand keep your value.";
    }

    void FindRowUses(object sender, RoutedEventArgs e)
    {
        if (game is null || table is null || source is null || Grid.CurrentCell.Item is not GridRow row)
        {
            Status.Text = "Pick a row first.";
            return;
        }
        if (row.Added is not null)
        {
            Status.Text = "This row is one your mod adds, so nothing in the game uses it yet.";
            return;
        }
        var (current, kind, found) = (game, source, table.Rows[row.Index]);
        var name = found.Text.Values.FirstOrDefault() is { } text ? $"{kind.Name} {found.Key} ({text})" : $"{kind.Name} {found.Key}";
        FindUses(name, index => index.Row(current, kind, found));
    }

    void FindValueUses(object sender, RoutedEventArgs e)
    {
        if (Grid.CurrentCell is not { Item: GridRow row, Column: { } column } || row.Cells[Grid.Columns.IndexOf(column)] is not { Length: > 0 } value)
        {
            Status.Text = "Pick a cell with a value first.";
            return;
        }
        FindUses(value, index => index.Value(value));
    }

    // The first search reads every table and script, about half a minute of patience; later ones are instant (｡•̀ᴗ-)✧
    async void FindUses(string what, Func<UsedBy, IReadOnlyList<Use>> find)
    {
        if (game is null || ScriptList.ItemsSource is not ListCollectionView view)
            return;
        var current = game;
        var tables = sources;
        var scripts = view.SourceCollection.Cast<ScriptSource>().ToList();
        usedBy ??= Run("Reading every table and script for Used by, the first time only...", () => UsedBy.Build(current, tables, scripts));
        var index = await usedBy;
        if (current != game)
            return;
        if (index is null)
        {
            usedBy = null;
            return;
        }
        var uses = find(index);
        UsesGrid.ItemsSource = uses.Select(u => tables.FirstOrDefault(t => t.Id == u.Place) is { } t
            ? new UseRow("Table", u.Place, u.Row, u.Field, u.Note, t)
            : new UseRow("Script", u.Place, u.Row, u.Field, u.Note, scripts.First(s => $"{s.Folder}/{s.Name}" == u.Place))).ToList();
        UsesInfo.Text = uses.Count == 0
            ? $"Nothing in the game's tables or scripts refers to {what}."
            : $"{what} is used in {(uses.Count == 1 ? "1 place" : $"{uses.Count} places")} in the unmodded game. Double-click one, or press Enter, to go there.";
        UsesPanel.Visibility = Visibility.Visible;
        Status.Text = UsesInfo.Text;
    }

    void CloseUses(object sender, RoutedEventArgs e) => UsesPanel.Visibility = Visibility.Collapsed;

    void OpenUse(object sender, System.Windows.Input.MouseButtonEventArgs e) => OpenUse();

    void UsesKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter)
            return;
        e.Handled = true;
        OpenUse();
    }

    // Steps open in the technical view, where their numbers and settings are the ones the list names.
    void OpenUse()
    {
        switch (UsesGrid.SelectedItem)
        {
            case UseRow { Source: TableSource target } use:
                SearchBox.Text = "";
                if (target == source)
                    SelectRow(use.Row);
                else
                {
                    jumpToRow = (target, use.Row);
                    TableList.SelectedItem = target;
                    TableList.ScrollIntoView(target);
                }
                break;
            case UseRow { Source: ScriptSource target } use:
                TechnicalBox.IsChecked = true;
                ScriptSearchBox.Text = "";
                Tabs.SelectedItem = ScriptsTab;
                if (target == script?.Source)
                {
                    ShowSteps();
                    SelectStep(use.Row);
                }
                else
                {
                    jumpToStep = (target, use.Row);
                    ScriptList.SelectedItem = target;
                    ScriptList.ScrollIntoView(target);
                }
                break;
        }
    }

    // The keys every Windows program answers to. The project ones always mean the mod project, from any tab.
    void WindowKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        var mods = System.Windows.Input.Keyboard.Modifiers;
        if (!mods.HasFlag(System.Windows.Input.ModifierKeys.Control) || mods.HasFlag(System.Windows.Input.ModifierKeys.Alt))
            return;
        var shift = mods.HasFlag(System.Windows.Input.ModifierKeys.Shift);
        switch (e.Key)
        {
            case System.Windows.Input.Key.S when shift:
                SaveProjectAs(this, e);
                break;
            case System.Windows.Input.Key.S:
                SaveProject(this, e);
                break;
            case System.Windows.Input.Key.O when !shift:
                OpenProject(this, e);
                break;
            case System.Windows.Input.Key.N when !shift:
                NewProject(this, e);
                break;
            case System.Windows.Input.Key.F when !shift && SearchOf(Tabs.SelectedItem) is { IsEnabled: true } box:
                box.Focus();
                box.SelectAll();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    TextBox? SearchOf(object? tab) =>
        tab == TablesTab ? SearchBox : tab == ScriptsTab ? ScriptSearchBox : tab == TextTab ? TextSearchBox : tab == AssetsTab ? AssetSearchBox : null;

    void OpenChange(object sender, System.Windows.Input.MouseButtonEventArgs e) => OpenChange();

    void ChangeKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter)
            return;
        e.Handled = true;
        OpenChange();
    }

    // A change on the Mod tab opens where it was made, so the list is a way back to everything the mod touches.
    void OpenChange()
    {
        if (game is null || EditList.SelectedItem is not ChangeRow { Edit: var edit })
            return;
        switch (edit)
        {
            case ModEdit change:
                OpenRow(change.Table, change.Row);
                break;
            case RowAddition row:
                OpenRow(row.Table, row.Key);
                break;
            case ListEntry entry:
                OpenRow(entry.Table, entry.Row);
                break;
            case NodeChange step:
                OpenStep(step.Asset, step.Node);
                break;
            case AddedNode step:
                OpenStep(step.Asset, step.Node);
                break;
            case FieldEdit field:
                OpenAsset(field.Asset);
                break;
            case ListItem item:
                OpenAsset(item.Asset);
                break;
            case TextEdit text:
                OpenText(text.Key);
                break;
            case AddedText text:
                OpenText(text.Key);
                break;
            case AssetCopy copy when System.Text.RegularExpressions.Regex.IsMatch(copy.Name, @"^NPC(?:Data|Parts)_\d+$"):
                EditLook(this, new RoutedEventArgs());
                break;
            case AssetCopy copy when ScriptList.ItemsSource is ListCollectionView view
                                     && view.SourceCollection.Cast<ScriptSource>().FirstOrDefault(s => s.Copy == copy.Package) is { } own:
                Tabs.SelectedItem = ScriptsTab;
                ScriptSearchBox.Text = "";
                ScriptList.SelectedItem = own;
                ScriptList.ScrollIntoView(own);
                break;
            default:
                Status.Text = "That change has no page of its own to open; it's listed here with the rest of your mod.";
                break;
        }
    }

    void OpenTable(TableSource table)
    {
        Tabs.SelectedItem = TablesTab;
        SearchBox.Text = "";
        TableList.SelectedItem = table;
        TableList.ScrollIntoView(table);
    }

    void OpenRow(string table, string key)
    {
        if (sources.FirstOrDefault(s => s.Id == table) is not { } target)
            return;
        Tabs.SelectedItem = TablesTab;
        SearchBox.Text = "";
        if (target == source)
            SelectRow(key);
        else
        {
            jumpToRow = (target, key);
            TableList.SelectedItem = target;
            TableList.ScrollIntoView(target);
        }
    }

    void OpenStep(string graph, string node)
    {
        if (ScriptList.ItemsSource is not ListCollectionView view
            || view.SourceCollection.Cast<ScriptSource>().FirstOrDefault(s => s.Package.Equals(graph, StringComparison.OrdinalIgnoreCase)) is not { } target)
            return;
        TechnicalBox.IsChecked = true;
        ScriptSearchBox.Text = "";
        Tabs.SelectedItem = ScriptsTab;
        if (target == script?.Source)
        {
            ShowSteps();
            SelectStep(node);
        }
        else
        {
            jumpToStep = (target, node);
            ScriptList.SelectedItem = target;
            ScriptList.ScrollIntoView(target);
        }
    }

    void OpenAsset(string package)
    {
        Tabs.SelectedItem = AssetsTab;
        AssetSearchBox.Text = package;
        if (AssetList.ItemsSource is IEnumerable<string> found && found.FirstOrDefault(p => p.Equals(package, StringComparison.OrdinalIgnoreCase)) is { } asset)
            AssetList.SelectedItem = asset;
    }

    void OpenText(string key)
    {
        Tabs.SelectedItem = TextTab;
        TextSearchBox.Text = key;
    }

    void SelectRow(string key)
    {
        if ((rows.FirstOrDefault(r => r.Added is null && r.Cells[0] == key) ?? rows.FirstOrDefault(r => r.Added?.Key == key)) is not { } row)
            return;
        // Rows were just replaced, and without a layout pass first the scroll stops short whenever rows have uneven heights.
        Grid.UpdateLayout();
        Grid.ScrollIntoView(row);
        Grid.SelectedCells.Clear();
        Grid.CurrentCell = new DataGridCellInfo(row, Grid.Columns[0]);
        Grid.SelectedCells.Add(Grid.CurrentCell);
    }

    // By its number as a list shows it, or by its id.
    void SelectStep(string step)
    {
        if (StepGrid.ItemsSource is not List<StepRow> steps || steps.FirstOrDefault(r => r.Number == step || r.Id == step) is not { } row)
            return;
        StepGrid.SelectedItem = row;
        StepGrid.UpdateLayout();
        StepGrid.ScrollIntoView(row);
    }

    async void CultureSelected(object sender, SelectionChangedEventArgs e)
    {
        if (game is null || CultureBox.SelectedItem is not CultureItem selected)
            return;
        var current = game;
        if (await Run($"Reading the {selected.Name} text...", () =>
            {
                Locres Text(string c) => texts.TryGetValue(c, out var t) ? t : GameText.Load(current, c);
                return (English: Text(GameText.English), Language: Text(selected.Code));
            }) is not { English: not null } loaded)
            return;
        texts[GameText.English] = loaded.English;
        texts[selected.Code] = loaded.Language;
        culture = selected.Code;
        ShowText();
        Status.Text = $"{selected.Name}: {loaded.Language.Count} lines. Double-click a line's text to change it.";
    }

    // Rebuilds the text rows from the unmodded game, with the project's text edits laid on top.
    void ShowText()
    {
        if (culture is null)
            return;
        var english = texts[GameText.English];
        textRows = texts[culture].Lines.Select(line =>
        {
            var edit = project.FindText(culture, line.Namespace, line.Key);
            return new TextRow(line.Namespace, line.Key, english.Get(line.Namespace, line.Key) ?? "", edit?.Value ?? line.Text, edit is not null);
        }).ToList();
        // Text the project adds comes first. A language without its own line shows the English, as the game does.
        textRows.InsertRange(0, project.AddedText.Select(added => new TextRow(added.Namespace, added.Key, added.English,
            added.Text.GetValueOrDefault(culture, added.English), true, true)));
        ShowTextRows();
    }

    void TextSearchChanged(object sender, TextChangedEventArgs e) => ShowTextRows();

    void ShowTextRows()
    {
        if (culture is null)
            return;
        var search = TextSearchBox.Text.Trim();
        var shown = search.Length == 0
            ? textRows
            : textRows.Where(r => r.Key.Contains(search, StringComparison.OrdinalIgnoreCase)
                                  || r.Text.Contains(search, StringComparison.OrdinalIgnoreCase)
                                  || r.English.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();
        TextGrid.ItemsSource = shown;
        ShowTextInfo();
    }

    void ShowTextInfo()
    {
        if (culture is null || TextGrid.ItemsSource is not List<TextRow> shown)
            return;
        TextInfo.Text = $"{GameText.Name(culture)}  |  {shown.Count} of {textRows.Count} lines  |  " +
                        $"{project.TextEdits.Count(t => t.Culture == culture)} changed by this project. " +
                        "A mod replaces a language's text whole, so two mods that change the same language need merging.";
    }

    void TextEdited(object sender, DataGridCellEditEndingEventArgs e)
    {
        if (e.EditAction != DataGridEditAction.Commit || culture is null || e.EditingElement is not TextBox box)
            return;
        var row = (TextRow)e.Row.Item;
        var text = box.Text;
        if (text == row.Text)
            return;
        if (row.Added)
        {
            try
            {
                TextEditing.SetAdded(project, culture, row.Namespace, row.Key, text == row.English && culture != GameText.English ? "" : text);
            }
            catch (EditException problem)
            {
                box.Text = row.Text;
                Status.Text = problem.Message;
                return;
            }
            MarkDirty();
            ShowTextInfo();
            Status.Text = $"{row.Key}: set in {GameText.Name(culture)} for the text your mod adds.";
            return;
        }
        var original = TextEditing.Set(project, texts[culture], culture, row.Namespace, row.Key, text);
        row.Changed = text != original;
        MarkDirty();
        // Re-filtering here would swap the rows out mid-edit and eat the typed text, so only the counts update.
        ShowTextInfo();
        Status.Text = row.Changed ? $"{row.Key}: changed." : $"{row.Key}: back to the game's own text.";
    }

    async void ExportTranslation(object sender, RoutedEventArgs e)
    {
        if (culture is null)
            return;
        var dialog = new SaveFileDialog { Filter = "CSV|*.csv", FileName = $"{culture}.csv" };
        if (dialog.ShowDialog(this) != true)
            return;
        var (exporting, english, language, code) = (project, texts[GameText.English], texts[culture], culture);
        if (await Run("Exporting...", () => { TextEditing.ExportCsv(exporting, english, language, code, dialog.FileName); return true; }))
            Status.Text = $"Saved {GameText.Name(code)} next to its English to {dialog.FileName}. Translate the Text column, then import it.";
    }

    async void ImportTranslation(object sender, RoutedEventArgs e)
    {
        if (culture is null)
            return;
        var dialog = new OpenFileDialog { Filter = "CSV|*.csv" };
        if (dialog.ShowDialog(this) != true)
            return;
        var (importing, english, language, code) = (project, texts[GameText.English], texts[culture], culture);
        if (await Run("Importing...", () => TextEditing.ImportCsv(importing, english, language, code, dialog.FileName)) is not { } result)
            return;
        MarkDirty();
        ShowText();
        var report = $"Imported {result.Changed} changed lines into {GameText.Name(code)} ({result.Unchanged} already matched).";
        if (result.Missing.Count > 0)
            report += $"{Environment.NewLine}{Environment.NewLine}Not in the game, so skipped ({result.Missing.Count}):{Environment.NewLine}" +
                      string.Join(Environment.NewLine, result.Missing.Take(20)) + (result.Missing.Count > 20 ? Environment.NewLine + "..." : "");
        if (result.EnglishChanged.Count > 0)
            report += $"{Environment.NewLine}{Environment.NewLine}The English changed since this file was exported, so check these ({result.EnglishChanged.Count}):{Environment.NewLine}" +
                      string.Join(Environment.NewLine, result.EnglishChanged.Take(20)) + (result.EnglishChanged.Count > 20 ? Environment.NewLine + "..." : "");
        Status.Text = report.Split(Environment.NewLine)[0];
        MessageBox.Show(this, report, "Cardinal", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    async void ImportTable(object sender, RoutedEventArgs e)
    {
        if (game is null || source is null)
            return;
        var dialog = new OpenFileDialog { Filter = "CSV|*.csv", FileName = source.Name + ".csv" };
        if (dialog.ShowDialog(this) != true)
            return;
        var (current, importing, kind) = (game, project, source);
        if (await Run("Importing...", () => TableEditing.ImportCsv(current, settings, importing, kind, dialog.FileName)) is not { } result)
            return;
        MarkDirty();
        ShowTable();
        var report = $"Imported {result.Changed} changed values into {kind.Name}.";
        if (result.Missing.Count > 0)
            report += $"{Environment.NewLine}{Environment.NewLine}Not in the game, so skipped ({result.Missing.Count}):{Environment.NewLine}" +
                      string.Join(Environment.NewLine, result.Missing.Take(20)) + (result.Missing.Count > 20 ? Environment.NewLine + "..." : "");
        if (result.Problems.Count > 0)
            report += $"{Environment.NewLine}{Environment.NewLine}These values can't be set, so they were left out ({result.Problems.Count}):{Environment.NewLine}" +
                      string.Join(Environment.NewLine, result.Problems.Take(20)) + (result.Problems.Count > 20 ? Environment.NewLine + "..." : "");
        Status.Text = report.Split(Environment.NewLine)[0];
        MessageBox.Show(this, report, "Cardinal", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    string? ChooseFolder(string title)
    {
        var dialog = new OpenFolderDialog { Title = title };
        return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
    }

    async void ExportTable(object sender, RoutedEventArgs e)
    {
        if (table is null || source is null || ChooseFolder("Export the table to") is not { } folder)
            return;
        var (current, name) = (table, source.Name);
        if (await Run("Exporting...", () => { Export.Table(current, folder, name); return true; }))
            Status.Text = $"Saved {name}.json and {name}.csv to {folder}. Exports show the unmodded game.";
    }

    async void ExportAllTables(object sender, RoutedEventArgs e)
    {
        if (game is null || TableList.ItemsSource is not ListCollectionView view || ChooseFolder("Export every table to") is not { } folder)
            return;
        var sources = view.SourceCollection.Cast<TableSource>().ToList();
        if (await Run("Exporting every table...", () => Export.Tables(game, sources, folder)) is { } results)
        {
            var failed = results.Count(r => r.Error is not null);
            Status.Text = $"Exported {results.Count - failed} tables to {folder}" + (failed > 0 ? $", {failed} failed (see tables.json)" : "");
        }
    }

    void ShowProject()
    {
        showingProject = true;
        ModNameBox.Text = project.Name;
        ModVersionBox.Text = project.Version;
        ModAuthorBox.Text = project.Author;
        ModDescriptionBox.Text = project.Description;
        ModPriorityBox.Text = project.Priority.ToString();
        CheckResults.Visibility = Visibility.Collapsed;
        showingProject = false;
        ShowEdits();
    }

    void ShowEdits()
    {
        EditList.ItemsSource = project.AddedRows.Select(r => new ChangeRow("New row", r.Label, $"copy of {r.From}",
                string.Join(", ", r.Fields.Select(f => $"{f.Key} {f.Value}")), r))
            .Concat(project.AddedText.Select(t => new ChangeRow("New text", t.Label, null,
                t.English + (t.Text.Count > 1 ? $" (+{t.Text.Count - 1} languages)" : ""), t)))
            .Concat(project.Edits.Select(e => new ChangeRow("Value", e.Label, e.Original, e.Value, e)))
            .Concat(project.ValueRules.Select(r => new ChangeRow("Rule", r.Label, null, r.Change, r)))
            .Concat(project.TextEdits.Select(e => new ChangeRow("Text", e.Label, e.Original, e.Value, e)))
            .Concat(project.AddedListEntries.Select(e => new ChangeRow("New entry", $"{e.Table} / {e.Row} / {e.List}", $"copy of [{e.From}]",
                string.Join(", ", e.Fields.Select(f => $"{f.Key} {f.Value}")), e)))
            .Concat(project.AddedListItems.Select(i => new ChangeRow("New item", $"{i.Asset} / {i.Field}", null, i.Value, i)))
            .Concat(project.FieldEdits.Select(f => new ChangeRow("Field", f.Label, null, f.Value, f)))
            .Concat(project.AddedAssets.Select(a => new ChangeRow("New asset", a.Label, $"copy of {a.From}",
                string.Join(", ", a.Fields.Select(f => $"{f.Key} {f.Value}").Concat(a.Voice is { } v ? [$"lips follow {v[(v.LastIndexOf('/') + 1)..]}"] : [])), a)))
            .Concat(project.NodeChanges.Select(c => new ChangeRow("Step", c.Label, null, Describe(c.Kind, c.Fields), c)))
            .Concat(project.AddedNodes.Select(n => new ChangeRow("New step", n.Label, null, Describe(n.Kind, n.Fields), n)))
            .Concat(project.NodeRules.Select(r => new ChangeRow("Step rule", r.Label, null, Describe(r.Kind, r.Fields), r)))
            .ToList();
        var file = projectPath is null ? "not saved yet" : projectPath;
        // Changed text goes in a .pak of its own; values, new rows and new text keys need the .utoc and .ucas container too.
        var builds = project.HasContainer ? ".utoc, .ucas and .pak" : ".pak";
        ModInfo.Text = $"{project.Changes} changes  |  builds as {project.FileName()}{builds}  |  project: {file}";
        Title = $"Cardinal - {project.Name}{(dirty ? " *" : "")}";
    }

    static string Describe(string? kind, Dictionary<string, string> fields) =>
        string.Join(", ", fields.Select(f => $"{f.Key} {f.Value}").Prepend(kind is null ? null : $"becomes {kind}").OfType<string>());

    void MarkDirty()
    {
        dirty = true;
        ShowEdits();
        ShowScriptList();
    }

    // The game's scripts and the project's own copies of them, such as a new NPC's conversations, so lines can be added
    // to those too. Built again only when the copies change, which keeps the list where it was.
    void ShowScriptList()
    {
        var copies = Script.Copies(gameScripts, project);
        if (shownCopies is not null && copies.Select(c => c.Copy).SequenceEqual(shownCopies.Select(c => c.Copy)))
            return;
        shownCopies = copies;
        var scripts = new ListCollectionView(copies.Concat(gameScripts).ToList());
        scripts.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ScriptSource.Folder)));
        ScriptList.ItemsSource = scripts;
        // The script on show stays on show; its entry is the same record in the new list.
        if (script?.Source is { } shown && scripts.Contains(shown))
            ScriptList.SelectedItem = shown;
        FilterScripts();
    }

    void ModDetailsChanged(object sender, TextChangedEventArgs e)
    {
        if (showingProject)
            return;
        project.Name = ModNameBox.Text.Trim();
        project.Version = ModVersionBox.Text.Trim();
        project.Author = ModAuthorBox.Text.Trim();
        project.Description = ModDescriptionBox.Text.Trim();
        if (int.TryParse(ModPriorityBox.Text.Trim(), out var priority) && priority is >= 1 and <= ModProject.MaxPriority)
        {
            project.Priority = priority;
            Status.Text = $"Builds as {project.FileName()}.";
        }
        else
            Status.Text = $"Priority must be a whole number from 1 to {ModProject.MaxPriority}. It stays at {project.Priority} until then.";
        MarkDirty();
    }

    async void CleanProject(object sender, RoutedEventArgs e)
    {
        if (game is null)
            return;
        var (current, cleaning) = (game, project);
        if (await Run("Looking for changes that match the game...", () => (int?)ModClean.Clean(current, cleaning)) is not { } count)
            return;
        if (count > 0)
            MarkDirty();
        ShowTable();
        ShowText();
        Status.Text = count == 0 ? "Nothing to clean: every change differs from the game." : $"Removed {count} changes that only repeated the game's own values.";
    }

    async void CheckProject(object sender, RoutedEventArgs e)
    {
        if (game is null)
            return;
        if (project.Changes == 0)
        {
            Status.Text = "The project has no changes to check.";
            return;
        }
        var (current, checking) = (game, project);
        if (await Run("Checking every change against the game...", () => ModBuilder.Check(current, settings, checking)) is not { } problems)
            return;
        CheckResults.Visibility = Visibility.Visible;
        CheckResults.Text = problems.Count == 0
            ? $"All {checking.Changes} changes still fit the game."
            : string.Join(Environment.NewLine, problems.Select(p => (p.Blocks ? "Can't be made any more: " : "Original value changed: ") + p));
        Status.Text = problems.Count == 0 ? "Every change still fits the game." : $"The check found {problems.Count} things to look at.";
    }

    void CopyDiagnostics(object sender, RoutedEventArgs e)
    {
        Clipboard.SetText(Diagnostics.Report(settings));
        Status.Text = "Diagnostic info copied. It has no key and no paths on your PC, so it's safe to paste into a bug report.";
    }

    void ShowMergeList()
    {
        var entries = new List<MergeEntry>();
        var projects = new List<ModProject>();
        for (var i = 0; i < settings.MergeProjects.Count; i++)
        {
            var path = settings.MergeProjects[i];
            try
            {
                var loaded = ModProject.Load(path);
                projects.Add(loaded);
                entries.Add(new MergeEntry(i + 1, loaded.Name, loaded.Version, loaded.Changes, path));
            }
            catch (Exception ex) when (ex is ArgumentException or IOException)
            {
                entries.Add(new MergeEntry(i + 1, "(can't be read)", "", 0, path));
            }
        }
        MergeList.ItemsSource = entries;
        if (projects.Count < 2)
        {
            ClashList.ItemsSource = null;
            MergeInfo.Text = "Add at least two mod projects to merge.";
            return;
        }
        var (merged, clashes) = ModMerge.Merge(projects);
        ClashList.ItemsSource = clashes.Select(c => new ClashRow(c.Change,
            string.Join(", ", c.Values.Select(v => $"{v.Mod}: {v.Value}")), c.Winner)).ToList();
        MergeInfo.Text = $"{projects.Count} projects, {merged.Changes} changes, {clashes.Count} values decided by order. " +
                         $"Builds as {merged.FileName()}." +
                         (projects.Count < entries.Count ? " Projects that can't be read are left out." : "");
    }

    void AddMergeProjects(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Cardinal mod project|*.json", Multiselect = true };
        if (dialog.ShowDialog(this) != true)
            return;
        settings.MergeProjects.AddRange(dialog.FileNames.Where(f => !settings.MergeProjects.Contains(f, StringComparer.OrdinalIgnoreCase)));
        settings.Save();
        ShowMergeList();
    }

    async void ImportMod(object sender, RoutedEventArgs e)
    {
        if (ChooseFolder("The mod's folder, with its .pak, .utoc and .ucas files") is not { } folder)
            return;
        if (!Game.Containers(folder).Any())
        {
            Status.Text = $"{folder} has no .pak or .utoc files.";
            return;
        }
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
        if (await Run("Importing the mod, which takes about half a minute...", () => ModImport.Import(settings, folder, name)) is not { } result)
            return;
        Status.Text = $"Found {result.Project.Changes} changes in {name}.";
        var window = new ImportModWindow(result, name) { Owner = this };
        if (window.ShowDialog() != true || window.SavedTo is not { } saved)
            return;
        if (!settings.MergeProjects.Contains(saved, StringComparer.OrdinalIgnoreCase))
            settings.MergeProjects.Add(saved);
        settings.Save();
        ShowMergeList();
        Status.Text = $"Saved {Path.GetFileName(saved)} and added it to the merge list.";
    }

    void RemoveMergeProject(object sender, RoutedEventArgs e) => ChangeMergeList(i => settings.MergeProjects.RemoveAt(i), -1);

    void MoveMergeUp(object sender, RoutedEventArgs e) => ChangeMergeList(i => Swap(i, i - 1), -1);

    void MoveMergeDown(object sender, RoutedEventArgs e) => ChangeMergeList(i => Swap(i, i + 1), 1);

    void Swap(int a, int b)
    {
        if (b < 0 || b >= settings.MergeProjects.Count)
            return;
        (settings.MergeProjects[a], settings.MergeProjects[b]) = (settings.MergeProjects[b], settings.MergeProjects[a]);
    }

    void ChangeMergeList(Action<int> change, int move)
    {
        var index = MergeList.SelectedIndex;
        if (index < 0)
        {
            Status.Text = "Select a project in the list first.";
            return;
        }
        change(index);
        settings.Save();
        ShowMergeList();
        MergeList.SelectedIndex = Math.Clamp(index + move, 0, settings.MergeProjects.Count - 1);
    }

    // Every listed project, or a message about the first one that can't be read.
    (ModProject Merged, List<ModProject> Projects)? PrepareMerge()
    {
        try
        {
            var projects = settings.MergeProjects.Select(ModProject.Load).ToList();
            return (ModMerge.Merge(projects).Merged, projects);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException)
        {
            MessageBox.Show(this, ex.Message, "Cardinal", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
    }

    async void BuildMergedToFolder(object sender, RoutedEventArgs e)
    {
        if (game is null || PrepareMerge() is not { } merge || ChooseFolder("Build the merged patch into") is not { } folder)
            return;
        var current = game;
        if (await Run("Building the merged patch...", () => ModBuilder.Build(current, settings, merge.Merged, folder)) is { } files)
            Status.Text = $"Built {string.Join(", ", files.Select(Path.GetFileName))} in {folder}";
    }

    async void InstallMerged(object sender, RoutedEventArgs e)
    {
        if (game is null || PrepareMerge() is not { } merge)
            return;
        if (!ReplaceOk(merge.Merged))
            return;
        var current = game;
        if (await Run("Building and installing the merged patch...", () => ModBuilder.Install(current, settings, merge.Merged, true)) is not { } files)
            return;
        Status.Text = $"Installed {string.Join(", ", files.Select(Path.GetFileName))}. Start the game to try it.";

        var singles = merge.Projects.SelectMany(p => ModBuilder.Installed(settings, p)).ToList();
        if (singles.Count > 0 && MessageBox.Show(this,
                "The merged patch has every change from these mods, so their own builds in ~mods aren't needed any more:" +
                Environment.NewLine + string.Join(Environment.NewLine, singles.Select(Path.GetFileName)) +
                Environment.NewLine + Environment.NewLine + "Remove them?",
                "Cardinal", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            singles.ForEach(File.Delete);
            Status.Text += $" Removed {singles.Count} files the merged patch replaces.";
        }
        if (merge.Merged.NeedsPatch)
            await Patch(Status.Text);
        await InstalledChanged();
    }

    async void PatchRegistry(object sender, RoutedEventArgs e)
    {
        await Patch(null);
        await InstalledChanged();
    }

    // Rebuilds the registry patch from what's installed now. before is the status it follows, such as an install's.
    async Task Patch(string? before)
    {
        // Mod items first: their patch brings assets of its own for the registry to list.
        if (await Run("Patching...", () => Tuple.Create(HangerPatch.Build(settings), RegistryPatch.Build(settings), ModConflicts.Scan(settings).Clashes())) is not { } patched)
            return;
        var (items, result, clashes) = patched;
        var done = (items.Numbers.Count > 0 ? $"Placed {items.Numbers.Count} mod items. " : "") + (result.Pak is null
            ? "No installed mod adds new assets, so no registry patch is needed."
            : $"Registry patch updated with {result.Added.Count} new assets.");
        Status.Text = before is null ? done : $"{before} {done}";
        if (items.NoErrand)
            MessageBox.Show(this, "Some installed mods sell goods only on some days, which needs Cardinal's Errand in ue4ss\\Mods. It isn't installed, so those goods won't show.", "Cardinal", MessageBoxButton.OK, MessageBoxImage.Warning);
        if (result.Problems.Count > 0)
            MessageBox.Show(this, "These new assets couldn't be added, so the game won't find them:" + Environment.NewLine +
                string.Join(Environment.NewLine, result.Problems), "Cardinal", MessageBoxButton.OK, MessageBoxImage.Warning);
        if (clashes.Count > 0)
            MessageBox.Show(this, "These installed mods replace the same game files, so only one copy of each shows in game, and lines or NPCs "
                + "from the other can go missing. Merge them on the Merge tab to keep both:" + Environment.NewLine +
                string.Join(Environment.NewLine, clashes.Select(c => $"{c.Mods} ({c.Files} {(c.Files == 1 ? "file" : "files")})")),
                "Cardinal", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    bool ReplaceOk(ModProject building) =>
        ModBuilder.Installed(settings, building) is not { Count: > 0 } earlier
        || MessageBox.Show(this, $"Already installed in {ModBuilder.ModsFolder(settings)}: {ModBuilder.Builds(earlier)}. Replace with this build?",
            "Cardinal", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    // Rescans only when the Installed mods tab or the map is already showing a scan; otherwise the next look scans afresh.
    async Task InstalledChanged()
    {
        if (installed is null)
            return;
        installed = null;
        if (InstalledList.ItemsSource is not null || ModCellsBox.IsChecked == true)
            await ScanMods();
    }

    async void ScanInstalled(object sender, RoutedEventArgs e) => await ScanMods();

    async Task<ModConflicts?> ScanMods()
    {
        if (await Run("Scanning installed mods...", () => ModConflicts.Scan(settings)) is not { } scanned)
            return null;
        installed = scanned;
        InstalledList.ItemsSource = scanned.Mods.Select(m =>
        {
            var involved = scanned.Conflicts.Where(c => c.Holders.Contains(m)).ToList();
            return new InstalledRow(m.Name, m.Assets.Count, involved.Count, involved.Count(c => c.Holders[0].Order > m.Order),
                m.Stamp is null ? "" : scanned.Stale(m) ? $"{m.Stamp.Game}: rebuild it" : m.Stamp.Game);
        }).ToList();
        ConflictList.ItemsSource = scanned.Conflicts.Select(c => new ConflictRow(c.Asset, c.Outcome())).ToList();
        var stale = scanned.Mods.Count(scanned.Stale);
        InstalledInfo.Text = $"{scanned.Mods.Count} mods installed, {scanned.Conflicts.Count} game files with a conflict." + (stale == 0 ? ""
            : $" {stale} Cardinal {(stale == 1 ? "mod was" : "mods were")} built for another version of the game, and hide what it changed in their tables until rebuilt.");
        Status.Text = InstalledInfo.Text;
        ShowModCells();
        return scanned;
    }

    async void ModCellsToggled(object sender, RoutedEventArgs e)
    {
        if (ModCellsBox.IsChecked != true)
        {
            Map.SetModCells(null);
            ModLegend.Children.Clear();
            return;
        }
        if (installed is null && await ScanMods() is null)
            ModCellsBox.IsChecked = false;
        else
            ShowModCells();
    }

    // Colours each cell a mod replaces by the mod the game would load there; red where it's a coin toss.
    void ShowModCells()
    {
        if (floor is null || installed is null || ModCellsBox.IsChecked != true)
            return;
        var brushes = installed.Mods.Select((m, i) => (m, (Brush)new SolidColorBrush(Palette[i % Palette.Length])))
            .ToDictionary(p => p.m, p => p.Item2);
        var cells = new Dictionary<string, ModCell>(StringComparer.OrdinalIgnoreCase);
        var counts = new Dictionary<Brush, int>();
        string? mainMap = null;
        foreach (var asset in installed.Mods.SelectMany(m => m.Assets))
        {
            var owners = installed.Owners(asset)!;
            if (asset.Equals(floor.MapAsset, StringComparison.OrdinalIgnoreCase))
                mainMap = owners.Outcome();
            if (floor.CellOf(asset) is not { } cell || cells.ContainsKey(cell))
                continue;
            var brush = owners.Winner switch
            {
                null => TieBrush,
                { Installed: true } winner => brushes[winner],
                _ => OutrankedBrush,
            };
            cells[cell] = new ModCell(owners.Outcome(), brush);
            counts[brush] = counts.GetValueOrDefault(brush) + 1;
        }
        Map.SetModCells(cells);

        ModLegend.Children.Clear();
        foreach (var (mod, brush) in brushes.Where(b => counts.ContainsKey(b.Value)))
            AddLegend(brush, $"{mod.Name}  ({counts[brush]})");
        if (counts.ContainsKey(TieBrush))
            AddLegend(TieBrush, $"Same priority, left to chance  ({counts[TieBrush]})");
        if (counts.ContainsKey(OutrankedBrush))
            AddLegend(OutrankedBrush, $"Outranked by the game, never used  ({counts[OutrankedBrush]})");
        if (cells.Count == 0)
            ModLegend.Children.Add(new TextBlock { Text = "No installed mod replaces cells on this floor.", Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap });
        if (mainMap is not null)
            ModLegend.Children.Add(new TextBlock { Text = $"This floor's main map is replaced: {mainMap}", TextWrapping = TextWrapping.Wrap });
    }

    void AddLegend(Brush brush, string label)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 1) };
        line.Children.Add(new Border { Width = 12, Height = 12, Margin = new Thickness(0, 0, 6, 0), Background = brush });
        line.Children.Add(new TextBlock { Text = label });
        ModLegend.Children.Add(line);
    }

    bool DiscardOk() =>
        !dirty || MessageBox.Show(this, "The mod project has unsaved changes. Discard them?", "Cardinal",
            MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    void ConfirmClose(object? sender, CancelEventArgs e) => e.Cancel = !DiscardOk();

    void Replace(ModProject next, string? path)
    {
        project = next;
        projectPath = path;
        dirty = false;
        ShowScriptList();
        ShowProject();
        ShowTable();
        ShowText();
    }

    void NewProject(object sender, RoutedEventArgs e)
    {
        if (DiscardOk())
            Replace(new ModProject(), null);
    }

    void OpenProject(object sender, RoutedEventArgs e)
    {
        if (!DiscardOk())
            return;
        var dialog = new OpenFileDialog { Filter = "Cardinal mod project|*.json" };
        if (dialog.ShowDialog(this) != true)
            return;
        try
        {
            Replace(ModProject.Load(dialog.FileName), dialog.FileName);
            Status.Text = $"Opened {dialog.FileName}";
        }
        catch (Exception ex) when (ex is ArgumentException or IOException)
        {
            MessageBox.Show(this, ex.Message, "Cardinal", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    void SaveProject(object sender, RoutedEventArgs e)
    {
        if (projectPath is null)
            SaveProjectAs(sender, e);
        else
            Save(projectPath);
    }

    void SaveProjectAs(object sender, RoutedEventArgs e)
    {
        var name = string.Concat(project.Name.Split(Path.GetInvalidFileNameChars()));
        var dialog = new SaveFileDialog { Filter = "Cardinal mod project|*.json", FileName = (name.Length > 0 ? name : "MyMod") + ".json" };
        if (dialog.ShowDialog(this) == true)
            Save(dialog.FileName);
    }

    void Save(string path)
    {
        try
        {
            project.Save(path);
            projectPath = path;
            dirty = false;
            ShowEdits();
            Status.Text = $"Saved {path}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, "Cardinal", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    void RevertSelected(object sender, RoutedEventArgs e)
    {
        var selected = EditList.SelectedItems.Cast<ChangeRow>().Select(r => r.Edit).ToList();
        if (selected.Count == 0)
        {
            Status.Text = "Select the changes to revert first.";
            return;
        }
        foreach (var change in selected)
            switch (change)
            {
                case ModEdit edit:
                    project.Remove(edit.Table, edit.Row, edit.Field);
                    ShowEdit(edit, false);
                    break;
                case TextEdit edit:
                    project.RemoveText(edit.Culture, edit.Namespace, edit.Key);
                    break;
                case RowAddition row:
                    project.RemoveRow(row.Table, row.Key);
                    break;
                case AddedText text:
                    project.RemoveAddedText(text.Namespace, text.Key);
                    break;
                case ValueRule rule:
                    project.RemoveValueRule(rule.Label);
                    break;
                case ListEntry entry:
                    project.RemoveListEntry(entry.Label);
                    break;
                case ListItem item:
                    project.RemoveListItem(item.Asset, item.Field, item.Value);
                    break;
                case FieldEdit field:
                    project.RemoveFieldEdit(field.Asset, field.Field);
                    break;
                case AssetCopy copy:
                    project.RemoveAsset(copy.Package);
                    break;
                case NodeChange step:
                    project.RemoveNode(step.Asset, step.Node);
                    break;
                case AddedNode added:
                    project.RemoveAddedNode(added.Asset, added.Node);
                    break;
                case NodeRule rule:
                    project.RemoveRule(rule.Label);
                    break;
            }
        MarkDirty();
        ShowTable();
        ShowText();
        Status.Text = $"Reverted {selected.Count} changes.";
    }

    const string Default = "(default)";

    void AssetSearchChanged(object sender, TextChangedEventArgs e)
    {
        if (game is null)
            return;
        assetPaths ??= game.Provider.Files.Keys.Where(f => f.StartsWith(Game.ContentRoot) && f.EndsWith(".uasset"))
            .Select(f => "/Game/" + f[Game.ContentRoot.Length..^".uasset".Length]).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList();
        var words = AssetSearchBox.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            AssetList.ItemsSource = null;
            return;
        }
        // A couple of hundred thousand files, so the list stops at a screenful's worth and asks for another word.
        var found = assetPaths.Where(p => words.All(w => p.Contains(w, StringComparison.OrdinalIgnoreCase))).Take(501).ToList();
        AssetList.ItemsSource = found.Take(500).ToList();
        AssetCount.Text = found.Count > 500 ? "The first 500. Add a word to narrow it down." : $"{found.Count} found.";
    }

    async void AssetSelected(object sender, SelectionChangedEventArgs e)
    {
        if (game is null || AssetList.SelectedItem is not string package)
            return;
        var (current, file) = (game, game.Spelling(AssetCopier.File(package)));
        if (!assets.TryGetValue(file, out var asset))
        {
            if (await Run($"Reading {package}...", () => EditableAsset.Load(settings, Mappings(), file)) is not { } loaded)
                return;
            asset = assets[file] = loaded;
        }
        shownAsset = package;
        if (asset.Problem is not null)
        {
            AssetGrid.ItemsSource = null;
            AssetInfo.Text = asset.Problem;
            return;
        }
        // Values the asset leaves at the game's default come last, so it's clear which ones it really holds.
        var values = asset.Values().Select(v => new AssetRow(v.Path, v.Value, project.FindFieldEdit(package, v.Path)?.Value ?? v.Value))
            .Concat(asset.Unset().Select(f => new AssetRow(f, Default, project.FindFieldEdit(package, f)?.Value ?? ""))).ToList();
        AssetGrid.ItemsSource = values;
        AssetInfo.Text = $"{package}  |  {values.Count} values. Double-click Your mod to change one. The ones marked {Default} aren't stored " +
                         "in the asset, so the game uses its default; leave Your mod empty to keep it.";
        // A table's rows aren't values of the asset, so they'd look missing here. They live on the Tables tab.
        if (sources.FirstOrDefault(s => s.Source == package && s.Target is { Map: null }) is { } table)
        {
            var link = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run(table.Id));
            link.Click += (_, _) => OpenTable(table);
            AssetInfo.Inlines.Add(" Its rows are on the Tables tab, as ");
            AssetInfo.Inlines.Add(link);
            AssetInfo.Inlines.Add(".");
        }
    }

    void AssetValueEdited(object sender, DataGridCellEditEndingEventArgs e)
    {
        if (e.EditAction != DataGridEditAction.Commit || shownAsset is null || e.Row.Item is not AssetRow row || e.EditingElement is not TextBox box)
            return;
        var text = box.Text.Trim();
        if (text == row.Game || row.Game == Default && text.Length == 0)
        {
            project.RemoveFieldEdit(shownAsset, row.Path);
            MarkDirty();
            Status.Text = $"{row.Path} is back to the game's value.";
            return;
        }
        var edit = new FieldEdit(shownAsset, row.Path, text);
        // Checking a value the asset doesn't hold gives it one, so that check runs on a copy of its own.
        var file = game!.Spelling(AssetCopier.File(shownAsset));
        if ((row.Game == Default ? EditableAsset.Load(settings, Mappings(), file) : assets[file]).Check(edit) is { } problem)
        {
            e.Cancel = true;
            // The problem names the value's own field, often just Value, so the path says which one.
            Status.Text = $"{row.Path}: {problem}";
            return;
        }
        project.SetFieldEdit(edit);
        MarkDirty();
        Status.Text = $"Set {row.Path} to {text}. It's on the Mod tab with your other changes.";
    }

    async void EditLook(object sender, RoutedEventArgs e)
    {
        if (game is null)
            return;
        var id = EditList.SelectedItems.Cast<ChangeRow>().Select(r => r.Edit).OfType<AssetCopy>()
            .Select(c => System.Text.RegularExpressions.Regex.Match(c.Name, @"^NPC(?:Data|Parts)_(\d+)$")).FirstOrDefault(m => m.Success)?.Groups[1].Value;
        if (id is null)
        {
            Status.Text = "Select one of your NPC's assets first, such as NPCData_90000. new npc on the command line adds an NPC.";
            return;
        }
        var (current, editing, npc) = (game, project, int.Parse(id));
        if (await Run("Reading the NPC's look...", () =>
            {
                var fields = NpcLook.Fields(settings);
                return new { Fields = fields, Look = NpcLook.Read(current, settings, editing, npc), Choices = fields.ToDictionary(f => f, f => NpcLook.Choices(current, settings, f)) };
            }) is not { } read)
            return;
        var dialog = new NpcLookWindow(npc, read.Fields, read.Look, f => read.Choices[f]) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Changes.Count == 0)
            return;
        var changes = dialog.Changes;
        if (await Run("Changing the look...", () => { NpcLook.Set(current, settings, editing, npc, changes); return true; }) != true)
            return;
        MarkDirty();
        Status.Text = $"Changed {changes.Count} {(changes.Count == 1 ? "thing" : "things")} about NPC {npc}'s look. Build and install to see it in game.";
    }

    async void EditSchedule(object sender, RoutedEventArgs e)
    {
        if (game is null)
            return;
        var copy = EditList.SelectedItems.Cast<ChangeRow>().Select(r => r.Edit).OfType<AssetCopy>()
            .FirstOrDefault(c => System.Text.RegularExpressions.Regex.IsMatch(c.Name, @"^NPC(?:Data|Parts|Action)_\d+"));
        var id = copy is null ? null : System.Text.RegularExpressions.Regex.Match(copy.Name, @"_(\d+)").Groups[1].Value;
        if (id is null || project.AddedAssets.FirstOrDefault(a => a.Name == $"NPCData_{id}") is not { } data)
        {
            Status.Text = "Select one of your NPC's assets first, such as NPCData_90000. new npc on the command line adds an NPC.";
            return;
        }
        var (current, editing, npc) = (game, project, int.Parse(id));
        // The town check needs the NPC it was copied from, which its data names.
        var from = System.Text.RegularExpressions.Regex.Match(data.From, @"NPCData_(\d+)$").Groups[1].Value;
        if (await Run("Reading the schedule...", () => new { Stops = NpcSchedules.Read(editing, npc), Steps = NpcSchedules.Steps(current) }) is not { } read)
            return;
        var dialog = new NpcScheduleWindow(npc, read.Stops, read.Steps, () => NpcTemplate.LastSpot(settings.PaksFolder), spot => NpcTemplate.Fits(current, spot, from)) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Changed is not { } stops)
            return;
        if (await Run("Changing the schedule...", () => { NpcSchedules.Set(current, settings, editing, npc, stops); return true; }) != true)
            return;
        MarkDirty();
        Status.Text = $"NPC {npc} now has {stops.Count} {(stops.Count == 1 ? "stop" : "stops")}. Build and install to see it in game.";
    }

    async void EditQuest(object sender, RoutedEventArgs e)
    {
        if (game is null)
            return;
        var quest = EditList.SelectedItems.Cast<ChangeRow>().Select(r => r.Edit).OfType<AssetCopy>()
            .Select(c => QuestTemplate.Number(c.Name)).FirstOrDefault(n => n is not null);
        if (quest is not { } id || QuestTemplate.Made(project, id) is null)
        {
            Status.Text = "Select one of your quest's assets first, such as QST_Free_20900. New quest from this row on the Quests table adds one.";
            return;
        }
        var (current, editing) = (game, project);
        if (await Run("Reading the quest...", () => new
            {
                Page = QuestPages.Read(settings, editing, id),
                Items = ItemTemplate.Choices(current, editing),
                Lots = QuestPages.Lots(current),
            }) is not { } read)
            return;
        var name = QuestTemplate.Made(project).FirstOrDefault(q => q.Id == id).Name;
        var dialog = new QuestPageWindow(read.Page, name, read.Items, read.Lots) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Changed is not { } changed)
            return;
        if (await Run("Changing the quest...", () => { QuestPages.Set(current, settings, editing, changed); return true; }) != true)
            return;
        MarkDirty();
        Status.Text = $"Changed quest {id}. Build and install to play it.";
    }

    async void EditShops(object sender, RoutedEventArgs e)
    {
        if (game is null)
            return;
        var (current, editing) = (game, project);
        if (await Run("Reading the shops...", () => new { Shops = Shops.Read(current, editing), Items = ItemTemplate.Choices(current, editing) }) is not { } read)
            return;
        var dialog = new ShopsWindow(read.Shops, read.Items) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Changes is not { Count: > 0 } changes)
            return;
        if (await Run("Changing the shops...", () =>
            {
                foreach (var (shop, item, sell, on) in changes)
                    if (sell)
                        Shops.Sell(current, settings, editing, shop, item, on);
                    else
                        Shops.Unsell(editing, shop, item);
                return true;
            }) != true)
            return;
        MarkDirty();
        Status.Text = $"Made {changes.Count} {(changes.Count == 1 ? "change" : "changes")} to the shops. They're on the Mod tab with your other changes.";
    }

    async void BuildToFolder(object sender, RoutedEventArgs e)
    {
        if (game is null || ChooseFolder("Build the mod into") is not { } folder)
            return;
        var (current, building) = (game, project);
        if (await Run("Building the mod...", () => ModBuilder.Build(current, settings, building, folder)) is { } files)
            Status.Text = $"Built {string.Join(", ", files.Select(Path.GetFileName))} in {folder}";
    }

    async void BuildAndInstall(object sender, RoutedEventArgs e)
    {
        if (game is null || !ReplaceOk(project))
            return;
        var (current, building) = (game, project);
        if (await Run("Building and installing the mod...", () => ModBuilder.Install(current, settings, building, true)) is not { } files)
            return;
        Status.Text = $"Installed {string.Join(", ", files.Select(Path.GetFileName))}. Start the game to try it.";
        if (building.NeedsPatch)
            await Patch(Status.Text);
        await InstalledChanged();
    }

    async void FloorSelected(object sender, SelectionChangedEventArgs e)
    {
        if (game is null || FloorBox.SelectedItem is not string id)
            return;
        if (await Run($"Reading floor {id}...", () => FloorMap.Load(game, id)) is not { } map)
            return;

        floor = map;
        var colors = new Dictionary<string, Brush>();
        var worldLayers = map.Layers.Where(l => !l.Developer).ToList();
        for (var i = 0; i < worldLayers.Count; i++)
            colors[worldLayers[i].Name] = new SolidColorBrush(Palette[i % Palette.Length]);
        foreach (var layer in map.Layers.Where(l => l.Developer))
            colors[layer.Name] = DeveloperBrush;
        Map.Show(map, colors);

        LayerList.Children.Clear();
        AddLayerBox(MapView.NoLayer, "No layer (base world)", map.Cells.Count(c => c.Layers.Count == 0), null, true);
        foreach (var layer in map.Layers)
            AddLayerBox(layer.Name, layer.Developer ? $"{layer.Name} (developer)" : layer.Name, layer.CellCount, colors[layer.Name], !layer.Developer);

        GridBox.ItemsSource = MapView.Grids(map).ToList();
        GridBox.SelectedIndex = 0;
        Status.Text = $"{map.Id}: {map.Cells.Count} cells. Scroll to zoom, drag to pan, hover for details.";
        ShowModCells();
    }

    void GridSelected(object sender, SelectionChangedEventArgs e)
    {
        if (floor is null || GridBox.SelectedItem is not string grid)
            return;
        Map.SetGrid(grid);
        LevelBox.ItemsSource = MapView.Levels(floor, grid).ToList();
        LevelBox.SelectedIndex = 0;
        if (grid != MapView.MainGrid)
            Status.Text = $"{grid}: HLOD cells, the simplified scenery the game draws in the distance.";
    }

    void AddLayerBox(string layer, string label, int cells, Brush? color, bool shown)
    {
        var text = new StackPanel { Orientation = Orientation.Horizontal };
        text.Children.Add(new Border { Width = 12, Height = 12, Margin = new Thickness(0, 0, 6, 0), Background = color ?? Brushes.Gray });
        text.Children.Add(new TextBlock { Text = $"{label}  ({cells})" });
        var box = new CheckBox { Content = text, IsChecked = shown, Margin = new Thickness(0, 2, 0, 2), IsEnabled = cells > 0 };
        box.Checked += (_, _) => ShowLayer(layer, true);
        box.Unchecked += (_, _) => ShowLayer(layer, false);
        LayerList.Children.Add(box);
        Map.SetVisible(layer, shown && cells > 0);
    }

    async void ShowLayer(string layer, bool shown)
    {
        Map.SetVisible(layer, shown);
        if (!shown || game is null || floor is null || floor.Layers.FirstOrDefault(l => l.Name == layer) is not { Developer: true })
            return;
        var key = (floor.Id, layer);
        if (!markerCache.TryGetValue(key, out var list))
        {
            var map = floor;
            list = await Run($"Reading the {layer} layer...", () => map.LoadMarkers(game, layer));
            if (list is null)
                return;
            markerCache[key] = list;
            // Someone may have picked another floor while this one's markers were still loading.
            if (floor != map)
                return;
        }
        Map.SetMarkers(layer, list);
        Status.Text = $"{layer}: {list.Count} markers";
    }

    void LevelSelected(object sender, SelectionChangedEventArgs e)
    {
        if (LevelBox.SelectedItem is int level)
            Map.SetLevel(level);
    }

    async void ExportMap(object sender, RoutedEventArgs e)
    {
        if (game is null || floor is null || ChooseFolder($"Export floor {floor.Id} to") is not { } folder)
            return;
        var id = floor.Id;
        if (await Run($"Exporting floor {id}...", () => Export.Floor(game, id, folder)) is not null)
            Status.Text = $"Saved {id}.json, {id}-cells.csv and {id}-markers.csv to {folder}";
    }
}
