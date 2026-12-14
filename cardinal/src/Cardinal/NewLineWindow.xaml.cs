using System.Windows;

namespace Cardinal;

/// <summary>Asks for a new line of dialogue. The caller adds it, so every check happens in one place.</summary>
public partial class NewLineWindow : Window
{
    public string Line => LineBox.Text.Trim();

    public NewLineWindow(string after)
    {
        InitializeComponent();
        Intro.Text = $"A new line said right after \"{after}\", before the scene carries on.";
        LineBox.Focus();
    }

    void AddClicked(object sender, RoutedEventArgs e)
    {
        if (Line.Length == 0)
        {
            MessageBox.Show(this, "The line needs its English text.", "Cardinal", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        DialogResult = true;
    }
}
