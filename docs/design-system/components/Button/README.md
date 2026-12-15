# Button

Buttons: plain (`button-fill`, gold line) for actions, primary (`highlight`, bright line) for the one choice to make on a screen, disabled dimmed, and a gold glow for keyboard or controller focus. **All buttons look alike**: Alegreya Sans 16 in sentence case (never uppercase or Bebas), the same height and padding; the primary differs only by its fill and line.

A button always has its gold lines. A chosen nav row or switch option has the violet fill alone (no lines), so it never reads as a button.

- Game: `RoundStyle.Button(text, RoundKind.Button | Primary, size)`; `StyleButton` for an existing one. Footer buttons: `PlayFrame.FooterButton` (plain and primary both 16px, 41px tall, 23px side padding, ×1.2 on PC). Other screens' actions (Use this deck, See the whole deck →, Join) use the same size.
- Mockups: `.fb` plain, `.fpr` primary.
- One primary per screen (Start game, Use this deck). Destructive actions are plain with `bad-text`.
