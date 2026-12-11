using Cardinal.Text;
using CUE4Parse.Compression;
using CUE4Parse.Encryption.Aes;
using CUE4Parse.FileProvider;
using CUE4Parse.MappingsProvider.Usmap;
using CUE4Parse.UE4.Assets;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Objects.Core.Misc;
using CUE4Parse.UE4.Versions;

namespace Cardinal;

public class SetupException(string message) : Exception(message);

/// <summary>The player's own game files, opened read-only through CUE4Parse.</summary>
public sealed partial class Game : IDisposable
{
    public const string SteamAppId = "2244210";
    public const string ContentRoot = "EchoesofAincrad/Content/";
    // Home to nearly every text key in the game. In the .locres files, its namespace is simply its own name.
    public const string TextNamespace = "ST_GeneralLocalizeList";
    public const string TextTablePath = ContentRoot + "ROD/DataAssets/StringTable/ST_GeneralLocalizeList.uasset";

    public DefaultFileProvider Provider { get; }
    // The main string table's keys and their English, which shows wherever a language has no line of its own.
    readonly Dictionary<string, string> sourceText;
    readonly Locres english;
    readonly Locres language;

    /// <summary>The culture Text shows the game's text in: the setting's, or English when the game has no text for it.</summary>
    public string Language { get; }

    Game(DefaultFileProvider provider, Dictionary<string, string> sourceText, Locres english, Locres language, string culture)
    {
        Provider = provider;
        this.sourceText = sourceText;
        this.english = english;
        this.language = language;
        Language = culture;
    }

    /// <summary>
    /// Opens the unmodded game by default. With installed mods included, files in Paks\~mods override the
    /// originals as they do in game: lovely for poking around, but never what an edit should start from.
    /// </summary>
    public static Game Open(Settings settings, bool withMods = false, string? mod = null)
    {
        var provider = Mount(settings, withMods, mod: mod);
        var source = provider.LoadPackageObject<CUE4Parse.UE4.Assets.Exports.Internationalization.UStringTable>(ObjectPath(TextTablePath))
            .StringTable.KeysToEntries.ToDictionary(e => e.Key, e => e.Value);
        // Only the copy the game really loads. CUE4Parse's LoadLocalization merges every copy, and the game's own can beat a mod's.
        var english = Locres.Read(provider.SaveAsset(GameText.FilePath(GameText.English)));
        var culture = provider.Files.ContainsKey(GameText.FilePath(settings.TextLanguage)) ? settings.TextLanguage : GameText.English;
        var language = culture == GameText.English ? english : Locres.Read(provider.SaveAsset(GameText.FilePath(culture)));
        return new Game(provider, source, english, language, culture);
    }

    /// <summary>
    /// Mounts the game's containers, and with withMods everything under Paks too, without reading any text. Without
    /// mappings the files can be copied but no table or asset can be read. A mod folder goes on top as if it were the
    /// only mod installed, wherever it sits on disk.
    /// </summary>
    public static DefaultFileProvider Mount(Settings settings, bool withMods, bool mappings = true, string? mod = null)
    {
        var problems = settings.Problems(mappings).ToList();
        if (problems.Count > 0)
            throw new SetupException(string.Join(Environment.NewLine, problems));

        OodleHelper.Initialize(settings.OodleFile);
        var provider = new DefaultFileProvider(settings.PaksFolder!,
            withMods ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly,
            new VersionContainer(EGame.GAME_UE5_3));
        if (mappings)
            provider.MappingsContainer = new FileUsmapTypeMappingsProvider(settings.MappingsFile!);
        provider.Initialize();
        if (mod is not null)
            foreach (var container in Containers(mod))
                provider.RegisterVfs(container);
        provider.SubmitKey(new FGuid(), new FAesKey(settings.HexKey()));
        provider.PostMount();

        if (!provider.Files.ContainsKey(TextTablePath))
        {
            provider.Dispose();
            throw new SetupException("The game files didn't open. Check that the AES key matches this version of the game.");
        }
        return provider;
    }

    /// <summary>A mod folder's .pak and .utoc files, in any subfolder, since mods often split into optional pieces.</summary>
    public static IEnumerable<string> Containers(string mod) =>
        Directory.EnumerateFiles(mod, "*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".pak", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".utoc", StringComparison.OrdinalIgnoreCase));

    // CUE4Parse is picky: Folder/Name.Name, not a file name with its extension.
    static string ObjectPath(string file)
    {
        var path = file[..file.LastIndexOf('.')];
        return $"{path}.{Path.GetFileName(path)}";
    }

    /// <summary>
    /// The text for one of the game's text keys, such as ItemName_Material_1, in Language. A line that language lacks
    /// shows in English, as it does in game, and names like {Rep_ItemName_WMA_2} are filled in as the game fills them.
    /// </summary>
    public string? Text(string? key) =>
        key is not null && sourceText.TryGetValue(key, out var source)
            ? Replacement().Replace(language.Get(TextNamespace, key) ?? english.Get(TextNamespace, key) ?? source,
                m => Text(m.Groups[1].Value) ?? m.Value)
            : null;

    [System.Text.RegularExpressions.GeneratedRegex(@"\{Rep_([A-Za-z0-9_]+)\}")]
    private static partial System.Text.RegularExpressions.Regex Replacement();

    public bool HasText(string key) => sourceText.ContainsKey(key);

    /// <summary>Every key in the main string table.</summary>
    public IEnumerable<string> TextKeys => sourceText.Keys;

    /// <summary>A main string table key's own English, before any language's line replaces it.</summary>
    public string? SourceText(string key) => sourceText.GetValueOrDefault(key);

    // One file can show up several times, from containers that ship it again or spell a folder in another case.
    // Paths load case-insensitively, so every spelling opens the same file. Same file, many outfits ( ˘ω˘ )
    public IEnumerable<string> FindFiles(string folder, string extension) =>
        Provider.Files.Keys
            .Where(path => path.StartsWith(ContentRoot + folder, StringComparison.OrdinalIgnoreCase)
                           && path.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The string table whose namespace is ns, or null. Each table is named after its namespace, wherever it sits:
    /// the main one at the top, every scene's own in StringTable/Event.
    /// </summary>
    public string? StringTablePath(string ns) =>
        FindFiles("ROD/DataAssets/StringTable/", ".uasset")
            .FirstOrDefault(path => Path.GetFileNameWithoutExtension(path).Equals(ns, StringComparison.OrdinalIgnoreCase));

    public IPackage Package(string path) => Provider.LoadPackage(path);

    // Built the first time a path misses, which is rare enough that most runs never pay for it.
    Dictionary<string, string>? spellings;

    /// <summary>
    /// A file path as the game's files spell it. Tables don't always match their case (Cos_00 for CoS_00), and lookups
    /// here care, so a path that misses is matched again ignoring case.
    /// </summary>
    public string Spelling(string path)
    {
        if (Provider.Files.ContainsKey(path))
            return path;
        spellings ??= Provider.Files.Keys.DistinctBy(k => k, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(k => k, StringComparer.OrdinalIgnoreCase);
        return spellings.GetValueOrDefault(path, path);
    }

    public T Load<T>(string path) where T : UObject => Provider.LoadPackageObject<T>(ObjectPath(path));

    public void Dispose() => Provider.Dispose();
}
