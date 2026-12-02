using System.Windows;
using System.Windows.Controls;

namespace Cardinal;

/// <summary>Asks for a value rule's change and rows. The caller reads and checks it, so every check happens in one place.</summary>
public partial class ValueRuleWindow : Window
{
    const string EveryRow = "Every row";

    readonly Func<string, string> valueInRow;

    public string Change => ChangeBox.Text.Trim();

    public Dictionary<string, string>? Where =>
        WhereBox.SelectedItem is string column && column != EveryRow ? new() { [column] = WhereValueBox.Text.Trim() } : null;

    /// <param name="valueInRow">A column's value in the row the rule was started from, to fill in the rows to match.</param>
    public ValueRuleWindow(string table, string field, IEnumerable<string> columns, Func<string, string> valueInRow)
    {
        InitializeComponent();
        this.valueInRow = valueInRow;
        Intro.Text = $"Changes {field} in every row of {table} you choose, with one rule kept in your mod. It's worked out again " +
                     "at each build, so it also reaches rows a game update adds, and values you change by hand keep your value.";
        WhereBox.ItemsSource = columns.Where(c => c != field).Prepend(EveryRow).ToList();
        WhereBox.SelectedIndex = 0;
        ChangeBox.Focus();
    }

    void WhereChanged(object sender, SelectionChangedEventArgs e)
    {
        var column = WhereBox.SelectedItem as string;
        WhereValueBox.IsEnabled = column != EveryRow;
        WhereValueBox.Text = column is null || column == EveryRow ? "" : valueInRow(column);
    }

    void AddClicked(object sender, RoutedEventArgs e)
    {
        if (Change.Length == 0)
        {
            MessageBox.Show(this, "Write the change, such as x1.2 or -20%.", "Cardinal", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        DialogResult = true;
    }
}
