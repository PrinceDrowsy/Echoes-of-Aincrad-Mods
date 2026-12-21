using System.ComponentModel;

namespace Cardinal;

/// <summary>
/// One row of the table grid: its cells as shown, and which of them the open mod project changes. Added is set for a row
/// the project adds, and then Index points at the game row it's a copy of.
/// </summary>
sealed class GridRow(int index, string[] cells) : INotifyPropertyChanged
{
    public int Index { get; } = index;
    public string[] Cells { get; } = cells;
    public bool[] Changed { get; } = new bool[cells.Length];
    public Mods.RowAddition? Added { get; set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Set(int column, string text, bool changed)
    {
        Cells[column] = text;
        Changed[column] = changed;
        // Cell bindings use paths like Cells[3], and those only wake up when the whole array is reported changed.
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Cells)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Changed)));
    }
}

/// <summary>One line on the Text tab: the language's text as the open mod project has it, next to the English.</summary>
sealed class TextRow(string ns, string key, string english, string text, bool changed, bool added = false) : INotifyPropertyChanged
{
    public string Namespace { get; } = ns;
    public string Key { get; } = key;
    public string English { get; } = english;

    /// <summary>Whether the open project adds this line rather than changing one of the game's.</summary>
    public bool Added { get; } = added;

    // Settable only because the grid's text column is two-way. TextEdited is the one who decides what the project keeps.
    public string Text
    {
        get => text;
        set
        {
            text = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text)));
        }
    }

    public bool Changed
    {
        get => changed;
        set
        {
            changed = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Changed)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>One change in the Mod tab's list. Edit is the ModEdit, TextEdit, RowAddition or AddedText it shows.</summary>
sealed record ChangeRow(string Kind, string What, string? Original, string Value, object Edit);

/// <summary>One value on the Assets tab: its path, the game's value and what the mod makes it, which is the game's when unchanged.</summary>
sealed class AssetRow(string path, string game, string value)
{
    public string Path { get; } = path;
    public string Game { get; } = game;
    public string Value { get; set; } = value;
}

/// <summary>Rows for the lists on the Merge and Installed mods tabs.</summary>
sealed record MergeEntry(int Order, string Name, string Version, int Changes, string Path);

sealed record ClashRow(string Change, string Values, string Winner);

sealed record InstalledRow(string Name, int Files, int Conflicts, int Unused, string BuiltFor);

sealed record ConflictRow(string Asset, string Outcome);

sealed record CultureItem(string Code, string Name);

/// <summary>A saved snapshot in the Game updates tab's version pickers.</summary>
sealed record SnapshotItem(string Name, string Path);

/// <summary>A file in a Seed project, what it becomes and how, on The Seed tab.</summary>
sealed record SeedRow(string File, string Becomes, string What, string Size);

/// <summary>One change on the Game updates tab, with (new) or (removed) where a side has nothing.</summary>
sealed record UpdateRow(string In, string Place, string Row, string Field, string Old, string New);

/// <summary>One place in the Used by list. Source is the TableSource or ScriptSource a double-click opens.</summary>
sealed record UseRow(string In, string Place, string Row, string Field, string Note, object Source);

sealed record StepRow(string Number, string Text, string Then, string Kind, string Settings, string Leads, string Id,
    string? TextKey = null, bool Edited = false, bool Match = false);
