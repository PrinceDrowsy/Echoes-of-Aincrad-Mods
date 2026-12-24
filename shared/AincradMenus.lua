-- Native windows for mods: prompts and notices drawn with the game's own widgets, sounds and controls, so a mod's
-- question looks like the System asking and not like a stranger's popup. Every mod runs its own copy, so the shared
-- state lives in the game itself: a prompt waits until no window at all is open, whoever it belongs to.
local Menus = {}

local LIBRARY = "/Script/ROD.Default__RODWidgetBPFunctionLibrary"
local OPTION = "/Game/ROD/Widget/Cockpit/Information/WBP_DialogWindow_OptionItem.WBP_DialogWindow_OptionItem_C"
-- A stock Confirm/Back window with no text of its own, so nothing of the game's flashes up before the mod's
-- text goes in.
-- The game's own dialog window would be the obvious pick, but it runs a native countdown that answers for you
-- after 20 seconds. Bossy. (￣ヘ￣)
local HOST = "MenuItemName_040202"
-- A stock side feed line with the database chime; its text is swapped for the mod's on the frame it's made.
local NOTICE_HOST = "InformationMessage_1017"
local MOVE_SOUND = "Play_UI_InventoryMenu_Move"
local CHECK_MS = 250

-- EInputButtonKindInWidget. Arrow keys arrive as the d-pad.
local ACCEPT, BACK = 1, 2
-- EInputClickType::Single, for answering a window the way a press does.
local SINGLE_CLICK = 1
-- How often a prompt's highlight checks for the pointer, while a prompt is open.
local POINTER_MS = 60
local STEPS = { [13] = -1, [14] = 1, [15] = 1, [16] = -1, [17] = -1, [18] = 1, [19] = 1, [20] = -1 }
-- EMenuWidgetState::Close and ESlateVisibility
local CLOSING = 4
local COLLAPSED, HIDDEN, HIT_TEST_INVISIBLE = 1, 2, 3

local function valid(object)
    return object ~= nil and object:IsValid()
end

-- This player's own controller. On a co-op host every player has one, and FindFirstOf may hand back a guest's.
local function controller()
    for _, candidate in ipairs(FindAllOf("RODInGamePlayerController") or {}) do
        if candidate:IsLocalController() then
            return candidate
        end
    end
end

local function ui()
    local manager = FindFirstOf("RODInGameUIManager")
    return valid(manager) and manager or nil
end

-- Free means the hero is in the world with nothing else on screen: no window of any mod's or the game's, no
-- conversation, and no scene. Scenes don't hide the HUD, they only stop it taking hits (HitTestInvisible instead of
-- the usual SelfHitTestInvisible), so IsVisible() cheerfully says yes all through one.
local SELF_HIT_TEST_INVISIBLE = 4

local function free()
    local manager = ui()
    if not manager or valid(manager:GetCurrentMenuWidget()) then
        return false
    end
    local cockpit = FindFirstOf("RODCockpitWidgetBase")
    return valid(cockpit) and cockpit:GetVisibility() == SELF_HIT_TEST_INVISIBLE and not cockpit:IsPlayingGeneralEvent()
end

local function addresses(class)
    local seen = {}
    for _, object in ipairs(FindAllOf(class) or {}) do
        seen[object:GetAddress()] = true
    end
    return seen
end

-- Game objects are kept by address only and found again among the living. Asking a freed widget anything, even
-- IsValid, reads memory a load has already handed back, and that's an access violation waiting for its moment.
local function alive(class, address)
    for _, object in ipairs(FindAllOf(class) or {}) do
        if object:GetAddress() == address then
            return object
        end
    end
end

local function newest(class, before)
    for _, object in ipairs(FindAllOf(class) or {}) do
        if not before[object:GetAddress()] and object:GetMenuWidgetState() < CLOSING then
            return object
        end
    end
end

-- A widget by name anywhere under root, nested user widgets included.
local function find(root, name)
    if not valid(root) then
        return nil
    end
    if root:GetFName():ToString() == name then
        return root
    end
    local ok, tree = pcall(function() return root.WidgetTree end)
    if ok and valid(tree) then
        local found = find(tree.RootWidget, name)
        if found then
            return found
        end
    end
    local hasChildren, count = pcall(function() return root:GetChildrenCount() end)
    for i = 0, hasChildren and count - 1 or -1 do
        local found = find(root:GetChildAt(i), name)
        if found then
            return found
        end
    end
end

local queue, current = {}, nil

local function focus(prompt, index)
    prompt.rows[prompt.focus]:OnLeaveHover()
    prompt.rows[index]:OnEnterHover()
    prompt.focus = index
    if prompt.list then
        -- The game's own cursor, kept in step so other copies can read which row is up.
        prompt.list.CurrentIndex = index - 1
    end
end

local function openWindow(prompt)
    local before = addresses("RODMessageWindowWidget")
    StaticFindObject(LIBRARY):SetMessageWindowMenu(controller(), HOST, {})
    local window = newest("RODMessageWindowWidget", before)
    window.MessageText:SetText(FText(prompt.text))
    if not prompt.cancel then
        -- A question that needs an answer has no way out, and no Back on its guide bar either (Confirm comes first).
        window:SetInputEnableIndividual(BACK, false)
        find(window.KeyAssign, "GuideHList"):GetChildAt(1):SetVisibility(COLLAPSED)
    end

    local option = StaticFindObject(OPTION)
    if not valid(option) then
        option = LoadAsset(OPTION)
    end
    local row = StaticConstructObject(StaticFindObject("/Script/UMG.HorizontalBox"), window.WidgetTree)
    find(window.WidgetTree.RootWidget, "Text"):AddChild(row)
    -- Without the gap the buttons sit on the frame's bottom edge.
    row.Slot:SetPadding({ Left = 0, Top = 0, Right = 0, Bottom = 48 })
    row.Slot:SetHorizontalAlignment(2)
    prompt.rows = {}
    local player = controller()
    for i, label in ipairs(prompt.options) do
        local item = StaticFindObject("/Script/UMG.Default__WidgetBlueprintLibrary"):Create(player, option, player)
        item.OptionName:SetText(FText(label))
        item:SetItemIndex(i - 1)
        item:OnLeaveHover()
        row:AddChild(item)
        prompt.rows[i] = item
    end
    prompt.focus = 1
    focus(prompt, math.min(prompt.start or 1, #prompt.options))
    prompt.class, prompt.address, prompt.input = "RODMessageWindowWidget", window:GetAddress(), window:GetAddress()
    current = prompt
end

-- The list the game's own conversations pick answers from, bottom left. It has three rows, and the text it's given
-- never reaches them from Lua, so the rows are filled one by one like the prompt's. Back means nothing to it, so
-- leaving is handled here.
local TALK = "/Game/ROD/Widget/Console/EventOption/WBP_Console_EventOption.WBP_Console_EventOption_C"
local TALK_ROWS = 3
-- Topic rows are numbered from here, far past anything the game's own choices use on this same list, so a choice
-- in a real conversation is never taken for a topic.
local TOPIC_ROWS = 1000

local function openTalk(prompt)
    local player = controller()
    local class = StaticFindObject(TALK)
    if not valid(class) then
        class = LoadAsset(TALK)
    end
    local window = StaticFindObject("/Script/UMG.Default__WidgetBlueprintLibrary"):Create(player, class, player)
    local library = StaticFindObject(LIBRARY)
    library:OpenMenu(player, library:DebugOpenMenu(player, window))
    local list = window.EventOptionList
    prompt.rows = {}
    for i = 1, TALK_ROWS do
        local row = list.ListAllItems[i]
        if prompt.options[i] then
            row.MessageText:SetText(FText(prompt.options[i]))
            row:SetVisibility(SELF_HIT_TEST_INVISIBLE)
            row:OnLeaveHover()
            -- Each topic row says which topic it is, for the other copies listening in; the last row is no topic.
            row:SetItemIndex(prompt.places and prompt.places[i] and TOPIC_ROWS + prompt.places[i] or 0)
            prompt.rows[i] = row
        else
            row:SetVisibility(COLLAPSED)
        end
    end
    prompt.list = list
    prompt.focus = 1
    focus(prompt, 1)
    prompt.class, prompt.address, prompt.input = "WBP_Console_EventOption_C", window:GetAddress(), list:GetAddress()
    current = prompt
end

local function open(prompt)
    if prompt.talk then
        openTalk(prompt)
    else
        openWindow(prompt)
    end
end

-- Notices and said lines, in the order they came: both go out through the same feed.
local feed = {}
-- The side feed sizes a line from the game's text before a mod's goes in, so a second line would run into the next
-- one. The game's own lines are always one short line anyway, so a notice is too: anything longer is cut short.
-- Measured in Latin letters; kana and kanji are about twice as wide, so they count double.
local NOTICE_LENGTH = 44

-- Cuts the visible text (tags don't count) and closes a tag left open by the cut.
local function oneLine(text)
    local out, seen, inside, i = {}, 0, false, 1
    while i <= #text do
        local markup = text:match("^<[^>]*>", i)
        if markup then
            inside = markup ~= "</>"
            out[#out + 1] = markup
            i = i + #markup
        else
            local char = text:match("^[%z\1-\127\194-\244][\128-\191]*", i)
            local width = #char >= 3 and 2 or 1
            if seen + width > NOTICE_LENGTH then
                out[#out + 1] = (inside and "</>" or "") .. "..."
                return table.concat(out)
            end
            out[#out + 1] = char
            seen = seen + width
            i = i + #char
        end
    end
    return table.concat(out)
end

local function write(text)
    local before = addresses("WBP_InformationDetail_C")
    ui():AddInformationMessage(NOTICE_HOST)
    for _, line in ipairs(FindAllOf("WBP_InformationDetail_C") or {}) do
        if not before[line:GetAddress()] then
            line.InformationText:SetText(FText(oneLine(text)))
        end
    end
end

-- EMessageLogKind::Words: a character's line, drawn as a bubble under their name.
local WORDS = 3
-- EChatTargetKind, which is what tints the bubble.
local TINTS = { public = 0, private = 1, group = 2, friend = 3 }

local function speak(line)
    -- Every text in the struct has to be there: one left out reaches the game as a null and takes it down. (ﾟДﾟ;)
    FindFirstOf("RODCockpitWidgetBase"):OnChatMessageReceivedDelegate({
        UniqueID = 0, MessageLogKind = WORDS, Message = FText(line.text), Sender = FText(line.from),
        Address = FText(""), ChatTargetKind = TINTS[line.kind], bUnread = false,
    })
end

-- Rows on the game's own menus: the chest, merchant, smithy and quest terminal all come from one tree of entries
-- (UiConfig's GenericMenuContentMap), so an entry of a mod's is a copy of a stock one with no menu of its own to
-- open. Picking it just closes the menu, the way a pick that opens nothing does, and the mod takes it from there.
local STRINGS = "/Game/ROD/DataAssets/StringTable/ST_GeneralLocalizeList.ST_GeneralLocalizeList"
local MAPS = { "GenericMenuContentMap", "DLC1GenericMenuContentMap", "DLC2GenericMenuContentMap" }
-- Each place by the row its menus already start with: every chest (with the skill page, with costumes, DLC 1's
-- with sewing) opens on Growth, so one name covers all eight of them.
local PLACES = {
    chest = "MenuChestGrow",
    merchant = "MenuMerchantBuy",
    smithy = "MenuBlacksmithEnhance",
    terminal = "MenuQuestSelect",
}
local PREFIX = "Mod_"
-- The framework's own page in the Start Menu, a list like the chest's but holding only mods' rows ("home" entries).
local HOME = PREFIX .. "Home"
local HOME_TEMPLATE = "MenuChest"
local HOME_NAME = "Mod pages"
local MESSAGES_NAME = "Messages"

-- By key, plus the keys in the order they were added: rows keep that order on screen.
local entries, order, installed = {}, {}, true
local shown -- the open menu's address and this copy's rows on it, by row index
local picks = {}
-- A click can reach a row both as the click and as the press the game makes of it; one pick per row is plenty.
local PICK_REPEAT = 0.5

-- When each was last picked, kept here rather than on the mods' own tables; weak, so it forgets what's gone.
local lastPicked = setmetatable({}, { __mode = "k" })

local function pickOnce(entry)
    local now = os.clock()
    if lastPicked[entry] and now - lastPicked[entry] < PICK_REPEAT then
        return
    end
    lastPicked[entry] = now
    picks[#picks + 1] = entry
end

local function eachMap(config, use)
    for _, name in ipairs(MAPS) do
        local ok, map = pcall(function() return config[name] end)
        if ok and map ~= nil then
            local found = {}
            map:ForEach(function(key, value)
                found[key:get():ToString()] = value:get()
            end)
            use(map, found, name == MAPS[1])
        end
    end
end

local function homeEntries()
    local keys = {}
    for _, key in ipairs(order) do
        if entries[key].at == "home" then
            keys[#keys + 1] = key
        end
    end
    return keys
end

-- Every mod's entries go to the end of the menus, all variants at once, so whatever is open ends on the same rows
-- in the same order. That shared tail is how each copy of this library finds its own rows again.
local function install()
    if installed then
        return
    end
    local game = FindFirstOf("RODGameInstance")
    if not valid(game) or not valid(game.UiConfig) then
        return
    end
    installed = true
    local home = homeEntries()
    eachMap(game.UiConfig, function(map, found, base)
        for _, key in ipairs(order) do
            local template = found[PLACES[entries[key].at] or PLACES.chest]
            if template and not found[key] then
                map:Add(FName(key), template)
            end
        end
        if base and #home > 0 and not found[HOME] then
            map:Add(FName(HOME), found[HOME_TEMPLATE])
            -- A copy of the chest, rows and all, until the next pass clears them.
            map:ForEach(function(key, value)
                if key:get():ToString() == HOME then
                    value:get().MenuContentNames:Empty()
                end
            end)
        end
    end)
    eachMap(game.UiConfig, function(_, found)
        local page = found[HOME]
        if page then
            local children, has = page.MenuContentNames, {}
            for i = 1, children:GetArrayNum() do
                has[children[i]:ToString()] = true
            end
            for _, key in ipairs(home) do
                if not has[key] then
                    children[children:GetArrayNum() + 1] = FName(key)
                end
            end
        end
        for key in pairs(entries) do
            local mine = found[key]
            if mine then
                mine.MenuKind = 0
                mine.MenuItemContent.ContentText = FText("")
                mine.MenuItemContent.ContentCaption = FText("")
            end
        end
        for _, parent in pairs(found) do
            local children = parent.MenuContentNames
            local count = children:GetArrayNum()
            if count > 0 then
                local first, has = children[1]:ToString(), {}
                for i = 1, count do
                    has[children[i]:ToString()] = true
                end
                for _, key in ipairs(order) do
                    if PLACES[entries[key].at] == first and not has[key] then
                        count = count + 1
                        children[count] = FName(key)
                    end
                end
            end
        end
    end)
end

local function resolve(key)
    return StaticFindObject("/Script/Engine.Default__KismetTextLibrary"):TextFromStringTable(FName(STRINGS), key):ToString()
end

-- The badge's envelope is drawn from bars, a plain outline that stays readable at its small size (the Start Menu's
-- has pictures of its own, below). 24 by 16 at scale 1. Each bar says what it is, so unread mail can flash the outline.
local GLYPH = { R = 0.23, G = 0.23, B = 0.23, A = 1 }
-- The gold the game's own highlighted names use: unread mail flashes the envelope's outline in it.
local GLYPH_UNREAD = { R = 0.95, G = 0.78, B = 0.22, A = 1 }
local ENVELOPES = {
    plain = {
        { 0, 0, 24, 2, "outline" }, { 0, 14, 24, 2, "outline" }, { 0, 0, 2, 16, "outline" }, { 22, 0, 2, 16, "outline" },
        -- The flap: corner to middle on each side, turned about its own centre.
        { -0.5, 4, 14, 2, "outline", 36 }, { 10.5, 4, 14, 2, "outline", -36 },
    },
}

local function envelope(outer, scale, look)
    local bars = ENVELOPES[look]
    local box = StaticConstructObject(StaticFindObject("/Script/UMG.SizeBox"), outer)
    box:SetWidthOverride(24 * scale)
    box:SetHeightOverride(16 * scale)
    local canvas = StaticConstructObject(StaticFindObject("/Script/UMG.CanvasPanel"), outer)
    box:AddChild(canvas)
    for _, bar in ipairs(bars) do
        local image = StaticConstructObject(StaticFindObject("/Script/UMG.Image"), outer)
        image:SetColorAndOpacity(GLYPH)
        local cell = canvas:AddChildToCanvas(image)
        cell:SetPosition({ X = bar[1] * scale, Y = bar[2] * scale })
        cell:SetSize({ X = bar[3] * scale, Y = bar[4] * scale })
        if bar[6] then
            image:SetRenderTransformAngle(bar[6])
        end
    end
    box:SetVisibility(HIT_TEST_INVISIBLE)
    return box
end

-- The Messages row's icon, 64 by 64 with its colours baked in like the game's own, shipped beside this file and read
-- at runtime: Lua can't load a texture from a mod's pak, but the engine can make one from an image on disk. The
-- second has a gold contour for unread mail. The 3D menu never draws a widget added to it later, so the flash swaps
-- the two pictures between the icon and a hidden spare that keeps the other one alive.
local ENVELOPE_PICTURE = "AincradMenus-envelope.png"
local ENVELOPE_UNREAD = "AincradMenus-envelope-unread.png"
local placedSpare -- the hidden image holding whichever envelope isn't showing
local railGold = false

local function loadPicture(name)
    local folder = debug.getinfo(1, "S").source:gsub("^@", ""):gsub("[^\\/]+$", "")
    return StaticFindObject("/Script/Engine.Default__KismetRenderingLibrary"):ImportFileAsTexture2D(controller(), folder .. name)
end

local placed = {} -- the address of each row this copy put in, by kind

-- Messages, the books' way. A friend message reaches any floor, an instant one only the floor it was sent from, and
-- nothing gets into a dungeon or labyrinth: it waits and lands once the player is back out. Every copy of this
-- library writes the messages it delivers into the menu tree, so the inbox shows every mod's mail: the text and the
-- sender in the content fields, the replies in the title, unread and delivered as two flags, and the reply picked as
-- a number for the sending copy to find. Each copy keeps its own mail in a file beside the saves, one per slot.
local MESSAGE = "ModMessage_"
local INBOX = PREFIX .. "Inbox"
local CLOSE = "MenuKeyGuide_19"
-- ERODFloorIndex::Dungeon, from the weather, which always knows which floor it's raining on.
local DUNGEON = 0
-- A slot of its own in the cockpit, so every copy finds the one envelope there and nobody draws a second.
local ENVELOPE_LAYER = 7377
-- Where the envelope sits: just left of the minimap's frame and a little down from its top, clear of the side feed.
local ENVELOPE_GAP = 8
local ENVELOPE_DROP = 30
local tag = tostring({}):match("0x(%x+)") or tostring(math.random(1, 1e9))
local mail = {} -- this copy's messages, oldest first: { key?, from, text, kind, floor, replies, id, read, reply, sent, answer }
local replyHandlers = {}
local openingInbox = false
local slotLoaded -- the save slot this copy's mail belongs to
local stamp = 0

local function mailFile(slot)
    local source = debug.getinfo(1, "S").source:gsub("^@", "")
    local mod = source:match("([^\\/]+)[\\/]Scripts[\\/][^\\/]+$") or source:match("([^\\/]+)[\\/][^\\/]+$")
    return (os.getenv("LOCALAPPDATA") or ".") .. "\\EchoesofAincrad\\Saved\\SaveGames\\AincradMessages-" .. mod .. "-" .. slot .. ".lua"
end

local function saveMail()
    if not slotLoaded then
        return
    end
    local lines = { "return {" }
    for _, m in ipairs(mail) do
        local replies = {}
        for _, reply in ipairs(m.replies or {}) do
            replies[#replies + 1] = string.format("%q", reply)
        end
        lines[#lines + 1] = string.format("  { id = %q, from = %q, text = %q, kind = %q, floor = %s, sent = %d, read = %s, reply = %d, replies = { %s } },",
            m.id or "", m.from, m.text, m.kind, tostring(m.floor or "nil"), m.sent, tostring(m.read == true), m.reply or 0,
            table.concat(replies, ", "))
    end
    lines[#lines + 1] = "}"
    local file = io.open(mailFile(slotLoaded), "w")
    if file then
        file:write(table.concat(lines, "\n"), "\n")
        file:close()
    end
end

local function loadMail(slot)
    local file = io.open(mailFile(slot), "r")
    if not file then
        return {}
    end
    local text = file:read("a")
    file:close()
    -- Data, not code: it loads in an empty environment.
    local chunk = load(text, "@messages", "t", {})
    local ok, list = pcall(chunk or function() end)
    return ok and type(list) == "table" and list or {}
end

local function messageEntries()
    local found, map = {}, nil
    eachMap(FindFirstOf("RODGameInstance").UiConfig, function(m, all, base)
        if base then
            map = m
            for key, entry in pairs(all) do
                if key:sub(1, #MESSAGE) == MESSAGE then
                    found[key] = entry
                end
            end
        end
    end)
    return found, map
end

-- Into the menu tree, where the inbox and every other copy can see it.
local function post(m, found, map)
    stamp = stamp + 1
    m.key = m.key or string.format("%s%010d%04d_%s", MESSAGE, m.sent, stamp % 10000, tag)
    if not found[m.key] then
        local template
        eachMap(FindFirstOf("RODGameInstance").UiConfig, function(_, all, base)
            if base then
                template = all[PLACES.chest]
            end
        end)
        map:Add(FName(m.key), template)
        found = messageEntries()
    end
    local content = found[m.key].MenuItemContent
    found[m.key].MenuKind = 0
    content.ContentText = FText(m.text)
    content.ContentCaption = FText(m.from)
    content.TitleText = FText(table.concat(m.replies or {}, "\n"))
    content.bShowCol = not m.read
    content.bShowYell = true
    content.Timer = m.reply or 0
end

local function floorNow()
    local weather = FindFirstOf("RODWeatherControl")
    return valid(weather) and weather:GetFloorIndex() or nil
end

-- A new save means new mail: what this copy had out in the tree goes, and the new slot's file comes in.
local function followSave()
    local game = FindFirstOf("RODGameInstance")
    local slot = valid(game) and game.CurrentCharacterSlotIndex
    if not slot or slot == slotLoaded then
        return
    end
    local found, map = messageEntries()
    for _, m in ipairs(mail) do
        if m.key and found[m.key] then
            map:Remove(FName(m.key))
        end
    end
    local kept = {}
    for _, m in ipairs(mail) do
        if not m.key and not m.loaded then
            kept[#kept + 1] = m -- sent before any save was loaded: it belongs to this one
        end
    end
    mail = loadMail(slot)
    for _, m in ipairs(mail) do
        m.loaded, m.delivered = true, true
    end
    for _, m in ipairs(kept) do
        mail[#mail + 1] = m
    end
    slotLoaded = slot
end

-- Delivery, reading and replies, once a second or so: cheap, and messages are never in a hurry.
local function tendMail()
    followSave()
    if not slotLoaded then
        return
    end
    local found, map = messageEntries()
    local floor = floorNow()
    local changed = false
    local keep = {}
    for _, m in ipairs(mail) do
        local lost = false
        if not m.delivered and floor and floor ~= DUNGEON then
            if m.kind == "instant" and m.floor and m.floor ~= floor then
                lost = true -- an instant message never leaves its floor, and nobody is told (the books are firm on it)
            else
                m.delivered = true
                changed = true
                -- Sender and the start of the text, so it reads at a glance; the whole thing waits in the inbox.
                feed[#feed + 1] = { text = "<GMYellow>" .. m.from .. ":</> " .. m.text }
            end
        end
        if m.delivered and not lost then
            if not (m.key and found[m.key]) then
                post(m, found, map)
                found = messageEntries()
            end
            local content = found[m.key].MenuItemContent
            if content.bShowCol == false and not m.read then
                m.read, changed = true, true
            end
            local reply = math.floor(content.Timer + 0.5)
            if reply > 0 and (m.reply or 0) == 0 then
                m.reply, changed = reply, true
                if m.answer then
                    m.answer(reply)
                else
                    for _, handler in ipairs(replyHandlers) do
                        handler(m.id, reply)
                    end
                end
            end
        end
        if not lost then
            keep[#keep + 1] = m
        end
    end
    mail = keep
    if changed then
        saveMail()
    end
end

-- While any mail is unread, an envelope blinks on the right of the view, on the same round badge the side feed's
-- lines wear. It lives in the HUD panel the minimap lives in, so it hides whenever the game hides its HUD (scenes,
-- menus) without being told. Every copy sets the same thing at the same time, so whose pump gets there first
-- doesn't matter, and the one badge is found again by its layer.
local FEED_LINE = "/Game/ROD/Widget/Cockpit/Information/WBP_InformationDetail.WBP_InformationDetail_C"
local BADGE_SIZE = 64

-- The side feed's round badge, rebuilt from its own pictures: moved out of a line whole, its grid loses all sense of
-- size, so a canvas holds copies of the pieces at the sizes they have in the feed, with the envelope over them.
local BADGE_PIECES = { IconBG_Back = 64, IconBg = 64, IconLine_Back = 46, IconLine = 46 }
local BADGE_ORDER = { "IconBG_Back", "IconBg", "IconLine_Back", "IconLine" }

-- Recolours the envelope drawn under a panel (the badge's).
local function paint(panel, color)
    for i = 0, panel:GetChildrenCount() - 1 do
        local child = panel:GetChildAt(i)
        -- The game's own rows keep empty SizeBoxes of their own; the envelope is the one holding its bars, and how
        -- many there are says which look it is.
        local bars = child:IsA(StaticFindObject("/Script/UMG.SizeBox")) and child:GetContent()
        local count = bars and bars:IsValid() and bars:IsA(StaticFindObject("/Script/UMG.CanvasPanel")) and bars:GetChildrenCount()
        for _, look in pairs(ENVELOPES) do
            if count == #look then
                for j = 0, count - 1 do
                    bars:GetChildAt(j):SetColorAndOpacity(color)
                end
            end
        end
    end
end

local function mailBadge()
    local player = controller()
    local class = StaticFindObject(FEED_LINE)
    if not valid(class) then
        class = LoadAsset(FEED_LINE)
    end
    local line = StaticFindObject("/Script/UMG.Default__WidgetBlueprintLibrary"):Create(player, class, player)
    local canvas = StaticConstructObject(StaticFindObject("/Script/UMG.CanvasPanel"), line)
    for _, name in ipairs(BADGE_ORDER) do
        local piece = find(line.WidgetTree.RootWidget, name)
        local image = StaticConstructObject(StaticFindObject("/Script/UMG.Image"), line)
        image:SetBrush(piece.Brush)
        image:SetColorAndOpacity(piece.ColorAndOpacity)
        local cell = canvas:AddChildToCanvas(image)
        local size = BADGE_PIECES[name]
        cell:SetPosition({ X = (BADGE_SIZE - size) / 2, Y = (BADGE_SIZE - size) / 2 })
        cell:SetSize({ X = size, Y = size })
    end
    local mark = canvas:AddChildToCanvas(envelope(line, 1.1, "plain"))
    mark:SetAnchors({ Minimum = { X = 0.5, Y = 0.5 }, Maximum = { X = 0.5, Y = 0.5 } })
    mark:SetAlignment({ X = 0.5, Y = 0.5 })
    mark:SetAutoSize(true)
    canvas:SetVisibility(HIT_TEST_INVISIBLE)
    return canvas
end

local function tendEnvelope()
    -- There's more than one minimap; the HUD's is the one that isn't collapsed.
    local minimap
    for _, candidate in ipairs(FindAllOf("WBP_Minimap_C") or {}) do
        if candidate:GetVisibility() ~= COLLAPSED then
            minimap = candidate
        end
    end
    if not minimap then
        return
    end
    local unread = false
    for _, entry in pairs(messageEntries()) do
        if entry.MenuItemContent.bShowYell and entry.MenuItemContent.bShowCol then
            unread = true
        end
    end
    local panel = minimap:GetParent()
    local badge
    for i = 0, panel:GetChildrenCount() - 1 do
        local child = panel:GetChildAt(i)
        if child.Slot:GetZOrder() == ENVELOPE_LAYER then
            badge = child
        end
    end
    if unread and not badge then
        badge = mailBadge()
        local slot = panel:AddChildToCanvas(badge)
        local spot, size, anchors, alignment = minimap.Slot:GetPosition(), minimap.Slot:GetSize(),
            minimap.Slot:GetAnchors(), minimap.Slot:GetAlignment()
        slot:SetAnchors({ Minimum = { X = anchors.Minimum.X, Y = anchors.Minimum.Y }, Maximum = { X = anchors.Maximum.X, Y = anchors.Maximum.Y } })
        -- The minimap's box is far wider than its frame, which only fills about the right half of it.
        local middle = spot.X - size.X * alignment.X + size.X * 0.5
        slot:SetPosition({ X = middle - BADGE_SIZE - ENVELOPE_GAP, Y = spot.Y - size.Y * alignment.Y + ENVELOPE_DROP })
        slot:SetSize({ X = BADGE_SIZE, Y = BADGE_SIZE })
        slot:SetZOrder(ENVELOPE_LAYER)
    end
    -- Only the outline flashes, never the whole icon: fading a rail icon lets the rail's stripes show through it.
    local color = unread and os.time() % 2 == 0 and GLYPH_UNREAD or GLYPH
    if badge then
        badge:SetVisibility(unread and HIT_TEST_INVISIBLE or COLLAPSED)
        paint(badge, color)
    end
    local row = placed.messages and alive("WBP_Console_MainMenu_MenuIcon_C", placed.messages)
    local gold = unread and os.time() % 2 == 0
    if row and gold ~= railGold then
        local cell = row.IconImage:GetParent()
        for i = 0, cell:GetChildrenCount() - 1 do
            local spare = cell:GetChildAt(i)
            if spare:GetAddress() == placedSpare then
                local showing = row.IconImage.Brush.ResourceObject
                row.IconImage:SetBrushFromTexture(spare.Brush.ResourceObject, false)
                spare:SetBrushFromTexture(showing, false)
                railGold = gold
            end
        end
    end
end

-- The inbox: newest first, sender as the row and the start of the text under it, unread ones marked.
local function openInbox()
    local found, map = messageEntries()
    local keys = {}
    for key, entry in pairs(found) do
        if entry.MenuItemContent.bShowYell then
            keys[#keys + 1] = key
        end
    end
    table.sort(keys, function(a, b) return a > b end)
    if #keys == 0 then
        queue[#queue + 1] = { text = "No messages.", options = { resolve(CLOSE) }, answer = function() end, cancel = function() end }
        return
    end
    eachMap(FindFirstOf("RODGameInstance").UiConfig, function(m, all, base)
        if base then
            if not all[INBOX] then
                m:Add(FName(INBOX), all[HOME_TEMPLATE])
            end
        end
    end)
    eachMap(FindFirstOf("RODGameInstance").UiConfig, function(_, all, base)
        if base and all[INBOX] then
            local children = all[INBOX].MenuContentNames
            children:Empty()
            for i, key in ipairs(keys) do
                children[i] = FName(key)
            end
        end
    end)
    openingInbox = keys
    controller().Pawn:OpenGenericMenu(FName(INBOX))
end

local function readMessage(key)
    local found = messageEntries()
    local entry = found[key]
    if not entry then
        return
    end
    local content = entry.MenuItemContent
    local from, text = content.ContentCaption:ToString(), content.ContentText:ToString()
    local replies = {}
    for reply in content.TitleText:ToString():gmatch("[^\n]+") do
        replies[#replies + 1] = reply
    end
    content.bShowCol = false
    local answered = math.floor(content.Timer + 0.5)
    local body = "<GMYellow>" .. from .. "</>\n" .. text
    if answered > 0 or #replies == 0 then
        if answered > 0 and replies[answered] then
            body = body .. "\n\n" .. "Replied: " .. replies[answered]
        end
        queue[#queue + 1] = { text = body, options = { resolve(CLOSE) }, answer = function() end, cancel = function() end }
        return
    end
    queue[#queue + 1] = {
        text = body,
        options = replies,
        answer = function(index)
            local live = messageEntries()[key]
            if live then
                live.MenuItemContent.Timer = index
            end
        end,
        cancel = function() end,
    }
end

local function fill(menu, items, keys, offset, home)
    shown = { menu = menu:GetAddress(), rows = {}, title = home and HOME_NAME or nil }
    for i, key in ipairs(keys) do
        local index = offset + i
        local entry = entries[key]
        if entry and index >= 1 then
            items[index].ContentText = FText(entry.text)
            items[index].ContentCaption = FText(entry.caption or "")
            shown.rows[index - 1] = entry
        end
    end
end

-- Called as a menu is built, after its list of rows is made and before the rows are drawn from it, which is the
-- one moment the mods' texts go in without a blank frame. The texts of the game's own rows are resolved by then,
-- so the first one says which place this is, in whatever language the game is in.
local function label(menu)
    shown = nil
    local items = menu.MenuItems
    local count = items:GetArrayNum()
    if count == 0 then
        return
    end
    -- The inbox is only ever opened by a copy that knows it's opening it, so that copy labels it from the tree.
    if openingInbox then
        local keys = openingInbox
        openingInbox = false
        local found = messageEntries()
        shown = { menu = menu:GetAddress(), rows = {}, title = MESSAGES_NAME }
        for i, key in ipairs(keys) do
            local entry = found[key]
            if entry and items[i] then
                local content = entry.MenuItemContent
                local text = content.ContentText:ToString()
                local unread = content.bShowCol and "● " or ""
                items[i].ContentText = FText(unread .. content.ContentCaption:ToString())
                items[i].ContentCaption = FText(#text > 60 and text:sub(1, 57) .. "..." or text)
                shown.rows[i - 1] = { pick = function() readMessage(key) end }
            end
        end
        return
    end
    local firstText = items[1].ContentText:ToString()
    local page
    eachMap(FindFirstOf("RODGameInstance").UiConfig, function(_, found, base)
        if base then
            page = found[HOME]
        end
        if shown then
            return
        end
        for _, parent in pairs(found) do
            local children = parent.MenuContentNames
            local total = children:GetArrayNum()
            local first = total > 0 and found[children[1]:ToString()]
            if first and resolve(first.MenuItemContent.ContentText:ToString()) == firstText then
                local tail = {}
                for i = total, 1, -1 do
                    local name = children[i]:ToString()
                    if name:sub(1, #PREFIX) ~= PREFIX then
                        break
                    end
                    table.insert(tail, 1, name)
                end
                fill(menu, items, tail, count - #tail, false)
                return
            end
        end
    end)
    -- The home page has no row of the game's to go by, so it's whatever isn't one of the game's places and has as
    -- many rows as it does. (Another mod's copy may already have written its texts, so emptiness proves nothing.)
    if not shown and page and page.MenuContentNames:GetArrayNum() == count then
        local keys = {}
        for i = 1, count do
            keys[i] = page.MenuContentNames[i]:ToString()
        end
        fill(menu, items, keys, 0, true)
    end
end

-- Topics: things to bring up with an NPC once they've had their say. The talk list offers them two at a time, the
-- last row being the game's own "Next" or "Exit", so every language the game ships already has those words.
-- Several mods can give one NPC topics and they share one list: every copy of this library writes its topics into
-- the menu tree as entries holding their text, everyone reads the same entries in the same order, the copy owning
-- the first topic opens the list, and each row carries its topic's place in that order so every copy can tell when
-- one of its own was picked.
local EXIT, NEXT = "MenuItemName_210119", "MenuKeyGuide_52"
local TOPIC = "ModTopic_"
-- How long a list waits for the talk it follows to start before it stops waiting, in seconds.
local TALK_START_WAIT = 5
local topics = {} -- this copy's, by NPC ID and then by id
local topicOrder = {} -- this copy's ids for each NPC, in the order they were added
local topicsInstalled = true
local talkingWith -- the NPC this player's latest talk was with

local function topicKey(npc, id)
    return TOPIC .. npc .. "_" .. id
end

local function installTopics()
    if topicsInstalled then
        return
    end
    local game = FindFirstOf("RODGameInstance")
    if not valid(game) or not valid(game.UiConfig) then
        return
    end
    topicsInstalled = true
    eachMap(game.UiConfig, function(map, found, base)
        if not base then
            return
        end
        for npc in pairs(topics) do
            for _, id in ipairs(topicOrder[npc]) do
                if not found[topicKey(npc, id)] then
                    map:Add(FName(topicKey(npc, id)), found[PLACES.chest])
                end
            end
        end
        map:ForEach(function(key, value)
            local name = key:get():ToString()
            for npc, own in pairs(topics) do
                local id = name:sub(#topicKey(npc, "") + 1)
                if name:sub(1, #topicKey(npc, "")) == topicKey(npc, "") and own[id] then
                    value:get().MenuKind = 0
                    value:get().MenuItemContent.ContentText = FText(own[id].text)
                end
            end
        end)
    end)
end

-- Every mod's topics for one NPC, in the menu tree's order, which reads the same from every copy.
local function sharedTopics(npc)
    local list = {}
    local prefix = topicKey(npc, "")
    eachMap(FindFirstOf("RODGameInstance").UiConfig, function(map, _, base)
        if base then
            map:ForEach(function(key, value)
                local name = key:get():ToString()
                if name:sub(1, #prefix) == prefix then
                    list[#list + 1] = { id = name:sub(#prefix + 1), text = value:get().MenuItemContent.ContentText:ToString() }
                end
            end)
        end
    end)
    return list
end

local function offer(npc, page, afterTalk)
    local list = sharedTopics(npc)
    local first = (page - 1) * (TALK_ROWS - 1) + 1
    local last = math.min(first + TALK_ROWS - 2, #list)
    local options, places = {}, {}
    for i = first, last do
        options[#options + 1] = list[i].text
        places[#places + 1] = i
    end
    local more = last < #list
    options[#options + 1] = resolve(more and NEXT or EXIT)
    queue[#queue + 1] = {
        talk = true,
        options = options,
        places = places,
        talkStarts = afterTalk and os.clock() + TALK_START_WAIT or nil,
        answer = function(index)
            if not places[index] and more then
                offer(npc, page + 1)
            end
        end,
        cancel = function() end,
    }
end

-- Confirm on a talk list, heard by every copy: whichever owns the topic on the focused row takes it.
-- The row is the list's focused one for a button press, or the one under the pointer for a click.
local function topicPicked(list, row)
    local npc = talkingWith
    if not npc or not topics[npc] then
        return
    end
    row = row or list.ListAllItems[list.CurrentIndex + 1]
    local place = row and row:GetItemIndex() - TOPIC_ROWS
    local topic = place and place >= 1 and sharedTopics(npc)[place]
    local own = topic and topics[npc][topic.id]
    if own then
        own.pickers = own.pickers or {}
        own.pickers[npc] = own.pickers[npc] or { pick = function() own.pick(npc) end }
        pickOnce(own.pickers[npc])
    end
end

-- The Start Menu gets rows of the framework's own on its rail, after the game's: Messages, then Mod pages. The rail's
-- lists can't grow from Lua, so the row is a fresh icon in a wrapper taken from a throwaway copy of the list, the only
-- place that wrapper's layout comes right. The Mod Menu and FastTravelMod make their rows the same way, which is
-- what lets all of them share one rail.
local MENU_ICON = "/Game/ROD/Widget/Console/MainMenu/WBP_Console_MainMenu_MenuIcon.WBP_Console_MainMenu_MenuIcon_C"
local MENU_LIST = "/Game/ROD/Widget/Console/MainMenu/WBP_Console_MainMenu_List.WBP_Console_MainMenu_List_C"
-- The side feed's own System mark, so the row and the framework's notices wear the same face.
local HOME_PICTURE = "/Game/ROD/Widget/Cockpit/Information/Texture/T_Information_SystemIcon.T_Information_SystemIcon"
local MAIN_MENU = "WBP_Console_MainMenu_C"
-- The rail builds itself after the menu is made, and a row put in too soon gets in its way (the game hides Logout
-- by position, so an early row can be the one it hides). Anything before about 600 ms is too soon, and two mods
-- borrowing a donor list in the same moment can crash: FastTravelMod goes at 600, the Mod Menu at 750, and this
-- sits between them, never on top of either. (◎_◎;)
local ROW_DELAY_MS = 680
-- Coming back out of a submenu can rebuild the rail under the same menu, so it's looked at again a few times.
local RECHECK_MS = { 250, 700, 1500 }
local goHome, goInbox = false, false
local wantsMessages = false

local function iconOf(wrapper)
    for i = 0, wrapper:GetChildrenCount() - 1 do
        local child = wrapper:GetChildAt(i)
        if child:IsA(StaticFindObject("/Script/ROD.RODMainMenuItemWidgetBase")) then
            return child
        end
    end
end

local function mainList()
    local manager = ui()
    local menu = manager and manager:GetCurrentMenuWidget()
    if valid(menu) and menu:IsA(StaticFindObject("/Script/ROD.RODConsoleMainMenuWidgetBase")) then
        return menu.MainMenu_List
    end
end

-- Opening a submenu, the Start Menu plays its select animation: every row but the chosen one fades its icon (the
-- icon's inner MenuIcon panel) and every row fades its frame (the wrapper's Around_Menu grid); the back animation
-- brings them back, and the menu's own opening and closing animate the rows too. Rows the game didn't build aren't in those animations, so while one plays, this copies a game
-- row's values onto the framework's rows a few dozen times a second, and they fade with the same timing and curve.
-- The rail's animations are its list's: select and back, their full-screen versions, and the menu opening and closing.
local RAIL_LIST_CLASS = "/Game/ROD/Widget/Console/MainMenu/WBP_Console_MainMenu_List.WBP_Console_MainMenu_List_C"
local RAIL_ANIMATIONS = {
    "PlaySelectAnimation", "PlayBackAnimation", "PlaySelectFullAnimation", "PlayBackFullAnimation",
    "PlayMenuOpenAnimation", "PlayMenuCloseAnimation",
}
local FOLLOW_MS, FOLLOW_STEPS = 30, 40
-- EMenuItemState::Current, the row a submenu is opened from, which the select animation keeps.
local CURRENT_ROW = 2
local following = false

local function frameOf(wrapper)
    for i = 0, wrapper:GetChildrenCount() - 1 do
        local child = wrapper:GetChildAt(i)
        if child:GetFName():ToString():sub(1, 11) == "Around_Menu" then
            return child
        end
    end
end

local function follow()
    if following then
        return
    end
    following = true
    local steps = 0
    LoopAsync(FOLLOW_MS, function()
        steps = steps + 1
        ExecuteInGameThread(function()
            -- A submenu is the current menu by now, so the Start Menu is found as the one the game's component owns.
            local list
            for _, menu in ipairs(FindAllOf(MAIN_MENU) or {}) do
                local ok, owner = pcall(function() return menu.ParentComponent:Get() end)
                if ok and valid(owner) then
                    list = menu.MainMenu_List
                end
            end
            if not list then
                return
            end
            local model
            for i = 0, 5 do
                local item = list["Item_" .. i]
                if item.MenuItemState ~= CURRENT_ROW then
                    model = item
                    break
                end
            end
            if not model then
                return
            end
            local fade = find(model.WidgetTree.RootWidget, "MenuIcon"):GetRenderOpacity()
            local frame = frameOf(model.Slot.Parent)
            local frameFade = frame and frame:GetRenderOpacity() or fade
            for _, address in pairs(placed) do
                local icon = alive("WBP_Console_MainMenu_MenuIcon_C", address)
                if icon then
                    local wrapper = icon:GetParent()
                    find(icon.WidgetTree.RootWidget, "MenuIcon"):SetRenderOpacity(fade)
                    local own = frameOf(wrapper)
                    if own then
                        own:SetRenderOpacity(frameFade)
                    end
                end
            end
        end)
        if steps >= FOLLOW_STEPS then
            following = false
            return true
        end
        return false
    end)
end

local animationsHooked = false

-- The menu's blueprint only exists once a Start Menu has been made, so its animations are hooked then.
local function hookAnimations()
    if animationsHooked then
        return
    end
    animationsHooked = true
    for _, animation in ipairs(RAIL_ANIMATIONS) do
        RegisterHook(RAIL_LIST_CLASS .. ":" .. animation, follow)
    end
end

local function addRow(menu, kind)
    local name = kind == "messages" and MESSAGES_NAME or HOME_NAME
    local box = menu.MainMenu_List.Item_0.Slot.Parent.Slot.Parent
    -- One row of each kind however many mods carry this library: whoever comes first puts it in, the rest find it.
    for i = 0, box:GetChildrenCount() - 1 do
        local icon = iconOf(box:GetChildAt(i))
        if icon and icon.MenuName:GetText():ToString() == name then
            return
        end
    end
    local player = controller()
    local umg = StaticFindObject("/Script/UMG.Default__WidgetBlueprintLibrary")
    local donor = umg:Create(player, StaticFindObject(MENU_LIST), player)
    local slot = donor.Item_6.Slot
    local wrapper = slot.Parent
    local position, size, anchors, alignment = slot:GetPosition(), slot:GetSize(), slot:GetAnchors(), slot:GetAlignment()
    -- Collapsing the donor's own icon isn't enough: its list keeps painting it.
    donor.Item_6:RemoveFromParent()
    wrapper:RemoveFromParent()
    box:AddChildToVerticalBox(wrapper)
    local icon = umg:Create(player, StaticFindObject(MENU_ICON), player)
    local cell = wrapper:AddChildToCanvas(icon)
    cell:SetMinimum({ X = anchors.Minimum.X, Y = anchors.Minimum.Y })
    cell:SetMaximum({ X = anchors.Maximum.X, Y = anchors.Maximum.Y })
    cell:SetPosition({ X = position.X, Y = position.Y })
    cell:SetSize({ X = size.X, Y = size.Y })
    cell:SetAlignment({ X = alignment.X, Y = alignment.Y })
    cell:SetAutoSize(true)
    icon:SetItemIndex(box:GetChildrenCount() - 1)
    icon:SetOwnerInputWidget(menu.MainMenu_List)
    icon:SetInactive(false)
    icon:SetBlank(false)
    icon:SetInputEnable(true)
    icon:BP_SetInputInteractionEnable(true)
    icon:SetMenuName(FText(name))
    icon.MenuName:SetText(FText(name))
    if kind == "messages" then
        -- The icon keeps its round backing and loses its picture; the envelope sits over it in the wrapper, centred
        -- like the icon itself, and lets the pointer through to the icon underneath.
        icon.IconImage:SetBrushFromTexture(loadPicture(ENVELOPE_PICTURE), false)
        local spare = StaticConstructObject(StaticFindObject("/Script/UMG.Image"), icon)
        spare:SetBrushFromTexture(loadPicture(ENVELOPE_UNREAD), false)
        spare:SetVisibility(COLLAPSED)
        icon.IconImage:GetParent():AddChildToGrid(spare, 0, 0)
        placedSpare, railGold = spare:GetAddress(), false
    else
        local picture = StaticFindObject(HOME_PICTURE)
        if not valid(picture) then
            picture = LoadAsset(HOME_PICTURE)
        end
        icon.IconImage:SetBrushFromTexture(picture, false)
    end
    placed[kind] = icon:GetAddress()
    hookAnimations()
end

local function wantedRows()
    local kinds = {}
    if wantsMessages then
        kinds[#kinds + 1] = "messages"
    end
    if #homeEntries() > 0 then
        kinds[#kinds + 1] = "home"
    end
    return kinds
end

-- Only the real Start Menu, the one the game's world-space menu component owns. Display-only copies have no owner.
local function placeRows(address)
    for _, menu in ipairs(FindAllOf(MAIN_MENU) or {}) do
        if not address or menu:GetAddress() == address then
            local ok, owner = pcall(function() return menu.ParentComponent:Get() end)
            if ok and valid(owner) then
                for _, kind in ipairs(wantedRows()) do
                    addRow(menu, kind)
                end
            end
        end
    end
end

local function later(ms, action)
    ExecuteWithDelay(ms, function()
        ExecuteInGameThread(action)
    end)
end

-- Up and down along the whole rail. The game's list only knows its own rows, and it wraps from its last to its first
-- (and back) telling nobody but FocusEvent, so added rows need bridging by hand. One owner per rail, though: the
-- Mod Menu already bridges every row on it, so while its row is there the framework keeps its hands off, and only
-- the copy of this library that placed the row ever bridges at all.
local VERTICAL = { [13] = -1, [14] = 1, [17] = -1, [18] = 1 }
local RAIL_MOVE_SOUND = "Play_UI_MainMenu_Move"
local NATIVE_ROWS = 7
local lastNative = {} -- by list address: the game's row index that had focus before the latest FocusEvent
local redirect -- "first" or "last" added row, from FocusEvent's pre-hook to its post-hook

-- The rail's visible rows top to bottom, each with its game row index if it's one of the game's, and whether the
-- Mod Menu is minding it.
local function railOf(list)
    local natives = {}
    for i = 0, NATIVE_ROWS - 1 do
        natives[list["Item_" .. i]:GetAddress()] = i
    end
    local box = list.Item_0.Slot.Parent.Slot.Parent
    local rows, bridged = {}, false
    for i = 0, box:GetChildrenCount() - 1 do
        local wrapper = box:GetChildAt(i)
        local visibility = wrapper:GetVisibility()
        local icon = iconOf(wrapper)
        if icon and visibility ~= COLLAPSED and visibility ~= HIDDEN then
            local native = natives[icon:GetAddress()]
            rows[#rows + 1] = { icon = icon, native = native }
            bridged = bridged or (not native and icon.MenuName:GetText():ToString() == "Mods")
        end
    end
    return rows, bridged
end

local function railEnds(rows)
    local first, last, firstAdded, lastAdded
    for _, row in ipairs(rows) do
        if row.native then
            first = first or row
            last = row
        else
            firstAdded = firstAdded or row
            lastAdded = row
        end
    end
    return first, last, firstAdded, lastAdded
end

local function focusRow(list, rows, target)
    for _, row in ipairs(rows) do
        if row ~= target then
            row.icon:SetDefaultAnimation()
        end
    end
    if target.native then
        list.CurrentIndex = target.native
    end
    lastNative[list:GetAddress()] = target.native
    target.icon["Set Current Animation"](target.icon)
    target.icon:BP_SetInputWidgetFocus()
    target.icon:SetUserFocus(controller())
end


-- Up or Down pressed on an added row: the game ignores those, so this moves along the rail, wrapping at the ends.
local function stepRail(widget, step, kind)
    local list = mainList()
    if not list then
        return false
    end
    local rows, bridged = railOf(list)
    if bridged then
        return false
    end
    for position, row in ipairs(rows) do
        if row.icon:GetAddress() == widget:GetAddress() then
            if row.native then
                return false
            end
            kind:set(0)
            focusRow(list, rows, rows[(position - 1 + step) % #rows + 1])
            widget:PostEvent(FName(RAIL_MOVE_SOUND))
            return true
        end
    end
    return false
end

local lastTend = 0

-- The mouse. A click on a widget the game didn't wire up never becomes a button press, so the left button is heard
-- on its own (UE4SS key binds hear the real mouse) and the click goes to whatever of the framework's is under the
-- pointer. Hovering a prompt's option moves its highlight, the way the game's own lists follow the pointer.
local ICON_CLASS = "WBP_Console_MainMenu_MenuIcon_C"

local function hovered(widget)
    local ok, over = pcall(function() return widget:GetIsMouseHover() end)
    return ok and over == true
end

local function click()
    for kind, address in pairs(placed) do
        local icon = alive(ICON_CLASS, address)
        if icon and hovered(icon) then
            goHome, goInbox = kind == "home", kind == "messages"
            later(0, function()
                StaticFindObject(LIBRARY):EndMenu(controller())
            end)
            return
        end
    end
    -- Topics first and for every copy: whoever owns the topic under the pointer takes it.
    for _, row in ipairs(FindAllOf("WBP_Console_EventOption_ListItem_C") or {}) do
        if row:IsVisible() and hovered(row) then
            topicPicked(nil, row)
        end
    end
    local prompt = current
    if prompt then
        for index, row in ipairs(prompt.rows) do
            if hovered(row) then
                focus(prompt, index)
                prompt.pressed = ACCEPT
                local window = alive(prompt.class, prompt.address)
                if window and prompt.talk then
                    window:CloseUI(true)
                elseif window then
                    window:ClickEventNotify(window, ACCEPT, SINGLE_CLICK)
                end
                return
            end
        end
    end
    if shown then
        local manager = ui()
        local menu = manager and manager:GetCurrentMenuWidget()
        for _, row in ipairs(FindAllOf("WBP_Console_GimmickMenu_Detail_C") or {}) do
            local entry = row:IsVisible() and hovered(row) and shown.rows[row:GetItemIndex()]
            if entry and valid(menu) and menu:GetAddress() == shown.menu then
                pickOnce(entry)
            end
        end
    end
end

local function trackPointer()
    local prompt = current
    if not prompt or not prompt.rows then
        return
    end
    for index, row in ipairs(prompt.rows) do
        if index ~= prompt.focus and hovered(row) then
            focus(prompt, index)
        end
    end
end

local function pump()
    install()
    installTopics()
    if wantsMessages and os.time() ~= lastTend then
        lastTend = os.time()
        tendMail()
    end
    if wantsMessages then
        tendEnvelope()
    end
    local window = current and alive(current.class, current.address)
    if current and not (window and window:IsInViewport()) then
        -- Torn down without a close, as a load does to every window.
        table.insert(queue, 1, current)
        current = nil
    end
    -- A list for after a talk is asked as the talk starts, so it waits to see the talk run before it waits it out.
    local head = queue[1]
    if head and head.talkStarts then
        local cockpit = FindFirstOf("RODCockpitWidgetBase")
        if (valid(cockpit) and cockpit:IsPlayingGeneralEvent()) or os.clock() > head.talkStarts then
            head.talkStarts = nil
        end
        return
    end
    if current or (#queue == 0 and #feed == 0 and #picks == 0 and not goHome and not goInbox) or not free() then
        return
    end
    if goInbox then
        goInbox = false
        openInbox()
        return
    end
    if goHome then
        goHome = false
        controller().Pawn:OpenGenericMenu(FName(HOME))
        return
    end
    local picked = picks
    picks = {}
    for _, entry in ipairs(picked) do
        entry.pick()
    end
    for _, line in ipairs(feed) do
        if line.from then
            speak(line)
        else
            write(line.text)
        end
    end
    feed = {}
    if #queue > 0 and not current then
        open(table.remove(queue, 1))
    end
end

-- One light check every quarter second, only once a mod has asked or noticed something.
local running = false

local function run()
    if running then
        return
    end
    running = true
    LoopAsync(CHECK_MS, function()
        ExecuteInGameThread(pump)
        return false
    end)
end

local hooked = false

local function hook()
    if hooked then
        return
    end
    hooked = true
    run()
    pcall(function()
        RegisterKeyBind(Key.LEFT_MOUSE_BUTTON, function()
            ExecuteInGameThread(click)
        end)
    end)
    LoopAsync(POINTER_MS, function()
        if current then
            ExecuteInGameThread(trackPointer)
        end
        return false
    end)
    -- A server call, so it passes through here whether the game or a script starts the talk. On a co-op host it also
    -- runs for a guest's talks, which aren't this player's to follow up.
    RegisterHook("/Script/ROD.RODAvatarCharacter:ServerPlayGeneralEvent", function(self, target)
        local player = next(topics) and controller()
        local npc = player and target:get()
        if not (npc and valid(npc) and self:get():GetAddress() == player.Pawn:GetAddress()) then
            return
        end
        talkingWith = npc:GetNPCID()
        installTopics()
        -- One list for everyone: only the copy that owns the NPC's first topic opens it.
        local first = sharedTopics(talkingWith)[1]
        if first and topics[talkingWith] and topics[talkingWith][first.id] then
            offer(talkingWith, 1, true)
        end
    end)
    RegisterHook("/Script/ROD.RODMenuWidgetBase:InitializeMenuWidget", function(self)
        local menu = self:get()
        if (next(entries) or openingInbox) and menu:IsA(StaticFindObject("/Script/ROD.RODGimmickMenuWidgetBase")) then
            label(menu)
        end
    end)
    NotifyOnNewObject("/Script/ROD.RODConsoleMainMenuWidgetBase", function(menu)
        if #wantedRows() > 0 and menu:GetFullName():find(MAIN_MENU, 1, true) then
            local address = menu:GetAddress()
            later(ROW_DELAY_MS, function()
                placeRows(address)
            end)
        end
    end)
    RegisterHook("/Script/ROD.RODConsoleMainMenuWidgetBase:EndSubMenu", function()
        if #wantedRows() > 0 then
            for _, ms in ipairs(RECHECK_MS) do
                later(ms, function()
                    placeRows()
                end)
            end
        end
    end)
    -- The game's list wrapping past its own ends is the one move nothing else hears about: Down on its last row lands
    -- on its first, Up on its first lands on its last. Caught here and sent on to the added rows instead.
    RegisterHook("/Script/ROD.RODListWidgetBase:FocusEvent", function(self, focused)
        redirect = nil
        local list, main = self:get(), next(placed) and mainList()
        -- FocusEvent fires for every list in the game; only the Start Menu's rail is the framework's to mind.
        if not main or main:GetAddress() ~= list:GetAddress() then
            return
        end
        local rows, bridged = railOf(list)
        if bridged then
            return
        end
        local now
        for _, row in ipairs(rows) do
            if row.native and row.icon:GetAddress() == focused:get():GetAddress() then
                now = row.native
            end
        end
        local first, last = railEnds(rows)
        local before = lastNative[list:GetAddress()]
        lastNative[list:GetAddress()] = now
        if now and before and before ~= now and first and last then
            if before == last.native and now == first.native then
                redirect = "first"
            elseif before == first.native and now == last.native then
                redirect = "last"
            end
        end
    end, function(self)
        local where = redirect
        redirect = nil
        local list = self:get()
        if where then
            local rows = railOf(list)
            local _, _, firstAdded, lastAdded = railEnds(rows)
            local target = where == "first" and firstAdded or lastAdded
            if target then
                focusRow(list, rows, target)
            end
        end
    end)
    -- The page's title is still being filled in at InitializeMenuWidget, so it's named once the menu is up.
    RegisterHook("/Script/ROD.RODMenuWidgetBase:OpenedMenu", function(self)
        local menu = self:get()
        if shown and shown.title and menu:GetAddress() == shown.menu then
            menu.TitleHeaderWidget.MenuTitle:SetText(FText(shown.title))
        end
    end)
    RegisterHook("/Script/ROD.RODInputWidgetBase:OnInputButtonDown", function(self, _, kind)
        local widget, button = self:get(), kind:get()
        if next(placed) and VERTICAL[button] and widget:IsA(StaticFindObject("/Script/ROD.RODMainMenuItemWidgetBase"))
            and stepRail(widget, VERTICAL[button], kind) then
            return
        end
        -- The game only answers Confirm and Back on its own rows, so on the framework's rows both are handled here:
        -- Confirm opens the row's page, Back leaves the Start Menu like it does from any other row.
        local row = widget:GetAddress()
        if (button == ACCEPT or button == BACK) and (row == placed.home or row == placed.messages) then
            goHome = button == ACCEPT and row == placed.home
            goInbox = button == ACCEPT and row == placed.messages
            -- Closed just after this press is done with, never from inside it: the widget that sent it goes away.
            later(0, function()
                StaticFindObject(LIBRARY):EndMenu(controller())
            end)
            return
        end
        if shown and button == ACCEPT and widget:IsA(StaticFindObject("/Script/ROD.RODMenuItemWidgetBase")) then
            local manager = ui()
            local menu = manager and manager:GetCurrentMenuWidget()
            local entry = shown.rows[widget:GetItemIndex()]
            if entry and valid(menu) and menu:GetAddress() == shown.menu then
                pickOnce(entry)
            end
            return
        end
        if button == ACCEPT and widget:GetFName():ToString() == "EventOptionList" then
            topicPicked(widget)
        end
        local prompt = current
        if not prompt or widget:GetAddress() ~= prompt.input then
            return
        end
        if button == ACCEPT or button == BACK then
            prompt.pressed = button
            if prompt.talk and button == BACK then
                later(0, function()
                    local window = alive(prompt.class, prompt.address)
                    if window then
                        window:CloseUI(true)
                    end
                end)
            end
            return
        end
        local step = STEPS[button]
        local index = step and math.max(1, math.min(#prompt.rows, prompt.focus + step))
        if index and index ~= prompt.focus then
            focus(prompt, index)
            widget:PostEvent(FName(MOVE_SOUND))
        end
    end)
    -- The window closes itself on Confirm and Back; this is where it says so.
    RegisterHook("/Script/ROD.RODMenuWidgetBase:PreCloseMenu", function(self)
        local prompt = current
        if not prompt or self:get():GetAddress() ~= prompt.address then
            return
        end
        current = nil
        if prompt.pressed == ACCEPT then
            prompt.answer(prompt.focus)
        elseif prompt.cancel then
            prompt.cancel()
        else
            -- Closed under it by someone else's code: it asks again once things calm down.
            prompt.pressed = nil
            table.insert(queue, 1, prompt)
        end
    end)
end

---@class AincradPrompt
---@field text string the question; takes the game's rich text tags, like `<GMYellow>Holly 24</>`
---@field options string[] the answers, left to right; two or three fit the window
---@field answer fun(index: integer) called with the picked option's number once the window has closed
---@field cancel? fun() called on Back. Leave it out for a question that needs an answer, and Back is switched off
---@field start? integer the option focused when it opens, 1 if not given

---Asks the player something in the game's own message window. It waits until the hero is in the world with no
---other window open (a load, a scene, a shop: all fine to call during), then shows; prompts from one mod come up
---in the order they were asked. Arrow keys, the d-pad or the stick pick an option; Confirm answers.
---@param prompt AincradPrompt
function Menus.ask(prompt)
    hook()
    queue[#queue + 1] = prompt
end

---@alias AincradPlace "chest"|"merchant"|"smithy"|"terminal"|"home"

---@class AincradEntry
---@field id string names the entry for every mod at once, so make it yours: `"aincradLife.cook"`, never `"cook"`
---@field at AincradPlace the game's own menu (every town, every variant) or "home", the framework's Start Menu page
---@field text string the row's name
---@field caption? string the small line under it
---@field pick fun() called once the menu has closed, with the hero free again; ask something or open a page here

---Adds a row to one of the game's own menus (a chest, a merchant, a smithy or a quest terminal), or to the home page
---behind the "Mod pages" row this adds to the Start Menu, for things that belong to no place in the world. It sits
---after the game's rows and after any other mod's that came first, drawn like the rest, and picking it closes the
---menu and calls `pick`. Rows go back to how the game had them on restart, so there's nothing to clean up.
---@param entry AincradEntry
function Menus.entry(entry)
    assert(PLACES[entry.at] or entry.at == "home",
        "a menu entry goes on a chest, merchant, smithy, terminal or home, not " .. tostring(entry.at))
    hook()
    local key = PREFIX .. entry.id
    if not entries[key] then
        order[#order + 1] = key
    end
    entries[key] = entry
    installed = false
end

---@class AincradTopic
---@field id string names the topic for every mod at once, so make it yours: `"aincradLife.festival"`
---@field npc integer|integer[] the NPC (or NPCs) it's for, by the ID the game's NPC tables give them
---@field text string what the player brings up, as a short line
---@field pick fun(npc: integer) called once the list has closed, with which NPC it was; ask or say something here

---Gives an NPC something to talk about. Once their own talk is over, the game's talk list offers every topic any mod
---gave them, two at a time, in the order they were added, ending on "Next" or "Exit"; Back leaves too.
---@param topic AincradTopic
function Menus.topic(topic)
    hook()
    for _, npc in ipairs(type(topic.npc) == "table" and topic.npc or { topic.npc }) do
        topics[npc] = topics[npc] or {}
        topicOrder[npc] = topicOrder[npc] or {}
        if not topics[npc][topic.id] then
            table.insert(topicOrder[npc], topic.id)
        end
        topics[npc][topic.id] = topic
    end
    topicsInstalled = false
end

---@class AincradMessageOut
---@field from string the sender's name, as it shows in the inbox
---@field text string what they wrote; the books keep these short and chatty, with no greeting
---@field kind? "friend"|"instant" friend (the default) reaches any floor; instant only the floor it's sent from
---@field floor? integer for an instant message, the floor the sender is on; the player's floor if not given
---@field replies? string[] up to three answers the player can send back from the inbox
---@field answer? fun(index: integer) called when the player picks a reply, this session; `Menus.onReply` covers later
---@field id? string the mod's own name for the message, handed to `Menus.onReply` handlers

---Sends the player a message. It lands with a chime, the sender's name in the side feed and an envelope by the
---minimap, its outline flashing gold until it's read, and waits in the Messages row on the Start Menu with every other mod's
---mail. Nothing arrives inside a dungeon or labyrinth: it lands once the player is back out. Kept with the save.
---@param message AincradMessageOut
function Menus.message(message)
    hook()
    run()
    wantsMessages = true
    local m = {
        id = message.id, from = message.from, text = message.text, kind = message.kind or "friend",
        floor = message.floor or floorNow(), replies = message.replies, answer = message.answer, sent = os.time(),
    }
    mail[#mail + 1] = m
end

---Handles replies to messages sent in an earlier session, whose `answer` functions are long gone: `handler(id,
---index)` gets the message's `id` and the picked reply. Register it when the mod starts.
---@param handler fun(id: string, index: integer)
function Menus.onReply(handler)
    hook()
    run()
    wantsMessages = true
    replyHandlers[#replyHandlers + 1] = handler
end

---Writes a line in the side feed, where the game says things like "A party member has fallen unconscious", with
---its chime. One line, like the game's own: longer text is cut short with "...". Takes rich text tags. Only this
---player sees it. Like `ask`, it waits until the hero is free, so a line
---sent during a load turns up once the wake-up scene is over, before any prompt that's waiting too.
---@param text string
function Menus.notice(text)
    run()
    feed[#feed + 1] = { text = text }
end

---@alias AincradTint "public"|"private"|"group"|"friend"

---@class AincradLine
---@field from string who's talking, shown over the bubble
---@field text string what they say, as plain text (tags show as typed); long lines wrap and the bubble grows
---@field kind? AincradTint the bubble's tint: public grey (the default), private yellow, group teal, friend pink

---Says something in the side feed as a chat bubble under the speaker's name, the way the game shows voices from
---somewhere else, for talk happening right now. Mail that waits to be read is `Menus.message`. Like `notice`, it
---waits until the hero is free and keeps its place among the notices.
---@param line AincradLine
function Menus.say(line)
    assert(TINTS[line.kind or "public"], "a line's kind is public, private, group or friend, not " .. tostring(line.kind))
    run()
    feed[#feed + 1] = { from = line.from, text = line.text, kind = line.kind or "public" }
end

return Menus
