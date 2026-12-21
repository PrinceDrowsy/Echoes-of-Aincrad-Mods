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
