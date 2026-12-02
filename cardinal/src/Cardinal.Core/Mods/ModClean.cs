using Cardinal.Tables;
using Cardinal.Text;
using Newtonsoft.Json.Linq;

namespace Cardinal.Mods;

/// <summary>
/// Finds changes that set a value or a line of text to what the unmodded game already has, the leftovers an update or an
/// import can leave, and sweeps them out, as xEdit's cleaning does. They change nothing in game, but each still drags its
/// game file into the mod, where it can clash with other mods.
/// </summary>
public static class ModClean
{
    public static (List<ModEdit> Edits, List<TextEdit> Text) Redundant(Game game, ModProject project)
    {
        var sources = TableCatalog.Discover(game).ToDictionary(s => s.Id, StringComparer.OrdinalIgnoreCase);
        var tables = new Dictionary<string, Table>();
        var edits = new List<ModEdit>();
        foreach (var edit in project.Edits.Where(e => sources.ContainsKey(e.Table)))
        {
            if (!tables.TryGetValue(edit.Table, out var table))
                tables[edit.Table] = table = sources[edit.Table].Load(game);
            var row = table.Rows.ToList().FindIndex(r => r.Key == edit.Row);
            if (row >= 0 && table.Field(row, edit.Field) is JValue value && ModEdit.Same(edit.Value, Table.Cell(value)))
                edits.Add(edit);
        }

        var languages = new Dictionary<string, Locres>(StringComparer.OrdinalIgnoreCase);
        var text = new List<TextEdit>();
        foreach (var edit in project.TextEdits.Where(e => GameText.Find(game, e.Culture) is not null))
        {
            if (!languages.TryGetValue(edit.Culture, out var language))
                languages[edit.Culture] = language = GameText.Load(game, edit.Culture);
            if (language.Get(edit.Namespace, edit.Key) == edit.Value)
                text.Add(edit);
        }
        return (edits, text);
    }

    /// <summary>Removes the redundant changes from the project and returns how many there were.</summary>
    public static int Clean(Game game, ModProject project)
    {
        var (edits, text) = Redundant(game, project);
        foreach (var edit in edits)
            project.Remove(edit.Table, edit.Row, edit.Field);
        foreach (var edit in text)
            project.RemoveText(edit.Culture, edit.Namespace, edit.Key);
        return edits.Count + text.Count;
    }
}
