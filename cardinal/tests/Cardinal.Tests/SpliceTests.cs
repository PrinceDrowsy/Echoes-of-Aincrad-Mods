using Cardinal.Audio;

namespace Cardinal.Tests;

/// <summary>Synthetic recordings: a hum for speech, with faint noise around it standing in for the room.</summary>
public class SpliceTests
{
    const int Rate = 8000;

    // Half a second of room, a second of "speech" at the given level, half a second of room.
    static Clip Recording(float level, int seed)
    {
        var random = new Random(seed);
        var samples = new float[2 * Rate];
        for (var i = 0; i < samples.Length; i++)
        {
            var speaking = i >= Rate / 2 && i < 3 * Rate / 2;
            samples[i] = (float)(random.NextDouble() - 0.5) * 0.002f + (speaking ? level * MathF.Sin(i * 0.3f) : 0);
        }
        return new Clip(Rate, samples);
    }

    static double Peak(Clip clip, double start, double end) =>
        clip.Slice(start, end).Samples.Max(MathF.Abs);

    [Fact]
    public void PausesAreRoomToneNotSilence()
    {
        var a = Recording(0.3f, 1);
        var line = Splice.Join([new SplicePiece(a, "a", 0.5, 1.5), new SplicePause(0.5), new SplicePiece(a, "a", 0.5, 1.5)]);
        // The middle of the pause: no speech in it, but never digital zero.
        var pause = line.Slice(1.1, 1.4).Samples;
        Assert.True(pause.Max(MathF.Abs) < 0.01);
        Assert.Contains(pause, s => s != 0);
    }

    [Fact]
    public void LevellingMeetsInTheMiddleButNeverPumpsPastSixDecibels()
    {
        var loud = Recording(0.4f, 2);
        var quiet = Recording(0.1f, 3);
        var line = Splice.Join([new SplicePiece(loud, "loud", 0.5, 1.5), new SplicePause(0.3), new SplicePiece(quiet, "quiet", 0.5, 1.5)]);
        // 12 dB apart: each moves at most 6 dB, so they end up level with each other rather than with one of them.
        var first = Peak(line, 0.3, 0.7);
        var second = Peak(line, 1.5, 1.9);
        Assert.InRange(second / first, 0.7, 1.3);
        Assert.InRange(first, 0.4 / 2.1, 0.4 / 1.9);
    }

    [Fact]
    public void EndsSettleIntoTheRoomAndFadeOut()
    {
        var a = Recording(0.3f, 4);
        // Cut 0.2 s before the speech ends: the line runs on to its real end instead of chopping it.
        var line = Splice.Join([new SplicePiece(a, "a", 0.5, 1.3)]);
        Assert.True(line.Seconds > 1.0, $"{line.Seconds} s");
        Assert.True(MathF.Abs(line.Samples[^1]) < 1e-3);
        Assert.Throws<ArgumentException>(() => Splice.Join([new SplicePause(0.5)]));
    }
}
