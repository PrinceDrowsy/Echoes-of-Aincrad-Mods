using Cardinal.Mods;

namespace Cardinal.Tests;

public class HangerTests
{
    // Published FNV-1a 64 test vectors. If these ever change, every mod item in every save moves.
    [Theory]
    [InlineData("", 0xcbf29ce484222325)]
    [InlineData("a", 0xaf63dc4c8601ec8c)]
    [InlineData("foobar", 0x85944171f73967e8)]
    public void TheHashNeverChanges(string name, ulong hash) => Assert.Equal(hash, Hangers.Fnv(name));

    [Fact]
    public void TheSameModsGetTheSameNumbersInAnyOrder()
    {
        var pool = Hangers.For("MaceWeaponItem")!;
        var names = Enumerable.Range(0, 40).Select(i => $"someone.mod{i % 3}:mace_{i}").ToList();
        var taken = new[] { 1, 2, 44, 50, 51 };
        var first = Hangers.Assign(pool, names, taken);
        var shuffled = Hangers.Assign(pool, names.AsEnumerable().Reverse().OrderBy(n => n.Length), taken.Reverse());
        Assert.Equal(first.OrderBy(p => p.Key), shuffled.OrderBy(p => p.Key));
        Assert.All(first.Values, n => Assert.InRange(n, pool.First, pool.Last));
        Assert.Equal(first.Count, first.Values.Distinct().Count());
    }

    [Fact]
    public void AWeaponNeverSharesAModelNameWithAnother()
    {
        // 11000 and 11001 load the models of 1000 and 1001, so a weapon there would wear someone else's look.
        var pool = new Hangers.Pool("Test", 1000, 1003, Folded: true);
        var numbers = Hangers.Assign(pool, ["a:one", "a:two"], [11000, 11001]);
        Assert.Equal([1002, 1003], numbers.Values.Order());
    }

    [Fact]
    public void ACollisionMovesOnlyTheLaterName()
    {
        var pool = new Hangers.Pool("Test", 0, 9);
        var alone = Hangers.Assign(pool, ["a:first"], []);
        var home = alone["a:first"];
        // Another name with the same home slot comes later in name order, so it's the one that moves.
        var twin = Enumerable.Range(0, 1000).Select(i => $"z:{i}").First(n => (int)(Hangers.Fnv(n) % 10) == home);
        var both = Hangers.Assign(pool, [twin, "a:first"], []);
        Assert.Equal(home, both["a:first"]);
        Assert.Equal((home + 1) % 10, both[twin]);
    }

    [Fact]
    public void AFullPoolOrATwiceClaimedNameSaysSo()
    {
        var pool = new Hangers.Pool("Test", 0, 1);
        Assert.Contains("taken", Assert.Throws<EditException>(() => Hangers.Assign(pool, ["a:1", "a:2"], [0])).Message);
        Assert.Contains("both add", Assert.Throws<EditException>(() => Hangers.Assign(pool, ["a:1", "a:1"], [])).Message);
    }

    [Fact]
    public void NamesTurnIntoNumbersWhereverTheProjectWritesThem()
    {
        var project = new ModProject { Name = "Frost" };
        project.Hangers.Add(new HangerItem("someone.frost:mace", "MaceWeaponItem"));
        project.Hangers.Add(new HangerItem("someone.frost:coat", "OutfitSet"));
        project.SetRow(new RowAddition("Items/MaceWeaponItem", "{@someone.frost:mace}", "2", new() { ["ID"] = "{@someone.frost:mace}" }));
        project.SetRow(new RowAddition("Items/UpperItem", "{@someone.frost:coat}001", "1001", []));
        project.SetAsset(new AssetCopy("/Game/A/AvatarParts_Mace_00002", "/Game/A/AvatarParts_Mace_{@someone.frost:mace:00000}"));
        project.SetListEntry(new ListEntry("Items/MaceWeaponRecipe", "{@someone.frost:mace}", "RecipeItems", 0,
            new() { ["ItemId"] = "{@someone.frost:mace}" }));
        Assert.Equal(["someone.frost:coat", "someone.frost:mace"], Hangers.Used(project).Order());

        var numbered = Hangers.Resolve(project, new Dictionary<string, int> { ["someone.frost:mace"] = 9500, ["someone.frost:coat"] = 512 });
        Assert.Equal(["512001", "9500"], numbered.AddedRows.Select(r => r.Key).Order());
        Assert.Equal("9500", numbered.AddedRows.Single(r => r.Key == "9500").Fields["ID"]);
        Assert.Equal("/Game/A/AvatarParts_Mace_09500", Assert.Single(numbered.AddedAssets).Package);
        Assert.Equal("9500", Assert.Single(numbered.AddedListEntries).Fields["ItemId"]);
        // The project itself keeps its names, so it builds anew on the next PC.
        Assert.Equal("{@someone.frost:mace}", project.AddedRows.Single(r => r.Table == "Items/MaceWeaponItem").Key);

        var missing = Assert.Throws<EditException>(() => Hangers.Resolve(project, new Dictionary<string, int> { ["someone.frost:mace"] = 9500 }));
        Assert.Contains("someone.frost:coat", missing.Message);
    }

    [Theory]
    [InlineData("someone.frost:mace", true)]
    [InlineData("vanitax76.miku:frost_maid", true)]
    [InlineData("Someone.Frost:Mace", false)]
    [InlineData("frost", false)]
    [InlineData("a:b:c", false)]
    public void HangerNamesHaveOneShape(string name, bool named) => Assert.Equal(named, Hangers.Named(name));

    [Fact]
    public void EveryPoolStaysClearOfTheGamesNumbers()
    {
        // From the 1.1.1 survey: weapons and shields stop at 99, outfit sets at 99, usables at 74.
        foreach (var kind in new[] { "MaceWeaponItem", "ScimitarWeaponItem", "ShieldItem" })
            Assert.True(Hangers.For(kind)!.First > 99);
        Assert.True(Hangers.For("OutfitSet")!.First > 99 && Hangers.For("OutfitSet")!.Last < 1000);
        Assert.True(Hangers.For("UseItem")!.Last < 65536);
        Assert.Null(Hangers.For("FoodItem"));
    }
}
