using System.Windows;
using System.Windows.Controls;
using Cardinal.Audio;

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

    public NewLineWindow(string at, string speaker, IReadOnlyList<Bark> barks, Action<string> play)
    {
        InitializeComponent();
        this.play = play;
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
        if (Voice is null && !IsSilent)
        {
            MessageBox.Show(this, "Pick a bark for the line, or choose silent.", "Cardinal", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        DialogResult = true;
    }
}
