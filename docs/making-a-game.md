# Making a game

This guide is for an author who wants to add another card game to Arcanum. The example game, Lantern Duel (id `example`),
is a small original game made the same way. Its files are named as examples below. The contract itself is described in
[Games and the game contract](engine-map.md#games-and-the-game-contract) in the engine map.

Use your own id and names for your game. The example uses `Example` for the project and `Lantern` for its classes.

## What the platform gives and what a game brings

The platform is the same for every game: online connections (the host, the client, seats, reconnection, time limits,
refused answers and the record of answers) and the board's common parts
(the in-game menu, the corner buttons for turn, undo and log, the question panel, the card preview, the log,
announcements, arrows, floating numbers and the end of the game). The board's parts are in `scripts/UI/Board/Kit/`.

A game brings what makes it that game:

- an id and an `IGameDefinition` (`LanternGame`);
- its cards, as `CardInfo` records, and the listings the deck screens use (`CardListing`);
- its content, as `IGameContent`: its formats, its ready-made decks, its deck checks, and how a match starts from the order the platform makes;
- its menu entry, as `IPlayableGame` (a name and a description), and its loader, as `IContentGame`;
- for draft and sealed, its `ILimitedGame`: the cubes, what a computer player picks and builds, and the deck builder's piles;
- its setup, the seats and the cards each seat plays with (`MatchSetup`, a record the game extends);
- its match: the rules, run from the setup (`IMatch`);
- its views, events, questions and answers, as its own records;
- its computer player, which answers from a view only;
- its card guide and search words (`ICardGuide`, `ICardSearchLanguage`);
- its online side, `IOnlineGame`, or null when the game is not played online;
- its table, as `ITableGame`: an `ITable` that says what the platform's board shows and how each click is answered. The
  platform draws the board, runs the session and gives the deck screens their card pictures. A game writes no board scene;
- its texts, in the same translation files as the rest of the app.

The online services, the rooms and the events are the platform's. A game does not change them. A career is offered with the
classic game only: its rules sit behind `ICareerGame`, but its screens and service do not take another game yet. The end of
this guide lists what still uses only the classic game.

## The pieces

| Piece | Contract | Example file |
|-------|----------|--------------|
| The game: id, cards, online side, match | `IGameDefinition` (`Id`, `Cards`, `Online`, `CreateMatch`) | `src/Arcanum.Games.Example/LanternGame.cs` |
| The setup: seats and each seat's cards | `MatchSetup`, `MatchSeat`, `SeatKind` | `src/Arcanum.Games.Example/LanternGame.cs` (`LanternSetup`) |
| Cards | `CardInfo`, `CardListing` | `src/Arcanum.Games.Example/LanternCard.cs` |
| Content: formats, ready decks, deck checks, sections, the match's setup | `IGameContent`, `GameContent` (base class), `ReadyDeck`, `MatchOrder` | `src/Arcanum.Games.Example/LanternContent.cs` |
| Menu entry and loader | `IPlayableGame` (`Name`, `Description`, `Hotseat`), `IContentGame` (`NeedsModule`, `Load`) | `src/Arcanum.Games.Example/LanternGame.cs` |
| Draft and sealed | `ILimitedGame`, `GameCube`, `FreeCard`, `LimitedDecks` | `src/Arcanum.Games.Example/LanternLimited.cs` |
| A content module of the game | `ModuleManifest.Game` (the manifest's `game` field) | `src/Arcanum.Data/Modules/ContentModule.cs` |
| Career rules (not offered per game yet) | `ICareerGame` | `src/Arcanum.Data/Career/ICareerGame.cs` |
| Questions and checking answers | Own records (`[JsonDerivedType]`), `LanternAnswer` | `src/Arcanum.Games.Example/LanternQuestions.cs` |
| Match rules | `IMatch`, `MatchResult` | `src/Arcanum.Games.Example/LanternMatch.cs` |
| View and events | Own records, sent as `GameData` | `src/Arcanum.Games.Example/LanternView.cs` |
| Computer player | Own function, from the view | `src/Arcanum.Games.Example/LanternComputer.cs` |
| Card guide and search words | `ICardGuide`, `ICardSearchLanguage`, `CardListing` | `src/Arcanum.Games.Example/LanternGuide.cs` |
| Online side | `IOnlineGame`, `IHostedMatch`, `IRemoteMatch`, `IMatchTable`, `IGameCodec`, `GameData`, `SeatQuestion<T>` | `src/Arcanum.Games.Example/LanternOnline.cs` |
| Table: what the board shows and asks | `ITableGame`, `ITable`, `IWatchedMatch`, `IWatchedRemote`, `TableView`, `TableAsk`, `TableNews` | `src/Arcanum.Games.Example/LanternTable.cs` |
| Session and board | Platform: `TableSession`, `TableOnlineSession`, `TableBoard` | `scripts/Client/TableSession.cs`, `scripts/UI/Board/TableBoard.cs` |
| Table check (tests) | `TableCheck.PlayAsync` | `src/Arcanum.Games/Table/TableCheck.cs` |
| Registration | `GameRegistry`, `GameScreens` | `scripts/Client/App.cs`, `scripts/Client/GameScreens.cs` |
| Tests | xUnit | `tests/Arcanum.Net.Tests/ExampleGameTests.cs` |

## Step by step

### Project and references

1. Make a project `src/Arcanum.Games.<Name>/` with a `.csproj` like `src/Arcanum.Games.Example/Arcanum.Games.Example.csproj`:
   target `net8.0`, `ImplicitUsings` and `Nullable` enabled, and a `ProjectReference` to `..\Arcanum.Games\Arcanum.Games.csproj`.
   The game project has no Godot reference.
2. The example also references `Arcanum.Data`, but only for the translations (`Loc`). Add that reference only if your game
   has texts to translate, as the example does.
3. Add the project to `Arcanum.sln`, reference it from `Arcanum.csproj` (the client) and from the test project that runs its
   tests (`tests/Arcanum.Net.Tests/Arcanum.Net.Tests.csproj` for the example).
4. A game with a table needs no files in `scripts/` or `scenes/`. A game with its own board (see the end of this guide) puts its
   files in `scripts/UI/<Name>/` and its scene in `scenes/<name>/`.

### Cards

A card is a record that extends `CardInfo`. `CardInfo` holds what every game has: the name, legalities, tokens and printings.
The game adds its own facts. The example's card:

```csharp
public sealed record LanternCard(string Key, LanternKind Kind, int Cost, int Power, int Guard, int Fuel) : CardInfo
{
    public override string RulesId => Key;
    public LanternEffect Effect { get; init; } = LanternEffect.None;
    // ...
}
```

- `RulesId` tells the card from every other one. It is the same in all its printings. The example uses the lower-case name with dashes.
- `Name` is `required` on `CardInfo`. Set it in the object initializer, as `LanternCards` does.
- `Printings` is empty when the game has no printings source. The example has none.
- Card text is in English, as in every game. The screens' own words are translated.

The example writes its cards in code (`LanternCards.All`), so it needs no content module. A game with many cards reads them
from its module instead. Each deck is a list of cards, here `LanternCards.Blaze` and `LanternCards.Vigil`.

Wrap each card in a `CardListing` for the deck screens. `LanternListing` returns `IsSupported` true, because the example plays
every rule of its cards.

### Questions and checking answers

Every decision a seat makes is a question. A question is a record that carries everything needed to show it and to check
the answer. It must also travel as JSON, because it is sent to a player on another device.

- Derive each question from one abstract record (`LanternQuestion`, with `Seat`). Mark the derived types with
  `[JsonDerivedType]`, so they can be written and read as one base type.
- Each question has `Check(answer)`. It returns null when the answer can be given, or the reason it can't, in English.
- Answers come from other devices, so `Check` must test everything the rules need. It must not trust the screen.
- The reasons are shown with `Loc.Said`, so the file that makes them is listed in the `ExtractTexts` tool (see below).
- `LanternAnswer` is a list of card ids here. A game with other answers writes its own answer record.

The example's `PayQuestion.Check` refuses a payment that is not enough, and one that has a card too many. The
match and the host both rely on `Check`: the match throws when an answer fails it, and the session takes only answers that pass it.

### The match

A match is an `IMatch`. It is made from the game's setup by `CreateMatch`, and `RunAsync` plays it until it ends. `Result`
is null while it is played, and `MatchResult` gives the winning seats (none: a draw).

- **Deterministic from the seed.** Every random event comes from one `Random` made from `MatchSetup.Seed`. The same setup
  and the same answers give the same match. Do not use the clock, global random numbers or the order of a dictionary.
- **Asks through one function.** The match gets every answer by one function, `ask(seat, question)`. The example's
  `LanternMatch` has two constructors: one for a match played on this device, where a person's seat answers through its
  `MatchSeat.Input` and a computer seat through `LanternComputer`, and one that takes the `ask` function from the host.
  Every decision goes through `AskAsync`, which checks the answer first.
- **Tells what happened.** The match raises an event for each change, after the change is made. The example's events are
  `LanternEvent` records. An event hides nothing, because every seat is told the same.
- **No screens.** The match knows nothing about the board. Pauses and announcements belong to the board (see below).

The base `MatchSetup` has an optional `ComputerPace`. The match awaits it before each computer decision, so a board can show
what happened first.

### The view

A view is what one seat may see. `ViewFor(seat, revealAll)` builds it. The example's `LanternView` holds the turn, the active
seat, each player's name, light, hand, deck count, discard pile and keepers, and the strike that waits for a guard.

- **Never send a hidden card.** A seat's view holds the other seat's hand as null and only its count. The deck is only a count.
  A card nobody may see is not sent at all.
- **Ids that could tell.** The example's ids are dealt at random, so they say nothing about the decks, and it sends no
  disguise. When a real id could tell a hidden card (the classic game's ids follow the deck list), use `CardAliases`
  (`src/Arcanum.Games/Online/CardAliases.cs`), as the classic codec does. Each connection then gets its own random ids.
- `revealAll` is for watching a match and for tests. A board never uses it for a player's seat.

### The computer player

The computer answers a question from a view and nothing else. `LanternComputer.Answer(view, question)` gets the view of its
own seat and the question. It can't read the match, so it can't cheat. Because it only reads the view, the same seed and the
same answers give the same match.

- The computer can also run on the host. There, the host passes `LanternComputer.Answer(_match.ViewFor(seat), question)`.
- Keep a search small. The example's `Best` looks at no more than 12 options (4096 sets), so the time stays short.
- The example ignores `MatchSeat.ComputerLevel`. A game that uses levels reads them in its own computer.

### The card guide

The deck screens filter, sort, pile and count a game's cards through `ICardGuide`. The guide gives everything in the player's
language, so ask for each text again rather than keep it.

- `Search` (`ICardSearchLanguage`): the game's own keywords (`Keyword`), `is:` values (`Is`, `LacksData`), the numbers for
  `<`, `>` and the like (`Numbers`), the orders for `order:` (`Orders`) and the rarities (`Rarities`). The example's
  `LanternSearch` has `t:`, `o:` and its four numbers (cost, power, guard, fuel). Build the terms with `CardTerm`
  (`Number`, `Text`, `Is`, `All`, `Any`, `Not`) and report a bad value with `SearchTermException`.
- `Facets`: the filters beside the search, each a `CardFacet` with its `CardOption`s and a `FacetLook`.
- `Sorts`: each a `CardSort` with the search terms it stands for. The first one is chosen at start.
- `Groupings`: the piles, each a `CardGrouping` whose `GroupOf` returns a `CardGroup` (a stable `Id`, a `Title`, an `Order`).
  `GroupOf` gets null for a card it doesn't know, and must still return a pile.
- `Cost`: the number a pile is sorted by.
- `ColorOf`: the frame color of a card, a `CardColor`.
- `Glance`: a deck at a glance (a `DeckGlance`, with `ChartColumn`s).
- `Panels`: the statistics, each a `DeckPanel` (`ColumnsPanel`, `PairsPanel` or `BarsPanel`).

The deck screens still read the classic game's guide only (see the end of this guide). A game's guide is tested in its own
tests until they do.

### The online side

A game is played online when its `IGameDefinition.Online` is not null. Its `IOnlineGame` has three parts:

- `Codec` (`IGameCodec`) writes and reads the game's own data as `GameData`. The platform carries it without reading it.
  The example's codec is JSON with `System.Text.Json`. The host's codec uses real ids and keeps the record of answers.
- `Host(setup, table)` makes the `IHostedMatch` the host runs. Every seat asks through `IMatchTable.AskAsync` with a
  `SeatQuestion<T>`: the question written for the connection (`Question`), the check of an answer (`Check`), and the
  computer's decision (`Computer`). The example's `LanternOnline` makes its `LanternMatch` with the table as its `ask`
  function. `Happened` on the match goes to `table.Happened`, written for each seat.
- `Join()` makes the `IRemoteMatch` on a player's device. `Welcome` gets the seat and a `send` for the game's own messages.
  `View` and `Happened` get what the host sends, and `AnswerAsync` answers each question. After a lost connection a new
  one starts empty, and the host sends the view and the open question again. The example's `LanternRemote` keeps the view
  and raises `ViewChanged`.

`IHostedMatch.Connect(seat)` gives a connection its codec. `ViewFor(seat, codec)` writes what the seat sees. `Receive`
reads a message of the game's own from a player. The example has no settings of its own, so `Receive` does nothing.

The platform does the rest: greetings, seats, the grace period, the time limit for a decision, refused answers, and replaying
the record. A game does not write any of that.

### The table

A table game describes its table, and the platform draws it. The platform's `TableBoard` is the board of every such game:
it shows the table, takes the clicks, runs the session (on this device, online, and with take back) and draws the card
pictures of the deck screens. The game writes no session, no board and no faces. Its `ITableGame.Table(content)` gives the
`ITable` for the content loaded. The example's table is `LanternTable`.

**What the table does.** `ITable` has these members:

| Member | What it is for |
|--------|----------------|
| `Describe(TableMoment)` | The table as one seat sees it: a `TableView`. The moment has the seat, the question (null: none) and the picks so far. |
| `Tell(happened, view, seat)` | What a seat is told of one event, as a `TableNews`; null when it needs no telling. |
| `Takes(question, answer)` | Whether these numbers answer the question. The session checks each answer with it. |
| `Input(answer)` | A person's `MatchSeat.Input`: wraps the function the match awaits for an answer. |
| `Computer(view, question)` | The answer of the computer. Test runs with `ARCANUM_AUTOPLAY=1` use it for the person too. |
| `Settled(view, question, settled)` | The answer of a question that needn't be asked, because it has only one, or the person settled it before with a button's `Settles`. Null (the default): ask it. |
| `IsPart(question)` | Whether a question is only part of a decision, such as paying for a card. Taking back goes over it. Default false. |
| `Listed(card, set, number)` | A card as the deck screens draw it. `set` picks the printing asked for; null is the usual one. |
| `Art` | Where a card's illustration sits in its picture, as fractions (`TableArt`). |
| `PicturesSayAll` | True when the card pictures already carry all their words, so the large view doesn't write them again. Default false. |

**The match.** The match of a table game is an `IWatchedMatch`: an `IMatch` with `Seen(seat)` (the match as a seat may
see it) and `Watch(told)` (everything that happens from now on goes to `told`). A remote seat of an online match is an
`IWatchedRemote`: `Seen` is null until the first view, `ViewChanged` is raised when the view changes, and `Follow(told, answer)`
says who is told what happens and who answers the questions from now on (nulls: nobody). The example's `LanternMatch`
and `LanternRemote` do this.

**What a view shows.** `TableView` holds what a seat's board shows. It has no sizes, pixels or colors of the board.

- The turn: `Turn` (1 is the first), `TurnName` (what the turn is called instead of "Turn" and its number, such as "Round 3";
  empty: "Turn" and the number), `Active` (the seat whose turn it is, -1 for nobody), `Moment` (the part of the turn),
  `Note` (a line beside it), `Ending` and `Winners` (null while it is played; the seats that won, none for a draw).
- `Sides`: one `TableSide` for each player, with `Name`, the big number `Score` and what it is (`ScoreName`), `Counters`
  (a line each) and `Zones`. The board draws two players, one half each. With `Lanes`, the players are in a left column instead.
- `Zones`: a `TableZone` with an `Id` (unique for the player), `Title`, `Heading`, `Cards` (or only a `Count` when the cards
  are hidden) and `Gathers` (equal tokens drawn as one with how many). Its `Place` (`TablePlace`) says where it goes:
  - `Piles`: a pile beside the player's name, with its top card seen. Four fit.
  - `Front`: the row of cards in play. With `Lanes`, small cards beside the piles (four fit).
  - `Hand`: the hand. Without cards to show, its backs.
  - `Aside`: only a button with how many there are, which opens them.
- `Middle`: the `TableGroup`s between the players, from left to right: an attack, and what stands against it (`Against`).
  `Active` makes one bigger.
- `Shared`: the `TableCard`s in play that are nobody's or everybody's. The board draws them over the line between the two
  players, at its left end, and `Middle` begins after them. A card there must not also be in a player's zone.
- `Lanes`: the places the players fight over, a `TableLane` each (three fit). Each has a `Card` (the place itself, drawn in
  the middle of its lane), a `Name`, `Lines` (a line each, such as "Power: you 3, them 2"), `Holder` (the seat that has it
  now: the lane takes that seat's color; -1 for nobody) and `Sides`, one list for each seat with its cards on the lane, from
  the middle outwards. A table with lanes is laid out around them: the seat's own cards on the left of each lane, the
  opponent's on the right, the players in a left column and the hand along the bottom. Such a table has no
  `Middle` and no `Shared`.
- `Stack`: the `TableItem`s that wait to resolve. The last one is on top.
- `Arrows`: a `TableArrow` from one `TableSpot` to another. A spot is a card by its id (`TableSpot.Of`) or a player by seat
  (`TableSpot.Player`). Its `Kind` is `TableArrowKind.Attack` or `Target`.
- `Ask`: what this seat is asked (a `TableAsk`), or null.

A `TableCard` is what each card looks like: its `Id` (the answers name cards by it; `TableCard.Unknown` for a card no one
may tell apart), `Name`, `FaceUp`, `Picture` (the picture's name: `id:` and a printing's id, or `file:` and the whole path of a picture
file in the module's folder; null for the frame alone), `Foil`, `Cost` (`TableSymbol`s),
`Frame` (the frame's color, for a card drawn without a picture), `TypeLine`, `Rules`, `Printed`, `Number` (the number that
counts now, as a `TableNumber`; its `Life` is a second number after an attack, drawn as "2 / 3"),
`Caption`, `Counters`, `Marks`, `Attacking`, `AlsoIds` (other ids that mean the card) and `OtherFace`.

**What a question shows.** `TableAsk` is the panel of a question:

- `Title` and `Text`. With `About` (a `TableAbout`: what waits on the stack, when the question is whether to answer it),
  the panel says that instead.
- `Cards`: each a `TableChoice` with `Caption` and `Uses`. A `TableUse` is a play or an ability with its `Text`, `Cost` and
  `Answer`. A card with no uses is picked. With `Min` and `Max` of exactly one, clicking the card answers.
- `Options` (a list of `TableOption`), `Names` (a long list to search in, the likeliest first) and `Amount` (a `TableAmount`
  with `Min`, `Max` and `Start`).
- `Buttons`: each a `TableButton` with its `Answer` (null: the picked cards), `Primary` (gold, and the space bar gives it),
  `Enabled` and `Settles`.
- `Lanes`: each a `TableLaneChoice` with the `Lane` (its index in the view's `Lanes`) and its `Answer`. Clicking a lane answers.
- `Ordered` (the order of the picks is written over the cards), `Look` (the cards are only to be looked at) and
  `StartsOnCards` (with a controller, the focus starts on the cards).

An answer is a list of numbers. Their meaning is the game's: card ids, an option's number, an amount.

**What happens.** `Tell` returns a `TableNews` for an event, or null. Each part is told where it belongs; a part left out
isn't told:

- `TurnOf`: a turn began, by seat. The board says it.
- `Line`: the log's line. It gets a function that writes each card's name, which the log makes a link of it.
- `Said`: what is said over the board while the match waits.
- `Card` and `Aims` (with `AimKind`): the card shown with the news, and what it is aimed at.
- `Change` and `At`: a number that went up or down, floated over a card or player.
- `Seconds`: how long the match waits so that the change can be seen on the table.

**Rules of the table API.** The table API is in `src/Arcanum.Games/Table/` (`TableView.cs`, `TableAsk.cs`, `ITable.cs`).

- The records are filled by their properties (`new TableCard { ... }`), never by constructors. Each property has a default.
- The API only grows. Something new is a property with a default, so a table written for an older version works as before.
  `TableApi.Version` goes up with each addition.
- When a game needs something the API doesn't have, the API grows for every game. Code for one module doesn't go into the
  platform.

**Test it.** `TableCheck.PlayAsync(game, table, setup)` plays a whole match through the table, as the board does, with the
computer answering for every seat. It returns what is wrong, and an empty list when nothing is. It reports a question with no
text, an answer the table doesn't take, a pressable thing that isn't an answer, a computer answer that can't be given with
what is shown, two cards with one id, a lane that hasn't one side for each seat, a lane choice for a lane the view
doesn't have, lanes together with a `Middle` or `Shared`, and a seat that isn't told how the match ended. The example's tests are in
`tests/Arcanum.Net.Tests/ExampleGameTests.cs`.

**Handheld and readability.** The platform's board lays out the table for a monitor and a handheld screen. Check a table
game's screens in both layouts with `ARCANUM_SMALL_SCREEN=1` (see [building](building.md)). Every action a player can see
gets an announcement or a pause: the board announces `Said` and holds for `Seconds`, so the game sets them on each news
that needs one.

A table game needs no entry in `GameScreens`: `GameScreens.Of` gives every `ITableGame` without its own screens the platform's board.

### Registration

- Register the game with the registry at start, next to the classic game. The example does this in `App`'s startup
  (`GameRegistry.Register(...)`, `scripts/Client/App.cs`). A game with the same id replaces the old one.
- A game with its own board adds its scene to `GameScreens` (`scripts/Client/GameScreens.cs`), by the game's id. `BoardOf(game)`
  then gives the scene to play it on, and throws if the id has none. A table game needs no entry (see The table).
- To open the game from a menu, set any static option the board needs and call `App.Instance.GoTo(...)` with the scene.
  The example's Extras screen (`scripts/UI/Menu/Extras.cs`) has two buttons, one for each deck. They play the deck on the
  board without choosing the game. Its **Choose this game** button makes the game the program's game.
- `ARCANUM_OPEN=example` opens the game at start (`scripts/UI/Menu/MainMenu.cs`). A game needs its own entry there to be
  opened at start.

### The whole game: content, menu, decks, rooms, draft and sealed

A board is one part of a game. These steps make it a whole game: the program can play it as its game (the main menu's
**Change game**), with its own decks and deck builder, rooms online, and draft and sealed. The example does each step.

1. **Content.** Write the content as a class that extends `GameContent` (`LanternContent`). Pass it the card guide, the card
   catalog (`CardCatalog`, made from the cards and the game's `ICardSearchLanguage`) and the formats. Override `Setup(MatchOrder)`,
   which turns the platform's order (the format, the seed, the seats and their decks) into the game's setup, and `Opening(deck, format)`,
   the sample hand. `CardsOf<T>` gives each seat's cards, one for each copy. The base class checks the deck's size and copies, and
   warns about a card that is not fully supported. Override `Facts` for the lines a format shows, `ReadyDecks` for the decks the
   game comes with, and `Sections` and `Leads` for a game whose decks have leaders.
2. **Loader.** `IContentGame.Load(module, progress)` returns the content (`LanternGame`). The example's cards are in its code, so
   `NeedsModule` is false. A game whose cards come from a content module returns true: it is offered only with its module
   installed. `Hotseat` says whether people can take turns on one device.
3. **Module.** A content module names its game with the `game` field of its manifest. A manifest without the field is the classic
   game's. `ContentLoader.ModuleFor(id)` finds the module: `ARCANUM_MODULE_PATH` first, then (in the editor) a checkout next to
   the project, then the installed modules. A module of another game needs no `sources.json`.
4. **Menu and choice.** `GameRegistry.Register` makes the game known at start (`App`). `App.PlayableGames` lists the game being
   played and the other registered games that need no module or have theirs installed. The main menu's **Change game** shows when
   more than one is listed. `App.ChooseGameAsync(game)` makes the game the program's game, saves its id (`Settings.Current.Game`) and loads
   its content. The example is listed only while it is the game being played, so **Extras**, then **Choose this game**, is how it is
   chosen. A game's files go in `user://games/<id>/`; the classic game keeps `user://`. `ARCANUM_GAME=<id>` plays a game for a test run.
   A table game's screens are the platform's (see The table). A game with its own board gives a `GameScreen` in `GameScreens`:
   the board scene, `Joined` (the online seat's session) and `Face` (the card pictures of the deck lists).
5. **Decks and the deck builder.** The deck screens take the filters and piles from `App.Game.Cards` and the rules from the content
   (`App.Play`): `Formats`, `Check`, `Sections`, `Opening`, `Facts` and `Describe`. The ready decks are those of `ReadyDecks`. The
   search box shows the game's `ICardSearchLanguage.Help`.
6. **Rooms.** A game is played in rooms when its `IGameDefinition.Online` is not null. A room carries the game's id
   (`LobbySettings.Game`), and a player of another game is refused with "The host is playing a different game." The rooms of the
   play screen and of **Join game** are the chosen game's. `ARoomOfItStartsItsMatchFromTheDeckLists` runs a room through `LobbyHost`.
7. **Draft and sealed.** `IGameContent.Limited` returns an `ILimitedGame`. When it is not null, Draft and Sealed are offered on the
   play screen. Write:
   - `Format`: a `FormatRules` with `Limited = true`;
   - `Cubes`: each cube as a deck list text, with its boosters per player and its sealed boosters (`GameCube`);
   - `Pick`: the card a computer player takes from a booster; `Build`: the deck it builds from a pool, the rest in the sideboard;
     `Check`: what is wrong with a deck from a pool (`LimitedDecks.Check` has the rules every limited deck has); `Strength`: how
     strong a deck is, to settle matches between computer players;
   - the deck builder's texts and piles: `BuilderHint`, `AutoBuildHint`, `Piles` and `InShort`;
   - `FreeCards`, the cards a deck may have without a pool (none by default);
   - `Turned`, for a pool card with two sides: the name of the side it is brought on, when its player chooses the side (the deck
     list then has a "Turn over" button). Null by default, for cards with no choice.

   Boosters also come from the content module's sets that have booster definitions. A set's `limited` object has `boostersPerPlayer`,
   `sealedBoosters` and `smallTable` (`players`, `boostersPerPlayer`): at a draft table of up to `players` players, each player opens
   `smallTable.boostersPerPlayer` boosters; bigger tables open `boostersPerPlayer` (`SetDefinition.DraftBoosters`). A set's `pack` may give `images`, a list of pictures for its boosters (see [Set pack pictures](engine-map.md#set-pack-pictures)). The platform runs the event: the boosters,
   the picks, the rounds and the matches. Each game keeps its events in its own folder. `LanternLimited` is the model, and
   `ADraftOfItRunsToTheEnd` plays a whole draft.
8. **Matches of an event.** An event's match is played on the game's board. `App.PendingEvent` tells the board that it is part of
   an event, and `BoardScreen` takes it when the board opens. When the match ends, the board calls `ReportWinner(seat)` with the
   winning seat (null for a draw). The board's **Back to the event** button then returns to the event. Inside an event a new game
   is not offered, and undo is off: the platform's table board disables its undo button while `InEvent`, and Ctrl+Z does nothing
   then. A game with its own board must check `InEvent` in its `Undo()`, because Ctrl+Z also calls `Undo()`.
   In an online event, the end of a round's time is `IHostedMatch.CallTime(turn)`, with `TimeCalledAt`. The defaults do nothing,
   so a game without turns keeps them.
9. **Career.** The career is not offered with a game yet. Its rules sit behind `ICareerGame`: `Casual`, `Multiplayer`, `IsFree`,
   `IsSwappable`, `CostOf`, `ColorsOf` and `Check`. `CareerWorld` takes one, and the classic game's is `ClassicCareer`.
   `tests/Arcanum.Data.Tests/CareerTests.Game.cs` runs the career rules with an invented game.

### Texts and translation

Every text a player sees goes through `Loc`. The rule and the steps are in [localization](localization.md). In short:

- Write the text in the call: `Loc.T($"Turn {n}")`, or `Loc.N(n, one, many)` for a number, and `Loc.C` for a context.
  Do not keep a text in a variable or a `const`. Use a property (`=>`) so it is read each time.
- Use `Loc.Said` for an English text that comes from the rules or from another device, such as a refusal reason.
  List its file in `tools/ExtractTexts/Program.cs` so that its texts are found. The example's `LanternQuestions.cs` is listed.
- Card names and card text stay in English. Player names and log lines are not translated.
- Run `dotnet run --project tools/ExtractTexts`. Fill the empty entries of every `locale/*.po`. Run it again with `--check`.
- Look at each changed screen in a language, with `ARCANUM_LANGUAGE=<code>`, and in the handheld layout too.

### Tests to write

Look at `tests/Arcanum.Net.Tests/ExampleGameTests.cs` first. Its tests are the model. Each test should cover one rule.

- **Rules.** A test player (like the example's `Player`) answers each question from a function. Test each rule that can go
  wrong: a payment, a guard, a strike, a light loss to zero, an empty deck that is made again from the discard pile. Also
  test that no card is lost or made during a match.
- **Refused answers.** For each question, a wrong answer gets a reason from `Check`, and the match refuses it.
- **Same seed, same match.** A match of computer seats, played twice from the same seed, gives the same result
  (`ComputersPlayWholeMatchesTheSameWayFromTheSameSeed`).
- **Hidden cards.** A seat's view has no card of the other seat's hand.
- **The card guide.** Search, piles and counts (`ItsCardsAreSearchedPiledAndCounted`). Also check that a bad search value
  is refused.
- **Online.** Play a match through `GameHost` and `GameClient`, and check that a hand stays hidden and that a match resumes
  from its record (`ItIsPlayedOnlineAndHandsStayHidden`, `AnOnlineMatchResumesFromItsRecordAndTheComputerCanTakeASeat`).
  `tests/Arcanum.Net.Tests/OtherGameTests.cs` does the same with an invented tile game.
- **Whole game.** The content's ready decks and deck checks (`ItsContentHasReadyDecksAndChecksOthers`), a room (`ARoomOfItStartsItsMatchFromTheDeckLists`),
  and a whole draft (`ADraftOfItRunsToTheEnd`). The career rules are tested with an invented game in `tests/Arcanum.Data.Tests/CareerTests.Game.cs`.
- **Table.** `TableCheck.PlayAsync` plays whole matches through the table, and must return nothing wrong
  (`ExampleGameTests.cs`, `TheTableCheckFindsAnAnswerThatIsntOffered` checks that it finds a fault).
- **Board.** Check the board by screenshot, in the normal and the handheld layout. The board kit may not name any game's
  rules (`GenericRepositoryTests.TheBoardKitKnowsNoGame` checks it).
- **Texts.** `dotnet run --project tools/ExtractTexts -- --check` must pass.

Run the tests with `dotnet test tests/Arcanum.Net.Tests`, and build the client with `dotnet build Arcanum.csproj`.

## A game that comes in a module

A game can live in a content module instead of this checkout. Its rules and its cards are in the module's repository. The
module's zip brings the rules as a program library, which the game loads when it starts. This repository names no such game.

- **The manifest says where the library is.** `manifest.json` has a `code` field: `"code": { "file": "code/Name.dll", "api": 3 }`.
  `file` is the library, from the module's folder. `api` is the table API it was made with (`TableApi.Version`, now 3).
  A module without `code` is only content.
- **The game's id is the manifest's `game` field.** The library's game must have that `Id`, and no game of the same id may be
  registered already (`classic` and `example` are taken).
- **The library has exactly one class that implements `ITableGame`**, and the game takes that one. The class is not abstract.
  It has a public static `Instance` property, or a public constructor without parameters.
- **The player is asked first.** A library runs with everything the game can do on this device, so a module with `code` is
  installed only when the player agrees to the notice (`GameCode.Notice`). `ModuleInstaller.InstallFromZip` refuses such a zip
  unless it is told the player agreed.
- **The game refuses a library made for a newer table API.** A `code.api` above `TableApi.Version` is not loaded, and the
  game says to update it. A module whose `apiVersion` is above the game's content API is refused too.
- **Building.** The module's project (`src/Arcanum.Games.<Name>/`) references `Arcanum.Games` (and `Arcanum.Data`, for `Loc`)
  in the checkout. Its `.csproj` copies the built library into the module's `code/` folder after each build, so git
  can ignore `code/`.
- **Developing.** A Debug `dotnet build Arcanum.csproj` in the checkout builds the module projects next to it
  (`../arcanum-*/src/Arcanum.Games.*/*.csproj`), so their `code/` folders are ready when the game starts. A Release build
  doesn't. A module with a `client/` folder is compiled into the program by its props file instead (see the older way below).
- **The zip.** The module's zip must contain the built `code/` folder, built in Release: a script in the
  module that builds the project with `-c Release` and adds the library to a `git archive` of the module does it.
- **Scripts.** Read a game's own scripts with `ContentModule.ReadScripts()`, not from the folder: an installed module keeps
  them in one `scripts.zip`.
- **Texts.** `Loc` looks in the game's own catalog first, then in the module's (`Loc.Content` reads the module's texts directly).
  Run `dotnet run --project tools/ExtractTexts -- --module ../arcanum-<name>` to collect the module's texts into its
  `locale/module.pot`. It scans the module's `src/` (and `client/`, if it has one). From `src/` it takes only the `*Questions.cs`
  and `*DeckRules.cs` files, for the texts shown with `Loc.Said`.
- To test it, set `ARCANUM_GAME=<id>`, and `ARCANUM_OPEN=game` to open the program on the game, with the module's sample decks.

### The older way: a client folder

A module can still bring its own screens in a `client/` folder, which is compiled into the program by `client/Client.props`.
Use it only for a board the table API can't describe. It works only in builds made with the module's repository next to the
checkout: a published build doesn't contain it. The props file adds a `ProjectReference` to the module's rules project, and
`Arcanum.csproj` imports every `../arcanum-*/client/Client.props`. The Debug build above leaves such a module out.

- A client file's name must differ from the name of a Godot class.
- A client class implements `IBroughtGame`: `Game` (the `IPlayableGame`) and `Screen` (a `GameScreen`). It is not abstract.
  `GameScreens.RegisterBrought()` finds these classes at start. It registers the game and its screen.
- The screen's board is `BroughtBoard.Scene`. `BroughtBoard` adds the board that the screen's `Make` returns, for the
  program's game (`App.Game`). The board is a `BoardScreen`.
- The board can change how a card preview is shown. `BoardScreen` has two virtual members for this: `PreviewPlace(CardNode)`
  sets where the preview goes, and `WritesCardText` (true by default) says whether the board writes a card's text beside it.

## How to try it

- Open **Extras**, then the **Example game** card. Choose **Play the Blaze deck** or **Play the Vigil deck**.
- **Extras**, then **Choose this game**, makes the example the program's game. Then the main menu has its decks, the play
  screen its rooms, draft and sealed, and **Change game** goes back to the classic game.
- `ARCANUM_GAME=example` starts the program with the example as its game.
- `ARCANUM_OPEN=example` opens the game at start, with the Blaze deck.
- `ARCANUM_SEED=<n>` makes the first match reproducible. It works with `ARCANUM_OPEN=example`.
- `ARCANUM_AUTOPLAY=1` makes the computer answer for the person too, for test runs.
- `ARCANUM_DECKS=<name>,<name>` plays the named decks of the content, or deck files. On the table board, `ARCANUM_GAME`,
  `ARCANUM_OPEN=example`, `ARCANUM_SEED`, `ARCANUM_AUTOPLAY` and `ARCANUM_DECKS` all work.
- `ARCANUM_SMALL_SCREEN=1` draws the handheld layout on a computer.
- Undo is Ctrl+Z, or the undo button in the corner.

The other environment variables are in [building](building.md).

## What isn't per game yet

- The career: its screens (`scripts/UI/Career/`), `CareerService`, the save folder and cloud file, and the career server
  (`server/Arcanum.CareerService`). The career is offered with the classic game only.
- The sandbox (in **Extras**, and the play screen's sandbox switch), the career deck desk (`scripts/UI/Career/DeckDesk.cs`),
  and the Commander and deck suggestions of the deck builder (`CanSuggest` in `scripts/UI/Menu/DeckBuilder.Search.cs`).
  These are the classic game's.
