using System.Globalization;
using System.Text;
using Cardinal.Maps;
using Cardinal.Tables;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace Cardinal;

public sealed record TableResult(string Id, string Group, string Name, string Source, int Rows, string? Error);

/// <summary>Writes tables and maps as JSON and CSV. The README documents these field names and people's scripts lean on them, so hands off.</summary>
public static class Export
{
    public const int FormatVersion = 1;

    static readonly JsonSerializer Json = JsonSerializer.Create(new JsonSerializerSettings
    {
        ContractResolver = new CamelCasePropertyNamesContractResolver(),
        Formatting = Formatting.Indented,
    });

    public static void Table(Table table, string folder, string fileName)
    {
        Directory.CreateDirectory(folder);
        var json = new JObject
        {
            ["formatVersion"] = FormatVersion,
            ["table"] = table.Name,
            ["source"] = table.Source,
            ["rows"] = new JArray(table.Rows.Select(r => new JObject
            {
                ["key"] = r.Key,
                ["fields"] = r.Fields,
                ["text"] = JObject.FromObject(r.Text),
            })),
        };
        File.WriteAllText(Path.Combine(folder, fileName + ".json"), json.ToString(Formatting.Indented));
        WriteCsv(Path.Combine(folder, fileName + ".csv"), table.Columns, table.Cells);
    }

    public static void Map(FloorMap map, IReadOnlyList<MapMarker> markers, string folder)
    {
        Directory.CreateDirectory(folder);
        var json = new JObject
        {
            ["formatVersion"] = FormatVersion,
            ["floor"] = map.Id,
            ["map"] = map.MapPath,
            ["layers"] = JArray.FromObject(map.Layers, Json),
            ["cells"] = JArray.FromObject(map.Cells, Json),
            ["markers"] = JArray.FromObject(markers, Json),
        };
        File.WriteAllText(Path.Combine(folder, $"{map.Id}.json"), json.ToString(Formatting.Indented));

        WriteCsv(Path.Combine(folder, $"{map.Id}-cells.csv"),
            ["package", "grid", "level", "x", "y", "centerX", "centerY", "centerZ", "size",
             "contentMinX", "contentMinY", "contentMinZ", "contentMaxX", "contentMaxY", "contentMaxZ", "layers"],
            map.Cells.Select(c => new[]
            {
                c.Package, c.Grid, Num(c.Level), Num(c.X), Num(c.Y), Num(c.Center.X), Num(c.Center.Y), Num(c.Center.Z), Num(c.Size),
                Num(c.ContentBounds?.Min.X), Num(c.ContentBounds?.Min.Y), Num(c.ContentBounds?.Min.Z),
                Num(c.ContentBounds?.Max.X), Num(c.ContentBounds?.Max.Y), Num(c.ContentBounds?.Max.Z),
                string.Join(";", c.Layers),
            }).ToList());

        WriteCsv(Path.Combine(folder, $"{map.Id}-markers.csv"),
            ["layer", "cell", "kind", "label", "x", "y", "z", "yaw", "radiusMeters"],
            markers.Select(m => new[]
            {
                m.Layer, m.Cell, m.Kind, m.Label, Num(m.Location.X), Num(m.Location.Y), Num(m.Location.Z), Num(m.Yaw), Num(m.RadiusMeters),
            }).ToList());
    }

    /// <summary>Exports each table to folder/Group/Name.json and .csv, plus an index. A table that fails is listed with its error.</summary>
    public static IReadOnlyList<TableResult> Tables(Game game, IEnumerable<TableSource> sources, string folder, Action<string>? progress = null)
    {
        var results = new List<TableResult>();
        foreach (var source in sources)
        {
            progress?.Invoke(source.Id);
            try
            {
                var table = source.Load(game);
                Table(table, Path.Combine(folder, source.Group), source.Name);
                results.Add(new TableResult(source.Id, source.Group, source.Name, source.Source, table.Rows.Count, null));
            }
            catch (Exception e) when (e is not IOException and not UnauthorizedAccessException)
            {
                results.Add(new TableResult(source.Id, source.Group, source.Name, source.Source, 0, e.Message));
            }
        }
        var index = new JObject
        {
            ["formatVersion"] = FormatVersion,
            ["tables"] = JArray.FromObject(results, Json),
        };
        File.WriteAllText(Path.Combine(folder, "tables.json"), index.ToString(Formatting.Indented));
        return results;
    }

    public sealed record SkillResult(string Id, string Weapon, string Name, int Male, int Female, int Missing, string? Error);

    /// <summary>
    /// Exports each of the hero's actions to folder/Weapon/Id.json, plus an index. One that fails is listed with its
    /// error, except a missing native decoder, which would fail every one of them the same way.
    /// </summary>
    public static IReadOnlyList<SkillResult> Skills(Game game, Func<Skills.SkillRow, bool> wanted, string folder, Action<string>? progress = null)
    {
        var actions = new Skills.SkillActions(game);
        var results = new List<SkillResult>();
        foreach (var row in actions.List().Where(wanted))
        {
            progress?.Invoke($"{row.Weapon}/{row.Id}");
            try
            {
                var action = actions.Load(row);
                var json = JObject.FromObject(action, Json);
                json.AddFirst(new JProperty("formatVersion", FormatVersion));
                Directory.CreateDirectory(Path.Combine(folder, row.Weapon));
                File.WriteAllText(Path.Combine(folder, row.Weapon, row.Id + ".json"), json.ToString(Formatting.Indented));
                results.Add(new SkillResult(row.Id, row.Weapon, action.Name, action.Male.Count, action.Female.Count, action.Missing.Count, null));
            }
            catch (Exception e) when (e is not (IOException or UnauthorizedAccessException or SetupException))
            {
                results.Add(new SkillResult(row.Id, row.Weapon, "", 0, 0, 0, e.Message));
            }
        }
        var index = new JObject
        {
            ["formatVersion"] = FormatVersion,
            ["skills"] = JArray.FromObject(results, Json),
        };
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "skills.json"), index.ToString(Formatting.Indented));
        return results;
    }

    /// <summary>Exports a floor's layout with the markers from all its developer layers.</summary>
    public static FloorMap Floor(Game game, string floor, string folder)
    {
        var map = FloorMap.Load(game, floor);
        var markers = map.Layers.Where(l => l.Developer && l.CellCount > 0)
            .SelectMany(l => map.LoadMarkers(game, l.Name))
            .ToList();
        Map(map, markers, folder);
        return map;
    }

    static string Num(double? value) => value?.ToString("0.###", CultureInfo.InvariantCulture) ?? "";

    /// <summary>A game update report as CSV: in, place, row, field, old and new, with an empty old for something added.</summary>
    public static void Changes(IReadOnlyList<GameChange> changes, string path) =>
        WriteCsv(path, ["in", "place", "row", "field", "old", "new"],
            changes.Select(c => new[] { c.In, c.Place, c.Row, c.Field, c.Old ?? "", c.New ?? "" }).ToList());

    internal static void WriteCsv(string path, IReadOnlyList<string> columns, IReadOnlyList<string[]> rows)
    {
        var csv = new StringBuilder();
        csv.AppendLine(string.Join(",", columns.Select(Quote)));
        foreach (var row in rows)
            csv.AppendLine(string.Join(",", row.Select(Quote)));
        // The BOM is there for Excel, which otherwise guesses the PC's code page and mangles anything that isn't ASCII.
        File.WriteAllText(path, csv.ToString(), new UTF8Encoding(true));
    }

    // RFC 4180: commas separate fields, quotes wrap fields holding commas, quotes or line breaks, and "" is a quote.
    internal static List<List<string>> ReadCsv(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c != '"')
                    field.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"')
                    field.Append(text[++i]);
                else
                    quoted = false;
            }
            else if (c == '"')
                quoted = true;
            else if (c == ',')
            {
                row.Add(field.ToString());
                field.Clear();
            }
            else if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                    i++;
                row.Add(field.ToString());
                field.Clear();
                rows.Add(row);
                row = [];
            }
            else
                field.Append(c);
        }
        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            rows.Add(row);
        }
        return rows;
    }

    static string Quote(string value) =>
        value.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
}
