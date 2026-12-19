using Cardinal.Mods;
using Cardinal.Tables;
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
        // Its build stamp was only ever for Cardinal, so nothing keeps the original installed.
        Assert.Empty(result.Added);
        Assert.Null(result.ComparedWith);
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

    [Fact]
    public void AModFromAnOlderVersionKeepsOnlyItsOwnChanges()
    {
        var game = fixture.Require();
        // A mod made before an update: it changes MaxStack, but it also still carries the sell price, icon and name the
        // old version had, which the update has since changed. Only MaxStack is the mod's.
        var price = (int.Parse(Value(game, HealItems, "1", "SellAmount")!) + 7).ToString();
        var project = new ModProject { Name = "OldMod" };
        project.Set(new ModEdit(HealItems, "1", "MaxStack", "500", "999"));
        project.Set(new ModEdit(HealItems, "1", "SellAmount", price, null));
        const string icon = "/Game/ROD/DataAssets/Items/Textures/T_Item_Heal2.T_Item_Heal2";
        project.Set(new ModEdit(HealItems, "1", "ThumbnailTexture", icon, null));
        // Another row plays one the mod added itself, while the update went and added a different one under its key.
        var other = TableCatalog.Discover(game).Single(t => t.Id == UseItems).Load(game).Rows[1].Key;
        project.Set(new ModEdit(UseItems, other, "MaxStack", "400", null));
        var english = GameText.Load(game, GameText.English);
        TextEditing.Set(project, english, GameText.English, Game.TextNamespace, "ItemName_Heal_1", "Old Potion");
        ModBuilder.Build(game, fixture.Settings, project, folder);

        var old = Snapshot.Take(game, fixture.Settings);
        old.Tables[HealItems]["1"]["SellAmount"] = price;
        // Snapshots keep a reference in two halves.
        old.Tables[HealItems]["1"]["ThumbnailTexture.AssetPathName"] = icon;
        old.Tables[UseItems].Remove(other);
        old.Text[GameText.English][Game.TextNamespace]["ItemName_Heal_1"] = "Old Potion";
        old = new Snapshot { Version = "Steam build 1", Taken = old.Taken, Tables = old.Tables, Text = old.Text };

        var result = ModImport.Import(fixture.Settings, folder, "Imported", old);
        Assert.Equal("Steam build 1", result.ComparedWith);
        Assert.Contains("the update has since added its own", Assert.Single(result.Skipped, s => s.StartsWith($"{UseItems} / {other}:")));
        Assert.Null(result.Project.Find(UseItems, other, "MaxStack"));
        Assert.Equal("500", result.Project.Find(HealItems, "1", "MaxStack")?.Value);
        Assert.Null(result.Project.Find(HealItems, "1", "SellAmount"));
        Assert.Null(result.Project.Find(HealItems, "1", "ThumbnailTexture"));
        Assert.Null(result.Project.FindText(GameText.English, Game.TextNamespace, "ItemName_Heal_1"));

        // Against the game as it is now, the old values look like the mod's own.
        var plain = ModImport.Import(fixture.Settings, folder, "Imported");
        Assert.Equal(price, plain.Project.Find(HealItems, "1", "SellAmount")?.Value);
        Assert.Equal(icon, plain.Project.Find(HealItems, "1", "ThumbnailTexture")?.Value);
        Assert.Equal("Old Potion", plain.Project.FindText(GameText.English, Game.TextNamespace, "ItemName_Heal_1")?.Value);
    }
}
