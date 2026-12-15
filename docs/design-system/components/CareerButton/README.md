# CareerButton

The career's buttons are old raised bevels in the pixel font: a flat face with a 2px edge in the face lightened 0.5 all round.

- Game: `CareerStyle.Button(text, pressed, size, primary)` with the `Web` or `Notes` theme (`CareerStyle.cs`). Content margins 14px left/right and 6px top/bottom from the outer edge; `CareerStyle.Slim` trims the vertical margin in bars (the window's X).
- Faces: websites `career-web-face`, paper notes `career-note-face` (wood), primary `career-primary` with white text (Buy, Search, Next). Hover lightens the face 0.12, pressed darkens it 0.1 with an edge darkened 0.45.
- Disabled, primary included, uses the theme's disabled face (`career-web-disabled` or `career-note-disabled`) with ink at 0.45 alpha.
- Buttons in one column of a list share one width (`.cr-btn.fixed`, 150px for "Buy · $price"), so a list reads as a column, not a ragged edge.
- Sizes: 20px on notes, 18px on CardMart, 16px in the grid and the title bar.
