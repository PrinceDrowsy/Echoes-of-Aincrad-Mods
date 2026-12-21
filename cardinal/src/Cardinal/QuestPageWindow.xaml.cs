using System.Windows;
using System.Windows.Controls;
using Cardinal.Mods;

namespace Cardinal;

/// <summary>
/// One of the project's quests on a page: items to bring, enemy groups, rewards, each from a list of names. The caller
/// puts the page on the quest, so every check happens in one place.
/// </summary>
public partial class QuestPageWindow : Window
{
    readonly QuestPage page;
    readonly IReadOnlyList<Choice> items, lots;
    readonly List<(ComboBox Item, TextBox Num)> bring = [];
    readonly List<(Spawn Spawn, ComboBox Lot)> enemies = [];
    readonly (ComboBox Item, TextBox Num) reward, completion;

    public QuestPage? Changed { get; private set; }

    public QuestPageWindow(QuestPage page, string name, IReadOnlyList<Choice> items, IReadOnlyList<Choice> lots)
    {
        InitializeComponent();
        (this.page, this.items, this.lots) = (page, items, lots);
        Intro.Text = $"Quest {page.Id}, {name}: what it asks you to bring, who shows up, and what it pays.";
        foreach (var stack in page.Bring)
            AddBring(stack);
        foreach (var spawn in page.Spawns)
        {
            var row = Row(EnemyGrid);
            Place(EnemyGrid, new TextBlock { Text = spawn.Spot, VerticalAlignment = VerticalAlignment.Center }, row, 0);
            var lot = Picker(lots, spawn.Lot);
            Place(EnemyGrid, lot, row, 1);
            enemies.Add((spawn, lot));
        }
        reward = AddReward("Reward", page.Reward);
        completion = AddReward("On completion", page.Completion);
    }

    // A new line starts as the last one, the likeliest neighbour of whatever comes next.
    void AddItemClicked(object sender, RoutedEventArgs e) =>
        AddBring(new Stack(bring.LastOrDefault().Item?.SelectedItem is Choice last ? last.Value : items[0].Value, 1)).Item.Focus();

    (ComboBox Item, TextBox Num) AddBring(Stack stack)
    {
        var row = Row(BringGrid);
        var line = (Item: Picker(items, stack.Item), Num: new TextBox { Text = stack.Num.ToString(), VerticalContentAlignment = VerticalAlignment.Center });
        var remove = new Button { Content = "✕", Padding = new Thickness(6, 0, 6, 0), ToolTip = "Leave this item out" };
        remove.Click += (_, _) =>
        {
            bring.Remove(line);
            foreach (var element in new UIElement[] { line.Item, line.Num, remove })
                BringGrid.Children.Remove(element);
        };
        Place(BringGrid, line.Item, row, 0);
        Place(BringGrid, line.Num, row, 1);
        Place(BringGrid, remove, row, 2);
        bring.Add(line);
        return line;
    }

    (ComboBox Item, TextBox Num) AddReward(string label, Stack stack)
    {
        var row = Row(RewardGrid);
        Place(RewardGrid, new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center }, row, 0);
        var line = (Item: Picker(items, stack.Item), Num: new TextBox { Text = stack.Num.ToString(), VerticalContentAlignment = VerticalAlignment.Center });
        Place(RewardGrid, line.Item, row, 1);
        Place(RewardGrid, line.Num, row, 2);
        return line;
    }

    // Thousands of choices, so the list only makes the rows on screen, and typing jumps to a name.
    static ComboBox Picker(IReadOnlyList<Choice> choices, string value)
    {
        var known = choices.Any(c => c.Value == value) ? choices : [new Choice(value, value), .. choices];
        var picker = new ComboBox
        {
            ItemsSource = known,
            SelectedItem = known.First(c => c.Value == value),
            IsEditable = true,
            IsTextSearchEnabled = true,
            ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel))),
        };
        TextSearch.SetTextPath(picker, nameof(Choice.Label));
        return picker;
    }

    static int Row(Grid grid)
    {
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        return grid.RowDefinitions.Count - 1;
    }

    static void Place(Grid grid, FrameworkElement element, int row, int column)
    {
        element.Margin = new Thickness(column == 0 ? 0 : 8, 4, 0, 0);
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        grid.Children.Add(element);
    }

    void ApplyClicked(object sender, RoutedEventArgs e)
    {
        Stack? Read((ComboBox Item, TextBox Num) line, string what)
        {
            if (line.Item.SelectedItem is not Choice choice)
            {
                Problem($"\"{line.Item.Text}\" isn't an item. Pick one from the list for {what}.");
                return null;
            }
            if (!int.TryParse(line.Num.Text.Trim(), out var num) || num < 1)
            {
                Problem($"How many of {choice.Label} for {what} must be a whole number above 0.");
                return null;
            }
            return new Stack(choice.Value, num);
        }

        var stacks = new List<Stack>();
        foreach (var line in bring)
            if (Read(line, "the quest to ask for") is { } stack)
                stacks.Add(stack);
            else
                return;
        if (Read(reward, "the reward") is not { } paid || Read(completion, "completing it") is not { } done)
            return;
        if (enemies.FirstOrDefault(row => row.Lot.SelectedItem is not Choice) is { Lot: not null } odd)
        {
            Problem($"\"{odd.Lot.Text}\" isn't an enemy group. Pick one from the list for {odd.Spawn.Spot}.");
            return;
        }
        Changed = page with
        {
            Bring = stacks,
            Spawns = enemies.Select(row => row.Spawn with { Lot = ((Choice)row.Lot.SelectedItem).Value }).ToList(),
            Reward = paid,
            Completion = done,
        };
        DialogResult = true;
    }

    void Problem(string text) => MessageBox.Show(this, text, "Cardinal", MessageBoxButton.OK, MessageBoxImage.Information);
}
