-- Aincrad's calendar: the real one with tree months. A date is one number, days since 1 January 1970, and
-- Cardinal's Errand keeps it in the game's own day counter, so every mod (and every co-op guest) reads the same day.
local Calendar = {}

---@class AincradDate
---@field number integer the day number itself, days since 1 January 1970
---@field year integer
---@field month integer 1 to 12; `Calendar.monthName` turns it into its tree
---@field day integer
---@field weekday integer 1 is Sunday
---@field season "winter"|"spring"|"summer"|"autumn"
---@field moon number 0 is a new moon, 0.5 a full one
---@field beta boolean true during the beta test, August 2022

-- Howard Hinnant's days_from_civil, so no os.time() and no time zone gets a say in what a date is.
---The day number of a date, for comparing and for adding days: `Calendar.dayOf(2022, 12, 24) + 7`.
---@param year integer
---@param month integer
---@param day integer
---@return integer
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

-- The day the front line reached each floor in the books (Progressive 1-9), then the clear of floor 75. Floors with
-- no date in between get an even share of the gap. 4 December is the first boss's fall, the day floor 2 opened.
local FLOOR_DAYS = {
    [1] = Calendar.LINK_START,
    [2] = Calendar.dayOf(2022, 12, 4),
    [3] = Calendar.dayOf(2022, 12, 14),
    [4] = Calendar.dayOf(2022, 12, 21),
    [5] = Calendar.dayOf(2022, 12, 28),
    [6] = Calendar.dayOf(2023, 1, 1),
    [7] = Calendar.dayOf(2023, 1, 5),
    [8] = Calendar.dayOf(2023, 1, 9),
    [76] = Calendar.dayOf(2024, 11, 7),
}

---Where a save that's already on this floor starts counting Aincrad days.
---@param floor integer
---@return integer
function Calendar.floorDay(floor)
    floor = math.min(floor, 76) -- the game was over by then (ﾟ∀ﾟ)
    if FLOOR_DAYS[floor] then
        return FLOOR_DAYS[floor]
    end
    local low, high = floor, floor
    repeat low = low - 1 until FLOOR_DAYS[low]
    repeat high = high + 1 until FLOOR_DAYS[high]
    return FLOOR_DAYS[low] + (FLOOR_DAYS[high] - FLOOR_DAYS[low]) * (floor - low) // (high - low)
end

-- Where a save keeps its calendar: two entries in its side story map, under names no story uses. The mode is REAL
-- (the date and hour on your PC) or AINCRAD (a day of its own that runs at the game's own clock speed, 40 times real
-- time, so 36 minutes a day, counted on from the saved day); no entry means not chosen yet.
Calendar.SAVE_MODE = "AincradCalendarMode"
Calendar.SAVE_DAY = "AincradCalendarDay"
Calendar.REAL = 1
Calendar.AINCRAD = 2
Calendar.DAY_SECONDS = 86400

-- Today again, in two more entries that the game's own story checks can read, so a line in a script can wait for
-- Christmas Eve with nothing but the game's own steps: the month and day as one number (1224) and the weekday (1 is
-- Sunday). Both mean "today" in either mode; a save that hasn't chosen has neither, so date-tied lines stay quiet.
Calendar.SAVE_DATE = "AincradCalendarDate"
Calendar.SAVE_WEEKDAY = "AincradCalendarWeekday"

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

---A month's tree: "Holly", or "ヒイラギ" with "ja", or "柊" with "kanji" for elves. Anything else gets English.
---@param month integer 1 to 12
---@param form? "en"|"ja"|"kanji"
---@return string
function Calendar.monthName(month, form)
    local names = MONTHS[month]
    return names[form] or names.en
end

---Everything about one day.
---@param number integer a day number, as `dayOf` and the game's day counter give it
---@return AincradDate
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

---"ja" when the game shows Japanese, "en" for everything else: the calendar has its words in those two.
---@return "ja"|"en"
function Calendar.language()
    local culture = StaticFindObject("/Script/Engine.Default__KismetInternationalizationLibrary"):GetCurrentCulture():ToString()
    return culture:sub(1, 2) == "ja" and "ja" or "en"
end

---"Cherry 22", or "サクラの月22日" in Japanese.
---@param date AincradDate
---@param form? "en"|"ja"|"kanji"
---@return string
function Calendar.format(date, form)
    local name = Calendar.monthName(date.month, form)
    if form == "ja" or form == "kanji" then
        return name .. "の月" .. date.day .. "日"
    end
    return name .. " " .. date.day
end

-- The game's own calls only ever raise a side story's step, so a lower value goes straight into both copies: the live
-- list and the save's. Write only the live one and the save's copy wins on the next load. ( ˘•ω•˘ )
local function store(state, name, value)
    local id = FName(name)
    if state:GetSubStoryProgress(id) <= value then
        state:K2_UpdateSubStoryProgress(id, value)
        return
    end
    state.SubStoryProgress:ForEach(function(_, entry)
        local info = entry:get()
        if info.ID:ToString() == name then
            info.Progress = value
        end
    end)
    local slot = FindFirstOf("RODGameInstance").CurrentCharacterSlotIndex
    FindFirstOf("RODSaveLoadSubsystem").CurrentSaveGame.CharacterSaveData[slot + 1].SubStoryProgress:ForEach(function(key, entry)
        if key:get():ToString() == name then
            entry:get().Progress = value
        end
    end)
end

---Writes today into the entries story checks read (`SAVE_DATE` and `SAVE_WEEKDAY`). For Cardinal's Errand only.
---@param state userdata the game state
---@param date AincradDate
function Calendar.mark(state, date)
    store(state, Calendar.SAVE_DATE, date.month * 100 + date.day)
    store(state, Calendar.SAVE_WEEKDAY, date.weekday)
end

---Sets the save's calendar: `REAL`, or `AINCRAD` counting on from `day`. For Cardinal's Errand and test tools only,
---on the host: every other mod reads the date and never sets it.
---@param mode integer `Calendar.REAL` or `Calendar.AINCRAD`
---@param day? integer where Aincrad days start; `startDay()` when left out
function Calendar.choose(mode, day)
    local state = FindFirstOf("RODGameState")
    store(state, Calendar.SAVE_MODE, mode)
    if mode == Calendar.AINCRAD then
        -- Errand moves the game's day over on its next look, a few seconds on, with the date lines and the notice.
        store(state, Calendar.SAVE_DAY, day or Calendar.startDay())
    end
end

---Where a save that has played a while starts counting Aincrad days: the day the books' front line reached its highest
---teleport gate, the beta's first day for a save that's only seen the beta, and Link Start for a brand-new one.
---@return integer
function Calendar.startDay()
    local slot = FindFirstOf("RODGameInstance").CurrentCharacterSlotIndex
    local highest, beta
    FindFirstOf("RODSaveLoadSubsystem").CurrentSaveGame.CharacterSaveData[slot + 1].ActivatedTerminalData:ForEach(function(_, entry)
        local terminal = entry:get()
        local floor = tonumber(terminal.LevelName:ToString():match("^PL_WL(%d+)_WP$"))
        if floor and terminal.bBeta then
            beta = true
        elseif floor and floor > (highest or 0) then
            highest = floor
        end
    end)
    return highest and Calendar.floorDay(highest) or beta and Calendar.BETA_START or Calendar.LINK_START
end

---Today in the running game, or nil while Cardinal's Errand hasn't set the day yet (the game's own counter starts
---near zero, nowhere close to 2022). Ask again after a load instead of keeping the answer: the day moves on.
---@return AincradDate?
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

---@class AincradEvent
---@field month? integer the first day's month, for a yearly event or a one-off with `year`
---@field day? integer the first day
---@field days? integer how many days it lasts, 1 when left out; it may run on past New Year
---@field year? integer only that year; every year when left out
---@field weekday? integer every week on this day instead, 1 is Sunday

-- Holidays every mod shares by name, so a second festival mod adds to Christmas Eve instead of declaring a rival one.
local events = {
    newYear = { month = 1, day = 1 },
    christmasEve = { month = 12, day = 24 }, -- the 24th of the month of Holly, canon
    linkStart = { month = 11, day = 6 },
    gameCleared = { month = 11, day = 7 },
}

---Declares an event of your own mod's, seen by your mod alone: every mod runs in a Lua of its own. The shared holidays
---are what every mod sees, so to join one just ask for it by name; declaring it again only changes it for your mod.
---@param name string
---@param event AincradEvent
function Calendar.event(name, event)
    events[name] = event
end

---Whether a day falls in an event, declared or not: `Calendar.during({ month = 12, day = 30, days = 4 }, today)`.
---@param event AincradEvent
---@param date AincradDate
---@return boolean
function Calendar.during(event, date)
    if event.weekday then
        return date.weekday == event.weekday
    end
    -- A yearly event that began last Holly can still be running this Pine.
    for year = event.year or date.year - 1, event.year or date.year do
        local first = Calendar.dayOf(year, event.month, event.day)
        if date.number >= first and date.number < first + (event.days or 1) then
            return true
        end
    end
    return false
end

---Whether an event is on: today when no date is given (false while the calendar has no day yet).
---@param name string
---@param date? AincradDate
---@return boolean
function Calendar.running(name, date)
    date = date or Calendar.today()
    return date ~= nil and events[name] ~= nil and Calendar.during(events[name], date)
end

---Every event on a day, today when none is given, in no particular order.
---@param date? AincradDate
---@return string[]
function Calendar.events(date)
    date = date or Calendar.today()
    local on = {}
    if date then
        for name, event in pairs(events) do
            if Calendar.during(event, date) then
                on[#on + 1] = name
            end
        end
    end
    return on
end

local watchers

---Calls `changed(today, why)` after every load (`why` is "load") and whenever the day turns ("day"), so date-tied
---content swaps over. It waits while a menu is open: a shop row vanishing mid-purchase is rude.
---One light check every 3 seconds, however many things a mod watches.
---@param changed fun(today: AincradDate, why: "load"|"day")
function Calendar.watch(changed)
    if watchers then
        watchers[#watchers + 1] = changed
        return
    end
    watchers = { changed }
    local seenState, seenDay
    LoopAsync(3000, function()
        ExecuteInGameThread(function()
            local today = Calendar.today()
            if not today then
                return
            end
            local ui = FindFirstOf("RODInGameUIManager")
            local menu = ui and ui:IsValid() and ui:GetCurrentMenuWidget()
            if menu and menu:IsValid() then
                return
            end
            -- By address: UE4SS hands out a new wrapper on every lookup, and two never compare equal.
            local state = FindFirstOf("RODGameState"):GetAddress()
            local why = state ~= seenState and "load" or today.number ~= seenDay and "day" or nil
            seenState, seenDay = state, today.number
            if why then
                for _, watcher in ipairs(watchers) do
                    watcher(today, why)
                end
            end
        end)
        return false
    end)
end

return Calendar
