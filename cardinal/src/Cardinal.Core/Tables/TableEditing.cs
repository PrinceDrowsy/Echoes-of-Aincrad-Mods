using System.Text;
using Cardinal.Mods;
using Newtonsoft.Json.Linq;
using UAssetAPI.Unversioned;

namespace Cardinal.Tables;

/// <summary>What a table import did: values changed, rows and columns the game doesn't have, and values it couldn't set.</summary>
public sealed record TableImportResult(int Changed, IReadOnlyList<string> Missing, IReadOnlyList<string> Problems);

/// <summary>
/// Reads a table's CSV from export tables back into a project, as the translating round trip does for text. Exports
/// show the unmodded game, so only values that differ from it become changes, and a value left as exported never undoes
/// a change the project already has.
/// </summary>
public static class TableEditing
{
    public static TableImportResult ImportCsv(Game game, Settings settings, ModProject project, TableSource source, string path)
    {
        var target = source.Target ?? throw new EditException($"{source.Id} is read-only.");
        var csv = Export.ReadCsv(File.ReadAllText(path, Encoding.UTF8));
        if (csv.Count == 0 || csv[0][0] != "Key")
            throw new ArgumentException($"{Path.GetFileName(path)} doesn't start with a Key column. Export the table first to get the layout.");

        var table = source.Load(game);
        var columns = table.Columns.ToList();
        var header = csv[0];
        var rows = table.Rows.Select((row, i) => (row.Key, i)).ToDictionary();
        var asset = EditableAsset.Load(settings, new Usmap(settings.MappingsFile!), target.File);
        var changed = 0;
        var missing = header.Skip(1).Where(c => !columns.Contains(c)).Select(c => $"column {c}").ToList();
        var problems = new List<string>();
        foreach (var line in csv.Skip(1))
        {
            if (!rows.TryGetValue(line[0], out var i))
            {
                missing.Add($"row {line[0]}");
                continue;
            }
            for (var c = 1; c < Math.Min(line.Count, header.Count); c++)
            {
                // A text column only shows a text key's English. Text changes live in the Text tab, not here.
                var column = columns.IndexOf(header[c]);
                if (column < 0 || header[c].EndsWith(" (text)") || ModEdit.Same(line[c], table.Cells[i][column]))
                    continue;
                var original = table.Field(i, header[c]) is JValue value ? Table.Cell(value) : null;
                var edit = new ModEdit(source.Id, line[0], header[c], line[c], original);
                if (asset.Check(target, edit) is { } problem)
                {
                    problems.Add($"{line[0]} / {header[c]}: {problem}");
                    continue;
                }
                project.Set(edit);
                changed++;
            }
        }
        return new TableImportResult(changed, missing, problems);
    }
}
