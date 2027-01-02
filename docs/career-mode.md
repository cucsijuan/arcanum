# Career mode — plan

A menu-driven "life of a card player" mode: the player starts with a starter deck and a little cash, plays free daily
matches to earn money, buys boosters and preconstructed decks, builds decks **only from the cards they own**, and climbs
from casual store nights to the big tournaments. Offline it is a single-player loop against computer opponents; online,
scheduled weekly/monthly events are configured remotely and played against other players (or against bots for smaller
rewards, when the event allows it).

This plan takes the original design notes as direction, not as a spec.

## Pillars

1. **Only the card game.** Progress comes from playing, opening, trading and competing. No jobs, no map, no survival.
2. **No dead ends.** Two free daily matches every day; a player with nothing can always rebuild.
3. **A collection that matters.** Decks are built from owned cards; every booster opened is a decision (keep, sell, trade).
4. **A calendar with appointments.** Fixed events during the week give each day a reason to come back.
5. **Remote control of the season.** Events, prizes, featured sets and PvP/PvE rules come from a config file the
   developer publishes, without a new release.

## The loop

```
day starts (real day, UTC reset)
  ├─ 2 daily matches (free)        → cash or a booster each (win pays more than loss, but a loss still pays something)
  ├─ practice matches (unlimited)  → no cash; small reputation, deck testing; first few per day give a little cash
  ├─ ante matches                  → each player puts a card in the pot, winner takes both
  ├─ store                         → boosters, preconstructed decks, singles; sell cards
  ├─ CardMart (online singles)     → buy singles of every set, from other sellers (once open)
  ├─ today's event (if any)        → entry fee → prizes, reputation, rank points
  └─ collection / decks            → deck builder limited to owned cards
```

### Daily matches

- 2 per real day, reset at 00:00 UTC (one reset time for everyone, so online events and dailies line up).
- Opponent from the store's roster (see *Opponents*), deck strength scaled to the player's reputation tier. With
  matchmaking (see *Matchmaking*), the opponent is picked by level and the player's rating.
- Each daily match is a challenge in the mailbox (see *Mailbox*). The reward is chosen there before the match ("cash" or
  "booster of the featured set"), so the choice is visible.
- Missed days are not banked (keeps it a daily habit, not a backlog).

### Unfinished matches

- A career match (daily, practice or ante) is kept on this device while it is played. If the game closes, or the player
  leaves the board before the match ends, the match goes on from where it was left when the career opens again. The
  player chooses **Go on** or **Concede**; a conceded match counts as a loss.
- A match this device didn't keep (for example one played on another device) counts as a loss when the career opens.
- A commander pod's game and a limited event's game are kept the same way. The kept file goes when the game is over.

### Grinding (the "a little" part)

- **Practice:** unlimited, rewards decay: first 3 per day pay a small amount, then only reputation/experience. Useful
  to test decks without risk.
- **Ante:** the old ante rule, done properly: before the game each player reveals a random card from their deck (or the
  player picks one from a short offer when the opponent proposes a "stake"); winner keeps both. The opponent's stake is
  shown before accepting. Valuable stakes only from opponents of the same tier, so it can't be farmed against weak bots.
- **Challenges** (instead of more currencies): rotating small goals ("win a daily with a deck worth less than $20",
  "win with a mono-colored deck", "draft a 3-0"), each paying a booster. Gives the grind a direction.

### Store and economy

- **Cash ($)** is the only currency. No real money anywhere, nothing purchasable outside the game.
- **Boosters** from the content module's sets that have a booster definition; sets without one (companion/commander sets)
  are sold as their preconstructed decks. The store has a *featured set* each week (from the config).
  From the content's `standardBoostersSince` day the rack sells only the boosters of sets in the rotating format that day
  (the market catalog's `standard` history) plus the week's featured set. When the featured set is out of the format it is
  a *shipment*: the boosters note shows the owner's story (one of the content's `shipments`, picked each week, with the set's
  name) and those boosters cost their market base price (below). Before that day, or without the key or the format history,
  the store sells every set's boosters. Owned boosters of sets off the rack are opened from *Your other boosters*.
  - **Market base price:** the set's real-world price of that kind, scaled by the store's price of the kind against the
    median real-world price of that kind among the rack's sets that day (the play booster's scale when fewer than three
    of them have that kind). Never below the store's price; the store's price when no real-world price is known.
- **Intro packs:** a store precon entry may give `"boosters": N` and `"boosterSet": "<code>"`. Such a deck is an intro pack: the deck
  plus N sealed boosters of that set. On purchase the boosters join the player's sealed products, and the store's tooltip for the
  deck names them.
- **Packs with random decks:** a store precon entry with `"pick": N` holds N different decks of its `deck` and `with` list,
  picked at random at each purchase. It needs a `name`, and it can carry `boosters` too. The pick comes from the career seed,
  the product and the count of such products bought (`CareerState.RandomPreconsBought`), so a replayed journal gives the same
  decks. The career log names the decks, and `CareerResult.Decks` lists them; only those join the player's decks. The store's
  tooltip lists every possible deck. Code: `PreconSpec.Pick`, `CareerRules.Buy`; test `CareerTests.RandomPrecon.cs`.
  Instead of `pick`, an entry may give `"contents"`: a list of the combinations the product comes in, one of which each copy
  holds. An entry of a combination is a deck, or several with `|` between them, one picked at random. Parts that aren't decks
  to play by themselves live in a folder of the module's decks (`decks/packs/<name>.txt`, named `packs/<name>`). They can be
  sold and read (`ContentModule.HasDeck`, `ReadDeck`) but aren't listed (`DeckNames`). Code: `PreconSpec.Contents`, `PreconSpec.Draw`.
- **Gift decks:** the module's `giftDecks` are the stores' free decks (welcome decks). The store does not sell them. A
  prize with `giftDeck` gives one at random: one of the prize's set (the featured set; a draft's set) when that set has
  any, otherwise one of all of them. The pick comes from the career seed, the event and its start day, so a replayed
  journal gives the same deck. Its cards join the collection, and the deck joins the player's decks under its set's name
  and product title (e.g. "Some Set White Deck (Welcome Deck)"). The career log names it, and the forum's event
  details list it. The season editor's prize table has a *Gift deck* column, so a season can give one at other events.
- **Playmats:** the store sells the game's built-in playmats, the picture playmats among them (prices in the module's `career/career.json`, `playmats`).
  A career starts without one. Buying a playmat puts it on the table at the player's matches and events; an owned one
  can be swapped in or taken off. Each regular and visitor keeps the same choice every time, from their name, but it depends on how good they are.
  Level: visitors and lowest-tier regulars 0, the top tier 1, rivals one tier higher. They play without a playmat with
  chance 60% × (1 − level) (`NoPlaymatChance`). Otherwise they get one of a window of half the store's playmats, sorted
  by price, sliding from the cheaper half (level 0) to the dearer half (level 1).
- **Singles:** buy specific cards at their price (with a markup), sell at a lower price (buy/sell spread so flipping
  doesn't print money).
- **CardMart (online singles market):** a second website in the computer's browser, as a tab beside the store's
  website (the tab shows once the market is open). Other players sell single cards there, of every set, at prices
  from the real-world prices of the cards. It opens on the content's `mart.since` day and only when the module has
  its printings (`career/mart.json.gz`, see *Content keys*). Nothing is listed before that day, so older careers replay as they were.
  - **Listings:** each day each printing is listed by chance. A foil copy is counted apart from the non-foil one. The chance
    is `listed` by rarity, times `eras` by the age of its set (new, mid, old), times `specialFactor` for a special
    art, times `foilFactor` for the foil copy of a card that also comes non-foil. Basic lands and cards the game
    doesn't fully support are never listed.
  - **Price:** a copy's base price is `base` cents plus `perEuro` cents for each euro cent of its real-world price. A
    foil uses its foil price only for rares, mythics, special and bonus rarities and special arts; otherwise a foil
    costs the same as the non-foil. The base price is never below `floor` times the most the store's case or a forum
    listing asks for the card that day.
  - **Sellers:** 1 to 4 sellers list a printing (weights `sellers`, by era). The cheapest asks the base price plus up to
    `noise`; the others ask between that and `most` times the base, with the same noise. Each seller has 1 to 4 copies
    (weights `copies`). Sellers are named from `nicknames`, the store's regulars and its visitors.
  - **Buying:** a purchase takes one copy from a seller at their price, and the card goes to the collection. A
    seller's copies are sold out for that day only. Everything is worked out from the career's seed, the day and the
    printing, so the career service checks a purchase by replaying it, like the rest of the journal.
  - **Sealed boosters:** from `standardBoostersSince`, the boosters of the store's sets out of the rotating format are
    listed too (of every kind the store sells, the play or draft booster included). Each day each kind is listed by
    chance (`mart.boosterListed`, times the set's era), with its own seed. Sellers, copies and noise work as for cards, and
    each seller says where the boosters came from (`mart.boosterStories`). The base price is the booster's market base
    price. Buying one adds a sealed booster to the player's sealed products (journal action `BuyMartBooster`). The
    browser's *Boosters* link lists them with their pack pictures.
- **Card prices:** derived in-game from rarity, set and in-game demand (how often the card shows up in winning decks of
  computer opponents and events), with slow drift. Not real-world prices.
- **Trades with opponents:** an opponent offers specific cards for specific cards (they want what fits their deck),
  priced so the trade is fair ±10%.
- **Opportunity offers** (the "random dilemmas"): rare one-off offers when entering the store (a card below price, a
  stake match, a sealed booster box at a discount). One choice, then gone.

### Drop shop

The drop shop is the computer's third website, a browser tab beside the mail, the store and the market (the tab shows once the
shop is open). It sells *drops*: groups of limited
products (a few special printings in a box, sometimes with a bonus card) at their original prices. Its name, text, pictures and
timings are the module's `drops` section (`career/career.json`); the drops and their days are the module's `career/drops.json.gz`.
The shop opens on the module's `since` day. Earlier careers see none of it.

- **Drop days:** the schedule's days (the module's catalog plans them as the 1st and 16th of each month). A season change's
  *Drop* field puts another drop on its first day; an empty value means no drop that day. A drop that is not in the module is a
  problem in the season editor.
- **Openings:** a drop day opens at each of the module's `openings` (UTC times, earliest first). The sale of a drop runs from its
  first opening.
- **Most wanted products** (*hot*): sold only in the first `hotMinutes` after each opening. Between openings they are restocking
  and come back at the next opening. After the last opening they are sold out.
- **Other products:** on sale from the first opening for `regularHours`, then sold out.
- **Drop special:** each drop day sells one more product, the *drop special*, taken from the products of another drop (a
  different one each day; the module's catalog draws it). It is never a most wanted product: it is on sale for the whole
  day, and the page shows it last, tagged *DROP SPECIAL*. It opens with its own cards and bonus card. A day's special is
  not one of its own drop's products, and a day already played keeps its special. The page centers the product grid and a
  product's cards.
- **Stock:** the page shows how much of a product is left. A hot product runs down over its window, the others over their hours.
- **Limit:** a player can order `limit` copies of a product in each drop.
- **Queue:** the page holds the player for `queueSeconds` (5 in the module) before the products show. Nothing in the rules checks it.
- **Orders:** buying takes the price from cash. The order arrives in the mailbox the next UTC day, as a mail with *Open your pack*.
  Opening it works like a booster: the product's fixed cards, then one bonus card drawn by weight. The bonus card comes from the
  career seed, the stream `drop` and the order's id, so a replayed journal gives the same card. The page lists the orders on
  their way and the arrived ones not yet opened. An order for the drop special keeps its id, `special:<drop>/<product>`.
- **Products:** a product is sold only when every card it holds (its bonus cards too) is fully supported and printed in the card
  data. The module's catalog builds the list; see the module's `docs/set-workflow.md`, *Drop shop catalog*.
- **Names:** a product's name drops the series' own name in front, repeatedly, so the shop shows its title. A collaboration
  name loses its brand in front and reads "<shop name>: <title>"; a collaboration with no title of its own keeps the brand.
  Other names keep any brand they contain. The finish suffix (*Foil*, *Rainbow Foil*, *Etched* and the like) stays on the name.
- **Journal:** `buyDrop` (the drop's day and the product) and `openDrop` (the order's id).
- **Testing:** `ARCANUM_CAREER_PAGE=drops` opens the shop's page; `drops:queue` shows the queue, `drops:in` lets the player in,
  `drops:product` opens the first product's page, and `drops:open` orders the first product it can and opens an arrived order.
  `ARCANUM_CLOCK=<UTC time>` runs an offline career's clock from that time (with `ARCANUM_CAREER_OFFLINE=1`), for the openings.

### Reputation and tiers

Reputation from playing (dailies, events, challenges) unlocks tiers; tiers unlock events and stronger opponents.
Example: *Newcomer → Regular → Local champion → Circuit player → Pro*. Tiers never go down (reputation is cumulative);
**rank** (Elo-like, per format) is the competitive number that goes up and down.

## Calendar and events

Every event is defined by data (built-in default schedule in the content module, overridden by the remote config):

| Field | Example |
|---|---|
| `id`, `name` | `draft-night`, "Draft night" |
| `when` | weekly on Wednesday 18:00–24:00 UTC; a weekday of the month (`firstFriday`, `secondX`, `thirdSaturday`, `fourthX`, `lastSunday`); or a date. Several of them, separated by commas (`firstFriday,thirdFriday`), are all days the event starts |
| `months` | limits the event to those months (numbers) |
| `days` | the run's length in days from its `when` day (default 1) |
| `kind` | constructed (format id), commander pod, draft, sealed, prerelease |
| `format` | constructed events: a module format id (`standard`, `modern`…); empty: any cards (casual). Commander events use the Commander format |
| `decks` | module decks the computer players bring: the visitors' decks in a constructed event (empty: the store's preconstructed decks), the commander decks in a Commander event |
| `field` | the computer players of the player's own run: weights of their levels and deck powers, the share of seats the regulars take (see *Matchmaking*); absent: the middle level with the set decks |
| `set` | set code for limited events / featured set |
| `entry` | cash, boosters, or a qualification token |
| `prizes` | by place or by record (3-0, 2-1…): cash, boosters, promo, qualification token, rank points, reputation; `sealed` (boosters of another set or kind: `set` a code, `featured` or `event`; `kind`; `count`); `giftDeck` (also one of the module's `giftDecks`, see *Store and economy*); `minPlayers` (only with that attendance); `qualifies` (an event id: invites the player to that event's next run) |
| `minTier` | reputation tier required |
| `modes` | `pve`, `pvp`, or both; `pveRewardScale` (e.g. 0.5) |
| `rounds`, `bestOf`, `podSize` | Swiss rounds, Bo1/Bo3, Commander pod of 4. `rounds: 0`: rounds by attendance (2 for up to 4 players, 3 up to 8, 4 up to 16, 5 up to 32, 6 up to 64, 7 up to 128, 8 up to 226, 9 up to 409, 10 beyond) |
| `players`, `playersMax` | attendance: a number drawn from the run's seed between `players` and `playersMax` |
| `topCut` | a single-elimination playoff of the top N of the Swiss standings (seeded 1v8, 4v5, 2v7, 3v6) |
| `roundMinutes` | the Swiss rounds' time limit in minutes (0 or absent: untimed); the playoff is always untimed (see *Round time* in *Circuit*) |
| `cutAfter`, `cutPoints` | a cut by record after that many rounds (day 1): only players with `cutPoints` or more play on |
| `invitational` | only players invited by a prize's `qualifies` enter; entering uses up the invitation |
| `tournamentMat` | the games are played at the big tournaments' table, on one mat for both players with the event's name on its crest (see *Look*) |
| `circuit` | a step of the circuit (see *Circuit*): the forum's spotlight shows it from 7 days before its first day to its last day |

An event's format decides which decks it takes. Entering checks the player's deck against it (`CareerRules.Enter`, and
the same check when a journal is replayed). In a constructed event the visitors bring a deck from the event's `decks`
that is legal in the format (the store's preconstructed decks when the event lists none). The regulars bring their own
decks, legal in the format when one is. When no listed deck is legal, the whole list is used.

Between the games of a match in a constructed event, the deck may change only with the cards it was registered with
(rule 100.4a). The registered deck is the main deck and sideboard as entered; basic lands are free. The main deck keeps
the format's minimum size, and the sideboard holds at most the format's sideboard maximum. The games use the deck's
sideboard section. The event screen's *Sideboard* button opens the deck desk for this (offline and online). Leaving the
desk with a deck that doesn't fit keeps the previous one.

Default week (illustrative):

| Day | Event | Entry | Notes |
|---|---|---|---|
| Every day | 2 daily matches | free | |
| Monday | Commander Monday | $5 | from 2027-01-01 (season): 4-player pods, 2 rounds, Commander decks |
| Wednesday | Draft night | $15 or 3 boosters | featured set |
| Thursday | Standard night | $10 | from 2027-01-01 (season): constructed, Standard, 8 players, 3 rounds; the competitive Standard decks as visitors |
| Friday | Commander night | $5 | 4-player pods, social reputation |
| Saturday | Weekly tournament | $20 | constructed, Swiss, rank points |
| Sunday | Sunday Modern | $15 | from 2027-01-01 (season): constructed, Modern, 8 players, 3 rounds best of three; the competitive Modern decks as visitors |
| Last Sunday | Monthly championship | $25 | local, any cards, open to any reputation, no qualification; first place $150 and 5 boosters; earns the money for the regional qualifier |
| First and third weekends, every month (Friday to Sunday); before 2027, the first weekend of every month | Regional qualifier | entry fee (`career/career.json`) | offline, three days; the winner (and the finalist with 33 or more players) is invited to the regional championship; see *Circuit* |
| Last weekend of January, March, May, July, September, November (Saturday and Sunday); before 2027, the third weekend of March, June, September and December | Regional championship | entry fee (`career/career.json`) | by invitation; offline, two days; 14 Swiss rounds with a cut after round 8; the online version is built (C6, see *Circuit*) |
| Seasonal | International tournament | qualification token | PvP only (config); not built yet (C6) |

The rows marked "from 2027-01-01" and the regional dates after it come from the season change in the module's
`career/season.json`, which is published only after a game and module release that carry these changes.

Offline, events are always PvE. An event with `online` (start times UTC, check-in minutes, `pvpOnly`, `offlineScale`)
is also played online at those times (empty seats get computer players); unless it's PvP only, it can be played
against the computer any time of its day for `offlineScale` of the prizes. Draft and constructed events can be entered
online (Commander events can't yet). A player who entered online can also play it against the computer at once, for
that share (not for PvP-only events, which show as online only).

**Prerelease:** when the content module gains a new set, a sealed prerelease event for it runs for a week. A natural
hook: new content → new event.

## Opponents

- A roster of named store regulars (invented names and portraits), each with a style (aggro, control, commander
  enthusiast, collector) and a deck per tier, built from the same card pool.
- **Rivals:** a few regulars keep their own small collection and improve their decks over the season (they "buy" cards
  too), so the local meta changes and beating a rival feels earned.

## Matchmaking

Matchmaking applies from the content's `matchmaking.since` day on (see *Content keys*). Before that day every regular is
at the store, and daily opponents are picked at random, so careers that started earlier replay as they were.

- **Levels:** each computer player plays at a level from 1 (newcomer) to 5 (top player). The bot plays a level 1 to 3
  with slips (see `BotLevel` in `engine-map.md`, *Computer players*); levels 4 and 5 think ahead when *Computer thinks
  ahead* is on. The level shows as stars on the daily challenge in the mailbox, on the event's match and commander table,
  and on the regulars page.
- **Rating:** each career has a hidden rating, from 1000, that moves with every match and event result (Elo, K 32).
  A regular's strength is their level's rating plus their deck's power: a starter deck is power 1, a set's deck 2, a
  tournament deck 3. Event results are measured against the average strength of the event's field.
- **Daily matches:** 9 in 10 are against a regular of level 3, with a deck of power 1 or 2. For a player rated 1300 or
  more, these are against a level 4 regular, with any of their decks. The rest are against a random level (the nearest
  regular at the store). On a second daily of a day, the opponent is not the first one's regular when there is a choice.
- **Lineup:** `lineup` is how many regulars are at the store at once (0: all of them). The core regulars and the rivals
  are always among them; the others rotate, and the set changes every `lineupWeeks` weeks. The draw comes from the
  career's seed. The regulars page shows the next change.
- **Event fields:** an event with a `field` seats its computer players from it. Each seat gets a level (weights of
  `levels`) and a deck power (weights of `powers`). About `regulars` of the seats (default 0.75, only regulars of
  `minRegularLevel` or more) go to store regulars, once each, of about that level; the rest are visitors. A visitor
  of level 1 or 2 in a casual (no format) constructed event brings a homebrew version of its deck: a third of the
  spells are swapped for random cards of the same colors and about the same mana value. Commander pods take their
  levels from the same draw.
- **Where it applies:** the field seats the computer players of the player's own run (offline). Online tables don't use
  the field; their seats are as before.
- **Regulars page:** *The regulars* on the career website lists who is at the store and the next lineup change. For each
  regular the player has met it shows the level, the style, the record, the deck colors seen and the cards they play most
  (hover a card to see it). The record and the decks come from daily, practice and ante matches, and from events (the
  event's result names the regulars the player met and their decks).

### Content keys

The matchmaking keys are in the module's `career/career.json`. Keys are camel case, as the other content keys.

| Key | Where | Meaning |
|---|---|---|
| `matchmaking.since` | block | a date (`YYYY-MM-DD`): matchmaking applies from that day; absent: never |
| `matchmaking.lineup`, `lineupWeeks` | block | regulars at the store at once (0: all); weeks between changes of the others (default 4) |
| `matchmaking.levelRatings` | block | rating of a level 1 to 5 (default 800, 950, 1100, 1250, 1400) |
| `matchmaking.powerRatings` | block | what a deck's power 1 to 3 adds (default −100, 0, 100) |
| `matchmaking.deckPower` | block | deck name prefixes and their power; the longest prefix that fits wins, other decks are power 2 |
| `matchmaking.k`, `dailyMiddle`, `dailyLevel`, `highRating` | block | the Elo K factor (32); the share of middle daily matches (0.9); their level (3); the rating from which the daily level goes up (1300) |
| `opponents[].level` | regular | how well they play, 1 to 5 (default 3) |
| `opponents[].core` | regular | always at the store (rivals always are) |
| `events[].field.levels`, `powers` | event | weights of the computer players' levels (1 to 5) and deck powers (1 to 3) |
| `events[].field.regulars` | event | the share of seats the store's regulars take (default 0.75) |
| `events[].field.minRegularLevel` | event | the lowest level of a regular who comes (default 1) |
| `events[].field.homebrew` | event | whether the two lowest levels' visitors bring a homebrew deck (default true; casual constructed events only) |
- Strength comes from the regular's level (how well the bot plays them, 1 to 5) and the power of their deck. See
  *Matchmaking*.
- **Drafting:** in a career draft the computer seats draft with a skill. With an event field (see *Matchmaking*) it is
  the seat's level: 0.25 at level 1, 0.9 at level 5. Otherwise regulars are 0.4 to 0.9 by the tier it takes to meet
  them (rivals +0.1). Visitors are 0.25. Skill sets how far they follow the module's draft statistics and how often they
  misjudge a pick. Their colours and decks stay playable at any skill.
- **Draft grades:** in career drafts the player sees each card's grade and in-hand win rate from the module's draft
  statistics, with the credit line (`DraftRatingsForPlayers` in `CareerService.cs` switches this off; the computer
  seats always use the statistics). A set without statistics shows no grades.

### Content keys: the market

The market's keys are in the module's `career/career.json`, under `mart` (camel case, as the other content keys). The
printings and their real-world prices are in `career/mart.json.gz`, which the module's `tools/mart_prices.py` writes
(see its `docs/set-workflow.md`, *Release*).

| Key | Meaning |
|---|---|
| `mart.since` | a date (`YYYY-MM-DD`): the market opens that day; absent: never |
| `mart.name` | the site's name, on its logo and in the browser (default `CardMart`) |
| `mart.base`, `perEuro`, `floor` | the base price in cents (200), cents per euro cent of the real-world price (2), and the lowest multiple of the most the store or a forum asks for the card (1.25) |
| `mart.listed` | the chance a printing is listed on a day, by rarity (`common`, `uncommon`, `rare`, `mythic`, `special`, `bonus`) |
| `mart.eras` | the multiplier of that chance for each set era: `new`, `mid`, `old` (1, 0.6, 0.3) |
| `mart.specialFactor`, `foilFactor` | the multiplier for a special art (0.6) and for the foil copy of a card that also comes non-foil (0.3) |
| `mart.sellers` | weights of 1, 2, 3, 4 sellers, by era |
| `mart.copies` | weights of 1, 2, 3, 4 copies a seller has |
| `mart.noise`, `most` | the cheapest seller's markup (up to 5%) and the most the other sellers ask, as a multiple of the base (3) |
| `mart.nicknames` | seller names besides the store's regulars and visitors |
| `mart.boosterListed` | the chance a sealed booster kind is listed on a day, by kind (`booster` for the play or draft booster, `set`, `collector`, `jumpstart`), before the era multiplier |
| `mart.boosterStories` | where a seller's boosters came from, one each |

The store's keys are in the same file, at the top level and beside the market's. `standardBoostersSince` is the day the
store sells only the rotating format's boosters (and the week's set); absent: the store sells every set's boosters.
`shipments` is a list of `{title, text}`: the owner's story for a featured set out of the format, with `{set}` filled in.

## Mailbox

The computer's browser has a first tab, the mailbox. It shows before a career exists too. Its name is `mail.service`
(on the tab and the page), and the tab shows the unread count.

- **Before a career:** the store owner's welcome mail (`mail.owner`, `welcomeSubject`, the `welcome` paragraphs) ends
  with a button, `welcomeLink`, to the store site's sign-up page: a shelf of the starter decks (`starter.decks`). Each
  tile shows the deck's key card, its name, its style and its difficulty (Easy, Medium or Advanced). Clicking a tile
  opens a window over the screen: the key card large, "style · colors · difficulty", the pitch text, the deck's summary,
  the cards under *Also in the deck*, and the buttons *Take this deck* and *Look at the others*.
- **Taking a deck** starts the career, marks the welcome mail read and the gift mail (`giftSubject`, `gift`) arrives. The
  owner's guided tour starts too (see *Guided tour*).
- **Daily matches:** each daily match is a regular's challenge mail (`challengeSubjects`, `challenges`: one subject and
  one text, picked by the day and the match). The current one has the reply: the regular's level, style and deck, a deck
  picker, the prize, and *Play*. A played match stays as "You played this match." until the next day. The challenges
  come one at a time, the next after the current one is played. When none are left, the inbox says when new ones come.
  The daily challenges are gone the next day.
- **Read state** (which mails are read), the challenges received and the tours seen are kept on the device, in
  `settings.json` and not in the career. Each is keyed by the career's seed.
- **Placeholders** in the mail texts: `{owner}`, `{store}`, `{forum}`, `{mart}`, `{player}`, `{cash}`, `{boosters}`,
  `{featured}`, `{perDay}`, `{win}`, `{winBoosters}`. A challenge's text also has `{name}` (the regular), `{style}` and
  `{colors}` (their deck's).
- **Testing:** `ARCANUM_CAREER_PAGE=welcome` (the welcome mail), `signup` (the sign-up page) or `pick:<deck>` (that deck's
  window), before a career. With a career, `mail` opens the mailbox, `mail:<id>` one of its mails (`welcome`, `gift`, or
  `daily` for today's challenge), and `tour` starts the guided tour.

### Content keys: the mailbox and tour

The mailbox's keys are in the module's `career/career.json`: `mail` (camel case, as the other content keys), `tour`, and
`starter.pitches`.

| Key | Meaning |
|---|---|
| `mail.service` | the mail service's name (default `Mail`) |
| `mail.owner` | the store owner's name: the welcome, the gift and the tour are theirs |
| `mail.welcomeSubject`, `welcome`, `welcomeLink` | the welcome mail: its subject, its paragraphs, and the text of the link to choose a deck |
| `mail.giftSubject`, `gift` | the mail with the starting cash and boosters |
| `mail.challengeSubjects`, `challenges` | a daily match's challenge: a subject and a text, picked for that day's match |
| `starter.pitches` | by starter deck name: `keyCard` (a card of the deck), `text` (how it wins), `style`, `difficulty` (1 to 3) and `also` (a few more cards of the deck, beside the key card). A deck without a pitch shows its most valuable card as the key card |
| `tour` | the guided tour: a list of `{target, text}` steps, in order (see *Guided tour*) |

## Guided tour

The store owner shows a new career around once: the mailbox, the store's website, the room and the store. Each step goes
to where it shows, darkens the screen around the target and lights its edge with a pulsing gold outline. The owner's
bubble has their portrait (`kit/career/owner.png` in the art pack, else their initial in a circle) and the text, typed
out. Esc only finishes the typing; *Next* goes on; *Skip the tour* ends it. The bubble shows the step count. The screen
under it can't be used until the tour ends.

- **Targets** (`target` of a step): `mail`, `tab:mail`, `tab:store`, `tab:mart`, `web:forum`, `web:regulars`,
  `web:challenges`, `web:standings`, `web:cards`, `room:<spot>`, `store:<spot>`, or `""` for a step that lights nothing.
- **When:** it starts when a career starts (*Take this deck*). A career that hasn't seen it on this device is offered it
  once, as a question (*Show me around*, *Not now*). Seen or skipped, it isn't offered again on this device for that career.
- **Testing:** `ARCANUM_CAREER_PAGE=tour` starts it; `ARCANUM_TOUR_STEP=<n>` starts it at step `n`.

## Look

Pixel-art, warm and cozy, on pictures that fill the window (not the menus of the other modes), with a pixel font.
The art is in the private art pack under `kit/career/`, each picture with a `.json` of its hotspots (F3 in the game
shows them and the pointer's position; Ctrl+click copies a point).

- **The room (home):** `room.jpg`. The computer opens its browser, drawn crisp over the dimmed room (an old
  monitor growing from where it stands): the mailbox (the first tab, see *Mailbox*), the store's website with the forum
  (events, the buy and sell board), the regulars, the challenges, the standings and the "my log" page (unopened
  boosters, news), and signing up for a new career. Once the market is open, the browser's second tab is CardMart (see
  *The market site*). On its screen the game draws an old system's desktop (`RoomMonitor.cs`), 174 by 134 big pixels put
  over the picture's own screen: the browser on the mailbox with the career's newest mails, the unread count, the tabs of
  the sites open so far and the time. A room picture with another monitor says where its glass is with
  `"screen": [x, y, width, height]` (fractions) in `room.json`. A "N new mails" tag above the computer opens it; clicking the computer opens on the mailbox while
  there is unread mail. The boxes of cards on the shelf open the decks; the stack on the desk
  opens "my cards", the collection in the desk's collection mode (every owned printing with its copies and price, scenes,
  and right-click to sell on the forum).
- **The market site:** once the market is open, the computer's browser has a second tab beside the store's website.
  The browser's tabs each have an icon drawn in code from an SVG: the store's is a little shop with a striped awning
  on brown, labelled with the store's short name (the part of its name before " & "); the market's is its logo (two
  arrows round a circle, white and blue on navy). Its search box takes the deck builder's search (names, `t:`, `o:`,
  `s:`, `r>=rare`, `is:foil`) and searches the day's listings. Under the box, a *Browse:* row has one-click searches
  (Everything, Rares and mythics, Mythics, Foils, This week's set), so the market can be browsed with a controller. The
  results show as many cards a page as the screen holds, with the page count. Clicking a card's picture or its button
  opens its page: the card large, what it is, and each seller with their price, the copies they have left and a *Buy*
  button. With a controller, the first result's button takes the focus; on a card's page the cheapest *Buy* the player
  can afford takes it (else *< Back to the results*). Escape or the controller's back button goes back to the results
  first, and on the results it closes the computer. Testing: `ARCANUM_OPEN=career` with
  `ARCANUM_CAREER_PAGE=mart` opens the market's results, `mart:<search>` opens a search, and `martcard:<search>` opens
  the first result's card page.
- **The store:** `store.jpg`. The rack's two upper rows hold the boosters on sale that day (`StoreRack.cs`): the
  week's set first, then the newest ones, up to ten, each made from its own photo in the picture's big pixels. The
  picture has packs of made-up games painted in every place, which show until the photo is there or when fewer sets are
  sold; a picture with another rack says where those rows are with `"rack": [x, y, width, height]` in `store.json`. The
  playmats are sold at the shelf with their boxes and tubes. The booster rack, the preconstructed decks and the counter (selling cards) open paper
  notes over the dimmed picture. The playmats on the shelf above the computer (hotspot `mats`) open a note listing
  each mat with a preview, *Buy*, *Use* or *On the table*, and *No playmat*. Esc goes back home.
- **Hotspots** glow along their outline under the pointer, show their name, and follow the arrow keys and Enter.
- **The table:** `table.jpg` spans the whole board in daily matches, with the divider between the two seats a little
  above the middle (so the player's three rows fit on the table above its front edge). Each seat's playmat lies on it
  with rounded corners, a shadow and an edge, and that player's rows of cards are laid out on it (the player's mat may
  reach over the divider). Where the mats lie comes from `matTop` and `matBottom` in the JSON next to the table picture:
  `[x, y, w, h]` fractions of the whole board. A picture playmat shows its picture (from the interface art, see
  [building.md](building.md)); otherwise a picture in `kit/career/mats/<id>.jpg` or `.png` replaces a mat's print.
- **The tournament table:** an event with `tournamentMat` (the regional championship) is played at `regional-table.jpg`,
  the big tournaments' hall, on one mat for both players instead of each seat's playmat. The mat covers the whole table
  top (area `tournamentMat` in `regional-table.json`, `[x, y, w, h]` fractions): dark grey with a stitched edge, and a
  band across the line between the two players (outside in: black, white, black, then red, the same on both sides). Its
  crest in the middle is the shield picture (`kit/career/tournament-shield.png`) with the event's name in front, the
  first word above and the rest below, in Bebas Neue (OFL, `fonts/bebas-neue`), white with a black outline. The crest is
  drawn at runtime, so any event name fits. The mat's cloth, band and crest are one drawing, in that order, so the band
  never covers the crest. At this table the turn border and glow of each player's area leave out their side along the
  line between the players, so they don't cross the crest. The event screen shows this table too. The table an event
  is played at comes from `CareerService.EventTable`; the board draws the mat from `MatchSetup.TournamentMat`
  (`scripts/UI/Board/Kit/TournamentMat.cs`).
- **The broadcast overlay:** on the games of an event with `roundMinutes` or `tournamentMat` (`BroadcastOverlay.cs`). A
  clock tab sits on the line between the two players, at the right edge of the mat, with the event's name above it. The
  tab shows the round's name ("Round 3", or "Quarterfinals" in the playoff) and the time left (mm:ss). After time is
  called it shows "T0/5" to "T5/5" (the additional turn in progress), and "Untimed" in the playoff. Each player has a
  plate: the opponent's at the top left, the player's at the bottom left. A plate has a red stripe, the name, the
  record in the event before this match, and a dot for each win the match needs, filled for each game won. The
  overlay is set in Bebas Neue and the mat's colours. When a lifted card is over the overlay's panels, the overlay
  goes under it (as with the phase bar). The overlay calls time on the game when the round's deadline passes. Its
  data comes from `MatchSetup.Broadcast` (`RoundBroadcast`, `BroadcastPlate`).
- **Deck building:** the desk with the computer seen from above (`desk.jpg`, its playmat's area in `desk.json`): the
  deck's controls on the wood above the mat, the cards owned on the left of the mat, the deck on the right in columns
  by mana value, basic lands (free) and the deck's state on the wood below. The format picker above the mat lists every
  constructed format of the module (casual, standard, pioneer, modern, legacy, vintage, pauper, commander) and saves the
  deck with that format's id. The deck's problems are checked against that format (casual and commander use the
  career's own rules). The owned cards are grouped by canonical
  name (a two-faced card saved under either name counts once). Playmats will be changeable: a picture
  in `mats/` is drawn over the mat's area (`mats/default.jpg` for now).
- **Basic lands:** clicking a basic land's chip in the basic-lands bar turns the collection side to that land's printings:
  the usual one (*The usual one*) and each printing of that land the collection has. Owning one copy unlocks the land; the
  deck then plays any number of it. Picking a printing makes every copy of that land in the deck that printing, and the
  chip's *+* adds copies of the deck's printing. Clicking the chip again goes back to the collection. Only a career deck
  offers this (not an event's pool or a card pick). Basic lands stay free by name in the career's deck rules. Testing:
  `ARCANUM_DECK_BASIC=<basic land name>` with `ARCANUM_OPEN=career` and `ARCANUM_CAREER_PAGE=decks` opens the desk on that
  land's printings.
- **Commander suggestions:** on a Commander deck with its commander chosen, and a module with the commander statistics,
  a *Suggestions* button sits in the top row. It swaps the filters for a group, sort, variant (all decks, budget,
  expensive, a theme), *Only mine* and *Use average deck*. The mat shows every suggested card (basic lands left out),
  each with its inclusion and synergy. Cards not owned are dimmed, marked *Not yours* and can't be added. The note below
  the mat gives the decks behind the numbers and the average deck's card types beside the deck's. *Use average deck*
  replaces the main deck with the average deck using only owned copies (basic lands free) and lists the cards left out.
  Testing: `ARCANUM_SUGGEST=1` with `ARCANUM_OPEN=career` and `ARCANUM_CAREER_PAGE=decks` opens it for the first career deck.
- **Casual deck suggestions:** on a deck of any format other than Commander and a module with the deck search source,
  the same *Suggestions* button sits in the top row. The decks like it are looked for among community decks of the
  deck's format (a casual deck: any 60-card format, up to 90 cards with the sideboard). The variant list shows each deck with the share of its cards the player owns
  (`· 70% yours`), the decks with the most owned cards first. Cards and decks are marked and built as for a commander:
  cards not owned are dimmed and can't be added, and *Use average deck* or a chosen deck is built from the cards owned.
- The art must stay generic: no recognizable toy, game or brand look-alikes (the store's wall is plain where a toy
  look-alike was).

## Online

### Remote config (EOS)

- **Season file** (served by the career service, not EOS Title Storage: the service needs the same file to verify
  careers, so it lives in one place): the module's `career/season.json` lists changes, each from a day on (to a last
  day, optionally): events added, replaced (same id) or cancelled; the featured set; booster prices; a line of news.
  The season editor plans it (see *Season editor*).
  - **Rotation** (top-level `rotation`, layout 2): `[{ "from": "<a Monday>", "sets": ["code", ...] }, ...]`. Each rotation
    runs from its Monday until the next one starts. Week n since its Monday features `sets[n % count]`; the order starts
    over at the end, and a set may come more than once. Before the first rotation the module's `career.json` `featured`
    list applies (weeks counted from day 1, so adding a set to that list used to re-shuffle every week). A change's
    `featured` still wins on its days; the rotation goes on underneath, not shifted.
  - Parse rejects a rotation that doesn't start on a Monday, has no sets, or is out of order. The check reports rotation
    sets the store doesn't sell. `ChangedPast` refuses edits to rotations that started by today (a new order starts on
    a later Monday).
  - The file is written as `schemaVersion` 2 only when it has a rotation, 1 otherwise, so older games keep reading
    seasons without one. Games and the service before layout 2 refuse it (a game keeps its last season; the service
    would fail to load it), so a season with a rotation is published only after a release with this code is deployed.
  `server/Arcanum.CareerService/deploy/publish-season.sh <module dir> [user@host] [season file]` checks it (`tools/SeasonCheck`: everything it
  names exists, and no day already played changes, since careers are replayed with it) and puts it on the service,
  which serves `/career/season/<module id>.json` as a static file. The game downloads it when it changed (at start;
  the screens refresh when it arrives) and keeps it; offline it uses the last one, or the module's own.
  `schemaVersion`: 1 (changes) or 2 (with a `rotation`); a file newer than the game understands is ignored (the last one stays).
- **Cloud files** (kept by the career service, for every device): cloud copy of the career, so it survives reinstalls
  and moves between devices with the player's account (see *Accounts*). The career's folder (save, career decks, an
  event in progress) goes up as one zip (`career.zip`) a few seconds after each change and when the career opens. The
  journals decide: the one that continues the other wins (a new device takes the cloud's); with the same journal the
  newer files win; journals that went apart ask the player which to keep, and the other is kept as a backup zip in the
  career's folder. Ending a career ends the cloud's too.
  - `GET /cloud/{name}` and `PUT /cloud/{name}` take the EOS ID token as the bearer token. A name is lower case letters,
    digits, dots, dashes and underscores (up to 64 characters); a file is at most 1 MB and a player keeps 8 (`413` too
    large, `409` with `too_many_files`). The files are in the `cloud` table (`CareerStore.cs`), as the game sends them.
  - Client: `scripts/Client/ServiceCloud.cs`; `OnlineService.CloudAsync` returns it once the player has signed in with
    Discord. A file the service doesn't have is copied once from the online services' Player Data Storage, where their
    library runs (PC). Writes go only to the service.
  - Without a Discord sign-in the career stays on the device.
  - A development build plays a copy of the career, in `user://career-dev`, and never sends anything to the cloud. A
    device with no career takes the cloud's copy read-only (see [building.md](building.md)).
  - Entering the career (from the main menu, and the first time after the game starts) waits for the cloud before it can
    be played: the screen says "Getting your career from the cloud…". If the cloud doesn't answer within 45 seconds, the
    career on this device is played, and a toast says it goes to the cloud when the cloud answers.
  - A sync that is already running is not started again: the call waits for it, and one more run follows if the career
    changed meanwhile.
  - Closing the game (window close or Quit) waits for a pending upload, 30 seconds at most, with "Saving your career to
    the cloud…" on the screen, so a change made just before closing is sent.
  - The career screen's top-right tag shows what the cloud is doing: "Checking the cloud…", "Saving your career to the
    cloud…" or "Getting your career from the cloud…" while it happens, then "Saved to the cloud" for 3 seconds, or "Not
    saved to the cloud (see the PC)" for 8 seconds. The reason stays on the PC's home page.
- **File times** (`scripts/Client/FileTimes.cs`): where the file system can't set a file's time (a console's memory
  card), `file-times.json` in the career's folder keeps the time the game meant for it. The time counts only while the
  file keeps the time the file system gave it, so a file written again reads with its own. The season download and the
  career's cloud sync use it.
- **Leaderboards:** the career service's rank and this month's points, from online matches (see *Scheduled online
  events*). Per format, event wins and season standings aren't built yet (C6).
- **Server time:** dailies and event windows use the service's time when online (learned from the season download's
  answer); offline uses the local clock but never goes backwards from the last time seen.

### Season editor

Started with `tools/season-editor.sh [module dir] [user@host]`, a page on this computer. It plans the season on a
calendar: store events, the season's changes, cancelled events, featured sets, prices and news per day. It starts from
the published season and keeps a draft on this computer (`~/.local/share/arcanum-season-editor/<module id>.json`,
dropped once published). The draft is saved a moment after each edit; there is no save button. The header shows
whether the draft is the published season or not published. *Revert to published* throws the draft away. The page
downloads the season as a file and publishes it; it never writes the module (its `career/season.json` is replaced by
hand when wanted).

- **Calendar:** a week column shows the week's featured set. It is highlighted when a change features another set than
  the rotation's; clicking it opens the *Featured sets* tab.
- **Day tab:** clicking a day lists every event of that day: store events from the module, events changed or added by
  the season, and cancelled ones. Past days are read only.
- **Store events:** the day panel groups the actions as *Edit: this day only* and *Edit: from this day on*, and
  *Cancel: this day only* and *Cancel: from this day on*. The editor makes a season change for those days, with a copy
  of the event under the same id, which replaces the store's event.
- **Events of a change that hasn't started** are edited in place. A change that has started can't be changed.
- **Cancelled events** can be restored while their change hasn't started.
- **Event fields:** the rarely used ones (id, days, months, players max, top cut, cut after/points, round minutes,
  tournament mat, entry by boosters/tokens, reputation, invitational) are under *More options*, open when one is used.
- **Featured sets tab:**
  - *Weekly rotation*: the rotation as an ordered list (↑ ↓ ×), a picker to add a set (one already in it can come
    again), quick-add buttons for the sold sets not in it (added at the end), and how long a round takes. Editing a rotation that has already started makes a new one from the next Monday
    (its start week can be chosen); *Keep the current order* drops it.
  - *Coming weeks*: each week's set, with a picker to feature another set for that week only. It writes a change from
    Monday to Sunday with just `featured`; picking the rotation's set removes it. Weeks also featured by other changes
    link to them.
- **All changes tab:** explains what a change is, collapses the played changes, and shows prices and cancellations
  folded.
- **Problems:** the problems that stop publishing are a list, each with a *show* link to its change or the rotation.
- **Formats:** a constructed event has a *Format* selector: *Any cards (casual)*, or one of the module's formats with a
  legality list (Commander and limited formats aren't listed). The season check reports unknown formats, and a format
  on an event that isn't constructed. To switch a format off (for example for security), edit the events that use it
  from the editor.

### Accounts

Players sign in to EOS with an external account instead of a Device ID, so their identity (and career) follows them
across devices and reinstalls.

- **Identity = the EOS product user id.** EOS Connect gives one product user id per player; every external account
  linked to it signs in to the same id. The career service and Player Data Storage key everything by that id, so
  linking or unlinking accounts never moves a profile.
- **Discord** (`ExternalCredentialType.DiscordAccessToken`).
  - Discord application (developer portal) with the `identify` scope only (no email, no guilds).
  - The game opens the browser for Discord's OAuth2 authorization (PKCE, redirect to a loopback address
    `http://127.0.0.1:<port>/callback` the game listens on for that moment). The career service exchanges the code for
    tokens, so the Discord client secret stays on the server; the game gets the access token and a refresh token.
  - EOS Developer Portal: Discord added as an identity provider for the product (Discord application id) and allowed
    in the client policy.
  - The refresh token is stored on disk readable only by the user (`user://account.json`); when EOS warns that the login is about to expire, the game gets a
    new Discord access token and logs in again without asking the player.
  - Confirmed (2026-10-11): EOS accepts the access token of the plain OAuth2 flow (the SDK documents the one the
    Discord SDK returns; both are OAuth2 access tokens of the same Discord application).
- **Device sign-in (no browser):** where the game can't open a browser (`Account.HasBrowser` is false: systems other
  than Windows, macOS, Linux and the BSDs, or any system with `ARCANUM_SIGNIN_CODE=1`), it shows a code instead of opening the provider's page.
  Google always uses the link pages (see below), so there the browser opens `<link page>/go?code=…` and the code is shown only without a browser.
  - The code screen also shows a QR code above the code. It holds the link page's address with the code filled in
    (`<Url>?code=<CODE>`, the `/link?code=` page pre-fills it), so the player scans it and only presses Continue.
    `AccountPrompt.QrTexture` draws it with the QRCoder package (MIT): eight pixels per module, with mipmaps and smooth
    filtering, because the screen scale is rarely a whole number.
  - `POST /auth/link` on the career service makes the code (8 characters, shown as `XXXX-XXXX`, without 0, O, 1, I or L),
    the device's own token and a lifetime of 10 minutes. `?provider=google` makes a Google link (503 when the Google
    client isn't configured); without it the link is Discord's. The device asks `POST /auth/link/poll` with its token
    every 3 seconds: `202` while the player is still signing in, `200` with the tokens (once), `401` when the provider
    refused, `404` when the code expired.
  - The player types the code on the link page (`GET /link`, from a phone or computer). `GET /link/go` sends them to
    the authorization page of the link's provider. Discord returns to `GET /link/callback`; Google returns to
    `GET /link/google/callback`. Either exchanges the code with the client secret, as the browser sign-in does. Links
    live in the service's memory only.
  - Discord application: the link callback (`Discord:LinkRedirectUri` in `appsettings.json`) must be added to its OAuth2
    redirects, next to the loopback address. `Discord:LinkPage` is the page the player types the code on.
  - Client: `ServiceLink.SignInAsync` (`src/Arcanum.Net/Services/ServiceLink.cs`) makes the link and polls it, for both
    providers; `DiscordSignIn.LinkAsync` (`src/Arcanum.Net/Services/DiscordSignIn.cs`) is Discord's part. `Account.AskAsync`
    takes a provider without a browser (Discord: its link; Google: the code); `AccountPrompt.ShowCode` shows the code
    until the sign-in ends or Cancel.
- **Identity where the online services' library isn't in the build** (systems the library doesn't run on):
  `EosWebIdentity` (`scripts/Client/Eos/EosWebIdentity.cs`, used by `OnlineService.IdTokenAsync`) gets the ID token from
  the services' web token endpoint. It exchanges the provider's token (`external_auth`, `discord_access_token` or `google_id_token`) for
  the identity the library would sign in to, with the product's client id and secret from the build's keys. The token is
  kept until 5 minutes before it expires. It takes the provider's token (Discord's access token, or Google's ID token,
  sent as `google_id_token`). With a Google ID token the request also sends `display_name` (the player's name, at most
  32 characters, `Player` when empty), which the web interface requires; the library's sign-in sends it too.
  A refusal with 400, 401 or 500 makes the game drop the kept token (`Account.ForgetAccessToken`), so the next try takes
  a fresh one from the refresh token. The kept token belongs to the credential it was made from, so after switching
  accounts the next try asks for a new one.
  - The web interface signs in only to a player that exists. For an account with no player it answers `user not found`
    (`errors.com.epicgames.eos.auth.user_not_found`, `EosWebIdentity.NoPlayer`), and the game then shows *No player yet*:
    the account is not kept, and the player is made, or the account linked, on a computer (sign in with it there).
  - It has no call to make a player or to link or unlink accounts, so on a console these need a computer. `PlayerOfAsync`
    tells which player an account reaches (or none), which the linking steps below use.
  - `ARCANUM_WEB_IDENTITY=1` makes a computer take this path, to test it.
- **Google** (`ExternalCredentialType.GoogleIdToken`), always through the career service's link pages, on every device.
  - One Google OAuth web client (its id is `Google:ClientId` in `appsettings.json`; its secret is `Google__ClientSecret`
    in `/etc/arcanum-career/secrets.env`, never in the repository). Its only redirect is
    `https://arcanum-career.duckdns.org/link/google/callback` (`Google:LinkRedirectUri`).
  - Scopes `openid profile`: no email. The service asks with `access_type=offline` and `prompt=select_account consent`
    (a refresh token every time), and makes the PKCE challenge itself; the verifier stays in the link.
  - The service returns `SignInTokens` (access token, refresh token, `expiresIn`, `idToken`). Google's ID token is the
    EOS credential. The refresh token goes to `POST /auth/google/refresh`, which answers with new tokens (Google sends no
    new refresh token, so the game keeps its own) or `401` `google_refused` when Google refuses.
  - Client: `GoogleSignIn` (`src/Arcanum.Net/Services/GoogleSignIn.cs`) over `ServiceLink`; the player's name is read
    from the ID token (`GoogleSignIn.NameOf`) and only offered.
  - Owner setup: a Google Cloud OAuth web client with the redirect above, and its consent screen. In Testing mode only
    the listed test users can sign in and refresh tokens last 7 days.
  - Publishing to production lets any player sign in. With only the basic scopes and no logo, Google publishes it without
    review; a logo on the consent screen needs Google's brand verification first. Google checks the app's home page and
    privacy policy on a domain the owner has verified, so the service serves both:
    `GET /` (what Arcanum is, links to the game, the source, `/privacy` and the issues page) and `GET /privacy`, which
    renders `docs/privacy.md`. That file is built into the service, so an edit reaches the site at the next deploy.
    - Verify `arcanum-career.duckdns.org` in Google Search Console with the HTML meta tag method. duckdns.org is a
      public suffix, so the subdomain is the domain the owner verifies. Put the verification code Search Console gives
      in `Site:GoogleVerification` (env `Site__GoogleVerification`; not a secret). The home page then carries
      `<meta name="google-site-verification">` with it. Deploy, then verify in Search Console.
    - In the consent screen, add `arcanum-career.duckdns.org` under Authorized domains, the home page
      `https://arcanum-career.duckdns.org/` and the privacy policy `https://arcanum-career.duckdns.org/privacy`, then
      publish the app to production and submit it for brand verification.
    - EOS Developer Portal: Google added as an identity provider for the product (the web client id), allowed in the
      client policy.
- **More providers later: Epic** (`Epic` / `EpicIdToken` through Epic Account Services, which needs Epic's approval of
  the product). Apple (`AppleIdToken`) becomes mandatory when the game ships on iOS with other sign-in options.
- **Several providers on one player:** the device keeps one refresh token per provider (`user://account.json`:
  `discordRefreshToken`, `googleRefreshToken`, and `current`, the provider the online services sign in with). It signs in
  with the current one and falls back to another when the current one is refused (`Account.CredentialAsync`).
- **Linking, any combination:** Settings → Online lists a Discord and a Google row, each *Not signed in* (Sign in),
  *Linked* (Unlink), or *Not linked* (Link); a linked provider that is the only sign-in shows *Linked (your only
  sign-in)* with Unlink disabled. Below them, *This device* shows the sign-in on this computer, with Sign out. Where the
  online services' library isn't in the build (consoles), the rows show only *Signed in* or *Link it from a computer*.
  Linking and unlinking need the library, so they are offered only where it runs (`IAccountLinks`, `OnlineService.Links`).
  On a console (`OnlineService.WebIdentityOnly`), adding a second provider (`AccountFlow.LinkHereAsync`) checks the player
  each account reaches first: the same player keeps the account on this device, so either one signs in here; another
  player is offered as *Another player* (play as that player, as below); no player explains *Link … on a computer*
  (the account is not kept). Unlinking is not offered there.
  - Link: the player signs in with the new provider (`AccountFlow.LinkAsync`), then `Connect.Login` with its credential.
    If EOS answers that the account is unknown (`InvalidUser`), `LinkAccount` attaches it to the current player. If it
    already is this player's, the game says so.
  - Already in use: if the account belongs to another player, it can't be linked (EOS has no account merge). The game
    logs that login out and offers *Play as that player*: it signs out, keeps that provider on this device, and asks the
    player to restart. *Stay with this player* changes nothing.
  - Unlink: refused for the last linked account, so a player can't lock themselves out. The provider must stay on this
    device: if it is the only one, the game asks to sign in with another linked provider first. EOS only unlinks an
    account that signed in this session, so the game signs in with that provider, calls `UnlinkAccount`, drops it from
    this device, and signs in again with the provider still linked.
  - First sign-in on a device: when the account has no player yet, the game asks *New player* or *Sign in with
    <other provider>*. The second one signs in with the other provider first and links the new account to that player.
    On a console, an account with no player gets *No player yet* instead (see *Identity where the online services'
    library isn't in the build*), since the player can't be made there.
- **Display name:** after signing in with Discord, its display name (or user name) is offered as the player's name, and
  after Google, the name in its ID token; each is offered only when it's another one. The player name setting keeps
  working and can be changed.
- **Device ID:** no longer used for players. Kept only behind a developer switch (`ARCANUM_EOS_NEW_DEVICE` and similar)
  so two instances can be tested on one computer without two Discord accounts. Online play through the internet
  requires a signed-in account; local-network play and everything offline do not.
- **Career service auth** doesn't change: it verifies the EOS Connect ID token, which is the same whatever provider
  was used to sign in.

### Superdrops

Limited-time drops controlled from the remote config (the developer sets each drop's title and contents), laid out
like the real limited-run drops: singles, card packs, decks and Commander decks, very expensive, sold only while the
drop lasts. The week after, some of the drop's cards appear on the store's secondary market as singles, dearer per card
than in the drop. Their art and finishes are the real ones (printings with their own art, foils where they were foil).

### Scheduled online events

Built (C5) for draft events and constructed events (not Commander) with an `online` spec.

- **Entering:** *Register online* on the event's forum post. It needs a career the career service has checked (see
  *Trust*). The entry is an `EnterEvent` with `Online`.
- **Check-in:** from `online.checkIn` minutes before each start (default 30) until the start, for the start's time
  in `online.starts` (UTC, `HH:mm`). `POST /events/checkin` takes the event, the day and the name the player plays under
  (32 characters at most). A start that has begun can't be checked in for. The event screen refreshes itself when
  check-in opens or closes, so its check-in button appears and goes without leaving the screen.
- **Seating:** the first request for the table after the start (`GET /events/table`) seats everyone checked in for that
  start, once. The people fill the fewest tables of the event's attendance seats (`OnlineEvents.Seats`: drawn from the
  seed as offline, at least 2), shared out evenly in check-in order;
  names are made unique at a table. Each table gets a random seed (the event's boosters and pairings), kept with it.
  Before the start the answer is the number checked in. Someone who wasn't checked in for that start gets no table
  (`missed`).
- **Host:** the first person of a table hosts it. When no lobby code is posted by the start, the next person hosts,
  one more for each 10 minutes that pass (`OnlineEvents.HostAt`). Only the host can post the code
  (`POST /events/tables/{id}/code`).
- **Lobby:** the host's game opens an unlisted lobby (not in the browser) and posts its invite code. The others get the
  table from `GET /events/tables/{id}` and join the lobby under their seat's name. The host's game starts the event when
  everyone of the table is in, or 5 minutes after it opened the lobby. Empty seats get computer players.
- **Results:** when the event ends, each device keeps its own result (record, place, cards drafted) and reports it
  (`POST /events/tables/{id}/result`). The host also reports every seat and every match of the table once
  (`POST /events/tables/{id}/report`). A seat's result is confirmed when the host's report and the person's own report
  agree. The host's seat is confirmed once another person's result at the table is; alone at a table, the host's
  report is the result.
- **Into the career:** the confirmed result is written as a `FinishEvent` that names the table, its seats and whether
  another person played (`Pvp`). The career service seals it only when it is that confirmed result.
- **Prizes:** the online prizes are paid only when another person played at the table. A table of one pays the offline
  share. An event with its own `online.prizes` pays those online, and its `prizes` against the computer, unscaled.
  Without them, the online prizes are the event's `prizes`, and the offline share is `offlineScale` of them. Sealed
  boosters (`sealed`) are paid like the other prizes.
- **Constructed:** the deck is the one the player entered with (their checked career's deck). The service puts each
  person's deck on the table (`OnlineTable.Decks`), and only the host receives the decks, since they are hidden
  information.
- **Round clock:** the host's game keeps the round's time. When the time is up, the host calls time on each game in
  progress (the same procedure as *Round time*), and no new game begins between games. The call is saved with the game
  and re-applied when a resumed game runs.
- **Tardiness:** when a round is paired, a match with a person who isn't at the table (not connected to the event) waits
  for them. The seat call is 1 minute, the time to take one's seat after the pairings are posted. After it, the late
  player gets a game loss: the opponent wins that game. If both are late, each loses a game, so each wins one. A player
  who arrives within 10 minutes of the match being due plays the match on from there. A player still away 10 minutes
  after it was due gets a match loss, and leaves the event (dropped). The opponent wins the match. If both are away,
  each gets a match loss, with 0 points, not a draw (`BothLost`); in the playoff neither goes on, and the next round's
  opponent wins that match without playing. This applies to every round, on both days. The round's
  clock runs from when the match was due. A player who disconnects in the middle of a game is still played by the
  computer after the game's grace time, as before. The waiting, the due time, the late seats and the double loss are
  saved with the event (`waiting`, `due`, `late`, `bothLost` on each match), so a resumed event keeps them. The event
  screen tells the player who isn't at the table, with the times of the seat call and of the match loss, and tells who
  came late.
- **Two days:** an event with `days` above 1 plays its first day's rounds (the cut round, or half the Swiss rounds,
  rounded up). Then the cut applies and the event pauses. The host posts the day's save to the service
  (`POST /events/tables/{id}/day`), and the table is kept for the next day in the same slot. If nobody is left in the
  event after the cut, the host doesn't pause: the computer players' remaining rounds are settled at once, so everyone's
  final place is known that day. On the second day the service hands the save to one person: the first of the table,
  and the next one for each 10 minutes that pass since the day began (`OnlineEvents.HostAt`). That person can be someone
  who was cut: they resume the event for the players still in it and post a new invite code. The others return to the
  table with the seat token they kept from the first day. Someone out at the cut, or away at the end, takes the host's
  reported result for their seat (`TableView.HostResult`) and reports it as their own, so it is confirmed.
- **Leaving without a result** (missed start, or the player leaves) is last place with no record.
- **Against the computer:** the same event can be played against the computer at once for the offline share, unless it
  is PvP only (`pvpOnly`).
- **Standings:** online results count for the rank and this month's points (see *Leaderboards*).
- The online regional championship (built, see *Circuit*) uses two fixed time slots, each with a 30-minute check-in
  before its start, and plays on two days in the player's slot.

### Trust

The game is open source and written in C#, so the client can be read and modified. Two consequences:

- **Cloud storage alone doesn't stop cheating.** The client writes its own cloud files with its own ID token; a
  modified client writes whatever it wants. It is a good *place* for the save (cloud copy, survives reinstalls), not an
  authority.
- **Encrypting or signing the save on the client doesn't either.** Whatever key the client uses ships inside the build
  and can be extracted from the assemblies. It stops casual save editing (worth having), nothing more.

Anything that must be trusted needs a signer the player doesn't control: a key that never leaves a machine the
developer runs. That is the career service (built in C5, below).

#### The career service that seals careers

- **What it is:** a small .NET web service (`server/Arcanum.CareerService`) with a sealing key, on the developer's server
  (see *Career service hosting*). It runs the career rules of `Arcanum.Data` (`CareerChecker`), the same code the game
  runs. The client proves who it is with its EOS Connect ID token, and the service verifies it.
- **The seal** (`CareerSeal`, `Arcanum.Data/Career/CareerSeal.cs`): the player, how many journal actions the service has
  checked (`Count`), a hash that chains those actions (SHA-256 of the previous hash and the next action's JSON), and an
  ECDSA P-256 signature of the player, count and hash (`arcanum-career-seal-v1`). The game carries the public keys
  (`CareerSeals.PublicKeys`, key id `k1`), so it can tell a genuine seal from a made-up one. A career is *checked* when
  its seal covers the whole journal.
  The hash reads each action's JSON (`CareerSeals.Hash`, camelCase), so an action's JSON must not change once careers are sealed.
  A field added later to an existing action is optional and left out of the JSON while it has no value (`JsonIgnore` with
  `WhenWritingNull` or `WhenWritingDefault`, as fits), so older actions keep their exact JSON. New action types are fine.
  Add the new field to `ActionsKeepTheJsonTheirSealsWereMadeOf` (`tests/Arcanum.Data.Tests/CareerSealTests.cs`).
- **Profile = seal + journal.** The service keeps the career it checked (journal, the state it gives, the seal). A new
  device or a career that went apart takes that profile (`GET /career/profile`). The cloud files hold the game's
  copy, which is not trusted on its own.
- **Everything random is derived, not stored.** Booster contents, store stock, opponents, offers and the market's
  listings come from `hash(profile seed, day, counter)` (the market's from the seed, the day and the printing). The service recomputes them, so a journal can't claim a different booster.
- **Sync** (`POST /career/sync`): the client sends the actions after the seal it has (its count and hash), with the
  content and game versions, and the versions the career was played with (*Versions of a career*, below). The service
  applies them with the rules and its own clock, and seals every action up to the first that doesn't hold. Actions
  dated more than 5 minutes ahead of its clock are refused, and so is more than 20,000 actions in one sync. The answer is one of: `Ok` (all checked); `Conflict` (the service has another journal; its
  seal comes back); `Rejected` (the reason, and the seal of the part that held); `Unsupported` (another game version, or
  content the service doesn't have). Syncs of one player run one at a time.
- **Careers the service hasn't seen** are replayed from their first action. A career that starts before
  `Career:ImportBefore` (`appsettings.json`, 2026-12-01) and no longer replays with today's rules and content is taken
  as the game sent it, its state included. A new career (its first action differs from the checked one's) replaces the
  checked one.
- **Versions of a career:** the game notes a `CareerVersion` (`Arcanum.Data/Career/CareerSeal.cs`) whenever the game
  version or the content differs from the last action's. It holds the journal action it starts at, the game version and
  the content. Every change after the first also keeps a copy of the state before that action (`Before`), as the earlier
  version left it. The game drops a kept state once the service has sealed past its change (`DropCheckedVersionStates`),
  and a sync sends only the versions after the checked count, with their states.
- **Game version changes:** the service checks with the rules of its own game version (`Career:Game`). An action that
  doesn't hold with them is still accepted when it was played with any older game version and is dated before
  `Career:Since` (the time this version started being checked). Actions played with the service's own version, or dated
  after `Career:Since`, are checked with today's rules only. Without `Career:Since` nothing is bridged. For a bridged
  action the service takes the state the game kept at the next change of game or content version and checks on from
  there, so a career left unchecked through several versions is bridged one version at a time. Other failures are rejected
  as before. This applies to careers the service hasn't seen and to checked ones. The reason: the same seed can give
  other cards after a rules or content change, so actions played offline before an update would otherwise be refused.
  The kept state is the game's own, so this is a small window of trust, like the import of careers older than the
  service (`CareerChecker.ApplyAll`).
- **Rollback/duplication:** a sync must build on the seal the service has. A seal from another device or a restored
  backup gives `Conflict`; the game builds on a newer genuine seal of the same career, and otherwise reports the career
  as differing. An older copy is never accepted again.
- **Online results** are checked against the table's result the service confirmed (see *Scheduled online events*): a
  `FinishEvent` naming a table is sealed only when it is that confirmed result, so the prize is the rules' prize for it.
  The result never comes from the player's word alone.
- **Refused syncs:** the service keeps the reason (`refused` table), not the journal. The game keeps playing its local
  career and offers *go back to the checked career*, which keeps the local files in a backup zip
  (`TakeCheckedCareerAsync`).
- **Game updates:** the update dialog warns when the career has actions the service hasn't checked. Before it downloads
  the update, it syncs the career (`SyncAsync`) and goes on with the download after the attempt, whatever its result.
- **What can't be verified:** the result of an offline match against a bot (the game ran only on the player's device).
  The answer is bounds instead of proofs: offline rewards are capped by the rules (2 dailies, decaying practice, ante
  only against stakes of the same tier), so the most a cheater gets offline is what a player who wins every game would
  get. Cheating offline = playing perfectly, which is acceptable.
- **Offline-only players** never need the service; their career is simply not checked, and it can't check in for an
  online event until a sync seals all of it.

#### Career service hosting

Decided: a small **.NET service on an Oracle Cloud Always Free VM** (not serverless: the service must run the same C#
career rules library as the game, without a second copy in another language).

| Piece | Choice |
|---|---|
| Machine | Always Free compute VM `VM.Standard.E2.1.Micro` (x86, 1 GB RAM + 2 GB swap; Ampere had no capacity), Ubuntu 24.04; ASP.NET runtime (`aspnetcore-runtime-8.0`) from Ubuntu's packages, service built for `linux-x64`; about 420 MB in use with the career world warm |
| Service | ASP.NET minimal API in its own project (e.g. `server/Arcanum.CareerService`), referencing `Arcanum.Data` for the career rules |
| Endpoints | `POST /career/sync` (actions → checked and sealed, or refused), `POST /career/relay-key` (signed in: a relay key for checking over a mesh radio), `POST /career/relay` (a sync a mesh bridge carried, signed with the relay key, see *Checking the career over a mesh radio*), `GET /career/profile` (the checked career, for a new install); online events: `POST /events/checkin`, `GET /events/table` (the player's table for a start, seated on first ask after it), `GET /events/tables/{id}`, `POST /events/tables/{id}/code` (host's lobby code), `POST /events/tables/{id}/report` (host's report of the table), `POST /events/tables/{id}/result` (each person's own result), `GET /leaderboard/{rank\|month}`; `POST /auth/discord` (OAuth code → Discord tokens, keeps the client secret), `POST /auth/discord/refresh`, `POST /auth/google/refresh`, `POST /auth/link` (`?provider=google` for Google) and `POST /auth/link/poll`, `GET /link`, `GET /link/go`, `GET /link/callback` (Discord) and `GET /link/google/callback` (Google) (device sign-in, see *Accounts*), `GET /cloud/{name}` and `PUT /cloud/{name}` (cloud files), `GET /lobbies`, `GET /lobbies/code/{code}`, WebSocket `/play/host` and `/play/join?lobby=` (internet lobbies and relay for the console, see [online-services.md](online-services.md)), `GET /health` (also the service's clock), `GET /` (the site's home page) and `GET /privacy` (the privacy policy, from `docs/privacy.md`; the home page carries Google's site verification tag when `Site:GoogleVerification` is set, see *Accounts*). The season files are static files, `GET /career/season/<module id>.json`, served by Caddy; operator pages `GET /admin/metrics` and `GET /admin/metrics.json`, `POST /admin/login` and `POST /admin/logout` (see *Dashboard* below) |
| Auth | EOS Connect ID token in each request (`Authorization: Bearer`), RS256, keys from EOS's JWKS (fetched again at most once a minute for an unknown key id); expiry, issuer, product and deployment ids (`Eos` in `appsettings.json`) are checked; the player id is the token's subject, never from the body |
| Data | SQLite `career.db` in the service's state folder (`/var/lib/arcanum-career`): `careers` (per player: the checked career, journal, state and seal, compressed), `refused` (the reason of each refused sync; no journal), `cloud` (each player's cloud files), `relay_keys` (each player's relay keys, 4 at most, with the time each was last used), and for online events `checkins`, `seated`, `tables` (each table and its host's report) and `results` (each person's own result); `metrics_counts` (per UTC day, a count per name: requests, sign-ins, syncs, uploads, lobbies, relayed bytes, peaks, versions), `metrics_active` (per day, a keyed hash of each signed-in player, kept 90 days), `metrics_seen` (each hash and the first day it was seen) and `metrics_meta` (the hash key and the day counting began) for the usage counts |
| Keys | ECDSA P-256 sealing key, `/etc/arcanum-career/seal-key.pem`, readable by root only, made once by `setup.sh` on the machine and never copied off it; systemd gives the service a copy (`LoadCredential`). Its public key (base64, SubjectPublicKeyInfo) is in `CareerSeals.PublicKeys` under the key id `k1`, which each seal names, so a key can be rotated (a retired key stays listed) |
| HTTPS | Reverse proxy with automatic certificates (Caddy, `deploy/Caddyfile`) on a domain or free subdomain (`arcanum-career.duckdns.org`); the season files are served from `/srv/arcanum-career`, everything else goes to the service on `127.0.0.1:5080`; only ports 80/443 open in the VM's security list and firewall |
| Running | systemd unit `arcanum-career.service` with restart (`server/Arcanum.CareerService/deploy`): `setup.sh` once on the machine (packages, user, sealing key, Caddy, `arcanum-set-game` in `/usr/local/sbin`); `deploy-user-setup.sh <public key file> [user@host]` once, from a computer with full access, creates the `deploy` user the release workflow uses (see Notes); `deploy.sh [user@host]` takes a backup first (when backups are set up), builds and copies the service over SSH, writes the game version it checks (`Career__Game`, from `project.godot`; when the version changes, also `Career__PreviousGame` and `Career__Since`) and restarts it; `publish-content.sh <module dir> [user@host] [card data file]` puts a content module version on the machine (the card data file is built with PrepareCardData and SupportDump, see [building.md](building.md)); `publish-season.sh` checks and puts a season file; `backup-setup.sh <puller public key file> [user@host]` sets up the backups (see *Backups*). Secrets in `/etc/arcanum-career/secrets.env` on the machine only (`Discord__ClientSecret=…`, `Google__ClientSecret=…`). The release workflow runs `deploy-service.yml` (`deploy.sh` as user `deploy`) after a tag's release is published; the deploy key and host key are secrets of the `career-service` environment, which only tags `v*` may use |
| Content and world | `/var/lib/arcanum-career/content/<module id>/<version>/` holds the module and the game's compact card data (`cards.jsonl.gz`). `CareerWorlds` builds the career world of the newest content at start and every 5 minutes (so the first sync doesn't wait), keeps one world (rebuilt when the season file changes) |
| Backups | `career-backup` (`deploy/career-backup.sh`, run daily at 04:00 UTC by `arcanum-backup.timer` as user `arcanum`) copies `career.db` with `sqlite3 .backup` (the database is in WAL mode, so a plain file copy is unsafe), checks it with `PRAGMA integrity_check` and writes a gzipped copy `career-YYYY-MM-DD-HHMM.db.gz` to `/var/lib/arcanum-career/backups`; the machine keeps the last 3 days. A backup machine that is always on fetches them at 04:30 UTC with `backup-pull.sh` (as user `arcanum-backup`, set up by `backup-pull-setup.sh`) into `/var/lib/arcanum-backup/arcanum-career-backups`: every copy of the last 7 days, the newest of each week for 5 weeks and of each month for a year. Its unit fails when the newest copy is more than a day old. The service's machine gives that user read-only access to the backups folder only (`backup-setup.sh`, `rrsync -ro`). The sealing key is not backed up (see *Restoring a backup*) |
| Mesh bridge | `server/Arcanum.MeshBridge`, unit `deploy/arcanum-mesh-bridge.service`: see *Checking the career over a mesh radio*. Runs on a machine at home next to the home radio (it needs no .NET: published self-contained). Once: `dotnet publish server/Arcanum.MeshBridge -c Release -r linux-x64 --self-contained -o /opt/arcanum-mesh-bridge`; `install -m 644 deploy/arcanum-mesh-bridge.service /etc/systemd/system/` and `systemctl daemon-reload`; `/etc/arcanum-mesh-bridge.env` with `RADIO_ADDRESS=` the radio's network address (or its serial device; the service is in group `dialout`; or `listen:<port>` for a sleeping bridge node, see *Checking the career over a mesh radio*); then `systemctl enable --now arcanum-mesh-bridge` (it doesn't start while the env file is missing). Usage: `Arcanum.MeshBridge <radio address, serial device or listen:<port>> [career service url]` (the service URL defaults to the career service's address) |
| Limits | rate limits per address (the address Caddy passes on): 30 requests a minute for careers, cloud files and events, 10 a minute for sign-ins (a device's link polls: 60 a minute), 60 a minute for lobby lists and invite codes; at most 20,000 actions in one sync |
| Dashboard | operator metrics at `/admin/metrics` (summary, daily charts, players by sign-in provider, online now, client versions, requests by route; `?days=` 7, 30 or 90) and the same data at `/admin/metrics.json`. The token is `Admin__Token` from `/etc/arcanum-career/secrets.env` when that is set (at least 16 characters, root only, file mode 600; a shorter one turns the pages off). Otherwise the service makes its own token at startup, when it has a data folder (`Career__DataDir`, or systemd's `StateDirectory`, which is `/var/lib/arcanum-career` on the machine): 32 random bytes, base64url, kept in the file `admin-token` in that folder, readable only by the service's user (mode 0600). The same token is reused on later starts. It is never logged (the log only says where the file is), and the nightly backups don't copy it (they copy only the database). So no setup step is needed. After a deploy, the operator reads it on the machine with `sudo cat /var/lib/arcanum-career/admin-token`. Deleting that file and restarting `arcanum-career` makes a new one. Without a data folder (a developer's machine) every `/admin` route answers 404 unless `Admin__Token` is set. The service must run a build that has the dashboard: deploy it with `deploy.sh` or the release workflow first. Open https://arcanum-career.duckdns.org/admin/metrics and enter the token, or `curl -H "Authorization: Bearer $TOKEN" https://arcanum-career.duckdns.org/admin/metrics.json`. The token is never put in the URL. Login sets an HTTP-only, Secure, SameSite=Strict cookie for 7 days (it holds a keyed hash, not the token). The admin login is rate limited like sign-ins: 10 a minute per address. Pages are noindex, no-store and run no scripts |

Notes:
- Always Free instances that sit idle can be reclaimed by Oracle; check the current idle rules when setting it up
  (upgrading the account to pay-as-you-go keeps it free within the limits and avoids reclaiming).
- The client must keep working when the service is down: it plays offline and syncs later.
- The same machine can later run the dedicated headless host (M14+) for official PvP events.
- Card content: the service needs the content module version the client reports (set boosters, card list) to re-derive
  boosters. `publish-content.sh` puts each version on the machine; a sync for a version it doesn't have gets `Unsupported`.
- Deploy user: `deploy-user-setup.sh` makes user `deploy` with a key limited by `restrict`, installs `arcanum-set-game`
  and a sudoers file that allows only rsync as `arcanum`, `arcanum-set-game`, `systemctl start arcanum-backup.service`
  and `systemctl restart arcanum-career`. It can't get root or change the unit; when the unit changed, `deploy.sh`
  stops and asks for a full-access run. Security: `deploy` can install service code, which runs as `arcanum` with the
  sealing key and the database, so the deploy key is as powerful as the service itself. That is why it lives in the
  tag-only environment.
- Game version: the service checks careers only for the game version it runs (`Career__Game`). The release workflow
  redeploys it after each game release, so careers of that release are checked. Syncs from another version get `Unsupported` until then.
  `deploy.sh` writes `/etc/arcanum-career/game.env` with `Career__Game`. When the version differs from the one in that
  file, it also writes `Career__PreviousGame` (the version deployed before; empty on the first deploy) and `Career__Since` (the
  UTC time of the deploy). The service no longer reads `Career__PreviousGame`; `Career__Since` alone sets the game version
  change rule (see *The career service that seals careers*). A redeploy of the same version leaves the file as it is.
- Deletion of usage counts: when a player asks for their data to be deleted, also remove their entries in the usage
  counts. On the machine, with `PLAYER` set to the player's online user id, compute the hash the service stores (the
  same HMAC-SHA256 key as `metrics_meta`, first 16 bytes):

  ```
  HASH=$(printf %s "$PLAYER" | openssl dgst -sha256 -mac HMAC -macopt hexkey:$(sqlite3 /var/lib/arcanum-career/career.db "SELECT hex(value) FROM metrics_meta WHERE name='key'") | awk '{print substr($NF,1,32)}')
  sqlite3 /var/lib/arcanum-career/career.db "DELETE FROM metrics_active WHERE who = '$HASH'; DELETE FROM metrics_seen WHERE who = '$HASH';"
  ```

  The per-day counts in `metrics_counts` hold no ids, so they stay.

Restoring a backup (see *Backups*): stop the service, put the copy back, start it again. On the machine:

```
sudo systemctl stop arcanum-career
gunzip -c <copy> | sudo -u arcanum tee /var/lib/arcanum-career/career.db >/dev/null
sudo rm -f /var/lib/arcanum-career/career.db-wal /var/lib/arcanum-career/career.db-shm
sudo systemctl start arcanum-career
```

On a new machine: `setup.sh` first (it makes a new sealing key, so the new key id goes into the game and a release),
then `deploy.sh`, `publish-content.sh`, `publish-season.sh`, `backup-setup.sh`, `deploy-user-setup.sh`, and last the restore above. The sealing
key is not in the backups; old seals stay verifiable because retired public keys stay listed in `CareerSeals.PublicKeys`.

Without the service, the options would be:

1. **Casual trust:** compressed save sealed with an HMAC on disk (and later in Player Data Storage): it stops casual editing, online
   results confirmed by both players, leaderboards "best effort".
2. **Fair formats for the big events:** international/championship events are **limited** (sealed/draft): every
   player's pool comes from the event, so the collection doesn't matter and can't be cheated in.

Recommendation: ship C1–C3 with option 1 but already journal-based (so the service can be added without changing the
save format), big events limited (option 2), and the career service in C5 before online prizes exist. Constructed
online games need a host (*Decisions to take*, 2).

Decided for the circuit (design): the circuit's regional qualifiers and regional championships use the real formats,
constructed included, instead of option 2. The risk is accepted for now; see *Circuit*, *Formats*.

#### Checking the career over a mesh radio

Experimental. A device without the internet can still have its new actions checked. The request goes over a mesh
radio to a bridge node that has the internet. The bridge passes it to the career service and sends the answer back.
The checks are the same as for a sync over the internet (see *The career service that seals careers*). The code is in
`src/Arcanum.Data/Career/CareerRelay.cs` (format), `scripts/Client/MeshRelay.cs` (device) and `server/Arcanum.MeshBridge`
(bridge). The radio's own protocol is in [engine-map.md](engine-map.md#mesh-radio-experimental).

**Relay key.** The service gives a device a key while the device is online and the player is signed in
(`POST /career/relay-key`). A player keeps up to 4 keys; a new one pushes out the oldest. A key is an 8-byte id and a
32-byte secret, both base64. The device keeps it in `user://relay-key.json`. It asks for one when the setting is on and
a cloud sync succeeds over the internet. Signing out clears the key.

**Request.** One byte string:

| Part | Size | Content |
|---|---|---|
| Version | 1 byte | `1` |
| Operation | 1 byte | `1` (sync) or `2` (latest career, see below) |
| Key id | 8 bytes | the relay key's id |
| Body | the rest | the `CareerSyncRequest` (operation `1`) or `CareerPullRequest` (operation `2`) as JSON, deflated |
| MAC | 16 bytes | HMAC-SHA256 with the key's secret, cut to 16 bytes, over everything before it |

**Answer.** The `CareerSyncResponse` (or `CareerPullResponse`) as JSON, deflated, then 16 bytes: HMAC-SHA256 with the same secret over the
request's MAC followed by the answer's body. The device checks this MAC before it reads the answer.

**Service.** `POST /career/relay` takes the raw request with no sign-in. It finds the key by its id, checks the MAC,
runs the sync for the key's player and returns the signed answer; an operation `2` request is answered from the player's
cloud career instead (`CareerPull.Answer`, the file `career.zip`). It answers 413 when the body is over 1 MiB, 400 when
the bytes are not a relay sync or pull or can't be read, and 401 for an unknown key or a bad MAC. The decompressed JSON is
limited to 4 MiB. Each use notes the key's last use time. `POST /career/relay-key` has the sign-in rate limit;
`POST /career/relay` has the career rate limit.

**Why it is safe.** The bridge and the radio carry bytes only. They hold no secret, so they can't change a request or
make an answer that the device accepts. The service accepts a sync only on the seal the request names (`Base`), so a
request that arrives twice is not applied twice. Re-sending is harmless.

**Bridge.** `Arcanum.MeshBridge <radio address, serial device or listen:<port>> [career service url]`. With a radio
address or serial device it connects to the radio (a network address, or a serial device such as `/dev/ttyACM0` or
`COM3`). For each request from a mesh node it posts the body to `career/relay` on the service and sends the answer back
to that node as a reply. If the service answers with an error, the node gets an error with the status and the start of
the service's answer. If the service can't be reached, the node gets an error saying so. One request is open per node: a
second one from the same node while the first is open is dropped. When the radio goes, the bridge reconnects every 15
seconds. Install and run it as in the mesh bridge row of the hosting table (see *Career service hosting*).

With `listen:<port>` (`RADIO_ADDRESS=listen:4404` in the env file) the bridge does not talk to a radio. It listens for
plain HTTP on that port for a bridge node that sleeps to save battery: a microcontroller next to the home radio, on the
radio's client interface over its serial pins. The node puts each request together from its parts with its network
off. It turns the network on for one HTTP POST of the whole request to `/relay`, with a Content-Length, and sends the
parts of the answer back over the mesh with the network off again. The status of the answer says what the node does:
200, the body is the reply, sent as a reply message; 502, the service refused the request or can't be reached, the body
is a short text, sent as an error message; 504, the service didn't answer within 20 seconds; 404, a path other than
`/relay` or a method other than POST; 413, an empty body or one longer than the longest mesh message. This mode is for the home network only.
Requests and answers are signed by the device and the service, so the bridge holds no secret. The device's side does
not change: it sends to the home radio's node as before.

**Device.** Extras > "Mesh radio (experimental)" has the switch "Use the radio", the radio's
address (a computer: its network address or serial device; a console: its USB port, or Bluetooth (being tested;
the radio must be set to pair without a PIN)), the bridge node, the state of the relay key, and "Send unchecked actions" with its
progress. "Look for nodes" opens a window of the nodes the radio has heard, the last heard first. Each row has a
round chip with the node's short name, its long name, and its id and time heard. Picking one saves it, and the row
then shows the chip and the long name. The check sends only the actions the service hasn't checked yet. A
request must fit one message of at most 255 parts of 214 bytes (about 53 KB). A bigger one is not sent, and the
player is asked to check online. The device waits up to 15 minutes for the answer, counted from the request's send or
from the last part of the answer that came. The device shows each part of the answer as it arrives ("Receiving the answer
over the radio: part X of Y"). When the check changes the career, the new seal goes to the cloud once the internet is back.

**Bring the latest career.** The same radio path brings the career as another device left it in the cloud (button
"Bring the latest career" in the same Extras card, its answer on the same status line). Only what the device lacks is sent (`CareerPull`, `CareerPullRequest`,
`CareerPullResponse`; code in `src/Arcanum.Data/Career/CareerPull.cs` and `scripts/Client/CareerService.Pull.cs`).

- The request has the journal's length, its marks, and the hash of each other file in the career folder. A mark is a
  point of the journal: its end, then 1, 2, 4… actions before it, then its start (`CareerPull.Marks`). Each mark has the
  start of the journal's hash up to that point.
- The service finds the latest mark that both journals share. Its answer has the status (`CareerPullStatus`: `NoCareer`,
  `Ended`, `Same`, `Ahead`, `Behind` or `Apart`), the cloud's actions after that mark, the version changes, the seal,
  the content, the state's hash (`CareerPull.StateHash`, members in name order), the files that differ (null: delete),
  and the cloud's journal length and hash. The service keeps the state of a version change only where it has not sealed
  yet. The state itself is sent only when the request asks for it (`WithState`).
- The device plays the cloud's actions with the career rules, and bridges a version change with the kept state as the
  service does. It takes the result only when its state's hash equals the cloud's. Otherwise it asks again with
  `WithState`.
- `Apart`: the player chooses whether to keep this device's career or take the cloud's. Taking it needs the state. A
  device that went on from the cloud's career between two marks looks `Apart` to the service; the cloud's journal hash
  shows that it is `Ahead` (`CareerPull.StatusFor`), and then nothing is taken.
- The result is taken as a cloud download is: this device's files go to a backup zip first.
- Sizes: a few actions fit in a few parts. An answer with the state is about 39 KB: it fits one message (255 parts of 214 bytes) and the home node bridge's answer limit (40 KB, its firmware's MAX_ANSWER_BYTES).

## Circuit: qualifying events (C6)

Built: the offline regional qualifier, the offline regional championship, and the online regional championship (time
slots, check-in, two days; see *Scheduled online events*). The international tournament is design, not built yet. The
qualification chain:

```
regional qualifier → regional championship → international tournament
```

Entry fees and prizes for the qualifier and the championship are set in the module's `career/career.json`.

### Regional qualifier

- Offline only, against computer players.
- Runs the first weekend of every month, Friday to Sunday (a run of three days). From 2027-01-01 (season change) it runs
  on the first and the third weekend of every month (`when`: `firstFriday,thirdFriday`). The player enters on any day of the
  run and plays its rounds over those days. Entering is once per run.
- Attendance is 16 to 64 players, drawn from the run's seed. Swiss rounds by attendance (`rounds: 0`), best of three,
  then a top 8 single-elimination playoff. Each Swiss round is timed (50 minutes; see *Round time*).
- The winner is invited to the regional championship. The finalist is invited too when 33 or more players took part.
  Invitations are listed in the forum's pinned post.

### Regional championship

- Offline against computer players, and online against people (the online version is the same event, with the same
  name and crest, entered online). It goes online with a season change from a date, so careers that played earlier keep
  the prizes they earned.
- Played at the big tournaments' table (`tournamentMat`): one tournament mat for both players, with the event's name on
  its crest (see *Look*).
- Runs the third weekend of March, June, September and December, Saturday and Sunday (a run of two days). From
  2027-01-01 (season change) it runs the last weekend of January, March, May, July, September and November, Saturday and
  Sunday (`lastSaturday`, the same two days).
- By invitation only (`invitational`): only players with an invitation from the qualifier enter, and entering uses it up.
- Attendance is 128 to 256 players. 14 Swiss rounds, best of three. After round 8 on day 1, only players with 18 points
  (6-2) or better play on. Then a top 8 single-elimination playoff. Each Swiss round is timed (50 minutes; see
  *Round time*).
- Prizes are cash, boosters and reputation. No one qualifies for the international tournament yet, since that event
  doesn't exist yet.
- **Online (built):** two fixed time slots (for example one for Europe and Africa, one for the Americas), each with a
  30-minute check-in before its start. Empty seats get computer players, as in *Scheduled online events*. Day 2 is the
  next day in the same slot, for the players who make the cut.
- **Online qualification (design):** offline grants less qualification than online. For example, only the champion
  qualifies offline, against the top finishers online. The online event stays worth playing.

### Round time

- The qualifier and the championship have a 50-minute limit on each Swiss round (`roundMinutes`). The playoff is untimed.
- A match's clock starts when its first game begins. It runs in real time, also between games and while the player is
  away from the event. The event screen shows the time left.
- Once time is up, no new game begins and the match ends with the games played. A game that ends after the deadline is
  the match's last game. A match between games ends when the event screen sees that time is up
  (`LimitedService.EndIfTimeUp`). Then the event goes on.
- If time runs out during a game, the end-of-match procedure starts (the game's `CallTime`). The turn in progress is
  turn 0, then 5 additional turns follow (extra turns count among them). A game not over after them is a draw. The
  board announces "Time!" and each additional turn. The match then ends with the games played, and the event goes on.
- Online, the host's game keeps the clock, as described under *Scheduled online events* (Round clock).

### Multi-day runs

- A run starts on its `when` day and lasts `days` days (UTC). The state of the run is kept in the career folder
  (`event.json`), so the player plays rounds on different days.
- When the last day is over and a round wasn't played, that round is lost: the player's match in progress is conceded
  and the player is dropped. The others play the event out. This applies only to events of more than one day.
- Dropping out with the "Drop out" button works the same way: the match in progress is conceded, and the player keeps
  their place in the final standings instead of the last place.

### Standings

- Swiss standings use match points, then opponents' match-win %, game-win % and opponents' game-win %. Each of these is
  at least 33%. A bye is a 2-0 win and isn't counted as an opponent. Byes go to the lowest-placed player without one.
- Final places: by how far each player went in the playoff. Players out in the same round are ordered by their Swiss
  place. Everyone else is ordered by the Swiss standings.
- A playoff match can't end in a draw: games continue until someone wins.

### Formats

- The same formats as the real events, constructed included (Standard, Modern, Pioneer, and so on), and sealed or draft.
  This replaces the earlier plan to limit the big events, for these events only.
- **Accepted risk:** the collection and the offline results can't be validated, because the client reports them. A
  modified client could enter a constructed deck with cards it doesn't own, or claim an offline qualification. The only
  gain is entry to the international tournament, which is played against people. The career service checks (journal
  replay, signed profile) narrow this later.

### Spotlight (forum)

- A circuit event (`circuit: true`) is in the spotlight from 7 days before its first day (`CareerRules.SpotlightDays`) to
  its last day (`CareerRules.Spotlight`). In the forum's Events board it is a gold row under the pinned post, with the
  run's title, a facts line and a navy badge: `IN N DAYS`, `TOMORROW`, `TODAY`, or `DAY k / n` while the run is on.
  The title is the name with its dates before the run, and `[ON NOW] name, day k of n` while it is on.
- Before the run, the facts line gives the format, the players, the entry (or "By invitation" and whether the player is
  invited) and what the placings qualify for. While the run is on, it gives the player's record ("You're 3-1 after round
  4", "You're registered, round 1 is next"), or "You played it", "You can still enter" or "By invitation", and the
  last day.
- The row replaces the run's "[TODAY!]" thread while the run is on, and opens the event post. Before the run it opens a
  post with the callout and the event's details.
- The pinned post opens with a callout for the first run in the spotlight: "This week:", "Today:" or "On now:", then the
  name, the dates, how it is played (format, best of, Swiss rounds, top cut), the entry or the invitation, and
  "The circuit: qualifier › championship › …" with this step underlined. The steps the module lists in
  `forum.circuitComingSoon` (`career/career.json`) come last, marked "(coming soon)".
- In the week's list, a circuit event has a gold star bullet. A run of more than one day shows "(day k of n)".
- The event post's format line names the format of a constructed event: "Format: Standard (bring your deck)".

## Building blocks already there

- Engine, bots, formats and deck legality; Commander pods of 4.
- Booster generation per set, draft/sealed with bots, Swiss rounds (`Arcanum.Data/Limited`, `LimitedService`).
- Online events host/client, lobbies, invite codes, EOS sign-in, P2P relay.
- 3D booster opening.
- Deck store (plain-text lists in `user://decks`).

## New pieces

| Piece | Where | Notes |
|---|---|---|
| `CareerProfile` (cash, collection, sealed product, reputation, rank, day, used dailies, history) | `Arcanum.Data/Career` (pure .NET) | JSON save in `user://career/`, with a checksum to catch damaged files (not a security measure) |
| Collection (card + printing + count) | same | the deck builder gains a *collection* mode: only owned cards, counts limited |
| Economy (prices, store stock, sell/buy, trades) | same | deterministic from a seed + day, testable |
| Calendar / season config | same | parses the module default and the remote file; given a time, lists the open events |
| Opponent roster and rivals | content module (data) + `Arcanum.Bots` (deck building per tier) | names/portraits generic |
| Career hub screen | `scenes/career` | the dashboard: day, cash, dailies, today's event, store, collection, decks, news |
| Store screen with hotspots, table playmat (one image split across both seats) | `scenes/career`, `scripts/UI/Board/Kit/Playmat.cs` | art in `ui-art/LGS-1*.jpg` |
| Remote config + cloud save | `scripts/Client/CareerService.cs`, `scripts/Client/ServiceCloud.cs`, `scripts/Client/FileTimes.cs`, `scripts/Client/Eos` | season download and server time from the career service; cloud files on the career service (Player Data Storage copies moved once) |
| Accounts: Discord and Google sign-in, device code, linking/unlinking, Settings → Online | `scripts/Client/Eos` (`EosWebIdentity.cs`, `EosOnlineServices.cs`), `scripts/Client/Account.cs`, `scripts/Client/AccountLinks.cs`, `scripts/UI/Menu/AccountFlow.cs`, `scripts/UI/Menu/AccountPrompt.cs`, `src/Arcanum.Net/Services/DiscordSignIn.cs`, `GoogleSignIn.cs`, `ServiceLink.cs`; career service (`/auth/discord` code exchange, `/auth/google/refresh`, `/auth/link` device code, `GoogleAuth.cs`) | replaces Device ID login |
| Career rules library (journal replay, derived randomness, limits) | `Arcanum.Data/Career` | the same code runs in the client and in the career service |
| Career service (checks and seals careers, online tables, leaderboards) | `server/Arcanum.CareerService` (`Program.cs`, `CareerStore.cs`, `EventDesk.cs`, `EosIdentity.cs`, `SignInLinks.cs`, `GoogleAuth.cs`, `CareerWorlds.cs`); `Arcanum.Data/Career/CareerChecker.cs`, `CareerSeal.cs` | ASP.NET on the Oracle Cloud VM; sealing key only there; EOS ID token check; per-player checked career |
| Scheduled online events | rules in `Arcanum.Data/Career/OnlineEvents.cs`; tables in `server/Arcanum.CareerService/EventDesk.cs`; client in `scripts/Client/CareerService.Online.cs`, the table's lobby in `scripts/Client/OnlineService.CareerTable.cs`, screens in `scripts/UI/Career/EventScreen.Online.cs` and `CareerScreen.Standings.cs` | check-in, seating, host, confirmed results, ranks and monthly points |

## Milestones

| # | Content | Done when |
|---|---|---|
| C1 | **Offline core** (done): profile + save, starter deck choice, real-day calendar, 2 dailies vs bots, store (boosters, precons), opening into the collection, collection deck builder, sell cards, hub screen, store picture with hotspots, store table playmat | a new career can be played for a week of in-game days, entirely offline |
| C2 | **Grind and life** (done): practice with decaying rewards, ante matches, challenges, opponent roster with tiers and rivals, trades with opponents, opportunity offers, reputation tiers | the store feels alive from day to day |
| C3 | **Offline calendar** (done): weekly events from the module's default schedule (draft night, commander night, Saturday tournament, monthly championship) against bots, prizes and qualification tokens, in-game card prices reacting to results | a full in-game month has a shape |
| C4 | **Accounts and remote config** (done): Discord sign-in (replacing Device ID) and account linking screen; Title Storage season file, server time, cached config, cloud save; developer tool to validate a season file before publishing | changing the season file changes next week's events without a release |
| C5 | **Online events** (done): career service (checks and seals careers, EOS Connect sign-in), check-in for draft events, tables seated by the service, the first checked-in player hosts an unlisted lobby, results confirmed by host and player, online prizes only for confirmed results, bot fill, PvE option at reduced prizes, rank and monthly standings. Constructed events online too, with each table's decks from the service (the career journal holds them). Not yet: online Commander events | two players meet in a scheduled draft night online |
| C6 | **The circuit** (in progress, online championship in testing): offline regional qualifier and offline regional championship done, and the online regional championship built (slots, check-in, two days, see *Circuit*). The official table, tournament mat, broadcast overlay and round clock are done. To do: the international tournament, PvP-only events, season standings and end-of-season rewards; constructed big events once the dedicated server exists | a season can be won |

C1–C3 are fully useful without any online part, so the mode can ship early as an offline career.

## Boosters

The store (and, for sets out of the rotating format, the market) sells every kind of booster each set was sold in (play or draft, set, collector), each sheet with its exact
printings (their own art), traditional and surge foils at their real rates; limited events open only the play or
draft booster. A card is a foil, or a surge foil, only where that printing was made so. Pending (urgent): the third
set's set booster's reprint-list slot (see the roadmap's backlog).

## Decisions to take

1. ~~Trust model~~ decided: signed profile + journal, verified by the career service on an Oracle Cloud Always Free VM.
2. ~~Who hosts scheduled PvP events~~ decided: the first checked-in player of each table hosts (the next person after 10
   minutes without a lobby). A dedicated server comes later (M14+).
3. ~~Starting kit~~ decided: one preconstructed deck of the player's choice + 3 boosters of the featured set.
4. ~~Banking dailies~~ decided: not banked; 2 per real day, unplayed ones are lost.
5. ~~Flavor location~~ decided: store, regulars, opponent decks per tier, news and the default calendar live in the
   content module; the main repo has only the generic system.
