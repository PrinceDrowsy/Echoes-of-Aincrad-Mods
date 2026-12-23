using System.Text.RegularExpressions;
using Cardinal.Mods;
using Cardinal.Scripts;
using Cardinal.Tables;
using Cardinal.Text;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Objects.UObject;
using Newtonsoft.Json.Linq;
using static Cardinal.Tests.GameTests;

namespace Cardinal.Tests;

// No pretend mods here: real builds go into the fixture's linked Paks folder and get read back the way the game loads them.
[Collection("Game")]
public sealed class BuildTests(GameFixture fixture) : IDisposable
{
    public void Dispose() => fixture.ClearMods();

    static ModProject CoolTime(string name, string value)
    {
        var project = new ModProject { Name = name };
        project.Set(new ModEdit(ActiveSkills, "0", "CoolTime", value, "5"));
        return project;
    }

    [Fact]
    public void AnInstalledModChangesValuesTextAndItems()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        var project = CoolTime("Test", "1");
        project.Set(new ModEdit(HealItems, "1", "MaxStack", "500", "999"));
        TextEditing.Set(project, GameText.Load(game, GameText.English), GameText.English, Game.TextNamespace, "ItemName_Heal_1", "Test Gift");
        var sources = TableCatalog.Discover(game);
        var id = ItemTemplate.NextId(game, sources.Single(s => s.Id == UseItems), project);
        ItemTemplate.Add(game, fixture.Settings, project, sources,
            new NewItem(UseItems, "1", id, "Test Item", "A test.") { Translations = { ["ja-JP"] = ("テスト", "テストです。") } });
        Assert.Throws<EditException>(() => ItemTemplate.Add(game, fixture.Settings, project, sources, new NewItem(HealItems, "1", 2, "Pickup", "A pickup.")));

        Assert.Empty(ModBuilder.Check(game, fixture.Settings, project));
        var files = ModBuilder.Install(game, fixture.Settings, project, false);
        Assert.Equal(["Test_1000_P.pak", "Test_1000_P.ucas", "Test_1000_P.utoc"], files.Select(Path.GetFileName).Order());
        Assert.Throws<IOException>(() => ModBuilder.Install(game, fixture.Settings, project, false));

        using var modded = Game.Open(fixture.Settings, true);
        var key = id.ToString();
        Assert.Equal("1", Value(modded, ActiveSkills, "0", "CoolTime"));
        Assert.Equal("500", Value(modded, HealItems, "1", "MaxStack"));
        Assert.Equal("Test Gift", modded.Text("ItemName_Heal_1"));
        Assert.Equal(Value(game, UseItems, "1", "MaxStack"), Value(modded, UseItems, key, "MaxStack"));
        var nameKey = Value(modded, UseItems, key, "ItemKey")!;
        Assert.Equal("Test Item", modded.Text(nameKey));
        Assert.Equal("テスト", GameText.Load(modded, "ja-JP").Get(Game.TextNamespace, nameKey));
    }

    [Fact]
    public void NewTextGoesInTheStringTableItNames()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        // A scene's own table, which is where its Talk steps read their lines.
        const string scene = "ST_MAIN_PEV_01_01_17", key = "Cardinal_BuildTest_Scene";
        var project = new ModProject { Name = "SceneText" };
        project.SetAddedText(new AddedText(scene, key, new() { ["en"] = "Hello from Cardinal", ["ja-JP"] = "カーディナルより" }));
        project.SetAddedText(new AddedText("ST_NoSuchTable", "Cardinal_BuildTest_Nowhere", new() { ["en"] = "Lost" }));
        Assert.Contains("no string table called ST_NoSuchTable", Assert.Single(ModBuilder.Check(game, fixture.Settings, project)).Problem);
        project.RemoveAddedText("ST_NoSuchTable", "Cardinal_BuildTest_Nowhere");

        Assert.Empty(ModBuilder.Check(game, fixture.Settings, project));
        ModBuilder.Install(game, fixture.Settings, project, false);
        using var modded = Game.Open(fixture.Settings, true);
        var path = modded.StringTablePath(scene)!;
        var table = modded.Provider.LoadPackageObject<CUE4Parse.UE4.Assets.Exports.Internationalization.UStringTable>(
            path[..path.LastIndexOf('.')] + "." + scene).StringTable;
        Assert.Equal(scene, table.TableNamespace);
        Assert.Equal("Hello from Cardinal", table.KeysToEntries[key]);
        // The scene's own lines are all still there.
        Assert.Contains("Main_pev_01_01_17_00100", table.KeysToEntries.Keys);
        Assert.Equal("カーディナルより", GameText.Load(modded, "ja-JP").Get(scene, key));
    }

    [Fact]
    public void ValueRulesChangeEveryMatchingRowButLeaveHandEditsAlone()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        const string Maces = "Items/MaceWeaponItem";
        var project = new ModProject { Name = "Rules" };
        // In 1.0.6 maces 2 and 3 are blunt, with WeaponAttack 25 and 45; maces 1, 4 and 6 slash, with 45, 45 and 55.
        project.SetValueRule(new ValueRule(Maces, "WeaponAttack", new() { ["WeaponStrikeType"] = "Blunt" }, 1.1, null, null));
        project.SetValueRule(new ValueRule(Maces, "WeaponAttack", new() { ["WeaponStrikeType"] = "EStrikeType::Slash" }, null, -5, null));
        project.SetValueRule(new ValueRule(Maces, "WeaponAttack", new() { ["WeaponStrikeType"] = "Pierce" }, 2, null, null));
        project.SetValueRule(new ValueRule(ActiveSkills, "CoolTime", null, null, null, "3"));
        project.Set(new ModEdit(Maces, "3", "WeaponAttack", "99", "45"));

        var problem = Assert.Single(ModBuilder.Check(game, fixture.Settings, project));
        Assert.False(problem.Blocks);
        Assert.Equal($"rule {Maces} / WeaponAttack, WeaponStrikeType Pierce", problem.Change);
        ModBuilder.Install(game, fixture.Settings, project, false);

        using var modded = Game.Open(fixture.Settings, true);
        Assert.Equal("28", Value(modded, Maces, "2", "WeaponAttack"));
        Assert.Equal("99", Value(modded, Maces, "3", "WeaponAttack"));
        Assert.Equal("40", Value(modded, Maces, "1", "WeaponAttack"));
        Assert.Equal("50", Value(modded, Maces, "6", "WeaponAttack"));
        Assert.Equal("3", Value(modded, ActiveSkills, "0", "CoolTime"));
    }

    // Saves keep known recipes as uint16, keyed by the item they make, so craftable items stop at 65,535.
    [Fact]
    public void CraftableItemsStayWithinSixteenBits()
    {
        var game = fixture.Require();
        var sources = TableCatalog.Discover(game);
        Assert.Throws<EditException>(() => ItemTemplate.Add(game, fixture.Settings, new ModProject(), sources, new NewItem(UseItems, "1", 70000, "Too Big", "A test.")));
        Assert.NotEmpty(ItemTemplate.Add(game, fixture.Settings, new ModProject(), sources, new NewItem("Items/MaterialItem", "1", 70000, "Big Ore", "A test.")));
        Assert.True(ItemTemplate.NextId(game, sources.Single(s => s.Id == "Items/LowerItem"), new ModProject()) <= ItemTemplate.MaxCraftableId);

        var project = new ModProject { Name = "Recipes" };
        project.SetRow(new RowAddition("Items/UsableRecipe", "70000", "1", []));
        Assert.True(Assert.Single(ModBuilder.Check(game, fixture.Settings, project)).Blocks);
    }

    [Fact]
    public void ANewWeaponCanShowAMeshOfItsOwn()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        const string Maces = "Items/MaceWeaponItem", Parts = "/Game/ROD/DataAssets/AvatarParts/Equipment/Mace/AvatarParts_Mace_";
        var sources = TableCatalog.Discover(game);
        var project = new ModProject { Name = "Mace" };
        // Mace 38 belongs to the DLC: its model asset sits in the registry even without the DLC, and the game would grab that
        // one instead (・_・;)
        Assert.Throws<EditException>(() => ItemTemplate.Add(game, fixture.Settings, new ModProject(), sources, new NewItem(Maces, "2", 38, "Test Mace", "A test.")));
        var id = ItemTemplate.NextId(game, sources.Single(s => s.Id == Maces), project);
        Assert.True(id > 38);
        ItemTemplate.Add(game, fixture.Settings, project, sources, new NewItem(Maces, "2", id, "Test Mace", "A test.") { OwnMesh = true });
        Assert.Throws<EditException>(() => ItemTemplate.Add(game, fixture.Settings, new ModProject(), sources,
            new NewItem(Maces, "2", 1000, "Test Mace", "A test.") { OwnMesh = true }));
        Assert.Throws<EditException>(() => ItemTemplate.Add(game, fixture.Settings, new ModProject(), sources,
            new NewItem("Items/UpperItem", "1001", 9999, "Test Top", "A test.") { OwnMesh = true }));

        ModBuilder.Install(game, fixture.Settings, project, false);
        Assert.Empty(RegistryPatch.Build(fixture.Settings).Problems);

        using var modded = Game.Open(fixture.Settings, true);
        var copy = modded.Load<UObject>(AssetCopier.File($"{Parts}{id:00000}"));
        Assert.Equal($"/Game/ROD/ITM/Weapons/Hero/004_Maces/WH004{id:000}/SK_ITM_WH004{id:000}.SK_ITM_WH004{id:000}",
            copy.GetOrDefault<FSoftObjectPath>("MainWeaponMesh").AssetPathName.Text);
        Assert.Equal(game.Load<UObject>(AssetCopier.File(Parts + "00002")).Properties.Select(p => p.Name.Text), copy.Properties.Select(p => p.Name.Text));
        // Equip a weapon with no upgrade row and the game crashes on the spot.
        string Attack(Game from, string row) => Table.Cell(TableCatalog.Discover(from).Single(t => t.Id == "Items/MaceWeaponEnhancement")
            .Load(from).Rows.Single(r => r.Key == row).Fields["BaseWeaponATK"]!);
        Assert.Contains(", ", Attack(game, "2"));
        Assert.Equal(Attack(game, "2"), Attack(modded, id.ToString()));
    }

    [Fact]
    public void ANewQuestRunsItsOwnCopiedFlow()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        // A quest's asset names its flow and the playable quest names its parent: both must be able to point at the
        // mod's own copies, or a new quest could only ever run a story the game already has.
        const string Flows = "/Game/ROD/Flow/FlowGraphs/Quest/Sub/", Assets = "/Game/ROD/DataAssets/QuestAssets/Sub/", Quests = "/Game/ROD/DataAssets/Quests/";
        var project = new ModProject { Name = "OwnFlow" };
        project.SetAsset(new AssetCopy(Flows + "Flow_QST_Sub_0020", Flows + "Flow_QST_Sub_0901"));
        project.SetAsset(new AssetCopy(Assets + "DA_QuestAsset_Sub_0020", Assets + "DA_QuestAsset_Sub_0901") { Fields = { ["QuestFlowGraph"] = Flows + "Flow_QST_Sub_0901" } });
        project.SetAsset(new AssetCopy(Quests + "Sub/QST_Sub_0020", Quests + "Sub/QST_Sub_0901") { Fields = { ["QuestAsset"] = Assets + "DA_QuestAsset_Sub_0901" } });
        project.SetAsset(new AssetCopy(Quests + "Free/Free_Sub/QST_Free_20020", Quests + "Free/Free_Sub/QST_Free_20901") { Fields = { ["ParentData"] = Quests + "Sub/QST_Sub_0901" } });
        Assert.Empty(ModBuilder.Check(game, fixture.Settings, project));
        // Pointing at a copy nobody made is still caught.
        project.SetAsset(new AssetCopy(Assets + "DA_QuestAsset_Sub_0020", Assets + "DA_QuestAsset_Sub_0901") { Fields = { ["QuestFlowGraph"] = Flows + "Flow_QST_Sub_0902" } });
        Assert.Contains("doesn't have", Assert.Single(ModBuilder.Check(game, fixture.Settings, project)).Problem);
        project.SetAsset(new AssetCopy(Assets + "DA_QuestAsset_Sub_0020", Assets + "DA_QuestAsset_Sub_0901") { Fields = { ["QuestFlowGraph"] = Flows + "Flow_QST_Sub_0901" } });
        ModBuilder.Install(game, fixture.Settings, project, false);

        using var modded = Game.Open(fixture.Settings, true);
        string Field(string package, string field) => JObject.FromObject(modded.Load<UObject>(modded.Spelling(AssetCopier.File(package))).Properties
            .ToDictionary(p => p.Name.Text, p => p.Tag?.GenericValue))[field]!.ToString(Newtonsoft.Json.Formatting.None);
        Assert.Contains("Flow_QST_Sub_0901", Field(Assets + "DA_QuestAsset_Sub_0901", "QuestFlowGraph"));
        Assert.Contains("QST_Sub_0901", Field(Quests + "Free/Free_Sub/QST_Free_20901", "ParentData"));
    }

    [Fact]
    public void ANewQuestTakesAFreeNumberAndTheGamesOwnNameKeys()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        var project = new ModProject { Name = "NewQuest" };
        var id = QuestTemplate.NextId(game, project);
        Assert.True(id >= QuestTemplate.First);
        // Not a side quest's type, a number the game ships, or a DLC 2 quest only GameConfig's ExploreQuests knows about yet.
        foreach (var bad in new[] { 30950, 20020, 20062, 20068 })
            Assert.Throws<EditException>(() => QuestTemplate.Add(game, fixture.Settings, new ModProject(), new NewQuest(20020, bad, "Test", "A test.")));
        var notes = QuestTemplate.Add(game, fixture.Settings, project, new NewQuest(20020, id, "Rats in the Cellar", "Clear them out."));
        Assert.Equal(4, notes.Count);
        Assert.Equal(id + 1, QuestTemplate.NextId(game, project));
        Assert.Equal([(id, "Rats in the Cellar")], QuestTemplate.Made(project));
        var four = (id % 10000).ToString("0000");
        Assert.Equal(4, project.AddedAssets.Count);
        Assert.Equal(["QuestName_Sub_" + four, "QuestDescription_Sub_" + four], project.AddedText.Select(t => t.Key));
        Assert.Empty(ModBuilder.Check(game, fixture.Settings, project));
        ModBuilder.Install(game, fixture.Settings, project, false);

        using var modded = Game.Open(fixture.Settings, true);
        string Field(string package, string field) => JObject.FromObject(modded.Load<UObject>(modded.Spelling(AssetCopier.File(package))).Properties
            .ToDictionary(p => p.Name.Text, p => p.Tag?.GenericValue))[field]!.ToString(Newtonsoft.Json.Formatting.None);
        Assert.Contains($"Flow_QST_Sub_{four}", Field($"/Game/ROD/DataAssets/QuestAssets/Sub/DA_QuestAsset_Sub_{four}", "QuestFlowGraph"));
        Assert.Contains($"QST_Sub_{four}", Field($"/Game/ROD/DataAssets/Quests/Free/Free_Sub/QST_Free_{id}", "ParentData"));
        // Start Quest shows the name key the data holds, so both assets hold the new one.
        Assert.Contains($"\"NameKey\":\"QuestName_Sub_{four}\"", Field($"/Game/ROD/DataAssets/Quests/Sub/QST_Sub_{four}", "QuestData"));
        Assert.Contains($"\"NameKey\":\"QuestName_Sub_{four}\"", Field($"/Game/ROD/DataAssets/Quests/Free/Free_Sub/QST_Free_{id}", "QuestData"));
        Assert.Equal("Rats in the Cellar", modded.SourceText("QuestName_Sub_" + four));
    }

    [Fact]
    public void ValuesInsideMapsChangeByTheirKey()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        // Which enemies a quest spawns and where its boss waits live in maps, reached by key the way asset show lists them.
        const string Sub = "/Game/ROD/DataAssets/Quests/Sub/";
        const string Mobs = "QuestData.MobCharMap[MobPopPoint001].NormalEnemyAssignParams.FloorCharAssignParams[0].MazeDepthCharGroupLotKeys[0]";
        const string Boss = "QuestData.PlacementCharMap[Boss_QST_Sub_0005_02].MainStoryProgressSpawnThreshold";
        var project = new ModProject { Name = "Maps" };
        project.SetFieldEdit(new FieldEdit(Sub + "QST_Sub_0005", Boss, "5"));
        project.SetAsset(new AssetCopy(Sub + "QST_Sub_0001", Sub + "QST_Sub_0901") { Fields = { [Mobs] = "Mob_QST_20030_F1" } });
        project.SetFieldEdit(new FieldEdit(Sub + "QST_Sub_0005", "QuestData.PlacementCharMap[Nobody].MainStoryProgressSpawnThreshold", "1"));
        Assert.Contains("has no entry Nobody", Assert.Single(ModBuilder.Check(game, fixture.Settings, project)).Problem);
        project.RemoveFieldEdit(Sub + "QST_Sub_0005", "QuestData.PlacementCharMap[Nobody].MainStoryProgressSpawnThreshold");
        Assert.Empty(ModBuilder.Check(game, fixture.Settings, project));
        ModBuilder.Install(game, fixture.Settings, project, false);

        // Read back through the game's own reader, which lists a map as Key and Value pairs.
        using var modded = Game.Open(fixture.Settings, true);
        JToken Entry(string package, string map, string key) => JObject.FromObject(modded.Load<UObject>(modded.Spelling(AssetCopier.File(package))).Properties
                .ToDictionary(p => p.Name.Text, p => p.Tag?.GenericValue))["QuestData"]![map]!
            .Single(e => e["Key"]!.ToString() == key)["Value"]!;
        Assert.Equal(5, (int)Entry(Sub + "QST_Sub_0005", "PlacementCharMap", "Boss_QST_Sub_0005_02")["MainStoryProgressSpawnThreshold"]!);
        Assert.Equal("Mob_QST_20030_F1", (string?)Entry(Sub + "QST_Sub_0901", "MobCharMap", "MobPopPoint001").SelectToken("NormalEnemyAssignParams.FloorCharAssignParams[0].MazeDepthCharGroupLotKeys[0]"));
    }

    [Fact]
    public void ANewOutfitGetsASetOfItsOwn()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        const string Tops = "Items/UpperItem", Sets = "/Game/ROD/DataAssets/AvatarParts/Costumes/Upper/AvatarMesh_Upper";
        var sources = TableCatalog.Discover(game);
        var project = new ModProject { Name = "Top" };
        // Sets 1-30, 38 and 99 are the game's and 40-52 the DLC's, so 31 is the first one free.
        var id = ItemTemplate.NextId(game, sources.Single(s => s.Id == Tops), project);
        Assert.Equal(31001, id);
        Assert.Throws<EditException>(() => ItemTemplate.Add(game, fixture.Settings, new ModProject(), sources, new NewItem(Tops, "1001", 2001, "Top", "A test.")));
        Assert.Throws<EditException>(() => ItemTemplate.Add(game, fixture.Settings, new ModProject(), sources, new NewItem(Tops, "1001", 31002, "Top", "A test.")));
        ItemTemplate.Add(game, fixture.Settings, project, sources, new NewItem(Tops, "1001", id, "Test Top", "A test.") { OwnMesh = true });
        Assert.Equal(32001, ItemTemplate.NextId(game, sources.Single(s => s.Id == Tops), project));

        ModBuilder.Install(game, fixture.Settings, project, false);
        Assert.Empty(RegistryPatch.Build(fixture.Settings).Problems);
        using var modded = Game.Open(fixture.Settings, true);
        var set = modded.Load<UObject>(AssetCopier.File(Sets + "031"));
        Assert.Equal("/Game/ROD/CHR/Humans/Costumes/Upper/UM031001/SK_CHR_UM031001.SK_CHR_UM031001",
            set.GetOrDefault<FSoftObjectPath[]>("MaleAvatarMeshes")[0].AssetPathName.Text);
        Assert.Equal("/Game/ROD/CHR/Humans/Costumes/Upper/UF031001/SK_CHR_UF031001_MorphData.SK_CHR_UF031001_MorphData",
            set.GetOrDefault<FSoftObjectPath>("FemaleMorphToolsRuntimeData").AssetPathName.Text);
    }

    [Fact]
    public void AMaterialsValuesAreListed()
    {
        var game = fixture.Require();
        const string Hair = "/Game/ROD/CHR/Humans/HeadGear/HG001001/Materials/MI_CHR_HG001001_mat";
        var listed = EditableAsset.Load(fixture.Settings, new UAssetAPI.Unversioned.Usmap(fixture.Settings.MappingsFile!), game.Spelling(AssetCopier.File(Hair)));
        Assert.Contains(listed.Values(), v => v.Path == "TextureParameterValues[1].ParameterInfo.Name" && v.Value == "CustomMask");
        Assert.NotEmpty(listed.Unset());
    }

    [Fact]
    public void AValueInsideABlueprintsDefaultsChanges()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        // The Healing Potion's heal lives on its effect's defaults, which grow from GE_ItemBase, not in any table.
        const string Potion = "/Game/ROD/GameplayAbilities/Items/Use/GE_Item_U_00001", Heal = "Modifiers[0].ModifierMagnitude.CustomMagnitude.Coefficient.Value";
        var project = new ModProject { Name = "Potion" };
        project.SetFieldEdit(new FieldEdit(Potion, Heal, "23"));
        // Left at its default, so it isn't stored, but it's listed and can be set: the effect's own class is a Blueprint
        // the mappings don't list, so its fields come from GameplayEffect, two classes up.
        var listed = EditableAsset.Load(fixture.Settings, new UAssetAPI.Unversioned.Usmap(fixture.Settings.MappingsFile!), game.Spelling(AssetCopier.File(Potion)));
        Assert.Contains("bDenyOverflowApplication", listed.Unset());
        Assert.DoesNotContain(listed.Values(), v => v.Path == "bDenyOverflowApplication");
        project.SetFieldEdit(new FieldEdit(Potion, "bDenyOverflowApplication", "true"));
        project.SetFieldEdit(new FieldEdit(Potion, "StackLimitCount", "3"));
        project.SetFieldEdit(new FieldEdit(Potion, "Period.Value", "soon"));
        Assert.Contains("needs a number", Assert.Single(ModBuilder.Check(game, fixture.Settings, project)).Problem);
        project.RemoveFieldEdit(Potion, "Period.Value");
        Assert.Empty(ModBuilder.Check(game, fixture.Settings, project));
        ModBuilder.Install(game, fixture.Settings, project, false);

        using var modded = Game.Open(fixture.Settings, true);
        JObject Defaults(Game from) => JObject.FromObject(from.Provider.LoadPackage(from.Spelling(AssetCopier.File(Potion))).GetExports()
            .Single(e => e.Name == "Default__GE_Item_U_00001_C").Properties.ToDictionary(p => p.Name.Text, p => p.Tag?.GenericValue));
        Assert.Equal(11.5f, (float)Defaults(game).SelectToken(Heal)!);
        Assert.Equal(23f, (float)Defaults(modded).SelectToken(Heal)!);
        Assert.Equal(3, (int)Defaults(modded)["StackLimitCount"]!);
        Assert.True((bool)Defaults(modded)["bDenyOverflowApplication"]!);
        Assert.Equal(10f, (float)Defaults(modded).SelectToken("DurationMagnitude.ScalableFloatMagnitude.Value")!);
    }

    // A built mod carries whole tables from one game build, so it has to say which one.
    [Fact]
    public void BuildsSayWhichGameBuildTheyCameFrom()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        ModBuilder.Install(game, fixture.Settings, CoolTime("Stamped", "1"), false);
        var scan = ModConflicts.Scan(fixture.Settings);
        var mod = Assert.Single(scan.Mods, m => m.Name.Contains("Stamped"));
        Assert.Equal(Snapshot.GameVersion(fixture.Settings), mod.Stamp!.Game);
        Assert.DoesNotContain(mod.Assets, a => a.StartsWith(ModBuilder.DataFolder, StringComparison.OrdinalIgnoreCase));

        var stamp = new BuildStamp("Steam build 1", "0.7.0");
        Assert.True(ModConflicts.Stale(stamp, "Steam build 2"));
        Assert.False(ModConflicts.Stale(stamp, "Steam build 1"));
        Assert.False(ModConflicts.Stale(stamp, Snapshot.UnknownVersion));
        Assert.False(ModConflicts.Stale(null, "Steam build 2"));
    }

    // Two mods replacing the same table hide one another's changes; Patch names them so they get merged.
    [Fact]
    public void ClashesNameModsThatReplaceTheSameFiles()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        ModBuilder.Install(game, fixture.Settings, CoolTime("Faster", "1"), false);
        Assert.Empty(ModConflicts.Scan(fixture.Settings).Clashes());
        ModBuilder.Install(game, fixture.Settings, CoolTime("Slower", "9"), false);
        var (mods, files) = Assert.Single(ModConflicts.Scan(fixture.Settings).Clashes());
        Assert.Contains("Faster", mods);
        Assert.Contains("Slower", mods);
        Assert.Equal(1, files);
    }

    // A mod item has a name until Patch gives it a number on the player's PC, built over every other installed mod.
    [Fact]
    public void PatchNumbersModItemsOnTopOfOtherMods()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        const string Maces = "Items/MaceWeaponItem";
        var sources = TableCatalog.Discover(game);
        var frost = new ModProject { Name = "Frost" };
        ItemTemplate.Add(game, fixture.Settings, frost, sources, new NewItem(Maces, "2", 0, "Frost Mace", "Cold to the touch.") { Hanger = "someone.frost:mace" });
        Assert.Contains(frost.AddedRows, r => r.Table == Maces && r.Key == "{@someone.frost:mace}");
        Assert.Contains(frost.AddedAssets, a => a.Package.EndsWith("AvatarParts_Mace_{@someone.frost:mace:00000}"));
        Assert.DoesNotContain(ModBuilder.Check(game, fixture.Settings, frost), p => p.Blocks);
        ModBuilder.Install(game, fixture.Settings, frost, false);
        var stats = new ModProject { Name = "Stats" };
        stats.Set(new ModEdit(Maces, "2", "WeaponAttack", "77", "25"));
        ModBuilder.Install(game, fixture.Settings, stats, false);

        var patched = HangerPatch.Build(fixture.Settings);
        var number = patched.Numbers["someone.frost:mace"];
        Assert.InRange(number, 1000, 9999);
        RegistryPatch.Build(fixture.Settings);
        var bytes = patched.Files.Order().Select(File.ReadAllBytes).ToList();

        using (var modded = Game.Open(fixture.Settings, true))
        {
            var row = number.ToString();
            Assert.Equal("Frost Mace", modded.Text(Value(modded, Maces, row, "ItemKey")!));
            Assert.Equal("77", Value(modded, Maces, "2", "WeaponAttack"));
            Assert.Contains(TableCatalog.Discover(modded).Single(s => s.Id == "Items/MaceWeaponEnhancement").Load(modded).Rows, r => r.Key == row);
            Assert.True(modded.Provider.Files.ContainsKey(AssetCopier.File($"/Game/ROD/DataAssets/AvatarParts/Equipment/Mace/AvatarParts_Mace_{number:00000}")));
        }
        // Same mods, same numbers, same bytes, which is what co-op compares.
        var again = HangerPatch.Build(fixture.Settings);
        Assert.Equal(number, again.Numbers["someone.frost:mace"]);
        Assert.All(bytes.Zip(again.Files.Order().Select(File.ReadAllBytes)), pair => Assert.True(pair.First.AsSpan().SequenceEqual(pair.Second)));
    }

    // A curve table is a value by level, so a sword skill's damage scales by editing its keys like any other field.
    [Fact]
    public void ASwordSkillScalesByItsCurveTable()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        const string Linear = "Skills/CT_SkillLevel_Linear";
        var sources = TableCatalog.Discover(game);
        Assert.Contains(sources, s => s.Id == "Enemies/CT_E001001");
        Assert.Single(sources, s => s.Id == "Enemies/CT_E012001");
        var linear = sources.Single(s => s.Id == Linear).Load(game);
        Assert.Equal(["BaseATK_1", "ATKModifier_1", "CoolTime", "SP"], linear.Rows.Select(r => r.Key));
        Assert.Equal("200", Value(game, Linear, "BaseATK_1", "Keys[1].Value"));

        var project = new ModProject { Name = "Curves" };
        project.Set(new ModEdit(Linear, "BaseATK_1", "Keys[1].Value", "260", "200"));
        project.Set(new ModEdit(Linear, "CoolTime", "Keys[3].Value", "9.5", "16"));
        project.SetListEntry(new ListEntry(Linear, "SP", "Keys", 3, new() { ["Time"] = "11", ["Value"] = "30" }));
        project.SetRow(new RowAddition(Linear, "BaseATK_2", "BaseATK_1", new() { ["Keys[0].Value"] = "60" }));
        Assert.Contains(ModBuilder.Check(game, fixture.Settings, new ModProject { Name = "Bad", Edits = [new ModEdit(Linear, "SP", "Keys[9].Value", "1", null)] }),
            p => p.Blocks);
        Assert.DoesNotContain(ModBuilder.Check(game, fixture.Settings, project), p => p.Blocks);
        ModBuilder.Install(game, fixture.Settings, project, false);

        using var modded = Game.Open(fixture.Settings, true);
        Assert.Equal("260", Value(modded, Linear, "BaseATK_1", "Keys[1].Value"));
        Assert.Equal("9.5", Value(modded, Linear, "CoolTime", "Keys[3].Value"));
        Assert.Equal(("11", "30"), (Value(modded, Linear, "SP", "Keys[4].Time"), Value(modded, Linear, "SP", "Keys[4].Value")));
        Assert.Equal("31", Value(modded, Linear, "SP", "Keys[3].Value"));
        Assert.Equal(("60", "120"), (Value(modded, Linear, "BaseATK_2", "Keys[0].Value"), Value(modded, Linear, "BaseATK_1", "Keys[0].Value")));
        Assert.Equal(Value(game, Linear, "ATKModifier_1", "Keys[1].Value"), Value(modded, Linear, "ATKModifier_1", "Keys[1].Value"));
    }

    // Shops keep their goods in a map of shop number to items, so a path takes the shop's number as a key.
    [Fact]
    public void AShopSellsANewItem()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        const string Shops = "Items/DT_ShopItemList";
        var project = new ModProject { Name = "Shop" };
        project.SetListEntry(new ListEntry(Shops, "Shop", "ShopList[1].Items", 0, new() { ["Category"] = "ItemCategory_Cost", ["ItemId"] = "48" }));
        Assert.DoesNotContain(ModBuilder.Check(game, fixture.Settings, project), p => p.Blocks);
        ModBuilder.Install(game, fixture.Settings, project, false);

        using var modded = Game.Open(fixture.Settings, true);
        var shops = TableCatalog.Discover(modded).Single(s => s.Id == Shops).Load(modded);
        var goods = (JArray)shops.Field(0, "ShopList[1].Items")!;
        Assert.Equal(48, (int)goods.Last()["ItemId"]!);
        Assert.Equal(((JArray)TableCatalog.Discover(game).Single(s => s.Id == Shops).Load(game).Field(0, "ShopList[1].Items")!).Count + 1, goods.Count);
    }

    // A named item sold in a shop gets its number at Patch like everywhere else, so the shop sells the right thing.
    [Fact]
    public void AShopSellsANamedItemUnderTheNumberPatchGivesIt()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        var project = new ModProject { Name = "Seller" };
        ItemTemplate.Add(game, fixture.Settings, project, TableCatalog.Discover(game),
            new NewItem("Items/UseItem", "1", 0, "Frost Tea", "Warms you up, oddly.") { Hanger = "someone.seller:frost_tea" });
        var first = Shops.Read(game, project).First();
        Assert.NotEmpty(first.Goods);
        Assert.Throws<EditException>(() => Shops.Sell(game, fixture.Settings, project, 999, "ItemCategory_Cost 1"));
        Shops.Sell(game, fixture.Settings, project, first.Number, "ItemCategory_Cost 48");
        Shops.Sell(game, fixture.Settings, project, first.Number, "ItemCategory_Cost {@someone.seller:frost_tea}");
        Assert.Equal(["ItemCategory_Cost 48", "ItemCategory_Cost {@someone.seller:frost_tea}"], Shops.Read(game, project).First().Mine);
        Assert.True(Shops.Unsell(project, first.Number, "ItemCategory_Cost 48"));
        Assert.False(Shops.Unsell(project, first.Number, first.Goods[0]));

        ModBuilder.Install(game, fixture.Settings, project, false);
        var number = HangerPatch.Build(fixture.Settings).Numbers["someone.seller:frost_tea"];
        RegistryPatch.Build(fixture.Settings);
        using var modded = Game.Open(fixture.Settings, true);
        Assert.Equal($"ItemCategory_Cost {number}", Shops.Read(modded, new ModProject()).First(s => s.Number == first.Number).Goods.Last());
    }

    // Errand keeps saves in step with named items from Patch's table of them, and placeholders need their words in the
    // game's text. Both come and go with the named items, never with a save's history, so every PC gets the same files.
    [Fact]
    public void PatchListsNamedItemsForErrand()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        var sources = TableCatalog.Discover(game);
        var project = new ModProject { Name = "Kit" };
        ItemTemplate.Add(game, fixture.Settings, project, sources, new NewItem("Items/MaceWeaponItem", "2", 0, "Kit Mace", "Heavy.") { Hanger = "someone.kit:mace" });
        ItemTemplate.Add(game, fixture.Settings, project, sources, new NewItem("Items/UpperItem", "1001", 0, "Kit Coat", "Warm.") { Hanger = "someone.kit:coat" });

        var binaries = Path.GetFullPath(Path.Combine(fixture.Settings.PaksFolder!, "..", "..", "Binaries"));
        Directory.CreateDirectory(Path.GetDirectoryName(HangerPatch.NamedFile(fixture.Settings))!);
        try
        {
            ModBuilder.Install(game, fixture.Settings, project, false);
            var numbers = HangerPatch.Build(fixture.Settings).Numbers;
            var categories = game.Provider.MappingsForGame!.Enums["EItemCategory"];
            long Category(string name) => categories.Single(c => c.Value == name).Key;
            var lua = File.ReadAllText(HangerPatch.NamedFile(fixture.Settings));
            Assert.Contains($"{{ name = \"someone.kit:mace\", category = {Category("ItemCategory_Mace")}, number = {numbers["someone.kit:mace"]}, " +
                            "map = \"MaceWeaponItemDataAsMap\", upgrade = \"MaceWeaponEnhancementDataAsMap\", template = 1, first = 1000, last = 9999, step = 1 }", lua);
            // An outfit is three pieces on one set, and none of them has upgrades.
            var coat = numbers["someone.kit:coat"] * 1000 + 1;
            foreach (var piece in new[] { "ItemCategory_Upper", "ItemCategory_Lower", "ItemCategory_Gloves" })
                Assert.Contains($"category = {Category(piece)}, number = {coat}, ", lua);
            Assert.Equal(3, Regex.Matches(lua, $@"number = {coat}, map = ""\w+"", upgrade = nil").Count);
            using (var modded = Game.Open(fixture.Settings, true))
                Assert.Equal("Unknown mod item", modded.Text(HangerPatch.UnknownName));

            // With no named items left, the table goes too.
            fixture.ClearMods();
            HangerPatch.Build(fixture.Settings);
            Assert.False(File.Exists(HangerPatch.NamedFile(fixture.Settings)));
        }
        finally
        {
            Directory.Delete(binaries, true);
        }
    }

    // Goods sold only on some days wait for Patch, which lists them for Errand instead of building them into the shop.
    [Fact]
    public void AShopSellsSomeGoodsOnlyOnTheirDays()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        var project = new ModProject { Name = "Festival" };
        var first = Shops.Read(game, project).First();
        Assert.Throws<EditException>(() => Shops.Sell(game, fixture.Settings, project, first.Number, "ItemCategory_Cost 48", "someday"));
        Shops.Sell(game, fixture.Settings, project, first.Number, "ItemCategory_Cost 48", "12-30+4");
        Shops.Sell(game, fixture.Settings, project, first.Number, "ItemCategory_Cost 49");
        Assert.Equal("12-30+4", Assert.Single(Shops.Read(game, project).First().On).Value);
        Assert.True(project.NeedsPatch);

        var binaries = Path.GetFullPath(Path.Combine(fixture.Settings.PaksFolder!, "..", "..", "Binaries"));
        Directory.CreateDirectory(Path.GetDirectoryName(HangerPatch.DatedFile(fixture.Settings))!);
        try
        {
            ModBuilder.Install(game, fixture.Settings, project, false);
            Assert.False(HangerPatch.Build(fixture.Settings).NoErrand);
            var cost = game.Provider.MappingsForGame!.Enums["EItemCategory"].Single(c => c.Value == "ItemCategory_Cost").Key;
            var lua = File.ReadAllText(HangerPatch.DatedFile(fixture.Settings));
            Assert.Contains($"list = \"ShopList[{first.Number}].Items\", fields = {{ Category = {cost}, ItemId = 48 }}, on = {{ month = 12, day = 30, days = 4 }}", lua);
            Assert.DoesNotContain("ItemId = 49", lua);
            using (var modded = Game.Open(fixture.Settings, true))
                Assert.Equal(["ItemCategory_Cost 49"], Shops.Read(modded, new ModProject()).First(s => s.Number == first.Number).Goods.Skip(first.Goods.Count));

            // Sold every day again, it leaves Errand's list, and with nothing dated left so does the list.
            Shops.Sell(game, fixture.Settings, project, first.Number, "ItemCategory_Cost 48");
            Assert.Empty(Shops.Read(game, project).First().On);
            ModBuilder.Install(game, fixture.Settings, project, true);
            HangerPatch.Build(fixture.Settings);
            Assert.False(File.Exists(HangerPatch.DatedFile(fixture.Settings)));
        }
        finally
        {
            Directory.Delete(binaries, true);
        }
    }

    // A build that goes on top of the installed mods starts from their copies, so a table two mods change keeps both.
    [Fact]
    public void ABuildOverInstalledModsKeepsTheirChanges()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        const string Maces = "Items/MaceWeaponItem";
        var under = new ModProject { Name = "Under" };
        under.Set(new ModEdit(Maces, "2", "WeaponAttack", "77", "25"));
        ModBuilder.Install(game, fixture.Settings, under, false);

        var top = new ModProject { Name = "Top", Priority = 2000 };
        top.Set(new ModEdit(Maces, "3", "WeaponAttack", "88", "45"));
        ModBuilder.Install(fixture.Settings, top, false, stage => ModBuilder.Build(game, fixture.Settings, top, stage, ModConflicts.Scan(fixture.Settings)));

        using var modded = Game.Open(fixture.Settings, true);
        Assert.Equal("77", Value(modded, Maces, "2", "WeaponAttack"));
        Assert.Equal("88", Value(modded, Maces, "3", "WeaponAttack"));
    }

    // Co-op mods turn a guest away unless every pak matches the host's byte for byte, so the same mod has to build the
    // same on every PC. A new NPC brings enough files (data, parts, place, conversation, talk data) for a shuffled
    // packing order to show; one item alone packs too few to catch it.
    [Fact]
    public void TheSameModBuildsToTheSameBytes()
    {
        var game = fixture.Require();
        var project = CoolTime("Twice", "1");
        var sources = TableCatalog.Discover(game);
        ItemTemplate.Add(game, fixture.Settings, project, sources,
            new NewItem(UseItems, "1", ItemTemplate.NextId(game, sources.Single(s => s.Id == UseItems), project), "Twin", "Built twice."));
        NpcTemplate.Add(game, fixture.Settings, project, sources, new NewNpc("2004", NpcTemplate.NextId(game, project), "-71766 150562 24100", 50, Name: "Twin"));
        var builds = Enumerable.Range(0, 2).Select(_ =>
        {
            var folder = EditableAsset.WorkFolder();
            return ModBuilder.Build(game, fixture.Settings, project, folder).Order().Select(File.ReadAllBytes).ToList();
        }).ToList();
        Assert.Equal(3, builds[0].Count);
        Assert.All(builds[0].Zip(builds[1]), pair => Assert.True(pair.First.AsSpan().SequenceEqual(pair.Second)));
    }

    [Fact]
    public void ReinstallingAtANewPriorityRemovesTheOldBuild()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        var project = CoolTime("Moved", "2");
        ModBuilder.Install(game, fixture.Settings, project, false);
        project.Priority = 2000;
        Assert.Equal(3, ModBuilder.Installed(fixture.Settings, project).Count);
        Assert.Throws<IOException>(() => ModBuilder.Install(game, fixture.Settings, project, false));
        ModBuilder.Install(game, fixture.Settings, project, true);
        Assert.Equal(["Moved_2000_P.pak", "Moved_2000_P.ucas", "Moved_2000_P.utoc"],
            Directory.GetFiles(fixture.Mods).Select(Path.GetFileName).Order());
    }

    [Fact]
    public void ATextOnlyModIsJustAPak()
    {
        var game = fixture.Require();
        var project = new ModProject { Name = "Words" };
        TextEditing.Set(project, GameText.Load(game, "ja-JP"), "ja-JP", Game.TextNamespace, "ItemName_Heal_1", "テスト");
        var folder = Path.Combine(Path.GetTempPath(), "CardinalTests", Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(folder);
            foreach (var ext in new[] { ".utoc", ".ucas" })
                File.WriteAllText(Path.Combine(folder, "Words_1000_P" + ext), "an earlier build");
            Assert.Equal(["Words_1000_P.pak"], ModBuilder.Build(game, fixture.Settings, project, folder).Select(Path.GetFileName));
            Assert.Equal(["Words_1000_P.pak"], Directory.GetFiles(folder).Select(Path.GetFileName));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void CheckSeparatesWarningsFromBlockingProblems()
    {
        var game = fixture.Require();
        var project = new ModProject { Name = "Drift" };
        project.Set(new ModEdit(ActiveSkills, "0", "CoolTime", "2", "4"));
        project.Set(new ModEdit(HealItems, "999999", "MaxStack", "5"));
        project.Set(new ModEdit(HealItems, "1", "MaxStack", "many"));
        project.Set(new ModEdit("Nowhere/Nothing", "1", "Field", "5"));
        project.SetText(new TextEdit("xx-XX", Game.TextNamespace, "ItemName_Heal_1", "?"));

        var problems = ModBuilder.Check(game, fixture.Settings, project);
        Assert.Equal(4, problems.Count(p => p.Blocks));
        Assert.Equal($"{ActiveSkills} / 0 / CoolTime", Assert.Single(problems, p => !p.Blocks).Change);
        Assert.Throws<EditException>(() => ModBuilder.Build(game, fixture.Settings, project, Path.GetTempPath()));
    }

    [Fact]
    public void AWholeListCanBeEmptiedOrCutDown()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        const string tutorials = "Other/DT_TutorialUISystemList";
        JArray Pages(Game from)
        {
            var loaded = TableCatalog.Discover(from).Single(s => s.Id == tutorials).Load(from);
            return Assert.IsType<JArray>(loaded.Field(loaded.Rows.ToList().FindIndex(r => r.Key == "7"), "TutorialWindow"));
        }
        Assert.NotEmpty(Pages(game));

        var rejected = new ModProject { Name = "Pages" };
        rejected.Set(new ModEdit(tutorials, "7", "TutorialWindow", "[{}]"));
        Assert.True(Assert.Single(ModBuilder.Check(game, fixture.Settings, rejected)).Blocks);
        rejected.Set(new ModEdit(tutorials, "7", "TutorialWindow", $"[..{Pages(game).Count + 1}]"));
        Assert.Contains("can't keep", Assert.Single(ModBuilder.Check(game, fixture.Settings, rejected)).Problem);
        rejected.Set(new ModEdit(tutorials, "7", "TutorialWindow", "[..1]"));
        Assert.Empty(ModBuilder.Check(game, fixture.Settings, rejected));

        var project = new ModProject { Name = "Quiet" };
        project.Set(new ModEdit(tutorials, "7", "TutorialWindow", "[]"));
        Assert.Empty(ModBuilder.Check(game, fixture.Settings, project));
        ModBuilder.Install(game, fixture.Settings, project, false);
        using var modded = Game.Open(fixture.Settings, true);
        Assert.Empty(Pages(modded));
    }

    [Fact]
    public void FieldsInsideListEntriesCanBeEdited()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        const string chests = "Other/DT_ItemLotTable", rewards = "Other/DT_RewardLotTable";
        const string item = "ItemLotParams[0].Item.ItemId", weight = "RewardParams[0].RewardLotParams[1].Weight";
        var project = new ModProject { Name = "Lists" };
        project.Set(new ModEdit(chests, "TB_Forest1_1_04_2", item, "52"));
        // Byte-backed enums are written by index, so this one only round-trips when its name matches the mappings'.
        project.Set(new ModEdit(chests, "TB_Forest1_1_04_2", "ItemLotParams[0].Item.Category", "ItemCategory_Mace"));
        project.Set(new ModEdit(rewards, "E012001_01", weight, "7"));
        Assert.Empty(ModBuilder.Check(game, fixture.Settings, project));
        var past = new ModProject { Name = "Past" };
        past.Set(new ModEdit(chests, "TB_Forest1_1_04_2", "ItemLotParams[9].Item.ItemId", "52"));
        Assert.True(Assert.Single(ModBuilder.Check(game, fixture.Settings, past)).Blocks);

        ModBuilder.Install(game, fixture.Settings, project, false);
        using var modded = Game.Open(fixture.Settings, true);
        Assert.Equal("52", GameTests.Value(modded, chests, "TB_Forest1_1_04_2", item));
        Assert.Equal("EItemCategory::ItemCategory_Mace", GameTests.Value(modded, chests, "TB_Forest1_1_04_2", "ItemLotParams[0].Item.Category"));
        Assert.Equal("7", GameTests.Value(modded, rewards, "E012001_01", weight));
        Assert.Equal(GameTests.Value(game, rewards, "E012001_01", "RewardParams[0].RewardLotParams[0].Weight"),
            GameTests.Value(modded, rewards, "E012001_01", "RewardParams[0].RewardLotParams[0].Weight"));
    }

    [Fact]
    public void EnumsInsideListsReadBackLikeTheGamesOwn()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        const string table = "Items/OneHandedSwordWeaponEnhancement", row = "7", ranks = "AbilityCorrectionRankDEX";
        var before = TableCatalog.Discover(game).Single(s => s.Id == table).Load(game);
        var fields = before.Rows.Single(r => r.Key == row).Fields;
        var values = ((JArray)fields[ranks]!).Select(v => v.ToString()).ToList();
        var other = values.FindIndex(v => v != values[0]);
        Assert.True(other > 0, "the row needs two different ranks");
        var project = new ModProject { Name = "Ranks" };
        project.Set(new ModEdit(table, row, $"{ranks}[0]", values[other]));
        Assert.Empty(ModBuilder.Check(game, fixture.Settings, project));

        ModBuilder.Install(game, fixture.Settings, project, false);
        using var modded = Game.Open(fixture.Settings, true);
        var after = TableCatalog.Discover(modded).Single(s => s.Id == table).Load(modded).Rows.Single(r => r.Key == row).Fields;
        var expected = (JObject)fields.DeepClone();
        ((JArray)expected[ranks]!)[0] = values[other];
        Assert.Equal(expected.ToString(), after.ToString());
    }

    [Fact]
    public void EntriesGoOnTheEndOfARowsList()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        const string chests = "Other/DT_ItemLotTable", rewards = "Other/DT_RewardLotTable", drops = "RewardParams[0].RewardLotParams";
        var project = new ModProject { Name = "Drops" };
        project.SetListEntry(new ListEntry(chests, "TB_Forest1_1_04_2", "ItemLotParams", 0,
            new() { ["Item.Category"] = "ItemCategory_Mace", ["Item.ItemId"] = "44" }));
        project.SetListEntry(new ListEntry(rewards, "E012001_01", drops, 0, new() { ["Weight"] = "5" }));
        project.SetListEntry(new ListEntry(rewards, "E012001_01", drops, 0, new() { ["Weight"] = "5" }));
        // A copied row's list entries are its own: changing them must leave the row it copies alone.
        project.SetRow(new RowAddition(chests, "CardinalTestLot", "E012001_2", new() { ["ItemLotParams[0].Item.ItemId"] = "44" }));
        Assert.Equal(2, project.AddedListEntries.Count);
        Assert.Empty(ModBuilder.Check(game, fixture.Settings, project));

        var refused = new ModProject { Name = "Refused" };
        refused.SetListEntry(new ListEntry(chests, "TB_Forest1_1_04_2", "ItemLotParams", 9, []));
        refused.SetListEntry(new ListEntry(chests, "TB_Forest1_1_04_2", "ItemLotParams", 0, new() { ["Item.Nope"] = "1" }));
        Assert.Equal(2, ModBuilder.Check(game, fixture.Settings, refused).Count(p => p.Blocks));
        var emptied = new ModProject { Name = "Emptied" };
        emptied.Set(new ModEdit(chests, "TB_Forest1_1_04_2", "ItemLotParams", "[]"));
        emptied.SetListEntry(new ListEntry(chests, "TB_Forest1_1_04_2", "ItemLotParams", 0, []));
        Assert.True(Assert.Single(ModBuilder.Check(game, fixture.Settings, emptied)).Blocks);
        var cut = new ModProject { Name = "Cut" };
        cut.Set(new ModEdit(chests, "TB_Forest1_1_04_2", "ItemLotParams", "[..1]"));
        cut.SetListEntry(new ListEntry(chests, "TB_Forest1_1_04_2", "ItemLotParams", 1, []));
        Assert.Contains("first 1 entries", Assert.Single(ModBuilder.Check(game, fixture.Settings, cut)).Problem);

        ModBuilder.Install(game, fixture.Settings, project, false);
        using var modded = Game.Open(fixture.Settings, true);
        int Count(Game from, string table, string row, string list)
        {
            var loaded = TableCatalog.Discover(from).Single(s => s.Id == table).Load(from);
            return ((JArray)loaded.Field(loaded.Rows.ToList().FindIndex(r => r.Key == row), list)!).Count;
        }
        var chestCount = Count(game, chests, "TB_Forest1_1_04_2", "ItemLotParams");
        Assert.Equal(chestCount + 1, Count(modded, chests, "TB_Forest1_1_04_2", "ItemLotParams"));
        Assert.Equal("44", GameTests.Value(modded, chests, "TB_Forest1_1_04_2", $"ItemLotParams[{chestCount}].Item.ItemId"));
        Assert.Equal("EItemCategory::ItemCategory_Mace", GameTests.Value(modded, chests, "TB_Forest1_1_04_2", $"ItemLotParams[{chestCount}].Item.Category"));
        Assert.Equal("44", GameTests.Value(modded, chests, "CardinalTestLot", "ItemLotParams[0].Item.ItemId"));
        foreach (var (table, row, field) in new[] { (chests, "E012001_2", "ItemLotParams[0].Item.ItemId"),
                     (chests, "TB_Forest1_1_04_2", "ItemLotParams[0].Item.ItemId"), (chests, "TB_Forest1_1_04_2", "ItemLotParams[0].Item.Category"),
                     (rewards, "E012001_01", $"{drops}[0].Weight") })
            Assert.Equal(GameTests.Value(game, table, row, field), GameTests.Value(modded, table, row, field));
        var dropCount = Count(game, rewards, "E012001_01", drops);
        Assert.Equal(dropCount + 1, Count(modded, rewards, "E012001_01", drops));
        Assert.Equal("5", GameTests.Value(modded, rewards, "E012001_01", $"{drops}[{dropCount}].Weight"));
        Assert.Equal(GameTests.Value(game, rewards, "E012001_01", $"{drops}[0].LotItemKey"),
            GameTests.Value(modded, rewards, "E012001_01", $"{drops}[{dropCount}].LotItemKey"));
    }

    [Fact]
    public void AnAssetPathCanBeSet()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        const string pupils = "Avatar/PupilParts";
        const string second = "/Game/ROD/Widget/AvatarCustomize/Texture/Thumbnail/Pupil/T_Avatar_Thumbnail_Pupil2.T_Avatar_Thumbnail_Pupil2";
        string Thumbnail(Game from)
        {
            var table = TableCatalog.Discover(from).Single(s => s.Id == pupils).Load(from);
            return Table.Cell(table.Field(table.Rows.ToList().FindIndex(r => r.Key == "1"), "ThumbnailTexture")!);
        }
        Assert.NotEqual(second, Thumbnail(game));

        var rejected = new ModProject { Name = "Wrong" };
        rejected.Set(new ModEdit(pupils, "1", "ThumbnailTexture", "T_Avatar_Thumbnail_Pupil2"));
        Assert.True(Assert.Single(ModBuilder.Check(game, fixture.Settings, rejected)).Blocks);

        var project = new ModProject { Name = "Thumbnail" };
        project.Set(new ModEdit(pupils, "1", "ThumbnailTexture", second));
        Assert.Empty(ModBuilder.Check(game, fixture.Settings, project));
        ModBuilder.Install(game, fixture.Settings, project, false);
        using var modded = Game.Open(fixture.Settings, true);
        Assert.Equal(second, Thumbnail(modded));
    }

    [Fact]
    public void ItemsCanBeAddedToAList()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        const string list = "/Game/ROD/DataAssets/AvatarParts/Heads/AvatarMesh_Pupil";
        const string mesh = "/Game/ROD/CHR/Humans/Heads/PUP/SK_CHR_PUP030";
        JArray Meshes(Game from) => (JArray)JObject.FromObject(from.Provider.LoadPackage(AssetCopier.File(list)).GetExports().First()
            .Properties.ToDictionary(p => p.Name.Text, p => p.Tag?.GenericValue))["AvatarMeshes"]!;
        var count = Meshes(game).Count;

        var wrong = new ModProject { Name = "Wrong" };
        wrong.SetListItem(new ListItem(list, "Meshes", mesh));
        wrong.SetListItem(new ListItem(list, "AvatarMeshes", "/Game/ROD/CHR/Humans/Heads/PUP/SK_CHR_PUP001"));
        wrong.SetListItem(new ListItem(list, "AvatarMeshes", "SK_CHR_PUP030"));
        wrong.SetListItem(new ListItem(list + "x", "AvatarMeshes", mesh));
        Assert.Equal(4, ModBuilder.Check(game, fixture.Settings, wrong).Count(p => p.Blocks));

        var project = new ModProject { Name = "Pupil" };
        project.SetListItem(new ListItem(list, "AvatarMeshes", mesh));
        Assert.Empty(ModBuilder.Check(game, fixture.Settings, project));
        ModBuilder.Install(game, fixture.Settings, project, false);
        using var modded = Game.Open(fixture.Settings, true);
        var meshes = Meshes(modded);
        Assert.Equal(count + 1, meshes.Count);
        Assert.Equal(mesh + ".SK_CHR_PUP030", (string?)meshes[^1]!["AssetPathName"]);
    }

    [Fact]
    public void AFlowStepCanBecomeAnotherKind()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        // Guard's tutorial window in the beta, turned into the quiet tutorial step the game uses elsewhere.
        const string graph = "/Game/ROD/Flow/FlowGraphs/Event/PEV/pev_01_01_17/Flow_pev_01_01_17";
        const string step = "2DB3554C-4DB8679E-01354D89-95299F90";
        NodeChange Change(string kind, Dictionary<string, string> fields) =>
            new(graph, step, kind, fields, new() { ["Completed"] = "Out" });

        var wrong = new ModProject { Name = "Wrong" };
        wrong.SetNode(Change("FlowNode_Nothing", []));
        wrong.SetNode(Change("FlowNode_TutorialGuide", []) with { Node = "00000000-00000000-00000000-00000000" });
        wrong.SetNode(Change("FlowNode_TutorialGuide", new() { ["bLoud"] = "true" }) with { Asset = graph.Replace("17", "16") + "x" });
        Assert.Equal(3, ModBuilder.Check(game, fixture.Settings, wrong).Count(p => p.Blocks));

        var project = new ModProject { Name = "Quiet" };
        project.SetNode(Change("FlowNode_TutorialGuide", new() { ["bShow"] = "true", ["bShowInfoMessage"] = "true" }));
        Assert.Empty(ModBuilder.Check(game, fixture.Settings, project));
        ModBuilder.Install(game, fixture.Settings, project, false);

        using var modded = Game.Open(fixture.Settings, true);
        var node = modded.Provider.LoadPackage(Cardinal.Mods.AssetCopier.File(graph)).GetExports()
            .Single(e => JObject.FromObject(e.Properties.ToDictionary(p => p.Name.Text, p => p.Tag?.GenericValue))["NodeGuid"]?.ToString() == step);
        Assert.Equal("FlowNode_TutorialGuide", node.ExportType);
        var fields = JObject.FromObject(node.Properties.ToDictionary(p => p.Name.Text, p => p.Tag?.GenericValue));
        Assert.Equal("ETutorialCategory::Operation", (string?)fields["TutorialCategory"]);
        Assert.Equal(13, (int?)fields["TutorialID"]);
        Assert.True((bool?)fields["bShow"]);
        Assert.True((bool?)fields["bShowInfoMessage"]);
        var next = Assert.Single(fields["Connections"]!);
        Assert.Equal("Out", (string?)next["Key"]);
        Assert.Equal("FA92D775-47096F42-36F68683-723CA16C", (string?)next["Value"]!["NodeGuid"]);
    }

    [Fact]
    public void FlowStepsCanBeAddedAndLinked()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        // A story check slipped in after Guard's tutorial step: before step 23000 it carries on as before, otherwise it
        // goes to a second new step that ends the script.
        const string graph = "/Game/ROD/Flow/FlowGraphs/Event/PEV/pev_01_01_17/Flow_pev_01_01_17";
        const string tutorial = "2DB3554C-4DB8679E-01354D89-95299F90", next = "FA92D775-47096F42-36F68683-723CA16C";
        const string check = "C0DE0001-00000000-00000000-00000001", finish = "C0DE0001-00000000-00000000-00000002";
        var added = new AddedNode(graph, check, "FlowNode_CheckMainStory", new() { ["CheckProgress"] = "23000" },
            new() { ["[<] Less than"] = next, ["[=] Equal"] = finish, ["[>] Greater than"] = finish + ":In" });
        var end = new AddedNode(graph, finish, "FlowNode_Finish", [], []);
        var rewire = new NodeChange(graph, tutorial, null, [], [], new() { ["Completed"] = check });

        var wrong = new ModProject { Name = "Wrong" };
        wrong.SetAddedNode(added with { Node = tutorial });
        wrong.SetAddedNode(end with { Node = "C0DE0001-00000000-00000000-00000003", Kind = "FlowNode_Nothing" });
        wrong.SetAddedNode(end with { Node = "C0DE0001-00000000-00000000-00000004", Links = new() { ["Out"] = "00000000-00000000-00000000-00000009" } });
        Assert.Equal(3, ModBuilder.Check(game, fixture.Settings, wrong).Count(p => p.Blocks));

        var project = new ModProject { Name = "Checked" };
        project.SetNode(rewire);
        project.SetAddedNode(added);
        project.SetAddedNode(end);
        Assert.Empty(ModBuilder.Check(game, fixture.Settings, project));
        ModBuilder.Install(game, fixture.Settings, project, false);

        using var modded = Game.Open(fixture.Settings, true);
        var script = Script.Load(modded, Script.List(modded).Single(s => s.Package.Equals(graph, StringComparison.OrdinalIgnoreCase)));
        ScriptStep Step(string id) => script.Steps.Single(s => s.Id == id);
        Assert.Equal(check, Assert.Single(Step(tutorial).Links).To);
        var checkStep = Step(check);
        Assert.Equal("FlowNode_CheckMainStory", checkStep.Kind);
        Assert.Equal(23000, (int?)checkStep.Fields["CheckProgress"]);
        Assert.True(checkStep.Reachable);
        Assert.Equal([("[<] Less than", next), ("[=] Equal", finish), ("[>] Greater than", finish)],
            checkStep.Links.Select(l => (l.Output, l.To)).OrderBy(l => l.Output, StringComparer.Ordinal));
        Assert.All(checkStep.Links, l => Assert.Equal("In", l.Input));
        Assert.Equal("FlowNode_Finish", Step(finish).Kind);
        Assert.True(Step(finish).Reachable);
    }

    [Fact]
    public void ConversationStepsCanBeChanged()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        // Iori's line in the beta, a Talk step made in Blueprint, given another line.
        const string graph = "/Game/ROD/Flow/FlowGraphs/Event/PEV/pev_01_01_17/Flow_pev_01_01_17";
        const string talk = "A7552243-4FA62A8B-5E0018B7-EC268813";
        var project = new ModProject { Name = "Talk" };
        project.SetNode(new NodeChange(graph, talk, null, new() { ["TextID"] = "Main_pev_01_01_17_00200" }, []));
        Assert.Empty(ModBuilder.Check(game, fixture.Settings, project));
        ModBuilder.Install(game, fixture.Settings, project, false);

        using var modded = Game.Open(fixture.Settings, true);
        var script = Script.Load(modded, Script.List(modded).Single(s => s.Package.Equals(graph, StringComparison.OrdinalIgnoreCase)));
        var step = script.Steps.Single(s => s.Id == talk);
        Assert.Equal("Main_pev_01_01_17_00200", (string?)step.Fields["TextID"]);
        Assert.Equal("EFlowTarget::Partner", (string?)step.Fields["Target"]!["Target"]);
        Assert.EndsWith("DA_Main_pev_01_01_17.0", (string?)step.Fields["EventTalkData"]!["ObjectPath"]);
        Assert.Equal("E9FC9F38-4355D340-8DF9C38A-8CFCCB83", Assert.Single(step.Links).To);
    }

    [Fact]
    public void ConversationStepsCanBeAdded()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        // A second line for Iori right after her first, as a Talk step of its own: a copy of her first, so it keeps who
        // speaks and the talk data.
        const string graph = "/Game/ROD/Flow/FlowGraphs/Event/PEV/pev_01_01_17/Flow_pev_01_01_17";
        const string talk = "A7552243-4FA62A8B-5E0018B7-EC268813", next = "E9FC9F38-4355D340-8DF9C38A-8CFCCB83";
        const string tutorial = "2DB3554C-4DB8679E-01354D89-95299F90", line = "C0DE0002-00000000-00000000-00000001";
        var copy = new AddedNode(graph, line, "FlowNode_Talk_C", new() { ["TextID"] = "Main_pev_01_01_17_00200" },
            new() { ["Completed"] = next }) { From = talk };

        var wrong = new ModProject { Name = "Wrong" };
        wrong.SetAddedNode(copy with { Node = "C0DE0002-00000000-00000000-00000002", From = tutorial });
        wrong.SetAddedNode(copy with { Node = "C0DE0002-00000000-00000000-00000003", From = "C0DE0002-00000000-00000000-00000009" });
        Assert.Equal(2, ModBuilder.Check(game, fixture.Settings, wrong).Count(p => p.Blocks));

        var project = new ModProject { Name = "TalkAdded" };
        project.SetNode(new NodeChange(graph, talk, null, [], [], new() { ["Completed"] = line }));
        project.SetAddedNode(copy);
        Assert.Empty(ModBuilder.Check(game, fixture.Settings, project));
        ModBuilder.Install(game, fixture.Settings, project, false);

        using var modded = Game.Open(fixture.Settings, true);
        var script = Script.Load(modded, Script.List(modded).Single(s => s.Package.Equals(graph, StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(line, Assert.Single(script.Steps.Single(s => s.Id == talk).Links).To);
        var added = script.Steps.Single(s => s.Id == line);
        Assert.Equal("FlowNode_Talk_C", added.Kind);
        Assert.Equal("Main_pev_01_01_17_00200", (string?)added.Fields["TextID"]);
        Assert.Equal("EFlowTarget::Partner", (string?)added.Fields["Target"]!["Target"]);
        Assert.EndsWith("DA_Main_pev_01_01_17.0", (string?)added.Fields["EventTalkData"]!["ObjectPath"]);
        Assert.Equal(next, Assert.Single(added.Links).To);
    }

    [Fact]
    public void TalkDataTakesNewLines()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        // A Talk step only plays a line its scene's talk data lists, so a new line gets an entry of its own: a copy of
        // Iori's first, without her recording.
        const string talk = "/Game/ROD/DataAssets/EventTalk/Pev/DA_Main_pev_01_01_17";
        var entry = new ListEntry(talk, "", "TalkInfoArray", 0, new()
        {
            ["TextID"] = "Main_pev_01_01_17_09900", ["bNoVioce"] = "true", ["Voice"] = "", ["LipSyncData_Ja"] = "", ["LipSyncData_En"] = "",
        });

        var wrong = new ModProject { Name = "Wrong" };
        wrong.SetListEntry(entry with { From = 1 });
        wrong.SetListEntry(entry with { List = "TalkInfo" });
        wrong.SetListEntry(entry with { Fields = new() { ["Voice"] = "/Game/WwiseAudio/Events/VO/Nope" } });
        wrong.SetListEntry(entry with { Table = talk + "x" });
        Assert.Equal(4, ModBuilder.Check(game, fixture.Settings, wrong).Count(p => p.Blocks));

        var project = new ModProject { Name = "TalkLine" };
        project.SetListEntry(entry);
        Assert.Empty(ModBuilder.Check(game, fixture.Settings, project));
        ModBuilder.Install(game, fixture.Settings, project, false);

        using var modded = Game.Open(fixture.Settings, true);
        var data = modded.Provider.LoadPackage(modded.Spelling(Cardinal.Mods.AssetCopier.File(talk))).GetExports().First();
        var lines = JArray.FromObject(data.Properties.Single(p => p.Name.Text == "TalkInfoArray").Tag!.GenericValue!);
        Assert.Equal(2, lines.Count);
        Assert.Equal("Main_pev_01_01_17_09900", (string?)lines[1]["TextID"]);
        Assert.True((bool?)lines[1]["bNoVioce"]);
        Assert.EndsWith("ST_MAIN_PEV_01_01_17.0", (string?)lines[1]["StringTable"]!["ObjectPath"]);
        Assert.Equal(JTokenType.Null, lines[1]["Voice"]!.Type);
    }

    [Fact]
    public void TownsTakeNewNpcs()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        // A twin of side story 2004's giver, two metres along, with a side story of its own whose first step talks.
        const string data = "/Game/ROD/DataAssets/Character/NPC/Data/002_Hornca/NPCData_", action = "/Game/ROD/DataAssets/Character/NPC/Action/002_Hornca/NPCAction_";
        const string scene = "/Game/ROD/Flow/FlowGraphs/Event/PEV/pev_01_01_17/Flow_pev_01_01_17";
        var place = new AssetCopy(action + "2004_1", action + "2900_1") { Fields = { ["RootData[0].Location"] = "-71450 150700 24100" } };
        var project = new ModProject { Name = "Npc" };
        project.SetRow(new RowAddition("Other/DT_NPC_002", "11", "5", new() { ["ID"] = "2900" }));
        project.SetRow(new RowAddition("Story/SubStories", "2900", "2004", new()
        {
            ["ProgressInfo[0].Progress"] = "1000", ["ProgressInfo[0].TalkFlowGraph"] = scene,
        }));
        project.SetAsset(new AssetCopy(data + "2004", data + "2900")
        {
            Fields = { ["NameKey"] = "NPC2900", ["SubStoryID"] = "2900", ["SequenceData[0].Actions"] = action + "2900_1" },
        });
        project.SetAsset(place);

        var wrong = new ModProject { Name = "Wrong" };
        wrong.SetAsset(place with { Fields = new() { ["RootData[0].Location"] = "-71450 150700" } });
        Assert.Single(ModBuilder.Check(game, fixture.Settings, wrong), p => p.Blocks);
        Assert.Empty(ModBuilder.Check(game, fixture.Settings, project));
        ModBuilder.Install(game, fixture.Settings, project, false);
        Assert.Empty(RegistryPatch.Build(fixture.Settings).Problems);

        using var modded = Game.Open(fixture.Settings, true);
        JObject Fields(string path) => JObject.FromObject(modded.Load<UObject>(modded.Spelling(AssetCopier.File(path))).Properties
            .ToDictionary(p => p.Name.Text, p => p.Tag?.GenericValue));
        Assert.Equal("NPC2900", (string?)Fields(data + "2900")["NameKey"]);
        Assert.Equal(-71450, (double?)Fields(action + "2900_1")["RootData"]![0]!["Location"]!["X"]);
        var tables = TableCatalog.Discover(modded);
        Assert.Contains(tables.Single(t => t.Id == "Other/DT_NPC_002").Load(modded).Rows, r => r.Fields["ID"]?.ToString() == "2900");
        var story = tables.Single(t => t.Id == "Story/SubStories").Load(modded).Rows.Single(r => r.Key == "2900");
        Assert.Equal(1000, (int?)story.Fields["ProgressInfo"]![0]!["Progress"]);
        Assert.StartsWith(scene, (string?)story.Fields["ProgressInfo"]![0]!["TalkFlowGraph"]!["AssetPathName"]);
    }

    [Fact]
    public void StepRulesChangeEveryMatchingStep()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        // Every tutorial window that shows one tutorial becomes a quiet hint; ones listing several are left alone.
        var quiet = new Dictionary<string, string> { ["bShow"] = "true", ["bShowInfoMessage"] = "true" };
        var outputs = new Dictionary<string, string> { ["Completed"] = "Out" };
        var plain = new NodeRule("FlowNode_ShowTutorialWindow", null, new() { ["bUseArray"] = "" }, "FlowNode_TutorialGuide", quiet, outputs);
        var listed = new NodeRule("FlowNode_ShowTutorialWindow", null, new() { ["bUseArray"] = "true", ["Params[1]"] = "" },
            "FlowNode_TutorialGuide", new(quiet) { ["TutorialCategory"] = "{Params[0].Category}", ["TutorialID"] = "{Params[0].ID}" }, outputs);
        var project = new ModProject { Name = "Rules" };
        project.SetRule(plain);
        project.SetRule(listed);

        var (changes, problems, unmatched) = NodeRules.Expand(game, project);
        Assert.Empty(problems);
        Assert.Empty(unmatched);
        Assert.Equal(16, changes.Count(c => c.Rule == plain));
        Assert.Equal(14, changes.Count(c => c.Rule == listed));
        Assert.All(changes.Where(c => c.Rule == listed), c => Assert.StartsWith("ETutorialCategory::", c.Change.Fields["TutorialCategory"]));

        // A step the project changes by hand is left alone: hand edits win.
        const string guard = "2DB3554C-4DB8679E-01354D89-95299F90";
        var own = changes.Single(c => c.Change.Node == guard).Change;
        project.SetNode(own with { Fields = new(quiet) { ["bShow"] = "false" } });
        Assert.DoesNotContain(NodeRules.Expand(game, project).Changes, c => c.Change.Node == guard);

        var built = new ModProject { Name = "GuardRule" };
        built.SetRule(plain with { Folder = "Event/PEV/pev_01_01_17" });
        built.SetRule(plain with { Match = "FlowNode_Nothing" });
        Assert.False(Assert.Single(ModBuilder.Check(game, fixture.Settings, built)).Blocks);
        ModBuilder.Install(game, fixture.Settings, built, false);

        using var modded = Game.Open(fixture.Settings, true);
        var script = Script.Load(modded, Script.List(modded).Single(s => s.Name == "Flow_pev_01_01_17"));
        Assert.Equal("FlowNode_TutorialGuide", script.Steps.Single(s => s.Id == guard).Kind);
    }

    [Fact]
    public void ModsAtOnePriorityTieUntilMerged()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        var mods = new[] { CoolTime("A", "2"), CoolTime("B", "3") };
        foreach (var mod in mods)
            ModBuilder.Install(game, fixture.Settings, mod, false);

        var scan = ModConflicts.Scan(fixture.Settings);
        Assert.Equal(["~mods/A_1000_P", "~mods/B_1000_P"], scan.Mods.Select(m => m.Name));
        Assert.Null(Assert.Single(scan.Conflicts).Winner);

        var (merged, clashes) = ModMerge.Merge(mods);
        Assert.Single(clashes);
        ModBuilder.Install(game, fixture.Settings, merged, false);
        scan = ModConflicts.Scan(fixture.Settings);
        Assert.Equal("~mods/CardinalMerged_9999_P", Assert.Single(scan.Conflicts).Winner?.Name);
        using var modded = Game.Open(fixture.Settings, true);
        Assert.Equal("3", Value(modded, ActiveSkills, "0", "CoolTime"));
    }
}
