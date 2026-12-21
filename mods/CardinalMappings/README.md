# Cardinal Mappings

Cardinal's little helper! (｀・ω・´)ゞ It writes the game's mappings file (`.usmap`), which Cardinal needs to read the game's data, and writes a fresh one after every game update so Cardinal never reads stale data. It contains no game files at all.

## Requirements

- [UE4SS for Echoes of Aincrad](https://www.nexusmods.com/echoesofaincrad/mods/7)

## Installing

Copy the `CardinalMappings` folder into `EchoesofAincrad/Binaries/Win64/ue4ss/Mods/` in your game folder. Start the game and wait at the title screen for about 15 seconds. The UE4SS log says "wrote new mappings for Cardinal" when it's done, and Cardinal picks up the file the next time it starts.

After that it sits quietly and does nothing until the game updates. It spots updates by Steam's build number, so even an update that only adds new game files counts. Want a new file anyway? Delete `dumped.txt` in the mod's folder.

## Header dump for hook search

Making UE4SS mods? Set `HOOKS = true` in `Scripts/config.lua` and the mod also writes UE4SS's header dump, which Cardinal's `find hooks` and `find handlers` search. Heads up: the game freezes for about a minute at the title screen while it writes (it's fine, I promise!), once per game update, and the dump takes about 60 MB. Delete `headers-dumped.txt` to force a new one.

## Spots for new NPCs

Cardinal can't see walls, so it has no idea whether a spot is a nice patch of grass or the inside of someone's house. (I found out the hard way: one test NPC was just a hand sticking out of a wall. ( ﾟдﾟ))

So walk there yourself! Stand where the NPC should stand, face the way they should face, and press **Ctrl+F7**. The UE4SS log says "saved this spot for Cardinal", and Cardinal's `new npc --at here` (or the New NPC window's button) puts the NPC right there. Change the key with `SPOT_KEY` in `Scripts/config.lua`, or set it to `nil` to switch it off.

## Uninstalling

Delete the `CardinalMappings` folder. It never touches your save.

## License

MIT.
