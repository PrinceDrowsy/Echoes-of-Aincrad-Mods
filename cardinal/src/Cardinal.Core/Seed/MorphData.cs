using System.Text;
using CUE4Parse.Compression;
using CUE4Parse.UE4.Assets.Exports.Animation;
using CUE4Parse.UE4.Assets.Exports.SkeletalMesh;
using OodleDotNet;

namespace Cardinal.Seed;

/// <summary>
/// An outfit's MorphData: MorphTools' runtime copy of its body-shape morphs (BS_BOD_Chest and friends), which the game
/// reads when it bakes the hero's outfit onto the body sliders. Same deltas as the mesh's own morph targets, keyed by
/// its vertex order, so a reshaped outfit needs a fresh one: nobody else's vertices line up with it.
/// </summary>
public static class MorphData
{
    // Unreal's compressed archive, version 2: a 64-bit tag, the block size, a format byte (2 for Oodle), then sizes.
    const ulong Tag = 0x222222229E2A83C1;
    const int Block = 131072;

    /// <summary>The Data bytes for the mesh's morphs: its one LOD, packed the way the game's own outfits are.</summary>
    public static byte[] Write(USkeletalMesh mesh)
    {
        mesh.PopulateMorphTargetVerticesData();
        var sections = mesh.LODModels![0].Sections;
        var morphs = mesh.MorphTargets.Select(r => r.Load<UMorphTarget>())
            .Where(m => m is { MorphLODModels: [{ Vertices.Length: > 0 }, ..] }).ToList();
        using var raw = new MemoryStream();
        using (var w = new BinaryWriter(raw, Encoding.ASCII, true))
        {
            w.Write(0);
            w.Write(morphs.Count);
            foreach (var morph in morphs)
            {
                var deltas = morph!.MorphLODModels[0].Vertices;
                Name(w, morph.Name);
                w.Write(1);
                w.Write(deltas.Length);
                foreach (var d in deltas)
                {
                    w.Write(d.PositionDelta.X); w.Write(d.PositionDelta.Y); w.Write(d.PositionDelta.Z);
                    w.Write(d.TangentZDelta.X); w.Write(d.TangentZDelta.Y); w.Write(d.TangentZDelta.Z);
                    w.Write(d.SourceIdx);
                }
                w.Write(deltas.Length);
                w.Write(deltas.Length);
                var touched = Enumerable.Range(0, sections.Length).Where(s => deltas.Any(d =>
                    d.SourceIdx >= sections[s].BaseVertexIndex && d.SourceIdx < sections[s].BaseVertexIndex + sections[s].NumVertices)).ToList();
                w.Write(touched.Count);
                touched.ForEach(w.Write);
                Name(w, morph.Name);
            }
            w.Seek(0, SeekOrigin.Begin);
            w.Write((int)raw.Length - 4);
        }
        return Pack(raw.ToArray());
    }

    static void Name(BinaryWriter w, string name)
    {
        w.Write(name.Length + 1);
        w.Write(Encoding.ASCII.GetBytes(name));
        w.Write((byte)0);
    }

    // The game's own come as one little archive per 128 KB block, back to back, so these do too.
    static byte[] Pack(byte[] raw)
    {
        var oodle = OodleHelper.Instance ?? throw new InvalidOperationException("Oodle isn't loaded.");
        using var packed = new MemoryStream();
        using var w = new BinaryWriter(packed);
        for (var at = 0; at < raw.Length; at += Block)
        {
            var piece = raw.AsSpan(at, Math.Min(Block, raw.Length - at));
            var room = new byte[piece.Length + 274 * ((piece.Length + 262143) / 262144) + 1024];
            var size = (int)oodle.Compress(OodleCompressor.Kraken, OodleCompressionLevel.Normal, piece, room);
            w.Write(Tag);
            w.Write((long)Block);
            w.Write((byte)2);
            for (var i = 0; i < 2; i++)
            {
                w.Write((long)size);
                w.Write((long)piece.Length);
            }
            w.Write(room, 0, size);
        }
        return packed.ToArray();
    }
}
