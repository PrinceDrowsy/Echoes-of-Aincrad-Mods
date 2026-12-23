# Aincrad Calendar: why the months are trees

Holiday mods, seasonal menus, NPCs who only show up for a festival: they all need to agree on what day it is. So Cardinal's Errand is getting one shared calendar that every mod reads, and that calendar names its months after trees. If you've only played the game, that probably sounds random. It isn't! Here's where it comes from, so your mod gets the dates right too. Nothing here is released yet, and details may still change.

## Where it comes from

In the Sword Art Online light novels, Aincrad keeps the real-world calendar, but each of its twelve months is named after a tree. Kawahara says so himself in the afterword of *Material 1: Sugary Days*, giving September, the Month of the Hazel, and October, the Month of the Ash, as examples.

And it's not just flavour text. Everyone in Aincrad actually uses them:

- **The game system.** The Monument of Life records a death as 《サクラの月22日、18時27分》, "Cherry 22, 18:27" (Volume 8). It doesn't say "April 22", it says the Cherry month.
- **NPCs.** Kizmel, the dark elf knight, talks about "every year at the end of the Holly month, what humans call December" (*Progressive 5*). To the elves the tree name is the normal one, and "December" is the humans' word for it. Elves even measure age in months: two knight commanders are "in their Cinnamon or Hazel years", about sixty or seventy in human terms (*Progressive 9*).
- **Players.** Kirito narrates with tree months ("Aincrad's calendar was in the Month of the Ash, deep into autumn", Volume 1), and still thinks of the real month in the back of his head. Players know both.

Echoes of Aincrad itself has no months at all: only a time of day, plus seasons and festivals mentioned in its lore. So the tree calendar fills a gap and doesn't contradict anything in the game. (≧▽≦)

## The twelve months

| Month | Name | Japanese | From |
|---|---|---|---|
| January | Pine | マツ (松) | mine |
| February | Maple | カエデ (楓) | Kawahara on X, February 27, 2025 |
| March | Acacia | アカシア (金合歓) | *Progressive 9* |
| April | Cherry | サクラ | Volume 8 |
| May | Oak | カシワ (柏) | mine |
| June | Myrtle | ギンバイカ (銀梅花) | mine |
| July | Willow | ヤナギ (柳) | mine |
| August | Cinnamon | ニッケイ (肉桂) | *Progressive 9* |
| September | Hazel | ハシバミ (榛) | *Material 1*, *Progressive 9*, *Mystery Labyrinth* |
| October | Ash | トネリコ | Volume 1, *Material 1* |
| November | Cypress | イトスギ | Volume 1 |
| December | Holly | ヒイラギ | Volume 2, *Progressive 5* |

February isn't in any book, but Kawahara named it himself: a reader on X asked him in 2025, and he said Maple, since that's when maple syrup gets harvested. Nobody names January, May, June or July, so I picked those four. I didn't take them from fan wikis, whose lists disagree with each other and with the books (though the ones that had Maple for February were right!).

## Why these four

Here's the neat part: most of the books' trees mark what that month is doing. Acacia is the yellow mimosa of late winter, Cherry is, well, cherry blossom season, Hazel is when hazelnuts ripen, Holly is Christmas, and Cypress, the Mediterranean tree of mourning, gets the month of All Saints'. Kawahara's Maple does it too: maple sap runs in late winter, so February is exactly when it's tapped. So I gave my four the same job:

- **Pine, January.** Pine is the New Year tree in Japan: kadomatsu by every door, and the first days of the year are literally called "within the pines" (松の内). Evergreen, so it means a long life.
- **Oak, May.** On Children's Day, May 5, families eat kashiwa-mochi wrapped in oak leaves. The old leaves don't fall until the new buds have grown, so the tree stands for parents staying until the next generation is ready.
- **Myrtle, June.** The wedding tree: Aphrodite's plant, carried in royal bridal bouquets for over a century and a half. June brides, and the town's flower arch for weddings.
- **Willow, July.** Summer is ghost story season in Japan, and ghosts appear under willows: 柳の下の幽霊. Spooky Willow month. (((;ꏿ_ꏿ;)))

I also skipped trees Aincrad already uses for something else, because two things with the same name is just confusing. The elven knight orders are named after trees too (Sandalwood, Pagoda tree, which is Kizmel's own order, and Trifoliate orange), so none of those became months.

## Writing dates in your mod

- **NPCs and anything in-world** say the tree month: "Hazel 23", "the Month of the Holly". A townsperson talking about "September" would sound like a player.
- **Elves** write the kanji forms (肉桂, 榛, 金合歓) in Japanese text. Everyone else uses katakana.
- **Players** can use either, the way Kirito does.
- **The system clock** is Aincrad Standard Time (アインクラッド標準時). Its announcement when the game is cleared gives the date by number ("November 7, 14:55"), so system messages can use numbers.

Please don't hard-code any of this yourself (future you will thank you). Just ask the framework for today's date, and it gives you the month, day, weekday and season, with the month's name in English and Japanese.

## Real dates or Aincrad days

In the books, Aincrad follows the real calendar, so Christmas is on Christmas. Some players would rather have dates move with the game's own day and night cycle, though. When a save is created, or loads with the calendar installed for the first time, the game asks which one you want, and that save keeps its choice. With real dates, the sun follows your real clock too, so evening in your room is evening in Aincrad (story scenes can still skip ahead to night when they need to). Aincrad days is more like picking a game speed: a whole day goes by in 36 minutes (the game's own clock speed, 40 times real time), with sunrise and nightfall in towns too, and the date turns over at midnight. It's your Aincrad, so it won't always match the books. Clear a floor faster than the front line did and you'll get there earlier than canon (sneaky!). To switch later, use the Calendar row on the chest in your room: the date jumps to match, and going back to Aincrad days picks up where they left off. Every mod then follows the same day, so two holiday mods can share a festival instead of each running its own clock. :3

In co-op, everyone follows the host's date, so a festival shows up on every screen at once. Your own save doesn't change, though: it keeps its own date and choice, and picks up right where it left off when you're back in single player.
