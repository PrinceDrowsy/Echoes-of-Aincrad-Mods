# Hangers: mod items without ID conflicts

Are you tired of picking an item ID and just *hoping* nobody else picked it too? Worried the next update quietly turns your sword into somebody else's? (╯°□°)╯ Same. So here's what I'm building for Cardinal, shared early so you can plan for it. Nothing here is released yet, and details may still change as testing goes on.

## The problem

Echoes of Aincrad identifies every item by a category and a number: in your save, your inventory, recipes, shops and drops. A mod that adds an item has to pick a number, and that number can go wrong two ways:

- **An official update or DLC uses the same number.** The game's DLC already calls dibs on weapon IDs 38 to 43 of every weapon type, even for players who don't own it (sneaky!). A mod weapon sitting on one of those shows no model or freezes the equipment menu.
- **Another mod picks the same number.** Then one mod's item turns into the other's, or the two fight over it.

On top of that, the game caps some of these numbers. Recipes are stored as 16-bit values, so anything craftable has to stay at 65,535 or below, and craftable outfits (item ID = set × 1000 + 1) only have room for a few dozen sets. A few dozen. For every outfit mod ever. (´・ω・`)

## The idea: hangers

- **A small framework owns a fixed set of "hanger" items for each item type**: maces, outfits, usables and so on. They ship once, as ordinary items with a plain placeholder look.
- **Mods never pick numbers.** A mod item is just a name, like `author.mymod:frost_sword`, plus its stats, text, model, icon and recipe.
- **When you load a save, the framework hangs each mod item on a hanger.** It rewrites that hanger's data, name, model and icon in memory, so for this session the hanger *is* your item.
- **Your item's name picks its hanger**, and it picks the same one on every PC. Same mods, same hangers, every save, every player. No dice rolls! A little record next to your save only steps in if adding or removing a mod ever bumps an item onto a different hanger, and then the framework scoots it over for you when the save loads.
- **Drops, chests, recipes and shops refer to mod items by name.** "Kobolds drop `author.mymod:frost_sword`" gets written into the game's live data when the save loads.
- **If the framework or a mod goes missing, nothing is lost.** The item waits as "Unknown mod item" in your save and comes right back when the mod returns. ٩(◕‿◕)۶

## What it means for you

**Modders:** you never touch an item number again. Two mods can't clash on a number they don't have, and official updates can't steal your item's number.

**Players:** you install Cardinal and press its Patch button, same as today. The framework comes with Cardinal (just like the Cardinal Mappings companion mod does) and needs UE4SS, which most mods already require. That's it!

**Existing mods:** Cardinal will offer a one-step "convert to hangers" for mods made the old way. Your art (meshes, textures, materials, physics) gets reused untouched. Saves that already hold your items by their old numbers would be converted once, and until that's proven safe, the plan is to keep the numbered version for existing playthroughs and offer the hanger version for new ones. Converting is always the author's choice, never mine.

## The honest limits

Hangers fix *who* owns a number. They can't make the game's boxes any bigger though, so here's the fine print, no hiding it:

- **The closet has a size.** Weapons and usables get tons of hangers, way more than anyone's hoarding from mods in one playthrough. Craftable outfits are the squeeze: they're still outfits, so they live in sets 31 to 65, which means **about 32 different mod outfits you can craft in one save**. Your fashion budget, basically. (´・ω・`) Outfits from shops, chests, drops or quests skip that limit, and one more test (can a recipe's number differ from the item it makes?) might blow the limit away entirely. It's next on my list!
- **The hangers have numbers.** One block, picked once, parked near the top of the range, as far from official numbers as it gets. Cardinal checks it after every game update. If an update ever did land on it, every hanger mod would feel it at once, but it'd also get fixed once, for everyone, in one framework update. One fix instead of fifty!
- **It all happens live.** Item data gets rewritten every time a save loads, so timing matters: menus that cache stuff early, or that one item you grab right before the game saves. Both are on the test list below.
- **The record next to your save is just a safety net.** Hangers come from names, so restoring a backup or carrying your save to another PC just works with the same mods. And if the record ever goes poof, your items wait safely as placeholders.

## Where it's at

Two in-game tests decided whether this could work at all, and both passed on December 2, 2026, with the community UE4SS build! (ﾉ◕ヮ◕)ﾉ*:･ﾟ✧

1. **The game uses item data changed in memory.** A runtime Lua mod renamed an item at the title screen, and the equipment menu showed the new name.
2. **A weapon's model can be switched in memory.** Copying the model pointer from another weapon's model asset made the item show that model after re-equipping. (Writing a text path straight into the model field crashes UE4SS, so copying is the way that works.)

Still to test before anything ships:

- changes applied after a save loads, and that they hold while you play
- new item names and icons
- drops, chests, recipes and shops written at runtime
- placeholders surviving untouched when the framework is removed
- tracking items you newly pick up before the game saves
- converting a save from old numbers
- memory use, which should be next to nothing: a few hundred small rows, with models loading only when shown, like any item

## Modded co-op

Here's the fun part: since hangers come from names, you and your friend get the exact same hangers as long as you have the same mods. Nothing to sync, nothing to remap when someone joins, and your Frost Sword is a Frost Sword on both screens. :3

- **Same mods? Checked for you.** The framework shows a short code for your hanger mods and their versions, in game and in Cardinal. Same code, same hangers, done. Different codes get a plain warning saying exactly what's off, before any items cross over and turn into something weird.
- **Missing a mod your friend has?** You'll see "Unknown mod item" for theirs. Nothing gets lost.
- **Someday:** sending that code over the connection, so a mismatch pops up the second someone joins. That needs a way to pass messages between the two games, so I'd love to cook that up with Squall19951, who makes [SeamlessAincrad Coop](https://www.nexusmods.com/echoesofaincrad/mods/105)!

Still to test for co-op: how SeamlessAincrad Coop moves items between players, and that two PCs really land on the same hangers.

## Until then

If you're making item mods right now, with Cardinal or anything else:

- Skip IDs 38 to 43 for weapons, since the DLC owns them. Cardinal 0.7.0 already skips them for you.
- Keep anything craftable at 65,535 or below, because the game stores recipes as 16-bit numbers.
- Give every weapon an upgrade row under its ID (`<Type>WeaponEnhancement`), or equipping it crashes the game. Cardinal does this for you too.
- Put your own assets in a folder of your own, like `/Game/Mods/<yourname>/`, so two mods never overwrite each other's files.
- Don't ship your own copy of `CardinalRegistry_9999_P`. Let players press Patch instead.

Questions, ideas, "this breaks my mod"? Poke me on Cardinal's Nexus page or the GitHub repo! (*´▽`*)
