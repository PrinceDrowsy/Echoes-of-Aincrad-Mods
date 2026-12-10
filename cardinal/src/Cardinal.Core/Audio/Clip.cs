using System.Buffers.Binary;

namespace Cardinal.Audio;

/// <summary>A mono recording as samples from -1 to 1. Stereo files are mixed down when read.</summary>
public sealed class Clip(int rate, float[] samples)
{
    public int Rate { get; } = rate;
    public float[] Samples { get; } = samples;
    public double Seconds => (double)Samples.Length / Rate;

    public int Index(double seconds) => Math.Clamp((int)Math.Round(seconds * Rate), 0, Samples.Length);

    public Clip Slice(double start, double end) => new(Rate, Samples[Index(start)..Index(end)]);

    /// <summary>Reads a 16-bit PCM WAV, the kind vgmstream writes.</summary>
    public static Clip Read(string path)
    {
        var data = File.ReadAllBytes(path);
        if (data.Length < 12 || !data.AsSpan(0, 4).SequenceEqual("RIFF"u8) || !data.AsSpan(8, 4).SequenceEqual("WAVE"u8))
            throw new InvalidDataException($"{path} isn't a WAV file.");
        int rate = 0, channels = 0, bits = 0;
        for (var at = 12; at + 8 <= data.Length;)
        {
            var size = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at + 4));
            var body = data.AsSpan(at + 8, Math.Min(size, data.Length - at - 8));
            if (data.AsSpan(at, 4).SequenceEqual("fmt "u8))
            {
                channels = BinaryPrimitives.ReadInt16LittleEndian(body[2..]);
                rate = BinaryPrimitives.ReadInt32LittleEndian(body[4..]);
                bits = BinaryPrimitives.ReadInt16LittleEndian(body[14..]);
            }
            else if (data.AsSpan(at, 4).SequenceEqual("data"u8))
            {
                if (bits != 16 || channels < 1)
                    throw new InvalidDataException($"{path} is {bits}-bit with {channels} channels; only 16-bit PCM is read.");
                var frames = body.Length / (2 * channels);
                var samples = new float[frames];
                for (var i = 0; i < frames; i++)
                {
                    var sum = 0f;
                    for (var c = 0; c < channels; c++)
                        sum += BinaryPrimitives.ReadInt16LittleEndian(body[((i * channels + c) * 2)..]);
                    samples[i] = sum / channels / 32768f;
                }
                return new Clip(rate, samples);
            }
            at += 8 + size + (size & 1);
        }
        throw new InvalidDataException($"{path} has no audio data.");
    }

    /// <summary>Writes 16-bit mono PCM, clipping anything past full scale rather than wrapping it into a crackle.</summary>
    public void Write(string path)
    {
        var data = new byte[44 + Samples.Length * 2];
        "RIFF"u8.CopyTo(data);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), data.Length - 8);
        "WAVEfmt "u8.CopyTo(data.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(22), 1);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(24), Rate);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(28), Rate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(32), 2);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(34), 16);
        "data"u8.CopyTo(data.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(40), Samples.Length * 2);
        for (var i = 0; i < Samples.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(44 + i * 2), (short)Math.Clamp(Math.Round(Samples[i] * 32767f), short.MinValue, short.MaxValue));
        File.WriteAllBytes(path, data);
    }
}
