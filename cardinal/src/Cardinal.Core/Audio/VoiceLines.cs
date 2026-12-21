using System.Buffers.Binary;
using System.Globalization;
using System.Text.RegularExpressions;
using Cardinal.Mods;
using CUE4Parse.UE4.Assets.Exports.Wwise;
using CUE4Parse.UE4.Wwise;

namespace Cardinal.Audio;

/// <summary>
/// One recording of a voice line: its language as Wwise names it, such as English(US), and its Wwise media ID, which
/// some lines don't show (CUE4Parse names those by language only), so theirs is null.
/// </summary>
public sealed record VoiceRecording(string Language, uint? MediaId, byte[] Wem);

/// <summary>
/// Finds the recordings behind a line of text. Every voiced line has a Wwise event named after its text key
/// (VO_Main_gev_07_01_02_00805 plays Main_gev_07_01_02_00805), and the event knows each language's soundbank.
/// </summary>
public sealed partial class VoiceLines(Game game, Settings settings)
{
    const string Events = "/WwiseAudio/Events/VO/";

    // Setting up CUE4Parse's Wwise reader opens every soundbank once (about two seconds), so it waits until it's needed.
    WwiseProvider? wwise;
    Dictionary<string, string>? events;
    readonly Dictionary<string, HashSet<uint>> bankMedia = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The voice event file for a text key, or null when the line isn't voiced.</summary>
    public string? Event(string textKey)
    {
        events ??= game.Provider.Files.Keys
            .Where(k => k.Contains(Events, StringComparison.OrdinalIgnoreCase) && k.EndsWith(".uasset", StringComparison.OrdinalIgnoreCase))
            .Select(k => (Key: EventKey().Replace(Path.GetFileNameWithoutExtension(k), ""), Path: k))
            .DistinctBy(e => e.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(e => e.Key, e => e.Path, StringComparer.OrdinalIgnoreCase);
        return events.GetValueOrDefault(textKey);
    }

    /// <summary>Every language's recording of a line. Which language is which comes from the bank that holds it.</summary>
    public IReadOnlyList<VoiceRecording> Recordings(string textKey)
    {
        var path = Event(textKey) ?? throw new ArgumentException($"{textKey} has no voice line. Voiced lines have keys like Main_gev_07_01_02_00805.");
        var voiceEvent = game.Load<UAkAudioEvent>(path);
        wwise ??= new WwiseProvider(game.Provider, settings.PaksFolder!);

        var languages = new List<(string Language, HashSet<uint> Media)>();
        foreach (var (language, data) in voiceEvent.EventCookedData?.EventLanguageMap ?? [])
            if (data is { } cooked)
                languages.Add((language.LanguageName.Text, cooked.SoundBanks.SelectMany(b => Media(b.SoundBankPathName.Text)).ToHashSet()));

        var recordings = new List<VoiceRecording>();
        foreach (var sound in wwise.ExtractAudioEventSounds(voiceEvent).DistinctBy(s => s.OutputPath))
        {
            // CUE4Parse ends the name with the media ID, as in (808733678), or with only the
            // language, as in (English(US)). Both kinds turn up in the same scene.
            var tag = Tag().Match(sound.OutputPath).Groups[1].Value;
            uint? id = uint.TryParse(tag, out var media) ? media : null;
            var language = id is null ? tag : languages.FirstOrDefault(l => l.Media.Contains(media)).Language ?? "Unknown";
            recordings.Add(new VoiceRecording(language, id, sound.GetData()));
        }
        return recordings;
    }

    /// <summary>
    /// The creator's twelve voices saying one of the player's barks, by voice (Male A to F, Female A to F), in English:
    /// what each player hears in their own voice.
    /// </summary>
    public IReadOnlyList<(string Voice, VoiceRecording Recording)> PlayerVoices(string eventPackage)
    {
        var voiceEvent = game.Load<UAkAudioEvent>(Mods.AssetCopier.File(eventPackage));
        wwise ??= new WwiseProvider(game.Provider, settings.PaksFolder!);
        return wwise.ExtractAudioEventSounds(voiceEvent).DistinctBy(s => s.OutputPath)
            .Select(s => (Sound: s, Voice: PlayerVoice().Match(Path.GetFileName(s.OutputPath))))
            .Where(s => s.Voice.Success && s.Voice.Groups[3].Value.StartsWith("English"))
            .Select(s => ($"{(s.Voice.Groups[1].Value == "M" ? "Male" : "Female")} {s.Voice.Groups[2].Value}", new VoiceRecording(s.Voice.Groups[3].Value, null, s.Sound.GetData())))
            .OrderBy(v => v.Item1).ToList();
    }

    // A soundbank's DIDX chunk indexes the media it carries: ID, offset and size, twelve bytes each.
    HashSet<uint> Media(string bank)
    {
        if (bankMedia.TryGetValue(bank, out var cached))
            return cached;
        var data = game.Provider.SaveAsset(game.Spelling($"{game.Provider.ProjectName}/Content/WwiseAudio/{bank}"));
        var ids = new HashSet<uint>();
        for (var at = 0; at + 8 <= data.Length;)
        {
            var size = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at + 4));
            if (data.AsSpan(at, 4).SequenceEqual("DIDX"u8))
                for (var entry = at + 8; entry + 12 <= at + 8 + size; entry += 12)
                    ids.Add(BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(entry)));
            at += 8 + size;
        }
        return bankMedia[bank] = ids;
    }

    /// <summary>Decodes a recording to a 16-bit WAV file with vgmstream, which ships in Cardinal's vgmstream folder.</summary>
    public static void Decode(VoiceRecording recording, string wav)
    {
        var wem = Path.Combine(Path.GetTempPath(), $"cardinal-{Guid.NewGuid():N}.wem");
        File.WriteAllBytes(wem, recording.Wem);
        try
        {
            var (ok, output) = Tools.Run(Path.Combine("vgmstream", "vgmstream-cli.exe"), "-o", Path.GetFullPath(wav), wem);
            if (!ok || !File.Exists(wav))
                throw new GameReadException($"vgmstream couldn't decode the {recording.Language} recording. {output}".Trim());
        }
        finally
        {
            File.Delete(wem);
        }
    }

    /// <summary>
    /// How long the longest recording behind an event runs, in seconds, across every voice and language it holds: what a
    /// scene should wait for, whichever voice the player picked.
    /// </summary>
    public double Longest(string eventPackage)
    {
        var voiceEvent = game.Load<UAkAudioEvent>(Mods.AssetCopier.File(eventPackage));
        wwise ??= new WwiseProvider(game.Provider, settings.PaksFolder!);
        return wwise.ExtractAudioEventSounds(voiceEvent).DistinctBy(s => s.OutputPath)
            .Select(s => Seconds(new VoiceRecording("", null, s.GetData()))).DefaultIfEmpty(0).Max();
    }

    /// <summary>A recording's length in seconds, read from its header by vgmstream without decoding it.</summary>
    public static double Seconds(VoiceRecording recording)
    {
        var wem = Path.Combine(Path.GetTempPath(), $"cardinal-{Guid.NewGuid():N}.wem");
        File.WriteAllBytes(wem, recording.Wem);
        try
        {
            var (ok, output) = Tools.Run(Path.Combine("vgmstream", "vgmstream-cli.exe"), "-m", wem);
            var samples = SampleCount().Match(output);
            var rate = SampleRate().Match(output);
            return ok && samples.Success && rate.Success
                ? double.Parse(samples.Groups[1].Value, CultureInfo.InvariantCulture) / double.Parse(rate.Groups[1].Value, CultureInfo.InvariantCulture)
                : throw new GameReadException($"vgmstream couldn't read how long the recording is. {output}".Trim());
        }
        finally
        {
            File.Delete(wem);
        }
    }

    [GeneratedRegex(@"stream total samples: (\d+)")]
    private static partial Regex SampleCount();

    [GeneratedRegex(@"sample rate: (\d+)")]
    private static partial Regex SampleRate();

    [GeneratedRegex(@"^V[oO]_", RegexOptions.IgnoreCase)]
    private static partial Regex EventKey();

    [GeneratedRegex(@"\(([^()]*(?:\([^()]*\))?)\)$")]
    private static partial Regex Tag();

    // The sound's name ends with its voice and language, as in Chat_Thanks_PMA (English(US)).
    [GeneratedRegex(@"_P([MF])([A-F])(?:_\d+)? \((.+)\)")]
    private static partial Regex PlayerVoice();
}
