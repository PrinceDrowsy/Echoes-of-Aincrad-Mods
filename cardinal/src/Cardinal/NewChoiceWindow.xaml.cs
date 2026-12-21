using System.Windows;
using System.Windows.Controls;
using Cardinal.Audio;
using Cardinal.Mods;

namespace Cardinal;

/// <summary>
/// Asks for dialogue options for the player: up to four, each with the player bark it's said with, a gesture, and
/// the speaker's response with the bark that voices it. The caller adds it, so every check happens in one place.
/// </summary>
public partial class NewChoiceWindow : Window
{
    // What a list offers: its label, and what picking it means (a bark's key or event; null for none or silence).
    sealed record Entry(string Label, string? Value)
    {
        public override string ToString() => Label;
    }

    sealed record Option(TextBox Words, ComboBox Says, ComboBox Gesture, TextBox Response, ComboBox Voice);

    // The game's menus take up to four options.
    const int Most = 4;

    readonly List<Option> rows = [];

    public IReadOnlyList<string> Options { get; private set; } = [];
    public IReadOnlyList<ChoiceResponse>? Responses { get; private set; }
    public IReadOnlyList<string?>? Said { get; private set; }
    public IReadOnlyList<Gesture>? Gestures { get; private set; }
    public string? Remember => RememberBox.IsChecked == true ? RememberName.Text.Trim() : null;

    public NewChoiceWindow(string at, string speaker, IReadOnlyList<Bark> barks, IReadOnlyList<PlayerBark> player,
        Action<string> playBark, Action<string> playPlayer)
    {
        InitializeComponent();
        Intro.Text = $"Dialogue options for the player right after \"{at}\", with {speaker} responding.";
        Entry[] says = [new("(nothing)", null), .. player.Select(b => new Entry(b.Kind, b.Event))];
        // A response sounds like the game's own with a bark, so each starts on one; silence has to be picked.
        Entry[] voices = [.. barks.Select(b => new Entry($"{b.Mood}: {b.Text}", b.Key)), new("Silent, on purpose", null)];
        for (var i = 0; i < Most; i++)
        {
            OptionGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var row = new Option(new TextBox(), new ComboBox { ItemsSource = says, SelectedIndex = 0 },
                new ComboBox { ItemsSource = Enum.GetValues<Gesture>(), SelectedIndex = 0 }, new TextBox(),
                new ComboBox { ItemsSource = voices, SelectedIndex = 0 });
            Place(row.Words, i, 0);
            Place(row.Says, i, 1);
            Place(Play(() => (row.Says.SelectedItem as Entry)?.Value, playPlayer), i, 2);
            Place(row.Gesture, i, 3);
            Place(row.Response, i, 4);
            Place(row.Voice, i, 5);
            Place(Play(() => (row.Voice.SelectedItem as Entry)?.Value, playBark), i, 6);
            rows.Add(row);
        }
        rows[0].Words.Focus();
    }

    void Place(FrameworkElement element, int row, int column)
    {
        element.Margin = new Thickness(column == 0 ? 0 : 8, 6, 0, 0);
        Grid.SetRow(element, row + 1);
        Grid.SetColumn(element, column);
        OptionGrid.Children.Add(element);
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

    void RememberTyped(object sender, TextChangedEventArgs e) => RememberBox.IsChecked = RememberName.Text.Trim().Length > 0;

    void AddClicked(object sender, RoutedEventArgs e)
    {
        var given = rows.Where(r => r.Words.Text.Trim().Length > 0).ToList();
        string? problem = null;
        if (rows.Any(r => r.Words.Text.Trim().Length == 0 && r.Response.Text.Trim().Length > 0))
            problem = "A response needs the option it responses to.";
        else if (given.Count < 2)
            problem = "Give at least two dialogue options.";
        else if (given.Count(r => r.Response.Text.Trim().Length > 0) is var replied && replied != 0 && replied != given.Count)
            problem = "Give every option a response, or none at all.";
        if (problem is not null)
        {
            MessageBox.Show(this, problem, "Cardinal", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        Options = given.Select(r => r.Words.Text.Trim()).ToList();
        Responses = given.All(r => r.Response.Text.Trim().Length > 0)
            ? given.Select(r => (r.Voice.SelectedItem as Entry)?.Value is { } voice
                ? new ChoiceResponse(r.Response.Text.Trim(), voice)
                : new ChoiceResponse(r.Response.Text.Trim(), Silent: true)).ToList()
            : null;
        Said = given.Any(r => (r.Says.SelectedItem as Entry)?.Value is not null)
            ? given.Select(r => (r.Says.SelectedItem as Entry)?.Value).ToList()
            : null;
        Gestures = given.Any(r => r.Gesture.SelectedItem is not Gesture.None)
            ? given.Select(r => (Gesture)r.Gesture.SelectedItem).ToList()
            : null;
        DialogResult = true;
    }
}
