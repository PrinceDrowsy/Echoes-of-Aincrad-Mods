using CUE4Parse.UE4.Assets.Exports.Animation;
using CUE4Parse.UE4.Objects.GameplayTags;
using CUE4Parse.UE4.Objects.UObject;
using Cardinal.Maps;
using Cardinal.Tables;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Cardinal.Skills;

/// <summary>
/// A stretch of a montage where something is switched on: a hit, an input buffer, invincibility, forced movement, or
/// an instant cue like rumble (End equals Start). Times are montage seconds. Settings are the notify's own values,
/// as the game stores them, such as a hit's box size and socket.
/// </summary>
public sealed record SkillWindow(string Kind, double Start, double End, JObject Settings);

/// <summary>The weapon grip's place and turn at one moment, relative to the character's mesh, in centimetres.</summary>
public sealed record GripSample(double Time, Vector3 Position, double[] Rotation);

public sealed record SkillMontage(string Asset, double Length, IReadOnlyList<SkillWindow> Windows, IReadOnlyList<GripSample> Grip);

/// <summary>What sword skill data adds to an action: its name in the game's language, and its reach.</summary>
public sealed record SkillInfo(string Name, double Range, double RangeAngle);

/// <summary>An action's montage paths for each body, before any montage is read. Id is the end of the tag.</summary>
public sealed record SkillRow(string Id, string Tag, string Weapon, IReadOnlyList<string> Male, IReadOnlyList<string> Female, SkillInfo? Skill);

/// <summary>
/// One thing the hero does with a weapon, from a normal swing to a parry slash or a sword skill, with each body's
/// montages: when everything happens, and the path the weapon hand takes. The grip, not a sword tip: the equipped
/// weapon decides the blade's length, and a player's real hand is the grip anyway. Name, Range and RangeAngle come
/// from the sword skill data when the action is a sword skill. Missing lists montages the tables name but this copy
/// of the game doesn't have, such as DLC partners' combination slashes without the DLC.
/// </summary>
public sealed record SkillAction(string Id, string Tag, string Name, string Weapon, double? Range, double? RangeAngle,
    IReadOnlyList<SkillMontage> Male, IReadOnlyList<SkillMontage> Female, IReadOnlyList<string> Missing);

/// <summary>
/// Reads the hero's actions from the two places the game keeps their montages: the DT_SkillAnims tables, one per
/// body and weapon, and each sword skill's ability, whose SkillMontages hold the rest. The rapier's skills live only
/// in their abilities, and the axe's only in the tables (Chain Angler's ability picks its montage in code), so
/// either one alone misses half.
/// </summary>
public sealed class SkillActions(Game game)
{
    const string TablePrefix = "DT_SkillAnims_";
    const string SkillFolder = "ROD/DataAssets/GameplayAbilities/SwordSkill/";
    public const string GripBone = "weapon_socket_r";
    public const double SampleRate = 60;

    // Notify classes worth exporting, by the name Full Dive will know them by. Sounds, particles, camera shakes and
    // material tweaks are only show.
    static readonly Dictionary<string, string> Kinds = new()
    {
        ["RODANS_CharacterAttack"] = "hit",
        ["RODANS_HeroDeferredInputState"] = "input",
        ["ANS_SetBattleInvincible_C"] = "invincible",
        ["ANS_AvatarForcedMotion_C"] = "forced-motion",
        ["ANS_AvatarAttackForcedMotion_C"] = "forced-motion",
        ["RODAN_PlayForceFeedbackEffect"] = "rumble",
    };

    // Results only. Decoded animations are a megabyte or two each, so they live just as long as one montage needs them.
    readonly Dictionary<string, SkillMontage> montages = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, FReferenceSkeleton> skeletons = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every action, male and female rows joined by tag. Reading the tables and abilities is quick; montages wait for Load.</summary>
    public IReadOnlyList<SkillRow> List()
    {
        var rows = new Dictionary<(string Weapon, string Tag), (List<string> Male, List<string> Female)>();
        (List<string> Male, List<string> Female) Row(string weapon, string tag) =>
            rows.TryGetValue((weapon, tag), out var row) ? row : rows[(weapon, tag)] = ([], []);

        foreach (var source in TableCatalog.Discover(game).Where(s => s.Name.StartsWith(TablePrefix)))
        {
            // DT_SkillAnims_Female_TwoHandedSword: body, then weapon. Row keys can't be trusted (ChainAgnler, bless them).
            var parts = source.Name[TablePrefix.Length..].Split('_', 2);
            foreach (var tableRow in source.Load(game).Rows)
            {
                var tag = tableRow.Fields.SelectToken("SkillTag.TagName")?.Value<string>();
                if (string.IsNullOrEmpty(tag) || tag == "None")
                    continue;
                var paths = tableRow.Fields["Animations"]?.Select(a => a.Value<string>("AssetPathName")).OfType<string>().Where(p => p is not ("" or "None")) ?? [];
                var row = Row(parts[1], tag);
                (parts[0] == "Female" ? row.Female : row.Male).AddRange(paths);
            }
        }

        var skills = new Dictionary<string, SkillInfo>();
        foreach (var path in game.FindFiles(SkillFolder, ".uasset"))
        {
            var data = game.Package(path).GetExports().FirstOrDefault(e => e.ExportType == "RODSwordSkillData");
            if (data is null)
                continue;
            // WeaponType is None on every one-handed sword skill, the enum's default nobody changed. The folder never lies.
            var weapon = path[(path.IndexOf(SkillFolder) + SkillFolder.Length)..].Split('/')[0];
            var tag = data.GetOrDefault<FGameplayTag>("Tag").TagName.Text;
            skills[tag] = new SkillInfo(game.Text(data.GetOrDefault<FName>("NameKey").Text) ?? data.Name,
                data.GetOrDefault<float>("Range"), data.GetOrDefault<float>("RangeAngle"));
            var row = Row(weapon, tag);
            if (row.Male.Count + row.Female.Count > 0 || data.GetOrDefault<FPackageIndex>("ActivationAbility") is not { IsNull: false } ability)
                continue;
            foreach (var montage in ability.Load<UClass>()!.ClassDefaultObject.Load()!.GetOrDefault<FPackageIndex[]>("SkillMontages", []))
            {
                var montagePath = montage.ResolvedObject!.GetPathName();
                (montagePath.Contains("/Female/") ? row.Female : row.Male).Add(montagePath);
            }
        }

        return rows.Select(r => new SkillRow(r.Key.Tag.Split('.')[^1], r.Key.Tag, r.Key.Weapon, r.Value.Male, r.Value.Female,
                skills.GetValueOrDefault(r.Key.Tag)))
            .OrderBy(r => r.Weapon).ThenBy(r => r.Id).ToList();
    }

    public SkillAction Load(SkillRow row)
    {
        var missing = row.Male.Concat(row.Female).Where(p => !game.Provider.Files.ContainsKey(File(p))).ToList();
        IReadOnlyList<SkillMontage> Read(IEnumerable<string> paths) => paths.Except(missing).Select(Montage).ToList();
        return new SkillAction(row.Id, row.Tag, row.Skill?.Name ?? row.Id, row.Weapon, row.Skill?.Range, row.Skill?.RangeAngle,
            Read(row.Male), Read(row.Female), missing);
    }

    // Tables write object paths, /Game/Folder/Name.Name, and not always in the files' own case (Cos_00 for CoS_00).
    string File(string path) => game.Spelling(Mods.AssetCopier.File(path[..path.LastIndexOf('.')]));

    SkillMontage Montage(string path)
    {
        if (montages.TryGetValue(path, out var cached))
            return cached;
        var montage = game.Load<UAnimMontage>(File(path));
        var windows = new List<SkillWindow>();
        foreach (var notify in montage.Notifies ?? [])
        {
            var index = notify.NotifyStateClass is { IsNull: false } state ? state : notify.Notify;
            if (index is null || index.IsNull || index.Load() is not { } settings || !Kinds.TryGetValue(settings.ExportType, out var kind))
                continue;
            var start = notify.GetTime();
            var values = JObject.Parse(JsonConvert.SerializeObject(settings))["Properties"] as JObject ?? [];
            // CUE4Parse writes a quaternion's handy extras too; they're worked out, not stored, so they go.
            foreach (var extra in values.Descendants().OfType<JProperty>().Where(p => p.Name is "IsNormalized" or "Size" or "SizeSquared" && p.Parent is JObject parent && parent.ContainsKey("W")).ToList())
                extra.Remove();
            windows.Add(new SkillWindow(kind, Round(start), Round(start + notify.Duration), values));
        }

        // Segments replay pieces of their sequences at their own speeds, so montage time has to be mapped back
        // into each sequence's own time before it can be posed.
        // A segment that ends before it starts is skipped, as Unreal's own FAnimSegment::IsValid skips it. Cut content
        // like Scotopia (7.9 s to 4.2 s, honestly) has them.
        var segments = (montage.SlotAnimTracks.FirstOrDefault()?.AnimTrack.AnimSegments ?? [])
            .Where(s => s.AnimEndTime > s.AnimStartTime).ToList();
        var length = montage.CalculateSequenceLength();
        var grip = new List<GripSample>();
        var motions = new Dictionary<string, (Motion Motion, int Grip)>();
        for (var i = 0; i / SampleRate <= length; i++)
        {
            var time = (float) (i / SampleRate);
            var segment = segments.LastOrDefault(s => s.StartPos <= time) ?? segments.FirstOrDefault();
            if (segment?.AnimReference.Load<UAnimSequence>() is not { } sequence)
                continue;
            if (!motions.TryGetValue(sequence.GetPathName(), out var motion))
            {
                var skeletonIndex = sequence.Skeleton ?? throw new NotSupportedException($"{sequence.Name} has no skeleton to pose it on.");
                var skeletonPath = skeletonIndex.ResolvedObject!.GetPathName();
                if (!skeletons.TryGetValue(skeletonPath, out var skeleton))
                    skeletons[skeletonPath] = skeleton = skeletonIndex.Load<USkeleton>()!.ReferenceSkeleton;
                var decoded = Motion.Load(sequence, skeleton);
                motions[sequence.GetPathName()] = motion = (decoded, decoded.Bone(GripBone));
            }
            var (position, rotation) = motion.Motion.Pose(motion.Grip, SequenceTime(segment, time));
            grip.Add(new GripSample(Round(time), new Vector3(Round(position.X), Round(position.Y), Round(position.Z)),
                [Round(rotation.X, 5), Round(rotation.Y, 5), Round(rotation.Z, 5), Round(rotation.W, 5)]));
        }
        return montages[path] = new SkillMontage(montage.GetPathName(), Round(length), windows.OrderBy(w => w.Start).ToList(), grip);
    }

    // A segment can loop and can even play backwards (a negative rate); both fold back into the stretch it takes
    // from its sequence.
    static float SequenceTime(FAnimSegment segment, float montageTime)
    {
        var span = segment.AnimEndTime - segment.AnimStartTime;
        var rate = segment.GetValidPlayRate();
        var played = Math.Clamp(montageTime - segment.StartPos, 0, segment.GetLength()) * Math.Abs(rate);
        var into = span > 0 && played >= span ? (played >= span * segment.LoopingCount ? span : played % span) : played;
        return rate < 0 ? segment.AnimEndTime - into : segment.AnimStartTime + into;
    }

    static double Round(double value, int digits = 3) => Math.Round(value, digits);
}
