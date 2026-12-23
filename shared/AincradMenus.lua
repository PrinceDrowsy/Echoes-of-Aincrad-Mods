-- Native windows for mods: prompts and notices drawn with the game's own widgets, sounds and controls, so a mod's
-- question looks like the System asking and not like a stranger's popup. Every mod runs its own copy, so the shared
-- state lives in the game itself: a prompt waits until no window at all is open, whoever's it is.
local Menus = {}

local LIBRARY = "/Script/ROD.Default__RODWidgetBPFunctionLibrary"
local OPTION = "/Game/ROD/Widget/Cockpit/Information/WBP_DialogWindow_OptionItem.WBP_DialogWindow_OptionItem_C"
-- A stock Confirm/Back window with no text of its own, so nothing of the game's flashes up before ours goes in.
-- The game's own dialog window would be the obvious pick, but it runs a native countdown that answers for you
-- after 20 seconds. Bossy. (￣ヘ￣)
local HOST = "MenuItemName_040202"
-- A stock side feed line with the database chime; its text is swapped for ours on the frame it's made.
local NOTICE_HOST = "InformationMessage_1017"
local MOVE_SOUND = "Play_UI_InventoryMenu_Move"
local CHECK_MS = 250

-- EInputButtonKindInWidget. Arrow keys arrive as the d-pad.
local ACCEPT, BACK = 1, 2
local STEPS = { [13] = -1, [14] = 1, [15] = 1, [16] = -1, [17] = -1, [18] = 1, [19] = 1, [20] = -1 }
-- EMenuWidgetState::Close and ESlateVisibility::Collapsed
local CLOSING = 4
local COLLAPSED = 1

local function valid(object)
    return object ~= nil and object:IsValid()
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
end

local function open(prompt)
    local before = addresses("RODMessageWindowWidget")
    StaticFindObject(LIBRARY):SetMessageWindowMenu(FindFirstOf("RODInGamePlayerController"), HOST, {})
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
    local controller = FindFirstOf("RODInGamePlayerController")
    for i, label in ipairs(prompt.options) do
        local item = StaticFindObject("/Script/UMG.Default__WidgetBlueprintLibrary"):Create(controller, option, controller)
        item.OptionName:SetText(FText(label))
        item:SetItemIndex(i - 1)
        item:OnLeaveHover()
        row:AddChild(item)
        prompt.rows[i] = item
    end
    prompt.focus = 1
    focus(prompt, math.min(prompt.start or 1, #prompt.options))
    prompt.window = window
    current = prompt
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

local function pump()
    if current and not (valid(current.window) and current.window:IsInViewport()) then
        -- Torn down without a close, as a load does to every window.
        table.insert(queue, 1, current)
        current = nil
    end
    if current or (#queue == 0 and #notices == 0) or not free() then
        return
    end
    for _, text in ipairs(notices) do
        write(text)
    end
    notices = {}
    if #queue > 0 then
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
    RegisterHook("/Script/ROD.RODInputWidgetBase:OnInputButtonDown", function(self, _, kind)
        local prompt = current
        if not prompt or self:get():GetAddress() ~= prompt.window:GetAddress() then
            return
        end
        local button = kind:get()
        if button == ACCEPT or button == BACK then
            prompt.pressed = button
            return
        end
        local step = STEPS[button]
        local index = step and math.max(1, math.min(#prompt.rows, prompt.focus + step))
        if index and index ~= prompt.focus then
            focus(prompt, index)
            prompt.window:PostEvent(FName(MOVE_SOUND))
        end
    end)
    -- The window closes itself on Confirm and Back; this is where it says so.
    RegisterHook("/Script/ROD.RODMenuWidgetBase:PreCloseMenu", function(self)
        local prompt = current
        if not prompt or self:get():GetAddress() ~= prompt.window:GetAddress() then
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

---Writes a line in the side feed, where the game says things like "A party member has fallen unconscious", with
---its chime. Takes rich text tags. Only this player sees it. Like `ask`, it waits until the hero is free, so a line
---sent during a load turns up once the wake-up scene is over, before any prompt that's waiting too.
---@param text string
function Menus.notice(text)
    run()
    notices[#notices + 1] = text
end

return Menus
