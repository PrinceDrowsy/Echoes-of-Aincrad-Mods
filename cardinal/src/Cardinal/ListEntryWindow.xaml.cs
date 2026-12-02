using System.Windows;
using System.Windows.Controls;
using Cardinal.Tables;
using Newtonsoft.Json.Linq;

namespace Cardinal;

/// <summary>
/// Picks a list inside a row's value and one of its entries, and takes new values for its fields. The caller turns them
/// into edits of that entry or a new entry and checks them, so every check happens in one place.
/// </summary>
public partial class ListEntryWindow : Window
{
    public sealed class EntryField(string field, string game)
    {
        public string Field { get; } = field;
        public string Game { get; } = game;
        public string Value { get; set; } = game;
    }

    readonly Dictionary<string, JArray> lists = [];

    /// <summary>The list's path in the row, as in RewardParams[1].RewardLotParams.</summary>
    public string List => (string)ListBox.SelectedItem;

    public int Index => EntryBox.SelectedIndex;

    public bool Adding { get; private set; }

    /// <summary>The fields given a new value, by their path inside the entry; "" for a list of plain values.</summary>
    public Dictionary<string, string> Changed => Fields.Where(f => f.Value.Trim() != f.Game).ToDictionary(f => f.Field, f => f.Value.Trim());

    public IReadOnlyList<EntryField> Fields { get; private set; } = [];

    public bool HasLists => lists.Count > 0;

    public ListEntryWindow(string table, string row, string column, JToken value)
    {
        InitializeComponent();
        Intro.Text = $"The lists in {column} of {table}, row {row}. Pick one and an entry, then give its fields new values.";
        Collect(value, column);
        ListBox.ItemsSource = lists.Keys.ToList();
        ListBox.SelectedIndex = 0;
    }

    // Every list in the value, nested ones too: a reward table's RewardParams holds a RewardLotParams list per entry.
    void Collect(JToken token, string path)
    {
        if (token is JArray array)
        {
            lists[path] = array;
            for (var i = 0; i < array.Count; i++)
                Collect(array[i], $"{path}[{i}]");
        }
        else if (token is JObject obj)
            foreach (var (name, child) in obj)
                Collect(child!, $"{path}.{name}");
    }

    void ListChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ListBox.SelectedItem is not string list)
            return;
        var entries = lists[list];
        EntryBox.ItemsSource = entries.Select((entry, i) => $"[{i}] {Summary(entry)}").ToList();
        EntryBox.SelectedIndex = entries.Count - 1;
    }

    void EntryChanged(object sender, SelectionChangedEventArgs e)
    {
        Fields = EntryBox.SelectedIndex < 0 ? [] : Leaves(lists[List][EntryBox.SelectedIndex], "").ToList();
        FieldGrid.ItemsSource = Fields;
        // A new entry is a copy with fields set, so a list of plain values, with no fields, can only have its entries changed.
        AddButton.IsEnabled = Fields.Count > 0 && Fields.All(f => f.Field.Length > 0);
    }

    // Single values only: a list inside the entry is picked as a list of its own.
    static IEnumerable<EntryField> Leaves(JToken token, string path) => token switch
    {
        JValue value => [new EntryField(path, Table.Cell(value))],
        JObject obj => obj.Properties().SelectMany(p => Leaves(p.Value, path.Length == 0 ? p.Name : $"{path}.{p.Name}")),
        _ => [],
    };

    static string Summary(JToken entry) =>
        string.Join(", ", Leaves(entry, "").Where(f => f.Game is not ("0" or "" or "false")).Take(4).Select(f => $"{f.Field} {f.Game}"));

    void ChangeClicked(object sender, RoutedEventArgs e) => Done(false);

    void AddClicked(object sender, RoutedEventArgs e) => Done(true);

    void Done(bool adding)
    {
        FieldGrid.CommitEdit(DataGridEditingUnit.Row, true);
        if (!adding && Changed.Count == 0)
        {
            MessageBox.Show(this, "Give at least one field a new value first.", "Cardinal", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        Adding = adding;
        DialogResult = true;
    }
}
