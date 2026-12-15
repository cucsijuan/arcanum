# CareerNote

A paper note over the store's or room's picture: the booster rack, the preconstructed decks, the counter, event results.

- Game: `CareerScreen.OpenNote` / `DrawNote` (`CareerScreen.cs`), theme `CareerStyle.Notes`. The page dims behind it (black 0.45). Paper `career-paper`, 4px `career-paper-edge` border, radius 6, 24px padding, anchored 20%–80% wide and 10%–92% tall. Title 34px in `career-paper-edge`, the X button at the right.
- Booster rows: the set's first kind 22px ink, its other kinds 20px `career-paper-edge`; on the right a primary "Buy · $price" (fixed width) and "Open". Rows 12px apart; the list scrolls.
- Boosters note: the week's set out of Standard sits first in a notice (`.cr-notice`): `notice-fill`, a 2px dashed `notice-line`, radius 6 and 24px padding on every side, a headline (22px `notice-title`) and the store owner's story (18px `notice-text`) with the signature on its own right-aligned line, then its rows (inset with the notice). Below, a "STANDARD" label (18px `career-paper-edge`) heads the store's usual stock.
- Nothing inside a framed box touches its edge.
