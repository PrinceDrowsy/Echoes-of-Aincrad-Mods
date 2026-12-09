日本語の説明はページの下にあります♪ ↓

# Description

Do you want to make mods for Echoes of Aincrad, but bounce right off of Unreal's tools? Are you tired of digging through thousands of files in FModel just to find out how much a sword costs? (╯°□°)╯ Do you just want to see how the game is put together? The Cardinal System, or Cardinal for short, is a modding tool for Echoes of Aincrad in the spirit of Skyrim's Creation Kit. Right now it lets you browse the game's data in plain, searchable tables, read its story scripts as plain sentences, change the values and text you want (one at a time, from a spreadsheet, or a whole column at once), add entries to the lists inside them, like a new drop, add brand-new items and creator parts, swap the game's textures and icons for your own or add new ones, build them into a mod with one button, merge mods that would otherwise fight over the same files, find everything that uses an item, see exactly what each game update changed, and explore both floors on a map, all from your own copy of the game. ヽ(・∀・)ﾉ

The goal is for anyone to be able to make mods for this game without having to learn Unreal first, and every version from here on brings it a step closer. (ง •̀_•́)ง

# Features

- **Data browser:** items, enemies, skills, quests, the character creator's parts and palettes, and every other data table in the game, 233 tables in all, shown as plain tables with names pulled from the game's own text, in whichever of its languages you like. Search any of them, and export them to CSV or JSON.
- **Scripts tab:** the game's story events, quests and tutorials, told as plain sentences with the real dialogue in between, like "The quest's progress moves on" and "The quest succeeds." Find any line or step across every script at once. Characters stay as numbers until the subtitles first say their name, so browsing never spoils a reveal (unless you tick Show real names). Right-click a line to edit it in the Text tab. (o´▽`o)
- **Used by:** right-click any row or value and see everything in the game that refers to it: the shops, drops, recipes, quests and story scripts that hand out or ask for an item, or every place a character, text key or texture shows up. Double-click a result to jump straight there. Super handy before you change something and wonder what else it breaks! (￣ー￣)ゞ
- **Editing and one-button mod building:** double-click a value in the tables to change it, and build your changes into an installable mod with one button, or drop it straight into your mods folder. (ﾉ´ヮ`)ﾉ*: ･ﾟ
- **Spreadsheets:** export a table, change whatever you want in Excel or LibreOffice, and import it back. Every value you changed becomes a change in your mod, and nothing else does. (ﾟ∀ﾟ)
- **Value rules:** one rule instead of a hundred clicks, like every blunt weapon's attack x1.2 or every price -20%. Right-click a column, write the change, and pick which rows it's for. Rules are worked out again every time you build, so they even cover things a game update adds, and anything you've changed by hand keeps your value. ٩(◕‿◕)۶
- **Lists inside rows:** lots of rows hold lists, like what a chest gives or which loot an enemy rolls for. Right-click one in the Tables tab and pick **List entries** to change any entry's fields, or add a new entry on the end, copied from one the game already has. A brand-new Kobold drop with its own weight? That's one list entry! (ﾉ≧∀≦)ﾉ Built and checked against the game's files; the in-game drop test is next on my list.
- **Clean:** one button finds changes in your mod that just set something to what the game already has (a game update can do that to you!) and strips them, like xEdit's cleaning, so your mod only touches files it really changes.
- **Text editing:** rename items, rewrite descriptions, fix that one line that's always bugged you, in any of the game's 15 languages, with the English right next to it so you never lose your place. (✿◠‿◠)
- **Translating:** export a whole language to a spreadsheet, translate it, and import it straight back as a mod. Cardinal even points out any lines whose English changed since you exported, so nothing slips through the cracks after an update.
- **New items:** pick an item in one of the item tables, hit **New item from this row**, and you've got a brand-new one that starts as a copy of it, with its own ID, name and description. Tweak its stats right in the table, and translate it on the Text tab if you like (every language shows your English until you do). Give it an icon of its very own with The Seed, then get it to players by adding it to a chest or an enemy's drops (see Lists below), making a recipe craft it, or handing it to yourself with a dev mod. Shops can't be written yet, sorry! ( ´ ▽ ` )ﾉ Anything craftable has to keep its ID at 65,535 or below, since the game stores recipes as 16-bit numbers, so Cardinal stops you before you go over. New items are tested in the game, and so is taking them back out: remove the mod and your save still loads, the game just quietly drops the item. (The heal crystals, Col, spheres and skill points aren't offered, since those are pickups you use on the spot, so a copy could never end up in your inventory.)
- **New assets, like towns:** add a copy of a game asset under its own name, and the game treats it as brand new. A copy of a town plus a new row in the town list gives you a new entry in the warp menu, and yes, we've warped there! (ﾉ◕ヮ◕)ﾉ*:･ﾟ✧ For towns there's a **New town from this row** button: pick a town in the town list, give the new one an ID and a name, and it shows up in the warp menu under that name. It shares the original town's map for now, since new maps need the Unreal kit.
- **New creator parts:** add new pupils, eyebrows, eyelines, noses and jaws to the character creator as options of their own, next to the originals, instead of replacing them. Each starts as a copy of an existing part, or points at a mesh you made yourself. New pupils and eyebrows are tested in the game; the other kinds work the same way but haven't been tried in game yet.
- **Weapons and shields with their own model:** a new weapon or shield made with New item gets its own model asset, so it can show a mesh you made for it instead of borrowing (and replacing!) an existing weapon's. Tested in the game: a test mace swung a Steel Hammer's model just fine! (・∀・)ノ Cardinal also copies the weapon's upgrade row, which the game needs (without one, equipping it crashes the game), and skips the IDs the DLC weapons use, even if you don't own the DLC.
- **The Seed (Unreal kit):** replace the game's textures, like item icons, with your own images, or add brand-new ones, like an icon for a new item. It has its own tab: start or open a project, drop your PNGs into its Textures folder, see what each image will become, and build or install it with one button. Cardinal reads the original texture's settings from your game (a brand-new one copies its neighbours', so it fits right in), has Unreal Engine 5.3 import and cook your image to match, and installs the mod. You never open Unreal yourself, it just needs to be installed (it's free). Tested in the game with a new Iron Ingot icon and a test mace's very own icon! (ﾉ◕ヮ◕)ﾉ*:･ﾟ✧
- **Merging:** mods that change the same game file normally just overwrite each other, so only one of them works. Cardinal keeps your mods as lists of changes instead, and can merge as many as you like into one patch where they ALL work. If two mods set the same value, you decide which one wins by putting them in order. This goes double for text mods, since the game keeps each language in a single file, so every text mod in the same language needs merging. ٩(ˊᗜˋ*)و
- **Conflict checker:** scans every mod you have installed, made with Cardinal or not, and tells you which ones replace the same files and which copy the game will actually load. No more guessing why a mod isn't doing anything! It also shows which game version each Cardinal mod was built for, and warns you when one is older than your game, since an outdated mod can quietly undo what an update changed in the files it replaces.
- **Game updates:** Cardinal saves a snapshot of the game the first time it opens each version, so after an update you can see every value and line of text it changed, in every language, before your mods break. Search it, or export it to a spreadsheet. It can also re-check your mods against the new version and tell you if anything they change has moved or disappeared, then rebuild them fresh. (๑•̀ㅂ•́)و✧
- **Map viewer:** both floors, drawn from the game's own map data, with every region in its own color. Zoom, pan, and hover over any spot to see what's there. You can also light up every part of the map your installed mods replace, colored by which mod wins there.
- **Developer layers:** the game shipped with some of its level designers' planning notes still inside it, like how big each kind of fight is meant to be, where chests go, where the barriers sit, and the color legend for their rough layouts. Tick them on and off in a checklist to see how the floors were planned. (・∀・)
- **Command line:** nearly everything the window does also works without it, so scripts (and mod managers) can pull the game's data or build mods on their own. The file formats are documented in the README.
- **Your game, your files:** Cardinal reads everything from your own copy of the game. It never ships any of the game's files or its encryption key.

# For players: the Patch button

Mods that add brand-new things, like towns or quests, need the game's asset registry to know about them, and only one mod can replace that file. So if you use any mods made with Cardinal that add new things, open Cardinal after installing or removing them and press **Patch new assets** right on the setup screen. You only need three things filled in for it: the Paks folder, the AES key and Oodle (Cardinal walks you through each one), no mappings. It takes a moment, and it puts every mod's new stuff into one patch so they all work together instead of hiding each other. That's the only thing you ever need Cardinal for as a player! (๑•̀ㅂ•́)و✧ Mod managers can run it for you too, with `Cardinal.exe patch`.

And hey, while you're in there, poke around the tables for a bit. That's how a lot of modders got started. (*´꒳`*)

# Planned Features

- Hangers: mod items that never need an ID number, so mods can't clash with each other or with the DLC. The first two in-game tests passed! The whole plan is [on GitHub](https://github.com/PrinceDrowsy/Echoes-of-Aincrad-Mods/blob/main/docs/hangers.md).
- More from The Seed: new models, and outfits as new items next to the originals.
- A spoiler shield that reads your save and hides quests, enemies and story past where you are.
- Outfit fitting for body replacers, in the spirit of BodySlide and Outfit Studio.
- A quest and dialogue editor.
- A location editor for building new places out of the game's own assets.
- A VRoid and VRM pipeline, so you can bring your own hair, outfits and accessories into the game.

# Requirements

- Windows, 64-bit.
- Echoes of Aincrad.
- The game's AES key. Cardinal can't include it (´・ω・`), so you'll need to get it from your own copy with [AESDumpster](https://github.com/GHFear/AESDumpster/releases). Cardinal explains how on its setup screen.
- **Optional:** [UE4SS](https://www.nexusmods.com/echoesofaincrad/mods/7), for the Cardinal Mappings companion mod.
- **Optional:** Unreal Engine 5.3 (free, from the Epic Games launcher), only for The Seed.

# Installation

1. Download the main file and extract the whole folder wherever you like. Don't run it from inside the zip.
2. Download Cardinal Mappings from the optional files, and put the `CardinalMappings` folder in `EchoesofAincrad/Binaries/Win64/ue4ss/Mods/`.
3. Start the game and wait at the title screen for about 15 seconds. That's when Cardinal Mappings writes the file Cardinal needs to read the game's data. It writes a fresh one by itself after every game update, so you only have to do this once. ( ˘ω˘ )
4. Open `Cardinal.exe` and fill in the setup screen. It finds your game by itself, so all you need to do is paste in your AES key and hit the Oodle download button (or pick your own Oodle DLL, if you have one).
5. Done! Go nuts poking around Aincrad's insides. (ﾉ´ヮ`)ﾉ*: ･ﾟ

If you'd rather not use Cardinal Mappings, you can make the mappings file yourself with UE4SS's `DumpUSMAP()` and pick it on the setup screen instead.

If you downloaded Cardinal Mappings before 0.5.2, please grab it again! The older versions were missing a file, so they never started and never wrote the mappings. Sorry about that! (・_・;)

# Spoilers

Cardinal shows EVERYTHING in the game's data, including enemies, quests and areas you might not have reached yet, and the Scripts tab tells the whole story, ending included. Names stay hidden until the subtitles say them, but the events themselves don't. If you're still on your first playthrough, keep that in mind before you go browsing. (・_・;) A spoiler shield that hides everything past where your save is at is planned.

# Compatibility

Cardinal never touches your saves or the game's own files. The only things it ever writes into your game folder are mods you built and the registry patch, both into `Paks\~mods`, and only when you hit the button. Cardinal Mappings is a tiny UE4SS mod that does nothing at all unless the game has updated, so it should work alongside any other mod. (￣▽￣)

# Antivirus and SmartScreen

Cardinal isn't signed, since signing certificates cost money I'd rather not spend on a free tool. That means Windows SmartScreen or your antivirus might warn you the first time you run it, even though it's clean. (´・ω・`) If you want to be sure, check that your download matches the SHA-256 below, or read the [source code on GitHub](https://github.com/PrinceDrowsy/Echoes-of-Aincrad-Mods) and build it yourself. Please never turn off your security software just to run a mod tool!

SHA-256 of Cardinal.exe (0.7.0): 66D125B43383C7B01951F183BBCCD831EC6ADE183F6B868EFEB48A5BDA6BE46A

Cardinal has no auto-updater, no telemetry and no background connection. It only goes online when you press the Oodle download button, or the first time you build a mod.

# Made a mod with Cardinal?

That's the best thing I could hear! (*´▽`*) If you share a mod you made with Cardinal, please credit it on your mod page with a link back here. It isn't required, but it really helps: players and modders find the tool through your mod, and the more people make mods, the more fun Echoes of Aincrad gets for everyone. Something this short is plenty:

```
Made with The Cardinal System: https://www.nexusmods.com/echoesofaincrad/mods/102
```

And tell me about it in the comments, I'd love to see what you make!

# Bugs

If a table looks wrong, the map doesn't line up, or Cardinal won't open your game, please let me know through the bug reports tab of this mod page. Screenshots help a ton, and so does the **Copy diagnostic info** button at the bottom of Cardinal's window. It copies your Cardinal and game versions and which mods you have installed, and never your key or anything about your PC. m(_ _)m

# Credits

- [CUE4Parse](https://github.com/FabianFG/CUE4Parse), the library FModel is built on, which does the heavy lifting of reading the game's files. Its license is included with Cardinal.
- [UAssetAPI](https://github.com/atenfyr/UAssetAPI) by atenfyr, which Cardinal uses to edit game assets for your mods.
- [retoc](https://github.com/trumank/retoc) and [repak](https://github.com/trumank/repak) by Truman Kilen and friends, which pack your mods into files the game can load. Both ship with Cardinal, unchanged.
- Every other library Cardinal uses, and all their licenses, are listed in THIRD_PARTY_NOTICES.md and the licenses folder in the download.
- [Terrain Inspector](https://www.nexusmods.com/skyrimspecialedition/mods/198117) for Skyrim, which inspired the map viewer.
- Honestly, just like. The entire Skyrim modding community as a whole.
- eluwave, for the UE4SS build the whole Echoes of Aincrad modding scene runs on.

# License

Cardinal is open source under the MIT license, so take it apart and build on it however you like! ＼(^o^)／

Cardinal is an unofficial fan-made tool. It isn't affiliated with or endorsed by Bandai Namco or the game's developers, and mods made with it are meant for offline play. Please don't use them in the game's online rooms. Don't ruin the fun for everyone by getting Bandai assassins/lawyers set on my ass or something.
