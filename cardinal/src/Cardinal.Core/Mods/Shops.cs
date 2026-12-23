using System.Globalization;
using Cardinal.Tables;
using Newtonsoft.Json.Linq;

namespace Cardinal.Mods;

/// <summary>
/// One of the game's shops: its number in the shop list and what it sells, by the category and number the game points
/// at each item by, as in "ItemCategory_Cost 48". Mine are the ones the project adds, and On the days some of those
/// are only sold on, by item.
/// </summary>
public sealed record Shop(int Number, IReadOnlyList<string> Goods, IReadOnlyList<string> Mine, IReadOnlyDictionary<string, string> On);

/// <summary>
/// The game's shops, all in one row of DT_ShopItemList: a map of shop number to the items it sells. A mod adds goods
/// to the end of a shop's list, so the game's own stay put; an item with a name gets its number at Patch, like everywhere.
/// </summary>
public static class Shops
{
    const string Table = "Items/DT_ShopItemList", Row = "Shop";

    static string List(int shop) => $"ShopList[{shop}].Items";

    /// <summary>Every shop, with the project's own goods after the game's.</summary>
    public static IReadOnlyList<Shop> Read(Game game, ModProject project)
    {
        var table = TableCatalog.Discover(game).Single(s => s.Id == Table).Load(game);
        var row = table.Rows.ToList().FindIndex(r => r.Key == Row);
        return ((JArray?)table.Field(row, "ShopList") ?? [])
            .Select(shop => int.Parse((string)shop["Key"]!, CultureInfo.InvariantCulture))
            .Select(number => new Shop(number,
                ((JArray?)table.Field(row, List(number)) ?? []).Select(Item).ToList(),
                project.AddedListEntries.Where(e => Of(e, number)).Select(Good).ToList(),
                project.AddedListEntries.Where(e => Of(e, number) && e.On is not null).ToDictionary(Good, e => e.On!)))
            .ToList();
    }

    /// <summary>
    /// Has a shop sell an item, after the game's own goods, every day or only on some days of the Aincrad Calendar
    /// (CalendarDays.Parse). Selling it again changes its days. Throws EditException when the shop or the days don't exist.
    /// </summary>
    public static void Sell(Game game, Settings settings, ModProject project, int shop, string item, string? on = null)
    {
        if (on is not null)
            CalendarDays.Parse(on);
        if (Read(game, project).All(s => s.Number != shop))
            throw new EditException($"There's no shop {shop}. The game's shops are numbered {string.Join(", ", Read(game, project).Select(s => s.Number))}.");
        var cut = item.IndexOf(' ');
        var entry = new ListEntry(Table, Row, List(shop), 0, new() { ["Category"] = item[..cut], ["ItemId"] = item[(cut + 1)..] }) { On = on };
        var target = TableCatalog.Discover(game).Single(s => s.Id == Table).Target!;
        // A named item's number only comes at Patch, so the check sees it numbered the way this game alone would.
        var probe = new ModProject { Name = project.Name, Hangers = [.. project.Hangers] };
        probe.SetListEntry(entry);
        if (EditableAsset.Load(settings, new UAssetAPI.Unversioned.Usmap(settings.MappingsFile!), target.File).Check(target, Hangers.Provisional(game, probe).AddedListEntries[0]) is { } problem)
            throw new EditException(problem);
        project.RemoveListEntry(entry.Label);
        project.SetListEntry(entry);
    }

    /// <summary>Stops a shop selling an item the project added to it. The game's own goods stay.</summary>
    public static bool Unsell(ModProject project, int shop, string item) =>
        project.AddedListEntries.FirstOrDefault(e => Of(e, shop) && Good(e) == item) is { } entry
        && project.RemoveListEntry(entry.Label);

    static bool Of(ListEntry entry, int shop) => entry.Table == Table && entry.Row == Row && entry.List == List(shop);

    static string Good(ListEntry entry) => $"{entry.Fields["Category"]} {entry.Fields["ItemId"]}";

    static string Item(JToken item) => $"{((string?)item["Category"])?.Split("::")[^1]} {item["ItemId"]}";
}
