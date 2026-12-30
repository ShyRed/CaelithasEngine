# `BodyScreen`: planets to pick and change

Status: the flow is **decided** by the maintainer (2026-12-26); built, and shown by [the sample](sample-worlds.md#planets-in-the-players-menu) · Package: `CaelithasEngine.UI` (`BodyScreen`, `BodyRow`, `BodyChoice`, `IBodyTrips`) · Extends [body-recipes.md](body-recipes.md) and [ui-kit.md](ui-kit.md)

Two Screens in which a player or a developer picks a planet, has it made and goes there, while the game runs on. It is where every feature of a body is shown ([body-landforms.md](body-landforms.md#the-rules)). A game that never opens it has nothing of it, and trimming removes it.

## The flow

1. **Pick one** from a list: the game's examples, then the engine's five starting points. Confirming one starts making it. Two lines say what it is and how far it is.
2. **Go there.** If it isn't ready the player leaves as soon as it is, and the button calls that off meanwhile. So does picking another planet, or changing this one. While away there is a way home on this Screen too.
3. **Change it:** a second Screen with every value, by pages. Nothing is made before the player says so. What they made is first in the list from then on.
4. **Random planet:** a Seed, and sea, warmth and heights drawn with it, mild enough to walk on, with the volcanoes and old ranges it would have by itself. A Seed alone gives much the same climate each time, as light and orbit are the same.

## Decisions

| Topic | Decision | Why |
| --- | --- | --- |
| Rows | Each value is a `BodyRow` in one list, `BodyRow.All`, and the Screen shows whatever rows it gets, in an area that scrolls | A new kind of Landform is one more entry; nothing else moves, by test |
| Set or open | A row says in words and by its mark whether its value is set or as the body would have it (`OpenValue`). Values that only the finished body has are "as it comes" | A Pin wins over what physics gives, so the player should see which are theirs |
| None, some, or its own | On the page "Landforms" 0 is a set value like any other, and open is as many as the planet would have. The planets there were before have 0 and keep it until the player lets go of the row. "Everything as it comes" lets go of all rows, so it adds volcanoes and old ranges, and its help says so; a body without rain or sea gets its craters too | In the Recipe null means "as the body would have it" everywhere, and only the default differs ([why](body-landforms.md#the-rules)) |
| Seed | 1 to 999, by left and right or at random; code takes any | The kit has no text field. Each of these can be reached and told to somebody else |
| To the bit | A row rounds to three decimals, and only a value that was changed is written | A planet made here equals the one written in code, with the same key |
| Words | A check's outcome is a sentence. Nothing is refused | [What a check may say](body-recipes.md#what-a-check-may-say) |
| Off the main thread | Checks run on the thread pool, one at a time, as each takes 10 to 20 ms | A slider that is held would cost a Frame each step |
| Travel | The game does it, through `IBodyTrips`. A game without travel hands in its `BodyList`, and the Screen has no buttons to go | The engine can't know how a game takes its players somewhere |

## What it doesn't do

Edit other Recipes, compare before and after, draw maps, paint masks, place single Landforms by hand, save JSON or copy C#. That is the Editor's Recipe editor ([editor-and-tools.md](editor-and-tools.md), M8), which may use these rows. Its text is English until the engine has translated text.

## Tests

`BodyScreenTests`, headless on the kit: the whole way by pad, keys and mouse, ending with the Recipe a developer would write; a row more moves nothing, and all fits 1280 × 720 with a pad's text; the focus stays in view in lower windows; every row sets its value within the range the engine takes, to the bit, and lets go of it; what wasn't changed stays; a game without travel; the words for each kind of check; zero bytes a Frame at rest.
