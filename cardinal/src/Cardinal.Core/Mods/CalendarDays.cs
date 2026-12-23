using System.Globalization;

namespace Cardinal.Mods;

/// <summary>
/// When a line is said, by the Aincrad Calendar: on the days from First to Last, both as month and day in one number
/// (1224 is the 24th of Holly) and wrapping past New Year when Last is smaller, or every week on Weekday (1 is Sunday).
/// </summary>
public sealed record CalendarDays(int First, int Last, int? Weekday)
{
    /// <summary>The entries Cardinal's Errand keeps today in: month and day as one number, and the weekday.</summary>
    public const string DateEntry = "AincradCalendarDate", WeekdayEntry = "AincradCalendarWeekday";

    /// <summary>Holidays every mod shares by name, as shared/AincradCalendar.lua lists them: month, day, days.</summary>
    public static readonly IReadOnlyDictionary<string, (int Month, int Day, int Days)> Holidays = new Dictionary<string, (int, int, int)>
    {
        ["newYear"] = (1, 1, 1),
        ["christmasEve"] = (12, 24, 1),
        ["linkStart"] = (11, 6, 1),
        ["gameCleared"] = (11, 7, 1),
    };

    /// <summary>The tree months in English, Pine for January to Holly for December.</summary>
    public static readonly IReadOnlyList<string> Months =
        ["Pine", "Maple", "Acacia", "Cherry", "Oak", "Myrtle", "Willow", "Cinnamon", "Hazel", "Ash", "Cypress", "Holly"];

    static readonly string[] Weekdays = ["sunday", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday"];

    /// <summary>"Holly 24", from month and day in one number.</summary>
    public static string Name(int date) => $"{Months[date / 100 - 1]} {date % 100}";

    /// <summary>"Saturday", from 1 for Sunday to 7.</summary>
    public static string WeekdayName(int weekday) => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(Weekdays[weekday - 1]);

    /// <summary>
    /// Reads a shared holiday (christmasEve), a date as month-day (12-24), a few days from one (12-30+4) or a weekday
    /// (saturday). Throws EditException for anything else.
    /// </summary>
    public static CalendarDays Parse(string on)
    {
        var text = on.Trim();
        if (Array.FindIndex(Weekdays, w => w.Equals(text, StringComparison.OrdinalIgnoreCase)) is >= 0 and var weekday)
            return new CalendarDays(0, 0, weekday + 1);
        if (Holidays.TryGetValue(text, out var holiday))
            return Span(holiday.Month, holiday.Day, holiday.Days);
        var parts = text.Split('+');
        var date = parts[0].Split('-');
        if (parts.Length <= 2 && date.Length == 2
            && int.TryParse(date[0], CultureInfo.InvariantCulture, out var month) && month is >= 1 and <= 12
            && int.TryParse(date[1], CultureInfo.InvariantCulture, out var day) && day >= 1 && day <= DateTime.DaysInMonth(2024, month))
        {
            if (parts.Length == 1)
                return Span(month, day, 1);
            if (int.TryParse(parts[1], CultureInfo.InvariantCulture, out var days) && days is >= 1 and <= 365)
                return Span(month, day, days);
        }
        throw new EditException($"\"{on}\" isn't a day the calendar knows. Give a holiday ({string.Join(", ", Holidays.Keys)}), " +
                                "a date as month-day (12-24), a few days from one (12-30+4) or a weekday (saturday).");
    }

    /// <summary>
    /// The days as the calendar library writes an event, for Errand: { month = 12, day = 30, days = 4 }, or
    /// { weekday = 7 }. Lua, since that's what reads it.
    /// </summary>
    public string Lua()
    {
        if (Weekday is { } weekday)
            return $"{{ weekday = {weekday} }}";
        return $"{{ month = {First / 100}, day = {First % 100}, days = {Days} }}";
    }

    /// <summary>The days written the way Parse reads them, by a holiday's name where one matches: "christmasEve", "4-1+7".</summary>
    public string Text()
    {
        if (Weekday is { } weekday)
            return Weekdays[weekday - 1];
        if (Holidays.FirstOrDefault(h => Span(h.Value.Month, h.Value.Day, h.Value.Days) == this) is { Key: { } holiday })
            return holiday;
        return $"{First / 100}-{First % 100}" + (Days == 1 ? "" : $"+{Days}");
    }

    // How many days a span lasts, counted in a leap year as Span counts them.
    int Days => (new DateTime(Last < First ? 2025 : 2024, Last / 100, Last % 100, 0, 0, 0, DateTimeKind.Unspecified)
                 - new DateTime(2024, First / 100, First % 100, 0, 0, 0, DateTimeKind.Unspecified)).Days + 1;

    /// <summary>Whether a change, as the project file writes it, is only on some days.</summary>
    public static bool Dated(string change) => change.Contains("\"on\":", StringComparison.Ordinal);

    static CalendarDays Span(int month, int day, int days)
    {
        // Counted in a leap year: a span over Maple 29 is a day shorter in the other years, which beats losing the 29th.
        var last = new DateTime(2024, month, day, 0, 0, 0, DateTimeKind.Unspecified).AddDays(days - 1);
        return new CalendarDays(month * 100 + day, last.Month * 100 + last.Day, null);
    }
}
