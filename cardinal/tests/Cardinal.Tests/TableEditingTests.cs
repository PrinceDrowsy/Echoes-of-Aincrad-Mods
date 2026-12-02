using Cardinal.Mods;
using Cardinal.Tables;

namespace Cardinal.Tests;

[Collection("Game")]
public class TableEditingTests(GameFixture fixture)
{
    [Fact]
    public void ImportsOnlyWhatTheSpreadsheetChanged()
    {
        var game = fixture.Require();
        var source = TableCatalog.Discover(game).Single(s => s.Id == GameTests.ActiveSkills);
        var path = Path.Combine(Path.GetTempPath(), $"CardinalTable{Guid.NewGuid():N}.csv");
        // Row 2 keeps its game value, written the way spreadsheets write numbers; row 1 gets one that isn't a number.
        var kept = GameTests.Value(game, GameTests.ActiveSkills, "2", "CoolTime") + ".0";
        File.WriteAllText(path, $"Key,CoolTime,Shine\r\n0,2.5,x\r\n1,soon,\r\n2,{kept},\r\nnope,1,\r\n");
        var project = new ModProject();
        project.Set(new ModEdit(GameTests.ActiveSkills, "2", "CoolTime", "7", "6"));
        try
        {
            var result = TableEditing.ImportCsv(game, fixture.Settings, project, source, path);
            Assert.Equal(1, result.Changed);
            Assert.Equal(["column Shine", "row nope"], result.Missing);
            Assert.StartsWith("1 / CoolTime: ", Assert.Single(result.Problems));
        }
        finally
        {
            File.Delete(path);
        }
        Assert.Equal("2.5", project.Edits.Single(e => e.Row == "0").Value);
        Assert.Equal("7", project.Edits.Single(e => e.Row == "2").Value);
    }
}
