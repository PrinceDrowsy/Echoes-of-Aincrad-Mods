# Beta Grace

In the books, the death game doesn't start until the beta test is over. Everyone gets their fun little beta, and THEN Kayaba drops the bomb. (ﾟДﾟ;) In Echoes of Aincrad's Death Game mode though, dying in the beta part of the story already deletes your save, before the death game has even started!

Beta Grace fixes that. In Death Game mode, dying during the beta won't delete your save anymore, so you can learn the ropes in peace. Once the beta is over, Death Game is exactly as merciless as it always was. ( ˘ω˘ )

## How it works

The game already keeps a list of quests where a death doesn't count for Death Game. Beta Grace just adds the beta quests to that list while the game runs, so a death there restarts the quest like in normal mode instead of ending your run. Your save keeps its Death Game status the whole time.

It reads which quests belong to the beta from the game itself, not from a list I typed in, so it should keep working after game updates. If an update ever changes things too much, it turns itself off and says so in the UE4SS log instead of guessing.

## Requirements

- [UE4SS for Echoes of Aincrad](https://www.nexusmods.com/echoesofaincrad/mods/7)
- Optional: [Mod Menu](https://www.nexusmods.com/echoesofaincrad/mods/84), to flip the protection on and off in game

## Installing

Copy the `BetaGrace` folder into `EchoesofAincrad/Binaries/Win64/ue4ss/Mods/` in your game folder. That's it!

## Settings

With Mod Menu, both settings change live, no restart needed. Without it, they're in `BetaGrace/Scripts/config.lua`.

- **Protect Death Game saves during the beta** (`ENABLED`, on by default). Turn it off if you want the risk back. Brave! (•̀ᴗ•́)و
- **Extra logging** (`DEBUG_LOGS`, off by default). Only useful for bug reports.

## Compatibility

It only changes one list in the game's settings while the game runs, so it should get along with most mods. Seamless Aincrad stays off during the beta, so the two never overlap. A mod that opens up the field during the beta would need more, though: a death outside a quest there isn't covered.

## Uninstalling

Delete the `BetaGrace` folder. Beta Grace never writes to your save, so you can remove it at any point. From then on, a death during the beta deletes a Death Game save again, like in the unmodded game.

## License

MIT, and the source is right here on GitHub.
