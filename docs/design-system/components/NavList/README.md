# NavList

The nav list down the left of a screen: Bebas headings per section, flat rows in Alegreya 16, the chosen row the `highlight` fill alone (no lines, no panel border of its own), mouse hover the `highlight-dim` fill, sections parted by fade dividers.

- Game: `PlayFrame.NavItem(text, chosen, pressed)` (`RoundKind.Chosen` / `Flat`) (padding 10 × 6, ×1.2 on PC; 4px tall padding on handheld), headings with `RoundStyle.Title`.
- Mockups: `.row`, `.on`, `.h`, `.div`.
- Controller focus on a row (`RoundStyle.ListRow`): no gold ring and no glow over the row's own box. The focused row's text turns `gold`; an unchosen row also gets the `highlight-dim` fill; the chosen row keeps its violet fill. The same goes for a picker's group rows and section headings.
- The online kind of game opens the list with an Online section: "Open a room" and "Join a game" (`BuildFormatNav(..., online: new OnlineChoices(...))`); the join page shows the same list with "Join a game" chosen.
- Rows that can't be chosen now still look normal; say why in the aside. On handheld a closed section reads "Draft · Sealed ▸".
