using System.Windows;
using System.Windows.Controls;
using Cardinal.Audio;
using Cardinal.Mods;

namespace Cardinal;

/// <summary>
/// Asks for a new line of dialogue: its words, the bark that voices it or silence on purpose, and where it goes. The
/// caller adds it, so every check happens in one place.
/// </summary>
public partial class NewLineWindow : Window
{
    readonly Action<string> play;

    public string Line => LineBox.Text.Trim();
    public string? Voice => Barked.IsChecked == true ? (BarkList.SelectedItem as Bark)?.Key : null;
    public bool IsSilent => Silent.IsChecked == true;
    public bool Before => BeforeIt.IsChecked == true;
    public bool Camera => CameraBox.IsChecked == true;
    public Remembered? If => IfBox.IsChecked == true && int.TryParse(PickBox.Text.Trim(), out var pick) ? new Remembered(PickName.Text.Trim(), pick) : null;
    public string? On => OnBox.IsChecked == true ? OnDays.Text.Trim() : null;

    /// <param name="picks">The picks the mod's choices remember, by name, for a line said for one of them only.</param>
    public NewLineWindow(string at, string speaker, IReadOnlyList<Bark> barks, Action<string> play, IReadOnlyList<string> picks)
    {
        InitializeComponent();
        this.play = play;
        PickName.ItemsSource = picks;
        OnDays.ItemsSource = CalendarDays.Holidays.Keys;
        IfPanel.IsEnabled = picks.Count > 0;
        IfPanel.ToolTip = picks.Count > 0 ? null : "None of your dialogue options remember their pick yet. Tick Remember the pick as when you add some.";
        Intro.Text = $"A new line said by {speaker}, next to \"{at}\".";
        BarkList.ItemsSource = barks;
        // A bark makes a written line sound like the game's own, so the window starts on one; silence has to be picked.
        if (barks.Count > 0)
        {
            VoiceHelp.Text = $"{barks.Count} {(barks.Count == 1 ? "bark" : "barks")} in {speaker}'s own voice. Play one to hear it first.";
            BarkList.SelectedIndex = 0;
            Barked.IsChecked = true;
        }
        else
        {
            VoiceHelp.Text = $"{speaker} has no short lines of their own to borrow, so this line can only be silent.";
            Barked.IsEnabled = BarkList.IsEnabled = false;
            Silent.IsChecked = true;
        }
        LineBox.Focus();
    }

    void PickChosen(object sender, SelectionChangedEventArgs e) => IfBox.IsChecked = true;

    void DaysTyped(object sender, TextChangedEventArgs e) => OnBox.IsChecked = OnDays.Text.Trim().Length > 0;

    void BarkPicked(object sender, SelectionChangedEventArgs e) => Barked.IsChecked = BarkList.SelectedItem is not null;

    void PlayClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string key })
            play(key);
    }

    void AddClicked(object sender, RoutedEventArgs e)
    {
        if (Line.Length == 0)
        {
            MessageBox.Show(this, "The line needs its English text.", "Cardinal", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (IfBox.IsChecked == true && (PickName.Text.Trim().Length == 0 || If is not { Pick: > 0 }))
        {
            MessageBox.Show(this, "Say which pick the line is for: an option number from 1, and the name its choice remembers.", "Cardinal", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (OnBox.IsChecked == true && OnDays.Text.Trim().Length == 0)
        {
            MessageBox.Show(this, "Say which days the line is for: a holiday, a date like 12-24, or a weekday.", "Cardinal", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (Voice is null && !IsSilent)
        {
            MessageBox.Show(this, "Pick a bark for the line, or choose silent.", "Cardinal", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        DialogResult = true;
    }
}
