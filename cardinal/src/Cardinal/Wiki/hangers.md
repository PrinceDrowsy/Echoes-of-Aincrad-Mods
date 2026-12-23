---
section: Frameworks
---
# Hangers: items with names, not numbers

Every item in Echoes of Aincrad is a category plus a number, and two mods picking the same number is how swords turn into somebody else's. Hangers take numbers off your hands: your item gets a name, and Cardinal's Patch button gives it a number on each player's PC. No more guessing, no more hoping. (๑•̀ㅂ•́)و✧

## Giving an item a name

Make the item as usual, with **New item from this row**, and give it a name instead of an ID. The window fills one in from your project and the item's English name. On the command line it's `new item MyMod.json --from ROW --name TEXT --description TEXT --named someone.frost:frost_mace`.

A name looks like `author.mod:item`, all lower case:

- before the colon: you and your mod, as in `someone.frost`. Letters, digits, dots, dashes and underscores.
- after it: the item, as in `frost_mace`. Letters, digits and underscores.

Pick it once and keep it. The name *is* the item, so renaming it later makes a different item.

These kinds can have names: one-handed swords, rapiers, daggers, maces, two-handed swords, axes, scimitars, shields, outfits (tops, trousers and gloves), usables, materials and key items.

## Using the name everywhere else

Anywhere your project needs the item's number, write `{@someone.frost:frost_mace}` and Patch fills it in:

- **Drops and chests:** a list entry with `ItemId={@someone.frost:frost_mace}`. See [Lists in tables](https://github.com/PrinceDrowsy/Echoes-of-Aincrad-Mods/tree/main/cardinal#lists-in-tables) in the README.
- **Recipes:** point a recipe's `ItemData.ItemId` at it.
- **Shops:** on the Mod tab, press **Shops...**, pick the shop and your item by its name, and press **Sell it here**. Goods sold only on some days are on the [Aincrad Calendar](calendar) page.
- **Padded numbers:** `{@someone.frost:frost_mace:00000}` writes the number with leading zeros, the way asset names like `AvatarParts_Mace_09500` want it.

You can name another mod's item too, as long as players have that mod installed. If they don't, Patch stops and says which item is missing, instead of building a mod with a hole in it.

## What Patch does

Each player presses **Patch** after installing or removing mods, as they already do. Patch then:

1. reads every installed mod's list of named items,
2. gives each item a number, from a range far away from the game's own,
3. builds one more mod, `CardinalHangers`, on top of all the others, with every named item and everything that refers to one.

The numbers come from the names alone, plus which other named items are installed. **Same mods, same numbers, on every PC.** That matters for co-op, since the game sends items between players as bare numbers. And because Patch builds every named item on top of whatever the installed mods already change, two mods adding items don't knock each other out, with no merging needed.

`check` shows your items with the numbers they'd get on your own game, so you can test before anyone patches.

## The ranges

Mod items live far above the game's own numbers, so neither updates nor DLC walk into them:

- **Weapons and shields:** 1000 to 9999 of each kind. The game finds a weapon's model by the last four digits of its number, so no two mod weapons of a kind ever share those.
- **Outfits:** sets 500 to 999. A top, trousers and gloves share their set's number, like the game's own pieces.
- **Usables, materials and key items:** 10000 to 59999 each.

## The honest limits

- **Numbers follow the installed mods.** Each item gets the number its name points at, or the next free one when another item got there first. So adding or removing a mod with named items can, now and then, move another mod's item to a different number at the next Patch, and so can a mod that picked its own number inside a range. It's rare, since the ranges are huge next to the handful of items one playthrough holds.
- **Saves keep numbers, not names.** An item already in a save stays on its old number, so if that number moves, or its mod is gone, the item doesn't come along. Nothing watches over that yet.
- So, for players: **don't add or remove mods with items in the middle of a playthrough.** Install them first, press Patch, then play. (・_・;)

## Writing it right

- Give every item a name; never a number someone else might pick.
- Use the same name everywhere: drops, recipes, shops, your own Lua.
- Tell players to press Patch after installing your mod. Without it, named items don't exist yet.
- Equipping and upgrading named weapons are still being tested in game. Drops, chests and shops are working.
