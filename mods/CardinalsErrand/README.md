# Cardinal's Errand

Lets the new NPCs that mods add actually talk to you! (｀・ω・´)

In Echoes of Aincrad, a townsperson only has something to say while their side story is running, and only main story scenes start side stories. So a mod's new NPC would just stand there forever, staring into space, on any save that's already past those scenes. Which is most of them. (´・ω・`) Cardinal's Errand starts the mods' side stories for you, so their NPCs get a "Talk" prompt on old saves and new ones alike.

You only need it if a mod asks for it. On its own it does nothing at all.

## How it works

Side stories numbered 90000 and up belong to mods. When a save loads, each one that hasn't started yet begins at its first step, the same way the game's own scenes start theirs. Stories already under way are left alone, and the game's own stories are never touched.

## Requirements

- [UE4SS for Echoes of Aincrad](https://www.nexusmods.com/echoesofaincrad/mods/7)

## Installing

Copy the `CardinalsErrand` folder into `EchoesofAincrad/Binaries/Win64/ue4ss/Mods/` in your game folder.

## Uninstalling

Delete the folder. Your save keeps a little note of the stories it started, which the game simply ignores once the mods that added them are gone.

## For mod authors

Give your NPC's side story an ID from 90000 up, with the first step where talking to them should start, and list Cardinal's Errand as a requirement on your mod page. That's it, no Lua needed! (ﾉ◕ヮ◕)ﾉ*:･ﾟ✧ Or let [Cardinal](https://github.com/PrinceDrowsy/Echoes-of-Aincrad-Mods/tree/main/cardinal)'s `new npc` build the whole NPC for you, side story and all.
