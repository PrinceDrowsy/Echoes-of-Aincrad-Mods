using System.Windows;
using System.Windows.Controls;
using Cardinal.Mods;

namespace Cardinal;

/// <summary>
/// The game's shops and what they sell, to add goods to and take the mod's own back off. The caller makes the
/// changes, so every check happens in one place.
/// </summary>
public partial class ShopsWindow : Window
{
    // A line of a shop's goods: only the mod's own can go, so the game's say so.
    sealed record Good(string Item, string Label, bool Mine)
    {
        public override string ToString() => Mine ? Label : $"{Label}   (the game's)";
    }

    sealed record Listed(Shop Shop, string Label)
    {
        public override string ToString() => Label;
    }

    readonly Dictionary<string, string> labels;
    readonly Dictionary<int, List<string>> mine;
    readonly IReadOnlyList<Shop> shops;

    /// <summary>Every change, in order: the shop, the item, and whether it's sold there now or no longer.</summary>
    public IReadOnlyList<(int Shop, string Item, bool Sell)> Changes =>
        shops.SelectMany(shop => mine[shop.Number].Except(shop.Mine).Select(item => (shop.Number, item, true))
            .Concat(shop.Mine.Except(mine[shop.Number]).Select(item => (shop.Number, item, false)))).ToList();

    public ShopsWindow(IReadOnlyList<Shop> shops, IReadOnlyList<Choice> items)
    {
        InitializeComponent();
        this.shops = shops;
        labels = items.GroupBy(i => i.Value).ToDictionary(g => g.Key, g => g.First().Label);
        mine = shops.ToDictionary(s => s.Number, s => s.Mine.ToList());
        // A shop's number means nothing to anyone, so it reads as what it already sells.
        ShopList.ItemsSource = shops.Select(s => new Listed(s,
            $"Shop {s.Number}: {string.Join(", ", s.Goods.Take(3).Select(Name))}{(s.Goods.Count > 3 ? ", …" : "")}")).ToList();
        ItemBox.ItemsSource = items;
        ItemBox.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
        TextSearch.SetTextPath(ItemBox, nameof(Choice.Label));
        ShopList.SelectedIndex = 0;
    }

    string Label(string item) => labels.GetValueOrDefault(item, item);

    // Just the name, without the kind and number in brackets after it.
    string Name(string item) => Label(item) is var label && label.LastIndexOf(" (", StringComparison.Ordinal) is > 0 and var cut ? label[..cut] : Label(item);

    Shop? Picked => (ShopList.SelectedItem as Listed)?.Shop;

    void ShowGoods()
    {
        if (Picked is not { } shop)
            return;
        GoodsList.ItemsSource = shop.Goods.Select(item => new Good(item, Label(item), false))
            .Concat(mine[shop.Number].Select(item => new Good(item, Label(item), true))).ToList();
        UnsellButton.IsEnabled = false;
    }

    void ShopPicked(object sender, SelectionChangedEventArgs e) => ShowGoods();

    void GoodPicked(object sender, SelectionChangedEventArgs e) => UnsellButton.IsEnabled = GoodsList.SelectedItem is Good { Mine: true };

    void SellClicked(object sender, RoutedEventArgs e)
    {
        if (Picked is not { } shop)
            return;
        if (ItemBox.SelectedItem is not Choice item)
        {
            MessageBox.Show(this, $"\"{ItemBox.Text}\" isn't an item. Pick one from the list.", "Cardinal", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!mine[shop.Number].Contains(item.Value))
            mine[shop.Number].Add(item.Value);
        ShowGoods();
    }

    void UnsellClicked(object sender, RoutedEventArgs e)
    {
        if (Picked is { } shop && GoodsList.SelectedItem is Good { Mine: true } good)
            mine[shop.Number].Remove(good.Item);
        ShowGoods();
    }

    void ApplyClicked(object sender, RoutedEventArgs e) => DialogResult = true;
}
