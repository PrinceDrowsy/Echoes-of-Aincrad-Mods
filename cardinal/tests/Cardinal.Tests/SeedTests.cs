using Cardinal.Mods;
using Cardinal.Seed;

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
}
