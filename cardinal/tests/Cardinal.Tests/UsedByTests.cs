using Cardinal.Scripts;
using Cardinal.Tables;

namespace Cardinal.Tests;

// Uses checked here are from game version 1.0.6; an update that moves them fails these on purpose.
[Collection("Game")]
public class UsedByTests(GameFixture fixture)
{
    [Fact]
    public void FindsWhatRefersToItemsAndValues()
    {
        var game = fixture.Require();
        var tables = TableCatalog.Discover(game)
            .Where(s => s.Group == "Items" || s.Id is "Other/DT_PartnerList" or "Other/DT_ItemLotTable").ToList();
        var scripts = Script.List(game).Where(s => s.Name == "Flow_QST_Main_0011").ToList();
        var index = UsedBy.Build(game, tables, scripts);

        var maces = tables.Single(s => s.Id == "Items/MaceWeaponItem");
        var bronzeRod = maces.Load(game).Rows.Single(r => r.Key == "2");
        Assert.Equal("ItemCategory_Mace", UsedBy.Category(game, maces, bronzeRod));
        var uses = index.Row(game, maces, bronzeRod).Select(u => $"{u.Place} {u.Row} {u.Field}").ToList();
        Assert.Contains("Items/MaceWeaponRecipe 2 ItemData.ItemId", uses);
        Assert.Contains("Other/DT_PartnerList LSB WeaponID", uses);
        Assert.Contains("Other/DT_ItemLotTable Weapon_01 ItemLotParams[3].Item.ItemId", uses);

        var recipes = tables.Single(s => s.Id == "Items/MaceWeaponRecipe");
        Assert.Equal("ItemCategory_MaceRecipe", UsedBy.Category(game, recipes, recipes.Load(game).Rows.Single(r => r.Key == "2")));
        Assert.Null(UsedBy.Category(game, tables.Single(s => s.Id == "Other/DT_PartnerList"), bronzeRod));

        Assert.Contains(index.Item("ItemCategory_KeyItem", 39),
            u => u is { Place: "Quest/Main/Flow_QST_Main_0011", Field: "Item.ItemId", Note: "RemoveItem" });
        Assert.Contains(index.Value("lsb"), u => u is { Place: "Other/DT_PartnerList", Row: "LSB", Field: "ID" });
        Assert.All(index.Value("/Game/ROD/DataAssets/Items/Textures/T_Item_Recipe_WMA1.T_Item_Recipe_WMA1"),
            u => Assert.Equal("ThumbnailTexture.AssetPathName", u.Field));
        Assert.Contains(index.Value("/Game/ROD/DataAssets/Items/Textures/T_Item_Recipe_WMA1"),
            u => u is { Place: "Items/MaceWeaponRecipe", Row: "2" });
        Assert.Empty(index.Value("None"));
    }
}
