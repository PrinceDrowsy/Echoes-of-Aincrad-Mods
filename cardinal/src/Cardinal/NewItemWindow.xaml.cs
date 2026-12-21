using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace Cardinal;

/// <summary>Asks for a new item's name or ID, its English name and description. The caller adds it, so every check happens in one place.</summary>
public partial class NewItemWindow : Window
{
    readonly string? prefix;
    bool filling, picked;

    public int Id { get; private set; }
    public string? Hanger => NamedChoice.IsChecked == true ? HangerBox.Text.Trim() : null;
    public string ItemName => NameBox.Text.Trim();
    public string Description => DescriptionBox.Text.Trim();
    public bool OwnMesh => OwnMeshBox.IsChecked == true;

    /// <param name="prefix">What a name starts with, as in author.mod:, or null when items of this kind can't have one.</param>
    public NewItemWindow(string kind, string copying, int nextId, bool hasModel, string? prefix)
    {
        InitializeComponent();
        this.prefix = prefix;
        if (prefix is null)
        {
            NamedChoice.IsEnabled = HangerBox.IsEnabled = false;
            NumberedChoice.IsChecked = true;
        }
        else
            Fill(prefix);
        MeshPanel.Visibility = hasModel ? Visibility.Visible : Visibility.Collapsed;
        Intro.Text = $"A new {kind} that starts as a copy of {copying}: same icon, rarity, prices and effects, with its own " +
                     "ID, name and description. Change anything else in the Tables tab once it's added.";
        IdBox.Text = nextId.ToString();
        NameBox.Focus();
    }

    // The name follows the English name until it's typed by hand: Frost Mace makes someone.frost:frost_mace.
    void NameTyped(object sender, TextChangedEventArgs e)
    {
        if (prefix is not null && !picked)
            Fill(prefix + Regex.Replace(ItemName.ToLowerInvariant(), "[^a-z0-9]+", "_").Trim('_'));
    }

    void HangerTyped(object sender, TextChangedEventArgs e)
    {
        if (!filling)
            picked = true;
        NamedChoice.IsChecked = true;
    }

    void Fill(string name)
    {
        filling = true;
        HangerBox.Text = name;
        filling = false;
    }

    void AddClicked(object sender, RoutedEventArgs e)
    {
        var id = 0;
        if (Hanger is { Length: 0 })
        {
            MessageBox.Show(this, "The item needs a name, as in author.mod:item.", "Cardinal", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (Hanger is null && (!int.TryParse(IdBox.Text.Trim(), out id) || id <= 0))
        {
            MessageBox.Show(this, "The ID must be a whole number above 0.", "Cardinal", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (ItemName.Length == 0 || Description.Length == 0)
        {
            MessageBox.Show(this, "The item needs an English name and description.", "Cardinal", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        Id = id;
        DialogResult = true;
    }
}
