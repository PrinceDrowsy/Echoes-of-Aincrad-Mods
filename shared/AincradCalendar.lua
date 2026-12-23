-- Aincrad's calendar: the real one with tree months. A date is one number, days since 1 January 1970, and
-- Cardinal's Errand keeps it in the game's own day counter, so every mod (and every co-op guest) reads the same day.
local Calendar = {}

-- Howard Hinnant's days_from_civil, so no os.time() and no time zone gets a say in what a date is.
function Calendar.dayOf(year, month, day)
    if month <= 2 then
        year = year - 1
    end
    local era = year // 400
    local yoe = year - era * 400
    local doy = (153 * ((month + 9) % 12) + 2) // 5 + day - 1
    local doe = yoe * 365 + yoe // 4 - yoe // 100 + doy
    return era * 146097 + doe - 719468
end

Calendar.BETA_START = Calendar.dayOf(2022, 8, 1)
Calendar.BETA_END = Calendar.dayOf(2022, 8, 31)
Calendar.LINK_START = Calendar.dayOf(2022, 11, 6)

-- Where a save keeps its calendar: two entries in its side story map, under names no story uses. The mode is REAL
-- (the date on your PC) or AINCRAD (the game's own days, counted from the saved day); no entry means not chosen yet.
Calendar.SAVE_MODE = "AincradCalendarMode"
Calendar.SAVE_DAY = "AincradCalendarDay"
Calendar.REAL = 1
Calendar.AINCRAD = 2

-- Japanese is katakana, the way players and townsfolk write it; elves use the kanji. English is the fallback.
local MONTHS = {
    { en = "Pine", ja = "マツ", kanji = "松" },
    { en = "Plum", ja = "ウメ", kanji = "梅" },
    { en = "Acacia", ja = "アカシア", kanji = "金合歓" },
    { en = "Cherry", ja = "サクラ", kanji = "桜" },
    { en = "Oak", ja = "カシワ", kanji = "柏" },
    { en = "Myrtle", ja = "ギンバイカ", kanji = "銀梅花" },
    { en = "Willow", ja = "ヤナギ", kanji = "柳" },
    { en = "Cinnamon", ja = "ニッケイ", kanji = "肉桂" },
    { en = "Hazel", ja = "ハシバミ", kanji = "榛" },
    { en = "Ash", ja = "トネリコ", kanji = "梣" },
    { en = "Cypress", ja = "イトスギ", kanji = "糸杉" },
    { en = "Holly", ja = "ヒイラギ", kanji = "柊" },
}

local SEASONS = { "winter", "winter", "spring", "spring", "spring", "summer",
    "summer", "summer", "autumn", "autumn", "autumn", "winter" }

-- A new moon everyone agrees on (6 January 2000, 18:14 UTC) plus the mean synodic month.
-- Good to about a day, which is all a werewolf quest needs.
local NEW_MOON = 10962.76
local LUNATION = 29.530588853

-- "en", "ja" or "kanji"; anything else gets English.
function Calendar.monthName(month, form)
    local names = MONTHS[month]
    return names[form] or names.en
end

function Calendar.date(number)
    local z = number + 719468
    local era = z // 146097
    local doe = z - era * 146097
    local yoe = (doe - doe // 1460 + doe // 36524 - doe // 146096) // 365
    local doy = doe - (365 * yoe + yoe // 4 - yoe // 100)
    local mp = (5 * doy + 2) // 153
    local month = mp < 10 and mp + 3 or mp - 9
    local year = yoe + era * 400 + (month <= 2 and 1 or 0)
    return {
        number = number,
        year = year,
        month = month,
        day = doy - (153 * mp + 2) // 5 + 1,
        weekday = (number + 4) % 7 + 1, -- 1 is Sunday; 1 January 1970 was a Thursday
        season = SEASONS[month],
        moon = ((number + 0.5 - NEW_MOON) % LUNATION) / LUNATION, -- 0 new, 0.5 full
        beta = number >= Calendar.BETA_START and number <= Calendar.BETA_END,
    }
end

-- "Cherry 22", or "サクラの月22日" in Japanese.
function Calendar.format(date, form)
    local name = Calendar.monthName(date.month, form)
    if form == "ja" or form == "kanji" then
        return name .. "の月" .. date.day .. "日"
    end
    return name .. " " .. date.day
end

-- Today in the running game, or nil while Cardinal's Errand hasn't set the day yet (the game's own counter starts
-- near zero, nowhere close to 2022).
function Calendar.today()
    local state = FindFirstOf("RODGameState")
    if not (state and state:IsValid()) then
        return nil
    end
    local number = state.RODWorldTimeDay
    if number < Calendar.BETA_START then
        return nil
    end
    return Calendar.date(number)
end

return Calendar
