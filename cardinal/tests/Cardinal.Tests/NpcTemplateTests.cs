using Cardinal.Mods;
using Cardinal.Scripts;
using Cardinal.Tables;
using CUE4Parse.UE4.Assets.Exports;
using Newtonsoft.Json.Linq;

namespace Cardinal.Tests;

[Collection("Game")]
public sealed class NpcTemplateTests(GameFixture fixture) : IDisposable
{
    public void Dispose() => fixture.ClearMods();

    const string Scene = "Flow_pev_01_01_17";
    const string Giver = "Flow_gev_S50_01_01", GiverGraph = "/Game/ROD/Flow/FlowGraphs/SubStory/2004/Flow_gev_S50_01_01";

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
        Assert.StartsWith($"/Game/ROD/Flow/FlowGraphs/SubStory/{id}/Flow_npc_{id}", (string?)step["TalkFlowGraph"]!["AssetPathName"]);
    }

    [Fact]
    public void GiverLookalikeTalksForHimself()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        // The Horunka giver's first talk names him as NPC 2004 all over: speaker, cast member, his side story. His
        // lookalike's copy names the lookalike instead, and gets a line of its own said with the giver's thank-you.
        var project = new ModProject { Name = "Giver" };
        var id = NpcTemplate.NextId(game, project).ToString();
        var notes = NpcTemplate.Add(game, fixture.Settings, project, TableCatalog.Discover(game), new NewNpc("2004", int.Parse(id), "-71450 150900 24100", null, Giver));
        var copy = $"/Game/ROD/Flow/FlowGraphs/SubStory/{id}/Flow_npc_{id}";
        Assert.Contains("steps that named NPC 2004 now name it", notes[1]);
        Assert.Contains("stays at step 1000", notes[1]);
        var key = LineTemplate.Add(game, project, new NewLine($"Flow_npc_{id}", "14", "Oh, a visitor! I'm new around here.", "Sub_gev_S50_01_01_00400"));
        // The scene's steps say S50 but its table says s50, which is how the game reads every key; the new one too, or
        // its text comes back empty and the line ends as it starts. It also picks up the giver's label from his lines.
        Assert.Equal("Sub_gev_s50_01_01_90000", key);
        Assert.StartsWith("Merchant: ", project.FindAddedText("ST_SUB_GEV_S50_01_01", key)?.Text["en"]);
        Assert.All(project.NodeChanges, c => Assert.Equal(copy, c.Asset));
        Assert.All(project.AddedNodes, n => Assert.Equal(copy, n.Asset));
        Assert.Empty(ModBuilder.Check(game, fixture.Settings, project));
        ModBuilder.Install(game, fixture.Settings, project, false);

        using var modded = Game.Open(fixture.Settings, true);
        Script Load(string package) => Script.Load(modded, Script.List(modded).Single(s => s.Package.Equals(package, StringComparison.OrdinalIgnoreCase)));
        var original = Load(GiverGraph);
        var own = Load(copy);
        static string All(Script s) => string.Join("\n", s.Steps.Select(step => step.Fields.ToString(Newtonsoft.Json.Formatting.None)));
        Assert.Contains("\"ID\":\"2004\"", All(original));
        Assert.DoesNotContain("\"ID\":\"2004\"", All(own));
        // Taking or turning down the quest moves the giver to step 2000 or 3000. The lookalike has only step 1000, so his
        // story stays there, or he'd never say another word.
        Assert.All(own.Steps.Where(s => Script.KindName(s.Kind) == "SetSubStory"), s =>
        {
            Assert.Equal(id, (string?)s.Fields["ID"]);
            Assert.Equal("1000", (string?)s.Fields["NewProgress"]);
        });
        // The line and the bark that goes off just before it.
        Assert.Equal(original.Steps.Count + 2, own.Steps.Count);
        Assert.Contains(own.Steps, s => (string?)s.Fields["TextID"] == key);
        Assert.DoesNotContain(original.Steps, s => (string?)s.Fields["TextID"] == key);
    }

    [Fact]
    public void ALineFitsInFrontOfAnotherWithItsOwnShot()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        // Line 24 is the giver's pitch, staged behind a reaction shot of the hero and a cut back to him, and it hides
        // the UI and can't be skipped since the choice window shows it. A line in front of it gets a shot of the
        // lookalike from the scene itself, then the bark, then the words, and none of 24's staging.
        var project = new ModProject { Name = "Beats" };
        var id = NpcTemplate.NextId(game, project).ToString();
        NpcTemplate.Add(game, fixture.Settings, project, TableCatalog.Discover(game), new NewNpc("2004", int.Parse(id), "-71450 150900 24100", null, Giver));
        var copy = $"/Game/ROD/Flow/FlowGraphs/SubStory/{id}/Flow_npc_{id}";
        var key = LineTemplate.Add(game, project, new NewLine($"Flow_npc_{id}", "24", "Funny thing, business picked right up after that.", "Sub_gev_S50_01_01_00400", Before: true, Camera: true));
        Assert.Empty(ModBuilder.Check(game, fixture.Settings, project));
        ModBuilder.Install(game, fixture.Settings, project, false);

        using var modded = Game.Open(fixture.Settings, true);
        var own = Script.Load(modded, Script.List(modded).Single(s => s.Package.Equals(copy, StringComparison.OrdinalIgnoreCase)));
        var pitch = own.Steps.Single(s => (string?)s.Fields["TextID"] == "Sub_gev_S50_01_01_00200");
        ScriptStep Into(string id) => Assert.Single(own.Steps, s => s.Links.Any(l => l.To == id));
        var line = Into(pitch.Id);
        var bark = Into(line.Id);
        var shot = Into(bark.Id);
        Assert.Equal(key, (string?)line.Fields["TextID"]);
        Assert.NotEqual(true, (bool?)line.Fields["bHiddenUI"]);
        Assert.NotEqual(true, (bool?)line.Fields["bDisableSkip"]);
        Assert.Equal("FlowNode_PlayAkEvent", bark.Kind);
        Assert.Equal("FlowNode_ChangeViewTarget", shot.Kind);
        Assert.Equal(id, (string?)shot.Fields["TargetInfo"]!["ID"]);
        Assert.Equal("FlowNode_RODTimer", Into(shot.Id).Kind);
    }

    [Fact]
    public void ANewNpcStartsWithWordsOfTheirOwn()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        // No script given: the NPC gets Cardinal's starter, a partner's chat with Kirito's lines swapped for the NPC's
        // own, silent, in the main table, with none of his voice. A line added to it goes in the NPC's own talk data.
        var project = new ModProject { Name = "Starter" };
        var id = NpcTemplate.NextId(game, project).ToString();
        var notes = NpcTemplate.Add(game, fixture.Settings, project, TableCatalog.Discover(game), new NewNpc("2004", int.Parse(id), "-71450 150900 24100", null));
        Assert.Contains("starter conversation", notes[1]);
        var talkData = $"/Game/ROD/DataAssets/EventTalk/Npc/{id}/DA_npc_{id}";
        var key = LineTemplate.Add(game, project, new NewLine($"Flow_npc_{id}", "13", "Nice day for it.", "Sub_gev_S50_01_01_00400"));
        Assert.Equal($"Npc_{id}_90000", key);
        Assert.All(project.AddedListEntries, e => Assert.Equal(talkData, e.Table));
        Assert.Empty(ModBuilder.Check(game, fixture.Settings, project));
        ModBuilder.Install(game, fixture.Settings, project, false);

        using var modded = Game.Open(fixture.Settings, true);
        var own = Script.Load(modded, Script.List(modded).Single(s => s.Package.Equals($"/Game/ROD/Flow/FlowGraphs/SubStory/{id}/Flow_npc_{id}", StringComparison.OrdinalIgnoreCase)));
        var lines = own.Steps.Where(s => s.Kind == "FlowNode_Talk_C").ToList();
        Assert.Equal([$"Npc_{id}_00100", key, $"Npc_{id}_00200"], lines.Select(s => (string?)s.Fields["TextID"]));
        Assert.All(lines, s =>
        {
            Assert.Equal(id, (string?)s.Fields["Target"]!["ID"]);
            Assert.StartsWith(talkData, (string?)s.Fields["EventTalkData"]!["ObjectPath"]);
        });
        Assert.Contains($"\"ID\":\"{id}\"", own.Steps.Single(s => s.Kind.EndsWith("SetStandingPreset")).Fields.ToString(Newtonsoft.Json.Formatting.None));
        var entries = JArray.FromObject(modded.Provider.LoadPackage(modded.Spelling(AssetCopier.File(talkData))).GetExports().First()
            .Properties.Single(p => p.Name.Text == "TalkInfoArray").Tag!.GenericValue!);
        Assert.Equal([$"Npc_{id}_00100", $"Npc_{id}_00200", key], entries.Select(e => (string?)e["TextID"]));
        Assert.All(entries, e =>
        {
            Assert.Contains("ST_GeneralLocalizeList", (string?)e["StringTable"]!["ObjectPath"]);
            Assert.Equal(JTokenType.Null, e["Voice"]!.Type);
            Assert.True((bool?)e["bNoVioce"]);
        });
        Assert.Equal("Hm? Oh, hello there.", modded.SourceText($"Npc_{id}_00100"));
    }

    [Fact]
    public void ANewNpcCanWearAMeshFromTheSeedProject()
    {
        var game = fixture.Require();
        var project = new ModProject { Name = "SeedLook" };
        var id = NpcTemplate.NextId(game, project);
        NpcTemplate.Add(game, fixture.Settings, project, TableCatalog.Discover(game), new NewNpc("2004", id, "-71450 150900 24100", null));
        const string Hair = "/Game/ROD/CHR/Humans/HeadGear/HG001901/SK_CHR_HG001901";
        var hair = new Dictionary<string, string> { ["HeadGearMesh"] = Hair };
        var seed = Path.Combine(Path.GetTempPath(), "SeedLook-" + Guid.NewGuid().ToString("N"));
        var glb = Path.Combine(seed, Seed.SeedProject.MeshesFolder, "ROD/CHR/Humans/HeadGear/HG001901/SK_CHR_HG001901.glb");
        Directory.CreateDirectory(Path.GetDirectoryName(glb)!);
        File.WriteAllBytes(glb, []);
        var before = fixture.Settings.SeedFolder;
        try
        {
            fixture.Settings.SeedFolder = null;
            Assert.Throws<EditException>(() => NpcLook.Set(game, fixture.Settings, project, id, hair));
            fixture.Settings.SeedFolder = seed;
            Assert.Contains(Hair, NpcLook.Choices(game, fixture.Settings, "HeadGearMesh"));
            Assert.DoesNotContain(Hair, NpcLook.Choices(game, fixture.Settings, "HeadDressMesh"));
            NpcLook.Set(game, fixture.Settings, project, id, hair);
            Assert.Equal(Hair, NpcLook.Read(game, fixture.Settings, project, id)["HeadGearMesh"]);
        }
        finally
        {
            fixture.Settings.SeedFolder = before;
        }
    }

    [Fact]
    public void ANewNpcTakesALookOfItsOwn()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        const string Hat = "/Game/ROD/CHR/Humans/HeadDress/HD011005/SK_CHR_HD011005";
        var project = new ModProject { Name = "Look" };
        var id = NpcTemplate.NextId(game, project);
        NpcTemplate.Add(game, fixture.Settings, project, TableCatalog.Discover(game), new NewNpc("2004", id, "-71450 150900 24100", null));
        // Where the window offers to stand a copy: beside the NPC it copies, facing its way.
        Assert.Equal((-71650d, 150700d, 24100d, 230d), NpcTemplate.Spot(game, "2004"));
        Assert.Null(NpcTemplate.Spot(game, "1"));
        Assert.True(NpcTemplate.IsTownList("Other/DT_NPC_002"));
        Assert.False(NpcTemplate.IsTownList("Other/DT_NPC_002_Extra"));
        var look = NpcLook.Read(game, fixture.Settings, project, id);
        Assert.Equal("/Game/ROD/CHR/Humans/Heads/JAW/SK_CHR_HJ032", look["HeadMesh"]);
        Assert.Equal(("Male", "1.05", "704A30", ""), (look["Kind"], look["MeshScale"], look["CustomColorSkin"], look["HeadDressMesh"]));
        // Folders come spelled more than one way (Heads/JAW and Heads/Jaw), and paths load whichever way they're written.
        Assert.Contains(look["HeadMesh"], NpcLook.Choices(game, fixture.Settings, "HeadMesh"), StringComparer.OrdinalIgnoreCase);
        Assert.Contains(Hat, NpcLook.Choices(game, fixture.Settings, "HeadDressMesh"), StringComparer.OrdinalIgnoreCase);
        Assert.Contains("5", NpcLook.Choices(game, fixture.Settings, "Pupil"));
        Assert.Contains("Female", NpcLook.Choices(game, fixture.Settings, "Kind"));
        Assert.Throws<EditException>(() => NpcLook.Set(game, fixture.Settings, project, id, new Dictionary<string, string> { ["HeadMesh"] = "SK_CHR_HJ999" }));
        Assert.Throws<EditException>(() => NpcLook.Set(game, fixture.Settings, project, id, new Dictionary<string, string> { ["NameKey"] = "NPC1" }));
        Assert.Throws<EditException>(() => NpcLook.Set(game, fixture.Settings, project, id, new Dictionary<string, string> { ["CustomColorLip"] = "pink" }));
        Assert.Throws<EditException>(() => NpcLook.Set(game, fixture.Settings, project, 2004, new Dictionary<string, string> { ["Pupil"] = "3" }));

        // A hat 2004 never wore and a top colour the game left at its default: both grow on the copies.
        NpcLook.Set(game, fixture.Settings, project, id, new Dictionary<string, string>
        {
            ["Kind"] = "Female", ["MeshScale"] = "0.95", ["HeadMesh"] = "SK_CHR_HJ019", ["HeadDressMesh"] = Hat, ["HeadGearMesh"] = "",
            ["Pupil"] = "3", ["CustomColorHairR"] = "FF0000", ["UpperCustomColorR"] = "00FF0080",
        });
        look = NpcLook.Read(game, fixture.Settings, project, id);
        Assert.Equal(("Female", ""), (look["Kind"], look["HeadGearMesh"]));
        Assert.Equal("/Game/ROD/CHR/Humans/Heads/JAW/SK_CHR_HJ019", look["HeadMesh"], ignoreCase: true);
        Assert.Empty(ModBuilder.Check(game, fixture.Settings, project));
        ModBuilder.Install(game, fixture.Settings, project, false);

        using var modded = Game.Open(fixture.Settings, true);
        JObject Fields(string package) => JObject.FromObject(modded.Load<UObject>(modded.Spelling(AssetCopier.File(package))).Properties
            .ToDictionary(p => p.Name.Text, p => p.Tag?.GenericValue));
        var parts = Fields($"/Game/ROD/DataAssets/Character/NPC/Parts/NPCParts_{id}");
        Assert.StartsWith(look["HeadMesh"] + ".", (string?)parts["HeadMesh"]!["AssetPathName"], StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(Hat + ".", (string?)parts["HeadDressMesh"]!["AssetPathName"]);
        Assert.Contains((string?)parts["HeadGearMesh"]?["AssetPathName"], new[] { null, "", "None" });
        Assert.StartsWith("/Game/ROD/CHR/Humans/NPCs/", (string?)parts["BodyMesh"]!["AssetPathName"]);
        var data = (JObject)Fields(project.AddedAssets.Single(a => a.Name == $"NPCData_{id}").Package)["AppearanceData"]!;
        Assert.Equal((id, 3, 0.95f), ((int)data["PartsID"]!, (int)data["Pupil"]!, (float)data["MeshScale"]!));
        Assert.Equal(("FF0000", false), ((string?)data["CustomColorHairR"]!["Hex"], (bool)data["bDefaultHairColor"]!));
        Assert.Equal((0f, 1f, 128 / 255f), ((float)data["UpperCustomColorR"]!["R"]!, (float)data["UpperCustomColorR"]!["G"]!, (float)data["UpperCustomColorR"]!["A"]!));
        Assert.False((bool)data["bDefaultUpperCostumeColor"]!);
        Assert.StartsWith("/Game/ROD/CHR/Humans/Heads/JAW/SK_CHR_HJ032.", (string?)Fields("/Game/ROD/DataAssets/Character/NPC/Parts/NPCParts_2004")["HeadMesh"]!["AssetPathName"]);
    }

    [Fact]
    public void ANewNpcGivesANewQuestTheWayItsGiverDoes()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        // Quest 20020 is NPC 2028's, side story 2028: an offer, an offer again after a no, a scene set when it's done, a thanks.
        var project = new ModProject { Name = "Giver" };
        var quest = QuestTemplate.NextId(game, project);
        QuestTemplate.Add(game, fixture.Settings, project, new NewQuest(20020, quest, "Rats in the Cellar", "Clear them out."));
        var id = NpcTemplate.NextId(game, project);
        Assert.Throws<EditException>(() => NpcTemplate.Add(game, fixture.Settings, project, TableCatalog.Discover(game), new NewNpc("2028", id, "-1850 -4550 1800", null, Gives: 20001)));
        Assert.Throws<EditException>(() => NpcTemplate.Add(game, fixture.Settings, project, TableCatalog.Discover(game), new NewNpc("2028", id, "-1850 -4550 1800", null, "Flow_gev_S50_01_01", quest)));
        var notes = NpcTemplate.Add(game, fixture.Settings, project, TableCatalog.Discover(game), new NewNpc("2028", id, "-1850 -4550 1800", null, Gives: quest));
        Assert.Contains("4 conversations", notes[1]);

        var folder = $"/Game/ROD/Flow/FlowGraphs/SubStory/{id}/Flow_npc_{id}_";
        Assert.Equal([folder + "1000", folder + "2000", folder + "4000_start", folder + "4500"],
            project.AddedAssets.Select(a => a.Package).Where(p => p.StartsWith(folder)).Order());
        var row = project.FindRow("Story/SubStories", id.ToString())!;
        Assert.Equal("2028", row.From);
        Assert.Equal(folder + "4000_start", row.Fields["ProgressInfo[2].GameStartFlowGraph"]);
        Assert.Equal("You accepted the side quest Rats in the Cellar.", project.FindAddedText(Game.TextNamespace, $"GameAnnouncement_QuestReceived_{quest}")?.English);

        // Nothing the copies say, as the build will lay them out, still names the giver, the giver's story or the old quest.
        foreach (var talk in project.AddedAssets.Where(a => a.Package.StartsWith(folder)))
        {
            var planned = Script.Load(game, Script.List(game).Single(s => s.Package.Equals(talk.From, StringComparison.OrdinalIgnoreCase))).With(game, project, talk.Package);
            foreach (var step in planned.Steps)
            {
                var kind = Script.KindName(step.Kind);
                Assert.DoesNotContain("\"ID\":\"2028\"", step.Fields.ToString(Newtonsoft.Json.Formatting.None));
                if (kind is "SetSubStory" or "SpawnCastCharacter" or "DestroyCastCharacter" or "SetCastCharacterMode")
                    Assert.Equal(id.ToString(), (string?)step.Fields["ID"]);
                if (kind == "ReceiveQuest")
                    Assert.Equal([quest], step.Fields["QuestIDs"]!.Select(q => (int)q));
                if (step.Kind == "FlowNode_Talk_C" && (string?)step.Fields["TextID"] is { } key)
                    Assert.StartsWith($"Npc_{id}_", key);
            }
        }
        // The Scripts tab lists them, and the quest's own story, under the copies' own paths.
        var copies = Script.Copies(Script.List(game), project);
        Assert.Equal(5, copies.Count);
        Assert.All(copies, c => Assert.Equal(Script.YourMod, c.Folder));
        Assert.Contains(copies, c => c.Package == folder + "1000" && c.Name == $"Flow_npc_{id}_1000" && c.File.Contains("Flow_gev_S74_01_01"));
        // Finishing the quest moves the NPC's story to its thanks, as it moved the giver's.
        var flow = $"/Game/ROD/Flow/FlowGraphs/Quest/Sub/Flow_QST_Sub_{quest % 10000:0000}";
        Assert.Contains(project.NodeChanges, c => c.Asset == flow && c.Fields.GetValueOrDefault("ID") == id.ToString());
        Assert.Empty(ModBuilder.Check(game, fixture.Settings, project));

        // Looking like someone else, in another town, works the same: the giver's lines include the hero's, which name nobody.
        var elsewhere = new ModProject { Name = "Elsewhere" };
        QuestTemplate.Add(game, fixture.Settings, elsewhere, new NewQuest(20020, quest, "Rats in the Cellar", "Clear them out."));
        var away = NpcTemplate.Add(game, fixture.Settings, elsewhere, TableCatalog.Discover(game), new NewNpc("2004", id, "-71766 150562 24100", 50, Gives: quest, Name: "Ayla"));
        // The thank-you scene walks the giver to a spot in Urbas, which Horunka's map doesn't have.
        Assert.Contains("EV_URBAS_Gate_TA_01", away[0]);
        Assert.DoesNotContain(notes, n => n.Contains("EV_URBAS"));
        Assert.Equal("ERODTown::Hornca", elsewhere.FindRow("Story/SubStories", id.ToString())!.Fields["ProgressInfo[0].Town"]);
        // Named, its own lines say so in place of the giver's label; the hero's nod stays the hero's.
        var words = elsewhere.AddedText.Where(t => t.Key.StartsWith($"Npc_{id}_")).Select(t => t.English).ToList();
        Assert.Contains("Ayla: Might I ask you to take on a request for me?", words);
        Assert.DoesNotContain(words, w => w.StartsWith("Noble:"));
        Assert.Contains("Nod", words);
        // A line added to its conversation takes the name too.
        var added = LineTemplate.Add(game, elsewhere, new NewLine($"Flow_npc_{id}_1000", "14", "Mind the rats.", null, Silent: true));
        Assert.Equal("Ayla: Mind the rats.", elsewhere.FindAddedText(Game.TextNamespace, added)?.English);
    }

    [Fact]
    public void ANewNpcOffersDialogueOptionsWithAResponseToEach()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        // The starter has no choice of its own to copy, so the choice step is a fresh FlowNode_Choice_C, a Blueprint the
        // mappings don't list, read as the native FlowNode_ChoiceBase it grows from.
        var project = new ModProject { Name = "Choice" };
        var id = NpcTemplate.NextId(game, project);
        NpcTemplate.Add(game, fixture.Settings, project, TableCatalog.Discover(game), new NewNpc("2004", id, "-71766 150562 24100", 50, Name: "Ayla"));
        var script = $"Flow_npc_{id}";
        Assert.Throws<EditException>(() => LineTemplate.Add(game, project, new NewChoice(script, "13", ["Only one"])));
        Assert.Throws<EditException>(() => LineTemplate.Add(game, project, new NewChoice(script, "13", ["Yes", "No"], [new ChoiceResponse("Hm.")])));
        // The player's own barks: every kind of quick chat, each in all twelve of the creator's voices.
        var player = Cardinal.Audio.BarkCatalogue.Player(game);
        Assert.Equal(24, player.Count);
        var thanks = player.Single(b => b.Kind == "Thanks");
        Assert.Equal(12, new Cardinal.Audio.VoiceLines(game, fixture.Settings).PlayerVoices(thanks.Event).Count);
        var keys = LineTemplate.Add(game, project, new NewChoice(script, "13", ["Sure, I'll help.", "Not right now."],
            [new ChoiceResponse("Oh, thank you!", "Sub_gev_S50_01_01_00400"), new ChoiceResponse("Maybe next time, then.", Silent: true)],
            [player.Single(b => b.Kind == "Response").Event, player.Single(b => b.Kind == "Apology").Event], [Gesture.Nod, Gesture.Shake]));
        Assert.Equal(2, keys.Count);
        Assert.Equal("Sure, I'll help.", project.FindAddedText(Game.TextNamespace, keys[0])?.English);

        var copy = project.AddedAssets.Single(a => a.Name == script);
        var graph = copy.Package;
        var choice = Assert.Single(project.AddedNodes, n => n.Kind == "FlowNode_Choice_C");
        // The Scripts tab shows the scene as the mod leaves it, where the options are still the project's own text.
        var scene = Script.Load(game, Script.List(game).Single(s => s.Package.Equals(copy.From, StringComparison.OrdinalIgnoreCase))).With(game, project, graph);
        Assert.Contains(StepText.For(game, Text.GameText.English).Describe(scene, true).Values, d => d.Text.StartsWith("Choice:"));
        Assert.Equal(["0", "1"], choice.Links.Keys.Order());
        // Two responses from Ayla, and two options the player says as lines of their own, words and all.
        var lines = project.AddedNodes.Where(n => n.Kind == "FlowNode_Talk_C").ToList();
        Assert.Equal(4, lines.Count);
        Assert.Contains(lines, r => project.FindAddedText(Game.TextNamespace, r.Fields["TextID"])?.English == "Ayla: Oh, thank you!");
        Assert.Equal(keys, lines.Where(l => !l.Fields.ContainsKey("Target.ID")).Select(l => l.Fields["TextID"]).Order());
        Assert.Empty(ModBuilder.Check(game, fixture.Settings, project));
        ModBuilder.Install(game, fixture.Settings, project, false);
        using var modded = Game.Open(fixture.Settings, true);
        var built = Script.Load(modded, Script.List(modded).Single(s => s.Package.Equals(graph, StringComparison.OrdinalIgnoreCase)));
        var asked = Assert.Single(built.Steps, s => s.Kind == "FlowNode_Choice_C");
        Assert.Equal(keys, asked.Fields["ChoiceText"]!.Select(t => (string)t["Key"]!));
        Assert.All(asked.Fields["ChoiceText"]!, t => Assert.Contains("ST_GeneralLocalizeList", (string)t["TableId"]!));
        Assert.Equal(["0", "1"], asked.Links.Select(l => l.Output).Order());
        // Staged the way quest 20020's offer is: the player looks at Ayla and the camera finds them before the menu...
        var before = built.Steps.Single(s => s.Links.Any(l => l.To == asked.Id));
        Assert.Equal("FlowNode_ChangeViewTarget", before.Kind);
        Assert.Equal("Speaker", (string?)before.Fields["TargetInfo"]!["ID"]);
        Assert.Null(before.Fields["TargetInfo"]!["Target"]);
        Assert.Contains("4P_US_R", before.Fields["CameraClass"]!.ToString());
        // The starter chat hides the player, so the choice shows them first and hides them again after each response.
        var shown = built.Steps.Single(s => s.Id == Assert.Single(built.Steps.Single(t => t.Id == "24B2B10F-4C28C356-E114F396-B87CEC24").Links).To);
        Assert.Equal("FlowNode_SetActorVisible", shown.Kind);
        Assert.True((bool?)shown.Fields["bVisible"]);
        var thanked = built.Steps.Single(s => s.Kind == "FlowNode_Talk_C" && s.Fields["TextID"]?.ToString() is { } k
                                              && project.FindAddedText(Game.TextNamespace, k)?.English == "Ayla: Oh, thank you!");
        var hid = built.Steps.Single(s => s.Id == Assert.Single(thanked.Links).To);
        Assert.Equal("FlowNode_SetActorVisible", hid.Kind);
        Assert.NotEqual(true, (bool?)hid.Fields["bVisible"]);
        // ...and the first option runs nod, face, look, a moment, the camera on them, their bark, their own line, a beat,
        // then the camera back on Ayla for her response.
        var kinds = new List<string>();
        for (var step = built.Steps.Single(s => s.Id == asked.Links.Single(l => l.Output == "0").To); kinds.Count < 11;
             step = built.Steps.Single(s => s.Id == step.Links.First().To))
            kinds.Add(Script.KindName(step.Kind));
        Assert.Equal(["PlayAnimation", "SetEmotion", "LookAt", "RODTimer", "ChangeViewTarget", "PlayAkEvent", "Talk (Blueprint)", "RODTimer",
            "ChangeViewTarget", "PlayAkEvent", "Talk (Blueprint)"], kinds);
        var nod = built.Steps.Single(s => s.Id == asked.Links.Single(l => l.Output == "0").To);
        Assert.Contains("DA_SwitchAnim_EvAct_Agree_00", nod.Fields["SwitchAnimationData"]!.ToString());
        var own = built.Steps.Single(s => s.Kind == "FlowNode_Talk_C" && (string?)s.Fields["TextID"] == keys[0]);
        Assert.Null(own.Fields["Target"]);
        Assert.Equal(id.ToString(), (string?)own.Fields["SpeakerLookAtTarget"]!["ID"]);
        // Their lips follow their bark, in both languages: a track made from its recordings, shut at the end.
        foreach (var folder in new[] { "GEV_EN", "GEV_JP" })
        {
            var mouth = modded.Load<UObject>(AssetCopier.File($"/Game/ROD/DataAssets/LipSync/{folder}/DA_LipSync_{keys[0]}"));
            var frames = JArray.FromObject(mouth.Properties.Single(p => p.Name.Text == "LipSyncParams").Tag!.GenericValue!);
            Assert.InRange(frames.Count, 20, 200);
            Assert.Equal(16, (int)frames[1]["MSec"]!);
            Assert.Contains(frames, f => f["Vowels"]!.Count() == 2);
            Assert.Empty(frames.Last()["Vowels"]!);
        }
    }

    // A pick is kept the way the game keeps its own story flags, so a line much later can depend on it.
    [Fact]
    public void ALaterLineDependsOnARememberedPick()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        var project = new ModProject { Name = "Memory" };
        var id = NpcTemplate.NextId(game, project);
        NpcTemplate.Add(game, fixture.Settings, project, TableCatalog.Discover(game), new NewNpc("2004", id, "-71766 150562 24100", 50, Name: "Ayla"));
        var script = $"Flow_npc_{id}";
        Assert.Throws<EditException>(() => LineTemplate.Add(game, project, new NewChoice(script, "13", ["Yes", "No"]) { Remember = "not a name" }));
        LineTemplate.Add(game, project, new NewChoice(script, "13", ["Sure, I'll help.", "Not right now."]) { Remember = "helped" });
        var thanks = LineTemplate.Add(game, project, new NewLine(script, "18", "Thanks again for helping!", Silent: true) { If = new Remembered("helped", 1) });

        var graph = project.AddedAssets.Single(a => a.Name == script).Package;
        var flag = $"{project.BaseName()}.helped";
        var sets = project.AddedNodes.Where(n => n.Kind == "FlowNode_SetSubStory").ToList();
        Assert.Equal(["1", "2"], sets.Select(s => s.Fields["NewProgress"]).Order());
        Assert.All(sets, s => Assert.Equal(flag, s.Fields["ID"]));
        var checks = project.AddedNodes.Where(n => n.Kind == "FlowNode_CheckSubStory").ToList();
        var check = Assert.Single(checks, n => n.Fields["CheckProgress"] == "1");
        Assert.Equal(flag, check.Fields["ID"]);
        // Each option only sets the pick when none was made yet, so the first answer stays.
        var guards = checks.Where(n => n.Fields["CheckProgress"] == "0").ToList();
        Assert.Equal(2, guards.Count);
        Assert.All(guards, g => Assert.Contains(sets, s => s.Node == g.Links["[<] Less than"] && s.Node == g.Links["[=] Equal"]));
        Assert.All(guards, g => Assert.Equal(sets.Single(s => s.Node == g.Links["[<] Less than"]).Links["Out"], g.Links["[>] Greater than"]));
        var line = project.AddedNodes.Single(n => n.Kind == "FlowNode_Talk_C" && n.Fields["TextID"] == thanks);
        Assert.Equal(line.Links["Completed"], check.Links["[<] Less than"]);
        Assert.Equal(line.Links["Completed"], check.Links["[>] Greater than"]);

        Assert.DoesNotContain(ModBuilder.Check(game, fixture.Settings, project), p => p.Blocks);
        ModBuilder.Install(game, fixture.Settings, project, false);
        using (var modded = Game.Open(fixture.Settings, true))
        {
            var built = Script.Load(modded, Script.List(modded).Single(s => s.Package.Equals(graph, StringComparison.OrdinalIgnoreCase)));
            var asked = built.Steps.Single(s => s.Id == check.Node);
            Assert.Equal(flag, (string?)asked.Fields["ID"]);
            Assert.Equal(line.Node, asked.Links.Single(l => l.Output == "[=] Equal").To);
            var steps = StepText.For(modded, Text.GameText.English).Describe(built, true).Values.Select(d => d.Text).ToList();
            Assert.Contains("Remembers the pick helped: option 2.", steps);
            Assert.Contains("Depending on whether the pick helped was option 1:", steps);
            Assert.Contains("Depending on whether the pick helped was made before:", steps);
        }

        // Taking the line back out takes its check too.
        var copy = Script.Copies(Script.List(game), project).Single(s => s.Package.Equals(graph, StringComparison.OrdinalIgnoreCase));
        LineTemplate.Remove(Script.Load(game, copy), project, line.Node);
        Assert.DoesNotContain(project.AddedNodes, n => n.Node == check.Node);

        // A line the project added can be the anchor by its own key, like any step by its number.
        var first = LineTemplate.Add(game, project, new NewLine(script, "18", "One more thing.", Silent: true));
        var after = LineTemplate.Add(game, project, new NewLine(script, first, "Take care!", Silent: true));
        var line1 = project.AddedNodes.Single(n => n.Kind == "FlowNode_Talk_C" && n.Fields["TextID"] == first);
        Assert.Equal(project.AddedNodes.Single(n => n.Kind == "FlowNode_Talk_C" && n.Fields["TextID"] == after).Node, line1.Links["Completed"]);
        Assert.Throws<EditException>(() => LineTemplate.Add(game, project, new NewLine(script, "Nope_123", "Lost.", Silent: true)));
    }

    // A line can wait for a day of the Aincrad Calendar, checked with the game's own story steps on the date Errand keeps.
    [Fact]
    public void ALineWaitsForItsDays()
    {
        Assert.Equal(new CalendarDays(1230, 102, null), CalendarDays.Parse("12-30+4"));
        Assert.Equal(new CalendarDays(229, 229, null), CalendarDays.Parse("2-29"));
        Assert.Equal(new CalendarDays(1224, 1224, null), CalendarDays.Parse("christmasEve"));
        Assert.Equal(7, CalendarDays.Parse("Saturday").Weekday);
        Assert.Throws<EditException>(() => CalendarDays.Parse("13-40"));
        Assert.Throws<EditException>(() => CalendarDays.Parse("funday"));
        // The holidays are listed twice, here and in the calendar library mods load in game; they have to agree.
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "shared", "AincradCalendar.lua")))
            root = root.Parent!;
        var lua = File.ReadAllText(Path.Combine(root.FullName, "shared", "AincradCalendar.lua"));
        var listed = System.Text.RegularExpressions.Regex.Matches(lua, @"^    (\w+) = \{ month = (\d+), day = (\d+) \},", System.Text.RegularExpressions.RegexOptions.Multiline)
            .ToDictionary(m => m.Groups[1].Value, m => (int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value), 1));
        Assert.Equal(CalendarDays.Holidays.OrderBy(h => h.Key), listed.OrderBy(h => h.Key));

        var game = fixture.Require();
        fixture.ClearMods();
        var project = new ModProject { Name = "Dates" };
        var id = NpcTemplate.NextId(game, project);
        NpcTemplate.Add(game, fixture.Settings, project, TableCatalog.Discover(game), new NewNpc("2004", id, "-71766 150562 24100", 50, Name: "Ayla"));
        var script = $"Flow_npc_{id}";
        var eve = LineTemplate.Add(game, project, new NewLine(script, "18", "Merry Christmas Eve!", Silent: true) { On = "christmasEve" });
        var festival = LineTemplate.Add(game, project, new NewLine(script, eve, "The festival lasts into the new year.", Silent: true) { On = "12-30+4" });
        var market = LineTemplate.Add(game, project, new NewLine(script, festival, "Market day!", Silent: true) { On = "saturday" });
        var bloom = LineTemplate.Add(game, project, new NewLine(script, market, "The cherries are out.", Silent: true) { On = "4-1+7" });
        Assert.Throws<EditException>(() => LineTemplate.Add(game, project, new NewLine(script, "18", "Never.", Silent: true) { On = "someday" }));

        AddedNode Talk(string key) => project.AddedNodes.Single(n => n.Kind == "FlowNode_Talk_C" && n.Fields["TextID"] == key);
        AddedNode Asking(string value) => project.AddedNodes.Single(n => n.Kind == "FlowNode_CheckSubStory" && n.Fields["CheckProgress"] == value);
        var once = Asking("1224");
        Assert.Equal(CalendarDays.DateEntry, once.Fields["ID"]);
        Assert.Equal(Talk(eve).Node, once.Links["[=] Equal"]);
        Assert.Equal(once.Links["[<] Less than"], once.Links["[>] Greater than"]);
        // Past New Year: on or after Holly 30 says it, and so does on or before Pine 2.
        var (late, early) = (Asking("1230"), Asking("102"));
        Assert.Equal(Talk(festival).Node, late.Links["[=] Equal"]);
        Assert.Equal(Talk(festival).Node, late.Links["[>] Greater than"]);
        Assert.Equal(early.Node, late.Links["[<] Less than"]);
        Assert.Equal(Talk(festival).Node, early.Links["[<] Less than"]);
        // Skipping a line still asks about the ones put after it.
        Assert.Equal(Asking("7").Node, early.Links["[>] Greater than"]);
        Assert.Equal(late.Node, once.Links["[<] Less than"]);
        Assert.Equal(CalendarDays.WeekdayEntry, Asking("7").Fields["ID"]);
        var (from, until) = (Asking("401"), Asking("407"));
        Assert.Equal(until.Node, from.Links["[>] Greater than"]);
        Assert.Equal(Talk(bloom).Node, until.Links["[<] Less than"]);

        var graph = project.AddedAssets.Single(a => a.Name == script).Package;
        Assert.DoesNotContain(ModBuilder.Check(game, fixture.Settings, project), p => p.Blocks);
        ModBuilder.Install(game, fixture.Settings, project, false);
        using (var modded = Game.Open(fixture.Settings, true))
        {
            var built = Script.Load(modded, Script.List(modded).Single(s => s.Package.Equals(graph, StringComparison.OrdinalIgnoreCase)));
            Assert.Equal(Talk(festival).Node, built.Steps.Single(s => s.Id == early.Node).Links.Single(l => l.Output == "[<] Less than").To);
            var steps = StepText.For(modded, Text.GameText.English).Describe(built, true).Values.Select(d => d.Text).ToList();
            Assert.Contains("Depending on whether today is before, on or past Holly 24:", steps);
            Assert.Contains("Depending on whether today is a Saturday:", steps);
        }

        // Taking the festival line out takes both its checks, and the lines around it still follow on.
        var copy = Script.Copies(Script.List(game), project).Single(s => s.Package.Equals(graph, StringComparison.OrdinalIgnoreCase));
        LineTemplate.Remove(Script.Load(game, copy), project, Talk(festival).Node);
        Assert.DoesNotContain(project.AddedNodes, n => n.Node == late.Node || n.Node == early.Node);
        Assert.Equal(Asking("7").Node, Talk(eve).Links["Completed"]);
        Assert.Equal(Asking("7").Node, Asking("1224").Links["[<] Less than"]);
    }

    // A schedule is the game's own: story windows, each with a place of its own, read and written as stops.
    [Fact]
    public void ANewNpcKeepsASchedule()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        var project = new ModProject { Name = "Schedule" };
        var id = NpcTemplate.NextId(game, project);
        NpcTemplate.Add(game, fixture.Settings, project, TableCatalog.Discover(game), new NewNpc("2004", id, "-71766 150562 24100", 50, Name: "Ayla"));
        Assert.Equal([new Stop(0, -1, -1, -1, "-71766 150562 24100", 50)], NpcSchedules.Read(project, id));
        Assert.Contains(NpcSchedules.Steps(game), s => s.Label == "13000, Town of Beginnings: Speak with the Item Seller.");

        Stop[] stops = [new(0, 13000, -1, -1, "-71766 150562 24100", 50), new(32000, -1, 1000, 3000, "-71000 151000 24100", 90)];
        NpcSchedules.Set(game, fixture.Settings, project, id, stops);
        Assert.Equal(stops, NpcSchedules.Read(project, id));
        Assert.Throws<EditException>(() => NpcSchedules.Set(game, fixture.Settings, project, id, [new(5000, 4000, -1, -1, "0 0 0", null)]));
        // Back to one stop, and the second place goes with it.
        NpcSchedules.Set(game, fixture.Settings, project, id, stops[..1]);
        Assert.DoesNotContain(project.AddedAssets, a => a.Name == $"NPCAction_{id}_2");
        NpcSchedules.Set(game, fixture.Settings, project, id, stops);

        Assert.DoesNotContain(ModBuilder.Check(game, fixture.Settings, project), p => p.Blocks);
        ModBuilder.Install(game, fixture.Settings, project, false);
        RegistryPatch.Build(fixture.Settings);
        using var modded = Game.Open(fixture.Settings, true);
        var data = project.AddedAssets.Single(a => a.Name == $"NPCData_{id}").Package;
        var sequence = JObject.FromObject(modded.Load<UObject>(AssetCopier.File(data)).Properties.ToDictionary(p => p.Name.Text, p => p.Tag?.GenericValue))["SequenceData"]!;
        Assert.Equal([0, 32000], sequence.Select(s => (int)s["Min"]!));
        Assert.Equal(1000, (int)sequence[1]!["SubMin"]!);
        Assert.EndsWith($"NPCAction_{id}_2", ((string?)sequence[1]!["Actions"]!["AssetPathName"])!.Split('.')[0]);
    }


    // A stop can wait for some days of the calendar: the game's own side story range, on the date Errand keeps.
    [Fact]
    public void AStopCanWaitForItsDays()
    {
        var game = fixture.Require();
        fixture.ClearMods();
        var project = new ModProject { Name = "Market" };
        var id = NpcTemplate.NextId(game, project);
        NpcTemplate.Add(game, fixture.Settings, project, TableCatalog.Discover(game), new NewNpc("2004", id, "-71766 150562 24100", 50, Name: "Ayla"));
        Stop[] stops = [new(0, -1, -1, -1, "-71766 150562 24100", 50, "christmasEve"), new(0, -1, -1, -1, "-71000 151000 24100", 90, "saturday"),
            new(0, -1, -1, -1, "-71500 150800 24100", 0, "4-1+7"), new(0, -1, -1, -1, "-71766 150562 24100", 50)];
        NpcSchedules.Set(game, fixture.Settings, project, id, stops);
        Assert.Equal(stops, NpcSchedules.Read(project, id));
        Assert.Throws<EditException>(() => NpcSchedules.Set(game, fixture.Settings, project, id, [stops[0] with { On = "12-30+4" }]));
        Assert.Throws<EditException>(() => NpcSchedules.Set(game, fixture.Settings, project, id, [stops[0] with { On = "someday" }]));
        // The first stop losing its days leaves none of them behind.
        NpcSchedules.Set(game, fixture.Settings, project, id, [stops[3], stops[1]]);
        Assert.Equal([stops[3], stops[1]], NpcSchedules.Read(project, id));
        NpcSchedules.Set(game, fixture.Settings, project, id, stops);

        Assert.DoesNotContain(ModBuilder.Check(game, fixture.Settings, project), p => p.Blocks);
        ModBuilder.Install(game, fixture.Settings, project, false);
        RegistryPatch.Build(fixture.Settings);
        using var modded = Game.Open(fixture.Settings, true);
        var data = project.AddedAssets.Single(a => a.Name == $"NPCData_{id}").Package;
        var sequence = JObject.FromObject(modded.Load<UObject>(AssetCopier.File(data)).Properties.ToDictionary(p => p.Name.Text, p => p.Tag?.GenericValue))["SequenceData"]!;
        var asked = sequence.Select(s => s["OtherSub"]!.Select(o => $"{o["ID"]} {o["Min"]}-{o["Max"]}").SingleOrDefault()).ToList();
        Assert.Equal(["AincradCalendarDate 1224-1224", "AincradCalendarWeekday 7-7", "AincradCalendarDate 401-407", null], asked);
    }
    [Fact]
    public void ASpotSavedInGameNamesItsTown()
    {
        var game = fixture.Require();
        var root = Path.Combine(EditableAsset.WorkFolder(), "EchoesofAincrad");
        var paks = Path.Combine(root, "Content", "Paks");
        var scripts = Path.Combine(root, "Binaries", "Win64", "ue4ss", "Mods", "CardinalMappings", "Scripts");
        Directory.CreateDirectory(paks);
        Directory.CreateDirectory(scripts);
        Assert.Null(NpcTemplate.LastSpot(paks));
        File.WriteAllText(Path.Combine(scripts, "spot.txt"), "-71766 150562 24079\t230\t002");
        var spot = NpcTemplate.LastSpot(paks)!;
        Assert.Equal(("-71766 150562 24079", 230d, "002"), (spot.At, spot.Turn, spot.Town));
        // NPC 2004 lives in Horunka, 002; 2028 in Urbas, 004.
        Assert.Null(NpcTemplate.Fits(game, spot, "2004"));
        Assert.Contains("town 004", NpcTemplate.Fits(game, spot, "2028"));
        Directory.Delete(Path.GetDirectoryName(root)!, true);
    }

    [Fact]
    public void CopiesAreNamedTheWayTheGameLooksThemUp()
    {
        fixture.Require();
        // The giver's script ends in _01, a number the game keeps as text. Flow_npc_90000 it splits into Flow_npc and
        // 90000 (stored as 90001), and anything named otherwise it never finds.
        var work = EditableAsset.WorkFolder();
        try
        {
            var asset = new UAssetAPI.UAsset(Retoc.Extract(fixture.Settings, AssetCopier.File(GiverGraph), work),
                UAssetAPI.UnrealTypes.EngineVersion.VER_UE5_3, new UAssetAPI.Unversioned.Usmap(fixture.Settings.MappingsFile!));
            AssetCopier.Rename(asset, new AssetCopy(GiverGraph, "/Game/ROD/Flow/FlowGraphs/SubStory/90000/Flow_npc_90000"));
            var graph = Assert.Single(asset.Exports, e => e.OuterIndex.Index == 0);
            Assert.Equal(("Flow_npc", 90001), (graph.ObjectName.Value.Value, graph.ObjectName.Number));
        }
        finally
        {
            Directory.Delete(work, true);
        }
    }
}
