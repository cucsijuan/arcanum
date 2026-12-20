# CareerBrowser

The room's computer: a beige casing, a dark bezel and an old browser window whose tabs are the mailbox, the store's website and CardMart.

- Game: `CareerScreen.PlaceCasing` / `Casing` / `ShowWebPage`, tabs `BrowserTabs` (`CareerScreen.Mart.cs`). The casing is `monitor-shell` with a 4px `monitor-shell-edge` and radius 34, sized min(92% of the room's width, 95% of its height × 1.3) at aspect 1.3; the bezel is `monitor-bezel` with a 6px `monitor-bezel-edge`, radius 20. Under it "ARCANUM 486" (22px #7d735e), six vents and a green LED.
- Window: `career-chrome` with a 2px `career-ink-dim` edge. Title bar `career-titlebar`, 20px white "Site - www.address", a slim X button.
- Tabs: 230px minimum, 18px, a 30px icon drawn from SVG (mail, store awning, the CardMart logo), radius 6 on top. The current tab is `career-page` with ink text; the others are chrome darkened 0.08 with `career-ink-dim` text.
- The store's site: title 36px `career-titlebar`, nav links 22px (`career-link`; the current one ink with a 3px underline), page `career-page` with 18px padding. Forum boards: a green felt header (`forum-felt`), a list on `career-field-paper` with `forum-cardboard` edges, colored badges (14px white).
- CardMart: page `mart-page` (14px padding), navy banner (`mart-navy`, radius 8) with the logo, 36px name, 16px motto (`mart-motto`) and the cash.
- Forum spotlight row (a circuit event in the Events board, `CareerScreen.Spotlight.cs`, mockup `../../mockups/career/forum-spotlight.html`): gold paper fading to the forum stock (`Stock`), a 6px gold edge (`#c9971c`) on the left, a navy shield with a gold edge and a gold star (38×42), the title 22px in `career-titlebar`, the facts 15px in ink, and the countdown badge on the right: navy with a 2px gold edge and 14px gold text. The pinned post's callout has the same shield (52×58) on a paper box with a 2px gold edge and 8px radius.
