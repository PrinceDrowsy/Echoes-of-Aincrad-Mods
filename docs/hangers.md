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
- **When you load a save, the framework hangs each mod item on a hanger.** It rewrites that hanger's data, name, model and icon in memory, so for this session the hanger *is* your item. A small record next to the save remembers which hanger holds which item.
- **Drops, chests, recipes and shops refer to mod items by name.** "Kobolds drop `author.mymod:frost_sword`" gets written into the game's live data when the save loads.
- **If the framework or a mod goes missing, nothing is lost.** The item waits as "Unknown mod item" in your save and comes right back when the mod returns. ٩(◕‿◕)۶

## What it means for you

**Modders:** you never touch an item number again. Two mods can't clash on a number they don't have, official updates can't steal your item's number, and craftable outfits stop fighting over a few dozen slots.

**Players:** you install Cardinal and press its Patch button, same as today. The framework comes with Cardinal (just like the Cardinal Mappings companion mod does) and needs UE4SS, which most mods already require. That's it!

**Existing mods:** Cardinal will offer a one-step "convert to hangers" for mods made the old way. Your art (meshes, textures, materials, physics) gets reused untouched. Saves that already hold your items by their old numbers would be converted once, and until that's proven safe, the plan is to keep the numbered version for existing playthroughs and offer the hanger version for new ones. Converting is always the author's choice, never mine.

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

Not solved yet: co-op. Each player's hangers can hold different items, so mod gear seen across players needs the host's record shared. I'm on it, but it's not figured out yet.

## Until then

If you're making item mods right now, with Cardinal or anything else:

- Skip IDs 38 to 43 for weapons, since the DLC owns them. Cardinal 0.7.0 already skips them for you.
- Keep anything craftable at 65,535 or below, because the game stores recipes as 16-bit numbers.
- Give every weapon an upgrade row under its ID (`<Type>WeaponEnhancement`), or equipping it crashes the game. Cardinal does this for you too.
- Put your own assets in a folder of your own, like `/Game/Mods/<yourname>/`, so two mods never overwrite each other's files.
- Don't ship your own copy of `CardinalRegistry_9999_P`. Let players press Patch instead.

Questions, ideas, "this breaks my mod"? Poke me on Cardinal's Nexus page or the GitHub repo! (*´▽`*)
