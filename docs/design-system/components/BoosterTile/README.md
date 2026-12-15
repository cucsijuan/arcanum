# BoosterTile

A booster to choose for draft or sealed: the pack's art filling the tile's width, placed so the set's name on the pack shows, over a gradient of the pack's own colors, with a light band at the top and a dark band at the bottom for the set name.

- Game: `PackArt` in `PlaySetup.cs`. The gradient runs from a light to a dark pack color (from 0.33, 0 to 0.67, 1). White or clear margins of the pack image are trimmed first; the pack is drawn at 1.08 × the tile width with its name at 72% of its height, clamped inside the tile. Rounded clip, a white 0.12 edge.
- The grid scrolls by itself: two rows tall on PC, the free height on handheld.
