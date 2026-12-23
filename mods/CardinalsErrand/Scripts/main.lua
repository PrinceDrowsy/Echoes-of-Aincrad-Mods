-- Starts the side stories that mods add, so their NPCs can be talked to. The game only starts a side story from a
-- main story scene, and a save that's already past that scene would never meet a modded NPC at all.
-- Side stories numbered from 90000 are the mods' own: each one still unstarted when a save loads begins at its
-- first step, the same way a main story scene would start it.
-- It also keeps Aincrad's calendar (see AincradCalendar.lua) and saves in step with named items (see hangers.lua).
local Foundation = require("AincradFoundation")
local Calendar = require("AincradCalendar")
local Menus = require("AincradMenus")
local Save = require("AincradSave")
local Hangers = require("hangers")
local mod = Foundation.new("CardinalsErrand")
Hangers.start(mod.log)

local FIRST_ID = 90000
-- Patch's list of entries only on some days, from every installed mod, beside this mod's Scripts folder.
local DATED = debug.getinfo(1, "S").source:gsub("^@", ""):gsub("[^/\\]+[/\\][^/\\]+$", "") .. "dated.lua"
local CHECK_MS = 3000
local STORIES = "/Game/ROD/DataAssets/Story/Sub/DA_SubStoryManage.DA_SubStoryManage"

-- The game keeps side story entries it has no story for, the same way it keeps a removed mod's stories.
local MODE = FName(Calendar.SAVE_MODE)
local SAVED_DAY = FName(Calendar.SAVE_DAY)

local firstSteps -- story id -> its first step's progress, read once a session
-- Game states are kept by address: UE4SS hands out a new wrapper on every lookup, and two never compare equal.
local settled -- the game state every modded story was already running in, so they rest until a save loads
-- The calendar's clock: the game state and mode it runs in, the time of day it last wrote, and when. held means a
-- story scene set the time and real dates leave it be until the next load.
local clock = {}
local dated -- the entries Patch listed in dated.lua
local placed -- whether the chest's calendar row is in, which waits for a world so it's in the game's own language
local asked -- the game state the calendar question was put in, so it's asked once a load

-- The question and the date line, in the two languages the calendar speaks.
local WORDS = {
    en = {
        question = "Which calendar should this save follow?\n<GMYellow>Real dates</> follow your PC's date and clock. "
            .. "On <GMYellow>Aincrad days</>, a day goes by in 36 minutes.",
        options = { "Real dates", "Aincrad days" },
        today = "Today is <GMYellow>%s</> in Aincrad.",
        row = "Calendar",
        caption = "How this save's dates run",
        switch = "This save follows <GMYellow>%s</>.\nSwitch to <GMYellow>%s</>? The date jumps to match.",
        modes = { "real dates", "Aincrad days" },
        choices = { "Switch", "Keep it" },
        guest = "In co-op, everyone follows the host's calendar.",
    },
    ja = {
        question = "このセーブデータの暦を選んでください。\n<GMYellow>現実の日付</>はPCの日付と時計どおりに、"
            .. "<GMYellow>ゲーム内の日付</>は1日36分で進みます。",
        options = { "現実の日付", "ゲーム内の日付" },
        today = "今日のアインクラッドは<GMYellow>%s</>。",
        row = "暦",
        caption = "このセーブデータの日付の進み方",
        switch = "このセーブデータは<GMYellow>%s</>で進んでいます。\n<GMYellow>%s</>に切り替えますか？ 日付もそれに合わせて変わります。",
        modes = { "現実の日付", "ゲーム内の日付" },
        choices = { "切り替える", "このままにする" },
        guest = "マルチプレイ中は、ホストの暦に合わせます。",
    },
}

local function readStories()
    local manage = StaticFindObject(STORIES)
    if not (manage and manage:IsValid()) then
        return
    end
    firstSteps = {}
    local count = 0
    manage.Summaries:ForEach(function(key, value)
        local id = key:get():ToString()
        local number = tonumber(id)
        local steps = value:get().ProgressInfo
        if number and number >= FIRST_ID and #steps > 0 then
            firstSteps[id] = steps[1].Progress
            count = count + 1
        end
    end)
    mod.log(count .. " modded side stories found")
end

local function startStories(state)
    if not firstSteps then
        readStories()
        if not firstSteps then
            return
        end
    end
    -- Anything under the first step counts as unstarted: a save can hold a 0 for a story the game's own call started.
    for id, progress in pairs(firstSteps) do
        if state:GetSubStoryProgress(FName(id)) < progress then
            Save.story(state, id, progress)
            mod.log("started side story " .. id .. " at step " .. progress)
        end
    end
    settled = state:GetAddress()
end

-- Runs the save's clock one step and returns today, or nil for Aincrad days with no starting day yet.
local function runClock(state, mode)
    local day = state:GetSubStoryProgress(SAVED_DAY)
    if mode == Calendar.AINCRAD and day < Calendar.BETA_START then
        return nil
    end
    -- os.clock is wall time on Windows, which is what a clock wants; the 3 s loop only ever sees whole steps of it.
    local now = os.clock()
    local live = state.RODWorldTimeSec
    -- A scene that sets a time of its own jumps far further than one step of the clock ever could.
    -- A load, or a switch of calendar, starts the clock afresh.
    local loaded = clock.state ~= state:GetAddress() or clock.mode ~= mode
    local scene = not loaded and math.abs(live - clock.sec) > state.RODWorldTimeSpeed * CHECK_MS / 500
    local sec
    if mode == Calendar.REAL then
        local pc = os.date("*t")
        day = Calendar.dayOf(pc.year, pc.month, pc.day)
        if loaded then
            clock.held = false
        elseif scene then
            clock.held = true -- the scene's night stands until the next load
        end
        sec = not clock.held and pc.hour * 3600 + pc.min * 60 + pc.sec or nil
    elseif loaded then
        sec = live -- a load: the day carries on from whatever hour the game wakes the hero up at
    elseif scene then
        sec = live
        if live < clock.sec then
            day = day + 1 -- the scene skipped the clock past midnight (｡•̀ᴗ-)
        end
    else
        sec = clock.sec + (now - clock.at) * state.RODWorldTimeSpeed
        if sec >= Calendar.DAY_SECONDS then
            sec = sec - Calendar.DAY_SECONDS
            day = day + 1
        end
    end
    if mode == Calendar.AINCRAD and day ~= state:GetSubStoryProgress(SAVED_DAY) then
        state:K2_UpdateSubStoryProgress(SAVED_DAY, day)
    end
    if sec then
        -- The time of day lives in two fields, and only both together move the sun.
        state.RODWorldTimeSec = sec
        state.RODWorldTimeCtrl = sec
    end
    clock.state, clock.mode, clock.sec, clock.at = state:GetAddress(), mode, sec or live, now
    return day
end

-- A modder's "pretend it's Holly 24" from config.lua, as YYYY-MM-DD; nil when it's off or makes no sense.
local function pretendDay()
    local year, month, day = tostring(mod.settings.PRETEND_DATE or ""):match("^(%d%d%d%d)-(%d%d?)-(%d%d?)$")
    if not year then
        return nil
    end
    local number = Calendar.dayOf(tonumber(year), tonumber(month), tonumber(day))
    local date = Calendar.date(number)
    return date.month == tonumber(month) and date.day == tonumber(day) and number or nil
end

-- Only the host (or a solo player) has a game mode. A guest's game state holds the host's world, so a guest
-- writing here would scribble the host's day into their own save. Guests just read the day the host sends. (｀・ω・´)
local function keepCalendar(state)
    if not FindFirstOf("RODGameMode_World"):IsValid() then
        return
    end
    local mode = state:GetSubStoryProgress(MODE)
    local chosen = mode == Calendar.REAL or mode == Calendar.AINCRAD
    if not chosen and asked ~= state:GetAddress() then
        asked = state:GetAddress()
        local words = WORDS[Calendar.language()]
        Menus.ask({
            text = words.question,
            options = words.options,
            answer = function(pick)
                Calendar.choose(pick == 1 and Calendar.REAL or Calendar.AINCRAD)
            end,
        })
    end
    local day = chosen and runClock(state, mode) or nil
    -- Pretending only changes what mods see today: the save's own calendar runs on underneath, untouched.
    day = pretendDay() or day
    if day and state.RODWorldTimeDay ~= day then
        state.RODWorldTimeDay = day
        local date = Calendar.date(day)
        Calendar.mark(state, date)
        local language = Calendar.language()
        Menus.notice(WORDS[language].today:format(Calendar.format(date, language)))
        mod.log("calendar: " .. Calendar.format(date) .. ", " .. date.year)
    end
end

-- The list an entry goes in: a row's field path like ShopList[1].Items, where [1] is a key of a map, as shops have.
local function listOf(entry)
    local data = StaticFindObject(entry.table)
    if not data:IsValid() then
        data = LoadAsset(entry.table) -- shops load when first opened; loading early gives the game this very table
    end
    local value = data:FindRow(entry.row)
    for name, key in entry.list:gmatch("([%w_]+)%[?(%d*)%]?") do
        value = value[name]
        if key ~= "" then
            local found
            value:ForEach(function(k, v)
                if k:get() == tonumber(key) then
                    found = v:get()
                end
            end)
            value = found
        end
    end
    return value
end

local function holds(element, fields)
    for field, value in pairs(fields) do
        if element[field] ~= value then
            return false
        end
    end
    return true
end

-- Puts each dated entry in its list on its days and takes it out on the others. A list can't drop one element, so
-- taking one out writes the list again without it, which only works because an entry names every field its
-- elements have (a shop's goods are a category and a number, nothing else).
local function keepDated(today)
    for _, entry in ipairs(dated) do
        local list = listOf(entry)
        local at
        for i = 1, #list do
            if holds(list[i], entry.fields) then
                at = i
            end
        end
        local on = Calendar.during(entry.on, today)
        if on and not at then
            list[#list + 1] = entry.fields
        elseif at and not on then
            local kept = {}
            for i = 1, #list do
                if i ~= at then
                    local copy = {}
                    for field in pairs(entry.fields) do
                        copy[field] = list[i][field]
                    end
                    kept[#kept + 1] = copy
                end
            end
            list:Empty()
            for i, copy in ipairs(kept) do
                list[i] = copy
            end
        end
    end
end

-- Changing a save's calendar later, from the chest in the room: the question first, since the date jumps.
local function switchCalendar()
    local words = WORDS[Calendar.language()]
    if not FindFirstOf("RODGameMode_World"):IsValid() then
        Menus.notice(words.guest)
        return
    end
    local now = FindFirstOf("RODGameState"):GetSubStoryProgress(MODE) == Calendar.AINCRAD and 2 or 1
    Menus.ask({
        text = words.switch:format(words.modes[now], words.modes[3 - now]),
        options = words.choices,
        answer = function(pick)
            if pick ~= 1 then
                return
            end
            -- Back to Aincrad days picks up the day the save left them on, rather than starting over.
            local saved = FindFirstOf("RODGameState"):GetSubStoryProgress(SAVED_DAY)
            Calendar.choose(now == 1 and Calendar.AINCRAD or Calendar.REAL, saved >= Calendar.BETA_START and saved or nil)
        end,
        cancel = function() end,
    })
end

dated = (loadfile(DATED) or function() return {} end)()
if #dated > 0 then
    mod.log(#dated .. " entries only on some days")
    Calendar.watch(keepDated)
end

local function look()
    mod.refreshSettings()
    if mod.failed then
        return
    end
    -- Only in a loaded world: the title screen has a game state too, with nobody's story in it.
    local controller = FindFirstOf("RODInGamePlayerController")
    local state = FindFirstOf("RODGameState")
    if not (controller and controller:IsValid() and controller.Pawn:IsValid() and state and state:IsValid()) then
        return
    end
    if state:GetAddress() ~= settled then
        startStories(state)
    end
    if not placed then
        placed = true
        local words = WORDS[Calendar.language()]
        Menus.entry({ id = "cardinalsErrand.calendar", at = "chest", text = words.row, caption = words.caption, pick = switchCalendar })
    end
    keepCalendar(state)
end

-- One error in a game-thread callback makes UE4SS drop the hook every mod's game-thread work runs on, so a look that
-- trips mid-load (a controller half torn down) stays in here and the next one tries again. Each new error is logged once.
local lastError
LoopAsync(CHECK_MS, function()
    ExecuteInGameThread(function()
        local ok, problem = pcall(look)
        if not ok and problem ~= lastError then
            lastError = problem
            mod.log("skipped a look: " .. tostring(problem))
        end
    end)
    return false
end)
