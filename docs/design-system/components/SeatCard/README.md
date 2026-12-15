# SeatCard

A seat in a game: a panel with the player's name (Bebas, gold), the seat number, their deck's art with its name over a dark shade, a one-line summary and the controls to rename or change the deck. A free seat in an online room is a dashed place.

- Game: seat cards in `PlaySetup` / `OnlineScreen` built from `PlayFrame` (art 112px tall on PC, 96 on handheld; framed 16). Handheld: no seat number, focus is a 3px bright line with a soft glow (`shadow-focus`). Free seat: `DashedPanel`.
- Clicking the art opens the deck picker.
