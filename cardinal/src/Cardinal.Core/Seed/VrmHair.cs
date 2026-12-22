using System.Text.Json;
using Cardinal.Mods;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.Material;
using CUE4Parse.UE4.Assets.Exports.SkeletalMesh;
using CUE4Parse.UE4.Assets.Exports.Texture;

namespace Cardinal.Seed;

/// <summary>
/// Turns a VRM model's hair into a game hairstyle for The Seed. Blender fits it onto the game's head (moved onto the
/// head bone, scaled from head to head), and it wears a game hair's look: that hair's material, its colour mask read
/// through a second UV set laid out the same way, and flat stand-ins for the textures that follow the model's own UVs.
/// The hair rides rigid on the head bone for now; spring bones come later.
/// </summary>
public static class VrmHair
{
    /// <summary>The game head the hair is sized for. Every head shares the same joints, so one size fits them all.</summary>
    const string Head = "SK_CHR_HJ001";

    /// <summary>
    /// Writes MESH.glb into the Seed project's Meshes folder and any stand-in textures into its Textures folder, plus a
    /// preview picture in Exports. Returns notes for the modder. Throws EditException when the license or the model says no.
    /// </summary>
    public static IReadOnlyList<string> Make(Game game, Settings settings, string model, string seed, string mesh, string like, bool personal)
    {
        if (!SeedProject.IsProject(seed))
            throw new EditException($"{seed} isn't a Seed project. Make one with seed new, or New project on The Seed tab.");
        var blender = settings.BlenderFile is { } found && File.Exists(found) ? found
            : throw new SetupException("vrm hair needs Blender 4.2 or newer, which is free from blender.org. Cardinal finds it by itself once it's installed, or give its blender.exe with setup --blender.");
        var verdict = Vrm.Judge(Vrm.License(model));
        if (!verdict.Shareable && !personal)
            throw new EditException(string.Join(" ", verdict.Reasons) + " Add --personal to build it for your own use only: the mod mustn't be shared.");
        var hair = Vrm.Parts(model).Where(p => p.Kind == "hair").Select(p => p.Mesh).Distinct().ToList();
        if (hair.Count == 0)
            throw new EditException($"{Path.GetFileName(model)} has no part Cardinal recognises as hair. vrm info lists its parts.");
        var face = Vrm.Parts(model).Where(p => p.Kind == "face").Select(p => p.Mesh).Distinct().ToList();

        var package = mesh.StartsWith("/Game/") ? mesh.Split('.')[0] : $"/Game/ROD/CHR/Humans/HeadGear/{mesh["SK_CHR_".Length..]}/{mesh}";
        var donor = like.StartsWith("/Game/") ? like.Split('.')[0]
            : game.Provider.Files.Keys.FirstOrDefault(f => f.EndsWith($"/{like}.uasset", StringComparison.OrdinalIgnoreCase)) is { } file
                ? AssetCopier.Spelled(game, "/Game/" + file[Game.ContentRoot.Length..^".uasset".Length])
                : throw new EditException($"The game has no hair called {like}.");
        if (game.Load<UObject>(AssetCopier.File(donor)) is not USkeletalMesh donorMesh || donorMesh.SkeletalMaterials.Length != 1)
            throw new EditException($"{like} isn't a hairstyle with one material, which is what vrm hair dresses the new hair in.");

        var work = Path.Combine(seed, "Saved", "Vrm");
        Directory.CreateDirectory(work);
        var script = Path.Combine(work, "fit_hair.py");
        File.WriteAllText(script, FitScript);
        var glb = Path.Combine(seed, SeedProject.MeshesFolder, package["/Game/".Length..] + ".glb");
        Directory.CreateDirectory(Path.GetDirectoryName(glb)!);
        var preview = Path.Combine(seed, SeedProject.ExportsFolder, Path.GetFileName(package) + ".png");
        Directory.CreateDirectory(Path.GetDirectoryName(preview)!);
        var job = new
        {
            Model = Path.GetFullPath(model), HeadBone = Vrm.HeadBone(model), Hair = hair, Face = face,
            Donor = Glb.Export(game, donor, work), GameHead = Glb.Export(game, Head, work),
            Slot = donorMesh.SkeletalMaterials[0].MaterialSlotName.Text, Out = glb, Preview = preview,
            Result = Path.Combine(work, "result.json"),
        };
        File.Delete(job.Result);
        var jobFile = Path.Combine(work, "job.json");
        File.WriteAllText(jobFile, JsonSerializer.Serialize(job));
        var (ok, output) = Tools.RunFile(blender, ["-b", "--factory-startup", "--python-exit-code", "1", "--python", script, "--", jobFile]);
        if (!ok || !File.Exists(job.Result))
            throw new IOException("Blender stopped before the hair was fitted. " + string.Join(Environment.NewLine, output.Split('\n').Where(l => l.Contains("Error")).TakeLast(5).Select(l => l.Trim())));
        var scale = JsonDocument.Parse(File.ReadAllText(job.Result)).RootElement.GetProperty("Scale").GetDouble();

        // The colour mask goes through the second UV set, which the hair now has laid out the donor's way. Every other
        // texture of the donor's own follows the first, the model's own UVs, so it gets a flat stand-in under the new name.
        var (theirs, mine) = (SeedProject.Number(donor), SeedProject.Number(package));
        var made = new List<string>();
        if (game.Load<UObject>(AssetCopier.File(donorMesh.SkeletalMaterials[0].MaterialInterface!.ResolvedObject!.GetPathName().Split('.')[0])) is UMaterialInstanceConstant material)
            foreach (var parameter in material.TextureParameterValues.Where(t => t.Name != "CustomMask"))
                if (parameter.ParameterValue?.ResolvedObject?.GetPathName().Split('.')[0] is { } texture && texture.Contains(theirs)
                    && game.Load<UObject>(AssetCopier.File(texture)) is UTexture2D original)
                {
                    var stand = Path.Combine(seed, SeedProject.TexturesFolder, texture.Replace(theirs, mine)["/Game/".Length..] + ".png");
                    Directory.CreateDirectory(Path.GetDirectoryName(stand)!);
                    Flat.Write(stand, original.PlatformData.SizeX, original.PlatformData.SizeY);
                    made.Add(Path.GetRelativePath(seed, stand));
                }

        var notes = new List<string>
        {
            $"Wrote {Path.GetRelativePath(seed, glb)}: {string.Join(" and ", hair)} from {Path.GetFileName(model)}, sized {scale.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}x to the game's head and riding on the head bone. A front and side view is in {Path.GetRelativePath(seed, preview)}.",
            $"It wears {like}'s material and colour mask, so the player's hair colours dye it.",
        };
        if (made.Count > 0)
            notes.Add($"Flat stand-ins for the textures that follow the model's own UVs: {string.Join(", ", made)}. Paint over them if you like.");
        notes.Add("Build the Seed project to cook it. It doesn't swing yet: spring bones are still to come.");
        if (!verdict.Shareable)
            notes.Add("Its license only allows a build for your own use. Don't upload this mod.");
        notes.AddRange(verdict.Asks.Select(a => "Confirm first: " + a));
        notes.AddRange(verdict.Credits.Select(c => "Credit in your mod's Read me and page: " + c));
        return notes;
    }

    // A flat stand-in: mid-grey, which reads as "nothing special here" for the game's shading maps (a flat normal, no
    // highlight). Written as a PNG by hand, since Cardinal carries no image library. Tiny, too: it's all one colour.
    static class Flat
    {
        public static void Write(string file, int width, int height)
        {
            using var png = new BinaryWriter(File.Create(file));
            png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
            Chunk(png, "IHDR", [.. Big(width), .. Big(height), 8, 6, 0, 0, 0]);
            var row = new byte[1 + width * 4];
            for (var x = 0; x < width; x++)
                (row[1 + x * 4], row[2 + x * 4], row[3 + x * 4], row[4 + x * 4]) = (128, 128, 128, 255);
            using var raw = new MemoryStream();
            using (var zip = new System.IO.Compression.ZLibStream(raw, System.IO.Compression.CompressionLevel.Optimal, true))
                for (var y = 0; y < height; y++)
                    zip.Write(row);
            Chunk(png, "IDAT", raw.ToArray());
            Chunk(png, "IEND", []);
        }

        static byte[] Big(int value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];

        static void Chunk(BinaryWriter png, string type, byte[] data)
        {
            var named = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
            png.Write(Big(data.Length));
            png.Write(named);
            png.Write(Big((int)System.IO.Hashing.Crc32.HashToUInt32(named)));
        }
    }

    // Runs inside Blender, headless.
    const string FitScript = """
        import bpy, json, sys, mathutils

        job = json.load(open(sys.argv[sys.argv.index("--") + 1], encoding="utf-8"))
        bpy.ops.wm.read_factory_settings(use_empty=True)

        # The importer adds an Icosphere as a bone shape; it's no part of anything.
        def imported(path):
            before = set(bpy.data.objects)
            bpy.ops.import_scene.gltf(filepath=path)
            return [o for o in bpy.data.objects if o not in before and not o.name.startswith("Icosphere")]

        # Measured on the evaluated meshes in world space: a skinned mesh's own bound box ignores what its armature does.
        def bounds(objs):
            depsgraph = bpy.context.evaluated_depsgraph_get()
            pts = [o.matrix_world @ v.co for o in objs for v in o.evaluated_get(depsgraph).to_mesh().vertices]
            return (mathutils.Vector([min(p[i] for p in pts) for i in range(3)]),
                    mathutils.Vector([max(p[i] for p in pts) for i in range(3)]))

        # The donor gives the game's skeleton, and the line its colour mask is laid out along: the mask is read through
        # the second UV set, v running straight down from crown to tips, u picking the dye.
        game = imported(job["Donor"])
        armature = next(o for o in game if o.type == "ARMATURE")
        donor = next(o for o in game if o.type == "MESH")
        dm = donor.evaluated_get(bpy.context.evaluated_depsgraph_get()).to_mesh()
        uv1 = dm.uv_layers[1].data
        pairs = [((donor.matrix_world @ dm.vertices[l.vertex_index].co).z, uv1[l.index].uv) for l in dm.loops]
        mean_z = sum(z for z, _ in pairs) / len(pairs)
        mean_v = sum(uv.y for _, uv in pairs) / len(pairs)
        slope = sum((z - mean_z) * (uv.y - mean_v) for z, uv in pairs) / sum((z - mean_z) ** 2 for z, _ in pairs)
        dye = sorted(uv.x for _, uv in pairs)[len(pairs) // 2]
        for o in game:
            if o.type == "MESH":
                bpy.data.objects.remove(o)
        heads = [o for o in imported(job["GameHead"]) if o.type == "MESH"]
        game_head = armature.matrix_world @ armature.data.bones["head"].head_local
        glo, ghi = bounds(heads)

        model = imported(job["Model"])
        model_arm = next(o for o in model if o.type == "ARMATURE")
        model_head = model_arm.matrix_world @ model_arm.data.bones[job["HeadBone"]].head_local
        faces = [o for o in model if o.type == "MESH" and o.data.name in job["Face"]]
        # Heads differ in size more than in anything else, so the hair scales by head height.
        scale = 1.0
        if faces:
            mlo, mhi = bounds(faces)
            scale = (ghi.z - glo.z) / (mhi.z - mlo.z)

        # Each hair mesh, baked in its rest pose into world space, then moved from the model's head onto the game's.
        fit = mathutils.Matrix.Translation(game_head) @ mathutils.Matrix.Scale(scale, 4) @ mathutils.Matrix.Translation(-model_head)
        depsgraph = bpy.context.evaluated_depsgraph_get()
        parts = []
        for o in model:
            if o.type == "MESH" and o.data.name in job["Hair"]:
                baked = bpy.data.meshes.new_from_object(o.evaluated_get(depsgraph))
                baked.transform(o.matrix_world)
                baked.transform(fit)
                part = bpy.data.objects.new(o.name, baked)
                bpy.context.collection.objects.link(part)
                parts.append(part)
        for o in model:
            bpy.data.objects.remove(o)
        bpy.ops.object.select_all(action="DESELECT")
        for p in parts:
            p.select_set(True)
        bpy.context.view_layer.objects.active = parts[0]
        if len(parts) > 1:
            bpy.ops.object.join()
        hair = bpy.context.view_layer.objects.active
        hair.name = hair.data.name = "Hair"

        # Rigid on the head: every vertex follows the head bone.
        for layer in list(hair.data.uv_layers)[1:]:
            hair.data.uv_layers.remove(layer)
        mask = hair.data.uv_layers.new(name="Mask")
        for loop in hair.data.loops:
            z = (hair.matrix_world @ hair.data.vertices[loop.vertex_index].co).z
            mask.data[loop.index].uv = (dye, min(0.98, max(0.02, mean_v + slope * (z - mean_z))))
        hair.vertex_groups.clear()
        hair.vertex_groups.new(name="head").add(range(len(hair.data.vertices)), 1.0, "REPLACE")
        hair.parent = armature
        hair.modifiers.new("Armature", "ARMATURE").object = armature
        # The donor's own material lingers after its mesh is gone; reusing it keeps the slot's name exact.
        material = bpy.data.materials.get(job["Slot"]) or bpy.data.materials.new(job["Slot"])
        hair.data.materials.clear()
        hair.data.materials.append(material)

        # A preview from the front and the side, on the game's head, side by side.
        scene = bpy.context.scene
        scene.render.engine = "BLENDER_WORKBENCH"
        scene.render.resolution_x, scene.render.resolution_y = 1280, 640
        cam = bpy.data.objects.new("Cam", bpy.data.cameras.new("Cam"))
        bpy.context.collection.objects.link(cam)
        scene.camera = cam
        for o in [hair] + heads:
            twin = o.copy()
            bpy.context.collection.objects.link(twin)
            twin.parent = None
            twin.modifiers.clear()
            twin.matrix_world = mathutils.Matrix.Translation((0.6, 0, 0)) @ mathutils.Matrix.Translation(game_head) @ mathutils.Matrix.Rotation(1.5708, 4, "Z") @ mathutils.Matrix.Translation(-game_head) @ o.matrix_world
        cam.data.type = "ORTHO"
        cam.data.ortho_scale = 1.2
        cam.location = game_head + mathutils.Vector((0.3, -2, 0.02))
        cam.rotation_euler = (1.5708, 0, 0)
        scene.render.filepath = job["Preview"]
        bpy.ops.render.render(write_still=True)

        for o in heads:
            bpy.data.objects.remove(o)
        bpy.ops.object.select_all(action="DESELECT")
        armature.select_set(True)
        hair.select_set(True)
        bpy.ops.export_scene.gltf(filepath=job["Out"], export_format="GLB", use_selection=True, export_skins=True,
                                  export_morph=False, export_animations=False)
        json.dump({"Scale": scale}, open(job["Result"], "w"))
        """;
}
