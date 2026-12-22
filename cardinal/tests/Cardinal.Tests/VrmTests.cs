using System.Text;
using System.Text.Json.Nodes;
using Cardinal.Mods;
using Cardinal.Seed;

namespace Cardinal.Tests;

public class VrmTests
{
    // A .vrm is a glTF binary; these carry just the JSON the license check and the part list read.
    static string Model(JsonObject extensions, params string[] materials)
    {
        var gltf = new JsonObject
        {
            ["asset"] = new JsonObject { ["version"] = "2.0" },
            ["extensions"] = extensions,
            ["materials"] = new JsonArray(materials.Select(m => (JsonNode)new JsonObject { ["name"] = m }).ToArray()),
            ["meshes"] = new JsonArray(new JsonObject
            {
                ["name"] = "Body",
                ["primitives"] = new JsonArray(materials.Select((_, i) => (JsonNode)new JsonObject { ["material"] = i }).ToArray()),
            }),
        };
        var json = Encoding.UTF8.GetBytes(gltf.ToJsonString());
        var padded = (json.Length + 3) / 4 * 4;
        var file = Path.Combine(Path.GetTempPath(), "VrmTests-" + Guid.NewGuid().ToString("N") + ".vrm");
        using var w = new BinaryWriter(File.Create(file));
        w.Write(0x46546C67u); w.Write(2u); w.Write((uint)(20 + padded));
        w.Write((uint)padded); w.Write(0x4E4F534Au); w.Write(json); w.Write(Enumerable.Repeat((byte)' ', padded - json.Length).ToArray());
        return file;
    }

    static JsonObject One(JsonObject meta) => new() { ["VRMC_vrm"] = new JsonObject { ["meta"] = meta } };

    [Fact]
    public void AnOpenVrm1ModelCanBeSharedWithCredit()
    {
        var file = Model(One(new JsonObject
        {
            ["name"] = "Mei", ["authors"] = new JsonArray("Rin"), ["avatarPermission"] = "everyone", ["allowRedistribution"] = true,
            ["modification"] = "allowModificationRedistribution", ["creditNotation"] = "required", ["allowExcessivelyViolentUsage"] = true,
        }), "N00_000_00_HairBack_00_HAIR (Instance)", "N00_002_01_Tops_01_CLOTH (Instance)", "N00_000_00_FaceMouth_00_FACE (Instance)");
        var verdict = Vrm.Judge(Vrm.License(file));
        Assert.True(verdict.Shareable);
        Assert.Empty(verdict.Asks);
        Assert.Equal(["Mei by Rin"], verdict.Credits);
        Assert.Equal(["hair", "clothes", "face"], Vrm.Parts(file).Select(p => p.Kind));
    }

    [Fact]
    public void Vrm1LeftAtItsDefaultsStaysPersonal()
    {
        var verdict = Vrm.Judge(Vrm.License(Model(One(new JsonObject { ["name"] = "Quiet", ["authors"] = new JsonArray("Someone") }))));
        Assert.False(verdict.Shareable);
        Assert.Equal(2, verdict.Reasons.Count);
        Assert.Contains(verdict.Asks, a => a.Contains("confirm you made it"));
        Assert.Contains(verdict.Asks, a => a.Contains("violence"));
    }

    [Theory]
    [InlineData("CC0", true, 0)]
    [InlineData("CC_BY", true, 1)]
    [InlineData("CC_BY_ND", false, 1)]
    [InlineData("Redistribution_Prohibited", false, 0)]
    public void Vrm0LicensesDecideSharing(string license, bool shareable, int credits)
    {
        var meta = new JsonObject
        {
            ["title"] = "Old", ["author"] = "Kai", ["allowedUserName"] = "Everyone", ["violentUssageName"] = "Allow", ["licenseName"] = license,
        };
        var verdict = Vrm.Judge(Vrm.License(Model(new JsonObject { ["VRM"] = new JsonObject { ["meta"] = meta } })));
        Assert.Equal(shareable, verdict.Shareable);
        Assert.Equal(credits, verdict.Credits.Count);
        Assert.Empty(verdict.Asks);
    }

    [Fact]
    public void AModelWithoutMetaIsRefused() =>
        Assert.Throws<EditException>(() => Vrm.License(Model(new JsonObject())));

    [Collection("Game")]
    public class Hair(GameFixture fixture)
    {
        static string Seed()
        {
            var folder = Path.Combine(Path.GetTempPath(), "VrmTests-" + Guid.NewGuid().ToString("N"));
            SeedProject.Create(folder);
            return folder;
        }

        [Fact]
        public void AClosedLicenseNeedsPersonalAndAModelNeedsHair()
        {
            var game = fixture.Require();
            var closed = Model(One(new JsonObject { ["name"] = "Quiet", ["authors"] = new JsonArray("Someone") }), "N00_000_00_HairBack_00_HAIR");
            var refused = Assert.Throws<EditException>(() => VrmHair.Make(game, fixture.Settings, closed, Seed(), "SK_CHR_HG001902", "SK_CHR_HG001001", false));
            Assert.Contains("--personal", refused.Message);
            var bald = Model(One(new JsonObject
            {
                ["name"] = "Bald", ["authors"] = new JsonArray("Rin"), ["avatarPermission"] = "everyone", ["allowRedistribution"] = true,
                ["modification"] = "allowModificationRedistribution",
            }), "N00_002_01_Tops_01_CLOTH");
            Assert.Contains("no part", Assert.Throws<EditException>(() => VrmHair.Make(game, fixture.Settings, bald, Seed(), "SK_CHR_HG001902", "SK_CHR_HG001001", false)).Message);
        }
    }
}
