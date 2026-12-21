using System.Text.RegularExpressions;
using CUE4Parse.UE4.Assets;
using UAssetAPI;
using UAssetAPI.UnrealTypes;
using UAssetAPI.Unversioned;

namespace Cardinal.Mods;

/// <summary>Checks and renames an AssetCopy: the unmodded source asset, reborn under its new package path and name, exports renamed to match.</summary>
public static partial class AssetCopier
{
    /// <summary>The asset's file inside the game, such as EchoesofAincrad/Content/ROD/DataAssets/Town/Town_011.uasset.</summary>
    public static string File(string package) => Game.ContentRoot + package["/Game/".Length..] + ".uasset";

    /// <summary>A package spelled the way the game's files spell it, since references don't always agree on capitals.</summary>
    public static string Spelled(Game game, string package) => "/Game/" + game.Spelling(File(package))[Game.ContentRoot.Length..^".uasset".Length];

    /// <summary>
    /// The class of the object the game's package holds, as its package and name (/Script/AkAudio, AkAudioEvent), or
    /// null when the game has no such package.
    /// </summary>
    public static (string Package, string Name)? ClassOf(Game game, string package)
    {
        var file = game.Spelling(File(package));
        if (!game.Provider.Files.ContainsKey(file) || game.Package(file) is not IoPackage loaded)
            return null;
        var name = package[(package.LastIndexOf('/') + 1)..];
        var main = Array.FindIndex(loaded.ExportMap, e => loaded.NameMap[(int)e.ObjectName.NameIndex].Name == name);
        var type = loaded.ResolveObjectIndex(loaded.ExportMap[Math.Max(main, 0)].ClassIndex);
        return type?.Outer is { } outer ? (outer.Name.Text, type.Name.Text) : null;
    }

    /// <summary>
    /// A Blueprint class such as FlowNode_Choice_C, by name: its package and the first native class up its family, whose
    /// fields it has. Null when the game has no Blueprint of that name, or when it keeps fields of its own.
    /// </summary>
    public static (string Package, string Native)? BlueprintKind(Game game, string kind)
    {
        if (!kind.EndsWith("_C"))
            return null;
        var file = game.Provider.Files.Keys.FirstOrDefault(f => f.EndsWith($"/{kind[..^2]}.uasset", StringComparison.OrdinalIgnoreCase));
        if (file is null || game.Package(file) is not IoPackage loaded)
            return null;
        var package = "/Game/" + file[Game.ContentRoot.Length..^".uasset".Length];
        // Fields a Blueprint adds aren't in the mappings, and a step written without them would be read wrong.
        if (game.Provider.LoadPackageObject<CUE4Parse.UE4.Objects.UObject.UStruct>($"{package}.{kind}").ChildProperties is { Length: > 0 })
            return null;
        // Up the family until a class from a /Script module: that one the mappings know.
        var (from, name) = (loaded, kind);
        while (true)
        {
            var at = Array.FindIndex(from.ExportMap, e => from.NameMap[(int)e.ObjectName.NameIndex].Name == name);
            if (at < 0 || from.ResolveObjectIndex(from.ExportMap[at].SuperIndex) is not { Outer.Name.Text: var outer } super)
                return null;
            if (outer.StartsWith("/Script/"))
                return (package, super.Name.Text);
            if (game.Package(game.Spelling(File(outer))) is not IoPackage up)
                return null;
            (from, name) = (up, super.Name.Text);
        }
    }

    /// <summary>The same, where a package can also be one of the mod's own copies, which holds what its source holds.</summary>
    public static (string Package, string Name)? ClassOf(Game game, string package, IEnumerable<AssetCopy> copies) =>
        ClassOf(game, package)
        ?? (copies.FirstOrDefault(c => c.Package.Equals(package, StringComparison.OrdinalIgnoreCase)) is { } copy ? ClassOf(game, copy.From) : null);

    /// <summary>Why the copy can't be made, or null when it can.</summary>
    /// <remarks>Others are the mod's other copies, which the copy's fields may point at, as a new quest's asset points at its own flow.</remarks>
    public static string? Check(Game game, Settings settings, AssetRegistry registry, AssetCopy copy, IReadOnlyList<AssetCopy>? others = null, ModConflicts? over = null)
    {
        if (!copy.From.StartsWith("/Game/") || !copy.Package.StartsWith("/Game/"))
            return "both paths must start with /Game/, as in /Game/ROD/DataAssets/Town/Town_004.";
        if (!ValidName().IsMatch(copy.Name))
            return $"\"{copy.Name}\" can't be an asset name. Use letters, digits and underscores.";
        if (!game.Provider.Files.ContainsKey(File(copy.From)))
            return $"the game has no asset {copy.From} to copy.";
        if (game.Provider.Files.ContainsKey(File(copy.Package)))
            return $"the game already has an asset {copy.Package}.";
        if (registry.Named(copy.Name) is { } other)
            return $"the game already has an asset named {copy.Name}, {other}, which it would load instead.";
        if (copy.Voice is { } voice && !game.Provider.Files.ContainsKey(File(voice)))
            return $"the game has no voice event {voice} for its mouth to follow.";
        if (copy.Fields.Count == 0)
            return null;
        var source = EditableAsset.Load(settings, new Usmap(settings.MappingsFile!), File(copy.From), over);
        source.ClassOf = package => ClassOf(game, package, others ?? []);
        source.BlueprintKind = kind => BlueprintKind(game, kind);
        return source.Check(copy);
    }

    /// <summary>Gives the unmodded source asset the copy's package path and name, exports included.</summary>
    internal static void Rename(UAsset asset, AssetCopy copy)
    {
        var oldName = copy.From[(copy.From.LastIndexOf('/') + 1)..];
        // Sneaky FName business: a name ending in _123 is stored as its plain part plus a number, so QST_Free_20001's
        // export is QST_Free numbered 20002, but a number with a leading zero stays in the text: Flow_gev_S50_01_01 is
        // just that. The game looks the copy up split its own way, so its exports get the new name split properly,
        // picked out before the name map moves under them. (・_・;)
        var (oldPlain, oldNumber) = AssetRegistry.Split(oldName);
        var (newPlain, newNumber) = AssetRegistry.Split(copy.Name);
        var named = asset.Exports.Where(e => e.ObjectName.Value.Value == oldPlain && e.ObjectName.Number == (int)oldNumber).ToList();
        var names = asset.GetNameMapIndexList();
        for (var i = 0; i < names.Count; i++)
        {
            var name = names[i].Value;
            var renamed = name == copy.From ? copy.Package
                : name == $"{copy.From}.{oldName}" ? $"{copy.Package}.{copy.Name}"
                : name == oldName ? copy.Name
                : null;
            if (renamed is not null)
                asset.SetNameReference(i, new FString(renamed));
        }
        foreach (var export in named)
            export.ObjectName = new FName(asset, newPlain, (int)newNumber);
        asset.FolderName = new FString(copy.Package);
    }

    [GeneratedRegex("^[A-Za-z0-9_]+$")]
    private static partial Regex ValidName();
}
