# ScreenFrame

The frame every redesigned screen shares: a header (back link and title on the left, a switch in the middle, an optional slot on the right), then the nav panel, the center column and the aside panel, then a footer with the help line and the buttons.

- Game: `PlayFrame.Build(screen, title, back, …, nav, aside)`; `HeaderLink`, `FooterButton`, `Divider`, `TitleBlock`. Call `RoundStyle.TightLines(screen)`.
- Header and footer bands (`PlayFrame.Band`, the deck builder's header too) are `header-fill` with a 2px gold line (#e2b04a at 0.5) the whole width along their inner edge.
- PC: header 76, footer 64, nav 250, aside 290, gaps 16, margins 20 (all ×1.2). Handheld: header 60, footer 44 with the hint bar, nav 200, no aside.
