using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Cardinal.Mods;

namespace Cardinal;

/// <summary>
/// When and where one of the project's NPCs shows up: a stop per story window, each with its own spot. The caller
/// puts the schedule on the NPC, so every check happens in one place.
/// </summary>
public partial class NpcScheduleWindow : Window
{
    sealed record Row(GroupBox Box, ComboBox From, ComboBox Until, CheckBox Side, TextBox SideFrom, TextBox SideUntil, TextBox At, TextBox Turn,
        CheckBox Dated, ComboBox Days);

    readonly IReadOnlyList<Choice> steps;
    readonly Func<GameSpot?> saved;
    readonly Func<GameSpot, string?> fits;
    readonly List<Row> rows = [];

    public IReadOnlyList<Stop>? Changed { get; private set; }

    public NpcScheduleWindow(int id, IReadOnlyList<Stop> stops, IReadOnlyList<Choice> steps, Func<GameSpot?> saved, Func<GameSpot, string?> fits)
    {
        InitializeComponent();
        (this.steps, this.saved, this.fits) = (steps, saved, fits);
        Intro.Text = $"When and where NPC {id} shows up. Each stop is a stretch of the main story, picked by what happens then, " +
                     "with a spot of its own; the NPC is gone between stops. A stop can also wait for the NPC's own side story, " +
                     "as quest givers do, by its step numbers (1000 is where a side story starts), or for some days of the Aincrad Calendar.";
        foreach (var stop in stops)
            Add(stop);
    }

    // A new stop starts where the last one stands, the likeliest place to tweak from.
    void AddClicked(object sender, RoutedEventArgs e) => Add(new Stop(0, -1, -1, -1, rows.LastOrDefault()?.At.Text ?? "", null));

    void Add(Stop stop)
    {
        var grid = new Grid();
        foreach (var width in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, new GridLength(1, GridUnitType.Star) })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        for (var i = 0; i < 4; i++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var row = new Row(new GroupBox { Margin = new Thickness(0, 0, 0, 8), Padding = new Thickness(6) },
            Picker.For(steps, stop.From.ToString(CultureInfo.InvariantCulture)), Picker.For(steps, stop.Until.ToString(CultureInfo.InvariantCulture)),
            new CheckBox { Content = "Only while its side story is between", IsChecked = stop.SideFrom >= 0 || stop.SideUntil >= 0, VerticalAlignment = VerticalAlignment.Center },
            new TextBox { Text = Side(stop.SideFrom), Width = 70, Margin = new Thickness(6, 0, 0, 0) }, new TextBox { Text = Side(stop.SideUntil), Width = 70 },
            new TextBox { Text = stop.At }, new TextBox { Text = stop.Turn?.ToString(CultureInfo.InvariantCulture) ?? "", Width = 60 },
            new CheckBox { Content = "Only on", IsChecked = stop.On is not null, VerticalAlignment = VerticalAlignment.Center },
            new ComboBox { Text = stop.On ?? "", IsEditable = true, Width = 160, Margin = new Thickness(6, 0, 0, 0), ItemsSource = CalendarDays.Holidays.Keys,
                ToolTip = "A holiday, a date as month-day (12-24), a few days from one (12-30+4, but not past New Year) or a weekday (saturday). " +
                          "Without the Aincrad Calendar, a stop with days never comes." });
        row.Days.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent,
            new TextChangedEventHandler((_, _) => row.Dated.IsChecked = row.Days.Text.Trim().Length > 0));

        Place(grid, Label("From"), 0, 0);
        Place(grid, row.From, 0, 1);
        Place(grid, Label("until"), 0, 2);
        Place(grid, row.Until, 0, 3);
        var side = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var part in new UIElement[] { row.Side, row.SideFrom, Label("and"), row.SideUntil })
            side.Children.Add(part);
        Place(grid, side, 1, 1, 3);
        var dated = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var part in new UIElement[] { row.Dated, row.Days, Label("of the Aincrad Calendar") })
            dated.Children.Add(part);
        Place(grid, dated, 2, 1, 3);
        var spot = new DockPanel();
        var stood = new Button { Content = "Where I stood in game", Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(6, 0, 0, 0) };
        stood.Click += (_, _) => Stood(row);
        var remove = new Button { Content = "Remove this stop", Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(6, 0, 0, 0) };
        remove.Click += (_, _) =>
        {
            rows.Remove(row);
            Stops.Children.Remove(row.Box);
            Number();
        };
        foreach (var right in new UIElement[] { remove, stood, row.Turn, Label("facing") })
        {
            DockPanel.SetDock(right, Dock.Right);
            spot.Children.Add(right);
        }
        spot.Children.Add(row.At);
        Place(grid, Label("Stands at"), 3, 0);
        Place(grid, spot, 3, 1, 3);
        row.Box.Content = grid;
        rows.Add(row);
        Stops.Children.Add(row.Box);
        Number();
    }

    static string Side(int step) => step >= 0 ? step.ToString(CultureInfo.InvariantCulture) : "";

    static TextBlock Label(string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };

    static void Place(Grid grid, FrameworkElement element, int row, int column, int span = 1)
    {
        element.Margin = new Thickness(element.Margin.Left, 4, element.Margin.Right, 0);
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        Grid.SetColumnSpan(element, span);
        grid.Children.Add(element);
    }

    void Number()
    {
        for (var i = 0; i < rows.Count; i++)
            rows[i].Box.Header = $"Stop {i + 1}";
    }

    void Stood(Row row)
    {
        if (saved() is not { } spot)
        {
            Problem("No spot saved yet. With Cardinal Mappings installed, stand where the NPC should stand in game and press Ctrl+F7.");
            return;
        }
        if (fits(spot) is { } elsewhere)
        {
            Problem(elsewhere);
            return;
        }
        row.At.Text = spot.At;
        row.Turn.Text = spot.Turn.ToString(CultureInfo.InvariantCulture);
    }

    // A stop as typed, or null after saying what's wrong with it.
    Stop? Read(Row row)
    {
        if (row.From.SelectedItem is not Choice from || row.Until.SelectedItem is not Choice until)
        {
            Problem($"Pick each stop's story steps from the lists ({row.Box.Header}).");
            return null;
        }
        int? Step(TextBox box) => box.Text.Trim().Length == 0 ? -1 : int.TryParse(box.Text.Trim(), out var n) && n >= 0 ? n : null;
        var (sideFrom, sideUntil) = row.Side.IsChecked == true ? (Step(row.SideFrom), Step(row.SideUntil)) : (-1, -1);
        double? turn = row.Turn.Text.Trim().Length == 0 ? null : double.TryParse(row.Turn.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var t) ? t : double.NaN;
        if (sideFrom is null || sideUntil is null || turn is double.NaN)
        {
            Problem($"Side story steps and the facing are whole numbers and degrees ({row.Box.Header}).");
            return null;
        }
        var on = row.Dated.IsChecked == true ? row.Days.Text.Trim() : null;
        if (on is { Length: 0 })
        {
            Problem($"Say which days the stop is on: a holiday, a date like 12-24, or a weekday ({row.Box.Header}).");
            return null;
        }
        return new Stop(int.Parse(from.Value, CultureInfo.InvariantCulture), int.Parse(until.Value, CultureInfo.InvariantCulture),
            sideFrom.Value, sideUntil.Value, row.At.Text.Trim(), turn, on);
    }

    void ApplyClicked(object sender, RoutedEventArgs e)
    {
        var stops = new List<Stop>();
        foreach (var row in rows)
            if (Read(row) is { } stop)
                stops.Add(stop);
            else
                return;
        Changed = stops;
        DialogResult = true;
    }

    void Problem(string text) => MessageBox.Show(this, text, "Cardinal", MessageBoxButton.OK, MessageBoxImage.Information);
}
