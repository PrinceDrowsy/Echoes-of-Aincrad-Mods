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
