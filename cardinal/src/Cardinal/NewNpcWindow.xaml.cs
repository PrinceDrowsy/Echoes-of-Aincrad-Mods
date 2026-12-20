using System.Globalization;
using System.Windows;

namespace Cardinal;

/// <summary>Asks where a new NPC stands and what it says. The caller adds it, so every check happens in one place.</summary>
public partial class NewNpcWindow : Window
{
    public int Id { get; private set; }
    public string At => AtBox.Text.Trim();
    public double? Turn { get; private set; }
    public string? Script => ScriptBox.Text.Trim() is { Length: > 0 } script ? script : null;

    public NewNpcWindow(string copying, int nextId, (double X, double Y, double Z, double Turn)? spot)
    {
        InitializeComponent();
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
