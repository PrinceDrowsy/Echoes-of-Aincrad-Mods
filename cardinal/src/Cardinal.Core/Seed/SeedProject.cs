using System.Text.Json;
using Cardinal.Mods;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.Texture;
using CUE4Parse.UE4.Objects.UObject;

namespace Cardinal.Seed;

/// <summary>
/// An image in a Seed project, the texture it becomes, and the settings the import copies: the replaced texture's, or for
/// a new texture, those of the game texture it's Like.
/// </summary>
public sealed record SeedTexture(string File, string Package, string Compression, string Group, bool Srgb, bool Mips, int Width, int Height, string? Like = null);

/// <summary>What a Seed build made, and notes for the modder, such as an image whose size differs from the game's.</summary>
public sealed record SeedBuild(IReadOnlyList<string> Files, IReadOnlyList<string> Notes);

/// <summary>
/// The Seed: a little Unreal Engine 5.3 project dressed up as the game, which Cardinal drives to cook what only the
/// editor can make. So far it makes textures: each image in Textures sits at its texture's path, replacing the game's own
/// there or making a new one, gets imported with the right settings, and is cooked and packed into a mod. The stock 5.3 editor's cooked files load
/// in the game just fine, and naming the project after the game makes them land at the game's own paths ٩(◕‿◕)۶
/// </summary>
public static class SeedProject
{
    const string Name = "EchoesofAincrad";
    public const string TexturesFolder = "Textures";
    static readonly string[] Images = [".png", ".jpg", ".jpeg", ".tga", ".bmp"];

    public static bool IsProject(string folder) => File.Exists(Path.Combine(folder, Name + ".uproject"));

    public static void Create(string folder)
    {
        var project = Path.Combine(folder, Name + ".uproject");
        if (IsProject(folder))
            throw new IOException($"{folder} already has a Seed project.");
        Directory.CreateDirectory(Path.Combine(folder, "Config"));
        Directory.CreateDirectory(Path.Combine(folder, TexturesFolder));
        File.WriteAllText(project, ProjectFile);
        File.WriteAllText(Path.Combine(folder, "Config", "DefaultGame.ini"), GameConfig);
        File.WriteAllText(Path.Combine(folder, "Read me.txt"), ReadMe);
    }

    /// <summary>The project's images and the textures they become. Throws EditException for one Cardinal can't place.</summary>
    public static IReadOnlyList<SeedTexture> Textures(Game game, string folder)
    {
        var root = Path.Combine(folder, TexturesFolder);
        if (!Directory.Exists(root))
            return [];
        var textures = new List<SeedTexture>();
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                     .Where(f => Images.Contains(Path.GetExtension(f).ToLowerInvariant())).Order(StringComparer.OrdinalIgnoreCase))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            relative = relative[..relative.LastIndexOf('.')];
            var package = "/Game/" + relative;
            var like = game.Provider.Files.ContainsKey(AssetCopier.File(package)) ? null
                : Like(game, package) ?? throw new EditException(
                    $"{TexturesFolder}/{relative} isn't a texture in the game, and nothing in its folder is named like it. A new texture goes " +
                    "next to the game's own of its kind and is numbered like them, so it can copy their settings: " +
                    $"{TexturesFolder}/ROD/DataAssets/Items/Textures/Thumbnails/WMA/T_Item_Thumbnail_WMA44.png takes T_Item_Thumbnail_WMA1's.");
            var source = like ?? package;
            if (game.Load<UObject>(AssetCopier.File(source)) is not UTexture2D texture)
                throw new EditException($"{source} isn't a texture.");
            if (texture.GetOrDefault<bool>("VirtualTextureStreaming"))
                throw new EditException($"{source} is a virtual texture, which The Seed can't make yet.");
            textures.Add(new SeedTexture(file, package, Setting(texture, "CompressionSettings", "TC_Default"),
                Setting(texture, "LODGroup", "TEXTUREGROUP_World"), texture.GetOrDefault("SRGB", true),
                texture.PlatformData.Mips.Length > 1, texture.PlatformData.SizeX, texture.PlatformData.SizeY, like));
        }
        return textures;
    }

    // A new texture borrows its settings from its siblings: same folder, same name up to the number, so T_Item_Thumbnail_WMA44
    // copies T_Item_Thumbnail_WMA1 and T_Item_Thumbnail_S_WMA44 copies the small T_Item_Thumbnail_S_WMA1. I take the
    // lowest number, so the pick never wobbles between builds.
    static string? Like(Game game, string package)
    {
        var slash = package.LastIndexOf('/');
        var stem = package[(slash + 1)..].TrimEnd("0123456789".ToCharArray());
        if (stem.Length == package.Length - slash - 1)
            return null;
        var folder = AssetCopier.File(package)[..(AssetCopier.File(package).LastIndexOf('/') + 1)];
        return game.Provider.Files.Keys
            .Where(k => k.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && k.EndsWith(".uasset", StringComparison.OrdinalIgnoreCase))
            .Select(k => k[folder.Length..^".uasset".Length])
            .Where(n => n.StartsWith(stem, StringComparison.OrdinalIgnoreCase) && n.Length > stem.Length && n[stem.Length..].All(char.IsAsciiDigit))
            .OrderBy(n => long.Parse(n[stem.Length..]))
            .Select(n => package[..(slash + 1)] + n)
            .FirstOrDefault();
    }

    // Settings left at their default aren't stored at all, so the engine's default fills in.
    static string Setting(UObject texture, string name, string fallback) =>
        texture.GetOrDefault<FName>(name) is { IsNone: false } value ? value.Text[(value.Text.LastIndexOf(':') + 1)..] : fallback;

    public static SeedBuild Build(Game game, Settings settings, string folder, string output)
    {
        var project = Path.Combine(folder, Name + ".uproject");
        if (!IsProject(folder))
            throw new EditException($"{folder} isn't a Seed project. Make one with seed new, or New project on The Seed tab.");
        var textures = Textures(game, folder);
        if (textures.Count == 0)
            throw new EditException($"There are no images in {Path.Combine(folder, TexturesFolder)} to build.");
        var editor = Editor(settings);

        var work = Path.Combine(folder, "Saved", "Seed");
        Directory.CreateDirectory(work);
        File.WriteAllText(Path.Combine(work, "job.json"), JsonSerializer.Serialize(textures));
        File.WriteAllText(Path.Combine(work, "import.py"), ImportScript);
        var result = Path.Combine(work, "result.json");
        File.Delete(result);
        Unreal(editor, project, "-run=pythonscript", "-script=" + Path.Combine(work, "import.py"));
        if (!File.Exists(result))
            throw new IOException("Unreal didn't finish importing the images. Its log is in the project's Saved/Logs folder.");
        var notes = JsonSerializer.Deserialize<List<SeedTexture>>(File.ReadAllText(result))!
            .Join(textures, i => i.Package, t => t.Package, (i, t) => (i, t))
            .Where(p => (p.i.Width, p.i.Height) != (p.t.Width, p.t.Height))
            .Select(p => (p.t.Like is null ? $"{p.t.Package} is {p.t.Width}x{p.t.Height} in the game" : $"{p.t.Like}, which {p.t.Package} is like, is {p.t.Width}x{p.t.Height}")
                         + $" but the image is {p.i.Width}x{p.i.Height}. It's used as it is, but the game may stretch or crop it, so an image of the same size is safest.")
            .ToList();

        Unreal(editor, project, "-run=cook", "-targetplatform=Windows", "-unversioned");
        var cooked = Path.Combine(folder, "Saved", "Cooked", "Windows", Name, "Content");
        var stage = EditableAsset.WorkFolder();
        try
        {
            foreach (var texture in textures)
            {
                var relative = texture.Package["/Game/".Length..];
                var from = Path.Combine(cooked, Path.GetDirectoryName(relative)!);
                var to = Path.Combine(stage, Name, "Content", Path.GetDirectoryName(relative)!);
                var files = Directory.Exists(from) ? Directory.GetFiles(from, Path.GetFileName(relative) + ".*") : [];
                if (files.Length == 0)
                    throw new IOException($"Unreal didn't cook {texture.Package}. Its log is in the project's Saved/Logs folder.");
                Directory.CreateDirectory(to);
                foreach (var file in files)
                    File.Copy(file, Path.Combine(to, Path.GetFileName(file)), true);
            }
            return new SeedBuild(Retoc.Pack(stage, output, Mod(folder).FileName()), notes);
        }
        finally
        {
            Directory.Delete(stage, true);
        }
    }

    /// <summary>Builds straight into ~mods, as a mod project installs, named after the project's folder.</summary>
    public static SeedBuild Install(Game game, Settings settings, string folder, bool overwrite)
    {
        IReadOnlyList<string> notes = [];
        var files = ModBuilder.Install(settings, Mod(folder), overwrite, stage =>
        {
            var build = Build(game, settings, folder, stage);
            notes = build.Notes;
            return build.Files;
        });
        return new SeedBuild(files, notes);
    }

    /// <summary>The mod a project builds, named after its folder, for checking what's already installed.</summary>
    public static ModProject Mod(string folder) => new() { Name = new DirectoryInfo(folder).Name };

    public const string UnrealMissing = "The Seed needs Unreal Engine 5.3, which is free: in the Epic Games launcher, open Unreal Engine, " +
                                        "then Library, and add version 5.3. Cardinal finds it by itself once it's installed, or give its folder " +
                                        "with setup --unreal or Choose Unreal folder on The Seed tab.";

    /// <summary>The command-line editor in the chosen Unreal folder, or null when there isn't one.</summary>
    public static string? EditorFile(Settings settings) =>
        settings.UnrealFolder is { } engine && Path.Combine(engine, "Engine", "Binaries", "Win64", "UnrealEditor-Cmd.exe") is var editor
        && File.Exists(editor)
            ? editor
            : null;

    static string Editor(Settings settings) => EditorFile(settings) ?? throw new SetupException(UnrealMissing);

    static void Unreal(string editor, string project, params string[] arguments)
    {
        var (ok, output) = Tools.RunFile(editor, [project, .. arguments, "-unattended", "-nop4", "-nosplash", "-NullRHI"]);
        if (!ok)
            throw new IOException("Unreal stopped with an error. " + string.Join(Environment.NewLine,
                output.Split('\n').Where(l => l.Contains("Error:")).TakeLast(10).Select(l => l.Trim())));
    }

    const string ProjectFile = """
        {
        	"FileVersion": 3,
        	"EngineAssociation": "5.3",
        	"Description": "The Seed: Cardinal's Unreal project for Echoes of Aincrad mods.",
        	"Plugins": [
        		{ "Name": "PythonScriptPlugin", "Enabled": true },
        		{ "Name": "EditorScriptingUtilities", "Enabled": true }
        	]
        }
        """;

    const string GameConfig = """
        [/Script/EngineSettings.GeneralProjectSettings]
        ProjectName=EchoesofAincrad

        [/Script/UnrealEd.ProjectPackagingSettings]
        +DirectoriesToAlwaysCook=(Path="/Game/ROD")
        """;

    const string ReadMe = """
        The Seed, Cardinal's Unreal project for Echoes of Aincrad mods.

        Put each image in the Textures folder at the path of the game texture it replaces, named like it. For example,
        Iron Ingot's icon is /Game/ROD/DataAssets/Items/Textures/T_Item_M1 in the game (the ThumbnailTexture column of
        Items/MaterialItem in Cardinal shows it), so its new image goes at:

            Textures/ROD/DataAssets/Items/Textures/T_Item_M1.png

        PNG, JPG, TGA and BMP all work. Use the same size as the original where you can.

        A texture of its own, such as an icon for a new item, goes in the same folder as the game's textures of that
        kind, numbered like them, and takes their settings. For example, this makes a new mace icon set up like
        T_Item_Thumbnail_WMA1:

            Textures/ROD/DataAssets/Items/Textures/Thumbnails/WMA/T_Item_Thumbnail_WMA44.png

        Then point the item at it in Cardinal: for a mace, the ThumbnailTexture column of its row in Other/DT_MaceThumbnail.

        Then build the mod:

            Cardinal.exe seed build "this folder" --install

        Cardinal reads the original textures' settings from your game, imports your images to match, cooks them with
        Unreal Engine 5.3 and installs the mod, named after this folder. You don't need to open Unreal yourself.
        """;

    // Runs inside the Unreal editor. The import shrugs off destination_name and names the asset after the image file,
    // which is why images have to be named like the textures they replace. Stubborn, but predictable.
    const string ImportScript = """
        import json
        import unreal

        work = unreal.Paths.project_saved_dir() + "Seed/"

        # The game spells settings the way C++ does (TC_EditorIcon), but Unreal's Python insists on TC_EDITOR_ICON,
        # so names match ignoring case and underscores and both sides stay happy.
        def member(kind, name):
            key = name.replace("_", "").upper()
            return next(getattr(kind, m) for m in dir(kind) if m.replace("_", "").upper() == key)

        tools = unreal.AssetToolsHelpers.get_asset_tools()
        imported = []
        for texture in json.load(open(work + "job.json", encoding="utf-8")):
            folder, name = texture["Package"].rsplit("/", 1)
            task = unreal.AssetImportTask()
            task.filename = texture["File"]
            task.destination_path = folder
            task.replace_existing = True
            task.automated = True
            task.save = True
            tools.import_asset_tasks([task])
            asset = unreal.load_asset(texture["Package"] + "." + name)
            asset.set_editor_property("compression_settings", member(unreal.TextureCompressionSettings, texture["Compression"]))
            asset.set_editor_property("lod_group", member(unreal.TextureGroup, texture["Group"]))
            asset.set_editor_property("srgb", texture["Srgb"])
            asset.set_editor_property("mip_gen_settings", unreal.TextureMipGenSettings.TMGS_FROM_TEXTURE_GROUP if texture["Mips"]
                                      else unreal.TextureMipGenSettings.TMGS_NO_MIPMAPS)
            unreal.EditorAssetLibrary.save_loaded_asset(asset)
            imported.append(dict(texture, Width=asset.blueprint_get_size_x(), Height=asset.blueprint_get_size_y()))
        json.dump(imported, open(work + "result.json", "w", encoding="utf-8"))
        """;
}
