# Smooth Sailing

Are you tired of closing the same notice every single time you start the game? Of scrolling through the whole Death Game speech again for your fifth character? (´-ω-`) Smooth Sailing takes chores like those out of Echoes of Aincrad, without touching its challenge. Each fix has its own switch, so you keep the ones you like.

## What it changes

**Short Death Game warning.** Instead of the long explanation, you get the game's own "Are you sure you wish to play on Death Game mode?" line plus the warning box about lost saves and system stability. No long tips to scroll through, but the choice still can't be undone, so the important part stays! If you'd rather keep the full warning, switch this off and it scrolls three times faster instead.

**No more autosave and name notices.** The autosave notice at every startup and the "Enter the player character's name" notice before every new character get closed for you. The little autosave icon in the corner stays, since that one's the real warning not to quit mid-save.

**Tutorials that don't stop the game.** Tutorial windows don't pop up and pause everything anymore. Each one becomes the game's own quiet hint instead: its short guide text shows for 6 seconds, and the full tutorial still lands in the tutorial library in the menu, so nothing is lost. ( •̀ ω •́ )✧ This part is a pak built with [Cardinal](../../cardinal) from `SmoothSailing.json`, and it covers 30 of the game's 42 tutorial steps so far. The other 12 show several tutorials at once and need a Cardinal feature that isn't done yet.

Everything you see is the game's own text, so it works in every language the game has.

More fixes are on the way!

## Requirements

- [UE4SS for Echoes of Aincrad](https://www.nexusmods.com/echoesofaincrad/mods/7)
- Optional: [Mod Menu](https://www.nexusmods.com/echoesofaincrad/mods/84), to change the settings in game

## Installing

Copy the `SmoothSailing` folder into `EchoesofAincrad/Binaries/Win64/ue4ss/Mods/` in your game folder.

## Settings

With Mod Menu, the settings change live, no restart needed. Without it, they're in `SmoothSailing/Scripts/config.lua`.

- **Smooth Sailing on** (`ENABLED`, on by default). Turns every change off at once.
- **Short Death Game warning** (`SHORT_DEATH_GAME_WARNING`, on by default).
- **Skip the autosave and name notices** (`SKIP_NOTICES`, on by default).
- **Full Death Game warning scroll speed** (`WARNING_SCROLL_SPEED`, 60 by default). The game's own speed is 20, so it's slooow.
- **Extra logging** (`DEBUG_LOGS`, off by default). Only useful for bug reports.

## Compatibility

It only touches these windows while they're open, so it should get along with most mods. If a game update changes the warning window, the mod turns itself off, says so in the UE4SS log, and you simply get the full warning as usual. A notice that refuses to close is left for you to close.

## Uninstalling

Delete the `SmoothSailing` folder. It never writes to your save, so you can remove it at any point.

## License

MIT, and the source is right here on GitHub.
