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

## Adding and removing mods mid-playthrough

Each item gets the number its name points at, or the next free one when another item got there first. So adding or removing a mod with named items can, now and then, move another mod's item to a different number at the next Patch. A save only holds numbers, so on its own it would never notice.

That's what Cardinal's Errand is for. The moment a save loads, before you even pick a slot:

- **Items whose number moved** are moved to their new one, in every bag, chest and the item belt, and the game saves right away.
- **Items whose mod is gone** wait safely in the save as "Unknown mod item", even one you're holding in your hand. The side feed says how many are waiting, and Errand's lines in `UE4SS.log` name them. If another item takes their number, they step aside to a free one.
- **When the mod comes back**, after the next Patch, they turn back into themselves.

Errand writes down which named items each slot held, in `CardinalHangers.sav` next to the game's own save, so Steam Cloud carries it along too. Leave that file be.

The honest limits:

- **Errand has to be installed.** It comes with Cardinal. Without it, nothing keeps a save in step, so adding or removing item mods mid-playthrough can lose items.
- A waiting item has no model, since its art left with its mod. Please don't sell it: sold, it can't come back.
- With **no** mod with named items installed at all, Patch builds nothing, so the words "Unknown mod item" aren't there either. A waiting item then borrows the name of a plain item of its kind. It's still safe, and the log still names what it really is.
- The record next to the save only knows about items from the first load with Errand on. Anything older that already moved can't be traced back. (・_・;)

## Writing it right

- Give every item a name; never a number someone else might pick.
- Use the same name everywhere: drops, recipes, shops, your own Lua.
- Tell players to press Patch after installing your mod. Without it, named items don't exist yet.
- Equipping and upgrading named weapons are still being tested in game. Drops, chests and shops are working.
