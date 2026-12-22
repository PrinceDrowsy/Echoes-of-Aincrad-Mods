using System.Text.Json.Nodes;
using Cardinal.Mods;

namespace Cardinal.Seed;

/// <summary>A VRM model's own words about who may use it and how, read from its meta, VRM 0.x or 1.0.</summary>
public sealed record VrmLicense(string Version, string Title, IReadOnlyList<string> Authors, IReadOnlyDictionary<string, string> Fields);

/// <summary>
/// What a license allows: a mod you share, or, when Reasons says why not, only a build for your own use, which is always
/// allowed. Asks are things to confirm first; Credits go in the Read me and on the page.
/// </summary>
public sealed record VrmVerdict(bool Shareable, IReadOnlyList<string> Reasons, IReadOnlyList<string> Asks, IReadOnlyList<string> Credits);

/// <summary>A mesh part of the model and what kind of piece it is, going by VRoid's material names.</summary>
public sealed record VrmPart(string Mesh, string Material, string Kind);

/// <summary>
/// Reads a .vrm (a glTF binary with VRM extensions) for its license and parts. Pure JSON, no Unreal and no Blender, so
/// the license is checked before anything heavy starts. Converting a model shares a changed copy of it, so the rules ask
/// for that right specifically, and a model that says no stays a build for your own use.
/// </summary>
public static class Vrm
{
    public static VrmLicense License(string file)
    {
        var gltf = Glb.Json(file);
        if (gltf["extensions"]?["VRMC_vrm"]?["meta"] is JsonObject one)
            return new VrmLicense("1.0", (string?)one["name"] ?? "", one["authors"]?.AsArray().Select(a => (string?)a ?? "").ToList() ?? [], Plain(one));
        if (gltf["extensions"]?["VRM"]?["meta"] is JsonObject zero)
            return new VrmLicense("0.x", (string?)zero["title"] ?? "", (string?)zero["author"] is { Length: > 0 } author ? [author] : [], Plain(zero));
        throw new EditException($"{Path.GetFileName(file)} has no VRM meta, so it says nothing about who may use it. Cardinal only converts models that do.");
    }

    static Dictionary<string, string> Plain(JsonObject meta) =>
        meta.Where(p => p.Value is JsonValue or JsonArray).ToDictionary(p => p.Key,
            p => p.Value is JsonArray list ? string.Join(", ", list.Select(v => v?.ToString())) : p.Value!.ToString());

    public static VrmVerdict Judge(VrmLicense license)
    {
        var f = license.Fields;
        string Get(string key) => f.GetValueOrDefault(key, "");
        var reasons = new List<string>();
        var asks = new List<string>();
        var credits = new List<string>();
        var byLine = $"{(license.Title.Length > 0 ? license.Title : "This model")} by {(license.Authors.Count > 0 ? string.Join(", ", license.Authors) : "its author")}";
        string permission;
        if (license.Version == "1.0")
        {
            // VRM 1.0 starts from no: a field left out means the restrictive choice.
            if (Get("allowRedistribution") != "true")
                reasons.Add("Its license doesn't allow sharing it (allowRedistribution isn't true).");
            if (Get("modification") != "allowModificationRedistribution")
                reasons.Add($"Its license doesn't allow sharing a changed copy (modification is {(f.ContainsKey("modification") ? Get("modification") : "left out, which means prohibited")}).");
            permission = f.ContainsKey("avatarPermission") ? Get("avatarPermission") : "onlyAuthor";
            if (Get("creditNotation") != "unnecessary")
                credits.Add(byLine + (Get("copyrightInformation") is { Length: > 0 } copyright && !license.Authors.Contains(copyright) ? $" ({copyright})" : ""));
            if (Get("allowExcessivelyViolentUsage") != "true")
                asks.Add("Its license doesn't allow excessive violence: keep it out of fights where it gets hurt or dies.");
            if (Get("thirdPartyLicenses") is { Length: > 0 } third)
                asks.Add($"It names other licenses to read: {third}");
        }
        else
        {
            var name = Get("licenseName");
            if (name is "Redistribution_Prohibited" or "" || name.EndsWith("_ND"))
                reasons.Add($"Its license ({(name.Length > 0 ? name : "none given")}) doesn't allow sharing a changed copy.");
            permission = Get("allowedUserName") switch { "Everyone" => "everyone", "ExplicitlyLicensedPerson" => "onlySeparatelyLicensedPerson", _ => "onlyAuthor" };
            if (name.StartsWith("CC_BY"))
                credits.Add(byLine + $" ({name.Replace('_', '-')})");
            if (Get("violentUssageName") != "Allow")
                asks.Add("Its license doesn't allow violence: keep it out of fights where it gets hurt or dies.");
            if (name == "Other")
                asks.Add($"Its license is its own: read it first at {(Get("otherLicenseUrl") is { Length: > 0 } url ? url : "the address its author gives")}.");
        }
        if (Get("otherLicenseUrl") is { Length: > 0 } other && !asks.Any(a => a.Contains(other)))
            asks.Add($"It points to more terms: read them first at {other}");
        if (permission != "everyone")
            asks.Add(permission == "onlyAuthor"
                ? "Only its author may use it as an avatar: confirm you made it."
                : "Only people its author licensed may use it: confirm you're one of them.");
        return new VrmVerdict(reasons.Count == 0, reasons, asks, credits);
    }

    /// <summary>The name of the node the model's humanoid map calls its head, VRM 0.x or 1.0.</summary>
    public static string HeadBone(string file)
    {
        var gltf = Glb.Json(file);
        var node = (int?)gltf["extensions"]?["VRMC_vrm"]?["humanoid"]?["humanBones"]?["head"]?["node"]
                   ?? (int?)gltf["extensions"]?["VRM"]?["humanoid"]?["humanBones"]?.AsArray().FirstOrDefault(b => (string?)b?["bone"] == "head")?["node"]
                   ?? throw new EditException($"{Path.GetFileName(file)} doesn't say which bone is its head.");
        return (string?)gltf["nodes"]![node]!["name"] ?? throw new EditException($"{Path.GetFileName(file)}'s head bone has no name.");
    }

    /// <summary>
    /// The model's mesh parts, sorted into hair, clothes, face, body and eyes: by VRoid's material names
    /// (N00_000_00_HairBack_00_HAIR, N00_002_01_Tops_01_CLOTH), or for other models by the mesh's own name. Anything
    /// else is "other".
    /// </summary>
    public static IReadOnlyList<VrmPart> Parts(string file)
    {
        var gltf = Glb.Json(file);
        var materials = gltf["materials"]?.AsArray().Select(m => (string?)m?["name"] ?? "").ToList() ?? [];
        return gltf["meshes"]?.AsArray().SelectMany(m => m!["primitives"]!.AsArray()
                .Select(p => (int?)p!["material"] is { } i && i < materials.Count ? materials[i] : "")
                .Distinct().Select(material => new VrmPart((string?)m["name"] ?? "", material, Kind((string?)m["name"] ?? "", material))))
            .ToList() ?? [];
    }

    // VRoid ends each material's name with its kind in capitals, before any " (Instance)": N00_000_00_HairBack_00_HAIR.
    static readonly (string Marker, string Kind)[] VRoid = [("_HAIR", "hair"), ("_CLOTH", "clothes"), ("_EYE", "eyes"), ("_FACE", "face"), ("_SKIN", "body"), ("_BODY", "body")];
    static readonly (string Word, string Kind)[] Named = [("hair", "hair"), ("cloth", "clothes"), ("wear", "clothes"), ("face", "face"), ("head", "face"), ("body", "body")];

    static string Kind(string mesh, string material)
    {
        var bare = material.Split(" (")[0];
        return VRoid.FirstOrDefault(v => bare.EndsWith(v.Marker, StringComparison.Ordinal)).Kind
               ?? Named.FirstOrDefault(n => mesh.Contains(n.Word, StringComparison.OrdinalIgnoreCase)).Kind
               ?? "other";
    }
}
