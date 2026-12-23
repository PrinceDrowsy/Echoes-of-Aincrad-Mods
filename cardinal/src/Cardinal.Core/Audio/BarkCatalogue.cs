using System.Text.RegularExpressions;
using Cardinal.Mods;
using Cardinal.Scripts;
using Cardinal.Text;

namespace Cardinal.Audio;

/// <summary>A short voiced line a character can say under a new line: whose voice it is, its text key, words and mood.</summary>
public sealed record Bark(string Voice, string Speaker, string Key, string Text, string Mood);

/// <summary>A short line the player says in their own voice: its kind, as in Thanks, and the event that plays it in whichever of the creator's voices they picked.</summary>
public sealed record PlayerBark(string Kind, string Event);

/// <summary>
/// The game's barks, by the voice that recorded them: each character's own short voiced lines, the Persona way of giving
/// a written line a voice. Built from the player's own copy, never shipped.
/// </summary>
public static partial class BarkCatalogue
{
    const int MaxWords = 4;

    /// <summary>
    /// Every bark, from every line a character speaks in the game's scripts: voiced, and four words at most once the
    /// speaker's label is off. A voice is the speaker's NPC number, since each was recorded by their own actor.
    /// </summary>
    public static IReadOnlyList<Bark> Build(Game game, Settings settings)
    {
        // Keys are looked up the way the game reads them, capitals aside, or half the lines seem to have no words.
        var text = GameText.Load(game, GameText.English).Lines.GroupBy(l => l.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Text, StringComparer.OrdinalIgnoreCase);
        var voices = new VoiceLines(game, settings);
        var found = new Dictionary<string, (string Voice, string Line)>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in Script.List(game))
            foreach (var step in Script.Load(game, source).Steps.Where(s => s.Kind == "FlowNode_Talk_C"))
                if ((string?)step.Fields["Target"]?["Target"] is "EFlowTarget::NPC" or "EFlowTarget::Cast"
                    && (string?)step.Fields["Target"]?["ID"] is { } voice && (string?)step.Fields["TextID"] is { } key
                    && text.TryGetValue(key, out var line) && voices.Event(key) is not null)
                    found.TryAdd(key, (voice, line));

        // A voice goes by the label its lines wear most, as subtitles name who talks.
        var speakers = found.Values.GroupBy(f => f.Voice).ToDictionary(g => g.Key, g => g.Select(f => Label(f.Line)).OfType<string>()
            .GroupBy(l => l).MaxBy(l => l.Count())?.Key is { } label ? Named(label, text) : "NPC " + g.Key);
        return found.Select(f => (f.Key, f.Value.Voice, Words: Spoken(f.Value.Line)))
            .Where(f => f.Words.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length is > 0 and <= MaxWords)
            .Select(f => new Bark(f.Voice, speakers[f.Voice], f.Key, f.Words, Mood(f.Words)))
            .OrderBy(b => b.Speaker, StringComparer.OrdinalIgnoreCase).ThenBy(b => b.Mood).ThenBy(b => b.Text.Length)
            .ToList();
    }

    /// <summary>
    /// The voice a speaker talks in: their own number, or for an NPC the project adds, the number of the NPC whose look
    /// it copied, since it's that actor you hear.
    /// </summary>
    public static string VoiceOf(ModProject project, string speaker) =>
        project.AddedAssets.FirstOrDefault(a => a.Package.EndsWith("/NPCData_" + speaker, StringComparison.OrdinalIgnoreCase)) is { } copy
            ? copy.From[(copy.From.LastIndexOf('_') + 1)..]
            : speaker;

    /// <summary>
    /// The player's barks: a quick chat every one of the creator's twelve voices recorded, each kind one event that speaks
    /// in the voice the player picked, so a line can be said in their own voice whoever they are. The game ships no words
    /// for them, so they go by kind; play one to hear how each voice puts it.
    /// </summary>
    public static IReadOnlyList<PlayerBark> Player(Game game) =>
        game.Provider.Files.Keys.Select(f => PlayerEvent().Match(f)).Where(m => m.Success)
            .Select(m => new PlayerBark(Kind(m.Groups[2].Value), "/Game/" + m.Groups[1].Value))
            .DistinctBy(b => b.Event, StringComparer.OrdinalIgnoreCase).OrderBy(b => b.Kind).ToList();

    // DontMind is "Don't mind", and the event the game spells Reparation is the voices saying they're getting ready.
    static string Kind(string name) => name switch
    {
        "DontMind" => "Don't mind",
        "GoodBye" => "Goodbye",
        "Reparation" or "reparation" => "Getting ready",
        _ => Sentence(CamelCase().Replace(name, " $1")),
    };

    static string Sentence(string words) => char.ToUpperInvariant(words[0]) + words[1..].ToLowerInvariant();

    // A rough first sort by the words, good enough to browse by; anything it can't place is just "other".
    static string Mood(string words)
    {
        var w = words.ToLowerInvariant();
        bool Starts(params string[] any) => any.Any(a => w.StartsWith(a, StringComparison.Ordinal));
        return Starts("ha", "heh", "ahaha", "pfft") ? "laughing"
            : Starts("hmm", "hm.", "hm,", "let's see", "um") ? "thinking"
            : Starts("ugh", "tch", "hmph", "geez", "sigh") ? "annoyed"
            : Starts("huh", "what", "eh?", "whoa", "wait", "oho", "really") ? "surprised"
            : Starts("bye", "later", "see you", "take care", "catch you", "farewell") ? "parting"
            : Starts("thank", "much obliged", "appreciate") ? "thanking"
            : Starts("right", "okay", "ok", "got it", "sure", "yes", "yeah", "mm-hm", "indeed", "understood", "alright") ? "agreeing"
            : Starts("hey", "hello", "hi", "oh,", "oh!", "ah", "welcome", "well", "yo") ? "greeting"
            : "other";
    }

    // The words a line says, without the speaker's label or line breaks.
    static string Spoken(string line) =>
        (Label(line) is { } label ? line[(label.Length + 2)..] : line).Replace('\n', ' ').Trim();

    static string? Label(string line) =>
        line.IndexOf(": ", StringComparison.Ordinal) is > 0 and < 40 and var colon && !line[..colon].Contains('\n') ? line[..colon] : null;

    // {Rep_PartnerName_IOM} stands for a partner's name, which lives in the main table as PartnerName_IOM.
    // Iori is one girl who played as a guy before the hand mirror, so the game files her twice, IOF and IOM, one per
    // voice, and only that last letter tells them apart. Pairs like that say their voice out loud, so nobody hands a
    // line the wrong one. (・_・;)
    static string Named(string label, Dictionary<string, string> text)
    {
        if (PartnerName().Match(label) is not { Success: true } m || !text.TryGetValue("PartnerName_" + m.Groups[1].Value, out var name))
            return label;
        var id = m.Groups[1].Value;
        var voice = id[^1] switch { 'F' => "female", 'M' => "male", _ => null };
        var pair = voice is null ? null : id[..^1] + (voice == "female" ? 'M' : 'F');
        return pair is not null && text.TryGetValue("PartnerName_" + pair, out var other) && other == name
            ? $"{name}, {voice} voice ({id})"
            : $"{name} ({id})";
    }

    [GeneratedRegex(@"^\{Rep_PartnerName_(\w+)\}$")]
    private static partial Regex PartnerName();

    [GeneratedRegex(@"/Content/(.+/Play_VOFX_Chat_(\w+))\.uasset$", RegexOptions.IgnoreCase)]
    private static partial Regex PlayerEvent();

    [GeneratedRegex(@"(?<=[a-z])([A-Z])")]
    private static partial Regex CamelCase();
}
