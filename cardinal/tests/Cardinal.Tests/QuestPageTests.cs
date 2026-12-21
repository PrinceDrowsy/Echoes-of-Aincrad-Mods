using Cardinal.Mods;
using UAssetAPI.Unversioned;

namespace Cardinal.Tests;

[Collection("Game")]
public sealed class QuestPageTests(GameFixture fixture) : IDisposable
{
    public void Dispose() => fixture.ClearMods();

    // Quest 20020 asks for materials 17 and 18, rolls Mob_QST_20020_F1 at both spawn points, and pays 3 of usable 48.
    [Fact]
    public void AQuestPageReadsAndChangesWhatTheQuestAsks()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        var project = new ModProject { Name = "Page" };
        QuestTemplate.Add(game, fixture.Settings, project, new NewQuest(20020, 20900, "Rats in the Cellar", "Clear them out."));
        Assert.Throws<EditException>(() => QuestPages.Read(fixture.Settings, project, 20020));

        var page = QuestPages.Read(fixture.Settings, project, 20900);
        Assert.Equal([new Stack("ItemCategory_Material 17", 1), new Stack("ItemCategory_Material 18", 1)], page.Bring);
        Assert.Contains(page.Spawns, s => s.Spot == "MobPopPoint001" && s.Lot == "Mob_QST_20020_F1");
        Assert.Contains(page.Spawns, s => s.Spot == "MobPopPoint001, rush");
        Assert.Contains(page.Spawns, s => s.Spot == "Boss_ERU_QST_Boss" && s.Lot == "Boss_QST_Sub_0020_02");
        Assert.Equal(new Stack("ItemCategory_Cost 48", 3), page.Reward);

        var lots = QuestPages.Lots(game);
        Assert.Contains("Troll Reaver", lots.Single(l => l.Value == "Mob_QST_20020_F1").Label);
        Assert.Contains(ItemTemplate.Choices(game, project), i => i.Value == "ItemCategory_Material 17");

        var spot = page.Spawns.First(s => s.Spot == "MobPopPoint001");
        var changed = page with
        {
            Bring = [new Stack("ItemCategory_Material 17", 2), new Stack("ItemCategory_Material 18", 1), new Stack("ItemCategory_Material 20", 4)],
            Spawns = [spot with { Lot = "Elite_QST_20020_F1" }],
            Reward = new Stack("ItemCategory_Cost 1", 5),
        };
        QuestPages.Set(game, fixture.Settings, project, changed);
        var again = QuestPages.Read(fixture.Settings, project, 20900);
        Assert.Equal(changed.Bring, again.Bring);
        Assert.Equal("Elite_QST_20020_F1", again.Spawns.First(s => s.Spot == "MobPopPoint001").Lot);
        Assert.Equal(changed.Reward, again.Reward);
        // Setting it again replaces, never piles up.
        QuestPages.Set(game, fixture.Settings, project, changed);
        Assert.Equal(changed.Bring, QuestPages.Read(fixture.Settings, project, 20900).Bring);

        Assert.DoesNotContain(ModBuilder.Check(game, fixture.Settings, project), p => p.Blocks);
        ModBuilder.Install(game, fixture.Settings, project, false);
        RegistryPatch.Build(fixture.Settings);
        using var modded = Game.Open(fixture.Settings, true);
        string Value(string package, string path) =>
            EditableAsset.Load(fixture.Settings, new Usmap(fixture.Settings.MappingsFile!), modded.Spelling(AssetCopier.File(package)), ModConflicts.Scan(fixture.Settings))
                .Values().Single(v => v.Path == path).Value;
        Assert.Equal("20", Value("/Game/ROD/DataAssets/Quests/Free/Free_Sub/QST_Free_20900", "QuestData.ClearCondition.TargetItems[2].ItemId"));
        Assert.Equal("5", Value("/Game/ROD/DataAssets/Quests/Sub/QST_Sub_0900", "QuestData.BaseReward.Num"));
    }
}
