# Echoes of Aincrad modding

Welcome to my workshop! ヽ(・∀・)ﾉ This is where all my Echoes of Aincrad mods and modding tools live, from the first idea to the release. The big dream: make Aincrad feel more like the one from the books, and make modding this game easy enough that anyone can join in.

## What's here

- **[Cardinal](cardinal)**, the Cardinal System: a modding tool in the spirit of Skyrim's Creation Kit. Browse the game's data, change it, add new items, towns, creator parts, NPCs and dialogue, and build it all into a mod with one button. No Unreal knowledge needed!
- **[Beta Grace](mods/BetaGrace)**: in Death Game mode, dying during the beta won't delete your save anymore, just like in the books.
- **[Smooth Sailing](mods/SmoothSailing)**: chores out, challenge in. Shorter Death Game warning, no repeat notices, tutorials that don't pause the game.
- **[Cardinal's Errand](mods/CardinalsErrand)**: lets the NPCs that mods add actually talk to you, on old saves too.
- **[Cardinal Mappings](mods/CardinalMappings)**: Cardinal's helper that keeps its mappings fresh after every game update.
- **[Hand Mirror](https://github.com/PrinceDrowsy/Hand-Mirror)** has a home of its own: a character creator in the spirit of RaceMenu, made together with summonxp.

And there's lots more on the way, VR included. It's a long list! (๑•̀ㅂ•́)و✧

One rule for all of it: **never patch the exe.** Every change happens through paks or at runtime, so removing a mod always undoes it.

Everything below is for working on the mods themselves.

## Local layout

None of these folders are committed. They hold third-party binaries, the AES key and data pulled from the game, none of which belong on GitHub.

- `tools/`: retoc, repak, FModel, UAssetGUI, UEVR, AESDumpster and the UE4SS build. The key lives in `tools/_private/aes-key.txt`.
- `dumps/`: the `.usmap`, UE4SS object dump, UHT headers and full asset list, one set per game build.
- `backups/`: saves and config from before modding started.

## Testing

`dev.ps1` deploys mods, snapshots and restores saves, launches the game and keeps old UE4SS logs; the top of the script lists every command. Launch with `.\dev.ps1 play`, because launching from Steam directly overwrites the last log. (ノ_<)

No-Intro (Nexus mod 3) stays in `~mods` during testing to skip the start-up logos.

`mods/DevTools` adds hotkeys for throwaway characters. Output goes to the UE4SS log.

| Key | Action |
|---|---|
| Ctrl+F5 | Log quest, Death Game and map state, and the received quests |
| Ctrl+F6 | Log `CanSwitch` and call `PlaySwitchAction` if it's allowed |
| Ctrl+F7 | Show a test chat message with custom text |
| Ctrl+F8 | Start the quest set in `START_QUEST` |
| Ctrl+F9 | Complete the current quest |
| Ctrl+F10 | Log body values and step the belly morph through test values, live meshes only |
| Ctrl+F11 | The same for belly, butt, hips, thighs, arms, forearms and legs together |
| Ctrl+F12 | Log a mark. `dev.ps1 bench` reports the time between the first two as the load time |
| Ctrl+Shift+1 | Add 10,000 Col |
| Ctrl+Shift+2 | Give the item set in `GIVE_ITEM` (category number and ID, as Cardinal shows them) |
| Ctrl+Shift+3 | Add 5,000 experience |
| Ctrl+Shift+4 | Toggle noclip, if the game still has its cheat manager |
| Ctrl+Shift+5 | Receive the quest set in `GIVE_QUEST`, as if an NPC handed it out (a `QST_Free_` number) |
| Ctrl+Shift+6 | Jump the main story to the step in `SET_STORY`. Throwaway saves only |
| Ctrl+Shift+7 | Release outfit dyeing before its side story does. Open the equipment menu after, not before |
| Ctrl+Shift+8 | Set the side story in `SET_SIDE_STORY` to its progress step, as a quest giver's conversation would. Throwaway saves only |
| Ctrl+Shift+9 | Jump the main story to the hand mirror scene. Load the save again to play it and reach the character creator. Throwaway saves only |

The cheats write to the save and are for solo play only. The game has anti-cheat for online play, so keep them far away from it!

`shared/` holds the code every mod uses. `dev.ps1 deploy` copies it into the mod's `Scripts` folder, so each mod still installs on its own.

## Docs

- `docs/aincrad-calendar.md`: Aincrad's tree months, where they come from, and how mods should write dates
- `docs/hangers.md`: mod items without ID conflicts
- `docs/performance-notes.md`: performance measurements

## Game install

UE4SS is eluwave's build from Nexus (mod 7), the one the rest of the scene targets. The official build is reported to fail its startup scan on this game (RE-UE4SS#1283). Its LoadMap hook is switched off on purpose. To remove UE4SS, delete `dwmapi.dll` and `ue4ss/` from `EchoesofAincrad/Binaries/Win64`. Pak mods go in `EchoesofAincrad/Content/Paks/~mods`.

## After a game update

Run AESDumpster again in case the key changed, then make fresh mappings and dumps in a new `dumps/` folder. Calling `DumpUSMAP()` and `GenerateUHTCompatibleHeaders()` from a UE4SS Lua mod produces them.

## FModel

Set the game directory to `EchoesofAincrad/Content/Paks` and the UE version to `GAME_UE5_3`, add the AES key, and point the local mapping file setting at the `.usmap` in `dumps/`.
