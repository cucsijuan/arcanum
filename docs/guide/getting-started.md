# Getting started

Arcanum is a free, open-source tabletop card game. You play games against the computer, against other players
online, or with friends on one device. The game handles the routine parts for you: it passes priority when you
have nothing to do, pays mana for you (unless you ask to choose), and deals combat damage.

Arcanum ships no card content. To play with real cards you also need a content module (see below).

## Install the game

Download the game from the project's releases page on GitHub. Each release has two zips:

- `Arcanum-vX.Y.Z-linux.zip` for Linux
- `Arcanum-vX.Y.Z-windows.zip` for Windows

Unzip the file into a folder of your choice and start the game from that folder.

The game checks for a newer version when it starts (see [Settings](settings.md)). If it can't update itself, it
opens the release page for you. A copy installed with the itch app is updated by that app, not by the game.

## Install a content module

The content module holds the card data, the card rules, the formats, the sample decks and the career's store.
Without one, the game runs with a small set of generic demo cards, and Draft, Sealed and Career are not available.
At start, with no module installed and no zip next to the game, a **No content module** dialog says so. **Play the demo**
goes on with the demo cards; **Install from a zip…** installs the zip you choose at once, so no restart is needed.

To install a module:

1. Download a module's zip from its releases page (the modules you can get are listed in the README's [Available modules](https://github.com/cucsijuan/arcanum#available-modules)).
2. In the game, open **Extras** from the main menu.
3. Click **Install module from zip…** and choose the zip.
4. Restart the game when it asks.

The module is installed into the game's data folder. Later module updates are offered at start, like game updates, when
the module says where its releases are (its `updates` field).

A module zip in the game's folder (on a console, the game's folder on its memory card) is found when the game starts.
If it holds a module that is not installed, or a newer version than the installed one, the game asks whether to install
it (**Install** or **Don't install**). A version you don't install is not asked again; a newer one is.

A module zip from a release brings its card data already made, so the first start has nothing to download for it. The
cards are ready a few seconds after the install, and the game saves them for the next starts in the background. Card
images are downloaded as they are needed. A module without card data in its zip downloads it on the first start (a few
minutes, shown as "Downloading card data… %"), and that needs a connection.

**Extras** also has **Download card data again**, which fetches the card data on the next start, and the module's
name, version and license.

## First start

The first time you start the game, a **Welcome to Arcanum** dialog asks for your name. Other players see this name
online, and the first seat on this device uses it. You can change it later in [Settings](settings.md).
The dialog waits until the questions about a module (see above) are answered.

## The main menu

Use the mouse, or the arrow keys and Enter. Esc goes back from a submenu.

| Item | What it is |
|------|------------|
| **Play** | Start a game against the computer, on one device, or online (open a room others join): constructed formats, Commander, Draft or Sealed. See [Playing](playing.md) and [Limited](limited.md). |
| **Career** | Your life as a card player: daily matches, boosters, a collection and a store. See [Career](career.md). |
| **Join game** | Join someone's room with an invite code or an address, or from the open rooms. See [Online](online.md). |
| **Decks** | Build, import and export decks. See [Decks](decks.md). |
| **Settings** | Gameplay, appearance, audio and video. See [Settings](settings.md). |
| **Extras** | Sandbox (a prepared board for trying rules), card data and the module, and the about page. |
| **Quit** | Closes the game. Not shown on mobile. |

If you left an online game that has not finished, the menu asks whether you want to get back into it.

## Where to next

- [Playing](playing.md) explains the board and the controls.
- [Decks](decks.md) explains the deck builder.
- [Limited](limited.md) explains draft and sealed events.
- [Online](online.md) explains playing with other people.
- [Career](career.md) explains career mode.
- [Settings](settings.md) explains the options.
- The [guide index](README.md) lists every page.
