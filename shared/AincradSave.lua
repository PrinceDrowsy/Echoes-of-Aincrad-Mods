-- A save's side story entries, the one place a mod can keep notes in a save. The game holds them twice: a live list
-- while playing, and the save's own copy, which is what gets written to disk. Its own call only ever raises the
-- live one, and for a story it knows (a mod's NPC story is one) it never reaches the save at all, so a start made from
-- Lua was gone on the next load. Writing both copies here is the whole fix. ( ˘•ω•˘ )
local Save = {}

---Sets a side story entry, up or down, in the live list and in the save, adding it to the save if it isn't there yet.
---@param state userdata the game state
---@param name string the entry, as in "90041" or "AincradCalendarDate"
---@param value integer
function Save.story(state, name, value)
    local id = FName(name)
    if state:GetSubStoryProgress(id) <= value then
        state:K2_UpdateSubStoryProgress(id, value)
    else
        state.SubStoryProgress:ForEach(function(_, entry)
            local info = entry:get()
            if info.ID:ToString() == name then
                info.Progress = value
            end
        end)
    end
    local slot = FindFirstOf("RODGameInstance").CurrentCharacterSlotIndex
    local saved = FindFirstOf("RODSaveLoadSubsystem").CurrentSaveGame.CharacterSaveData[slot + 1].SubStoryProgress
    if saved:Contains(id) then
        saved:ForEach(function(key, entry)
            if key:get():ToString() == name then
                entry:get().Progress = value
            end
        end)
    else
        -- A fresh story, the way the game's own read in a save before they've ever been shown to the player.
        saved:Add(id, { Progress = value, LastReleaseProgress = 0, LastMinimapProgress = 0 })
    end
end

return Save
