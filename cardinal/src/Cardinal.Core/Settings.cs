using System.Text.Json;
using Microsoft.Win32;

namespace Cardinal;

/// <summary>What Cardinal needs to read a player's own copy of the game, saved in their AppData.</summary>
public sealed class Settings
{
    public string? PaksFolder { get; set; }
    public string? AesKey { get; set; }
    public string? MappingsFile { get; set; }
    public string? OodleFile { get; set; }

    /// <summary>The Unreal Engine 5.3 folder, the UE_5.3 the Epic Games launcher installs. Only The Seed needs it.</summary>
    public string? UnrealFolder { get; set; }

    /// <summary>Blender's blender.exe, which turns VRM models' parts into game meshes. Only vrm hair needs it.</summary>
    public string? BlenderFile { get; set; }

    /// <summary>The game language Cardinal shows the game's text in, as a culture code such as en or ja-JP.</summary>
    public string TextLanguage { get; set; } = Text.GameText.English;

    /// <summary>The mod projects to merge, in order: later ones win where two change the same value.</summary>
    public List<string> MergeProjects { get; set; } = [];

    /// <summary>The Seed project The Seed tab last had open.</summary>
    public string? SeedFolder { get; set; }

    public static string Folder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Cardinal");

    static string FilePath => Path.Combine(Folder, "settings.json");

    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static Settings Load()
    {
        var settings = Read() ?? new Settings();
        settings.PaksFolder ??= FindPaksFolder();
        settings.OodleFile ??= FindOodle();
        settings.UnrealFolder ??= FindUnreal();
        settings.BlenderFile ??= FindBlender();
        settings.MappingsFile = NewerMappings(settings.MappingsFile, settings.PaksFolder);
        return settings;
    }

    // A damaged file gets set aside, never thrown away, and Cardinal starts fresh from the setup screen.
    static Settings? Read()
    {
        if (!File.Exists(FilePath))
            return null;
        try
        {
            return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath));
        }
        catch (JsonException)
        {
            File.Move(FilePath, FilePath + ".damaged", true);
            return null;
        }
    }

    // The Cardinal Mappings companion mod drops a fresh .usmap next to UE4SS after each game update,
    // so a newer one there quietly takes over from whatever was chosen before.
    static string? NewerMappings(string? current, string? paks)
    {
        if (paks is null)
            return current;
        var win64 = Path.GetFullPath(Path.Combine(paks, "..", "..", "Binaries", "Win64"));
        var newest = new[] { win64, Path.Combine(win64, "ue4ss") }
            .Where(Directory.Exists)
            .SelectMany(dir => new DirectoryInfo(dir).EnumerateFiles("*.usmap"))
            .MaxBy(file => file.LastWriteTimeUtc);
        if (newest is null)
            return current;
        if (current is not null && File.Exists(current) && File.GetLastWriteTimeUtc(current) >= newest.LastWriteTimeUtc)
            return current;
        return newest.FullName;
    }

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
    }

    /// <summary>
    /// Returns what's missing or wrong, or nothing when the game can be opened. Without mappings, only what the
    /// registry patch needs: it copies files around and never reads a table.
    /// </summary>
    public IEnumerable<string> Problems(bool mappings = true)
    {
        if (string.IsNullOrWhiteSpace(PaksFolder) || !Directory.Exists(PaksFolder))
            yield return "The game's Paks folder isn't set or doesn't exist.";
        else if (!Directory.EnumerateFiles(PaksFolder, "*.utoc").Any())
            yield return "The Paks folder has no .utoc files. It should be EchoesofAincrad\\Content\\Paks.";
        if (!HasValidKey)
            yield return "The AES key is missing or isn't 64 hex digits (an optional 0x in front is fine).";
        if (mappings && (string.IsNullOrWhiteSpace(MappingsFile) || !File.Exists(MappingsFile)))
            yield return "The mappings (.usmap) file isn't set or doesn't exist. Install Cardinal Mappings with UE4SS and start the game once, and Cardinal finds it by itself.";
        if (string.IsNullOrWhiteSpace(OodleFile) || !File.Exists(OodleFile))
            yield return "The Oodle library isn't set. Choose one, or download it from the setup screen.";
    }

    /// <summary>The key as 0x followed by hex digits, the form CUE4Parse and retoc both take.</summary>
    public string HexKey()
    {
        var key = AesKey!.Trim();
        return key.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? key : "0x" + key;
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasValidKey
    {
        get
        {
            var hex = AesKey?.Trim();
            if (hex is null)
                return false;
            if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                hex = hex[2..];
            return hex.Length == 64 && hex.All(Uri.IsHexDigit);
        }
    }

    // The game could be hiding in any Steam library; libraryfolders.vdf knows which one.
    public static string? FindPaksFolder()
    {
        if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is not string steam)
            return null;
        var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(vdf))
            return null;

        string? library = null;
        foreach (var line in File.ReadLines(vdf))
        {
            var parts = line.Split('"', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(p => p.Length > 0).ToArray();
            if (parts.Length == 2 && parts[0] == "path")
                library = parts[1].Replace(@"\\", @"\");
            else if (parts.Length == 2 && parts[0] == Game.SteamAppId && library is not null)
            {
                var paks = Path.Combine(library, "steamapps", "common", "Echoes of Aincrad", "EchoesofAincrad", "Content", "Paks");
                return Directory.Exists(paks) ? paks : null;
            }
        }
        return null;
    }

    /// <summary>Unreal Engine 5.3 as the Epic Games launcher installed it, the engine version the game is built on.</summary>
    public static string? FindUnreal()
    {
        var list = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Epic", "UnrealEngineLauncher", "LauncherInstalled.dat");
        if (!File.Exists(list))
            return null;
        using var installed = JsonDocument.Parse(File.ReadAllText(list));
        return installed.RootElement.GetProperty("InstallationList").EnumerateArray()
            .Where(app => app.GetProperty("AppName").GetString() == "UE_5.3")
            .Select(app => app.GetProperty("InstallLocation").GetString())
            .FirstOrDefault(Directory.Exists);
    }

    /// <summary>The newest Blender installed the usual way, under Program Files\Blender Foundation.</summary>
    public static string? FindBlender()
    {
        var foundation = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Blender Foundation");
        return Directory.Exists(foundation)
            ? Directory.EnumerateDirectories(foundation)
                .Select(d => (File: Path.Combine(d, "blender.exe"), Version: Version.TryParse(Path.GetFileName(d).Replace("Blender", "").Trim(), out var v) ? v : new Version()))
                .Where(b => File.Exists(b.File)).OrderByDescending(b => b.Version).Select(b => b.File).FirstOrDefault()
            : null;
    }

    /// <summary>Downloads the Oodle library the same way FModel does, from the OodleUE builds on GitHub.</summary>
    public static async Task<string> DownloadOodle()
    {
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, "oodle-data-shared.dll");
        using var client = new HttpClient();
        if (!await CUE4Parse.Compression.OodleHelper.DownloadOodleDllFromOodleUEAsync(client, path))
            throw new SetupException("Downloading Oodle failed. Check the internet connection, or choose an Oodle DLL by hand.");
        return path;
    }

    static string? FindOodle()
    {
        var names = new[] { "oodle-data-shared.dll", "oo2core_9_win64.dll" };
        return new[] { Folder, AppContext.BaseDirectory }
            .SelectMany(dir => names.Select(name => Path.Combine(dir, name)))
            .FirstOrDefault(File.Exists);
    }
}
