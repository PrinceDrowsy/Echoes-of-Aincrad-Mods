using System.IO.Compression;
using System.Text.RegularExpressions;
using Cardinal.Tables;
using Cardinal.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Cardinal;

/// <summary>
/// One difference between two versions of the game. In is "Table" or "Text". For a table, Place is its id, Row the
/// row's key and Field the value's path, written as project edits write it; for text, Place is the language, Row the
/// namespace and Field the key. Old is null for something new and New null for something removed; a whole row or
/// table added or removed has an empty Field, or an empty Row too.
/// </summary>
public sealed record GameChange(string In, string Place, string Row, string Field, string? Old, string? New);

/// <summary>
/// Every table value and line of text in one version of the game, saved so a later version can be compared with it
/// after an update replaces the files. Values are kept as the tables show them, one per field path.
/// </summary>
public sealed partial class Snapshot
{
    public const int FormatVersion = 1;

    /// <summary>The game version it was taken from: its Steam build, when the game came from Steam.</summary>
    public string Version { get; init; } = "";
    public DateTime Taken { get; init; }

    /// <summary>Table id, then row key, then field path, then the value.</summary>
    public Dictionary<string, Dictionary<string, Dictionary<string, string>>> Tables { get; init; } = [];

    /// <summary>Language, then namespace, then key, then the line.</summary>
    public Dictionary<string, Dictionary<string, Dictionary<string, string>>> Text { get; init; } = [];

    /// <summary>Where the window keeps a snapshot of each game version it opens, named after the version.</summary>
    public static string Folder { get; } = Path.Combine(Settings.Folder, "snapshots");

    /// <summary>The snapshots in Folder, newest first.</summary>
    public static IReadOnlyList<string> Saved() =>
        Directory.Exists(Folder)
            ? new DirectoryInfo(Folder).GetFiles("*.json.gz").OrderByDescending(f => f.LastWriteTimeUtc).Select(f => f.FullName).ToList()
            : [];

    /// <summary>
    /// Saves a snapshot of the game in Folder unless its version has one already, so an update can be compared with the
    /// version before it, no remembering required. Returns whether it saved one; a copy of the game that
    /// doesn't say its version gets none, since a new version couldn't be told from it.
    /// </summary>
    public static bool SaveOnce(Game game, Settings settings)
    {
        var version = GameVersion(settings);
        var path = PathFor(version);
        if (version == "unknown" || File.Exists(path))
            return false;
        Directory.CreateDirectory(Folder);
        Take(game, settings).Save(path);
        return true;
    }

    /// <summary>Where SaveOnce keeps the snapshot of a version, whether or not there is one yet.</summary>
    public static string PathFor(string version) => Path.Combine(Folder, version + ".json.gz");

    /// <summary>A snapshot of the game as opened. With installed mods, its version says so, since it isn't the game's alone.</summary>
    public static Snapshot Take(Game game, Settings settings, bool withMods = false)
    {
        var snapshot = new Snapshot { Version = GameVersion(settings) + (withMods ? " with installed mods" : ""), Taken = DateTime.Now };
        foreach (var source in TableCatalog.Discover(game))
        {
            snapshot.Tables[source.Id] = source.Load(game).Rows.ToDictionary(r => r.Key, r => Flatten(r.Fields));
        }
        foreach (var culture in GameText.Cultures(game))
        {
            snapshot.Text[culture] = GameText.Load(game, culture).Lines
                .GroupBy(l => l.Namespace)
                .ToDictionary(g => g.Key, g => g.ToDictionary(l => l.Key, l => l.Text));
        }
        return snapshot;
    }

    /// <summary>"Steam build 25189403" from the Steam library's record of the game, or "unknown" for other copies.</summary>
    public const string UnknownVersion = "unknown";

    public static string GameVersion(Settings settings)
    {
        // Paks is steamapps/common/Echoes of Aincrad/EchoesofAincrad/Content/Paks.
        var manifest = Path.Combine(settings.PaksFolder!, "..", "..", "..", "..", "..", $"appmanifest_{Game.SteamAppId}.acf");
        return File.Exists(manifest) && BuildId().Match(File.ReadAllText(manifest)) is { Success: true } build
            ? $"Steam build {build.Groups[1].Value}"
            : UnknownVersion;
    }

    [GeneratedRegex("\"buildid\"\\s+\"(\\d+)\"")]
    private static partial Regex BuildId();

    public void Save(string path)
    {
        using var file = new GZipStream(File.Create(path), CompressionLevel.SmallestSize);
        using var writer = new JsonTextWriter(new StreamWriter(file));
        var json = JObject.FromObject(this);
        json.AddFirst(new JProperty("formatVersion", FormatVersion));
        json.WriteTo(writer);
    }

    public static Snapshot Load(string path)
    {
        using var file = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
        using var reader = new JsonTextReader(new StreamReader(file));
        var json = JObject.Load(reader);
        if ((int?)json["formatVersion"] is not FormatVersion)
            throw new InvalidDataException($"{Path.GetFileName(path)} isn't a snapshot this version of Cardinal can read.");
        return json.ToObject<Snapshot>()!;
    }

    /// <summary>Everything that differs between this older snapshot and a newer one, tables first, in a stable order.</summary>
    public IReadOnlyList<GameChange> Compare(Snapshot newer)
    {
        var changes = new List<GameChange>();
        Compare("Table", Tables, newer.Tables, changes);
        Compare("Text", Text, newer.Text, changes);
        return changes;
    }

    static void Compare(string kind, Dictionary<string, Dictionary<string, Dictionary<string, string>>> old,
        Dictionary<string, Dictionary<string, Dictionary<string, string>>> now, List<GameChange> changes)
    {
        foreach (var place in Keys(old, now))
        {
            if (!now.TryGetValue(place, out var nowRows) || !old.TryGetValue(place, out var oldRows))
            {
                changes.Add(new GameChange(kind, place, "", "", nowRows is null ? "" : null, nowRows is null ? null : ""));
                continue;
            }
            foreach (var row in Keys(oldRows, nowRows))
            {
                if (!nowRows.TryGetValue(row, out var nowFields) || !oldRows.TryGetValue(row, out var oldFields))
                {
                    changes.Add(new GameChange(kind, place, row, "", nowFields is null ? "" : null, nowFields is null ? null : ""));
                    continue;
                }
                foreach (var field in Keys(oldFields, nowFields))
                {
                    var (was, @is) = (oldFields.GetValueOrDefault(field), nowFields.GetValueOrDefault(field));
                    if (was != @is)
                        changes.Add(new GameChange(kind, place, row, field, was, @is));
                }
            }
        }
    }

    static IEnumerable<string> Keys<T>(Dictionary<string, T> old, Dictionary<string, T> now) =>
        old.Keys.Union(now.Keys).Order(StringComparer.Ordinal);

    // An asset reference glued back into one value, the way Flatten with asEdits keeps it, so a saved snapshot compares
    // with the game as an edit sees it. Both halves have to be the reference's only fields, as Table.Reference wants.
    internal static Dictionary<string, string> AsEdits(Dictionary<string, string> values)
    {
        var joined = new Dictionary<string, string>(values);
        foreach (var (path, value) in values)
        {
            var dot = path.LastIndexOf('.');
            var name = path[(dot + 1)..];
            if (dot < 0 || name is not ("ObjectPath" or "AssetPathName"))
                continue;
            var parent = path[..dot];
            var parts = values.Keys.Where(k => k.StartsWith(parent + ".")).ToList();
            if (parts.Count != 2 || name == "AssetPathName" && !parts.Contains(parent + ".SubPathString"))
                continue;
            parts.ForEach(part => joined.Remove(part));
            joined[parent] = value;
        }
        return joined;
    }

    // Each value at its own path, as in RecipeItems[1].ItemId; an empty list or struct stays in, so emptying one still shows up.
    // Snapshots split an asset reference into its two parts, and saved ones depend on that; asEdits keeps it whole, at the
    // path an edit sets it by.
    internal static Dictionary<string, string> Flatten(JObject fields, bool asEdits = false)
    {
        var values = new Dictionary<string, string>();
        void Walk(JToken token, string path)
        {
            switch (token)
            {
                case JObject reference when asEdits && Table.Reference(reference) is { } target:
                    values[path] = target;
                    break;
                case JObject { Count: > 0 } obj:
                    foreach (var (name, child) in obj)
                        Walk(child!, path.Length == 0 ? name : $"{path}.{name}");
                    break;
                case JArray { Count: > 0 } array:
                    for (var i = 0; i < array.Count; i++)
                        Walk(array[i], $"{path}[{i}]");
                    break;
                case JArray:
                    values[path] = "[]";
                    break;
                case JObject:
                    values[path] = "{}";
                    break;
                default:
                    values[path] = Table.Cell(token);
                    break;
            }
        }
        Walk(fields, "");
        return values;
    }
}
