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
- its board: a session (`IMatchSession`), a board scene (`BoardScreen`) and its card faces;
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
| Session for the board | `IMatchSession` | `scripts/UI/Example/LanternSession.cs` |
| Card faces | `CardFace` (board kit) | `scripts/UI/Example/LanternFaces.cs` |
| Board | `BoardScreen` | `scripts/UI/Example/LanternBoard.cs`, `scenes/example/LanternBoard.tscn` |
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
4. Put the client's files in `scripts/UI/<Name>/` and the board scene in `scenes/<name>/`.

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

The example's setup has an optional `ComputerPace`. The match awaits it before each computer decision, so a board can show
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

### The session

The board needs an `IMatchSession`. It is the seat's screen-side match: it starts the match, answers the questions the
person is asked, and takes decisions back when the game allows it. The example's `LanternSession` does this.

- It implements `ILanternPlayer` for the person's seat (`MatchSeat.Input`), and it runs a local match against the computer.
  The match waits in `AnswerAsync` until the board answers. `Question` holds the question on screen.
- `Answer(answer)` takes an answer only if `Check` accepts it. The answer is kept in a list.
- **Undo replays from the seed.** The session makes a new match from the same setup and gives it the kept answers at once.
  It removes the last answer. When that answer is a payment, the play it paid for goes with it. Events of a match that
  was taken back are dropped.
- `Presentation` is set by the board. The session awaits it before it shows a question or makes a computer decision.
- `Changed` tells the board to redraw. `Failed` reports an exception. `Leave` ends the match when the board closes.

### Faces and the board

**Faces.** `LanternFaces.Of(seen, inPlay, tired)` turns a card into a `CardFace` (id, name, cost pips, text frame,
stat and marks). `LanternFaces.Hidden(id)` makes a face-down card. The example has no pictures, so its text frame is its face.
A game with pictures sets `CardFace.ImageKey`.

**The board.** `LanternBoard : BoardScreen` is the scene's root (`scenes/example/LanternBoard.tscn`). It does this:

- In `_Ready`, it sets the layout to the full rectangle, builds its table, and then calls the base class's parts:
  `BuildAnnouncer`, `BuildCorner`, `BuildActionPanelFrame` (the question panel), `BuildLog`, `BuildPreview`,
  `BuildGameOver` and `BuildMenu`. Then it calls `UpdateLogBadge` and starts a match with `Begin(seed)`.
  Build only the parts the game wants.
- It overrides `Match` (the session), `Refresh()` and `NewGame()`. It overrides `Undo()` to call the session, and
  `OpenPanel` for a panel open over the table (the example's discard pile viewer, a `CardsViewer`).
- `Refresh()` draws the table from `_session.View` and the open question. It places each card where the view says it is,
  by the card's id, so a card already on the table slides to its new place. It also calls `DrawQuestion`, and `ShowGameOver`
  when the view has a winner. Call it from the session's `Changed` event and when the screen is resized.
- `DrawQuestion` writes the step title and prompt, adds one `AddButton` per answer (the primary one is gold) and calls
  `PlaceActionPanel`. It shows the question's panel with `ShowPanelTab` and offers the focus with `PadFocus.Offer`. An answer
  goes to the session, and the panel is hidden until the next question.
- `OnHappened` writes each event to the log with `Log`, and redraws. It queues an announcement with
  `_announcer.Enqueue(new Announcer.Announcement(...))` for what the computer does and for chance events. It floats light
  changes with `FloatChange` and holds the game for a moment with `Hold`. The log's lines are in English and are not translated.
- The board does not wait itself. The session awaits its `Presentation`, which the board sets to `PresentationAsync`. That
  completes when the announcements and holds are over. This is how the game pauses for each opponent action.

**Board readability.** Any new action a player can see gets an announcement or a pause (`Announcer`, `PresentationAsync`).
Check each changed screen by screenshot.

**Handheld.** The board draws with fractions of its own size, so one layout serves a monitor and a handheld screen. The
compact board follows `Settings.CompactBoard`: the board view setting, or automatic on a small screen. The example reads it
in `Refresh` and checks it twice a second in `_Process`, so a change takes effect while the game runs. On the compact board
the question panel stands on the bottom edge. The example doesn't override `SideColumn`, so the tab that brings a put-away panel back
stands in the bottom right corner. The base class releases the focus of a card or button clicked with the mouse, so Space
still gives the question's default answer. Test the layout with `ARCANUM_SMALL_SCREEN=1` (see [building](building.md)).

Use `CardNode` for a card on the table, `ZonePile` for a deck or discard pile, `TableMat` for a player's side, and
`CardsViewer` for a list of cards. Mark a card as playable or selected with `CardNode.SetHighlight(CardHighlight...)`, and
write a number over it with `SetCaption`. `ArrowLayer.Arrow` draws a line from one card or pile to another.

### Registration

- Register the game with the registry at start, next to the classic game. The example does this in `App`'s startup
  (`GameRegistry.Register(...)`, `scripts/Client/App.cs`). A game with the same id replaces the old one.
- Add its board scene to `GameScreens` (`scripts/Client/GameScreens.cs`), by the game's id. `BoardOf(game)` then gives the scene
  to play it on, and throws if the id has none.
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
   Its screens go in `GameScreens`: a `GameScreen` with the board scene, `Joined` (the online seat's session) and `Face` (the card
   pictures of the deck lists).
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
   - `FreeCards`, the cards a deck may have without a pool (none by default).

   Boosters also come from the content module's sets that have booster definitions. The platform runs the event: the boosters,
   the picks, the rounds and the matches. Each game keeps its events in its own folder. `LanternLimited` is the model, and
   `ADraftOfItRunsToTheEnd` plays a whole draft.
8. **Matches of an event.** An event's match is played on the game's board. `App.PendingEvent` tells the board that it is part of
   an event, and `BoardScreen` takes it when the board opens. When the match ends, the board calls `ReportWinner(seat)` with the
   winning seat (null for a draw). The board's **Back to the event** button then returns to the event. Inside an event a new game
   is not offered, and undo is off: the example's board disables its undo button while `InEvent`. Ctrl+Z also calls `Undo()`, so
   a board's `Undo()` must check `InEvent` too, as the example's does.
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
- **Board.** Check the board by screenshot, in the normal and the handheld layout. The board kit may not name any game's
  rules (`GenericRepositoryTests.TheBoardKitKnowsNoGame` checks it).
- **Texts.** `dotnet run --project tools/ExtractTexts -- --check` must pass.

Run the tests with `dotnet test tests/Arcanum.Net.Tests`, and build the client with `dotnet build Arcanum.csproj`.

## A game that comes in a module

A game can live in a content module instead of this checkout. Its rules, its cards and its client screens are then in
the module's repository, and the program compiles them in when that repository sits next to this checkout. This
repository names no such game.

- The module's `client/Client.props` adds a `ProjectReference` to the module's rules project, and compiles the module's
  `client/*.cs` into the program. `Arcanum.csproj` imports every `../arcanum-*/client/Client.props`. A published build
  contains the module's game only when its repository is there at build time.
- A client file's name must differ from the name of a Godot class. The props file keeps the files apart from the project's scripts.
- A client class implements `IBroughtGame`: `Game` (the `IPlayableGame`) and `Screen` (a `GameScreen`). It is not abstract.
  `GameScreens.RegisterBrought()` finds these classes at start, when `App` starts. It registers the game and its screen.
- The screen's board is `BroughtBoard.Scene`. `BroughtBoard` adds the board that the screen's `Make` returns, for the
  program's game (`App.Game`). The module's board class is a `BoardScreen`, as the example's is.
- Texts: `Loc` looks in the game's own catalog first, then in the module's (`Loc.Content` reads the module's texts directly).
  Run `dotnet run --project tools/ExtractTexts -- --module ../arcanum-<name>` to collect the module's texts into its
  `locale/module.pot`. It scans the module's `client/` and `src/`. From `src/` it takes only the `*Questions.cs` and
  `*DeckRules.cs` files, for the texts shown with `Loc.Said`.
- The board can change how a card preview is shown. `BoardScreen` has two virtual members for this: `PreviewPlace(CardNode)`
  sets where the preview goes, and `WritesCardText` (true by default) says whether the board writes a card's text beside it.
  A module's board overrides them when it keeps something on that side, or when it has no card text to write.
- To test it, set `ARCANUM_GAME=<id>` and `ARCANUM_OPEN=game`. That opens the program on the game, with the module's sample decks.

## How to try it

- Open **Extras**, then the **Example game** card. Choose **Play the Blaze deck** or **Play the Vigil deck**.
- **Extras**, then **Choose this game**, makes the example the program's game. Then the main menu has its decks, the play
  screen its rooms, draft and sealed, and **Change game** goes back to the classic game.
- `ARCANUM_GAME=example` starts the program with the example as its game.
- `ARCANUM_OPEN=example` opens the game at start, with the Blaze deck.
- `ARCANUM_SEED=<n>` makes the first match reproducible. It works with `ARCANUM_OPEN=example`.
- `ARCANUM_AUTOPLAY=1` makes the computer answer for the person too, for test runs.
- `ARCANUM_SMALL_SCREEN=1` draws the handheld layout on a computer.
- Undo is Ctrl+Z, or the undo button in the corner.

The other environment variables are in [building](building.md).

## What isn't per game yet

- The career: its screens (`scripts/UI/Career/`), `CareerService`, the save folder and cloud file, and the career server
  (`server/Arcanum.CareerService`). The career is offered with the classic game only.
- The sandbox (in **Extras**, and the play screen's sandbox switch), the career deck desk (`scripts/UI/Career/DeckDesk.cs`),
  and the Commander and deck suggestions of the deck builder (`CanSuggest` in `scripts/UI/Menu/DeckBuilder.Search.cs`).
  These are the classic game's.
