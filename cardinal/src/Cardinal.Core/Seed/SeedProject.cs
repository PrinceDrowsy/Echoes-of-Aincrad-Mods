using System.Text.Json.Nodes;
using System.Text.Json;
using Cardinal.Mods;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.Material;
using CUE4Parse.UE4.Assets.Exports.SkeletalMesh;
using CUE4Parse.UE4.Assets.Exports.Texture;
using CUE4Parse.FileProvider;
using CUE4Parse.MappingsProvider.Usmap;
using CUE4Parse.UE4.Objects.UObject;
using CUE4Parse.UE4.Versions;
using UAssetAPI;
using UAssetAPI.ExportTypes;
using EngineVersion = UAssetAPI.UnrealTypes.EngineVersion;
using FString = UAssetAPI.UnrealTypes.FString;
using UAssetAPI.Unversioned;

namespace Cardinal.Seed;

/// <summary>
/// An image in a Seed project, the texture it becomes, and the settings the import copies: the replaced texture's, or for
/// a new texture, those of the game texture it's Like.
/// </summary>
public sealed record SeedTexture(string File, string Package, string Compression, string Group, bool Srgb, bool Mips, int Width, int Height, string? Like = null);

/// <summary>
/// A .glb in a Seed project, the mesh it becomes, and the game mesh it takes its skeleton, physics and materials from:
/// the mesh it replaces, or for a new one, the game mesh of its kind whose physics bones it shares. MorphData is the
/// donor's body-slider data when it has some, which an outfit gets a fresh copy of, written from its own morphs.
/// </summary>
public sealed record SeedMesh(string File, string Package, string Donor, string Skeleton, string? Physics, string? PostProcess, IReadOnlyList<SeedSlot> Slots,
    string? MorphData = null);

/// <summary>
/// A material slot by name, and the game material it wears there, with that material's class; none for an empty slot.
/// When the project has new textures for that material, Own is the mesh's copy of it and Swaps its textures, game to new.
/// </summary>
public sealed record SeedSlot(string Name, string? Material, string? Class, string? Own = null, IReadOnlyDictionary<string, string>? Swaps = null);

/// <summary>What a Seed build made, and notes for the modder, such as an image whose size differs from the game's.</summary>
public sealed record SeedBuild(IReadOnlyList<string> Files, IReadOnlyList<string> Notes);

/// <summary>
/// The Seed: a little Unreal Engine 5.3 project dressed up as the game, which Cardinal drives to cook what only the
/// editor can make: textures from the images in Textures, and character meshes, such as hair and outfits, from the .glb
/// files in Meshes. Each sits at the path of what it becomes, replacing the game's own there or making a new one, and is
/// imported, cooked and packed into a mod. The stock 5.3 editor's cooked files load in the game just fine, and naming the
/// project after the game makes them land at the game's own paths ٩(◕‿◕)۶
/// </summary>
public static class SeedProject
{
    const string Name = "EchoesofAincrad";
    public const string TexturesFolder = "Textures";
    public const string MeshesFolder = "Meshes";
    public const string ExportsFolder = "Exports";
    static readonly string[] Images = [".png", ".jpg", ".jpeg", ".tga", ".bmp"];

    public static bool IsProject(string folder) => File.Exists(Path.Combine(folder, Name + ".uproject"));

    public static void Create(string folder)
    {
        var project = Path.Combine(folder, Name + ".uproject");
        if (IsProject(folder))
            throw new IOException($"{folder} already has a Seed project.");
        Directory.CreateDirectory(Path.Combine(folder, "Config"));
        Directory.CreateDirectory(Path.Combine(folder, TexturesFolder));
        Directory.CreateDirectory(Path.Combine(folder, MeshesFolder));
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
        var meshes = new Lazy<IReadOnlyList<SeedMesh>>(() => Meshes(game, folder));
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                     .Where(f => Images.Contains(Path.GetExtension(f).ToLowerInvariant())).Order(StringComparer.OrdinalIgnoreCase))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            relative = relative[..relative.LastIndexOf('.')];
            var package = "/Game/" + relative;
            var like = game.Provider.Files.ContainsKey(AssetCopier.File(package)) ? null
                : Like(game, package) ?? Borrowed(game, package, meshes.Value) ?? throw new EditException(
                    $"{TexturesFolder}/{relative} isn't a texture in the game, and nothing in its folder is named like it. A new texture goes " +
                    "next to the game's own of its kind and is numbered like them, so it can copy their settings: " +
                    $"{TexturesFolder}/ROD/DataAssets/Items/Textures/Thumbnails/WMA/T_Item_Thumbnail_WMA44.png takes T_Item_Thumbnail_WMA1's. " +
                    $"A new mesh's texture goes in its folder named with its number, such as {TexturesFolder}/ROD/CHR/Humans/HeadGear/HG001901/Textures/T_CHR_HG001901_M.png.");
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

    // A new mesh's textures sit in its own folder named with its number (HG001901/Textures/T_CHR_HG001901_M), and take
    // the settings of its donor's texture of the same name (HG001001/Textures/T_CHR_HG001001_M).
    static string? Borrowed(Game game, string package, IReadOnlyList<SeedMesh> meshes) =>
        meshes.Where(m => m.Donor != m.Package && package.Contains(Number(m.Package)))
            .Select(m => package.Replace(Number(m.Package), Number(m.Donor)))
            .FirstOrDefault(p => game.Provider.Files.ContainsKey(AssetCopier.File(p)));

    // A mesh's number is its folder's name: HG001901 for HeadGear/HG001901/SK_CHR_HG001901.
    internal static string Number(string package)
    {
        var folder = package[..package.LastIndexOf('/')];
        return folder[(folder.LastIndexOf('/') + 1)..];
    }

    static HashSet<string> TexturePackages(string folder)
    {
        var root = Path.Combine(folder, TexturesFolder);
        return Directory.Exists(root)
            ? Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Where(f => Images.Contains(Path.GetExtension(f).ToLowerInvariant()))
                .Select(f => "/Game/" + Path.ChangeExtension(Path.GetRelativePath(root, f), null).Replace('\\', '/')).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : [];
    }

    // Settings left at their default aren't stored at all, so the engine's default fills in.
    static string Setting(UObject texture, string name, string fallback) =>
        texture.GetOrDefault<FName>(name) is { IsNone: false } value ? value.Text[(value.Text.LastIndexOf(':') + 1)..] : fallback;

    /// <summary>The packages the open Seed project's meshes become, so other editors can offer them before they're built.</summary>
    public static IReadOnlyList<string> MeshPackages(Settings settings)
    {
        var root = settings.SeedFolder is { } folder ? Path.Combine(folder, MeshesFolder) : null;
        return root is not null && Directory.Exists(root)
            ? Directory.EnumerateFiles(root, "*.glb", SearchOption.AllDirectories)
                .Select(f => "/Game/" + Path.GetRelativePath(root, f).Replace('\\', '/')[..^".glb".Length]).Order().ToList()
            : [];
    }

    /// <summary>The project's meshes, each with the game mesh it borrows from. Throws EditException for one Cardinal can't place.</summary>
    public static IReadOnlyList<SeedMesh> Meshes(Game game, string folder)
    {
        var root = Path.Combine(folder, MeshesFolder);
        if (!Directory.Exists(root))
            return [];
        var meshes = new List<SeedMesh>();
        var ourTextures = TexturePackages(folder);
        foreach (var file in Directory.EnumerateFiles(root, "*.glb", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            relative = relative[..relative.LastIndexOf('.')];
            var package = "/Game/" + relative;
            var gltf = Glb.Json(file);
            var donor = game.Provider.Files.ContainsKey(AssetCopier.File(package)) ? package
                : Donor(game, package, gltf) ?? throw new EditException(
                    $"{MeshesFolder}/{relative} isn't a mesh in the game, and nothing of its kind is named like it. A new mesh goes in a " +
                    "folder of its own beside the game's of its kind and is numbered like them, so it can borrow their skeleton and physics: " +
                    $"{MeshesFolder}/ROD/CHR/Humans/HeadGear/HG001901/SK_CHR_HG001901.glb is a hairstyle.");
            if (game.Load<UObject>(AssetCopier.File(donor)) is not USkeletalMesh mesh)
                throw new EditException($"{donor} isn't a character mesh.");
            var slots = mesh.SkeletalMaterials.Select(m => m.MaterialInterface?.ResolvedObject is { } material
                ? Own(game, new SeedSlot(m.MaterialSlotName.Text, PackageOf(m.MaterialInterface), material.Class!.Name.Text), package, donor, ourTextures)
                : new SeedSlot(m.MaterialSlotName.Text, null, null)).ToList();
            foreach (var material in gltf["materials"]?.AsArray().Select(m => (string?)m?["name"]) ?? [])
                if (!slots.Any(s => s.Name == material))
                    throw new EditException($"{MeshesFolder}/{relative}: its material {material} isn't one of {donor}'s slots " +
                                            $"({string.Join(", ", slots.Select(s => s.Name).Distinct())}). Name each material after the slot whose look it takes.");
            meshes.Add(new SeedMesh(file, package, donor, PackageOf(mesh.Skeleton),
                mesh.PhysicsAsset?.ResolvedObject is null ? null : PackageOf(mesh.PhysicsAsset),
                mesh.GetOrDefault<FPackageIndex?>("PostProcessAnimBlueprint") is { ResolvedObject: not null } post ? PackageOf(post) : null, slots,
                game.Provider.Files.ContainsKey(AssetCopier.File(donor + "_MorphData")) ? donor + "_MorphData" : null));
        }
        return meshes;
    }

    // A donor material whose textures the project redraws for this mesh becomes the mesh's own copy, at the donor's path
    // with the mesh's number: an exact copy with the texture paths swapped, so it reuses the game's compiled shaders as is.
    static SeedSlot Own(Game game, SeedSlot slot, string package, string donor, HashSet<string> ours)
    {
        var (mine, theirs) = (Number(package), Number(donor));
        if (donor == package || !slot.Material!.Contains(theirs) || game.Load<UObject>(AssetCopier.File(slot.Material)) is not UMaterialInstanceConstant material)
            return slot;
        var swaps = material.TextureParameterValues.Select(t => t.ParameterValue?.ResolvedObject is null ? null : PackageOf(t.ParameterValue))
            .OfType<string>().Where(t => t.Contains(theirs) && ours.Contains(t.Replace(theirs, mine))).Distinct()
            .ToDictionary(t => t, t => t.Replace(theirs, mine));
        return swaps.Count == 0 ? slot : slot with { Own = slot.Material.Replace(theirs, mine), Swaps = swaps };
    }

    static string PackageOf(FPackageIndex index) => index.ResolvedObject!.GetPathName().Split('.')[0];

    // A new mesh takes after the game mesh of its kind (same folder of folders, same name up to the number) whose physics
    // bones it shares most, since those decide which physics graph can swing it. Ties go to the lowest number, and a mesh
    // with no physics bones at all skips the bone count and goes straight to that.
    static string? Donor(Game game, string package, JsonNode gltf)
    {
        var name = package[(package.LastIndexOf('/') + 1)..];
        var stem = name.TrimEnd("0123456789".ToCharArray());
        if (stem.Length == name.Length)
            return null;
        var file = AssetCopier.File(package);
        var kind = file[..file.LastIndexOf('/')];
        kind = kind[..(kind.LastIndexOf('/') + 1)];
        var bones = gltf["nodes"]!.AsArray().Select(n => (string?)n?["name"]).Where(n => n?.StartsWith("p_") == true).ToHashSet();
        return game.Provider.Files.Keys
            .Where(k => k.StartsWith(kind, StringComparison.OrdinalIgnoreCase) && k.EndsWith(".uasset", StringComparison.OrdinalIgnoreCase)
                        && k.IndexOf('/', kind.Length) is var slash and > 0 && k.IndexOf('/', slash + 1) < 0)
            .Select(k => (File: k, Name: k[(k.LastIndexOf('/') + 1)..^".uasset".Length]))
            .Where(c => c.Name.StartsWith(stem, StringComparison.OrdinalIgnoreCase) && c.Name.Length > stem.Length && c.Name[stem.Length..].All(char.IsAsciiDigit))
            .OrderBy(c => long.Parse(c.Name[stem.Length..]))
            .Select(c => (c.File, Shared: bones.Count == 0 ? 0 : game.Load<UObject>(c.File) is USkeletalMesh m ? m.ReferenceSkeleton.FinalRefBoneInfo.Count(b => bones.Contains(b.Name.Text)) : -1))
            .Where(c => c.Shared >= 0)
            .OrderByDescending(c => c.Shared)
            .Select(c => AssetCopier.Spelled(game, "/Game/" + c.File[Game.ContentRoot.Length..^".uasset".Length]))
            .FirstOrDefault();
    }

    // Each mesh's borrowed assets get stand-ins of the same name under /Game/Seed/MESH, so every mesh keeps a rig of its own
    // in the editor. After the cook, the mesh's name map points those paths back at the game's, which the game then loads.
    // A slot with a material of its own points at that instead, object name and all.
    static Dictionary<string, string> StandIns(SeedMesh mesh)
    {
        IEnumerable<string> borrowed = [mesh.Skeleton, .. new[] { mesh.Physics, mesh.PostProcess }.Concat(mesh.Slots.Where(s => s.Own is null).Select(s => s.Material)).OfType<string>()];
        var standIns = borrowed.Distinct().ToDictionary(path => Twin(mesh, path), path => path);
        foreach (var slot in mesh.Slots.Where(s => s.Own is not null).DistinctBy(s => s.Own))
        {
            standIns[Twin(mesh, slot.Material!)] = slot.Own!;
            standIns[Leaf(slot.Material!)] = Leaf(slot.Own!);
        }
        return standIns;
    }

    static string Leaf(string package) => package[(package.LastIndexOf('/') + 1)..];

    static string Twin(SeedMesh mesh, string path) => $"/Game/Seed/{mesh.Package[(mesh.Package.LastIndexOf('/') + 1)..]}/{path[(path.LastIndexOf('/') + 1)..]}";

    // Repoints the stand-ins, then makes sure the cooked mesh asks only for the game's assets, the engine's, or this build's
    // own: under unversioned properties anything else is a crash at load, not a warning.
    // The cooked mesh as the game will see it, read straight from the stage, for its morphs in the order Unreal built them.
    static USkeletalMesh Cooked(Settings settings, string stage, string package)
    {
        // CUE4Parse names loose files from the folder it's given, that folder's own name included, so it gets the project's.
        var provider = new DefaultFileProvider(Path.Combine(stage, Name), SearchOption.AllDirectories, new VersionContainer(EGame.GAME_UE5_3))
        {
            MappingsContainer = new FileUsmapTypeMappingsProvider(settings.MappingsFile!),
        };
        provider.Initialize();
        return provider.LoadPackageObject<USkeletalMesh>($"{Name}/Content/{package["/Game/".Length..]}.{Leaf(package)}");
    }

    // A MorphData's Data goes straight in where the old bytes sat, found by the compressed archive's tag. Data is the
    // first of its three packed arrays; the two physics ones after it go by bone, and a Seed mesh keeps its donor's bones.
    static void Splice(Usmap mappings, string file, byte[] data)
    {
        var asset = new UAsset(file, EngineVersion.VER_UE5_3, mappings, CustomSerializationFlags.SkipParsingExports);
        var export = (RawExport)asset.Exports.Single();
        var tag = BitConverter.GetBytes(0x222222229E2A83C1);
        var at = export.Data.AsSpan().IndexOf(tag) - 4;
        var old = BitConverter.ToInt32(export.Data, at);
        export.Data = [.. export.Data[..at], .. BitConverter.GetBytes(data.Length), .. data, .. export.Data[(at + 4 + old)..]];
        asset.Write(file);
    }

    static void Rewire(Game game, Usmap mappings, string file, string package, IReadOnlyDictionary<string, string> renames, IReadOnlyCollection<string> built)
    {
        var asset = new UAsset(file, EngineVersion.VER_UE5_3, mappings, CustomSerializationFlags.SkipParsingExports);
        var names = asset.GetNameMapIndexList();
        for (var i = 0; i < names.Count; i++)
            if (renames.TryGetValue(names[i].Value, out var real))
                asset.SetNameReference(i, new FString(real));
        // Read whole names: T_QubemapRough_40 is stored as T_QubemapRough plus the number 40, sneaky as ever.
        var strays = asset.Imports.Where(i => i.ClassName.Value.Value == "Package").Select(i => i.ObjectName.ToString())
            .Where(p => !p.StartsWith("/Script/") && !built.Contains(p) && !game.Provider.Files.ContainsKey(AssetCopier.File(p))).ToList();
        if (strays.Count > 0)
            throw new IOException($"{package} still points at {string.Join(", ", strays)}, which the game doesn't have, so it would crash the game.");
        asset.Write(file);
    }

    public static SeedBuild Build(Game game, Settings settings, string folder, string output)
    {
        var project = Path.Combine(folder, Name + ".uproject");
        if (!IsProject(folder))
            throw new EditException($"{folder} isn't a Seed project. Make one with seed new, or New project on The Seed tab.");
        var textures = Textures(game, folder);
        var meshes = Meshes(game, folder);
        if (textures.Count == 0 && meshes.Count == 0)
            throw new EditException($"There are no images in {Path.Combine(folder, TexturesFolder)} or meshes in {Path.Combine(folder, MeshesFolder)} to build.");
        var editor = Editor(settings);

        var work = Path.Combine(folder, "Saved", "Seed");
        Directory.CreateDirectory(work);
        File.WriteAllText(Path.Combine(work, "job.json"), JsonSerializer.Serialize(new
        {
            Textures = textures,
            Meshes = meshes.Select(m => new
            {
                m.File, m.Package, Skeleton = Twin(m, m.Skeleton), Physics = m.Physics is null ? null : Twin(m, m.Physics),
                PostProcess = m.PostProcess is null ? null : Twin(m, m.PostProcess),
                Slots = m.Slots.Select(s => new { s.Name, Material = s.Material is null ? null : Twin(m, s.Material), s.Class }),
            }),
        }));
        File.WriteAllText(Path.Combine(work, "import.py"), ImportScript);
        var result = Path.Combine(work, "result.json");
        File.Delete(result);
        Unreal(editor, project, "-run=pythonscript", "-script=" + Path.Combine(work, "import.py"));
        if (!File.Exists(result))
            throw new IOException("Unreal didn't finish importing. Its log is in the project's Saved/Logs folder.");
        var notes = JsonSerializer.Deserialize<List<SeedTexture>>(File.ReadAllText(result))!
            .Join(textures, i => i.Package, t => t.Package, (i, t) => (i, t))
            .Where(p => (p.i.Width, p.i.Height) != (p.t.Width, p.t.Height))
            .Select(p => (p.t.Like is null ? $"{p.t.Package} is {p.t.Width}x{p.t.Height} in the game" : $"{p.t.Like}, which {p.t.Package} is like, is {p.t.Width}x{p.t.Height}")
                         + $" but the image is {p.i.Width}x{p.i.Height}. It's used as it is, but the game may stretch or crop it, so an image of the same size is safest.")
            .ToList();

        Unreal(editor, project, "-run=cook", "-targetplatform=Windows", "-unversioned");
        var cooked = Path.Combine(folder, "Saved", "Cooked", "Windows", Name, "Content");
        var stage = EditableAsset.WorkFolder();
        string Stage(string package)
        {
            var relative = package["/Game/".Length..];
            var from = Path.Combine(cooked, Path.GetDirectoryName(relative)!);
            var to = Path.Combine(stage, Name, "Content", Path.GetDirectoryName(relative)!);
            var files = Directory.Exists(from) ? Directory.GetFiles(from, Path.GetFileName(relative) + ".*") : [];
            if (files.Length == 0)
                throw new IOException($"Unreal didn't cook {package}. Its log is in the project's Saved/Logs folder.");
            Directory.CreateDirectory(to);
            foreach (var file in files)
                File.Copy(file, Path.Combine(to, Path.GetFileName(file)), true);
            return Path.Combine(to, Path.GetFileName(relative) + ".uasset");
        }

        try
        {
            foreach (var texture in textures)
                Stage(texture.Package);
            if (meshes.Count > 0)
            {
                var mappings = new Usmap(settings.MappingsFile!);
                var owned = meshes.SelectMany(m => m.Slots).Where(s => s.Own is not null).DistinctBy(s => s.Own).ToList();
                var built = textures.Select(t => t.Package).Concat(meshes.Select(m => m.Package)).Concat(owned.Select(s => s.Own!)).ToHashSet();
                foreach (var mesh in meshes)
                    Rewire(game, mappings, Stage(mesh.Package), mesh.Package, StandIns(mesh), built);
                foreach (var mesh in meshes.Where(m => m.MorphData is not null))
                {
                    var package = mesh.Package + "_MorphData";
                    var file = Path.Combine(stage, Name, "Content", package["/Game/".Length..] + ".uasset");
                    EditableAsset.Copy(settings, mappings, new AssetCopy(mesh.MorphData!, package)).Write(file);
                    Splice(mappings, file, MorphData.Write(Cooked(settings, stage, mesh.Package)));
                    Rewire(game, mappings, file, package, new Dictionary<string, string> { [mesh.Donor] = mesh.Package, [Leaf(mesh.Donor)] = Leaf(mesh.Package) }, built);
                }
                foreach (var slot in owned)
                {
                    var file = Path.Combine(stage, Name, "Content", slot.Own!["/Game/".Length..] + ".uasset");
                    EditableAsset.Copy(settings, mappings, new AssetCopy(slot.Material!, slot.Own)).Write(file);
                    var swaps = slot.Swaps!.Concat(slot.Swaps!.Select(p => KeyValuePair.Create(Leaf(p.Key), Leaf(p.Value)))).ToDictionary();
                    Rewire(game, mappings, file, slot.Own, swaps, built);
                }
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

        Hair and outfits go in the Meshes folder as .glb files, the same way. Start from one of the game's:

            Cardinal.exe export mesh SK_CHR_HG001001 --out "somewhere"

        gives you that hairstyle with the game's own skeleton. Reshape it in Blender (keep the skeleton and the bone
        names), export it as .glb, and put it at the path of the mesh it becomes. A new hairstyle gets a folder of its
        own next to the game's, numbered like them:

            Meshes/ROD/CHR/Humans/HeadGear/HG001901/SK_CHR_HG001901.glb

        It borrows its look and physics from the game mesh it was made from, so keep each material named after the
        slot it came from (T_CHR_HG001001 here) and keep the physics bones (p_...) to keep the swing.

        Then build the mod:

            Cardinal.exe seed build "this folder" --install

        Cardinal reads the original textures' settings from your game, imports your images and meshes to match, cooks
        them with Unreal Engine 5.3 and installs the mod, named after this folder. You don't need to open Unreal yourself.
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
        library = unreal.EditorAssetLibrary
        job = json.load(open(work + "job.json", encoding="utf-8"))
        imported = []
        for texture in job["Textures"]:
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

        # Every build starts each mesh from scratch, stand-ins and all, so nothing from an older build lingers.
        def fresh(path):
            if library.does_asset_exist(path):
                library.delete_asset(path)

        def leaf(path):
            return path.rsplit("/", 1)

        for mesh in job["Meshes"]:
            folder, name = leaf(mesh["Package"])
            fresh(mesh["Package"])
            library.delete_directory("/Game/Seed/" + name)
            task = unreal.AssetImportTask()
            task.filename = mesh["File"]
            task.destination_path = folder
            task.replace_existing = True
            task.automated = True
            task.save = True
            tools.import_asset_tasks([task])
            asset = unreal.load_asset(mesh["Package"] + "." + name)
            skeleton = asset.skeleton
            tools.rename_assets([unreal.AssetRenameData(skeleton, *leaf(mesh["Skeleton"]))])
            physics = asset.physics_asset
            if mesh["Physics"]:
                tools.rename_assets([unreal.AssetRenameData(physics, *leaf(mesh["Physics"]))])
            elif physics:
                asset.set_editor_property("physics_asset", None)
                library.delete_loaded_asset(physics)
            # Unreal's Python hands out a copy of each slot, so a changed slot has to go back into the list by hand.
            slots = asset.materials
            for i in range(len(slots)):
                slot = slots[i]
                game = next(s for s in mesh["Slots"] if s["Name"] == str(slot.get_editor_property("material_slot_name")))
                if game["Material"] is None:
                    twin = None
                elif library.does_asset_exist(game["Material"]):
                    twin = unreal.load_asset(game["Material"])
                elif game["Class"] == "MaterialInstanceConstant":
                    twin = tools.create_asset(leaf(game["Material"])[1], leaf(game["Material"])[0], unreal.MaterialInstanceConstant, unreal.MaterialInstanceConstantFactoryNew())
                    twin.set_editor_property("parent", slot.get_editor_property("material_interface"))
                else:
                    twin = tools.create_asset(leaf(game["Material"])[1], leaf(game["Material"])[0], unreal.Material, unreal.MaterialFactoryNew())
                slot.set_editor_property("material_interface", twin)
                slots[i] = slot
            asset.set_editor_property("materials", slots)
            if mesh["PostProcess"]:
                factory = unreal.AnimBlueprintFactory()
                factory.set_editor_property("target_skeleton", skeleton)
                factory.set_editor_property("parent_class", unreal.AnimInstance)
                graph = tools.create_asset(leaf(mesh["PostProcess"])[1], leaf(mesh["PostProcess"])[0], unreal.AnimBlueprint, factory)
                unreal.BlueprintEditorLibrary.compile_blueprint(graph)
                asset.set_editor_property("post_process_anim_blueprint", unreal.BlueprintEditorLibrary.generated_class(graph))
            library.save_directory("/Game", False, True)
        json.dump(imported, open(work + "result.json", "w", encoding="utf-8"))
        """;
}
