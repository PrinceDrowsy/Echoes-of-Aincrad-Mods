using Cardinal.Mods;
using Cardinal.Text;
using static Cardinal.Tests.GameTests;

namespace Cardinal.Tests;

// A mod Cardinal built, imported as if someone else had made it: every change has to come back.
[Collection("Game")]
public sealed class ModImportTests(GameFixture fixture) : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "CardinalTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, true);
    }

    [Fact]
    public void EveryKindOfTableAndTextChangeComesBack()
    {
        var game = fixture.Require();
        const string chests = "Other/DT_ItemLotTable", rewards = "Other/DT_RewardLotTable", drops = "RewardParams[0].RewardLotParams";
        var project = new ModProject { Name = "Foreign" };
        project.Set(new ModEdit(HealItems, "1", "MaxStack", "500", "999"));
        project.SetListEntry(new ListEntry(rewards, "E012001_01", drops, 0, new() { ["Weight"] = "5" }));
        project.SetRow(new RowAddition(chests, "CardinalTestLot", "E012001_2", new() { ["ItemLotParams[0].Item.ItemId"] = "44" }));
        TextEditing.Set(project, GameText.Load(game, GameText.English), GameText.English, Game.TextNamespace, "ItemName_Heal_1", "Test Gift");
        project.SetAddedText(new AddedText(Game.TextNamespace, "CardinalImportTest", new() { ["en"] = "Hello", ["ja-JP"] = "こんにちは" }));
        // A new weapon with one more name in its plain list of names than the dagger it copies.
        const string daggers = "Items/DaggerWeaponItem";
        const string name = "Accumulator";
        Assert.NotEqual(name, Value(game, daggers, "3", "ModNames[0]") ?? name);
        project.SetRow(new RowAddition(daggers, "60", "3", []));
        project.SetListEntry(new ListEntry(daggers, "60", "ModNames", 0, new() { [""] = name }));
        ModBuilder.Build(game, fixture.Settings, project, folder);

        var result = ModImport.Import(fixture.Settings, folder, "Imported");
        var imported = result.Project;
        Assert.Empty(result.Skipped);
        Assert.Empty(result.Replaced);
        // The original's build stamp is the only file that isn't a table or text.
        Assert.Equal(["EchoesofAincrad/Cardinal/Builds/Foreign.json"], result.Added);
        Assert.Equal(ModProject.DefaultPriority + 1, imported.Priority);

        Assert.Equal("500", imported.Find(HealItems, "1", "MaxStack")?.Value);
        var entry = Assert.Single(imported.AddedListEntries, e => e.Table == rewards);
        Assert.Equal(("E012001_01", drops), (entry.Row, entry.List));
        Assert.NotNull(imported.FindRow(chests, "CardinalTestLot"));
        Assert.NotNull(imported.FindRow(daggers, "60"));
        var named = Assert.Single(imported.AddedListEntries, e => e.Table == daggers);
        Assert.Equal(("60", "ModNames", name), (named.Row, named.List, named.Fields.GetValueOrDefault("")));
        Assert.Equal("Test Gift", imported.FindText(GameText.English, Game.TextNamespace, "ItemName_Heal_1")?.Value);
        Assert.Equal("こんにちは", imported.FindAddedText(Game.TextNamespace, "CardinalImportTest")?.Text["ja-JP"]);
        // And it builds as it stands.
        Assert.Empty(ModBuilder.Check(game, fixture.Settings, imported));
    }
}
