using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Cardinal.Mods;

namespace Cardinal;

/// <summary>Asks where a new NPC stands and what it says. The caller adds it, so every check happens in one place.</summary>
public partial class NewNpcWindow : Window
{
    public int Id { get; private set; }
    public string At => AtBox.Text.Trim();
    public double? Turn { get; private set; }
    public string? Script => ScriptBox.Text.Trim() is { Length: > 0 } script ? script : null;
    public int? Gives => QuestBox.SelectedItem is QuestChoice { Id: var id } ? id : null;
    public string? NpcName => NameBox.Text.Trim() is { Length: > 0 } name ? name : null;

    readonly Func<GameSpot?> saved;
    readonly Func<GameSpot, string?> fits;

    /// <summary>One of the mod's quests the NPC can give, or none.</summary>
    sealed record QuestChoice(int? Id, string Name)
    {
        public override string ToString() => Id is null ? Name : $"{Id}: {Name}";
    }

    public NewNpcWindow(string copying, int nextId, (double X, double Y, double Z, double Turn)? spot, IReadOnlyList<(int Id, string Name)> quests,
        Func<GameSpot?> saved, Func<GameSpot, string?> fits)
    {
        InitializeComponent();
        this.saved = saved;
        this.fits = fits;
        QuestBox.ItemsSource = quests.Select(q => new QuestChoice(q.Id, q.Name)).Prepend(new QuestChoice(null, "No quest")).ToList();
        QuestBox.SelectedIndex = 0;
        QuestBox.IsEnabled = quests.Count > 0;
        Intro.Text = $"A new NPC who looks like NPC {copying} and stands in the same town from the start of the story, with " +
                     "an ID and a conversation of its own. Change its look afterwards with NPC look... on the Mod tab.";
        IdBox.Text = nextId.ToString(CultureInfo.InvariantCulture);
        // A metre to the side, so the two don't stand inside each other.
        if (spot is { } s)
        {
            AtBox.Text = string.Create(CultureInfo.InvariantCulture, $"{s.X + 100} {s.Y} {s.Z}");
            TurnBox.Text = s.Turn.ToString(CultureInfo.InvariantCulture);
        }
        AtBox.Focus();
    }

    void SpotClicked(object sender, RoutedEventArgs e)
    {
        if (saved() is not { } spot)
        {
            MessageBox.Show(this, "No spot saved yet. With Cardinal Mappings installed, stand where the NPC should stand in game and press Ctrl+F7.",
                "Cardinal", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (fits(spot) is { } elsewhere)
        {
            MessageBox.Show(this, elsewhere, "Cardinal", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        AtBox.Text = spot.At;
        TurnBox.Text = spot.Turn.ToString(CultureInfo.InvariantCulture);
        Title = $"New NPC (where you stood at {spot.Saved:t})";
    }

    // A giver talks the way the quest's own giver does, so a script of its own would have nowhere to go.
    void QuestChanged(object sender, SelectionChangedEventArgs e) => ScriptBox.IsEnabled = Gives is null;

    void AddClicked(object sender, RoutedEventArgs e)
    {
        var problem = !int.TryParse(IdBox.Text.Trim(), out var id) ? "The NPC ID must be a whole number, from 90000 up."
            : At.Split(' ', StringSplitOptions.RemoveEmptyEntries) is not { Length: 3 } at || !at.All(n => double.TryParse(n, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                ? "Where it stands needs three numbers, X Y Z, as in -71550 150700 24100."
            : TurnBox.Text.Trim().Length > 0 && !double.TryParse(TurnBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out _)
                ? "Which way it faces needs a number of degrees, or nothing to face the way the copied NPC does."
            : null;
        if (problem is not null)
        {
            MessageBox.Show(this, problem, "Cardinal", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        Id = id;
        Turn = double.TryParse(TurnBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var turn) ? turn : null;
        DialogResult = true;
    }
}
