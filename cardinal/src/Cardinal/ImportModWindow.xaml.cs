using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Data;
using Cardinal.Mods;
using Microsoft.Win32;

namespace Cardinal;

/// <summary>
/// Shows what importing a mod found, grouped by table, so changes can be left out before it's saved as a project.
/// Below them come the notes: what can't be imported, the game files the mod replaces whole, and files of its own.
/// </summary>
public partial class ImportModWindow : Window
{
    public sealed class ImportGroup(string title, bool checkable) : INotifyPropertyChanged
    {
        public string Title { get; } = title;
        public bool Checkable { get; } = checkable;
        public List<ImportItem> Items { get; } = [];

        /// <summary>Null when some rows are ticked and some aren't, which the header shows as its in-between state.</summary>
        public bool? Include
        {
            get => Items.All(i => i.Include) ? true : Items.Any(i => i.Include) ? null : false;
            set
            {
                foreach (var item in Items)
                    item.Include = value ?? true;
            }
        }

        public void Add(ImportItem item)
        {
            Items.Add(item);
            item.PropertyChanged += (_, _) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Include)));
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    public sealed class ImportItem(ImportGroup group, string row, string what, string change, object? source) : INotifyPropertyChanged
    {
        public ImportGroup Group { get; } = group;
        public string Row { get; } = row;
        public string What { get; } = what;
        public string Change { get; } = change;

        /// <summary>The project change this stands for, or null for a note.</summary>
        public object? Source { get; } = source;

        public bool Checkable => Source is not null;

        bool include = true;

        public bool Include
        {
            get => include;
            set
            {
                if (include == value)
                    return;
                include = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Include)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    readonly ModImportResult result;
    readonly string mod;
    readonly List<ImportItem> items;

    /// <summary>Where the project was saved, once it has been.</summary>
    public string? SavedTo { get; private set; }

    public ImportModWindow(ModImportResult result, string mod)
    {
        InitializeComponent();
        this.result = result;
        this.mod = mod;
        items = Items(result);
        // Counted from the items rather than from clicks, so ticks from the keyboard or a screen reader count too.
        foreach (var item in items)
            item.PropertyChanged += (_, _) => ShowCounts();
        Intro.Text = $"{mod} has {result.Project.Changes} changes Cardinal can make. Untick any you don't want, then save them as a " +
                     "project, which can be merged with others and rebuilt after a game update. " +
                     (result.ComparedWith is { } version
                         ? $"It was made for {version}, so it's compared with that version: values it only kept from there give way to the game's own. "
                         : "") +
                     (result.Replaced.Count + result.Added.Count > 0
                         ? "The mod's own files can't become changes, so keep it installed: the project outranks its tables, so its changes are the ones that count."
                         : "Everything in it can become a change, so remove the mod once the project is installed.");
        var view = new ListCollectionView(items);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ImportItem.Group)));
        ChangeList.ItemsSource = view;
        ShowCounts();
    }

    static List<ImportItem> Items(ModImportResult result)
    {
        var project = result.Project;
        var groups = new Dictionary<string, ImportGroup>();
        var items = new List<ImportItem>();
        void Add(string title, string row, string what, string change, object? source)
        {
            if (!groups.TryGetValue(title, out var group))
                groups[title] = group = new(title, source is not null);
            var item = new ImportItem(group, row, what, change, source);
            group.Add(item);
            items.Add(item);
        }
        foreach (var edit in project.Edits)
            Add(edit.Table, edit.Row, edit.Field, $"{edit.Original ?? "(not set)"}  →  {edit.Value}", edit);
        foreach (var row in project.AddedRows)
            Add(row.Table, row.Key, "new row", $"a copy of {row.From}" + Fields(row.Fields), row);
        foreach (var entry in project.AddedListEntries)
            Add(entry.Table, entry.Row, $"new entry in {entry.List}", $"a copy of [{entry.From}]" + Fields(entry.Fields), entry);
        foreach (var edit in project.TextEdits)
            Add("Text", edit.Culture, edit.Key, $"{edit.Original ?? "(none)"}  →  {edit.Value}", edit);
        foreach (var added in project.AddedText)
            Add("Text", "new line", added.Key, added.English, added);
        // Tables in name order, then text, then the notes, which have nothing to tick.
        items = items.OrderBy(i => i.Group.Title == "Text").ThenBy(i => i.Group.Title, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var skipped in result.Skipped)
            Add("Can't be imported", "", skipped, "", null);
        foreach (var file in result.Replaced)
            Add("Game files it replaces whole, which other mods can't share", "", file, "", null);
        foreach (var folder in result.Added.GroupBy(f => Path.GetDirectoryName(f)!.Replace('\\', '/')))
            Add("Files of its own, which stay with the mod", "", folder.Key + "/", $"{folder.Count()} files", null);
        return items;
    }

    static string Fields(Dictionary<string, string> fields) =>
        fields.Count == 0 ? "" : ", " + string.Join(", ", fields.Select(f => f.Key.Length == 0 ? f.Value : $"{f.Key} {f.Value}"));

    void ShowCounts() =>
        Counts.Text = $"{items.Count(i => i.Checkable && i.Include)} of {items.Count(i => i.Checkable)} changes ticked. " +
                      $"Can't be imported: {result.Skipped.Count}.";

    void SaveClicked(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = "Cardinal mod project|*.json", FileName = mod + ".json" };
        if (dialog.ShowDialog(this) != true)
            return;
        var project = result.Project;
        foreach (var item in items.Where(i => i.Checkable && !i.Include))
        {
            switch (item.Source)
            {
                case ModEdit edit:
                    project.Remove(edit.Table, edit.Row, edit.Field);
                    break;
                case RowAddition row:
                    project.RemoveRow(row.Table, row.Key);
                    break;
                case ListEntry entry:
                    project.RemoveListEntry(entry.Label);
                    break;
                case TextEdit edit:
                    project.RemoveText(edit.Culture, edit.Namespace, edit.Key);
                    break;
                case AddedText added:
                    project.RemoveAddedText(added.Namespace, added.Key);
                    break;
            }
        }
        // Entries on a row that's left out would have nothing to go on.
        var dropped = items.Where(i => !i.Include).Select(i => i.Source).OfType<RowAddition>().Select(r => (r.Table, r.Key)).ToHashSet();
        project.AddedListEntries.RemoveAll(entry => dropped.Contains((entry.Table, entry.Row)));
        project.Name = Path.GetFileNameWithoutExtension(dialog.FileName);
        project.Save(dialog.FileName);
        SavedTo = dialog.FileName;
        DialogResult = true;
    }
}
