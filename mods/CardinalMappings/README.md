# Cardinal Mappings

A companion mod for Cardinal. It writes the game's mappings file (`.usmap`), which Cardinal needs to read the game's data, and writes a new one after each game update. It contains no game files.

## Requirements

- [UE4SS for Echoes of Aincrad](https://www.nexusmods.com/echoesofaincrad/mods/7)

## Installing

Copy the `CardinalMappings` folder into `EchoesofAincrad/Binaries/Win64/ue4ss/Mods/` in your game folder. Start the game and wait at the title screen for about 15 seconds. The UE4SS log says "wrote new mappings for Cardinal" when it's done, and Cardinal picks up the file the next time it starts.

On later launches it does nothing unless the game has updated. It spots updates by Steam's build number, so even an update that only adds new game files counts. To force a new file, delete `dumped.txt` in the mod's folder.

## Header dump for hook search

Making UE4SS mods? Set `HOOKS = true` in `Scripts/config.lua` and the mod also writes UE4SS's header dump, which Cardinal's `find hooks` and `find handlers` search. The game freezes for about a minute at the title screen while it writes, once per game update, and the dump takes about 60 MB. Delete `headers-dumped.txt` to force a new one.

## Uninstalling

Delete the `CardinalMappings` folder. It never touches your save.

## License

MIT.
