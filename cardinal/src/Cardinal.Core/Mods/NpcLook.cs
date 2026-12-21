using System.Globalization;
using System.Text.RegularExpressions;
using CUE4Parse.UE4.Assets.Exports;
using Newtonsoft.Json.Linq;
using UAssetAPI.Unversioned;

namespace Cardinal.Mods;

/// <summary>
/// A new NPC's look: the meshes on its parts asset (head, hair, hat, outfit), the face parts, body sliders and colours in
/// its appearance data, and its kind, which picks its animations. Only the project's own NPCs, so no game NPC ever
/// changes face behind anyone's back.
/// </summary>
public static partial class NpcLook
{
    const string Look = "AppearanceData.", Kind = "Kind";

    /// <summary>The parts asset's mesh slots, in the order the editor shows them. HeadGear is the hair, HeadDress a hat or ornament.</summary>
    public static readonly string[] Meshes = ["HeadMesh", "HeadGearMesh", "HeadDressMesh", "BodyMesh", "GlovesMesh", "LowerMesh"];

    // Where each slot's meshes live under Humans/. A body is either a whole NPC outfit or a creator top worn with gloves and
    // a lower half, which is how the game's own better-dressed NPCs do it.
    static readonly Dictionary<string, string[]> Folders = new()
    {
        ["HeadMesh"] = ["Heads/JAW/"],
        ["HeadGearMesh"] = ["HeadGear/"],
        ["HeadDressMesh"] = ["HeadDress/"],
        ["BodyMesh"] = ["NPCs/", "Costumes/Upper/"],
        ["GlovesMesh"] = ["Costumes/Gloves/"],
        ["LowerMesh"] = ["Costumes/Lower/"],
    };

    // A face part's ID is the number in its mesh's name, so pupil 22 is SK_CHR_PUP022, whatever order the creator lists them in.
    static readonly Dictionary<string, string> FaceParts = new()
    {
        ["Pupil"] = "PUP", ["Eyebrows"] = "EYB", ["Eyeline"] = "EYE", ["Nose"] = "NOS",
    };

    // Partner and bookkeeping fields: they say who an NPC is, not how they look.
    static readonly HashSet<string> NotLooks = ["PartsID", "bPartner", "PartnerID", "PartnerMeshIndex", "bAvatar", "bBrooch"];

    /// <summary>Everything the editor can change, in order: kind, meshes, then the appearance data's own fields.</summary>
    public static IReadOnlyList<string> Fields(Settings settings) => Fields(Appearance(settings));

    static IReadOnlyList<string> Fields(List<UsmapProperty> appearance) =>
        [Kind, .. Meshes, .. appearance.Select(p => p.Name).Where(n => !n.StartsWith('b') && !NotLooks.Contains(n))];

    /// <summary>True for fields holding a colour, which take hex like 704A30.</summary>
    public static bool IsColour(string field) => field.Contains("Color");

    /// <summary>The look as the game will show it: the project's changes over what the NPC copied. Colours are hex, meshes package paths, unset ones empty.</summary>
    public static Dictionary<string, string> Read(Game game, Settings settings, ModProject project, int id)
    {
        var data = Data(project, id);
        var source = Properties(game, data.From);
        var look = source["AppearanceData"] as JObject ?? [];
        var values = new Dictionary<string, string>
        {
            [Kind] = data.Fields.GetValueOrDefault(Kind) ?? Short((string?)source[Kind]) ?? "Male",
        };
        var (partsFrom, parts) = Parts(game, project, data);
        var meshes = Properties(game, partsFrom);
        foreach (var slot in Meshes)
            values[slot] = parts?.Fields.GetValueOrDefault(slot) ?? ((string?)meshes[slot]?["AssetPathName"])?.Split('.')[0] ?? "";
        foreach (var field in Fields(settings).Skip(1 + Meshes.Length))
            values[field] = data.Fields.GetValueOrDefault(Look + field) ?? look[field] switch
            {
                JObject colour => (string?)colour["Hex"] ?? "",
                JValue plain => Convert.ToString(plain.Value, CultureInfo.InvariantCulture) ?? "",
                _ => "",
            };
        return values;
    }

    /// <summary>
    /// Changes the look, all or nothing. A mesh takes a package path or just its name (SK_CHR_HJ032), or empty for none.
    /// Throws EditException when a change can't be made.
    /// </summary>
    public static void Set(Game game, Settings settings, ModProject project, int id, IReadOnlyDictionary<string, string> changes)
    {
        var old = Data(project, id);
        var data = old with { Fields = new(old.Fields) };
        AssetCopy? parts = null;
        var appearance = Appearance(settings);
        var editable = Fields(appearance);
        foreach (var (field, value) in changes)
        {
            if (!editable.Contains(field))
                throw new EditException($"{field} isn't part of an NPC's look. The look has {string.Join(", ", editable)}.");
            if (field == Kind)
                data.Fields[Kind] = value;
            else if (Meshes.Contains(field))
                (parts ??= OwnParts(game, project, data, id)).Fields[field] = Mesh(game, settings, field, value);
            else
            {
                data.Fields[Look + field] = value;
                // Each colour's "use the default" switch sits just before it in the data, and a custom colour only shows with it off.
                if (IsColour(field) && appearance.TakeWhile(p => p.Name != field).LastOrDefault(p => p.PropertyData.Type == EPropertyType.BoolProperty) is { } flag)
                    data.Fields[Look + flag.Name] = "false";
            }
        }

        var registry = AssetRegistry.Read(game.Provider.SaveAsset(AssetRegistry.File));
        foreach (var copy in new[] { data, parts }.OfType<AssetCopy>())
            if (AssetCopier.Check(game, settings, registry, copy) is { } problem)
                throw new EditException($"{copy.Name}: {problem}");
        project.SetAsset(data);
        if (parts is not null)
            project.SetAsset(parts);
    }

    /// <summary>The choices for a field: meshes as package paths, face part IDs, or kinds. Empty for fields typed in freely.</summary>
    public static IReadOnlyList<string> Choices(Game game, Settings settings, string field)
    {
        if (field == Kind)
            return new Usmap(settings.MappingsFile!).EnumMap["ENPCKind"].Values.Values.Select(v => Short(v)!).ToList();
        if (Folders.TryGetValue(field, out var folders))
            return game.Provider.Files.Keys.Select(f => MeshFile().Match(f)).Where(m => m.Success && folders.Any(f => m.Groups[1].Value.StartsWith(f, StringComparison.OrdinalIgnoreCase)))
                .Select(m => "/Game/ROD/CHR/Humans/" + m.Groups[1].Value + m.Groups[2].Value)
                .Concat(Seed.SeedProject.MeshPackages(settings).Where(p => folders.Any(f => p.StartsWith("/Game/ROD/CHR/Humans/" + f, StringComparison.OrdinalIgnoreCase))))
                .Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList();
        if (FaceParts.TryGetValue(field, out var prefix))
            return game.Provider.Files.Keys.Select(f => MeshFile().Match(f)).Where(m => m.Success && m.Groups[2].Value.StartsWith("SK_CHR_" + prefix) && m.Groups[3].Length > 0)
                .Select(m => int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture)).Distinct().Order()
                .Select(n => n.ToString(CultureInfo.InvariantCulture)).ToList();
        return [];
    }

    static AssetCopy Data(ModProject project, int id) =>
        project.AddedAssets.FirstOrDefault(a => a.Package.EndsWith($"/NPCData_{id}", StringComparison.OrdinalIgnoreCase))
        ?? throw new EditException($"The project has no NPC {id}. Only NPCs the mod adds can change their look; add one with new npc first.");

    // What the NPC's parts are copied from, and the project's own copy of them if it has one yet.
    static (string From, AssetCopy? Own) Parts(Game game, ModProject project, AssetCopy data)
    {
        var id = data.Fields.GetValueOrDefault(Look + "PartsID") ?? (string?)Properties(game, data.From)["AppearanceData"]?["PartsID"]
                 ?? throw new EditException($"{data.Name} has no parts to change.");
        if (project.AddedAssets.FirstOrDefault(a => a.Name.Equals("NPCParts_" + id, StringComparison.OrdinalIgnoreCase)) is { } own)
            return (own.From, own);
        return (game.Provider.Files.Keys.Select(f => PartsFile().Match(f)).FirstOrDefault(m => m.Success && m.Groups[2].Value == id) is { } found
            ? "/Game/" + found.Groups[1].Value
            : throw new EditException($"{data.Name} wears parts {id}, which the game doesn't have."), null);
    }

    // The first mesh change gives the NPC parts of its own, named after it, so the NPC it copied keeps its face.
    static AssetCopy OwnParts(Game game, ModProject project, AssetCopy data, int id)
    {
        var (from, own) = Parts(game, project, data);
        if (own is not null && own.Name.Equals($"NPCParts_{id}", StringComparison.OrdinalIgnoreCase))
            return own with { Fields = new(own.Fields) };
        data.Fields[Look + "PartsID"] = id.ToString(CultureInfo.InvariantCulture);
        return new AssetCopy(from, $"{from[..(from.LastIndexOf('/') + 1)]}NPCParts_{id}") { Fields = new(own?.Fields ?? []) };
    }

    // A mesh from the open Seed project counts too: the modder builds it with The Seed and ships it beside the NPC.
    static string Mesh(Game game, Settings settings, string slot, string value)
    {
        if (value.Length == 0)
            return value;
        var package = value.StartsWith("/Game/") ? value.Split('.')[0]
            : game.Provider.Files.Keys.Select(f => MeshFile().Match(f)).FirstOrDefault(m => m.Success && m.Groups[2].Value.Equals(value, StringComparison.OrdinalIgnoreCase)) is { } m
                ? "/Game/ROD/CHR/Humans/" + m.Groups[1].Value + m.Groups[2].Value
                : throw new EditException($"{slot}: the game has no mesh called {value}.");
        return game.Provider.Files.ContainsKey(AssetCopier.File(package)) || Seed.SeedProject.MeshPackages(settings).Contains(package, StringComparer.OrdinalIgnoreCase)
            ? package
            : throw new EditException($"{slot}: neither the game nor the open Seed project has a mesh {package}.");
    }

    // The appearance data's fields in the game's own order, the plain character's before the NPC's.
    static List<UsmapProperty> Appearance(Settings settings)
    {
        var schemas = new Usmap(settings.MappingsFile!).Schemas;
        var chain = new List<UsmapSchema>();
        for (var name = "NonPlayerCharacterAppearanceData"; name is not null && schemas.TryGetValue(name, out var schema); name = schema.SuperType)
            chain.Insert(0, schema);
        return chain.SelectMany(s => s.Properties.Values.OrderBy(p => p.SchemaIndex)).ToList();
    }

    static JObject Properties(Game game, string package) =>
        JObject.FromObject(game.Load<UObject>(AssetCopier.File(package)).Properties.ToDictionary(p => p.Name.Text, p => p.Tag?.GenericValue));

    static string? Short(string? value) => value?.Contains("::") == true ? value[(value.IndexOf("::", StringComparison.Ordinal) + 2)..] : value;

    [GeneratedRegex(@"/Content/ROD/CHR/Humans/((?:[^/]+/)*)(SK_CHR_[A-Z]+(\d*))\.uasset$", RegexOptions.IgnoreCase)]
    private static partial Regex MeshFile();

    [GeneratedRegex(@"/Content/(ROD/DataAssets/Character/NPC/Parts/(?:[^/]+/)?NPCParts_(\d+))\.uasset$", RegexOptions.IgnoreCase)]
    private static partial Regex PartsFile();
}
