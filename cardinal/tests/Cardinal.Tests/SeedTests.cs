using System.Text.Json.Nodes;
using Cardinal.Mods;
using Cardinal.Seed;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.SkeletalMesh;

namespace Cardinal.Tests;

[Collection("Game")]
public class SeedTests(GameFixture fixture)
{
    const string Icons = "ROD/DataAssets/Items/Textures/Thumbnails/WMA/";

    // Only file names matter here: Textures never opens the images, Unreal does that at build time.
    static string Project(params string[] images)
    {
        var folder = Path.Combine(Path.GetTempPath(), "SeedTests-" + Guid.NewGuid().ToString("N"));
        foreach (var image in images)
        {
            var file = Path.Combine(folder, SeedProject.TexturesFolder, image);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, []);
        }
        return folder;
    }

    [Fact]
    public void AnImageAtAGameTexturesPathReplacesIt()
    {
        var texture = Assert.Single(SeedProject.Textures(fixture.Require(), Project("ROD/DataAssets/Items/Textures/T_Item_M1.png")));
        Assert.Equal("/Game/ROD/DataAssets/Items/Textures/T_Item_M1", texture.Package);
        Assert.Null(texture.Like);
        Assert.Equal(("EditorIcon", "TEXTUREGROUP_UI", 128), (texture.Compression.Replace("TC_", ""), texture.Group, texture.Width));
    }

    [Fact]
    public void ANewTextureCopiesTheLowestNumberedSiblingInItsFolder()
    {
        var textures = SeedProject.Textures(fixture.Require(), Project(Icons + "T_Item_Thumbnail_WMA44.png", Icons + "T_Item_Thumbnail_S_WMA44.png"));
        var small = textures.Single(t => t.Package.EndsWith("_S_WMA44"));
        var big = textures.Single(t => t.Package.EndsWith("Thumbnail_WMA44"));
        Assert.Equal("/Game/" + Icons + "T_Item_Thumbnail_WMA1", big.Like);
        Assert.Equal("/Game/" + Icons + "T_Item_Thumbnail_S_WMA1", small.Like);
        Assert.Equal((512, 128), (big.Width, small.Width));
    }

    [Fact]
    public void ANewTextureNeedsANumberedSibling()
    {
        var game = fixture.Require();
        Assert.Throws<EditException>(() => SeedProject.Textures(game, Project(Icons + "T_MyIcon.png")));
        Assert.Throws<EditException>(() => SeedProject.Textures(game, Project("ROD/Nowhere/T_Item_Thumbnail_WMA44.png")));
    }

    static JsonNode Gltf(string glb)
    {
        var bytes = File.ReadAllBytes(glb);
        return JsonNode.Parse(bytes.AsSpan(20, BitConverter.ToInt32(bytes, 12)))!;
    }

    [Fact]
    public void AGameMeshExportsWithTheGamesOwnRig()
    {
        var game = fixture.Require();
        var folder = Path.Combine(Path.GetTempPath(), "SeedTests-" + Guid.NewGuid().ToString("N"));
        var gltf = Gltf(Glb.Export(game, "SK_CHR_HG001001", folder));
        var mesh = game.Load<USkeletalMesh>(AssetCopier.File("/Game/ROD/CHR/Humans/HeadGear/HG001001/SK_CHR_HG001001"));

        var bones = mesh.ReferenceSkeleton.FinalRefBoneInfo;
        Assert.Equal(bones.Length, gltf["skins"]![0]!["joints"]!.AsArray().Count);
        // pelvis sits 92.88 cm up and 1.46 cm back in the game: Unreal's Z is glTF's Y, in metres.
        var pelvis = gltf["nodes"]!.AsArray().Single(n => (string?)n!["name"] == "pelvis")!["translation"]!.AsArray().Select(v => (float)v!).ToArray();
        Assert.Equal(0.9288f, pelvis[1], 3);
        Assert.Equal(-0.0146f, pelvis[2], 3);
        var primitives = gltf["meshes"]![0]!["primitives"]!.AsArray();
        Assert.Equal(mesh.LODModels![0].NumVertices, primitives.Sum(p => (int)gltf["accessors"]![(int)p!["attributes"]!["POSITION"]!]!["count"]!));
        Assert.Equal(["T_CHR_HG001001"], gltf["materials"]!.AsArray().Select(m => (string)m!["name"]!));
        Assert.NotNull(primitives[0]!["attributes"]!["COLOR_0"]);

        var outfit = Gltf(Glb.Export(game, "/Game/ROD/CHR/Humans/Costumes/Upper/UM001001/SK_CHR_UM001001", folder));
        var names = outfit["meshes"]![0]!["extras"]!["targetNames"]!.AsArray().Select(n => (string)n!).ToList();
        Assert.Contains("BS_BOD_Chest", names);
        Assert.Equal(names.Count, outfit["meshes"]![0]!["weights"]!.AsArray().Count);
        Assert.All(outfit["meshes"]![0]!["primitives"]!.AsArray(), p => Assert.Equal(names.Count, p!["targets"]!.AsArray().Count));
        Assert.Throws<EditException>(() => Glb.Export(game, "SK_CHR_NoSuchHair", folder));
    }

    // Exports a game mesh into a Seed project's Meshes folder under the name it should become.
    string Mesh(string folder, string from, string package)
    {
        var file = Path.Combine(folder, SeedProject.MeshesFolder, package["/Game/".Length..] + ".glb");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.Move(Glb.Export(fixture.Require(), from, Path.Combine(folder, "export")), file);
        return file;
    }

    [Fact]
    public void ANewMeshBorrowsFromTheGameMeshWhosePhysicsBonesItShares()
    {
        var game = fixture.Require();
        var folder = Project();
        Mesh(folder, "SK_CHR_HG002001", "/Game/ROD/CHR/Humans/HeadGear/HG001901/SK_CHR_HG001901");
        Mesh(folder, "SK_CHR_UM001001", "/Game/ROD/CHR/Humans/Costumes/Upper/UM001901/SK_CHR_UM001901");
        var meshes = SeedProject.Meshes(game, folder);

        var hair = meshes.Single(m => m.Package.EndsWith("HG001901"));
        Assert.Equal("/Game/ROD/CHR/Humans/HeadGear/HG002001/SK_CHR_HG002001", hair.Donor);
        Assert.Equal("/Game/ROD/CHR/Humans/Shared/HS_Male/SKEL_HS_Male", hair.Skeleton);
        Assert.Equal("/Game/ROD/CHR/Humans/HeadGear/HG002001/PPABP_CHR_HG002001", hair.PostProcess);
        var top = meshes.Single(m => m.Package.EndsWith("UM001901"));
        Assert.Equal("/Game/ROD/CHR/Humans/Costumes/Upper/UM001001/SK_CHR_UM001001", top.Donor);
        Assert.Null(top.Slots.Single(s => s.Name == "T_CHR_UM001001_cd").Material);
        Assert.Equal("MaterialInstanceConstant", top.Slots.Single(s => s.Name == "T_CHR_UM001001").Class);
    }

    [Fact]
    public void AMeshNeedsAKindToBorrowFromAndItsDonorsSlotNames()
    {
        var game = fixture.Require();
        var folder = Project();
        Mesh(folder, "SK_CHR_HG001001", "/Game/ROD/CHR/Humans/HeadGear/MyHair/SK_MyHair");
        Assert.Throws<EditException>(() => SeedProject.Meshes(game, folder));

        folder = Project();
        Mesh(folder, "SK_CHR_UM001001", "/Game/ROD/CHR/Humans/HeadGear/HG001901/SK_CHR_HG001901");
        var wrong = Assert.Throws<EditException>(() => SeedProject.Meshes(game, folder));
        Assert.Contains("T_CHR_UM001001", wrong.Message);
    }

    [Fact]
    public void ANewMeshsTexturesGiveItAMaterialOfItsOwn()
    {
        var game = fixture.Require();
        var folder = Project("ROD/CHR/Humans/HeadGear/HG001901/Textures/T_CHR_HG001901_M.png");
        Mesh(folder, "SK_CHR_HG001001", "/Game/ROD/CHR/Humans/HeadGear/HG001901/SK_CHR_HG001901");

        var texture = Assert.Single(SeedProject.Textures(game, folder));
        Assert.Equal("/Game/ROD/CHR/Humans/HeadGear/HG001001/Textures/T_CHR_HG001001_M", texture.Like);
        var slot = Assert.Single(Assert.Single(SeedProject.Meshes(game, folder)).Slots);
        Assert.Equal("/Game/ROD/CHR/Humans/HeadGear/HG001001/Materials/MI_CHR_HG001001_mat", slot.Material);
        Assert.Equal("/Game/ROD/CHR/Humans/HeadGear/HG001901/Materials/MI_CHR_HG001901_mat", slot.Own);
        // Only the redrawn texture moves; the shading texture stays the donor's.
        Assert.Equal(new Dictionary<string, string> { ["/Game/ROD/CHR/Humans/HeadGear/HG001001/Textures/T_CHR_HG001001_M"] = texture.Package }, slot.Swaps);
    }

    // Unpacks MorphData back into its plain bytes: archives of one block each, back to back.
    static byte[] Unpack(byte[] data)
    {
        var raw = new MemoryStream();
        for (var at = 0; at < data.Length;)
        {
            var (packed, size) = (BitConverter.ToInt64(data, at + 17), BitConverter.ToInt64(data, at + 25));
            var piece = new byte[size];
            CUE4Parse.Compression.OodleHelper.Instance!.Decompress(data.AsSpan(at + 49, (int)packed), piece);
            raw.Write(piece);
            at += 49 + (int)packed;
        }
        return raw.ToArray();
    }

    // The first morph's name and its first LOD's records, as bytes.
    static (string Name, byte[] Records) FirstMorph(byte[] raw)
    {
        var length = BitConverter.ToInt32(raw, 8);
        var name = System.Text.Encoding.ASCII.GetString(raw, 12, length - 1);
        var at = 12 + length + 4;
        var count = BitConverter.ToInt32(raw, at);
        return (name, raw[(at + 4)..(at + 4 + 28 * count)]);
    }

    [Fact]
    public void AnOutfitsMorphDataComesFromItsOwnMorphs()
    {
        var game = fixture.Require();
        const string Top = "/Game/ROD/CHR/Humans/Costumes/Upper/UM001001/SK_CHR_UM001001";
        var mine = Unpack(MorphData.Write(game.Load<USkeletalMesh>(AssetCopier.File(Top))));
        var theirs = Unpack(game.Load<UObject>(AssetCopier.File(Top + "_MorphData")).GetOrDefault<byte[]>("Data"));
        Assert.Equal(BitConverter.ToInt32(theirs, 4), BitConverter.ToInt32(mine, 4));
        Assert.Equal(mine.Length - 4, BitConverter.ToInt32(mine, 0));
        var (name, records) = FirstMorph(mine);
        Assert.Equal("BS_BOD_Chest", name);
        // Same vertices, same deltas give or take a hundredth of a millimetre: the cooked morphs we read from are packed
        // a touch coarser than the originals MorphTools kept.
        var expected = FirstMorph(theirs).Records;
        Assert.Equal(expected.Length, records.Length);
        for (var at = 0; at < records.Length; at += 28)
        {
            Assert.Equal(BitConverter.ToUInt32(expected, at + 24), BitConverter.ToUInt32(records, at + 24));
            for (var f = 0; f < 3; f++)
                Assert.InRange(BitConverter.ToSingle(records, at + 4 * f) - BitConverter.ToSingle(expected, at + 4 * f), -0.01f, 0.01f);
        }
    }
}
