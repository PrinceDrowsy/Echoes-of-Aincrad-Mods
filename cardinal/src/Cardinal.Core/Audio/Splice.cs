namespace Cardinal.Audio;

/// <summary>Something in a spliced line: a stretch of one recording, or a pause.</summary>
public abstract record SplicePart;

/// <summary>Start to End seconds of Source. SourceId tells two takes apart, since joins inside one take fade differently.</summary>
public sealed record SplicePiece(Clip Source, string SourceId, double Start, double End) : SplicePart;

/// <summary>A pause, filled with the neighbouring speaker's own room tone rather than digital silence.</summary>
public sealed record SplicePause(double Seconds) : SplicePart;

/// <summary>
/// Joins pieces of recordings into one line the way careful dialogue editors do by hand: each piece levelled to the
/// others, each join slid a few milliseconds until the waveforms line up and then crossfaded, and every pause filled
/// with the speaker's own room tone. No pitch is touched here.
/// </summary>
public static class Splice
{
    /// <summary>Seconds of overlap at a join: past about 50 ms, words start to blur.</summary>
    public const double Crossfade = 0.020;

    /// <summary>How far the next piece may slide to line up with the last one.</summary>
    public const double Search = 0.010;

    // Levelling never moves a piece more than this, so a whisper isn't pumped into a shout.
    const double MaxGainDb = 6;
    const double ToneWindow = 0.150;

    // A line's ends settle: its last sound may run on (a trailing breath, a fading consonant) up to this far past the
    // cut, and before its first sound an indrawn breath may be caught, until the recording falls to its room's level.
    const double Settle = 0.400;

    // Then it ends the way a recording does, in the room rather than in nothing.
    const double TailTone = 0.120, FadeOut = 0.080;

    public static Clip Join(IReadOnlyList<SplicePart> parts)
    {
        var pieces = parts.OfType<SplicePiece>().ToList();
        if (pieces.Count > 0)
        {
            // Settled ends replace the cut ones, so everything after uses the line as it will really sound.
            var first = pieces[0] with { Start = SettleStart(pieces[0]) };
            var last = pieces[^1] with { End = SettleEnd(pieces[^1]) };
            parts = parts.Select(p => ReferenceEquals(p, pieces[0]) && ReferenceEquals(p, pieces[^1]) ? first with { End = last.End }
                : ReferenceEquals(p, pieces[0]) ? first : ReferenceEquals(p, pieces[^1]) ? last : p).ToList();
            pieces = parts.OfType<SplicePiece>().ToList();
        }
        if (pieces.Count == 0)
            throw new ArgumentException("A spliced line needs at least one piece of a recording.");
        var rate = pieces[0].Source.Rate;
        if (pieces.Any(p => p.Source.Rate != rate))
            throw new ArgumentException("Every piece has to come from recordings with the same sample rate.");

        var level = Median(pieces.Select(p => Loudness(Cut(p), rate)));
        var overlap = (int)(Crossfade * rate);
        var output = new List<float>();
        SplicePiece? previous = null;
        var afterPause = false;
        foreach (var part in parts)
        {
            if (part is SplicePiece piece)
            {
                var gain = Gain(Loudness(Cut(piece), rate), level);
                if (output.Count == 0)
                    output.AddRange(Scaled(Cut(piece), gain));
                else if (afterPause || previous is null)
                    // Room tone has no waveform worth lining up with, so speech simply fades in over it.
                    Blend(output, Scaled(Cut(piece), gain), equalPower: false, overlap);
                else
                    Append(output, piece, gain, sameTake: previous.SourceId == piece.SourceId
                                                          && Math.Abs(previous.End - piece.Start) < 1e-6);
                previous = piece;
                afterPause = false;
            }
            else if (part is SplicePause pause)
            {
                // The pause sounds like whoever is speaking around it: the piece before, or the first one after.
                var speaker = previous ?? pieces[0];
                var tone = RoomTone(speaker.Source, (int)Math.Round(pause.Seconds * rate));
                Blend(output, Scaled(tone, Gain(Loudness(Cut(speaker), rate), level)), equalPower: false, overlap);
                afterPause = true;
            }
        }

        if (parts[^1] is SplicePiece end)
            Blend(output, Scaled(RoomTone(end.Source, (int)(TailTone * rate)), Gain(Loudness(Cut(end), rate), level)), equalPower: false, overlap);
        var samples = output.ToArray();
        Fade(samples, fadeIn: (int)(0.003 * rate), fadeOut: (int)(FadeOut * rate));
        return new Clip(rate, samples);
    }

    static float[] Cut(SplicePiece piece) => piece.Source.Slice(piece.Start, piece.End).Samples;

    static float[] Scaled(float[] samples, float gain) => samples.Select(s => s * gain).ToArray();

    static float Gain(double loudness, double level)
    {
        if (loudness <= 0)
            return 1;
        var db = Math.Clamp(20 * Math.Log10(level / loudness), -MaxGainDb, MaxGainDb);
        return (float)Math.Pow(10, db / 20);
    }

    /// <summary>
    /// How loud the speech in a stretch is: the RMS of its 20 ms frames within 20 dB of the loudest, so pauses and
    /// breaths don't drag a word's level down.
    /// </summary>
    public static double Loudness(float[] samples, int rate)
    {
        var frame = Math.Max(1, rate / 50);
        var frames = Enumerable.Range(0, Math.Max(1, samples.Length / frame))
            .Select(f => Rms(samples, f * frame, Math.Min(frame, samples.Length - f * frame)))
            .ToList();
        var loudest = frames.DefaultIfEmpty(0).Max();
        var voiced = frames.Where(r => r >= loudest * 0.1).ToList();
        return voiced.Count == 0 ? 0 : Math.Sqrt(voiced.Average(r => r * r));
    }

    static double Rms(float[] samples, int start, int length)
    {
        if (length <= 0)
            return 0;
        double sum = 0;
        for (var i = start; i < start + length; i++)
            sum += samples[i] * samples[i];
        return Math.Sqrt(sum / length);
    }

    // With an even count, the middle two meet halfway in decibels, so a loud piece and a quiet one both move
    // instead of the quiet one taking the whole jump.
    static double Median(IEnumerable<double> values)
    {
        var sorted = values.Where(v => v > 0).Order().ToList();
        if (sorted.Count == 0)
            return 0;
        var half = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[half] : Math.Sqrt(sorted[half - 1] * sorted[half]);
    }

    // Slides the piece's start up to Search either way, within its own recording, to where its first stretch best
    // matches the line's last one, then crossfades over that stretch. Two takes fade at equal power, since their
    // waveforms don't add up; a piece continuing the same take fades linearly, as the gain stays flat that way.
    static void Append(List<float> output, SplicePiece piece, float gain, bool sameTake)
    {
        var source = piece.Source;
        var overlap = Math.Min((int)(Crossfade * source.Rate), Math.Min(output.Count, source.Index(piece.End) - source.Index(piece.Start)) / 2);
        var reach = (int)(Search * source.Rate);
        var tail = output.Skip(output.Count - overlap).ToArray();
        var start = source.Index(piece.Start);
        var best = start;
        var bestScore = double.MinValue;
        if (overlap > 0 && !sameTake)
            for (var shift = -reach; shift <= reach; shift++)
            {
                var at = start + shift;
                if (at < 0 || at + overlap > source.Samples.Length)
                    continue;
                var score = Correlation(tail, source.Samples, at);
                if (score > bestScore)
                    (bestScore, best) = (score, at);
            }
        var end = Math.Max(best + overlap, source.Index(piece.End) + (best - start));
        Blend(output, Scaled(source.Samples[best..Math.Min(end, source.Samples.Length)], gain), equalPower: !sameTake, overlap);
    }

    static double Correlation(float[] a, float[] samples, int at)
    {
        double ab = 0, aa = 0, bb = 0;
        for (var i = 0; i < a.Length; i++)
        {
            var b = samples[at + i];
            ab += a[i] * b;
            aa += a[i] * a[i];
            bb += b * b;
        }
        return aa == 0 || bb == 0 ? 0 : ab / Math.Sqrt(aa * bb);
    }

    // Overlaps the start of next with the end of output and crossfades them, then adds the rest of next.
    static void Blend(List<float> output, float[] next, bool equalPower, int overlapSamples)
    {
        var overlap = Math.Min(overlapSamples, Math.Min(output.Count, next.Length));
        var from = output.Count - overlap;
        for (var i = 0; i < overlap; i++)
        {
            var t = (i + 0.5) / overlap;
            var (fadeOut, fadeIn) = equalPower
                ? (Math.Cos(t * Math.PI / 2), Math.Sin(t * Math.PI / 2))
                : (1 - t, t);
            output[from + i] = (float)(output[from + i] * fadeOut + next[i] * fadeIn);
        }
        output.AddRange(next.Skip(overlap));
    }

    /// <summary>
    /// The quietest 150 ms of a recording, looped with crossfades to the length asked for: the room and the actor's
    /// stillness, which sounds alive where digital silence sounds like a hole.
    /// </summary>
    public static float[] RoomTone(Clip source, int length)
    {
        var window = Math.Min((int)(ToneWindow * source.Rate), source.Samples.Length);
        if (window == 0 || length <= 0)
            return new float[Math.Max(0, length)];
        var hop = Math.Max(1, source.Rate / 100);
        var quietest = 0;
        var lowest = double.MaxValue;
        for (var at = 0; at + window <= source.Samples.Length; at += hop)
        {
            var rms = Rms(source.Samples, at, window);
            if (rms < lowest)
                (lowest, quietest) = (rms, at);
        }
        var piece = source.Samples[quietest..(quietest + window)];
        var tone = new List<float>(piece);
        var fade = Math.Min(window / 4, (int)(Crossfade * source.Rate));
        while (tone.Count < length)
            Blend(tone, piece, equalPower: false, fade);
        return tone.Take(length).ToArray();
    }

    static void Fade(float[] samples, int fadeIn, int fadeOut)
    {
        fadeIn = Math.Min(fadeIn, samples.Length / 2);
        fadeOut = Math.Min(fadeOut, samples.Length / 2);
        for (var i = 0; i < fadeIn; i++)
            samples[i] *= (float)i / fadeIn;
        for (var i = 0; i < fadeOut; i++)
            samples[^(i + 1)] *= (float)i / fadeOut;
    }

    static double SettleEnd(SplicePiece piece) => Settled(piece.Source, piece.End, +1);

    static double SettleStart(SplicePiece piece) => Settled(piece.Source, piece.Start, -1);

    // Walks from a cut, 10 ms at a time in the given direction, while the recording is still clearly above its room's
    // noise floor, so a breath or a fading sound isn't chopped off. Stops at the settle limit or the recording's edge.
    static double Settled(Clip source, double cut, int direction)
    {
        var floor = Rms(RoomTone(source, (int)(ToneWindow * source.Rate)), 0, (int)(ToneWindow * source.Rate));
        var step = source.Rate / 100;
        var at = source.Index(cut);
        var limit = (int)(Settle * source.Rate);
        for (var walked = 0; walked < limit; walked += step)
        {
            var from = direction > 0 ? at : at - step;
            if (from < 0 || from + step > source.Samples.Length || Rms(source.Samples, from, step) <= floor * 2)
                break;
            at += direction * step;
        }
        return (double)at / source.Rate;
    }
}
