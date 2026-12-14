using Cardinal.Mods;
using Cardinal.Scripts;
using Newtonsoft.Json.Linq;

namespace Cardinal.Tests;

[Collection("Game")]
public sealed class LineTemplateTests(GameFixture fixture) : IDisposable
{
    public void Dispose() => fixture.ClearMods();

    const string Scene = "Flow_pev_01_01_17", Graph = "/Game/ROD/Flow/FlowGraphs/Event/PEV/pev_01_01_17/Flow_pev_01_01_17";
    const string Iori = "A7552243-4FA62A8B-5E0018B7-EC268813", Next = "E9FC9F38-4355D340-8DF9C38A-8CFCCB83";
    const string Bark = "Npc_gev_IOM_00_16000_00100";

    [Fact]
    public void LinesFollowIoriInARow()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        // Iori's spear tip is step 2 of her beta scene. Two new lines after it, the second after the first, and the first
        // borrows his "Hey!" from his partner chatter.
        var project = new ModProject { Name = "Lines" };
        var first = LineTemplate.Add(game, project, new NewLine(Scene, "2", "Mind the shield, too.", Bark));
        var second = LineTemplate.Add(game, project, new NewLine(Scene, project.AddedNodes[0].Node, "Kirito: Got it."));
        Assert.Equal("Main_pev_01_01_17_90000", first);
        Assert.Equal("Main_pev_01_01_17_90010", second);
        Assert.Equal("{Rep_PartnerName_IOM}: Mind the shield, too.", project.FindAddedText("ST_MAIN_PEV_01_01_17", first)!.English);
        Assert.Equal("Kirito: Got it.", project.FindAddedText("ST_MAIN_PEV_01_01_17", second)!.English);
        Assert.Empty(ModBuilder.Check(game, fixture.Settings, project));
        var planned = Script.Load(game, Script.List(game).Single(s => s.Name == Scene)).With(game, project);
        ModBuilder.Install(game, fixture.Settings, project, false);

        using var modded = Game.Open(fixture.Settings, true);
        var script = Script.Load(modded, Script.List(modded).Single(s => s.Package.Equals(Graph, StringComparison.OrdinalIgnoreCase)));
        string After(string id) => Assert.Single(script.Steps.Single(s => s.Id == id).Links).To;
        var one = After(Iori);
        var two = After(one);
        Assert.Equal(Next, After(two));
        Assert.Equal(first, (string?)script.Steps.Single(s => s.Id == one).Fields["TextID"]);
        Assert.Equal(second, (string?)script.Steps.Single(s => s.Id == two).Fields["TextID"]);
        var data = modded.Provider.LoadPackage(modded.Spelling(AssetCopier.File("/Game/ROD/DataAssets/EventTalk/Pev/DA_Main_pev_01_01_17")))
            .GetExports().First();
        var lines = JArray.FromObject(data.Properties.Single(p => p.Name.Text == "TalkInfoArray").Tag!.GenericValue!);
        Assert.Equal([first, second], lines.Skip(1).Select(l => (string?)l["TextID"]));
        Assert.EndsWith("/VO_" + Bark + ".0", (string?)lines[1]["Voice"]!["ObjectPath"]);
        // Iori's lines here have no lip sync to swap, so the new one goes without, like them.
        Assert.Equal(JTokenType.Null, lines[1]["LipSyncData_En"]!.Type);
        Assert.NotEqual(true, (bool?)lines[1]["bNoVioce"]);
        Assert.Equal(JTokenType.Null, lines[2]["Voice"]!.Type);

        // The scene as the project leaves it, read before building, is the scene the build makes.
        static string Shape(Script s) => string.Join("\n", s.Steps.Select(step =>
            $"{step.Number} {step.Kind} {step.Id} {step.Fields["TextID"]} {string.Join(",", step.Links.Select(l => $"{l.Output}>{l.To}:{l.Input}").Order())}"));
        Assert.Equal(Shape(script), Shape(planned));
    }

    [Fact]
    public void RemovingLinesStitchesTheSceneBackUp()
    {
        var game = fixture.Require();
        var script = Script.Load(game, Script.List(game).Single(s => s.Name == Scene));
        var project = new ModProject();
        LineTemplate.Add(game, project, new NewLine(Scene, "2", "One."));
        var one = project.AddedNodes[0].Node;
        LineTemplate.Add(game, project, new NewLine(Scene, one, "Two."));
        var two = project.AddedNodes.Single(n => n.Node != one).Node;

        LineTemplate.Remove(script, project, one);
        var scene = script.With(game, project);
        Assert.Equal(two, Assert.Single(scene.Steps.Single(s => s.Id == Iori).Links).To);
        Assert.Equal(Next, Assert.Single(scene.Steps.Single(s => s.Id == two).Links).To);
        Assert.Equal(["Main_pev_01_01_17_90010"], project.AddedText.Select(t => t.Key));

        LineTemplate.Remove(script, project, two);
        Assert.Equal(0, project.Changes);
        Assert.Throws<EditException>(() => LineTemplate.Remove(script, project, Iori));
    }

    [Theory]
    [InlineData(Scene, "1", "not a line")]
    [InlineData(Scene, "99", "has no step")]
    [InlineData("Flow_Nope", "2", "no script")]
    public void LinesOnlyGoAfterLines(string scene, string after, string problem)
    {
        var game = fixture.Require();
        var e = Assert.Throws<EditException>(() => LineTemplate.Add(game, new ModProject(), new NewLine(scene, after, "Hi.")));
        Assert.Contains(problem, e.Message);
    }

    [Fact]
    public void OnlyRealVoicesCanBeBorrowed()
    {
        var game = fixture.Require();
        var e = Assert.Throws<EditException>(() => LineTemplate.Add(game, new ModProject(), new NewLine(Scene, "2", "Hi.", "Main_nope_00100")));
        Assert.Contains("no voice line to borrow", e.Message);
    }
}
