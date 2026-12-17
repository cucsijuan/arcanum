# ManaPip

A mana symbol: a round badge filled with its color, a 1px dark outline and the symbol in the middle (a number, X, or a color letter). The game has no original mana symbol art, so every mana symbol is a pip like this one. Costs are rows of pips with 3px between them. New screens use this component, not their own circles.

- Colors: W, U, B, R, G each have a fill and a letter color; any other symbol (a number, X, C, hybrid) is the grey generic pip.
- Sizes in use: 22px with a 13px symbol for cost rows in the action panel; 14px / 9px above hand cards; 20 / 12 mana pool; 18 / 11 deck builder lists; 16 / 10 limited lists.
- Game: `BoardStyle.MakePip(symbol, diameter, fontSize)`, `BoardStyle.MakeCostRow(cost, diameter, fontSize)`, `BoardStyle.ParseCostSymbols(cost)`, `BoardStyle.PipColors(char)`. The symbol is centered by its ink (`InkCenteredText`), not by the font's line.
- Mockups: `.pip`, with `.pip-w`, `.pip-u`, `.pip-b`, `.pip-r`, `.pip-g`, `.pip-other`. Set the diameter and symbol size with `--pip` and `--pip-font` (defaults 22px and 13px), for example `style="--pip:14px;--pip-font:9px"`. Mockups center the symbol by its line box, so a letter can sit a pixel off the exact center that the game draws.
