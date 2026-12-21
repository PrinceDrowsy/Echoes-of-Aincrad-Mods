using System.Windows;
using System.Windows.Controls;
using Cardinal.Mods;

namespace Cardinal;

/// <summary>A list of choices to type into, for the pages that pick items, enemies or story steps by name.</summary>
static class Picker
{
    // Thousands of choices, so the list only makes the rows on screen, and typing jumps to a name. A value the list
    // doesn't know, like one a mod set by hand, is kept as it is rather than lost.
    public static ComboBox For(IReadOnlyList<Choice> choices, string value)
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
}
