using System.Runtime.InteropServices;
using CUE4Parse.ACL;
using CUE4Parse.UE4.Assets.Exports.Animation;
using CUE4Parse.UE4.Assets.Exports.Animation.ACL;
using CUE4Parse.UE4.Objects.Core.Math;

namespace Cardinal.Skills;

/// <summary>
/// One animation sequence decoded into every bone's local transform at every sample, ready to pose. Only ACL, which
/// is all this game uses; anything else is refused instead of guessed at.
/// </summary>
public sealed class Motion
{
    readonly FReferenceSkeleton skeleton;
    readonly FTransform[] atoms;
    readonly int[] trackOf;
    readonly int samples;
    readonly float sampleRate;

    Motion(FReferenceSkeleton skeleton, FTransform[] atoms, int[] trackOf, int samples, float sampleRate)
    {
        this.skeleton = skeleton;
        this.atoms = atoms;
        this.trackOf = trackOf;
        this.samples = samples;
        this.sampleRate = sampleRate;
    }

    // The same call CUE4Parse's own converter makes, minus the converter and the image libraries it drags along.
    [DllImport(ACLNative.LIB_NAME)]
    static extern void nReadACLData(IntPtr tracks, FTransform[] refPoses, FTrackToSkeletonMap[] trackMap, [Out] FTransform[] atoms);

    /// <summary>Decodes a sequence on its skeleton, which callers share: the hero's has 23,914 bones, far too many to reload each time.</summary>
    public static Motion Load(UAnimSequence sequence, FReferenceSkeleton skeleton)
    {
        if (sequence.CompressedDataStructure is not FACLCompressedAnimData acl)
            throw new NotSupportedException($"{sequence.Name} isn't ACL-compressed, and that's the only kind Cardinal decodes.");
        if (sequence.IsValidAdditive())
            throw new NotSupportedException($"{sequence.Name} is an additive animation, which only means something layered on another.");
        // CUE4Parse reaches for the native library as soon as it unpacks the tracks, not just when they're decoded.
        try
        {
            using var tracks = acl.GetCompressedTracks();
            var header = tracks.GetTracksHeader();
            var samples = (int) header.NumSamples;
            var trackMap = sequence.GetTrackMap();
            var atoms = new FTransform[trackMap.Length * samples];
            nReadACLData(tracks.Handle, skeleton.FinalRefBonePose, trackMap, atoms);
            var trackOf = Enumerable.Range(0, skeleton.FinalRefBoneInfo.Length).Select(sequence.FindTrackForBoneIndex).ToArray();
            return new Motion(skeleton, atoms, trackOf, samples, header.SampleRate);
        }
        catch (DllNotFoundException)
        {
            throw new SetupException("CUE4Parse-Natives.dll is missing from Cardinal's folder, and it's what decodes the game's animation.");
        }
    }

    public int Bone(string name) =>
        Array.FindIndex(skeleton.FinalRefBoneInfo, b => b.Name.Text.Equals(name, StringComparison.OrdinalIgnoreCase)) is var index and >= 0
            ? index
            : throw new KeyNotFoundException($"The skeleton has no bone {name}.");

    /// <summary>
    /// Where a bone sits at a time in seconds, relative to the character's mesh, walking up through every parent.
    /// Between samples it blends the two neighbours, the way the game would see it at a higher frame rate.
    /// </summary>
    public (FVector Position, FQuat Rotation) Pose(int bone, float seconds)
    {
        var at = Math.Clamp(seconds * sampleRate, 0, samples - 1);
        var first = (int) at;
        var second = Math.Min(first + 1, samples - 1);
        var blend = at - first;

        var position = FVector.ZeroVector;
        var rotation = FQuat.Identity;
        for (var b = bone; b >= 0; b = skeleton.FinalRefBoneInfo[b].ParentIndex)
        {
            var local = Local(b, first, second, blend);
            position = local.Rotation.RotateVector(position * local.Scale3D) + local.Translation;
            rotation = local.Rotation * rotation;
        }
        rotation.Normalize();
        return (position, rotation);
    }

    FTransform Local(int bone, int first, int second, float blend)
    {
        var track = trackOf[bone];
        if (track < 0)
            return skeleton.FinalRefBonePose[bone];
        var a = atoms[track * samples + first];
        var b = atoms[track * samples + second];
        // Neighbouring quaternions can point opposite ways for the same rotation; flip one so the blend takes the short road.
        var q = b.Rotation;
        if (a.Rotation.X * q.X + a.Rotation.Y * q.Y + a.Rotation.Z * q.Z + a.Rotation.W * q.W < 0)
            q = new FQuat(-q.X, -q.Y, -q.Z, -q.W);
        var rotation = new FQuat(a.Rotation.X + (q.X - a.Rotation.X) * blend, a.Rotation.Y + (q.Y - a.Rotation.Y) * blend,
            a.Rotation.Z + (q.Z - a.Rotation.Z) * blend, a.Rotation.W + (q.W - a.Rotation.W) * blend);
        rotation.Normalize();
        return new FTransform(rotation, a.Translation + (b.Translation - a.Translation) * blend, a.Scale3D + (b.Scale3D - a.Scale3D) * blend);
    }
}
