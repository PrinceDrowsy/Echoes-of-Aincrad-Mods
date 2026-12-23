# Cardinal - The Cardinal System

Do you want to make mods for Echoes of Aincrad, but bounce right off of Unreal's tools? Are you tired of digging through thousands of files in FModel just to find out how much a sword costs? (╯°□°)╯

The Cardinal System, Cardinal for short, is a modding tool for Echoes of Aincrad in the spirit of Skyrim's Creation Kit. It reads the game, builds data and text mods from your changes, adds new items, towns, creator parts, NPCs and lines of dialogue, makes textures, hair and outfits with The Seed, and merges mods that would otherwise fight over the same files. The goal: anyone can mod this game, no Unreal knowledge needed! (ง •̀_•́)ง

- **Tables:** browse the game's items, recipes, enemies, skills, quests and every other data table, with English text next to each text key. Search, export to CSV or JSON, and import a CSV you've edited in a spreadsheet back as changes.
- **Used by:** right-click a row or value to see everything in the game that refers to it: the shops, drops, recipes, quests and scripts that hand out or ask for an item, or every row and script step with a text key, a character's ID or an asset path. Double-click one to go there.
- **Game updates:** after the game updates, see every table value and line of text it changed, in every language, before your mods break. Cardinal saves a snapshot of each version of the game the first time it opens it, so there's always one to compare with.
- **Text:** read and change the game's text in all of its languages, next to the English, and export a language to CSV for translating and import it back.
- **Editing and mod building:** change values right in the tables and lines in the Text tab, keep the changes as a small mod project, and build them into a mod with one button, or straight into the game's `~mods` folder.
- **Value rules:** one rule instead of hundreds of single changes, such as every blunt weapon's attack x1.2 or every price -20%. It's worked out again at each build, so it also reaches rows a game update adds, and values you change by hand keep your value.
- **New items:** add an item that starts as a copy of an existing one, with its own ID, name and description in any language.
- **New towns and assets:** add a town with its own name in the warp list, or a copy of any game asset under its own name, and keep every installed mod's new assets findable by the game with one registry patch.
- **Dialogue:** add new lines to the game's scenes. Right-click a line in the Scripts tab to add one after it, said by the same character, and see the scene as your mod leaves it.
- **Creator parts and NPCs:** add pupils, eyebrows, eyelines, noses and jaws as new creator options next to the game's own, and put a talking NPC in a town in one go.
- **Merging and conflicts:** combine several mods into one merged patch so they all work, and see which installed mods, made with Cardinal or not, replace the same game files and which copy the game loads.
- **Map:** see each floor from above, cell by cell, colored by region, plus the HLOD grids the game draws in the distance. Switch on the developer layers the level designers left in the game, such as combat area circles with their sizes, treasure chest spots, barriers and size references. Hover for details, and switch on the cells installed mods replace.
- **Hooks:** for UE4SS mods, search every function, event and delegate in the game's code and its Blueprints, with the exact path `RegisterHook` takes and whether a hook on it will fire. Right-click a delegate to find the functions that most likely run when it fires.
- **Wiki:** help right inside Cardinal, offline, with a search and spoilers folded away. It has how to put your mod's source on GitHub (free, all in the browser, and so worth it!), the frameworks, and canon lore from the Sword Art Online novels, quoted in Japanese with English, so your mod gets Aincrad right. `wiki` on the command line prints the same pages.
- **Command line:** everything the window does, scriptable, for batch work and AI assistants.

Your game, your files: Cardinal reads your own copy of the game and never changes the game's own files. Mods it builds are new files in `Paks\~mods`, so deleting them undoes them. It doesn't contain any of the game's files either.

## Making a mod

Your first mod is four steps away! (ﾉ◕ヮ◕)ﾉ*:･ﾟ✧

1. Open a table and double-click a value. Numbers, text, true or false, and choices can be changed; lists and groups can't yet. Cardinal checks each value against the game file before taking it, and changed values turn yellow.
2. Every change collects in the **Mod** tab, with its original value. Select changes there to revert them, or type the original value back into the table.
3. Give the mod a name, version, author and priority, and **Save project**. The project is a small JSON file holding only your changes (see below), so it can be rebuilt after a game update.
4. **Build mod into a folder** or **Build and install into ~mods**. Cardinal pulls fresh copies of the files it changes from the unmodded game, applies your changes, and packs them into `<Name>_<priority>_P.utoc`, `.ucas` and `.pak`. Changed text goes in the `.pak`, so a mod that only changes text is just the `.pak`.

Builds always start from the unmodded game, never from other installed mods.

After a game update, **Check against the game** lists changes that can't be made any more, because a table, row, field or line of text is gone or the game now has a row or text key the mod adds, and changes whose original value or text the update changed. Building again is all a rebuild needs, since every build starts fresh.

Some tables are read-only for now: the enemy blueprint list and quests (Cardinal can't write those back yet), and any table whose file can't be decoded with your mappings. The Tables tab says why. Mappings written for your exact game version, by Cardinal Mappings, usually fix the second kind.

## Changing text

Rename items, rewrite descriptions, fix that one line that's always bugged you. (✿◠‿◠) The **Text** tab shows every line of one language at a time, next to its English, with the namespace and key that identify it. Double-click a line's text to change it; changed lines turn yellow and collect in the Mod tab with the rest of the project. Typing the game's own text back removes the change.

The game keeps each language's text in one file, `Localization/Game/<language>/Game.locres`, and a mod can only replace that file whole. So a text mod carries every line of each language it touches, not only the changed ones. Two things follow:

- **Rebuild text mods after every game update.** An old build would put back the text from before the update in that whole language. **Check against the game** lists lines the update changed.
- **Two text mods for the same language ALWAYS conflict.** Only one mod's text shows. Merge them (see below) to keep every change.

**Translating:** **Export for translating** writes a CSV with `Namespace`, `Key`, `English` and `Text` columns for the chosen language, with the open project's changes already in the `Text` column. Translate the `Text` column in any spreadsheet and keep the rest as it is, then **Import translation** reads it back into the project. Lines the game doesn't have are skipped and listed, and lines whose English has changed since the export are imported but listed too, since their translation may need another look. The CSV is UTF-8.

## Adding items

A sword that's all yours, with its own name and stats? Here's how. ( •̀ ω •́ )✧

Select an item in one of the Items tables that end in `Item`, such as **UseItem** (potions and other consumables), and press **New item from this row**. The heal, Col, sphere and skill point tables aren't offered: each holds one field pickup that's used on the spot, so a copy could never be held. Give it a name or an ID (see below), an English name and a description. The new item:

- is a copy of the selected one, so it has the same icon, rarity, prices and effects until you change them. Its row shows up highlighted at the bottom of the table, and you can change its values there like any other. An icon of its own is a new texture made with The Seed; see [Textures with The Seed](#textures-with-the-seed).
- gets new text keys for its name and description in the game's main string table, named like the game's own (`ItemName_Usable_<ID>`). Every language shows the English until you give it its own: new lines are listed first on the Text tab.
- for weapons, shields and gear, also gets copies of the source's rows in the tables that hold menu pictures by ID (such as `DT_OneHandedSwordThumbnail`).
- for weapons, also gets a copy of the source's upgrade row (such as `Items/MaceWeaponEnhancement`), its attack at each upgrade level. The game looks it up by ID, and equipping a weapon without one crashes the game.
- for weapons and shields, also gets its own copy of the asset the game finds its model through, named by item ID: `AvatarParts_Mace_00002` holds mace 2's mesh in `MainWeaponMesh`, and a shield's holds `ShieldMesh`. The copy shows the source's model, so the new item never takes over an existing one. With `new item --own-mesh` on the command line, it points at a mesh named for the new ID instead, as the game names its own: mace 44's is `/Game/ROD/ITM/Weapons/Hero/004_Maces/WH004044/SK_ITM_WH004044`, for your mod to ship. Meshes are numbered with three digits, so such an item's ID can't go above 999. Players need the registry patch for the game to find the copy (see below).
- for outfits (tops, trousers and gloves), also gets an outfit set of its own. An outfit's look comes from a set numbered by ID ÷ 1000 (`AvatarMesh_Upper001` for top 1001) holding a mesh and its MorphData, the body-slider data, for each body. So outfit IDs go by set, as set × 1000 + 1, and the next free one is the first set its kind doesn't use: top 31001 gets `AvatarMesh_Upper031`, a copy of the source's set. With `--own-mesh`, the set points at `SK_CHR_UM031001` and `SK_CHR_UF031001` (male and female) under `ROD/CHR/Humans/Costumes/Upper/`, each with its MorphData, which The Seed makes from two `.glb` files; see [Hair and outfits with The Seed](#hair-and-outfits-with-the-seed). A top and trousers added one after the other share a set number, like the game's own pieces.
- skips IDs the DLC already holds. The registry lists the DLC weapons' model assets (IDs 38 to 43 of every weapon type) even for players without the DLC, and the game finds those assets by name alone, so a new weapon with one of those IDs would show the DLC's model, or none and freeze the equipment menu. The next free ID offered for weapons and shields already leaves them out, and Cardinal refuses them if typed.

To get it in game, sell it in a shop, add it to a chest or an enemy's drops with a list entry (see [Lists in tables](#lists-in-tables)), point an existing recipe's result at it (`ItemData.ItemId` in a recipe table), or give it to yourself with a dev mod. It isn't added to the in-game database (`DT_ItemDatabase`) yet.

**Shops.** On the Mod tab, press **Shops...**: every shop in the game, each shown by what it already sells, since the game only numbers them. Pick one, pick an item (type to jump to it by name, your mod's own new items included) and press **Sell it here**, and it goes on the end of that shop's goods. The game's own goods stay put, and **Stop selling it** takes back only what your mod added. A named item is sold under whatever number Patch gives it. On the command line, a shop's goods are a list entry: `entry MyMod.json Items/DT_ShopItemList Shop "ShopList[1].Items" --set "Category=ItemCategory_Cost,ItemId=48"`.

A new item with an ID changes the item asset and the main string table, so two mods that add items always replace each other's copies of those files. Merge them to keep both. Two mods adding the same ID to the same table clash, and the later one in the merge wins.

**A name instead of a number.** Are you tired of picking an ID and just *hoping* nobody else picked it too? (╯°□°)╯ Give your item a name instead, like `someone.frost:frost_mace` (the window fills one in from your project and the item's English name), or use `new item --named`. Your mod then carries the item by name, and **Patch** gives it a number on each player's PC, from a block far away from the game's own numbers. The same mods always get the same numbers on every PC, so co-op works, and no other mod or game update can take yours. Patch builds every named item on top of whatever the installed mods already change, so two mods adding named items don't knock each other's out either, no merging needed. Wherever a project needs the number, it writes `{@someone.frost:frost_mace}` and Patch fills it in. Weapons, shields, outfits, usables, materials and key items can have names; a model of its own for a named weapon comes with mesh import.

## Lists in tables

A brand-new Kobold drop with its own weight? That's one list entry! (ﾉ≧∀≦)ﾉ

Many rows hold lists: a chest's `ItemLotParams` (what it gives), an enemy's `RewardParams[].RewardLotParams` in **Other/DT_RewardLotTable** (which drop lots it rolls, by weight), a recipe's materials. Two kinds of change reach into them:

- **Editing an entry:** a field path takes an index, as in `ItemLotParams[0].Item.ItemId` or `RewardParams[1].RewardLotParams[0].Weight`, the same paths Used by and Game updates print. `Cardinal.exe set` takes them like any field.
- **Adding an entry:** `Cardinal.exe entry` adds one to the end of a list, as a copy of an entry the game already has, with the fields you name changed. So a chest can give a second item, `entry MyMod.json Other/DT_ItemLotTable TB_Forest1_1_04_2 ItemLotParams --set "Item.Category=ItemCategory_Mace,Item.ItemId=44"`, and an enemy can roll one more drop lot. Entries from several merged mods all go in, and the same entry twice goes in once.

In the window, right-click a cell holding a list in the Tables tab and choose **List entries**: pick the list (nested ones included) and an entry, give its fields new values, then **Change this entry** to edit it in place or **Add as a new entry** to put a copy on the end. Both land in the Mod tab with the rest.

Entries are added after every edit, each copying an entry the game has, so a list the mod empties with `[]` can't take entries, and one cut down with `[..N]` only copies from the entries it keeps. Indexes count from 0 in the game's list, so an update that reorders a list can move what an index points at; **Check against the game** shows values that changed under your edits.

## Values by level

Horizontal Square hitting like a wet noodle at skill level 10? Boars too tanky at level 50? That's a curve table. (｀・ω・´)

Numbers that grow with a level live in curve tables. Each row is one value, and each key on it is a point: a level (`Time`) and the value at that level (`Value`). In between, the game draws a line from one key to the next, so a boar's `MaxHealth` with keys at levels 1 and 301 covers every level in between. The Tables tab shows a key's level and value as a column each, `Keys[0].Time`, `Keys[0].Value` and so on, and you change them like any other value.

- **Skills/CT_SkillLevel_...**, one per sword skill: its damage as a `BaseATK_` and `ATKModifier_` pair per hit (`_1` to `_4` for Horizontal Square's four hits), `CoolTime` and `SP`, by skill level.
- **Enemies/CT_E...**, one per enemy, numbered like its blueprint (`CT_E001001` goes with `BP_E001001`): `MaxHealth`, `AttackPower`, `DefencePower`, the EXP and Col it gives, and more, by enemy level.
- **Skills/CT_Concentration**, **CT_Excite** and **CT_FriendShip** for the passive skills, and **Other/CT_GrowthParam** for the hero's `VIT`, `END` and `MND` by player level.

To add a point, right-click any of a row's key cells, choose **List entries**, and add a copy of a key with its own `Time` and `Value`; on the command line, `entry MyMod.json Skills/CT_SkillLevel_Linear SP Keys --set "Time=11,Value=30"`. Keep the levels in order: Unreal expects each key's level to be higher than the one before. A new row starts as a copy of an existing one, like any table's.

## New assets and the registry patch

New towns, quests and the like need one extra step to be found, and this is it. A mod can add a copy of a game asset under a new name: `new asset` on the command line adds, say, `/Game/ROD/DataAssets/Town/Town_004` as `/Game/ROD/DataAssets/Town/Town_011`, with every value of the original.

For towns there's a template. Select a town in **Other/DT_TownList** and press **New town from this row**, give it a town ID (the next free one is filled in) and an English name, and Cardinal adds its row, its name for the warp list (`AreaTitle_` and the name) and a copy of the town's `Town_` asset. The new town shares the original's map, gate, shops and start points, since a map of its own needs The Seed, and opens at the same story step unless you change `StoryProgress` in its row. Its name goes on the Text tab with the rest, for translating.

The game only finds towns, quests and other primary assets through its asset registry, `AssetRegistry.bin`, and a mod can only replace that file whole. So instead of carrying a registry, a mod built with new assets carries a short list of them in its `.pak`, and **Patch new assets** on the Installed mods tab (or `Cardinal.exe patch`) builds one `CardinalRegistry_9999_P.pak` from every installed mod's list. It starts from the registry the game would load without it, so mods that ship their own registry keep working too.

- Installing a mod with new assets from Cardinal updates the patch by itself.
- After installing or removing such mods any other way, press **Patch new assets** again. With none left, it removes the patch.
- Patch also warns when two installed mods replace the same game files, since only one copy of each shows in game and the other mod's lines or NPCs can quietly go missing. Merge those two on the Merge tab and the warning goes away.
- Without the patch, the game can't find a new town at all: warping there leaves the screen black.
- Players who use mods with new assets need Cardinal for this one button, and nothing else. It works from the Setup tab with just the Paks folder, the AES key and Oodle, no mappings: fill in those three and press **Patch new assets** there. `Cardinal.exe patch` needs the same three.
- Mod authors: ship your mod's own files, not `CardinalRegistry_9999_P.pak`. That one is built from your own game and your own installed mods, so it only fits your game version and replaces the player's patch, hiding the new assets of their other mods until they patch again. The short list in your mod's `.pak` is all Cardinal needs on the player's side.

Removing a mod that added a town, quest or item leaves saves that still load: the game drops what it can't find.

## Adding creator parts

No more eye mods overwriting each other! (๑•̀ㅂ•́)و✧ New pupils, eyebrows, eyelines, noses, jaws and hairstyles go in as new options at the end of the character creator's lists, instead of replacing the game's own. A creator option is three things: a row in the kind's parts table (such as `Avatar/PupilParts`) and its thumbnail table (`Other/DT_Pupil`), both holding the part's ID, and a mesh named after that ID, `SK_CHR_PUP030` for pupil 30, listed in the kind's mesh list (`AvatarMesh_Pupil`). The game finds the mesh by the number in its name among the listed meshes, so a mesh the list doesn't name shows nothing.

`new part` adds all of it. It starts the new part as a copy of an existing one, mesh included, so it works in game straight away, and takes the next free ID: the game ships meshes for some numbers it doesn't offer, such as pupils 17 to 29, so those are skipped. To give a part a mesh of your own, ship it under the part's name on the game's head skeleton and add the part with `--own-mesh`, which leaves out the copy. The thumbnail starts as the copied part's; set `ThumbnailTexture` in its parts row to change it.

Every part mod changes the same creator files, so two part mods replace each other's copies of them. Merge them to keep both: their meshes all go into the lists, since list items never clash.

Hair is built a little differently: its ID is the style times 1000 plus a variant (hair 1001 is style 1, whose mesh is `HeadGear/HG001001/SK_CHR_HG001001`), and each style has a mesh list of its own. So a new hair stays in the style it starts from: `new part MyHair.json --kind hair --from 1001 --own-mesh` adds hair 1002, wearing `SK_CHR_HG001002`. Make that mesh with The Seed (export `SK_CHR_HG001001`, reshape it, and put it at `Meshes/ROD/CHR/Humans/HeadGear/HG001002/SK_CHR_HG001002.glb`; see [Hair and outfits with The Seed](#hair-and-outfits-with-the-seed)). Whether the creator shows a second hair in a style hasn't been tried in game yet.

## Adding dialogue

Always wanted Iori to say one more thing? Now she can. (◕ᴗ◕✿) In the Scripts tab, right-click a line of dialogue and pick **Add a line after this one...**, or use `new line` on the command line. The new line is said by the same character, right after that line or right in front of it (in front keeps a scene's staged reactions between two lines together), and shows in the scene highlighted with your other changes. Add another to write several in a row, and right-click an added line to remove it again, which joins the scene back up as it was. Tick **Cut to the speaker first** to open on one of the scene's own camera shots of them. Translate a new line on the Text tab like any other.

**Barks.** Nobody records new lines for mods, but every character already has a pile of short voiced ones: a "Hm?", a "Right!", a laugh. Cardinal gathers them into a bark catalogue, sorted by who recorded them and by mood, and a new line offers its speaker's own barks first, each with a ▶ button to hear it. The bark plays on the speaker with their mouth moving, while your full text stays up for as long as the game gives a line that size to be read. It's the trick Persona uses, and a written line suddenly sounds like it belongs. (ﾉ◕ヮ◕)ﾉ*:･ﾟ✧ A line can be silent too, but only when you pick that on purpose, never by forgetting. `barks` on the command line lists the catalogue; `barks 2004` or `barks Iori agreeing` narrow it down.

**Dialogue options.** Right-click a line in the Scripts tab and pick **Add dialogue options after this line...**, or use `new choice`, to let the player choose what to say right after it: two to four options, each with a response from whoever they're talking to if you like, and every branch walks back into the scene where it was going. Options play like the game's own. The player looks at whoever they're talking to and the camera finds them while they choose, then they say their pick as a line of their own, with a nod or a shake of the head if you want one, and the camera goes back for the response. The player gets barks too: 24 quick-chat lines like "I've got this." or "Sorry.", recorded in all twelve creator voices, so every player hears their line in the voice they picked, and their lips move with it: Cardinal makes the mouth movement from the bark's own recordings, in English and Japanese, when it builds the mod. `barks --player` lists them.

**Picks that matter later.** Tick **Remember the pick as** and give it a name, like `helped`, and the game keeps which option the player chose in their save, the same way it keeps its own story flags. The first answer is the one kept, so if the same choice comes up again, picking differently doesn't change it. Then any new line, in that scene or one much later, can tick **Only if the player picked option** 1 of `helped`: the line is said for that pick and skipped for the others, so Ayla can thank you three floors on for the favour you did her. (｀・ω・´) On the command line it's `new choice --remember helped` and `new line --if helped=1`. In the Scripts tab the steps read as "Remembers the pick helped: option 1." and "Depending on whether the pick helped was option 1:".

A line on screen is three things: its text, an entry in the scene's talk data (`DA_Main_pev_01_01_17`) and a Talk step in the scene's script, and Cardinal adds all three. The game only finds a line whose key is spelled the way it spells its scene's own keys, so Cardinal names it for you, counting from `_90000` to stay clear of the game's numbers. The text starts with the speaker's label, `{Rep_PartnerName_IOM}: ` for Iori, unless you give it one of your own, like `Kirito: `.

## Adding NPCs

A new face in town! ヽ(・∀・)ﾉ On the Tables tab, open a town's NPC list (`Other/DT_NPC_002` is Horunka), select the NPC to copy and press **New NPC from this row...**, or use `new npc` on the command line. The NPC looks like the one you copied, stands in that NPC's town, and gets its own ID from 90000.

**Where it stands.** Cardinal can't see walls, so a spot typed in by hand can land inside someone's house. (Mine did. All that showed was a hand sticking out of the wall. ( ﾟдﾟ)) So walk there in game instead: with Cardinal Mappings installed, stand where the NPC should stand, face the way they should face, and press **Ctrl+F7**. Then press **Where I stood in game** in the New NPC window, or use `--at here`. A spot taken in another town is refused, since the NPC can only stand in its own town's map.

**What it says.** By default the NPC gets Cardinal's starter conversation: a greeting and a goodbye in words of its own, to rewrite on the Text tab and add barked lines to. Or name any script to copy, and wherever it names its speaker, the copy names your NPC instead. Its conversations show up in the Scripts tab under **Your mod**, ready for more lines, and lines you add there never touch the game's own scenes. Give it a **Name** (`--name`) and its own lines start with it, the way subtitles say who's talking: "Ayla: Hm? Oh, hello there."

**How it looks.** Select one of its assets on the Mod tab (`NPCData_90000`) and press **NPC look...**, or use `npc look`: its kind (which picks its animations), size, head, hair, hat or ornament, outfit (a whole NPC outfit, or a creator top with gloves and a lower half), eyes, eyebrows, eyeline, nose, body sliders and every colour, with Windows' own colour picker. `npc choices HeadMesh` lists what a slot can be. The first new mesh gives the NPC parts of its own, so the NPC you copied keeps their face.

An NPC is its `NPCData_` asset (look, and when in the story it shows), its `NPCParts_` asset (meshes), its `NPCAction_` asset (where it stands, what it does there) and its ID on the town's list. It talks through a side story with the same ID. The copy starts with one place, from the start of the story.

**When and where it shows up.** Select one of its assets on the Mod tab and press **NPC schedule...**: its stops over the story, the way the game's own NPCs come and go. Each stop is a stretch of the main story, picked by what happens then ("13000, Town of Beginnings: Speak with the Item Seller."), with a spot of its own, typed in or taken from where you stood in game with Ctrl+F7, and the NPC is gone between stops. A stop can also wait for the NPC's own side story, as the game's quest givers only turn up around their quest.

The game never starts a modded side story by itself, so players need **Cardinal's Errand** too, which starts every story from 90000 up when a save loads, and the registry patch, as for any new asset. Pick an NPC's ID once and keep it: a save remembers how far each side story got by ID, so a different NPC under an old ID can find its story stuck on a step it doesn't have.

## Adding quests

Your own side quest, handed out by your own NPC! ٩(ˊᗜˋ*)و

On the Tables tab, open **Quests**, select a side quest (`QST_Free_20020` or its `QST_Sub_0020`) and press **New quest from this row...**, or use `new quest`. The new quest is a copy: same place, enemies, goal and rewards, running its own copy of the quest's story. It gets the next number nobody uses from 20900 (side quests have to start with a 2; the game, its DLCs and the DLC quests it already lists are all skipped), and your name and description, which show in Start Quest.

Then give it to an NPC: in the New NPC window pick it under **Gives a quest**, or use `new npc --gives 20900`. The NPC talks the way the original quest's giver does, from start to finish: offering it, offering again after a no, and thanking you once it's done. Every one of those conversations becomes the NPC's own, in words you can rewrite (the giver's to start from), and finishing the quest moves the NPC's story along just like it did the giver's.

**The quest page.** To change what the quest asks, select one of its assets on the Mod tab (`QST_Free_20900`) and press **Quest page...**: the items to bring and how many, the enemy group every spawn point and placement rolls (bosses and elites included), named by who can show up, like "Troll Reaver, Ruin Kobold Trooper, Kobold", and its rewards, each picked from a list of names you can type into. Your mod's own new items are in the lists too. Its story steps are on the Scripts tab. The values behind the page are on the Assets tab as well (`QuestData.MobCharMap[...]`, `QuestData.ClearCondition`, `QuestData.BaseReward`), for anything the page doesn't cover.

Players need Cardinal's Errand and the registry patch, as for any new NPC.

## Changing values inside assets

Some numbers aren't in any table: how much a Healing Potion heals sits in its effect, `GE_Item_U_00001`, as 11.5 HP a second for 10 seconds. The **Assets** tab finds any asset by a word or two of its path and lists every value inside it, with a **Your mod** column to change. On the command line, `asset show` lists them and `asset set` changes one. A potion that heals 50 a second is `asset set Potion.json /Game/ROD/GameplayAbilities/Items/Use/GE_Item_U_00001 Modifiers[0].ModifierMagnitude.CustomMagnitude.Coefficient.Value 50`.

Values inside lists go by number (`[0]`), and values inside maps by their key (`MobCharMap[MobPopPoint001]`). Values the asset leaves at the game's default come at the end, marked `(default)`, and can be set like any other. Colours are written in hex, like a colour picker shows them. Two mods changing different values of one asset merge cleanly; the same value set two ways is a clash.

## Textures with The Seed

The Seed is Cardinal's Unreal kit: a small Unreal Engine 5.3 project shaped like the game, which Cardinal drives for the things only Unreal's editor can make. You never need to open Unreal yourself (phew!), but it has to be installed: in the Epic Games launcher, open Unreal Engine, then Library, and add version 5.3 (it's free). Cardinal finds it by itself; if it doesn't, give its folder with `setup --unreal`.

The Seed makes textures: it replaces the game's own, such as item icons, and adds new ones, such as an icon for a new item. It also makes hair and outfits; see [Hair and outfits with The Seed](#hair-and-outfits-with-the-seed).

In the window, **The Seed** tab does it all: **New project** or **Open project**, **Open the Textures folder**, a list of every image with the texture it becomes (replacing the game's, or new and set up like which one), and **Build mod into a folder** or **Build and install into ~mods**. If Cardinal didn't find Unreal, **Choose Unreal folder** points it there. On the command line:

1. `Cardinal.exe seed new "D:\Mods\My Icons"` makes the project, with a `Textures` folder and a short read-me.
2. Put each image in `Textures` at the path of the game texture it replaces, named like it. Iron Ingot's icon is `/Game/ROD/DataAssets/Items/Textures/T_Item_M1` (the `ThumbnailTexture` column of **Items/MaterialItem** shows it), so its image goes at `Textures/ROD/DataAssets/Items/Textures/T_Item_M1.png`. PNG, JPG, TGA and BMP work. Use the original's size where you can; a different size is used as it is, with a note, since the game may stretch or crop it.
   For a new texture, put the image next to the game's textures of its kind and number it like them. `Textures/ROD/DataAssets/Items/Textures/Thumbnails/WMA/T_Item_Thumbnail_WMA44.png` becomes a new mace icon with the settings of `T_Item_Thumbnail_WMA1`, the lowest-numbered texture named like it in that folder. Then point the item at it in a Cardinal project: weapons find their icons by ID in tables like **Other/DT_MaceThumbnail** (`ThumbnailTexture`, the small `ThumbnailTexture_S` and the database's `ThumbnailTexture_L`), other items in their own row's `ThumbnailTexture`.
3. `Cardinal.exe seed build "D:\Mods\My Icons" --install` reads each original texture's settings from your game (compression, texture group, sRGB, mipmaps), imports your images to match, cooks them with Unreal and installs the mod into `~mods`, named after the project's folder. `--out DIR` builds without installing.

A build takes a few minutes, most of it Unreal starting up and cooking. Virtual textures aren't supported yet. A texture replacer works like any other mod that replaces game files: two mods replacing the same texture conflict, and the higher priority wins.

## Hair and outfits with The Seed

Every character in the game hangs on one shared skeleton, and the game only accepts meshes shaped like its own. So instead of importing a model from scratch, you start from one of the game's and reshape it. Cardinal hands you the game mesh with its real skeleton, and builds it back with everything the game expects. ( •̀ω•́ )✧

1. **Export a starting point.** On **The Seed** tab, type a mesh in **Game mesh** and press **Export a game mesh to start from**, or run `Cardinal.exe export mesh SK_CHR_HG001001 --out DIR`. Hairstyles are `SK_CHR_HG...` under `ROD/CHR/Humans/HeadGear`, tops `SK_CHR_UM...` under `ROD/CHR/Humans/Costumes/Upper`. You get a `.glb` with the game's own skeleton, skin weights, vertex colours, UV sets and the body-shape keys (`BS_BOD_Chest` and friends) that make outfits follow the creator's sliders.
2. **Reshape it in Blender** (File > Import > glTF 2.0). Move, sculpt and add geometry as you like, but keep the armature and the bone names, keep each material named after the slot it came from (`T_CHR_HG001001`), and keep the physics bones (`p_...`) where you want the swing. Export as glTF Binary (`.glb`).
3. **Put it in the project's `Meshes` folder** at the path of the mesh it becomes. A new hairstyle gets a folder of its own beside the game's, numbered like them: `Meshes/ROD/CHR/Humans/HeadGear/HG001901/SK_CHR_HG001901.glb`. A file at a game mesh's own path replaces that mesh.
4. **Build** as for textures. A new mesh borrows the skeleton, materials, physics asset and physics graph of the game mesh of its kind whose physics bones it shares (usually the one you exported), and the tab says which. The cooked mesh points at the game's own copies of those, so nothing of the game's ships in your mod, and Cardinal refuses a build that would point anywhere the game doesn't have.

**Its own textures.** A new mesh wears its donor's textures until you draw its own. Put them in `Textures` in the mesh's folder, named with its number where the donor's have theirs: hair 1901's colour mask is `Textures/ROD/CHR/Humans/HeadGear/HG001901/Textures/T_CHR_HG001901_M.png`, standing in for `T_CHR_HG001001_M`. Each takes the settings of the texture it stands in for, and the mesh gets its own copy of the donor's material wearing them, which keeps using the game's own shaders. Hair's colour mask is worth knowing: red, green and blue mark where each of the player's three hair colours goes.

**Body sliders.** Outfits follow the creator's body sliders through their MorphData, the body-shape keys copied into the form the game reads at runtime. The Seed writes a fresh one for every outfit it builds, from that outfit's own shape keys, so keep the `BS_BOD_...` shape keys when you reshape it.

To see it in game, give a new NPC the mesh with **Look** (or `npc look`): hair and outfits from the open Seed project are offered beside the game's. A hairstyle can also become a new option in the character creator (see [Adding creator parts](#adding-creator-parts)), and an outfit a new item with `--own-mesh` (see [Adding items](#adding-items)).

**VRoid and other VRM models.** Before you build anything from someone's model, `Cardinal.exe vrm info MODEL.vrm` reads what its license allows. Converting a model shares a changed copy of it, so a mod you upload needs both rights, to share and to change; a model that doesn't give them can still become a build for your own use. It also lists what to confirm first (only the author may use it, other terms to read, no violence) and whom to credit, then the model's hair, clothes, face and body parts.

Then `Cardinal.exe vrm hair MODEL.vrm SEEDFOLDER --as SK_CHR_HG001902` turns the model's hair into a new hairstyle in that Seed project, in a few seconds. Blender (4.2 or newer, free from blender.org) moves it from the model's head onto the game's and sizes it head to head, and a front and side preview lands in the project's `Exports`. It wears a game hair's look, `SK_CHR_HG001001`'s unless `--like` names another: that hair's material, and its colour mask, so the player's hair colours dye it. The hair's own texture layout gets flat stand-ins in `Textures`, ready to paint over. A model whose license doesn't allow sharing a changed copy needs `--personal`, and the mod it makes is for you alone. For now the hair is rigid on the head; making its spring bones swing is still to come. Cardinal finds Blender by itself; if it doesn't, `setup --blender` points it at `blender.exe`.

Not there yet: the game's cloth simulation on some outfits, which a Seed mesh doesn't carry. The physics graph is borrowed, but I haven't watched hair swing in game yet, nor a Seed outfit on the hero.

## Mods that change the same files

Ever installed a mod and nothing happened? (´・ω・`) This is usually why. A mod replaces whole game files, so two mods that change the same file can't both work: the game loads one copy and ignores the other. Which one it loads is decided by the number before `_P` in the file name, the patch priority. Higher wins, equal priorities are left to chance, and a name ending in just `_P` ranks the same as the game's own update (`pakchunk0-WindowsClient_0_P`), so that's left to chance too.

- **Priorities:** a project's `priority` goes from 1 to 9998, default 1000, and becomes part of the file name, as in `MyMod_1000_P`. Load order is just priorities: give the mod that should win the higher number.
- **Merging (Merge tab):** add the projects in order and build one `CardinalMerged_9999_P` patch from all their changes. Where two set the same value or line of text, the later one in the list wins, and the tab lists every such value and line. 9999 is kept for the merged patch so it outranks every mod it was made from. When installing it, Cardinal offers to remove those mods' own builds from `~mods`, since the merged patch has all their changes. The list is saved with your settings.
- **Conflicts (Installed mods tab):** scans everything under `Paks`, including mods not made with Cardinal, and lists each game file more than one mod replaces, or that a mod replaces without outranking the game, with what the game ends up loading. **Show cells installed mods replace** on the Map tab colors those map cells by the mod that wins them, and red where it's left to chance.
- **Copy diagnostic info** in the status bar copies Cardinal's version, the game's version, your setup and installed mods for a bug report. It never includes your key, and paths show up relative to the game folder or as bare file names.

## Setup

First launch? Four things and you're in! Run `Cardinal.exe`. The Setup tab asks for four things, saved in `%APPDATA%\Cardinal\settings.json`:

1. **Game Paks folder:** `EchoesofAincrad\Content\Paks` in the game's install folder. **Detect** finds it in your Steam libraries.
2. **AES key:** the game's files are encrypted, and Cardinal can't include the key. Run [AESDumpster](https://github.com/GHFear/AESDumpster) on `EchoesofAincrad-Win64-Shipping.exe` and paste the key it prints.
3. **Mappings (.usmap):** describes the game's data layout. The easiest way is the Cardinal Mappings companion mod, an optional download on the same page: install it with UE4SS, start the game once and wait at the title screen for about 15 seconds, and Cardinal finds the file by itself. It writes new mappings after each game update. You can also make one by hand with UE4SS's `DumpUSMAP()` and choose it here.
4. **Oodle library:** the files are compressed with Oodle, which Cardinal can't ship. **Download** fetches it from the [OodleUE](https://github.com/WorkingRobot/OodleUE) builds, as FModel does, or choose an `oo2core_9_win64.dll` or `oodle-data-shared.dll` you already have. Building a mod also needs internet access the first time, because retoc fetches its own copy of Oodle from the same place, checked against a fixed hash.

Then press **Save and open the game files**.

## Command line

Nearly everything the window does works without it too, so scripts and mod managers can pull the game's data or build mods on their own. Any arguments run Cardinal without the window. Commands use the saved settings; `--paks`, `--key`, `--usmap` and `--oodle` override them for one run. `--with-mods` reads the game as the mods installed in `Paks\~mods` change it, instead of unmodded.

```
Cardinal.exe setup [--paks DIR] [--key HEX] [--usmap FILE] [--oodle FILE] [--unreal DIR] [--blender FILE] [--download-oodle]
Cardinal.exe list tables
Cardinal.exe list floors
Cardinal.exe list layers WL02
Cardinal.exe export tables --out DIR [--only Items/MaterialItem,Skills/DT_ActiveSkillList]
Cardinal.exe export map WL02|all --out DIR
Cardinal.exe export skills --out DIR [--only Linear,FromParry]
Cardinal.exe export mesh SK_CHR_HG001001 --out DIR
Cardinal.exe vrm info MODEL.vrm
Cardinal.exe vrm hair MODEL.vrm SEEDFOLDER --as SK_CHR_HG001902 [--like SK_CHR_HG001001] [--personal]
Cardinal.exe list cultures
Cardinal.exe find steps WORDS... [--real-names]
Cardinal.exe find hooks WORDS... [--kind KIND] [--headers DIR]
Cardinal.exe find handlers DELEGATE [--headers DIR]
Cardinal.exe voice get KEY --out DIR
Cardinal.exe voice splice OUT.wav PART PART...
Cardinal.exe used-by TABLE ROW
Cardinal.exe used-by VALUE
Cardinal.exe snapshot --out FILE.json.gz
Cardinal.exe changes OLD.json.gz [NEW.json.gz]
Cardinal.exe text get CULTURE KEY
Cardinal.exe text set PROJECT.json CULTURE NAMESPACE KEY TEXT
Cardinal.exe text export CULTURE --out FILE.csv [--project PROJECT.json]
Cardinal.exe text import CULTURE FILE.csv PROJECT.json
Cardinal.exe import table TABLE FILE.csv PROJECT.json
Cardinal.exe import mod FOLDER PROJECT.json
Cardinal.exe set PROJECT.json TABLE ROW FIELD VALUE
Cardinal.exe entry PROJECT.json TABLE ROW LIST [--from N] [--set FIELD=VALUE[,FIELD=VALUE...]]
Cardinal.exe rule PROJECT.json TABLE FIELD CHANGE [--where FIELD=VALUE[,FIELD=VALUE...]]
Cardinal.exe new item PROJECT.json --from ROW --name TEXT --description TEXT [--named AUTHOR.MOD:ITEM | --id ID] [--category TABLE] [--own-mesh]
Cardinal.exe build PROJECT.json --out DIR
Cardinal.exe build PROJECT.json --install [--force]
Cardinal.exe clean PROJECT.json
Cardinal.exe check PROJECT.json
Cardinal.exe merge A.json B.json [C.json...] --out DIR
Cardinal.exe merge A.json B.json [C.json...] --install [--force] [--remove-single-builds]
Cardinal.exe new town PROJECT.json --from ROW --name TEXT [--id ID]
Cardinal.exe new part PROJECT.json --kind KIND --from ID [--id ID] [--own-mesh]
Cardinal.exe new line PROJECT.json --script SCRIPT (--after STEP | --before STEP) --text TEXT (--voice KEY | --silent) [--camera]
Cardinal.exe new choice PROJECT.json --script SCRIPT --after STEP --options "A|B[|C|D]" [--responses "R1|R2..." --voices "KEY|silent..."] [--said "KIND|..."] [--gestures "nod|shake..."]
Cardinal.exe barks [WORDS...] [--player]
Cardinal.exe wiki [PAGE | WORDS...] [--spoilers]
Cardinal.exe new npc PROJECT.json --from NPC --at "X Y Z"|here [--name NAME] [--script SCRIPT | --gives QUEST] [--turn DEGREES] [--id ID]
Cardinal.exe npc look PROJECT.json ID [FIELD=VALUE...]
Cardinal.exe npc choices FIELD
Cardinal.exe new quest PROJECT.json --from QUEST --name TEXT [--description TEXT] [--id ID]
Cardinal.exe asset show ASSET
Cardinal.exe asset set PROJECT.json ASSET FIELD VALUE
Cardinal.exe new asset PROJECT.json FROM PACKAGE
Cardinal.exe seed new FOLDER
Cardinal.exe seed build FOLDER --out DIR
Cardinal.exe seed build FOLDER --install [--force]
Cardinal.exe patch
Cardinal.exe conflicts
Cardinal.exe diagnostics
Cardinal.exe help
```

- `list tables` prints each table's id, source and `editable` or `read-only`.
- `set` checks one change against the game file and saves it in the project, creating the project if it doesn't exist. `FIELD` is the column name as the table shows it, such as `CoolTime`, `QuestData.Floor` or a list entry's `ItemLotParams[0].Item.ItemId`. Setting a field back to its original value removes the change. Example: `Cardinal.exe set MyMod.json Skills/DT_ActiveSkillList 0 CoolTime 2.5`.
- `entry` adds an entry to the end of `LIST` in a row: a copy of entry `--from` (the last one when left out) with the `--set` fields changed. See [Lists in tables](#lists-in-tables).
- `rule` keeps one value rule in the project: it changes `FIELD` in every row of `TABLE`, or only the rows where each `--where` field has that value (enums with or without their type, as `Blunt` or `EStrikeType::Blunt`). `CHANGE` is `x1.2` to multiply, `+5` or `-5` to add, `-20%` for a percentage, or `=3` to set a value; `off` removes the rule. A value the game stores as a whole number stays whole, rounded. Rules are worked out against the game at each build, so they reach rows an update adds; a value the project changes by hand keeps that change, and where two rules reach the same value the first one listed wins. A rule is checked when it's made and refused if it matches no row or reaches a value that isn't a number; rows that don't store the field, because it's at its default, are passed over, as edits can't reach them yet. Example: `Cardinal.exe rule MyMod.json Items/MaceWeaponItem WeaponAttack x1.2 --where WeaponStrikeType=Blunt`. In the window, right-click a cell and choose **Change every value in this column...**; rules are listed in the Mod tab with the other changes, and their values are highlighted in the table.
- `list cultures` prints each language the game has text for: its code (`en`, `ja-JP`, ...), name and number of lines. `CULTURE` takes the code, in any case.
- `find steps` searches every script for steps where all the words appear: in what the step does, its kind, settings or id, or a line of its cutscene's dialogue. It prints the script, step number (`line` and the text key for dialogue), kind and what happens, as the Scripts tab tells it. Names the story view hides until the subtitles say them stay hidden and can't be found, unless you add `--real-names`. In the window, tick **Inside scripts** next to Find in the Scripts tab: the list keeps only scripts with a match, and matching rows are marked. Both search the game's own text, not a project's text edits.
- `wiki` lists the wiki's pages (name, section, title), prints one whole as Markdown when given its name (`wiki lore-time`), or finds the pages where every word appears, with the line that matched (`wiki soy sauce`). It's the Wiki tab for scripts and AI assistants: the canon lore pages carry their book, the Japanese line and an English one for every quote, so a mod can stay true to the novels without guessing. Spoilers come marked `::: spoiler`, and Find skips them unless you add `--spoilers`.
- `export skills` writes every hero action's timing windows and the path the weapon hand takes, for VR mods like Full Dive that turn motion into attacks. See [Skills](#skills) for the format.
- `voice get` decodes the recordings behind a voiced line of text to WAV, one per language, named by language code (`Main_gev_07_01_02_00805_en.wav`, `_ja.wav`), and prints each one's Wwise language, media ID and file. Every voiced line has a Wwise event named after its text key, and which language a recording is comes from the soundbank that holds it. Decoding uses vgmstream, which ships in a `vgmstream` folder beside the exe (builds copy it from `tools\vgmstream`); it's the first piece of spliced dialogue.
- `voice splice` builds a new line out of pieces of the game's own recordings and writes it as a WAV. Each part is `KEY:LANGUAGE:START-END`, seconds into that line's recording in `en` or `ja`, or `pause:MS`, so `voice splice out.wav Main_gev_07_01_02_00805:en:2.02-4.05 pause:250 Main_gev_07_01_02_00805:en:0.00-1.95` swaps Argo's two halves round. Joins are done the way dialogue editors do them by hand: each piece is levelled to the others (never by more than 6 dB), every join slides up to 10 ms until the waveforms line up and is crossfaded over 20 ms, and pauses are filled with the speaker's own room tone rather than silence. The line's first and last pieces run on past their cuts until the sound has really died away, so a trailing breath isn't chopped, and the line ends in a moment of room tone. Nothing is retuned yet.
- `find hooks` searches the game's code and its Blueprints for functions, events and delegates where all the words appear in the name, class, module or signature, for UE4SS mods to hook. Each line is the kind, the path `RegisterHook` takes and the signature, as in `event  /Script/ROD.RODAvatarAnimInterface:NotifyDamageAnimation  void NotifyDamageAnimation(const FAvatarDamageActionParam& ActionParam)`. The kind says how much to trust a hook: an `event`, or a `server`, `client` or `multicast` network call, always fires, since Unreal routes every call through `ProcessEvent`; a `command` (a console command) fires when it's run from the console; a plain `function` or `getter` only fires when Blueprints or reflection call it. C++ calling a command or function straight skips the hook. Blueprint functions, the paths starting `/Game/`, always run through the script machine, so their hooks always fire, whatever their kind. `delegate`s and `dispatcher`s are what the game broadcasts; `find handlers` takes one and lists the functions whose parameters match it type for type, so `find handlers FParryDelegate` gives `OnOwnerParry` and `OnOwnerGuard`. That's a strong hint, not proof, since the headers don't say who listens to what. `--kind` keeps one kind. Native code comes from the header dump Cardinal Mappings writes next to UE4SS once `HOOKS = true` is set in its `config.lua`, or the `UHTHeaderDump` folder given with `--headers`; without one, only Blueprints are searched. Blueprints come from the game's own files, about 10,700 functions from 5,150 of them, read in a few seconds. Their parameters are written the way the header dump writes types, so `find handlers` matches Blueprints and native delegates alike; without the dump, native classes all get a `U` in front, even actors. In the window, the **Hooks** tab lists the same, the game's own modules first, with a Kind filter and a search; right-click a row to **Copy path**, or a delegate or dispatcher to **Find handlers**.
- `used-by` prints every table row and script step that refers to a row or a value: table or script, row key or step number, field, and the row's name or the step's kind, tab-separated. Items are found by their category and ID, the way shops, drops, recipes and quests store them, so `used-by Items/MaceWeaponItem 2` lists the Bronze Rod's blueprint, the partners who carry it and the drop lists it's in. Any other row is found by its key, and `used-by VALUE` by an exact value such as a text key, a character's ID like `LSB` or an asset path, with or without the `.Name` after it. Fields are written as project edits write them, as in `ItemLotParams[3].Item.ItemId`. It reads every table and script first, which takes about half a minute; in the window, the first search does that once and later ones are instant. In the window, right-click a cell in the Tables tab and choose **Find what uses this row** or **Find what uses this value**; double-click a result or press Enter to open that row, or that step in the Scripts tab's technical view. Both search the unmodded game. From Git Bash, set `MSYS_NO_PATHCONV=1` so a `/Game/...` path isn't turned into a Windows path.
- `snapshot` saves every table value and line of text of the unmodded game, with its Steam build, in about ten seconds. `changes` compares two snapshots, or one with the game as it is now, and prints each difference: `Table` or `Text`, the table or language, the row or namespace, the field or key, and the old and new value, or `added` or `removed`, tab-separated, with line breaks in text written as `\n`. It exits with 5 when anything changed. With `--with-mods`, both read the game as installed mods change it, so `changes unmodded.json.gz --with-mods` lists exactly what your installed mods change, mods not made with Cardinal included, and a snapshot taken that way says so in its version. The window keeps its own snapshots in `%APPDATA%\Cardinal\snapshots`, one per Steam build, saved the first time it opens each version; the **Game updates** tab compares any two of them, with a search and an export to CSV, and those files work with `changes` too. A copy of the game that doesn't come from Steam can't tell its versions apart, so it only gets snapshots taken by hand.
- `text get` prints every line with that key in that language: namespace, key and text, tab-separated. `text set` changes one line in the project, like `set` does for values. Output is UTF-8.
- `text export` and `text import` are the translating round trip described in [Changing text](#changing-text). `text import` exits with 5 when it skipped or flagged any line.
- `import table` reads a table's CSV from `export tables` back into the project after you've edited it in a spreadsheet, the same round trip for values: every value that differs from the game becomes a change, as `set` would make it, and numbers a spreadsheet rewrites, like `5.0` for `5`, count as unchanged. Exports show the unmodded game, so a value left as exported never undoes a change the project already has. Text columns are left out; text changes go through `text set` or `text import`. It lists rows and columns the game doesn't have and values that can't be set, and exits with 5 when there are any. In the window it's **Import from CSV...** in the Tables tab. Keep the file as comma-separated CSV: a spreadsheet set to a language that writes semicolons needs the comma chosen when saving.
- `import mod` turns a mod made with any tool into a new project, so it can be merged with others and rebuilt after a game update. Point it at a folder with the mod's `.pak`, `.utoc` and `.ucas` files, in subfolders too, and it compares every table and language the mod ships with the unmodded game: each changed value becomes an edit, each new row a copy of the game's closest row with the values that differ, each new list entry a copy of the closest entry, and new and changed text lines become text changes. Every one is checked the way a build checks it. It lists what can't become a change and why (a removed row, a shortened list, an entry for a list the game leaves empty), the game files the mod replaces whole, which other mods can't share, and how many files of its own it has, such as models and textures. Those stay with the mod, so keep it installed: the project gets a higher priority than the mod's own files, so its tables are the ones that count. Importing a mod with seven weapons and three outfits takes about half a minute. It exits with 5 when anything couldn't be imported. In the window it's Import a mod... in the Merge tab, which lists the changes by table to untick any you don't want before saving the project, and adds it to the merge list.
- `build` checks every change first and builds nothing if any is wrong. `--install` builds straight into `Paks\~mods` and refuses to replace an earlier build of the same mod unless you add `--force`.
- `check` re-checks every change against the current game. Each problem line starts with `can't build` or `changed` (the original value is different now; the change still applies).
- `clean` removes changes that set a value or a line of text to what the unmodded game already has, as a game update or an import can leave behind, and lists each one, like xEdit's cleaning. Such a change does nothing in game, but it still puts its game file in the mod, where it can clash with other mods that change that file. In the window it's the **Clean** button in the Mod tab.
- `merge` prints every value and line of text more than one project sets and which wins, then builds `CardinalMerged_9999_P`. `--remove-single-builds` deletes the merged projects' own builds from `~mods`.
- `conflicts` prints a `mod` line per installed mod and a `conflict` line per game file, tab-separated, with what the game loads.
- `diagnostics` prints the same report as the window's **Copy diagnostic info**.
- `new town` adds a town that starts as a copy of `DT_TownList` row `ROW`; see [New assets and the registry patch](#new-assets-and-the-registry-patch). Without `--id` it takes the next free town ID. `set` changes fields of rows the project adds as well, such as a new town's `StoryProgress`.
- `new asset` adds a copy of the game asset `FROM` as `PACKAGE`, both `/Game` paths; see [New assets and the registry patch](#new-assets-and-the-registry-patch). `patch` rebuilds the registry patch from every installed mod and lists each new asset; problems exit with 5.
- `export mesh` writes a character mesh from the game as `DIR/MESH.glb`, to reshape and build back with The Seed; see [Hair and outfits with The Seed](#hair-and-outfits-with-the-seed).
- `seed new` makes a Seed project in `FOLDER`, and `seed build` imports, cooks and packs its images and meshes; see [Textures with The Seed](#textures-with-the-seed). Images that differ in size from the game's are listed as notes. `setup --unreal` sets Unreal Engine 5.3's folder when Cardinal doesn't find it.
- `new part` adds a creator option of `KIND` (`pupil`, `eyebrow`, `eyeline`, `nose` or `jaw`) that starts as a copy of part `ID`; see [Adding creator parts](#adding-creator-parts). Without `--id` it takes the next free ID.
- `new line` adds a line of dialogue right after (or `--before`) the line at step `STEP` of `SCRIPT`, said by the same speaker: its text, an entry in the talk data and a Talk step. `--voice KEY` plays the bark `KEY` from `barks` on the speaker as the line appears, with its lip sync; a line without one needs `--silent`, so none goes silent by accident. `--camera` cuts to the speaker first with one of the scene's own shots. `STEP` is a number or id as `find steps` prints it, or a line added before. `--if NAME=PICK` says the line only if the player picked option `PICK` (from 1) of a choice remembered as `NAME`. See [Adding dialogue](#adding-dialogue).
- `new choice` adds dialogue options after the line at step `STEP`: options split by `|`. `--responses` gives the speaker a response to each, voiced by the bark at the same place in `--voices` or `silent`. `--said` gives each option a player bark by its kind from `barks --player` (empty for none), and `--gestures` a `nod` or `shake` (empty for none). `--remember NAME` keeps the pick for `new line --if`. See [Adding dialogue](#adding-dialogue).
- `barks` lists the bark catalogue, one per line: voice (the NPC number whose actor recorded it), speaker, mood, key and words. With words, only barks where every word appears. `--player` lists the player's barks instead, by kind.
- `new npc` adds an NPC who looks like NPC `NPC` and stands in its town; see [Adding NPCs](#adding-npcs). Without `--id` it takes the next free ID from 90000. `--at here` takes the spot last saved with Ctrl+F7 in game, facing included unless `--turn` is given. `--gives QUEST` makes it the giver of one of the project's new quests; see [Adding quests](#adding-quests).
- `npc look` prints a project NPC's look, one field per line, or changes it with `FIELD=VALUE`: `Kind`, the meshes (`HeadMesh`, `HeadGearMesh` for hair, `HeadDressMesh`, `BodyMesh`, `GlovesMesh`, `LowerMesh`; a path or just a name like `SK_CHR_HJ019`, empty for none), face parts by number (`Pupil`, `Eyebrows`, `Eyeline`, `Nose`), body sliders, `MeshScale` and colours in hex. `npc choices` lists what one of them can be.
- `new quest` adds a side quest that starts as a copy of side quest `QUEST` (a number, as in 20020); see [Adding quests](#adding-quests). Without `--id` it takes the next free number from 20900.
- `asset show` lists every value inside the game asset `ASSET` (a `/Game` path), with the path `asset set` takes; `asset set` changes one. See [Changing values inside assets](#changing-values-inside-assets).
- `new item` adds an item to the project; see [Adding items](#adding-items). `--category` is the item table, such as `Items/UseItem`, and is needed when `ROW` is an ID in more than one. `--named` gives it a name that Patch numbers on each player's PC instead of an ID; without either it takes the next free ID. `--own-mesh` gives a weapon or shield a mesh named for its ID. For text the project adds, `text set` sets one language's line, and empty text makes that language show the English again.
- `set`, `text set`, `text import`, `new item`, `new part`, `new line`, `new choice`, `new npc`, `new quest`, `npc look`, `asset set`, `check`, `build` and `merge` always work from the unmodded game and refuse `--with-mods`.

Output goes to stdout, errors to stderr. Exit codes:

| Code | Meaning |
|---|---|
| 0 | Done |
| 1 | Bad arguments, unknown command, table or row, or a change that can't be made (wrong type, read-only table) |
| 2 | Setup missing or wrong (paks, key, mappings, Oodle, retoc, repak), or the files didn't open with that key |
| 3 | Something couldn't be found or read in the game files. `export tables` still writes the rest and lists failures in `tables.json` |
| 4 | Writing the output failed, or `--install` found an earlier build without `--force` |
| 5 | `check`, `conflicts`, `patch` or `text import` found something to look at |

A whole mod from the command line, from finding a value to having it in the game, once setup is done:

```
Cardinal.exe export tables --out tables --only Skills/DT_ActiveSkillList
Cardinal.exe set FasterRecovery.json Skills/DT_ActiveSkillList 0 CoolTime 2.5
Cardinal.exe check FasterRecovery.json
Cardinal.exe build FasterRecovery.json --install
```

The export shows the table's rows and columns as CSV and JSON, so the row key and column name for `set` can be read from it. The first `set` creates the project file; each later command adds to it. Scripts can stop at the first nonzero exit code: nothing is installed unless every change checks out. A mod that adds towns or other assets needs `Cardinal.exe patch` after it's installed or removed.

## Mod projects

A project is a small JSON file holding only the changes. Field names are stable within a `formatVersion`; this is version 11. Version 2 added `textEdits`, version 3 `addedRows` and `addedText`, version 4 `addedAssets`, version 5 `nodeChanges`, version 6 `addedNodes`, links and `nodeRules`, version 7 `addedListItems`, version 8 `fields` on `addedAssets`, version 9 `valueRules`, version 10 `addedListEntries`, and version 11 `from` on `addedNodes` and `addedListEntries` in assets. Older files open unchanged, and are saved as version 11.

```json
{ "formatVersion": 11, "name": "FasterRecovery", "version": "1.0.0", "author": "", "description": "", "priority": 1000,
  "edits": [ { "table": "Skills/DT_ActiveSkillList", "row": "0", "field": "CoolTime", "value": "2.5", "original": "5" } ],
  "textEdits": [ { "culture": "en", "namespace": "ST_DatabaseLocalizeList", "key": "...", "value": "New text", "original": "Old text" } ],
  "addedRows": [ { "table": "Items/UseItem", "key": "75", "from": "1",
                   "fields": { "ID": "75", "ItemKey": "ItemName_Usable_75", "DescriptionKey": "ItemDescription_Usable_75" } } ],
  "addedText": [ { "namespace": "ST_GeneralLocalizeList", "key": "ItemName_Usable_75", "text": { "en": "My Item", "ja-JP": "..." } } ],
  "addedAssets": [ { "from": "/Game/ROD/DataAssets/Town/Town_004", "package": "/Game/ROD/DataAssets/Town/Town_011" } ],
  "addedListItems": [ { "asset": "/Game/ROD/DataAssets/AvatarParts/Heads/AvatarMesh_Pupil", "field": "AvatarMeshes",
                        "value": "/Game/ROD/CHR/Humans/Heads/PUP/SK_CHR_PUP030" } ],
  "addedListEntries": [ { "table": "Other/DT_ItemLotTable", "row": "TB_Forest1_1_04_2", "list": "ItemLotParams", "from": 0,
                          "fields": { "Item.Category": "ItemCategory_Mace", "Item.ItemId": "44" } } ],
  "nodeChanges": [ { "asset": "/Game/ROD/Flow/FlowGraphs/Event/PEV/pev_01_01_17/Flow_pev_01_01_17",
                     "node": "2DB3554C-4DB8679E-01354D89-95299F90", "kind": "FlowNode_TutorialGuide",
                     "fields": { "bShow": "true", "bShowInfoMessage": "true" }, "outputs": { "Completed": "Out" },
                     "links": { "Out": "C0DE0001-00000000-00000000-00000001" } } ],
  "addedNodes": [ { "asset": "/Game/ROD/Flow/FlowGraphs/Event/PEV/pev_01_01_17/Flow_pev_01_01_17",
                    "node": "C0DE0001-00000000-00000000-00000001", "kind": "FlowNode_CheckMainStory",
                    "fields": { "CheckProgress": "23000" },
                    "links": { "[<] Less than": "FA92D775-47096F42-36F68683-723CA16C", "[=] Equal": "...", "[>] Greater than": "..." } } ] }
```

- `table`: a table id from `list tables`. `row`: the row key. `field`: the column name.
- `value`: the new value as text. Enum values can be written with or without their type, as `Crystal02` or `EDropGimmick::Crystal02`. An asset path, like a thumbnail, is written as `/Game/Folder/Name` or as the table shows it, `/Game/Folder/Name.Name`. A list can be emptied with `[]` or cut down to its first entries with `[..N]`, as in `[..1]`, and `field` can reach inside one by index, as in `ItemLotParams[0].Item.ItemId`; `addedListEntries` and `addedListItems` add to one. A field that holds another object, like a line's `Voice`, can only be cleared so far, with an empty value. A position or a turn is three numbers, X Y Z or pitch yaw roll, as in `-71450 150700 24100` for where an NPC stands.
- `original`: the unmodded value when the change was made, for reference. Builds don't need it.
- `textEdits`: `culture` is a code from `list cultures`, `namespace` and `key` identify the line, `value` is the new text and `original` the game's text when the change was made.
- `addedRows`: a new row in `table` with the key `key`. It starts as a copy of the game's row `from` in the same table, and `fields` replaces single values of the copy by column name. A field the copied row leaves at its default can't be set yet. Rows are added before `edits` apply, so the copy is always of the game's own row.
- `addedAssets`: a copy of the game asset `from` as the new asset `package`, both `/Game` paths. The last part of `package` is the copy's name: letters, digits and underscores. `fields`, which can be left out, sets values of the copy by field name or dotted path, written like an edit's value, such as `{ "MainWeaponMesh": "/Game/ROD/ITM/Weapons/Hero/004_Maces/WH004038/SK_ITM_WH004038" }`.
- `addedText`: a new key in the string table `namespace` names. Each table is named after its namespace: `ST_GeneralLocalizeList` is the game's main one, which items and towns use, and every scene has its own, like `ST_MAIN_PEV_01_01_17`, which its conversations read. `text` holds a line per culture and must have `en`, which goes in the string table itself: every language without its own line shows it, as the game does for its own untranslated lines.
- `addedListItems`: an item added to the end of a list in any asset, such as a new part's mesh in a creator mesh list. `asset` is the asset's `/Game` path, `field` the list's name and `value` the new item, written like an edit's value; an asset path can be `/Game/Folder/Name` or `/Game/Folder/Name.Name`. The game's own list must already have an item to copy the layout of, and an item it already has can't be added again. Merged mods' items all go in, and the same item from two mods goes in once, so lists never clash.
- `addedListEntries`: an entry added to the end of a list in a table row. `list` is the list's path in the row (`ItemLotParams`, `RewardParams[1].RewardLotParams`), `from` the index of the game's entry it copies, and `fields` the values it changes, by their paths inside the entry, or by an empty path (`""`) for the entry's own value in a list of plain values such as names. A row the project adds can take entries too, copying from the lists it copied. With an empty `row`, `table` is an asset's `/Game` path and `list` one of its own fields, such as the `TalkInfoArray` of a scene's talk data. See [Lists in tables](#lists-in-tables).
- `nodeChanges`: a change to a step of a Flow graph, the game's scripts for story events, quests and tutorials. `asset` is the graph's `/Game` path and `node` the step's `NodeGuid`, as FModel or the Scripts tab's step id shows it. `kind`, when given, turns the step into another kind of step: fields the old and new kinds share keep their values and the old kind's others are dropped. Leave it out to keep the step's kind. `fields` sets the step's own fields: true or false, whole numbers, numbers, names, text, enum values and asset paths so far. `outputs` renames the step's connected outputs, old name to new, so it still leads to the same next steps. `links` then points outputs at other steps (see below). Each kind names its outputs in its C++ class, so check another step of the same kind for them, as in `[<] Less than` or `Completed`. Conversation steps (Talk and Choice) are made in Blueprint and can be changed like the rest; only the test dialogs some graphs still carry can't.
- `addedNodes`: a new step in a Flow graph. `node` is the id you give it, written like any `NodeGuid` and not already used in that graph; `kind` and `fields` work as in `nodeChanges`. `links` maps each output to the step it leads to. A link is a step id, which arrives at that step's `In` input, or `id:Input` for another input, and an empty link in `nodeChanges` removes the output's link. Links can lead to the game's own steps or to other new steps in the same graph. A new step only runs once something links to it, so wire it in with a `nodeChanges` link from the step before it. `from`, when set, is the id of a step of the same kind in that graph for the new one to start as a copy of, all but its id and links. Steps made in Blueprint, such as `FlowNode_Talk_C`, need it, since Cardinal can't write their speaker or talk data yet.
- `nodeRules`: one change for every step of kind `match`, in every script or only those whose folder starts with `folder` (as the Scripts tab groups them, such as `Tutorial` or `Event/PEV`), and only where each field in `where` has that value. An empty value in `where` means the step leaves the field at its default, which the game doesn't store. Each matching step changes as a `nodeChanges` entry with the rule's `kind`, `fields` and `outputs` would. A field value written as `{Path}`, such as `{Params[0].ID}`, copies that value from the step being changed. Rules are matched against the game at every build, so they also reach steps a game update adds. A step the project changes in `nodeChanges` is left to that change, a step two rules match goes to the first one listed, and a rule that matches nothing is a warning, not an error. For example, every tutorial window showing one tutorial turned into a quiet hint:

  ```json
  "nodeRules": [ { "match": "FlowNode_ShowTutorialWindow", "where": { "bUseArray": "" }, "kind": "FlowNode_TutorialGuide",
                   "fields": { "bShow": "true", "bShowInfoMessage": "true" }, "outputs": { "Completed": "Out" } } ]
  ```
- `valueRules`: one rule per table, field and `where`, as made by `rule`: `multiply` and `add` work on the game's value, and `set` replaces it.

  ```json
  "valueRules": [ { "table": "Items/MaceWeaponItem", "field": "WeaponAttack", "where": { "WeaponStrikeType": "Blunt" }, "multiply": 1.2 } ]
  ```
- `priority`: 1 to 9998, default 1000 when missing. The built files are named after `name` (letters, digits, dashes and underscores) plus `_<priority>_P`, so `FasterRecovery_1000_P`. Any priority makes the mod outrank the game's own patch; see [Mods that change the same files](#mods-that-change-the-same-files).

## Export formats

Field names are stable within a `formatVersion`. Cardinal writes version 1.

### Tables

`export tables` writes `DIR/<group>/<name>.json` and `.csv` for each table, plus `DIR/tables.json`.

Table ids (`list tables`) are `<group>/<name>`. Groups: `Items`, `Enemies`, `Skills`, `Quests`, `Other` (every remaining `DT_` data table in the game).

`tables.json`:

```json
{ "formatVersion": 1,
  "tables": [ { "id": "Items/MaterialItem", "group": "Items", "name": "MaterialItem",
                "source": "/Game/ROD/DataAssets/Items/ItemDataAsset", "rows": 53, "error": null } ] }
```

`<name>.json`:

```json
{ "formatVersion": 1, "table": "MaterialItem", "source": "/Game/ROD/DataAssets/Items/ItemDataAsset",
  "rows": [ { "key": "1",
              "fields": { "ItemKey": "ItemName_Material_1", "BuyAmount": 10, "...": "..." },
              "text": { "ItemKey": "Iron Ingot" } } ] }
```

- `key`: the row name, map key, or asset name for one-asset-per-row tables like quests.
- `fields`: the row exactly as the game stores it, in CUE4Parse's JSON form. Asset references are `{ "AssetPathName", "SubPathString" }` or `{ "ObjectName", "ObjectPath" }`; enums are `"EType::Value"`.
- `text`: English text for any field holding a game text key, keyed by the field's dotted path (`QuestData.NameKey`).

`<name>.csv` is the same rows flattened: one column per field, nested fields as dotted paths up to three levels, anything deeper or any list of objects as compact JSON, asset references as their path, and a `<field> (text)` column after each text key. UTF-8 with BOM.

### Game update reports

The **Game updates** tab's Export to CSV writes one row per change, UTF-8 with BOM, with the columns `in` (`Table` or `Text`), `place` (table id or language), `row` (row key or text namespace), `field` (field path such as `RecipeItems[1].ItemId`, or text key), `old` and `new`. A row or table added or removed as a whole has an empty `field`, or an empty `row` too; something new has an empty `old` and something removed an empty `new`.

### Maps

`export map` writes `DIR/<floor>.json`, `<floor>-cells.csv` and `<floor>-markers.csv`. Floors are `WL01` (Floor 1) and `WL02` (Floor 2). Units are Unreal units (1 = 1 cm); the map is seen from above with X to the right and Y down, which may not match the in-game map's orientation.

```json
{ "formatVersion": 1, "floor": "WL02", "map": "EchoesofAincrad/Content/ROD/Maps/Main/WL02/PL_WL02_WP.umap",
  "layers":  [ { "name": "Forest_2-2", "parent": "Blockout_WorldAreas", "developer": false, "cellCount": 126 } ],
  "cells":   [ { "package": "000TUCP9O1H1H8Q6RJNJTFZIN", "grid": "MainGrid", "level": 1, "x": 7, "y": -5,
                 "center": { "x": 179200, "y": -128000, "z": 0 }, "size": 25600,
                 "contentBounds": { "min": { "x": 0, "y": 0, "z": 0 }, "max": { "x": 0, "y": 0, "z": 0 } },
                 "layers": [ "Forest_2-2" ] } ],
  "markers": [ { "layer": "Measurements", "cell": "021HG6GV9VGTU3RAGU2E895KZ", "kind": "BP_LDBlockout_AreaTool",
                 "label": "Elite Combat 20.0m", "location": { "x": 0, "y": 0, "z": 0 }, "yaw": -122.2, "radiusMeters": 20 } ] }
```

- **layers:** the floor's World Partition data layers. `developer` marks layers the level designers left in the game: annotations (`Measurements`, `GimmickTools`), size references (`Reference`), the blockout (`Blockout_WorldAreas`), legends and labels. Everything else is part of the world, mostly regions such as `Forest_2-2`. `Blockout_WorldAreas` is also the parent of Floor 2's regions, so the game likely keeps it loaded.
- **cells:** every streaming cell. `package` is the cell's file under `<map folder>/PL_<floor>_WP/_Generated_/`. `grid` is `MainGrid` or an HLOD grid (distant low-detail versions). `level` 0 is the finest; each level up doubles `size`, the cell's edge length. `x` and `y` are grid indices at that level (`center / size`). `contentBounds` is what the cell actually contains, or `null`. `layers` is empty for cells that belong to no layer.
- **markers:** the actors in every developer layer's cells. `kind` is the actor's class without `_C`. `label` joins its text labels, or names its mesh when it has none. `radiusMeters` comes from labels ending in a size, like the combat circles, and is `null` otherwise.

The CSVs hold the same cells and markers flat. `layers` in the cells CSV is joined with `;`.

### Skills

`export skills` writes `DIR/<weapon>/<id>.json` for every action the hero has with a weapon, from normal swings and parry slashes to sword skills, plus `DIR/skills.json` listing them with any error. It reads the montages from both places the game keeps them: the `DT_SkillAnims_<body>_<weapon>` tables, and each sword skill's ability. The rapier's skills are only in their abilities, and the axe's only in the tables. Decoding the animation needs `CUE4Parse-Natives.dll` beside `Cardinal.exe`; the release has it, and `build.ps1 natives` builds it. All 211 actions take about 15 seconds.

```json
{ "formatVersion": 1, "id": "Linear", "tag": "Action.Ability.SwordSkill.Linear", "name": "Linear Strike",
  "weapon": "Rapier", "range": 800.0, "rangeAngle": 30.0,
  "male": [ { "asset": "/Game/ROD/ANM/CHR/Humans/Hero/Male/WRAS/00/SwdSkill/Linear_00/AM_HS_Male_WRAS_00_SwdSkill_Linear_00.AM_HS_Male_WRAS_00_SwdSkill_Linear_00",
              "length": 1.809,
              "windows": [ { "kind": "hit", "start": 0.597, "end": 0.695,
                             "settings": { "AttackShapeType": "EShapeType::ShapeType_Box", "BoxSize": { "X": 75.0, "Y": 250.0, "Z": 100.0 },
                                           "SocketName": "root", "Offset": { "X": 0.0, "Y": 200.0, "Z": 100.0 } } } ],
              "grip": [ { "time": 0.6, "position": { "x": -9.496, "y": 81.168, "z": 81.158 }, "rotation": [ 0.88454, -0.03895, -0.46102, -0.01326 ] } ] } ],
  "female": [], "missing": [] }
```

- **id** is the end of the action's tag, and `--only` takes either. Parry, dodge and riposte slashes are `FromParry`, `FromDodge` and `FromRiposte`; combination slashes end in their own name.
- **name**, **range** and **rangeAngle** come from the sword skill data, so actions that aren't sword skills have their id as the name and `null` for the others. Names are in the game language set in Setup.
- **male** and **female** hold the montages each body plays, often several, such as every swing of a normal combo. **missing** lists montages the tables name that aren't in your copy of the game, such as DLC partners' combination slashes.
- **windows** are in montage seconds. `hit` is when an attack can land, `input` when the next input is buffered, `invincible` the invincibility frames, `forced-motion` when the game moves the character itself, and `rumble` a controller vibration (`start` equals `end`). `settings` holds the notify's own values as the game stores them, so a hit has its shape, size, socket and offset, and a rumble names its force feedback effect. The game's hits don't follow the blade: most place a box or capsule on the character's `root` bone or a slash socket, and some (`bCustomSweep`) sweep their shape along authored `ControlPoints`. Quaternions in `settings` are `X`, `Y`, `Z`, `W`. The files leave out every value that equals the notify class's default, and for the game's own classes those defaults live only in the exe, so a hit missing a field has the default. Read from `Default__RODANS_CharacterAttack` with UE4SS on Steam build 25189403: `AttackShapeType` 1 (a sphere), `Radius` 50, `BoxSize` 10 x 100 x 10, `CapsuleHeight` 50, `SocketName` `hand_item_r_socket` (the weapon hand), `Offset` and `Pivot` 0, `SubdivisionCount` 1, `CheckHitIntervalDuration` 1/120 s, `bCustomSweep` false. A game update could change them; a UE4SS mod can always read them live.
- **grip** samples the right hand's weapon socket (`weapon_socket_r`) 60 times a second: its position in centimetres and its rotation as a quaternion `[x, y, z, w]`, both relative to the character's mesh. It's the grip rather than a sword tip because the equipped weapon decides the blade's length; the game's blades run along the socket's Z axis, about 80 cm for a one-handed sword and 90 for a rapier.

## Building

Want to build Cardinal yourself? Go for it! (｀・ω・´)

```
.\build.ps1           # debug build
.\build.ps1 run help  # build and run with arguments
.\build.ps1 test      # run the tests
.\build.ps1 publish   # one self-contained Cardinal.exe in publish\, with README, license and notices
.\build.ps1 release   # publish, then release\Cardinal-VERSION.zip, CardinalMappings-VERSION.zip and SHA256.txt
```

Needs the .NET 10 SDK. `build.ps1` keeps the SDK and every NuGet and .NET cache under `CARDINAL_TOOLS` (default `D:\dev-tools`) and temp files under `CARDINAL_SCRATCH` (default `obj\scratch`); set those to change where they go.

Building mods needs `retoc.exe` and `repak.exe` beside `Cardinal.exe`. The project copies them from `..\tools\retoc\retoc.exe` and `..\tools\repak\repak.exe` (not committed), or from the paths in the `RetocExe` and `RepakExe` MSBuild properties. retoc downloads `oo2core_9_win64.dll` next to itself the first time it runs; `publish` deletes any such copy so it never ships.

`tests/Cardinal.Tests` covers projects, merging, `.locres` reading and writing and the CSV round trip without the game. The rest read your own copy of the game, from Cardinal's saved settings or a `settings.json` named by `CARDINAL_TEST_SETTINGS`, and are skipped when there isn't one: they load every table, write each language's text back byte for byte, read both floors, and build, install and merge real mods. Those mods go into a folder of hard links to the game's containers under the temp folder, never into the game's own `~mods`, so the temp folder has to be on the same drive as the game.

`src/Cardinal.Core` reads the game: settings, the CUE4Parse session, tables, floor maps and the exporters, plus `Mods/` for projects, building, merging, the conflict scan and the game's asset registry (read and extended byte for byte, for adding new primary assets such as towns) (UAssetAPI edits the extracted files, retoc extracts and packs them, repak packs text) and `Text/` for the game's text (Cardinal reads and writes `.locres` files itself). `src/Cardinal` is the window and the command line, and both call the same core code.

## Credits

Cardinal stands on the shoulders of [CUE4Parse](https://github.com/FabianFG/CUE4Parse), [UAssetAPI](https://github.com/atenfyr/UAssetAPI), [retoc](https://github.com/trumank/retoc) and [repak](https://github.com/trumank/repak). Huge thanks to everyone behind them! (人◕ω◕) See `THIRD_PARTY_NOTICES.md`.
