using System.Globalization;
using System.Windows;

namespace Cardinal;

/// <summary>Asks for a new quest's number, name and description. The caller adds it, so every check happens in one place.</summary>
public partial class NewQuestWindow : Window
{
    public int Id { get; private set; }
    public string QuestName => NameBox.Text.Trim();
    public string Description => DescriptionBox.Text.Trim();

    public NewQuestWindow(int copying, string copyingName, int nextId)
    {
        InitializeComponent();
        Intro.Text = $"A new side quest that starts as a copy of {copying} ({copyingName}): the same place, enemies, goal and rewards, " +
                     "running its own copy of the story. Change what it asks on the Assets tab, and give it to an NPC with New NPC.";
        IdBox.Text = nextId.ToString(CultureInfo.InvariantCulture);
        NameBox.Focus();
    }

    void AddClicked(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(IdBox.Text.Trim(), out var id) || id is < 20000 or > 29999)
        {
            MessageBox.Show(this, "A side quest's number goes from 20000 to 29999.", "Cardinal", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (QuestName.Length == 0)
        {
            MessageBox.Show(this, "The quest needs an English name.", "Cardinal", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        Id = id;
        DialogResult = true;
    }
}
