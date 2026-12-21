using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using Cardinal.Mods;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.Animation;
using CUE4Parse.UE4.Assets.Exports.SkeletalMesh;
using CUE4Parse.UE4.Objects.Core.Math;

namespace Cardinal.Seed;

/// <summary>
/// Writes a game skeletal mesh as binary glTF with the game's own rig, joint for joint, so a modder can reshape it in
/// Blender and The Seed can build it back. Unreal's glTF import reads these joints back exactly.
/// </summary>
public static class Glb
{
    // glTF is metres, Y up and right-handed; Unreal is centimetres, Z up and left-handed. Swapping Y and Z mirrors one into
    // the other, and the quaternion's W flips with the mirror. Triangles keep their order: the mirror and the handedness
    // cancel out, which is the least intuitive line in this file (・_・;)
    const float Metre = 0.01f;

    static Vector3 Point(FVector v) => new(v.X * Metre, v.Z * Metre, v.Y * Metre);
    static Vector3 Direction(float x, float y, float z) => Vector3.Normalize(new Vector3(x, z, y));

    /// <summary>Writes the game mesh, a /Game path or just its name (SK_CHR_HG001001), to folder as NAME.glb, and returns that file.</summary>
    public static string Export(Game game, string mesh, string folder)
    {
        var file = mesh.StartsWith("/Game/") ? AssetCopier.File(mesh.Split('.')[0])
            : game.Provider.Files.Keys.FirstOrDefault(f => f.StartsWith(Game.ContentRoot) && f.EndsWith("/" + mesh + ".uasset", StringComparison.OrdinalIgnoreCase))
              ?? throw new EditException($"The game has no mesh called {mesh}.");
        if (!game.Provider.Files.ContainsKey(file) || game.Load<UObject>(file) is not USkeletalMesh skeletal)
            throw new EditException($"{mesh} isn't a skeletal mesh in the game.");
        Directory.CreateDirectory(folder);
        var glb = Path.Combine(folder, skeletal.Name + ".glb");
        Write(skeletal, glb);
        return glb;
    }

    public static void Write(USkeletalMesh mesh, string file)
    {
        var lod = mesh.LODModels?.FirstOrDefault(l => !l.SkipLod) ?? throw new EditException($"{mesh.Name} has no mesh data to export.");
        var bones = mesh.ReferenceSkeleton.FinalRefBoneInfo;
        var pose = mesh.ReferenceSkeleton.FinalRefBonePose;
        var count = lod.NumVertices > 0 ? lod.NumVertices : lod.VertexBufferGPUSkin.GetVertexCount();
        var bin = new MemoryStream();
        var views = new JsonArray();
        var accessors = new JsonArray();

        int View(byte[] bytes)
        {
            while (bin.Length % 4 != 0)
                bin.WriteByte(0);
            views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = bin.Length, ["byteLength"] = bytes.Length });
            bin.Write(bytes);
            return views.Count - 1;
        }

        int Accessor(byte[] bytes, int component, int items, string type, bool normalized = false, float[]? min = null, float[]? max = null)
        {
            var accessor = new JsonObject { ["bufferView"] = View(bytes), ["componentType"] = component, ["count"] = items, ["type"] = type };
            if (normalized)
                accessor["normalized"] = true;
            if (min is not null)
                (accessor["min"], accessor["max"]) = (new JsonArray(min.Select(f => (JsonNode)f).ToArray()), new JsonArray(max!.Select(f => (JsonNode)f).ToArray()));
            accessors.Add(accessor);
            return accessors.Count - 1;
        }

        // Unreal 5.3's glTF reader can't take sparse accessors, so a morph is written whole: a delta for every vertex.
        int Deltas(int items, IEnumerable<(int Index, Vector3 Delta)> deltas)
        {
            var values = new float[items * 3];
            foreach (var (index, delta) in deltas)
                (values[index * 3], values[index * 3 + 1], values[index * 3 + 2]) = (delta.X, delta.Y, delta.Z);
            return Accessor(Bytes(values), 5126, items, "VEC3", false, [Min(values, 0), Min(values, 1), Min(values, 2)], [Max(values, 0), Max(values, 1), Max(values, 2)]);
        }

        // Vertices: each section's bone map turns its local bone numbers into the mesh's.
        var positions = new float[count * 3];
        var normals = new float[count * 3];
        var uvSets = Math.Max(1, lod.NumTexCoords);
        var uvs = Enumerable.Range(0, uvSets).Select(_ => new float[count * 2]).ToArray();
        var influences = new List<(ushort Bone, float Weight)>[count];
        var section = 0;
        for (var i = 0; i < count; i++)
        {
            while (i >= lod.Sections[section].BaseVertexIndex + lod.Sections[section].NumVertices)
                section++;
            FSkelMeshVertexBase vertex = lod.VertexBufferGPUSkin.bUseFullPrecisionUVs ? lod.VertexBufferGPUSkin.VertsFloat[i] : lod.VertexBufferGPUSkin.VertsHalf[i];
            var p = Point(vertex.Pos);
            (positions[i * 3], positions[i * 3 + 1], positions[i * 3 + 2]) = (p.X, p.Y, p.Z);
            var z = (FVector4)vertex.Normal[2];
            var n = Direction(z.X, z.Y, z.Z);
            (normals[i * 3], normals[i * 3 + 1], normals[i * 3 + 2]) = (n.X, n.Y, n.Z);
            for (var set = 0; set < uvSets; set++)
                (uvs[set][i * 2], uvs[set][i * 2 + 1]) = (vertex.UVs[set].U, vertex.UVs[set].V);
            var map = lod.Sections[section].BoneMap;
            var scale = vertex.Infs!.bUse16BitBoneWeight ? 1f / ushort.MaxValue : 1f / byte.MaxValue;
            influences[i] = vertex.Infs.BoneWeight.Select((w, k) => (map[vertex.Infs.BoneIndex[k]], w * scale)).Where(x => x.Item2 > 0).ToList();
        }

        // Each section owns a run of vertices, so each primitive gets just its own run, with indices counted from its start.
        // Cooked morphs sit compressed in the render data until CUE4Parse is asked to unpack them.
        mesh.PopulateMorphTargetVerticesData();
        var morphs = mesh.MorphTargets.Select(r => r.Load<UMorphTarget>())
            .Where(m => m is { MorphLODModels: [{ Vertices.Length: > 0 }, ..] }).Select(m => (m!.Name, m.MorphLODModels[0].Vertices)).ToList();
        var sets = (influences.Max(f => f.Count) + 3) / 4;
        var colours = lod.ColorVertexBuffer is { Data.Length: > 0 } buffer ? buffer.Data : null;
        var indices = lod.Indices!.Buffer!;
        var primitives = new JsonArray();
        foreach (var part in lod.Sections)
        {
            var first = (int)part.BaseVertexIndex;
            var n = part.NumVertices;
            float[] Slice(float[] all, int width) => all[(first * width)..((first + n) * width)];
            var at = Slice(positions, 3);
            var attributes = new JsonObject
            {
                ["POSITION"] = Accessor(Bytes(at), 5126, n, "VEC3", false, [Min(at, 0), Min(at, 1), Min(at, 2)], [Max(at, 0), Max(at, 1), Max(at, 2)]),
                ["NORMAL"] = Accessor(Bytes(Slice(normals, 3)), 5126, n, "VEC3"),
            };
            for (var set = 0; set < uvSets; set++)
                attributes["TEXCOORD_" + set] = Accessor(Bytes(Slice(uvs[set], 2)), 5126, n, "VEC2");
            if (colours is not null)
            {
                // FColor is stored BGRA; glTF wants RGBA, as plain bytes so nothing gets gamma-shifted on the way.
                var rgba = new byte[n * 4];
                for (var i = 0; i < n; i++)
                    (rgba[i * 4], rgba[i * 4 + 1], rgba[i * 4 + 2], rgba[i * 4 + 3]) = (colours[first + i].R, colours[first + i].G, colours[first + i].B, colours[first + i].A);
                attributes["COLOR_0"] = Accessor(rgba, 5121, n, "VEC4", true);
            }
            for (var set = 0; set < sets; set++)
            {
                var joints = new ushort[n * 4];
                var weights = new float[n * 4];
                for (var i = 0; i < n; i++)
                    for (var k = 0; k < 4 && set * 4 + k < influences[first + i].Count; k++)
                        (joints[i * 4 + k], weights[i * 4 + k]) = influences[first + i][set * 4 + k];
                attributes["JOINTS_" + set] = Accessor(Bytes(joints), 5123, n, "VEC4");
                attributes["WEIGHTS_" + set] = Accessor(Bytes(weights), 5126, n, "VEC4");
            }
            var triangles = new uint[part.NumTriangles * 3];
            for (var i = 0; i < triangles.Length; i++)
                triangles[i] = indices[part.BaseIndex + i] - (uint)first;
            var primitive = new JsonObject
            {
                ["attributes"] = attributes, ["indices"] = Accessor(Bytes(triangles), 5125, triangles.Length, "SCALAR"),
                ["material"] = (int)part.MaterialIndex,
            };
            // glTF wants every primitive to carry every target, so a morph that misses this section is all zeros here.
            if (morphs.Count > 0)
                primitive["targets"] = new JsonArray(morphs.Select(m =>
                {
                    var moved = m.Vertices.Where(d => d.SourceIdx >= first && d.SourceIdx < first + n).ToList();
                    return (JsonNode)new JsonObject
                    {
                        ["POSITION"] = Deltas(n, moved.Select(d => ((int)d.SourceIdx - first, Point(d.PositionDelta)))),
                        ["NORMAL"] = Deltas(n, moved.Select(d => ((int)d.SourceIdx - first, new Vector3(d.TangentZDelta.X, d.TangentZDelta.Z, d.TangentZDelta.Y)))),
                    };
                }).ToArray());
            primitives.Add(primitive);
        }
        var targetNames = new JsonArray(morphs.Select(m => (JsonNode)m.Name).ToArray());

        // Joints: one node per bone with the game's own local transform, and inverse bind matrices from the same numbers.
        var nodes = new JsonArray();
        var world = new Matrix4x4[bones.Length];
        var inverse = new float[bones.Length * 16];
        for (var b = 0; b < bones.Length; b++)
        {
            var t = pose[b];
            // A few of the game's rotations are a hair off unit length; glTF insists on unit ones.
            var rotation = Quaternion.Normalize(new Quaternion(t.Rotation.X, t.Rotation.Z, t.Rotation.Y, -t.Rotation.W));
            var translation = Point(t.Translation);
            var scale = new Vector3(t.Scale3D.X, t.Scale3D.Z, t.Scale3D.Y);
            var local = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(translation);
            world[b] = bones[b].ParentIndex >= 0 ? local * world[bones[b].ParentIndex] : local;
            Matrix4x4.Invert(world[b], out var inv);
            float[] m = [inv.M11, inv.M12, inv.M13, inv.M14, inv.M21, inv.M22, inv.M23, inv.M24, inv.M31, inv.M32, inv.M33, inv.M34, inv.M41, inv.M42, inv.M43, inv.M44];
            m.CopyTo(inverse, b * 16);
            var node = new JsonObject
            {
                ["name"] = bones[b].Name.Text,
                ["rotation"] = new JsonArray(rotation.X, rotation.Y, rotation.Z, rotation.W),
                ["translation"] = new JsonArray(translation.X, translation.Y, translation.Z),
            };
            if (scale != Vector3.One)
                node["scale"] = new JsonArray(scale.X, scale.Y, scale.Z);
            var children = Enumerable.Range(0, bones.Length).Where(c => bones[c].ParentIndex == b).ToArray();
            if (children.Length > 0)
                node["children"] = new JsonArray(children.Select(c => (JsonNode)c).ToArray());
            nodes.Add(node);
        }
        var roots = Enumerable.Range(0, bones.Length).Where(b => bones[b].ParentIndex < 0).ToArray();
        nodes.Add(new JsonObject { ["name"] = mesh.Name, ["mesh"] = 0, ["skin"] = 0 });

        var gltf = new JsonObject
        {
            ["asset"] = new JsonObject { ["version"] = "2.0", ["generator"] = "Cardinal" },
            ["scene"] = 0,
            ["scenes"] = new JsonArray(new JsonObject { ["nodes"] = new JsonArray([.. roots.Select(r => (JsonNode)r), bones.Length]) }),
            ["nodes"] = nodes,
            ["skins"] = new JsonArray(new JsonObject
            {
                ["joints"] = new JsonArray(Enumerable.Range(0, bones.Length).Select(b => (JsonNode)b).ToArray()),
                ["skeleton"] = roots[0],
                ["inverseBindMatrices"] = Accessor(Bytes(inverse), 5126, bones.Length, "MAT4"),
            }),
            // Materials are named after the mesh's slots, which Unreal's import turns back into slot names.
            ["materials"] = new JsonArray(mesh.SkeletalMaterials.Select(m => (JsonNode)new JsonObject { ["name"] = m.MaterialSlotName.Text }).ToArray()),
            ["meshes"] = new JsonArray(new JsonObject
            {
                ["name"] = mesh.Name, ["primitives"] = primitives,
                ["weights"] = new JsonArray(morphs.Select(_ => (JsonNode)0f).ToArray()),
                ["extras"] = new JsonObject { ["targetNames"] = targetNames },
            }),
            ["accessors"] = accessors,
            ["bufferViews"] = views,
            ["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = (bin.Length + 3) / 4 * 4 }),
        };

        var json = Encoding.UTF8.GetBytes(gltf.ToJsonString());
        var jsonLength = (json.Length + 3) / 4 * 4;
        var binLength = (int)((bin.Length + 3) / 4 * 4);
        using var output = new BinaryWriter(File.Create(file));
        output.Write(0x46546C67u);
        output.Write(2u);
        output.Write((uint)(12 + 8 + jsonLength + 8 + binLength));
        output.Write((uint)jsonLength);
        output.Write(0x4E4F534Au);
        output.Write(json);
        output.Write(Enumerable.Repeat((byte)' ', jsonLength - json.Length).ToArray());
        output.Write((uint)binLength);
        output.Write(0x004E4942u);
        output.Write(bin.GetBuffer(), 0, (int)bin.Length);
        output.Write(new byte[binLength - bin.Length]);
    }

    /// <summary>The JSON half of a .glb, for reading its joints and materials.</summary>
    public static JsonNode Json(string file)
    {
        using var reader = new BinaryReader(File.OpenRead(file));
        if (reader.ReadUInt32() != 0x46546C67u)
            throw new EditException($"{file} isn't a binary glTF (.glb) file.");
        reader.ReadBytes(8);
        var length = reader.ReadInt32();
        reader.ReadUInt32();
        return JsonNode.Parse(reader.ReadBytes(length))!;
    }

    static byte[] Bytes<T>(T[] values) where T : unmanaged => System.Runtime.InteropServices.MemoryMarshal.AsBytes(values.AsSpan()).ToArray();
    static float Min(float[] xyz, int axis) => Enumerable.Range(0, xyz.Length / 3).Min(i => xyz[i * 3 + axis]);
    static float Max(float[] xyz, int axis) => Enumerable.Range(0, xyz.Length / 3).Max(i => xyz[i * 3 + axis]);
}
