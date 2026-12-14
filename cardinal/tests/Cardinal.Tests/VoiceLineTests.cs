using Cardinal.Audio;

namespace Cardinal.Tests;

[Collection("Game")]
public class VoiceLineTests(GameFixture fixture)
{
    // Argo: "Let's talk somewhere else—this isn't really the spot for it."
    const string Argo = "Main_gev_07_01_02_00805";

    [Fact]
    public void EachLanguageComesFromItsOwnBank()
    {
        var voices = new VoiceLines(fixture.Require(), fixture.Settings);
        Assert.NotNull(voices.Event(Argo));
        var recordings = voices.Recordings(Argo);
        Assert.Equal(new[] { "English(US)", "Japanese(JP)" }, recordings.Select(r => r.Language).Order());
        Assert.Equal(1045556185u, recordings.Single(r => r.Language == "English(US)").MediaId);
        // Argo's line just before it has no media ID in its name, only the language.
        var named = voices.Recordings("Main_gev_07_01_02_00800");
        Assert.Equal(new[] { "English(US)", "Japanese(JP)" }, named.Select(r => r.Language).Order());
        Assert.All(named, r => Assert.Null(r.MediaId));
        Assert.Throws<ArgumentException>(() => voices.Recordings("NotAKey"));
    }

    [Fact]
    public void RecordingsDecodeToWav()
    {
        var voices = new VoiceLines(fixture.Require(), fixture.Settings);
        var wav = Path.Combine(Path.GetTempPath(), "CardinalTests", Guid.NewGuid().ToString("N") + ".wav");
        Directory.CreateDirectory(Path.GetDirectoryName(wav)!);
        try
        {
            VoiceLines.Decode(voices.Recordings(Argo).Single(r => r.Language == "English(US)"), wav);
            var header = File.ReadAllBytes(wav).AsSpan(0, 12);
            Assert.True(header[..4].SequenceEqual("RIFF"u8) && header[8..].SequenceEqual("WAVE"u8));
            // 4.16 s of 16-bit mono at 48 kHz is about 400 KB.
            Assert.InRange(new FileInfo(wav).Length, 380_000, 420_000);
        }
        finally
        {
            File.Delete(wav);
        }
    }
}
