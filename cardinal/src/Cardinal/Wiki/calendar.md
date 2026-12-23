---
section: Frameworks
---
# Aincrad Calendar

One shared date for every mod. Christmas Eve is the 24th of Holly for everyone, and two holiday mods can share a festival instead of each running a clock of its own and fighting over it. Cardinal's Errand keeps the date, so there's nothing extra for players to install. (๑˃ᴗ˂)ﻭ

## The months

Aincrad's months are trees. Seven come straight from the books: Acacia (March), Cherry (April), Cinnamon (August), Hazel (September), Ash (October), Cypress (November) and Holly (December). February is Maple, from Kawahara himself, who answered a reader on X. Nobody names the other four, so the calendar fills them in: **Pine** (January), **Oak** (May), **Myrtle** (June) and **Willow** (July). Those four are mine, not canon, so don't quote them as the books'. A date reads "Holly 24" in English and "ヒイラギの月24日" in Japanese.

## Real dates or Aincrad days

Each save picks one, the first time it loads with the calendar:

- **Real dates:** today's date and your PC's clock, sun included. Evening in your room is evening in Aincrad.
- **Aincrad days:** a day goes by in 36 minutes, the game's own clock speed, with day and night in towns too. A save that already has some progress starts on the day the books' front line reached its highest floor, so a player who just opened floor 2 lands in early December 2022. After that it's their own Aincrad, and it drifts from the books as they clear floors early or late.

A save can switch later with the **Calendar** row on the chest in its room. The date jumps, and going back to Aincrad days picks up where they left off. Story scenes that need a time of day still get it. In co-op everyone follows the host's date, and a guest's own save never changes.

## Lines on a date

In Cardinal, a new line can wait for a day: `new line ... --on christmasEve`. It takes:

- a shared holiday: `newYear`, `christmasEve`, `linkStart` (Cypress 6) or `gameCleared` (Cypress 7)
- a date as month-day: `12-24`
- a few days from one: `12-30+4` runs from Holly 30 to Pine 2, right through New Year
- a weekday: `saturday`

It's checked with the game's own story steps, so there's no script to write. Players without the calendar simply never hear the line, and nothing breaks.

## Goods on a date

In the Shops window, tick **Only on** before **Sell it here**, and the shop sells that item on those days only: festival treats on Holly 24, a market stall on Saturdays. It takes the same days as lines. Patch hands the list to Errand, which puts the goods on the shelf when their day comes and takes them off again afterwards. So players need to run Patch after installing, the same as for mod items. Give the item a price, or it shows as -1 Col. (◕ᴗ◕✿)

## NPCs on a date

An NPC can show up on some days only, like a carol singer on Christmas Eve or a trader who comes to town on Saturdays. In the NPC's schedule, tick **Only on** for a stop and give its days. The game checks them itself when the town loads, the same way it checks story progress, so there's nothing to run. One catch: a stop's days can't run past New Year. Give it two stops instead, one until Holly 31 and one from Pine 1. Without the calendar, a stop with days just never comes.

## In Lua

Put `local Calendar = require("AincradCalendar")` at the top of your script. The editor autocompletes the rest. (ﾉ´ヮ`)ﾉ*: ･ﾟ

- `Calendar.today()`: today's date, with `year`, `month`, `day`, `weekday` (1 is Sunday), `season` and `moon` (0 is a new moon, 0.5 a full one). It's nil until the save has picked a calendar, so date-tied things should just stay hidden then.
- `Calendar.format(date)` and `Calendar.monthName(month)`: "Holly 24" and "Holly". Pass `"ja"` for Japanese, or `"kanji"` for how the elves write it.
- `Calendar.event(name, {month = 12, day = 30, days = 4})`: declare an event of your own. Only your mod sees it, since every mod runs in a Lua of its own. To join a shared holiday, just ask for it by name instead of declaring a rival one.
- `Calendar.running(name)` and `Calendar.events()`: is it on today, and what's on today.
- `Calendar.watch(function(today, why) ... end)`: called after every load (`why` is `"load"`) and whenever the day turns (`"day"`). It waits while a menu is open, so a shop row never vanishes mid-purchase.

Ask for the date when you need it instead of keeping it, since the day moves on. And please never set the date yourself. Only Errand writes it, so every mod agrees. (｀・ω・´)

## Testing on another day

Nobody wants to wait until December to test a Christmas line. Open Errand's settings, `ue4ss/Mods/CardinalsErrand/Scripts/config.lua` in the game's `Binaries/Win64` folder, and set `PRETEND_DATE = "2022-12-24"`. Start the game and every mod sees Christmas Eve. The save's own calendar isn't touched, so set it back to `""` when you're done and nothing's lost. (｀・ω・´)ゞ
