using Cardinal.Mods;
using Cardinal.Tables;
using CUE4Parse.UE4.Assets.Exports;
using Newtonsoft.Json.Linq;

namespace Cardinal.Tests;

[Collection("Game")]
public sealed class NpcTemplateTests(GameFixture fixture) : IDisposable
{
    public void Dispose() => fixture.ClearMods();

    const string Scene = "Flow_pev_01_01_17", Graph = "/Game/ROD/Flow/FlowGraphs/Event/PEV/pev_01_01_17/Flow_pev_01_01_17";

    [Fact]
    public void ArgoLooksAlikeStandStill()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        // Argo (1004) turns up in six places over the story. Her lookalike keeps to one, in the Town of Beginnings.
        var project = new ModProject { Name = "Npc" };
        var sources = TableCatalog.Discover(game);
        var id = NpcTemplate.NextId(game, project);
        Assert.Equal(NpcTemplate.First, id);
        var notes = NpcTemplate.Add(game, fixture.Settings, project, sources, new NewNpc("1004", id, "1000 2000 300", 90, Scene));
        Assert.Contains("Town of Beginnings", notes[0]);
        Assert.Equal(id + 1, NpcTemplate.NextId(game, project));

        void Refused(NewNpc npc, string why) =>
            Assert.Contains(why, Assert.Throws<EditException>(() => NpcTemplate.Add(game, fixture.Settings, project, sources, npc)).Message);
        Refused(new NewNpc("1004", id, "0 0 0", null, Scene), "already taken");
        Refused(new NewNpc("1004", 2900, "0 0 0", null, Scene), "start at ID");
        Refused(new NewNpc("9001", id + 1, "0 0 0", null, Scene), "doesn't stand in a town");
        Refused(new NewNpc("1004", id + 1, "0 0", null, Scene), "three numbers");

        Assert.Empty(ModBuilder.Check(game, fixture.Settings, project));
        ModBuilder.Install(game, fixture.Settings, project, false);
        Assert.Empty(RegistryPatch.Build(fixture.Settings).Problems);

        using var modded = Game.Open(fixture.Settings, true);
        JObject Fields(string path) => JObject.FromObject(modded.Load<UObject>(modded.Spelling(AssetCopier.File(path))).Properties
            .ToDictionary(p => p.Name.Text, p => p.Tag?.GenericValue));
        var data = Fields($"/Game/ROD/DataAssets/Character/NPC/Data/001_TownOfBigining/NPCData_{id}");
        Assert.Equal($"NPC{id}", (string?)data["NameKey"]);
        var sequence = Assert.Single((JArray)data["SequenceData"]!);
        Assert.Equal(0, (int?)sequence["Min"]);
        Assert.Equal(-1, (int?)sequence["SubMin"]);
        Assert.EndsWith($"NPCAction_{id}_1", ((string?)sequence["Actions"]!["AssetPathName"])!.Split('.')[0]);
        var stand = Assert.Single((JArray)Fields($"/Game/ROD/DataAssets/Character/NPC/Action/001_TownOfBigining/NPCAction_{id}_1")["RootData"]!);
        Assert.Equal(2000, (double?)stand["Location"]!["Y"]);
        Assert.Equal(90, (double?)stand["Rotator"]!["Yaw"]);

        var tables = TableCatalog.Discover(modded);
        Assert.Contains(tables.Single(t => t.Id == "Other/DT_NPC_001").Load(modded).Rows, r => r.Fields["ID"]?.ToString() == id.ToString());
        var step = Assert.Single((JArray)tables.Single(t => t.Id == "Story/SubStories").Load(modded).Rows.Single(r => r.Key == id.ToString()).Fields["ProgressInfo"]!);
        Assert.Equal("ERODTown::TOB", (string?)step["Town"]);
        Assert.StartsWith(Graph, (string?)step["TalkFlowGraph"]!["AssetPathName"]);
    }
}
