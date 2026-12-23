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
local STEPS = { [13] = -1, [14] = 1, [15] = 1, [16] = -1, [17] = -1, [18] = 1, [19] = 1, [20] = -1 }
-- EMenuWidgetState::Close and ESlateVisibility
local CLOSING = 4
local COLLAPSED, HIDDEN = 1, 2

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

local notices = {}

local function write(text)
    local before = addresses("WBP_InformationDetail_C")
    ui():AddInformationMessage(NOTICE_HOST)
    for _, line in ipairs(FindAllOf("WBP_InformationDetail_C") or {}) do
        if not before[line:GetAddress()] then
            line.InformationText:SetText(FText(text))
        end
    end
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

-- By key, plus the keys in the order they were added: rows keep that order on screen.
local entries, order, installed = {}, {}, true
local shown -- the open menu's address and this copy's rows on it, by row index
local picks = {}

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

local function fill(menu, items, keys, offset, home)
    shown = { menu = menu:GetAddress(), rows = {}, home = home }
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
local function topicPicked(list)
    local npc = talkingWith
    if not npc or not topics[npc] then
        return
    end
    local row = list.ListAllItems[list.CurrentIndex + 1]
    local place = row and row:GetItemIndex() - TOPIC_ROWS
    local topic = place and place >= 1 and sharedTopics(npc)[place]
    local own = topic and topics[npc][topic.id]
    if own then
        picks[#picks + 1] = { pick = function() own.pick(npc) end }
    end
end

-- The Start Menu gets one more row on its rail, after the game's own, opening the home page. The rail's lists
-- can't grow from Lua, so the row is a fresh icon in a wrapper taken from a throwaway copy of the list, the only
-- place that wrapper's layout comes right. The Mod Menu and FastTravelMod make their rows the same way, which is
-- what lets all of them share one rail.
local MENU_ICON = "/Game/ROD/Widget/Console/MainMenu/WBP_Console_MainMenu_MenuIcon.WBP_Console_MainMenu_MenuIcon_C"
local MENU_LIST = "/Game/ROD/Widget/Console/MainMenu/WBP_Console_MainMenu_List.WBP_Console_MainMenu_List_C"
local HOME_NAME = "Mod pages"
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
local rail -- the address of the row this copy put in, if it did
local goHome = false

local function iconOf(wrapper)
    for i = 0, wrapper:GetChildrenCount() - 1 do
        local child = wrapper:GetChildAt(i)
        if child:IsA(StaticFindObject("/Script/ROD.RODMainMenuItemWidgetBase")) then
            return child
        end
    end
end

local function addRow(menu)
    local box = menu.MainMenu_List.Item_0.Slot.Parent.Slot.Parent
    -- One row however many mods carry this library: whoever comes first puts it in, and the rest find it.
    for i = 0, box:GetChildrenCount() - 1 do
        local icon = iconOf(box:GetChildAt(i))
        if icon and icon.MenuName:GetText():ToString() == HOME_NAME then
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
    local placed = wrapper:AddChildToCanvas(icon)
    placed:SetMinimum({ X = anchors.Minimum.X, Y = anchors.Minimum.Y })
    placed:SetMaximum({ X = anchors.Maximum.X, Y = anchors.Maximum.Y })
    placed:SetPosition({ X = position.X, Y = position.Y })
    placed:SetSize({ X = size.X, Y = size.Y })
    placed:SetAlignment({ X = alignment.X, Y = alignment.Y })
    placed:SetAutoSize(true)
    icon:SetItemIndex(box:GetChildrenCount() - 1)
    icon:SetOwnerInputWidget(menu.MainMenu_List)
    icon:SetInactive(false)
    icon:SetBlank(false)
    icon:SetInputEnable(true)
    icon:BP_SetInputInteractionEnable(true)
    icon:SetMenuName(FText(HOME_NAME))
    icon.MenuName:SetText(FText(HOME_NAME))
    local picture = StaticFindObject(HOME_PICTURE)
    if not valid(picture) then
        picture = LoadAsset(HOME_PICTURE)
    end
    icon.IconImage:SetBrushFromTexture(picture, false)
    rail = icon:GetAddress()
end

-- Only the real Start Menu, the one the game's world-space menu component owns. Display-only copies have no owner.
local function placeRows(address)
    for _, menu in ipairs(FindAllOf(MAIN_MENU) or {}) do
        if not address or menu:GetAddress() == address then
            local ok, owner = pcall(function() return menu.ParentComponent:Get() end)
            if ok and valid(owner) then
                addRow(menu)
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

local function mainList()
    local manager = ui()
    local menu = manager and manager:GetCurrentMenuWidget()
    if valid(menu) and menu:IsA(StaticFindObject("/Script/ROD.RODConsoleMainMenuWidgetBase")) then
        return menu.MainMenu_List
    end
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

local function pump()
    install()
    installTopics()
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
    if current or (#queue == 0 and #notices == 0 and #picks == 0 and not goHome) or not free() then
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
    for _, text in ipairs(notices) do
        write(text)
    end
    notices = {}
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
        if next(entries) and menu:IsA(StaticFindObject("/Script/ROD.RODGimmickMenuWidgetBase")) then
            label(menu)
        end
    end)
    NotifyOnNewObject("/Script/ROD.RODConsoleMainMenuWidgetBase", function(menu)
        if #homeEntries() > 0 and menu:GetFullName():find(MAIN_MENU, 1, true) then
            local address = menu:GetAddress()
            later(ROW_DELAY_MS, function()
                placeRows(address)
            end)
        end
    end)
    RegisterHook("/Script/ROD.RODConsoleMainMenuWidgetBase:EndSubMenu", function()
        if #homeEntries() > 0 then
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
        local list, main = self:get(), rail and mainList()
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
        if shown and shown.home and menu:GetAddress() == shown.menu then
            menu.TitleHeaderWidget.MenuTitle:SetText(FText(HOME_NAME))
        end
    end)
    RegisterHook("/Script/ROD.RODInputWidgetBase:OnInputButtonDown", function(self, _, kind)
        local widget, button = self:get(), kind:get()
        if rail and VERTICAL[button] and widget:IsA(StaticFindObject("/Script/ROD.RODMainMenuItemWidgetBase"))
            and stepRail(widget, VERTICAL[button], kind) then
            return
        end
        -- The game only answers Confirm and Back on its own rows, so on the framework's row both are handled here:
        -- Confirm opens the home page, Back leaves the Start Menu like it does from any other row.
        if (button == ACCEPT or button == BACK) and widget:GetAddress() == rail then
            goHome = button == ACCEPT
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
                picks[#picks + 1] = entry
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

---Writes a line in the side feed, where the game says things like "A party member has fallen unconscious", with
---its chime. Takes rich text tags. Only this player sees it. Like `ask`, it waits until the hero is free, so a line
---sent during a load turns up once the wake-up scene is over, before any prompt that's waiting too.
---@param text string
function Menus.notice(text)
    run()
    notices[#notices + 1] = text
end

return Menus
