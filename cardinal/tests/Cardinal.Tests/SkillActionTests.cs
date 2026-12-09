using Cardinal.Skills;
using Newtonsoft.Json.Linq;

namespace Cardinal.Tests;

// Timings checked by hand against the montages; an update that moves them trips these on purpose.
[Collection("Game")]
public class SkillActionTests(GameFixture fixture)
{
    SkillRow Row(SkillActions actions, string weapon, string id) =>
        Assert.Single(actions.List(), r => r.Weapon == weapon && r.Id == id);

    [Fact]
    public void LinearHitsWhenTheThrustLands()
    {
        var game = fixture.Require();
        var actions = new SkillActions(game);
        var linear = actions.Load(Row(actions, "Rapier", "Linear"));

        Assert.Equal(game.Text("SwordSkillName_02_001"), linear.Name);
        Assert.Equal(800, linear.Range);
        var montage = Assert.Single(linear.Male);
        var hit = Assert.Single(montage.Windows, w => w.Kind == "hit");
        Assert.Equal(0.597, hit.Start, 3);
        Assert.Equal(0.695, hit.End, 3);
        Assert.Equal(250, hit.Settings["BoxSize"]!["Y"]!.Value<double>());
        Assert.Contains(montage.Windows, w => w.Kind == "rumble" && Math.Abs(w.Start - hit.Start) < 0.01);

        // A tenth of a second before the hit the rapier is still drawn back past the hip; as the hit lands it's thrust
        // out 80 cm ahead. If the montage and sequence clocks ever drift apart, this is where it shows.
        Assert.True(montage.Grip.Last(g => g.Time <= hit.Start - 0.1).Position.Y < -50);
        Assert.True(montage.Grip.First(g => g.Time >= hit.Start).Position.Y > 75);
        Assert.Equal(Math.Floor(montage.Length * SkillActions.SampleRate) + 1, montage.Grip.Count);
    }

    [Fact]
    public void BothPlacesTheGameKeepsMontagesAreRead()
    {
        var game = fixture.Require();
        var actions = new SkillActions(game);
        // Rapier skills are only in their abilities; the axe throw only in the tables, its female row misspelled.
        Assert.Single(Row(actions, "Rapier", "Linear").Male);
        var throwSkill = Row(actions, "Axe", "ChainAngler");
        Assert.Single(throwSkill.Male);
        Assert.Single(throwSkill.Female);
        Assert.NotNull(throwSkill.Skill);
        Assert.Equal(12, actions.List().Count(r => r.Weapon == "OneHandedSword" && r.Skill is not null));
    }

    [Fact]
    public void EveryActionExports()
    {
        var game = fixture.Require();
        var folder = Path.Combine(Path.GetTempPath(), "CardinalTests", Guid.NewGuid().ToString("N"));
        try
        {
            var results = Export.Skills(game, _ => true, folder);
            Assert.True(results.Count >= 200, $"only {results.Count} actions");
            Assert.Empty(results.Where(r => r.Error is not null).Select(r => $"{r.Weapon}/{r.Id}: {r.Error}"));
            Assert.True(File.Exists(Path.Combine(folder, "Rapier", "Linear.json")));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
