using System.Windows;
using System.Windows.Controls;
using Cardinal.Audio;
using Cardinal.Mods;

namespace Cardinal;

/// <summary>
/// Asks for a question for the player: up to four answers, each with the player bark it's said with, a gesture, and
/// the speaker's reply with the bark that voices it. The caller adds it, so every check happens in one place.
/// </summary>
public partial class NewChoiceWindow : Window
{
    // What a list offers: its label, and what picking it means (a bark's key or event; null for none or silence).
    sealed record Option(string Label, string? Value)
    {
        public override string ToString() => Label;
    }

    sealed record Answer(TextBox Words, ComboBox Says, ComboBox Gesture, TextBox Reply, ComboBox Voice);

    // The game's menus take up to four answers.
    const int Most = 4;

    readonly List<Answer> rows = [];

    public IReadOnlyList<string> Answers { get; private set; } = [];
    public IReadOnlyList<ChoiceReply>? Replies { get; private set; }
    public IReadOnlyList<string?>? Said { get; private set; }
    public IReadOnlyList<Gesture>? Gestures { get; private set; }

    public NewChoiceWindow(string at, string speaker, IReadOnlyList<Bark> barks, IReadOnlyList<PlayerBark> player,
        Action<string> playBark, Action<string> playPlayer)
    {
        InitializeComponent();
        Intro.Text = $"A question for the player right after \"{at}\", answered back by {speaker}.";
        Option[] says = [new("(nothing)", null), .. player.Select(b => new Option(b.Kind, b.Event))];
        // A reply sounds like the game's own with a bark, so each starts on one; silence has to be picked.
        Option[] voices = [.. barks.Select(b => new Option($"{b.Mood}: {b.Text}", b.Key)), new("Silent, on purpose", null)];
        for (var i = 0; i < Most; i++)
        {
            AnswerGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var row = new Answer(new TextBox(), new ComboBox { ItemsSource = says, SelectedIndex = 0 },
                new ComboBox { ItemsSource = Enum.GetValues<Gesture>(), SelectedIndex = 0 }, new TextBox(),
                new ComboBox { ItemsSource = voices, SelectedIndex = 0 });
            Place(row.Words, i, 0);
            Place(row.Says, i, 1);
            Place(Play(() => (row.Says.SelectedItem as Option)?.Value, playPlayer), i, 2);
            Place(row.Gesture, i, 3);
            Place(row.Reply, i, 4);
            Place(row.Voice, i, 5);
            Place(Play(() => (row.Voice.SelectedItem as Option)?.Value, playBark), i, 6);
            rows.Add(row);
        }
        rows[0].Words.Focus();
    }

    void Place(FrameworkElement element, int row, int column)
    {
        element.Margin = new Thickness(column == 0 ? 0 : 8, 6, 0, 0);
        Grid.SetRow(element, row + 1);
        Grid.SetColumn(element, column);
        AnswerGrid.Children.Add(element);
    }

    static Button Play(Func<string?> picked, Action<string> play)
    {
        var button = new Button { Content = "▶", Padding = new Thickness(6, 0, 6, 0) };
        button.Click += (_, _) =>
        {
            if (picked() is { } sound)
                play(sound);
        };
        return button;
    }

    void AddClicked(object sender, RoutedEventArgs e)
    {
        var given = rows.Where(r => r.Words.Text.Trim().Length > 0).ToList();
        string? problem = null;
        if (rows.Any(r => r.Words.Text.Trim().Length == 0 && r.Reply.Text.Trim().Length > 0))
            problem = "A reply needs the answer it replies to.";
        else if (given.Count < 2)
            problem = "A question needs at least two answers.";
        else if (given.Count(r => r.Reply.Text.Trim().Length > 0) is var replied && replied != 0 && replied != given.Count)
            problem = "Give every answer a reply, or none at all.";
        if (problem is not null)
        {
            MessageBox.Show(this, problem, "Cardinal", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        Answers = given.Select(r => r.Words.Text.Trim()).ToList();
        Replies = given.All(r => r.Reply.Text.Trim().Length > 0)
            ? given.Select(r => (r.Voice.SelectedItem as Option)?.Value is { } voice
                ? new ChoiceReply(r.Reply.Text.Trim(), voice)
                : new ChoiceReply(r.Reply.Text.Trim(), Silent: true)).ToList()
            : null;
        Said = given.Any(r => (r.Says.SelectedItem as Option)?.Value is not null)
            ? given.Select(r => (r.Says.SelectedItem as Option)?.Value).ToList()
            : null;
        Gestures = given.Any(r => r.Gesture.SelectedItem is not Gesture.None)
            ? given.Select(r => (Gesture)r.Gesture.SelectedItem).ToList()
            : null;
        DialogResult = true;
    }
}
