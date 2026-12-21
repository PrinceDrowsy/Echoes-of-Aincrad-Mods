using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Cardinal.Tables;

namespace Cardinal.Mods;

/// <summary>
/// Numbers for mod items that only have names, picked on each player's PC. Every kind of item has a pool far from the
/// game's own numbers, and an item's number comes from its name and the other installed names alone, so the same mods
/// get the same numbers everywhere. Co-op sends items as bare numbers, so that's not optional. (｀・ω・´)
/// </summary>
public static partial class Hangers
{
    /// <summary>
    /// A kind's numbers, First to Last. Folded kinds find their model by the number's last four digits
    /// (AvatarParts_Mace_00044 for mace 44 and for mace 10044 alike), so no two of their numbers may share those.
    /// </summary>
    public sealed record Pool(string Kind, int First, int Last, bool Folded = false)
    {
        public int Size => Last - First + 1;
    }

    // Chosen once against 1.1.1 (official weapons stop at 99, outfit sets at 52 plus 99, usables at 74) and never
    // changed again: a moved pool would move every mod item in every save.
    static readonly Pool[] Pools =
    [
        .. new[] { "OneHandedSword", "Rapier", "Dagger", "Mace", "TwoHandedSword", "Axe", "Scimitar" }
            .Select(kind => new Pool($"{kind}WeaponItem", 1000, 9999, Folded: true)),
        new("ShieldItem", 1000, 9999, Folded: true),
        // Upper, Lower and Gloves share a set number (item = set × 1000 + 1), and names keep three digits of it.
        new("OutfitSet", 500, 999),
        new("UseItem", 10000, 59999),
        new("MaterialItem", 10000, 59999),
        new("KeyItem", 10000, 59999),
    ];

    /// <summary>The pool for a kind of item, or null when mod items can't be that kind.</summary>
    public static Pool? For(string kind) => Pools.FirstOrDefault(p => p.Kind == kind);

    /// <summary>
    /// A number in the pool for every name, avoiding the taken ones: the game's own and those of mods that picked
    /// their own. Names go in name order, each to its home slot or the next free one, so the input order never matters.
    /// Throws EditException when the pool is full or a name comes twice.
    /// </summary>
    public static IReadOnlyDictionary<string, int> Assign(Pool pool, IEnumerable<string> names, IEnumerable<int> taken)
    {
        var used = taken.ToHashSet();
        var models = pool.Folded ? used.Select(n => n % 10000).ToHashSet() : [];
        var numbers = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var name in names.Order(StringComparer.Ordinal))
        {
            if (numbers.ContainsKey(name))
                throw new EditException($"Two mods both add {name}. Each item's name has to be its own.");
            var home = (int)(Fnv(name) % (ulong)pool.Size);
            var number = Enumerable.Range(0, pool.Size).Select(i => pool.First + (home + i) % pool.Size)
                             .FirstOrDefault(n => !used.Contains(n) && !models.Contains(n % 10000), -1);
            if (number < 0)
                throw new EditException($"Every {pool.Kind} number for mod items is taken, so {name} can't have one.");
            numbers[name] = number;
            used.Add(number);
            models.Add(number % 10000);
        }
        return numbers;
    }

    /// <summary>
    /// A number for every mod item, each kind in its pool, around the numbers the game's tables hold as game shows
    /// them: unmodded when a modder checks a project, as the installed mods leave them at Patch.
    /// </summary>
    public static IReadOnlyDictionary<string, int> Numbers(Game game, IReadOnlyCollection<HangerItem> items)
    {
        if (items.FirstOrDefault(i => !Named(i.Name)) is { } odd)
            throw new EditException($"{odd.Name} can't name a mod item. Names look like author.mod:item, in lower case.");
        if (items.GroupBy(i => i.Name).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new EditException($"Two mods both add {twice.Key}. Each item's name has to be its own.");
        var sources = TableCatalog.Discover(game);
        var numbers = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var kind in items.GroupBy(i => i.Kind))
        {
            var pool = For(kind.Key) ?? throw new EditException($"{kind.First().Name} is a {kind.Key}, which mod items can't be.");
            foreach (var (name, number) in Assign(pool, kind.Select(i => i.Name), Taken(game, sources, kind.Key)))
                numbers[name] = number;
        }
        return numbers;
    }

    // Outfits share one set number between the three pieces, so a set is taken when any piece has it.
    static IEnumerable<int> Taken(Game game, IReadOnlyList<TableSource> sources, string kind) =>
        (kind == "OutfitSet" ? ["UpperItem", "LowerItem", "GloveItem"] : new[] { kind })
            .SelectMany(table => sources.First(s => s.Id == "Items/" + table).Load(game).Rows)
            .Select(row => int.TryParse(row.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : -1)
            .Where(n => n >= 0)
            .Select(n => kind == "OutfitSet" ? n / 1000 : n);

    /// <summary>
    /// The project in two: the changes that name a mod item, which wait for Patch to know the numbers, with the mod
    /// items they name; and the rest, which builds now. Named is null when nothing names a mod item.
    /// </summary>
    public static (ModProject? Named, ModProject Plain) Split(ModProject project)
    {
        var (named, plain) = project.Split(text => Token().IsMatch(text));
        named.Hangers = [.. project.Hangers];
        plain.Hangers = [];
        return named.Hangers.Count == 0 ? (null, plain) : (named, plain);
    }

    /// <summary>The project numbered as it would be on this game alone, for checking it before any player patches.</summary>
    public static ModProject Provisional(Game game, ModProject project) =>
        project.Hangers.Count == 0 ? project : Resolve(project, Numbers(game, project.Hangers));

    /// <summary>Whether a name has the shape every hanger name needs: author.mod:key, lower case.</summary>
    public static bool Named(string name) => NameShape().IsMatch(name);

    /// <summary>The hanger names a project writes anywhere in its changes, as {@name} or {@name:000}.</summary>
    public static IReadOnlySet<string> Used(ModProject project)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        project.Rewritten(text =>
        {
            foreach (Match m in Token().Matches(text))
                used.Add(m.Groups["name"].Value);
            return text;
        });
        return used;
    }

    /// <summary>
    /// The project with every {@name} turned into its number, padded where the token says so ({@name:00000} for
    /// AvatarParts_Mace_09500). Throws EditException for a name with no number, so nothing builds half-numbered.
    /// </summary>
    public static ModProject Resolve(ModProject project, IReadOnlyDictionary<string, int> numbers) =>
        project.Rewritten(text => Token().Replace(text, m => numbers.TryGetValue(m.Groups["name"].Value, out var number)
            ? number.ToString(m.Groups["pad"].Success ? m.Groups["pad"].Value : "0", CultureInfo.InvariantCulture)
            : throw new EditException($"{project.Name} uses the mod item {m.Groups["name"].Value}, which no installed mod adds.")));

    [GeneratedRegex(@"^[a-z0-9][a-z0-9_.\-]*:[a-z0-9_]+$")]
    private static partial Regex NameShape();

    [GeneratedRegex(@"\{@(?<name>[a-z0-9][a-z0-9_.\-]*:[a-z0-9_]+)(?::(?<pad>0+))?\}")]
    private static partial Regex Token();

    /// <summary>FNV-1a, 64-bit, over the name's UTF-8 bytes. Fixed forever: saves hold the numbers it picks.</summary>
    public static ulong Fnv(string name)
    {
        var hash = 0xcbf29ce484222325;
        foreach (var b in Encoding.UTF8.GetBytes(name))
            hash = (hash ^ b) * 0x100000001b3;
        return hash;
    }
}
