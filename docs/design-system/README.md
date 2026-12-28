# Arcanum

The look of the game's menus and screens: a violet nebula night, panels framed in a thin double gold line with a small diamond in each corner, Bebas Neue titles and Alegreya Sans text. This system records how the redesigned screens (deck picker, deck builder, Play, online rooms, draft and sealed) are built, so later screens follow the same rules, and it keeps the approved mockups for the next iterations.

**The mockups lead, the game follows.** When a screen has an approved mockup, the game matches it: layout, header, panel grid, fonts, line spacing and control styles. A difference is fixed in the game, never accepted as "close enough". If the game cannot draw something the mockup shows, change the game's drawing code (RoundStyle, RoundFrame) rather than the design.

## Where things live

| What | Where |
| --- | --- |
| Palette, fonts, boxes, buttons, switches, pills, keys, dividers | `scripts/UI/RoundStyle.cs` (`RoundStyle`, `RoundFrame`, `RoundSwitch`, `FadeDivider`, `RoundDivider`) |
| Screen frame: header, nav / center / aside, footer, PC vs handheld sizes | `scripts/UI/Menu/PlayFrame.cs` (`PlayFrame`, `DashedPanel`) |
| Deck tiles and the deck picker | `scripts/UI/Decks/DeckTile.cs`, `DeckPicker.cs`, `shaders/deck_tile.gdshader` |
| Picker windows (the playmat picker, the picture browser) | `scripts/UI/Menu/PickerWindow.cs` (`PickerWindow`, `PictureTile`), `PlaymatPicker.cs`, `ImageBrowser.cs` |
| Booster tiles | `PackArt` in `scripts/UI/Menu/PlaySetup.cs` |
| Line heights as the mockups draw them | `RoundStyle.TightLines(root)` / `Tighten(control)`; every other label: `scripts/UI/TextLines.cs` |
| The board's action panel (prompts, respond, payment) | `scripts/UI/Board/GameBoard.cs` (`BuildActionPanel`), `scripts/UI/Board/Kit/BoardScreen.Panel.cs` (`PlaceActionPanel`, `FitPanelHeight`) |
| Mana symbols (pips, cost rows, pip colors) | `scripts/UI/Board/Kit/BoardStyle.cs` (`MakePip`), `scripts/UI/Board/ManaPips.cs` (`Row`, `Pip`, `Colors`), `scripts/UI/Board/Kit/InkCenteredText.cs` (the symbol's centering) |
| Career look: pixel font, websites, paper notes, HUD tags | `scripts/UI/Career/CareerStyle.cs`, `CareerScreen*.cs`, `ArtScene.cs`, `CareerGuide.cs` |
| Mockup sources (HTML boards) | `mockups/play/`, `mockups/deck/` in this folder |

The CSS in `components/bundle.css` draws the same shapes for HTML mockups: start a new mockup from it and from these tokens.

## Content fundamentals

- English UI text, short and plain: "Change deck", "Start game". Sentence case for text and every button (no uppercase buttons); Bebas titles and headings are UPPERCASE.
- Name things by what the player sees: a seat is "You" or "Computer", a deck shows its name, its count and "legal".
- The computer opponent is "the computer" or "bot". No brand names of other games anywhere.
- Secondary facts go after a middle dot: "100 cards · led by … · legal".
- An arrow ends a link that leaves the screen ("See the whole deck →"); "←  Menu" goes back.

## Visual foundations

- **Ground:** `nebula-base` with two radial glows, `nebula-glow-top` at the top left and `nebula-glow-bottom` at the bottom right (the game draws its nebula art instead). Everything sits on `night` at the edges.
- **Panels:** `panel-fill`, a 2.4px outer gold line at `radius-panel` and a 1.1px inner line at 0.7 opacity 5.5px inside, a diamond in each corner, all in the gold gradient #ecc56a → `panel-line` → #e6bb5e. The 16px frame is the padding. The game draws it in code (`RoundStyle.Panel`, `Framed`).
- **Controls:** one 1px gold line (`line`) outside the fill and a faint second line (`line-faint`) 4–6px inside. Plain buttons are `button-fill`; the choice to make (primary button) is `highlight` with `line-bright` and `text-on-highlight`. A chosen nav row or switch option is the `highlight` fill alone with no lines, and hover is `highlight-dim`: lines mean a button. Wells (fields, switch strips) are `well-fill`.
- **Text colors:** `text` for content, `dim` for labels and secondary facts, `gold` for titles, headings and links. Status uses pills: green `ok-*`, red `bad-*`.
- **Dividers:** a 1px `line-soft` line that fades to nothing at both ends, with 10px above and below.
- **No** shadows besides the focus glow, no gradients besides the ground, the frame gold and the deck/booster art shades, no emoji.

### Type and line spacing

- Bebas Neue for screen titles, page titles, tabs, headings and seat names, letter-spaced (`.06em` titles and tabs, `.12em` headings, `.14em` the back link).
- The game ships the font files (`fonts/bebas-neue/BebasNeue-Regular.ttf`, `fonts/alegreya-sans/AlegreyaSans-Medium.ttf`); mockups and this system load the same faces from Google Fonts (`components/bundle.css`).
- Alegreya Sans Medium for everything else; bold (embolden 0.7 in the game) for deck names over art, counts and values.
- **Line height is the mockup's:** 1.2 for one-line text, 1.0 for Bebas at 26px and up, 1.35 for wrapped text. Godot sets a line as tall as the tallest of the font and its symbol fallbacks (about twice the size), so `RoundStyle.TightLines(root)` gives each label, button and field a font variation that cuts the line to the mockup's height. It splits the cut so the baseline lands where a web page puts it: the font's own ascent and descent, with the rest of the line shared equally above and below. Text then sits centered in buttons, rows and fields as it does in the mockups. Call `TightLines` on every new screen root.
- **Every other label** gets the same 1.35 between lines from `TextLines` (added by the app at start, again whenever a label's font or size changes), so wrapped text never shows Godot's loose line. Never set a loose `line_spacing` by hand; a screen's own value is kept only where it is tighter on purpose (stacked titles). Rich text is left as it is: it already spaces lines by the font's own height.
- Buttons are all 16px Alegreya, 41px tall (×1.2 on PC), plain or primary. Header link buttons are 17px. Joining a game is not a header link: it is the "Join a game" row of the Online section of the Play nav.

### Sizes: PC and handheld

- PC mockups are 1440×900. The game runs them at 1920×1080 and multiplies every mockup px by 1.2 (`PlayFrame.S`, `Px()`). Header 76px, footer 64px, nav 250px, aside 290px (all ×1.2).
- Handheld mockups are 1280×720 and map 1:1 (the compact layout, used below 1700px wide, `ARCANUM_SMALL_SCREEN=1` to force it). Header 60px, footer 44px with the controller hint bar, nav 200px, no aside (its content folds into one-line rules under the title).
- Handheld screens show controller hints along the bottom (`HintBar`): A, X, Y, + on the left, B on the right; L / R and ZL / ZR beside the switches they move.

## Iconography

There is no icon set. Shapes carry the meaning: the corner diamond, the fade divider, the gold arrow "→" and "←", "▸" for a closed section, "✓" in pills. Controller buttons are drawn as light discs with their letter (`.k`), shoulder buttons as rounded tabs (`.kr`). Deck and booster art is the real art of the deck's card or the pack. There are no original mana symbol images: every mana symbol is a pip from `components/ManaPip` (`.pip`), and new screens use it.

## Career mode

The career has its own look, apart from the menus above: one pixel font everywhere, Career Pixel (`fonts/career-pixel/CareerPixel.ttf`: Pixelify Sans with the figures 0–9 and "$" of Tiny5, because Pixelify's 5 reads as an S or an 8; rebuilt by `tools/make_career_font.py`, file `fonts/CareerPixel.ttf` here), full-window pixel art (the room, the store, the table) with HUD tags over it, an old computer whose browser shows the mailbox, the store's website and CardMart, and paper notes over the store's picture. All of it is built from `scripts/UI/Career/CareerStyle.cs`; the colors are the `career-*`, `mart-*`, `forum-*` and `monitor-*` tokens, the type is the "Career" group (22px default), and `components/bundle.css` has the `.cr-*` and `.mart-*` classes for mockups.

- **Art first.** Career screens are the art (`ui-art/kit/career/*.jpg`) with clickable hotspots that glow gold; never the menu panels, never zoomed pixel art (redraw it crisp instead).
- **Websites** are an old browser: chrome-grey window, a navy title bar, tabs with drawn icons, light pages. Links are blue (`career-link`); the current one is ink with a 3px underline. Each site has its own banner: the store's name in `career-titlebar`, CardMart's navy banner with its logo.
- **Paper notes** (`career-paper`, 4px `career-paper-edge`, radius 6, 24px padding) hold what is bought in the store; a note's title is 34px in the edge color.
- **Buttons** are flat bevels with a 2px light edge (CareerButton): grey on the websites, wood on notes, green for the action to take. Buttons in one column share a width.
- **Padding:** every framed box (note, notice, tag, bubble, forum post) keeps its padding on all four sides; no text or button sits against a border.
- **HUD tags** (CareerTag): dark with a gold edge, 20px from the corners: the way back at the top left, date · cash · dailies at the top right.
- Text is English, sentence case, short; prices as "$4.50"; facts after a middle dot ("ABC #12 · Foil").

### Career mockups

Career screens are 1920×1080 game captures (`ARCANUM_SHOT` in a headless compositor); a mockup is drawn over a capture of the screen it changes, with the same font, colors and sizes as the code, then compared with the game. The booster market: the store keeps Standard boosters plus the week's set behind a notice; older boosters turn up on CardMart with their pack images, trimmed of white margins. Captures and career mockups show the module's real products, so they are not kept in this repository; take fresh captures from the game instead. Equal-width buttons in a list: Buy 170px, Open 80px.

The forum's circuit spotlight is an approved mockup: `mockups/career/forum-spotlight.html` (the spotlight row under the pinned post with its countdown badge, the pinned post's callout and the star bullet in the week's list). It uses invented names, so it is kept here; the game follows it (see `components/CareerBrowser/README.md`).

## Board readability

Any new action visible to players gets an announcement and a pause (`PresentationGate` / `Announcer`), checked with screenshots.

### The action panel (the board's modal)

- **Size:** on the full board it sits at the right, centred at three quarters of the height, and moves up as far as it must to stay on screen. On handheld it stands on the bottom edge, left of the step column, at most half the screen wide (wider only when its text needs it), with the top of the stack's card big at its left, at most 256 of the 720 screen height tall (as the approved mockup draws it). It is never taller than the screen.
- **Fixed and scrolling parts:** the step title stays at the top and the answer buttons at the bottom; the prompt and texts between them scroll when they don't fit (a scroll bar shows only then; the right stick scrolls them while an answer has the focus). Each new question starts scrolled to the top.
- **Answers** are one row while it fits. On handheld the text gets smaller first (down to 0.7), then the answers go on two lines.
- **Answering a spell or ability on the stack:** no step title and no prompt. A dim line says whose it is and what it is: "{controller} · {name} · {trigger condition}", the condition with a lowercase first letter, or "· ability" for an activated one. Then the effect in big text (an ability's effect alone; a spell's rules text a size smaller), and on the same line a small dim "— Target: …" (or "— Targets: …") when it has targets, otherwise "— Affects: …" (the players it does something to, when the engine can tell them for sure). Only the names are in colour: players in their seat colour, the local player as "You". For someone else's object: "You can answer with N cards." (gold, counting the cards and permanents with a cast or ability action), or "Nothing you have can answer it." (dim). Then "Below it on the stack: …" with repeated names grouped ("Name ×13"). The answers are "Let it resolve", "Pass this turn" and, on handheld, "See table". The announcer says the same effect.

## Working with mockups

1. Draw the screen as an HTML board (1440×900 for PC, 1280×720 for handheld) with `components/bundle.css` and these tokens. Keep PC and handheld boards side by side on a canvas.
2. Once approved, build it in the game with RoundStyle / PlayFrame.
3. Compare side by side before calling it done: render the board in a headless browser at device scale 1.2 (1728×1080) next to a 1920×1080 game capture for PC, and 1280×720 against `ARCANUM_SMALL_SCREEN=1` for handheld. Do not compare a 1728×1080 game window: it stretches to a 1920×1200 viewport.
4. Fix every difference in the game. Save the boards here (`mockups/`) and their renders in the mockup asset groups.

### The boards

- Play, online rooms, draft and sealed (10 boards): `mockups/play/`
- Deck picker and deck builder (10 boards, with the frame study "Marco" and deck art "Arte"): `mockups/deck/`

Board sources are in `mockups/play/` and `mockups/deck/` (`*.dc.html`, `canvas.json`, frame SVGs); renders are in `assets/Play mockups/` and `assets/Deck builder mockups/` (the deck builder's "Main" and the handheld deck list are kept as sources only: their renders showed real products). Board data uses invented names.

| Board | Screen |
| --- | --- |
| play Main | Play against the computer: kinds of game, seats, rules |
| play Sala | Online room: seats with state and deck, invite code, addresses |
| play Mazo | Deck picker opened from a seat |
| play Limitado | Draft / sealed: booster tiles with pack art |
| play Unirse | Join a game: by code, by address, open rooms |
| play Consola* | The same five on handheld |
| deck Main / Mazo / Stats | Deck builder: search cards, the deck in stacks, statistics |
| deck Marco | The frame study: panel, well, buttons, switch |
| deck Arte | Deck art inside the color border, one to five colors, two commanders |
| deck Consola* | Deck builder and deck picker on handheld |
