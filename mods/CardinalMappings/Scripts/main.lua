-- Writes the game's type mappings (.usmap) for Cardinal, once per game version.
local Foundation = require("AincradFoundation")
local mod = Foundation.new("CardinalMappings")

local folder = debug.getinfo(1, "S").source:gsub("^@", ""):gsub("[^/\\]+$", "")
local STAMP = folder .. "dumped.txt"
-- A stamp of its own, so switching HOOKS on later writes the headers without waiting for a game update.
local HEADERS_STAMP = folder .. "headers-dumped.txt"
local EXE = folder .. "../../../../EchoesofAincrad-Win64-Shipping.exe"
-- steamapps, where Steam keeps the game's manifest, sits nine folders up from this script.
local MANIFEST = folder .. "../../../../../../../../../appmanifest_2244210.acf"
-- Classes keep loading for a while after start-up, and a dump taken too early would miss the stragglers.
local DELAY_MS = 15000

local function readFile(path)
    local file = io.open(path, "rb")
    if not file then
        return nil
    end
    local text = file:read("*a")
    file:close()
    return text
end

-- Steam's build number changes with every update, even one that only adds paks. Without it, the
-- exe's size stands in: way cheaper than hashing, though an update that kept the exact size would slip past.
local function gameStamp()
    local build = (readFile(MANIFEST) or ""):match('"buildid"%s+"(%d+)"')
    if build then
        return "Steam build " .. build
    end
    local file = io.open(EXE, "rb")
    if not file then
        return nil
    end
    local size = file:seek("end")
    file:close()
    return tostring(size)
end

-- Where a new NPC should stand is something only the game can see: Cardinal knows nothing of walls. So the modder
-- walks there, presses the key, and Cardinal reads it back. The NPC data keeps an NPC's feet, not its middle.
local SPOT = folder .. "spot.txt"
local spotKey = mod.settings and mod.settings.SPOT_KEY
if spotKey and Key[spotKey] then
    RegisterKeyBind(Key[spotKey], { ModifierKey.CONTROL }, function()
        ExecuteInGameThread(function()
            local controller = FindFirstOf("RODInGamePlayerController")
            if not (controller and controller:IsValid() and controller.Pawn:IsValid()) then
                mod.log("no character to take a spot from; load a save first")
                return
            end
            local hero = controller.Pawn
            local at, turn = hero:K2_GetActorLocation(), hero:K2_GetActorRotation()
            local feet = at.Z - hero.CapsuleComponent:GetScaledCapsuleHalfHeight()
            local okTown, town = pcall(function() return FindFirstOf("RODWorldGameState").VisitTownID:ToString() end)
            local yaw = (turn.Yaw % 360 + 360) % 360
            local line = string.format("%.0f %.0f %.0f\t%.0f\t%s", at.X, at.Y, feet, yaw, okTown and town or "")
            local file = io.open(SPOT, "wb")
            if not file then
                mod.log("couldn't save the spot to " .. SPOT)
                return
            end
            file:write(line)
            file:close()
            mod.log("saved this spot for Cardinal: " .. line)
        end)
    end)
end

local stamp = gameStamp()
if not stamp then
    mod.log("couldn't find the game exe, so game updates won't trigger a new dump")
    stamp = "unknown"
end

local mappings = readFile(STAMP) ~= stamp
local headers = mod.settings and mod.settings.HOOKS and readFile(HEADERS_STAMP) ~= stamp
if not mappings and not headers then
    mod.debug("mappings are current")
    return
end

local function save(path, what)
    local file = io.open(path, "wb")
    if not file then
        mod.log("couldn't save " .. path .. ", so the " .. what .. " will be written again next launch")
        return
    end
    file:write(stamp)
    file:close()
end

ExecuteWithDelay(DELAY_MS, function()
    ExecuteInGameThread(function()
        if mappings then
            DumpUSMAP()
            mod.log("wrote new mappings for Cardinal")
            save(STAMP, "mappings")
        end
        if headers then
            mod.log("writing the header dump for Cardinal's hook search; the game freezes for about a minute")
            GenerateUHTCompatibleHeaders()
            mod.log("wrote the header dump")
            save(HEADERS_STAMP, "header dump")
        end
    end)
end)
