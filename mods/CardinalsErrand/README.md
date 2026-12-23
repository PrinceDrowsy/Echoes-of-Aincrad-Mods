# Cardinal's Errand

Lets the new NPCs that mods add actually talk to you, and keeps Aincrad's calendar for every mod! (｀・ω・´)

In Echoes of Aincrad, a townsperson only has something to say while their side story is running, and only main story scenes start side stories. So a mod's new NPC would just stand there forever, staring into space, on any save that's already past those scenes. Which is most of them. (´・ω・`) Cardinal's Errand starts the mods' side stories for you, so their NPCs get a "Talk" prompt on old saves and new ones alike.

It also keeps the Aincrad Calendar: one shared date with the books' tree months (Holly 24 is Christmas Eve), so holiday mods, festival shops and NPCs who only come on market day all agree on what day it is.

## How it works

Side stories numbered 90000 and up belong to mods. When a save loads, each one that hasn't started yet begins at its first step, the same way the game's own scenes start theirs. Stories already under way are left alone, and the game's own stories are never touched.

The first time a save loads with Errand, the game asks which calendar it should follow:

- **Real dates:** your PC's date and clock, sun included.
- **Aincrad days:** a day goes by in 36 minutes, with day and night in towns too.

The side feed says the date on every load and whenever the day turns. To switch later, use the **Calendar** row on the chest in your room. In co-op, everyone follows the host's date, and a guest's own save stays as it was.

## Requirements

- [UE4SS for Echoes of Aincrad](https://www.nexusmods.com/echoesofaincrad/mods/7)

## Installing

Copy the `CardinalsErrand` folder into `EchoesofAincrad/Binaries/Win64/ue4ss/Mods/` in your game folder.

## Uninstalling

Delete the folder. Your save keeps a little note of the stories it started and of its calendar, which the game simply ignores once Errand is gone.

## For mod authors

Give your NPC's side story an ID from 90000 up, with the first step where talking to them should start, and list Cardinal's Errand as a requirement on your mod page. That's it, no Lua needed! (ﾉ◕ヮ◕)ﾉ*:･ﾟ✧ Or let [Cardinal](https://github.com/PrinceDrowsy/Echoes-of-Aincrad-Mods/tree/main/cardinal)'s `new npc` build the whole NPC for you, side story and all.

For dates, Cardinal can put a line, a shop's goods or an NPC's stop on a holiday, a date or a weekday; its wiki's Aincrad Calendar page has the details. In Lua, `require("AincradCalendar")` gives you today's date. To test a festival out of season, set `PRETEND_DATE = "2022-12-24"` in `Scripts/config.lua` and every mod sees Christmas Eve, with the save's own calendar left alone. Goods on a date need Patch, so players run Patch after installing, as they do for mod items.
