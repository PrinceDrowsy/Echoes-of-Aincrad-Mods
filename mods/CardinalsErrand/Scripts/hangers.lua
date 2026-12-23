-- Keeps saves in step with named mod items. Patch numbers them on each PC (named.lua), but a save holds bare numbers,
-- so a number that moves, or a mod that goes missing, would quietly turn an item into something else or into a crash.
-- The moment the save is in memory, before anyone picks a slot, this moves every number that changed since the
-- slot's last visit, parks a missing mod's items on a number nobody claims, gives them placeholder rows, saves, and
-- writes down what each slot holds for next time.
-- The placeholders live only in memory: Patch's files stay the same bytes on every PC with the same mods, which is
-- what co-op checks. (｀・ω・´)
local Menus = require("AincradMenus")
local Calendar = require("AincradCalendar")

local Hangers = {}

local HERE = debug.getinfo(1, "S").source:gsub("^@", ""):gsub("[^/\\]+[/\\][^/\\]+$", "")
local NAMED = HERE .. "named.lua"
-- Beside the save, and a .sav, because Steam Cloud only carries *.sav: the record has to travel with the save it describes.
local RECORD = os.getenv("LOCALAPPDATA") .. "\\EchoesofAincrad\\Saved\\SaveGames\\CardinalHangers.sav"
local CATALOGUE = "/Game/ROD/DataAssets/Items/ItemDataAsset.ItemDataAsset"
local UNKNOWN_NAME, UNKNOWN_DESCRIPTION = "ItemName_CardinalUnknown", "ItemDesc_CardinalUnknown"
local CHECK_MS = 250

-- Every list in a slot that holds items as a category and a number.
local LISTS = { "UserItems", "CostChest", "MaterialChest", "KeyItemChest", "WeaponChest", "ShieldChest", "BodyChest",
    "GloveChest", "GreavesChest", "AcquisitionEquipmentItems", "AcquisitionMaterialItems" }

local WORDS = {
    en = { one = "An item from a mod that isn't installed waits safely in this save: %s. It comes back with its mod.",
        many = "<GMYellow>%d</> items from mods that aren't installed wait safely in this save: %s. They come back with their mods." },
    ja = { one = "インストールされていないMODのアイテムが、このセーブで待っています：%s。MODが戻れば元に戻ります。",
        many = "インストールされていないMODのアイテムが<GMYellow>%d</>個、このセーブで待っています：%s。MODが戻れば元に戻ります。" },
}

-- Data files load in an empty environment, so neither can run anything.
local function readTable(path)
    local file = io.open(path, "rb")
    if not file then
        return nil
    end
    local text = file:read("*a")
    file:close()
    local chunk = load(text, "@" .. path, "t", {})
    local ok, result = pcall(chunk or error)
    return ok and type(result) == "table" and result or nil
end

local function key(item)
    return item.name .. "#" .. item.category
end

local function line(item)
    local fields = {}
    for _, field in ipairs({ "name", "category", "number", "map", "upgrade", "template", "first", "last", "step" }) do
        local value = item[field]
        if value ~= nil then
            fields[#fields + 1] = field .. " = " .. (type(value) == "string" and string.format("%q", value) or tostring(value))
        end
    end
    return "{ " .. table.concat(fields, ", ") .. " }"
end

-- Written beside, then swapped in, so a crash mid-write leaves the old record whole.
local function writeRecord(slots)
    local out = { "-- Written by Cardinal's Errand: the named items each save slot last ran with. Errand reads it to keep\n",
        "-- the save's items in step when Patch numbers them differently. Hands off, or items may move to the wrong number.\n",
        "return {\n" }
    for slot = 0, 2 do
        local record = slots[slot]
        if record then
            out[#out + 1] = string.format("    [%d] = { hero = %q, items = {\n", slot, record.hero)
            for _, item in ipairs(record.items) do
                out[#out + 1] = "        " .. line(item) .. ",\n"
            end
            out[#out + 1] = "    } },\n"
        end
    end
    out[#out + 1] = "}\n"
    local file = io.open(RECORD .. ".new", "wb")
    file:write(table.concat(out))
    file:close()
    os.remove(RECORD)
    os.rename(RECORD .. ".new", RECORD)
end

-- A number for a missing mod's item that no installed item claims and no other waiting item has taken, from the top
-- of its pool down, where new items are least likely to land.
local function park(item, claimed, taken)
    for number = item.last, item.first, -item.step do
        if not (claimed[item.category] or {})[number] and not taken[item.category .. "/" .. number] then
            return number
        end
    end
end

local function heroOf(data)
    local ok, name = pcall(function() return data.AvatarData.HeroName:ToString() end)
    return ok and name or ""
end

-- Rewrites each moved number in one pass, so two items swapping numbers can't land on each other.
local function apply(data, moves, usable)
    local count = 0
    for _, list in ipairs(LISTS) do
        local items = data[list]
        for i = 1, #items do
            local item = items[i]
            local to = (moves[item.Category] or {})[item.ItemId]
            if to then
                item.ItemId = to
                count = count + 1
            end
        end
    end
    -- Usables also sit in the item belt and the list of ones already seen, by number alone.
    local belt = usable and moves[usable]
    if belt then
        data.ItemBeltAssignData:ForEach(function(_, value)
            local to = belt[value:get()]
            if to then
                value:set(to)
            end
        end)
        local seen = data.UsableConfirmedList
        for i = 1, #seen do
            seen[i] = belt[seen[i]] or seen[i]
        end
    end
    return count
end

-- A copy of row `from` under key `to`. The key goes in empty first: adding can grow the map and move every row, and a
-- row copied out of the map mid-move is garbage that crashes the game a few seconds later. Once the key exists, the
-- second Add only overwrites it in place. (((;ꏿ_ꏿ;)))
local function copyRow(map, from, to)
    map:Add(to, {})
    map:Add(to, map:Find(from):get())
end

-- Stands a placeholder row in for each waiting item, copied from an official row of its kind, with the upgrade row a
-- weapon can't be equipped without. Without them, a save holding such a weapon in hand crashes as it loads.
local function placeholders(waiting)
    local catalogue = StaticFindObject(CATALOGUE)
    for _, item in pairs(waiting) do
        local map = catalogue[item.map]
        if not pcall(function() return map:Find(item.number) end) then
            copyRow(map, item.template, item.number)
            local row = map:Find(item.number):get()
            row.ID = item.number
            row.ItemKey = UNKNOWN_NAME
            row.DescriptionKey = UNKNOWN_DESCRIPTION
            -- Sold, it would be gone for good, and nothing comes back with the mod then. A bitfield, which not every
            -- UE4SS build can write, and the row matters far more than the price tag.
            pcall(function() row.CanBuyAndSell = false end)
            if item.upgrade then
                copyRow(catalogue[item.upgrade], item.template, item.number)
            end
        end
    end
end

local waitingBySlot = {}

local function settle(save, log)
    local current = readTable(NAMED) or {}
    local byKey, claimed, usable = {}, {}, nil
    for _, item in ipairs(current) do
        byKey[key(item)] = item
        claimed[item.category] = claimed[item.category] or {}
        claimed[item.category][item.number] = true
        if item.map == "UseItemDataAsMap" then
            usable = item.category
        end
    end
    local record = readTable(RECORD) or {}
    local slots, waiting, moved = {}, {}, 0
    waitingBySlot = {}
    save.CharacterSaveData:ForEach(function(index, entry)
        local data = entry:get()
        local slot = index - 1
        local hero = heroOf(data)
        if hero == "" then
            return
        end
        -- A record for someone else in this slot is a new character's: nothing of theirs has moved yet.
        local last = record[slot]
        local before = last and last.hero == hero and last.items or {}
        local moves, kept, taken = {}, {}, {}
        for _, was in ipairs(before) do
            local now = byKey[key(was)]
            local to = now and now.number
            if not now then
                local copy = {}
                for field, value in pairs(was) do
                    copy[field] = value
                end
                if (claimed[was.category] or {})[was.number] or taken[was.category .. "/" .. was.number] then
                    copy.number = park(was, claimed, taken)
                end
                if copy.number then
                    taken[copy.category .. "/" .. copy.number] = true
                    kept[#kept + 1] = copy
                    waiting[copy.category .. "/" .. copy.number] = copy
                    to = copy.number
                else
                    log("no free number to keep " .. was.name .. " waiting in slot " .. slot)
                end
            end
            if to and to ~= was.number then
                moves[was.category] = moves[was.category] or {}
                moves[was.category][was.number] = to
            end
        end
        moved = moved + apply(data, moves, usable)
        local items = {}
        for _, item in ipairs(current) do
            items[#items + 1] = item
        end
        for _, item in ipairs(kept) do
            items[#items + 1] = item
        end
        slots[slot] = { hero = hero, items = items }
        waitingBySlot[slot] = kept
    end)
    -- Numbers moved in memory only stick once the game writes the save, and the record has to describe the file, so
    -- the save goes first.
    if moved > 0 then
        FindFirstOf("RODSaveLoadSubsystem"):ExecSave_Impl()
        log("moved " .. moved .. " items to their new numbers and saved")
    end
    writeRecord(slots)
    placeholders(waiting)
    return next(waiting) ~= nil
end

-- FindFirstOf hands back nil, or something that isn't an object at all, while a level loads.
local function live(class)
    local object = FindFirstOf(class)
    return object ~= nil and type(object) == "userdata" and object:IsValid() and object or nil
end

-- Says once per load which items are waiting, in the slot being played, after the wake-up scene.
local function tell()
    local instance = live("RODGameInstance")
    local kept = instance and waitingBySlot[instance.CurrentCharacterSlotIndex] or {}
    if #kept == 0 then
        return
    end
    local names, seen = {}, {}
    for _, item in ipairs(kept) do
        if not seen[item.name] then
            seen[item.name] = true
            names[#names + 1] = item.name
        end
    end
    local words = WORDS[Calendar.language()]
    Menus.notice(#names == 1 and words.one:format(names[1]) or words.many:format(#names, table.concat(names, ", ")))
end

---Starts watching for the save. Call once, at start-up.
---@param log fun(text: string)
function Hangers.start(log)
    local settled, told, any, failed
    local tick = 0

    -- Nothing is kept from one look to the next but addresses: a UObject held across a load can be freed memory.
    local function watch()
        local subsystem = live("RODSaveLoadSubsystem")
        local save = subsystem and subsystem.CurrentSaveGame
        local address = save and save:IsValid() and save:GetAddress() or nil
        if address and address ~= settled then
            settled, told, any = address, nil, false
            any = settle(save, log)
        end
        -- Looking for the world costs a search of every object, so only while there's something to say.
        if not any then
            return
        end
        local controller = live("RODInGamePlayerController")
        local world = controller and controller:GetAddress()
        if world and world ~= told then
            told = world
            tell()
        end
    end

    LoopAsync(CHECK_MS, function()
        tick = tick + 1
        -- Quick until the first save is in, then once a second: a save read again later still lands long before
        -- anyone gets to pick a slot.
        if settled and tick % 4 ~= 0 then
            return false
        end
        ExecuteInGameThread(function()
            -- Nothing may escape this function. A throw makes UE4SS drop the game-thread hook, and every mod's work
            -- stops with it, not just this one's. (((;ꏿ_ꏿ;)))
            local ok, err = pcall(watch)
            if not ok and tostring(err) ~= failed then
                failed = tostring(err)
                log("couldn't keep named items in step: " .. failed)
            end
        end)
        return false
    end)
end

return Hangers
