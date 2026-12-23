# Your first NPC, from hello to her own quest

Let's make someone together! This walks through one NPC, Ayla, from a copy of a Horunka villager to a woman with her own words, a choice that matters, and a quest. Each step shows the window way and the command line way. Every detail lives in [Cardinal's README](https://github.com/PrinceDrowsy/Echoes-of-Aincrad-Mods/tree/main/cardinal#adding-npcs), so this page keeps to the path. ヽ(・∀・)ﾉ

## 1. Make her

On the Tables tab, open a town's NPC list (`Other/DT_NPC_002` is Horunka), select the villager to copy and press **New NPC from this row...**. She looks like that villager, stands in their town, and gets her own ID from 90000.

For where she stands, walk there in game: with Cardinal Mappings installed, stand on the spot, face the way she should face, and press **Ctrl+F7**. Then press **Where I stood in game**. A spot typed by hand can land inside a wall, and all you'll see is a hand sticking out of it.

Give her a **Name**, and her lines start with it, the way subtitles say who's talking.

> `new npc MyMod.json --from 2004 --at here --name Ayla`

**Pick her ID once and keep it.** A save remembers how far each NPC's story got by ID, so a different NPC under an old ID can get stuck.

## 2. Her look

On the Mod tab, select her `NPCData_` asset and press **NPC look...**: head, hair, outfit, eyes, body sliders and every colour. The first new mesh gives her parts of her own, so the villager you copied keeps their face.

> `npc look MyMod.json 90000 CustomColorHairR=2C231E` · `npc choices HeadMesh` lists what a slot can be

## 3. Her words

She starts with Cardinal's starter conversation: a greeting and a goodbye, in words of her own. Find it on the Scripts tab under **Your mod**, and rewrite the lines on the Text tab.

To add a line, right-click one and pick **Add a line after this one...**. Give it a **bark**: one of the short voiced lines her actor already recorded, a "Hm?" or a laugh. Press ▶ to hear each one. The bark plays with her mouth moving, while your whole text stays up to be read. A line can be silent too, but only when you pick that on purpose.

> `barks 2004` lists the barks of the voice she copied · `new line MyMod.json --script Flow_npc_90000 --after STEP --text "Hm? Oh, hello there." --voice KEY`

Find a line's step number on the Scripts tab, or with `find steps`.

## 4. A choice that matters

Right-click her line and pick **Add dialogue options after this line...**: two to four options, each with an answer from her if you like. The player says their pick out loud, in the voice they chose in the creator, with a nod or a shake of the head if you want one.

Tick **Remember the pick as** and name it, like `helped`. The save keeps the first answer.

> `new choice MyMod.json --script Flow_npc_90000 --after STEP --options "Sure, I'll help.|Not now." --remember helped`

## 5. Paying it off, floors later

Any new line, in her scene or one much later, can tick **Only if the player picked option** 1 of `helped`. It's said for that pick and skipped for the others, so Ayla can thank you three floors on. (｀・ω・´)

> `new line ... --if helped=1`

Lines can wait for a day of the year too, like Christmas Eve: see the [Aincrad Calendar](calendar).

## 6. When and where she shows up

On the Mod tab, select one of her assets and press **NPC schedule...**: her stops over the story, each a stretch of the main story with a spot of its own. She's gone between stops, the way the game's own villagers come and go.

## 7. Her own quest

On the Tables tab, open **Quests**, select a side quest and press **New quest from this row...**. Then, when you make Ayla, pick it under **Gives a quest**. She offers it, asks again after a no, and thanks you when it's done, in words you can rewrite. Change what the quest asks on its **Quest page...** (Mod tab).

> `new quest MyMod.json --from 20020 --name "Ayla's Errand"` · `new npc MyMod.json --from 2004 --at here --name Ayla --gives 20900`

## 8. Sharing her

Build your mod as usual. Players need two things besides it: **Cardinal's Errand**, which starts every modded NPC's story when a save loads, and a press of **Patch**, so the game finds her new assets.

## Writing it right

- Pick a bark from the voice she copied. A bark from someone else comes out of her mouth in their voice.
- Keep lines short enough to read while the bark plays. The game gives a line a reading time by its length.
- Never leave a line silent by accident: give it a bark, or mark it silent on purpose.
- Keep her ID forever once you've shared her.
- People in Aincrad say tree months, not "September": see [Time and the calendar](lore-time). The [canon lore](lore) pages help her sound like she lives there.
- Players need Cardinal's Errand and Patch. Say so on your mod page.
