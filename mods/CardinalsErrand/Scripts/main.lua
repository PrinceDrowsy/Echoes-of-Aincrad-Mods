-- Starts the side stories that mods add, so their NPCs can be talked to. The game only starts a side story from a
-- main story scene, and a save that's already past that scene would never meet a modded NPC at all.
-- Side stories numbered from 90000 are the mods' own: each one still unstarted when a save loads begins at its
-- first step, the same way a main story scene would start it.
-- It also keeps Aincrad's calendar: see AincradCalendar.lua.
local Foundation = require("AincradFoundation")
local Calendar = require("AincradCalendar")
local mod = Foundation.new("CardinalsErrand")

local FIRST_ID = 90000
local CHECK_MS = 3000
local STORIES = "/Game/ROD/DataAssets/Story/Sub/DA_SubStoryManage.DA_SubStoryManage"

-- The game keeps side story entries it has no story for, the same way it keeps a removed mod's stories.
local MODE = FName(Calendar.SAVE_MODE)
local SAVED_DAY = FName(Calendar.SAVE_DAY)

local firstSteps -- story id -> its first step's progress, read once a session
local settled -- the game state every modded story was already running in, so they rest until a save loads
-- The calendar's clock: the game state it runs in, the time of day it last wrote, and when. held means a story scene
-- set the time and real dates leave it be until the next load.
local clock = {}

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
    for id, progress in pairs(firstSteps) do
        if state:GetSubStoryProgress(FName(id)) < 0 then
            state:K2_UpdateSubStoryProgress(FName(id), progress)
            mod.log("started side story " .. id .. " at step " .. progress)
        end
    end
    settled = state
end

-- Only the host (or a solo player) has a game mode. A guest's game state holds the host's world, so a guest
-- writing here would scribble the host's day into their own save. Guests just read the day the host sends. (｀・ω・´)
local function keepCalendar(state)
    if not FindFirstOf("RODGameMode_World"):IsValid() then
        return
    end
    local mode = state:GetSubStoryProgress(MODE)
    if mode ~= Calendar.REAL and mode ~= Calendar.AINCRAD then
        return
    end
    local day = state:GetSubStoryProgress(SAVED_DAY)
    if mode == Calendar.AINCRAD and day < Calendar.BETA_START then
        return -- no starting day picked yet
    end
    -- os.clock is wall time on Windows, which is what a clock wants; the 3 s loop only ever sees whole steps of it.
    local now = os.clock()
    local live = state.RODWorldTimeSec
    -- A scene that sets a time of its own jumps far further than one step of ours ever could.
    local scene = clock.state == state and math.abs(live - clock.sec) > state.RODWorldTimeSpeed * CHECK_MS / 500
    local sec
    if mode == Calendar.REAL then
        local pc = os.date("*t")
        day = Calendar.dayOf(pc.year, pc.month, pc.day)
        if clock.state ~= state then
            clock.held = false
        elseif scene then
            clock.held = true -- the scene's night stands until the next load
        end
        sec = not clock.held and pc.hour * 3600 + pc.min * 60 + pc.sec or nil
    elseif clock.state ~= state then
        sec = live -- a load: the day carries on from whatever hour the game woke us up at
    elseif scene then
        sec = live
        if live < clock.sec then
            day = day + 1 -- the scene skipped us past midnight (｡•̀ᴗ-)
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
    clock.state, clock.sec, clock.at = state, sec or live, now
    if state.RODWorldTimeDay ~= day then
        state.RODWorldTimeDay = day
        local date = Calendar.date(day)
        Calendar.mark(state, date)
        mod.log("calendar: " .. Calendar.format(date) .. ", " .. date.year)
    end
end

LoopAsync(CHECK_MS, function()
    ExecuteInGameThread(function()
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
        if state ~= settled then
            startStories(state)
        end
        keepCalendar(state)
    end)
    return false
end)
