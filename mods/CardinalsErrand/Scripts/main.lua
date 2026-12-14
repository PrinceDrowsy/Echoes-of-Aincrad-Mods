-- Starts the side stories that mods add, so their NPCs can be talked to. The game only starts a side story from a
-- main story scene, and a save that's already past that scene would never meet a modded NPC at all.
-- Side stories numbered from 90000 are the mods' own: each one still unstarted when a save loads begins at its
-- first step, the same way a main story scene would start it.
local Foundation = require("AincradFoundation")
local mod = Foundation.new("CardinalsErrand")

local FIRST_ID = 90000
local CHECK_MS = 3000
local STORIES = "/Game/ROD/DataAssets/Story/Sub/DA_SubStoryManage.DA_SubStoryManage"

local firstSteps -- story id -> its first step's progress, read once a session
local settled -- the game state every modded story was already running in, so the check can rest until a save loads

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
        if state == settled then
            return
        end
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
    end)
    return false
end)
