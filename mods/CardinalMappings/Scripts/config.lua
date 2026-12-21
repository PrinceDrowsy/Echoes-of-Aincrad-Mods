return {
    -- On also writes UE4SS's header dump for Cardinal's hook search (find hooks). The game freezes for about a
    -- minute at the title screen while it writes, once per game update, and it takes about 60 MB.
    HOOKS = false,
    -- Ctrl plus this key saves where you stand (feet, facing and town) for Cardinal's new NPCs to stand there too.
    -- nil switches it off.
    SPOT_KEY = "F7",
    DEBUG_LOGS = false,
}
