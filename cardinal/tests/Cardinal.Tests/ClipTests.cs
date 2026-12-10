using System.Buffers.Binary;
using Cardinal.Audio;

namespace Cardinal.Tests;

public sealed class ClipTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "CardinalTests", Guid.NewGuid().ToString("N"));

    public ClipTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, true);

    // A bare 16-bit PCM WAV, with a junk chunk ahead of the data the way some writers add one.
    string Wav(int rate, short channels, short bits, short[] frames)
    {
        var body = new byte[frames.Length * 2];
        for (var i = 0; i < frames.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(body.AsSpan(i * 2), frames[i]);
        using var stream = new MemoryStream();
        using (var w = new BinaryWriter(stream))
        {
            w.Write("RIFF"u8);
            w.Write(4 + 24 + 10 + 8 + body.Length);
            w.Write("WAVEfmt "u8);
            w.Write(16);
            w.Write((short)1);
            w.Write(channels);
            w.Write(rate);
            w.Write(rate * channels * bits / 8);
            w.Write((short)(channels * bits / 8));
            w.Write(bits);
            w.Write("junk"u8);
            w.Write(1);
            w.Write((byte)0);
            w.Write((byte)0);
            w.Write("data"u8);
            w.Write(body.Length);
            w.Write(body);
        }
        var path = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".wav");
        File.WriteAllBytes(path, stream.ToArray());
        return path;
    }

    [Fact]
    public void StereoIsMixedDownToMono()
    {
        var clip = Clip.Read(Wav(48000, 2, 16, [16384, 0, -16384, -16384]));
        Assert.Equal(48000, clip.Rate);
        Assert.Equal(new[] { 0.25f, -0.5f }, clip.Samples);
    }

    [Fact]
    public void WritingAndReadingKeepsTheSamples()
    {
        var path = Path.Combine(folder, "out.wav");
        new Clip(22050, [0f, 0.5f, -0.5f, 1.5f, -1.5f]).Write(path);
        var back = Clip.Read(path);
        Assert.Equal(22050, back.Rate);
        // Past full scale is clipped, never wrapped round to the other side.
        Assert.Equal(new[] { 0f, 0.5f, -0.5f, 1f, -1f }, back.Samples.Select(s => MathF.Round(s, 3)));
    }

    [Fact]
    public void OnlySixteenBitIsRead() =>
        Assert.Throws<InvalidDataException>(() => Clip.Read(Wav(48000, 1, 24, [0, 0, 0])));

    [Fact]
    public void SlicesStayInsideTheRecording()
    {
        var clip = new Clip(10, Enumerable.Range(0, 10).Select(i => (float)i).ToArray());
        Assert.Equal(new[] { 2f, 3f, 4f }, clip.Slice(0.2, 0.5).Samples);
        Assert.Equal(new[] { 8f, 9f }, clip.Slice(0.8, 5).Samples);
        Assert.Equal(0, clip.Index(-1));
        Assert.Equal(1.0, clip.Seconds);
    }
}
