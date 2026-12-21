namespace Cardinal.Audio;

/// <summary>One frame of a mouth track: when it starts, in milliseconds, and up to two mouth shapes with how wide each opens.</summary>
public sealed record LipFrame(int MSec, IReadOnlyList<(byte Vowel, float Power)> Vowels);

/// <summary>
/// Mouth tracks made from recordings, in the game's own format: 60 frames a second, each with up to two of the five
/// vowel shapes (a, i, u, e, o) and how far each opens. Loudness opens the mouth, and two rough formants pick its
/// shape. Nowhere near a phoneme aligner, but the lips move with the words instead of with someone else's. (˘ω˘)
/// </summary>
public static class LipSync
{
    const int Frames = 60, Step = 100, Low = 200, Split = 1000, High = 3000;

    // Where each vowel's first and second formants sit, in Hz, said the Japanese way the shapes are named after.
    static readonly (double F1, double F2)[] Shapes = [(800, 1300), (300, 2300), (350, 1300), (500, 1900), (500, 900)];

    // Women's formants sit about this much higher than men's, so a female take is heard against shapes moved up to match.
    const double Higher = 1.17;

    /// <summary>
    /// One track for several takes of the same words, such as every voice of a player bark: a line holds one track per
    /// language, so it follows all of them at once, opening wherever most of them speak.
    /// </summary>
    public static IReadOnlyList<LipFrame> Track(IReadOnlyList<(Clip Take, bool Female)> takes)
    {
        var shapes = takes.Select(t => Shaped(t.Take, t.Female ? Higher : 1)).ToList();
        var length = shapes.Max(s => s.Length);
        var mixed = new double[length][];
        for (var f = 0; f < length; f++)
        {
            mixed[f] = new double[Shapes.Length];
            foreach (var take in shapes.Where(s => f < s.Length))
                for (var v = 0; v < Shapes.Length; v++)
                    mixed[f][v] += take[f][v] / shapes.Count;
        }

        // A light blur, so the mouth glides between frames the way the game's own tracks do instead of twitching.
        var smooth = mixed.Select((_, f) => Enumerable.Range(0, Shapes.Length)
            .Select(v => 0.25 * mixed[Math.Max(f - 1, 0)][v] + 0.5 * mixed[f][v] + 0.25 * mixed[Math.Min(f + 1, length - 1)][v]).ToArray()).ToList();
        // A frame keeps its two leading shapes, as the game's do, and faces add them up. So it's the pair's sum that has
        // to match the game's own tracks, which reach 0.83 in the widest tenth of their speech. Pushing the single
        // widest frame to the top instead dropped the jaw halfway to the chest on every "Got it". (；・∀・)
        var kept = smooth.Select(shape => shape.Select((power, v) => (Vowel: (byte)v, Power: power))
            .OrderByDescending(s => s.Power).Take(2).ToList()).ToList();
        var open = kept.Select(pair => pair.Sum(s => s.Power)).Where(sum => sum > 0.02).Order().ToList();
        var wide = open.Count > 0 ? open[(int)(open.Count * 0.9)] : 0;
        var scale = wide > 0 ? 0.83 / wide : 0;

        var track = kept.Select((pair, f) => new LipFrame(f * 1000 / Frames, pair
            .Select(s => (s.Vowel, Power: (float)Math.Round(Math.Min(s.Power * scale, 1), 6)))
            .Where(s => s.Power >= 0.02f).ToList())).ToList();
        // And shut at the end, whatever the last frame was doing.
        track.Add(new LipFrame(length * 1000 / Frames, []));
        return track;
    }

    // Each frame of one take as how far each vowel opens: loudness against the take's own peak, shared between the
    // shapes by how close the frame's formants sit to each.
    static double[][] Shaped(Clip take, double pitch)
    {
        var count = (int)Math.Ceiling(take.Seconds * Frames);
        var window = take.Rate / 30;
        var loudness = new double[count];
        var formants = new (double F1, double F2)[count];
        for (var f = 0; f < count; f++)
        {
            var start = Math.Clamp(f * take.Rate / Frames - window / 2, 0, Math.Max(take.Samples.Length - window, 0));
            var span = take.Samples.AsSpan(start, Math.Min(window, take.Samples.Length - start));
            var energy = 0.0;
            foreach (var s in span)
                energy += s * s;
            loudness[f] = 10 * Math.Log10(energy / Math.Max(span.Length, 1) + 1e-10);
            formants[f] = (Centre(span, take.Rate, Low, Split), Centre(span, take.Rate, Split, High));
        }

        // The quietest 30 dB under the take's peak count as a closed mouth; breaths and room tone sit down there.
        var peak = loudness.DefaultIfEmpty(0).Max();
        return Enumerable.Range(0, count).Select(f =>
        {
            var open = Math.Clamp((loudness[f] - (peak - 30)) / 30, 0, 1);
            var near = Shapes.Select(s => Math.Exp(-(Math.Pow((formants[f].F1 - s.F1 * pitch) / 200, 2) + Math.Pow((formants[f].F2 - s.F2 * pitch) / 400, 2)))).ToArray();
            // Squared, so the nearest shape leads and the next one only tints it, as in the game's tracks.
            var total = near.Sum(n => n * n);
            return near.Select(n => total > 0 ? open * n * n / total : open / Shapes.Length).ToArray();
        }).ToArray();
    }

    // The energy-weighted middle of one band of the spectrum, from a handful of Goertzel filters 100 Hz apart: a rough
    // formant, plenty for picking between five mouth shapes.
    static double Centre(ReadOnlySpan<float> span, int rate, int from, int to)
    {
        double weighted = 0, total = 0;
        for (var hz = from; hz <= to && hz < rate / 2; hz += Step)
        {
            var w = 2 * Math.Cos(2 * Math.PI * hz / rate);
            double s1 = 0, s2 = 0;
            foreach (var x in span)
                (s1, s2) = (x + w * s1 - s2, s1);
            var power = s1 * s1 + s2 * s2 - w * s1 * s2;
            weighted += hz * power;
            total += power;
        }
        return total > 0 ? weighted / total : (from + to) / 2.0;
    }
}
