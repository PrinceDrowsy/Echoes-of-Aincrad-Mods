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
local sunSet -- the game state whose sun real dates last moved, so a scene's own jump to night stands until the next load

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
    local day
    if mode == Calendar.REAL then
        local now = os.date("*t")
        day = Calendar.dayOf(now.year, now.month, now.day)
        if state ~= sunSet then
            -- The time of day lives in two fields, and only both together move the sun.
            local seconds = now.hour * 3600 + now.min * 60 + now.sec
            state.RODWorldTimeSec = seconds
            state.RODWorldTimeCtrl = seconds
            sunSet = state
        end
    elseif mode == Calendar.AINCRAD then
        -- The game's counter only moves forward from the saved day, one midnight at a time, so the larger one
        -- is today. Anything smaller is the game's own count from a fresh load.
        local saved = state:GetSubStoryProgress(SAVED_DAY)
        if saved < Calendar.BETA_START then
            return -- no starting day picked yet
        end
        day = math.max(saved, state.RODWorldTimeDay)
        if day ~= saved then
            state:K2_UpdateSubStoryProgress(SAVED_DAY, day)
        end
    else
        return
    end
    if state.RODWorldTimeDay ~= day then
        state.RODWorldTimeDay = day
        local date = Calendar.date(day)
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
