using Cardinal.Mods;
using Cardinal.Text;

namespace Cardinal.Tests;

[Collection("Game")]
public class ModCleanTests(GameFixture fixture)
{
    [Fact]
    public void StripsChangesThatMatchTheGame()
    {
        var game = fixture.Require();
        var project = new ModProject();
        // Row 0's CoolTime is 5 in 1.0.6.
        project.Set(new ModEdit(GameTests.ActiveSkills, "0", "CoolTime", "5.0", "4"));
        project.Set(new ModEdit(GameTests.ActiveSkills, "1", "CoolTime", "99"));
        project.SetText(new TextEdit(GameText.English, Game.TextNamespace, "ItemName_Heal_1", GameText.Load(game, GameText.English).Get(Game.TextNamespace, "ItemName_Heal_1")!));
        project.SetText(new TextEdit(GameText.English, Game.TextNamespace, "ItemName_Heal_2", "Test Gift"));

        var (edits, text) = ModClean.Redundant(game, project);
        Assert.Equal("0", Assert.Single(edits).Row);
        Assert.Equal("ItemName_Heal_1", Assert.Single(text).Key);

        Assert.Equal(2, ModClean.Clean(game, project));
        Assert.Equal("1", Assert.Single(project.Edits).Row);
        Assert.Equal("ItemName_Heal_2", Assert.Single(project.TextEdits).Key);
    }
}
