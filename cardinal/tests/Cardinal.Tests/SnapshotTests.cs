namespace Cardinal.Tests;

[Collection("Game")]
public class SnapshotTests(GameFixture fixture)
{
    [Fact]
    public void ListsWhatAnUpdateChanged()
    {
        var game = fixture.Require();
        var old = Snapshot.Take(game, fixture.Settings);
        var path = Path.Combine(Path.GetTempPath(), $"CardinalSnapshot{Guid.NewGuid():N}.json.gz");
        Snapshot now;
        try
        {
            old.Save(path);
            now = Snapshot.Load(path);
        }
        finally
        {
            File.Delete(path);
        }
        Assert.Equal(old.Version, now.Version);
        Assert.Empty(old.Compare(now));

        // Playing game update for a moment: change a value, drop a row and a table, add a line of text.
        var coolTime = old.Tables[GameTests.ActiveSkills]["0"]["CoolTime"];
        now.Tables[GameTests.ActiveSkills]["0"]["CoolTime"] = "99";
        now.Tables[GameTests.HealItems].Remove("1");
        now.Tables.Remove("Items/ColItem");
        now.Text["en"][Game.TextNamespace]["CardinalTest_Line"] = "New line";

        Assert.Equal(
        [
            new GameChange("Table", "Items/ColItem", "", "", "", null),
            new GameChange("Table", GameTests.HealItems, "1", "", "", null),
            new GameChange("Table", GameTests.ActiveSkills, "0", "CoolTime", coolTime, "99"),
            new GameChange("Text", "en", Game.TextNamespace, "CardinalTest_Line", null, "New line"),
        ], old.Compare(now));
    }
}
