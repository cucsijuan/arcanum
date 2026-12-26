# Arcanum

A free, open-source tabletop card game client built with Godot 4 (C#) for Windows, Linux, macOS, Android and iOS.
Rules automation in the style of digital card game clients (automatic phase passing, auto-pay, automatic combat damage)
with a clean, modern board.

## Content modules
Arcanum is a rules engine and client; it ships no card content. Card data sources, card ability scripts,
formats and sample decks come from a content module installed at runtime (see `docs/card-scripts.md`). Without a module the game says so at start and can install one from a zip file.
A module names the game it is for in its manifest's `game` field (`classic` when there is none). A game can also be
the program's game, with its own decks, rooms, draft and sealed (see [docs/making-a-game.md](docs/making-a-game.md)).

### Available modules
- [arcanum-classic](https://github.com/cucsijuan/arcanum-classic): download `arcanum-classic-vX.Y.Z.zip` from its [latest release](https://github.com/cucsijuan/arcanum-classic/releases/latest), then install it from the game: it offers to at the first start, or use **Extras → Install module from zip…**.
- [arcanum-fab](https://github.com/cucsijuan/arcanum-fab): another card game with its own rules, cards, boosters, ready decks and table (its page says which one; an unofficial fan project). Download `arcanum-fab-X.Y.Z.zip` from its [releases](https://github.com/cucsijuan/arcanum-fab/releases) and install it with **Extras → Install module from zip…**. It needs Arcanum 0.74.0 or later.

## Game modes
Game modes are Lua plugins that add rules to a game and are shared with the players of online games. See
[docs/game-modes.md](docs/game-modes.md).

## Status
Early development. See [docs/roadmap.md](docs/roadmap.md) for milestones and what comes next.

## Layout
| Path | What |
|------|------|
| `src/Arcanum.Engine` | Rules engine. Pure .NET 8, no Godot dependency, deterministic. |
| `src/Arcanum.Cards` | Generic cards for tests and the offline demo. |
| `src/Arcanum.Data` | Content modules, card data import, card scripts, deck lists, the game content contract (`Play/`: `IContentGame`, `IGameContent`, `ILimitedGame`) and the career's rules contract (`Career/ICareerGame`). |
| `src/Arcanum.Games` | The contract a card game fulfils so the platform can play it and show its cards (`IGameDefinition`, `MatchSetup`, `IMatch`, `GameRegistry`; `Cards/`: `CardInfo`, `CardListing`, `ICardGuide`, `ICardSearchLanguage`; `Online/`: `IOnlineGame`, `GameData`). No rules. |
| `src/Arcanum.Games.Classic` | The current engine behind that contract (`ClassicGame`, id `classic`): its matches, computer seats, search recording and its online side (`Online/`). |
| `src/Arcanum.Games.Example` | An example game on the same contract (Lantern Duel, id `example`), with its own rules. The guide to writing a game is [docs/making-a-game.md](docs/making-a-game.md). |
| `docs/` | Card script format and other documentation. |
| `tests/` | xUnit tests (`dotnet test`). |
| project root | Godot project (`project.godot`, `Arcanum.csproj`). |

## Building
- .NET SDK 8
- Godot 4.7 **.NET (mono)** build
- `dotnet test` runs the engine tests; open the folder in Godot .NET to run the client.

## License
Code is licensed under the **GNU Affero General Public License v3.0 or later** (see `LICENSE`).
Anyone distributing modified versions, or running them as a network service, must make their source available
under the same license. Plugins that run inside Arcanum are considered part of the combined work.

As an additional permission under section 7 of the license (see `LICENSE-EXCEPTION`), builds may be linked with the
Epic Online Services SDK, which online lobbies and relayed connections use; the SDK itself is not part of this
repository and keeps its own license.

## Fonts
Interface fonts in `fonts/` are licensed under the SIL Open Font License 1.1 (each folder carries its `OFL.txt`):
LT Museum (LyonsType), Alegreya Sans (The Alegreya Sans Project Authors), Ortica (Google Inc., Florian Karsten) and
Pixelify Sans (The Pixelify Sans Project Authors).

## Disclaimer
Arcanum is unofficial, non-commercial fan software. It is not affiliated with, endorsed or sponsored by any game
publisher. Card names, rules text and card images belong to their respective owners; this project does not
distribute card images and is not sold. Card data and images are fetched from public sources at runtime.

Privacy: see [docs/privacy.md](docs/privacy.md).
