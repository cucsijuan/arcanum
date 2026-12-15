# DeckTile

A deck as the deck picker shows it: the art of the card that stands for it inside a rounded border in the deck's colors as diagonal bands (`mana-*` tokens; two commanders split by a gold diagonal), the set code top left, the kind of deck top right and the name over the bottom of the art.

- Game: `DeckTile` with `shaders/deck_tile.gdshader`; 160 × 126 px tiles (×1.2 on PC). Chosen or focused: a 2px `text-on-highlight` line and a gold glow; hover: a 1px bright line. Click chooses, again opens; right-click (Y on a controller) views.
- The name shrinks to a least size, then is cut short with "…".
