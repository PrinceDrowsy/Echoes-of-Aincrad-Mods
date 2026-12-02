using System.Globalization;
using Cardinal.Tables;
using Newtonsoft.Json.Linq;
using UAssetAPI.Unversioned;

namespace Cardinal.Mods;

/// <summary>Turns a project's value rules into the edits they make to the game as it is now.</summary>
public static class ValueRules
{
    public sealed record Expanded(ValueRule Rule, ModEdit Edit);

    /// <summary>
    /// An edit for every value each rule changes, problems with values a rule can't change, and the rules that match
    /// no row. A value the project edits by hand is left to that edit, and a value two rules match goes to the first, as
    /// listed. Rows that don't store the field, because it's at its default, are passed over, as edits can't reach them.
    /// </summary>
    public static (List<Expanded> Edits, List<(ValueRule Rule, string Problem)> Problems, List<ValueRule> Unmatched) Expand(
        Game game, IReadOnlyDictionary<string, TableSource> sources, ModProject project)
    {
        var edits = new List<Expanded>();
        var problems = new List<(ValueRule, string)>();
        var unmatched = new List<ValueRule>();
        var taken = project.Edits.Select(e => (e.Table, e.Row, e.Field)).ToHashSet();
        foreach (var group in project.ValueRules.GroupBy(r => r.Table))
        {
            if (sources.TryGetValue(group.Key, out var source))
                Apply(source.Load(game), group, taken, edits, problems, unmatched);
            else
                problems.AddRange(group.Select(r => (r, "no such table.")));
        }
        return (edits, problems, unmatched);
    }

    /// <summary>The values the project's rules change in one table, as loaded, for showing them; Expand checks them.</summary>
    public static IReadOnlyList<ModEdit> Edits(Table table, string tableId, ModProject project)
    {
        var edits = new List<Expanded>();
        Apply(table, project.ValueRules.Where(r => r.Table == tableId),
            project.Edits.Select(e => (e.Table, e.Row, e.Field)).ToHashSet(), edits, [], []);
        return edits.Select(e => e.Edit).ToList();
    }

    static void Apply(Table table, IEnumerable<ValueRule> rules, HashSet<(string, string, string)> taken, List<Expanded> edits,
        List<(ValueRule, string)> problems, List<ValueRule> unmatched)
    {
        foreach (var rule in rules)
        {
            var matched = false;
            for (var i = 0; i < table.Rows.Count; i++)
            {
                if (!(rule.Where ?? []).All(w => Same(table.Field(i, w.Key), w.Value)))
                    continue;
                matched = true;
                var key = table.Rows[i].Key;
                if (table.Field(i, rule.Field) is not JValue original || !taken.Add((rule.Table, key, rule.Field)))
                    continue;
                if (Value(rule, original) is not { } value)
                    problems.Add((rule, $"row {key}'s {rule.Field} is {Table.Cell(original)}, which isn't a number."));
                else if (!ModEdit.Same(value, Table.Cell(original)))
                    edits.Add(new Expanded(rule, new ModEdit(rule.Table, key, rule.Field, value, Table.Cell(original))));
            }
            if (!matched)
                unmatched.Add(rule);
        }
    }

    /// <summary>
    /// A rule from a change written the usual ways: x1.2 or *1.2 to multiply, +5 or -5 to add, -20% or +10% to scale
    /// by a percentage, and =3 to set a value.
    /// </summary>
    public static ValueRule Parse(string table, string field, Dictionary<string, string>? where, string change)
    {
        var text = change.Trim();
        double Number(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)
            ? n
            : throw new EditException($"{change} isn't a change Cardinal can read. Write x1.2 to multiply, +5 or -5 to add, -20% for a percentage, or =3 to set a value.");
        if (text.StartsWith('='))
            return new ValueRule(table, field, where, null, null, text[1..].Trim());
        if (text.EndsWith('%'))
            return new ValueRule(table, field, where, 1 + Number(text[..^1]) / 100, null, null);
        if (text.StartsWith('x') || text.StartsWith('X') || text.StartsWith('*'))
            return new ValueRule(table, field, where, Number(text[1..]), null, null);
        return new ValueRule(table, field, where, null, Number(text), null);
    }

    /// <summary>
    /// Checks a rule against the game before it goes in the project, as edits are checked when they're made, and returns
    /// how many values it would change. Throws EditException when it can't be made.
    /// </summary>
    public static int Check(Game game, Settings settings, IReadOnlyDictionary<string, TableSource> sources, ModProject project, ValueRule rule)
    {
        if (!sources.TryGetValue(rule.Table, out var source))
            throw new EditException($"No table named {rule.Table}.");
        var target = source.Target ?? throw new EditException($"{source.Id} is read-only.");
        var (edits, problems, unmatched) = Expand(game, sources, new ModProject { Edits = project.Edits, ValueRules = [rule] });
        if (unmatched.Count > 0)
            throw new EditException($"No row of {rule.Table} has " + string.Join(" and ", (rule.Where ?? []).Select(w => $"{w.Key} {w.Value}")) + ".");
        if (problems.Count > 0)
            throw new EditException(char.ToUpperInvariant(problems[0].Problem[0]) + problems[0].Problem[1..]
                                    + (problems.Count > 1 ? $" ({problems.Count - 1} more like it)" : ""));
        var asset = EditableAsset.Load(settings, new Usmap(settings.MappingsFile!), target.File);
        foreach (var (_, edit) in edits)
            if (asset.Check(target, edit) is { } problem)
                throw new EditException($"Row {edit.Row}: {problem}");
        return edits.Count;
    }

    // Whole numbers stay whole, since the game reads them as integers.
    static string? Value(ValueRule rule, JValue original)
    {
        if (rule.Set is not null)
            return rule.Set;
        if (original.Type is not (JTokenType.Integer or JTokenType.Float))
            return null;
        var result = (double)original * (rule.Multiply ?? 1) + (rule.Add ?? 0);
        return original.Type == JTokenType.Integer
            ? ((long)Math.Round(result, MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture)
            : result.ToString(CultureInfo.InvariantCulture);
    }

    // Enum values match with or without their type, as in edits: Slash or EStrikeType::Slash.
    static bool Same(JToken? value, string wanted) =>
        value is JValue v && Table.Cell(v) is var cell
        && (ModEdit.Same(wanted, cell) || cell.EndsWith("::" + wanted, StringComparison.OrdinalIgnoreCase)
            || cell.Equals(wanted, StringComparison.OrdinalIgnoreCase));
}
