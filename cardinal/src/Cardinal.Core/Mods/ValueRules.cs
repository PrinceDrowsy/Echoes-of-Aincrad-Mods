using System.Globalization;
using Cardinal.Tables;
using Newtonsoft.Json.Linq;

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
            if (!sources.TryGetValue(group.Key, out var source))
            {
                problems.AddRange(group.Select(r => (r, "no such table.")));
                continue;
            }
            var table = source.Load(game);
            foreach (var rule in group)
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
        return (edits, problems, unmatched);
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
