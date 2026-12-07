# Decks

The deck builder is in the main menu under **Decks**. It works with every card the content module has. Your career
has its own deck desk, which uses only the cards you own (see [Career](career.md)).

## Choosing a deck

The **Decks ▾** button in the top bar opens the deck picker. It works from any screen that asks for a deck, and the deck
builder uses it too.

The picker has two tabs:

- **My decks**: the decks you saved on this computer.
- **Premade**: the decks the content module ships with.

The groups are down the left side. Click a group's name to open or close it.

- **My decks**: **All my decks**, then **By format** (each deck under the format it is built for).
- **Premade**: **All premade decks**, then **By format** (a deck shows under every format it is legal in), **By set**,
  and **Custom** (decks whose cards come from more than one set, by kind).

Each deck is a tile: its picture, a border in its colors, its set code at the top left and its kind at the top right
(a format's name for your decks). Type in the **Search decks** box to find a deck by name.

Click a tile to show its details beside the tiles: the formats it is legal in, its card types, a small mana curve and the
average mana value. Then choose an action:

| Button | What it does |
|--------|--------------|
| **Open** | Opens the deck in the deck builder to edit it. |
| **View** | Opens the deck to look at, without changing it (see [Read-only view](#read-only-view)). |
| **Play** | Opens game setup with the deck in the first seat (see [Playing](playing.md)). |
| **Copy to my decks** | Premade decks only: makes an editable copy among your decks. |
| **Duplicate** | Your decks: makes a copy of the deck. |
| **Delete** | Your decks: deletes the deck after a confirmation. This can't be undone. |

The picker's header has **+ New deck** to start an empty deck, and **Import list** to paste a deck list (on a
handheld screen, import is in the deck builder's **⋯** menu instead). The **✕** button closes the picker (on a handheld screen there is no **✕**: **B** goes back).

A premade deck isn't changed. Saving it in the deck builder saves a copy among your decks.

## The deck builder

The top bar has these parts:

| Part | What it does |
|------|--------------|
| **←** | Goes back to the menu. Asks first if the deck has unsaved changes. |
| **Decks ▾** | Opens the deck picker. |
| Name box | The deck's name, in gold. A **\*** after it shows the deck has unsaved changes. |
| View tabs | **Search cards**, **My deck** and **Stats** (see below). |
| Format box | The format the deck is built for. Its rules check the deck, and the search shows the cards legal in it. |
| Chips | **Cards**: the count in the deck (commander and main deck), against the least the format asks for. **Price**: the Cardmarket total. **✓ Legal** or **✗ n problems**: click it to open the Stats view. |
| **Import** and **Export** | Paste a deck list, or copy the deck list to the clipboard. |
| **Save** | Saves the deck. |

Import reads a text list of the deck. A card the content doesn't know is shown in red, and the message says how many
unknown cards there are.

To start an empty deck, use **New** in the picker's header or **Decks ▾**. Give the deck a name in the name box.

## Formats

The format box lists the formats of the content module. The deck's problems are checked against its format as you
build. The **✓ Legal** chip shows when the deck is legal. Otherwise the chip counts the problems, and the Stats view lists
them.

For Commander formats, put your commander in the **Commander** section (see [My deck](#my-deck)).

## Search cards

The left side holds the filters, the results are in the middle, and the deck is on the right. On a handheld screen the
filters are behind a **Filters** button, and a search well and chips above the results show what is set.

- Type a name, or use the filters, to find cards. **Playable only** hides cards the engine can't run yet. **Legal in the
  format** hides cards that aren't legal in the deck's format.
- The filters are colors, mana value, type, set and rarity. A set's filter shows that set's printings and their art. When you pick several colors, a card must have all of them.
- Sort by **Name**, **Mana value**, **Color**, **Rarity**, **Price: lowest** or **Price: highest**.
- Switch the results between **Images** and **List**. **‹** and **›** turn the pages.
- Click a card to add a copy to the deck. Right-click a card to take a copy out.
- Hover a card for a large preview. A double-faced card's other face is shown beside it, on the side away from the pointer.
- A result shows its price on a tag, and a **×** badge with the number of copies when the deck has some.
- The focused card's panel shows how many copies the deck has, and its price. On a handheld screen the panel also
  shows the deck's curve.
- On the right, the deck's sections (**Commander**, **Main**, **Side** and **Tokens**, when the deck's cards make tokens)
  show their cards and a small curve.

The search takes the terms of the search box's help line. Some of them are about prices and printings:

- `eur<1` and `usd>=5` find the cards with a printing at that price (Cardmarket euros, TCGplayer dollars). The price is the
  cheaper of the printing's foil and nonfoil prices.
- `order:eur` and `order:usd` sort by the cheapest printing. Cards with no price come last.
- `is:fullart`, `is:showcase`, `is:etched`, `is:firstprint` and the other `is:` printing kinds, `border:borderless` and
  `frame:2015` (or a frame effect such as `frame:showcase`).
- Curated nicknames such as `is:shockland`, `is:fetchland`, `is:triome`, `is:bounceland` and `is:bear` find exactly the cards
  (or printings) the card data's source tags with them, so the aliases (`is:karoo`, `is:battleland`...) match the same lists.
  `is:alchemy`, `is:rebalanced` and `is:oversized` match no card.
- Promo kinds the printings have, by their own names: `is:prerelease`, `is:serialized`, `is:universesbeyond` (or `is:ub`) and
  the promo kind that names the game or story a crossover card comes from. Underscores are ignored, so `is:promo_pack` works as `is:promopack`.

## My deck

The **My deck** view shows the deck itself, in one of three modes:

- **Stacks**: the cards in stacks. Choose the grouping (**Type**, **Mana value** or **Color**) and the sort (**Mana value**,
  **Name** or **Price**). Lands form their own stack when grouped by type.
- **List**: one line per card, with its count, price and printing.
- **Text**: the deck list as text, with **Copy to the clipboard**.

The sections are tabs above the view: **Commander**, **Main**, **Side** and **Tokens**. The Cardmarket total of the
section is shown under the list. On PC, the **Add a card by name** box adds a copy of a card you type, when you press
Enter, to the section shown.

The **Commander** section holds the commander in Commander formats. The **Tokens** tab appears only when the deck's cards
make tokens. Choose the pictures the tokens are shown with there.

Click a card to add a copy, and right-click it to take one out. Hover a card to see it large beside the view, with a side
panel:

- **Copies**: **−** and **+** change how many copies the deck has.
- **Printing**: the set and collector number the copy uses, or **Default art**. Choose another printing from the menu.
- **Foil**: makes the copy a foil, where the printing has a foil version.
- **One to the side** (or **One to the main**): moves one copy to the other section.
- **Use as the deck's cover**: makes this card the picture the deck shows with in the picker. The deck saves it as its
  cover line (see [Where decks are saved](#where-decks-are-saved)).

## Stats

The **Stats** view shows how the deck plays, in panels:

- **Mana curve**: the spells by mana value, split by color, with the average mana value (without lands).
- **Colors**: the colored symbols the spells' costs ask for, against the lands that make each color.
- **Types**: the number of cards of each type. The community's average deck is beside it, when the module has one.
- **Lands in the opening hand**: the chance of each number of lands in the opening seven cards, and the chance of a hand
  with 2 to 5 lands.
- **Land chances by turn**: the chance of having played a land every turn up to a turn, when playing first or second.
- **Price**: the Cardmarket total, by section.
- **Sample hand** (PC only): seven cards drawn from the shuffled main deck, with **Draw one**, **Mulligan** (the London
  mulligan: you choose the cards to put on the bottom) and **New hand**. On a handheld screen, **X** opens a sample hand
  in its own panel.
- **Validation** (PC only): the number of commanders and cards, whether every card is playable, and the first problems
  the deck has against its format's rules.

Click the **Stats** tab, or the legal chip, to open it.

## Read-only view

A deck opened with **View** in the picker, or a premade deck, is shown read-only. Its name and format can't be changed, and
its cards can't be edited. **Edit** in the top bar turns editing on.

## Prices

Prices are Cardmarket prices in euros, from when the module's card data was downloaded. They are not live.

- Each result tile shows its price. A tile for a printing shows that printing's nonfoil price. Without a chosen set, a tile
  shows the price of the cheapest printing.
- The deck list ends with the Cardmarket total of the section. Each copy counts at its chosen printing's price (the foil
  price for a foil copy), or at the cheapest printing's when none is chosen. Copies with no price are counted apart.
- The career deck desk keeps its own prices (see [Career](career.md)).

## Suggestions

When the content module has community deck statistics, a **Suggestions** switch appears above the search.

- **In a Commander deck** with a commander chosen, the suggestions are the cards most played with that commander by
  community decks. Sort them by **Most played** or **Highest synergy**. Filter them to all decks, budget decks,
  expensive decks or one theme.
- **In another format**, the suggestions come from community decks like yours. They are the cards those decks play,
  and each card shows how many of those decks play it.

The sort box has **Most played**, **Highest synergy**, **Lowest price** and **Highest price**, in both kinds. The price
sorts use the Cardmarket price of the cheapest printing, and cards with no price come last.

Click a suggested card to add it to your deck. **Use the average deck** replaces the main deck with the average of the
suggested decks (or with the deck chosen above it). A note on the screen gives the decks the numbers come from.

If the module has no statistics for the format, the switch does not appear. If none can be downloaded, the screen says
so.

## Controller

On a handheld screen the screens take the whole width, and the controller's buttons are listed along the bottom.

In the deck builder:

| Button | What it does |
|--------|--------------|
| **ZL** / **ZR** | Switch between the views (Search cards, My deck, Stats). |
| **L** / **R** | Turn the results' pages (Search cards), or switch the deck's sections (My deck). |
| **A** | Adds the focused card (Search cards and My deck). |
| **Y** | Takes one copy out of the deck. In Stats, switches between playing first and second. |
| **X** | In My deck and Search cards: the printing and foil. In Stats: opens a sample hand. |
| **−** | Opens the filters (Search cards, small screens), or moves a card to the other section (My deck). |
| **B** | Goes back. |
| **+** | Saves the deck. |

In the deck picker, **ZL** and **ZR** switch between My decks and Premade, **L** and **R** go through the groups, **−**
searches, **A** opens the deck, **X** views it, **Y** plays it, **+** copies it to your decks, and **B** closes the picker.
When a game asks for a deck, the picker shows **A** to use the deck, **X** to view its list and **Y** to pick one at
random.

## Where decks are saved

Saved decks are plain-text lists on this computer. You can share a deck by exporting it and sending the text.

A list can start with a `# cover: <card name>` line. The named card's picture stands for the deck in the picker. Other
programs read the line as a comment. The deck builder writes it when a card is chosen with **Use as the deck's cover**.

## Related

- [Playing](playing.md) explains how to start a game with a deck.
- [Limited](limited.md) explains the decks you build in draft and sealed events.
- [Career](career.md) explains the career deck desk.
