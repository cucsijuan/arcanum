# Store page (itch.io)

What to set on the itch.io page. Uploads are made by `tools/itch_push.sh` (run by `tools/release.sh` when
`ITCH_TARGET` is set and butler is installed). Only the game goes there: never a content module, card data or card
images, in the uploads, the description or the screenshots.

## Settings

| Field | Value |
|-------|-------|
| Title | Arcanum |
| Short description | A free, open-source tabletop card game engine: play against bots or online. |
| Classification | Games |
| Kind of project | Downloadable |
| Release status | In development |
| Pricing | No payments (the game is free and non-commercial: no paid downloads, no donations) |
| Uploads | channels `linux` and `windows`, pushed by butler (set the platform of each once, after the first push) |
| Genre | Card Game |
| Tags | card-game, deckbuilding, open-source, multiplayer, godot, tabletop, singleplayer, turn-based |
| Links | Source code (the repository), Releases (the repository's releases page) |
| Community | Comments |
| Visibility | Draft until the page is checked, then Public |
| Cover image | `cover.png` (630x500) |
| Screenshots | `screenshots/` (the game's own art only); shots with a module's cards are kept out of the repository, taken with `ARCANUM_BLUR_ART=1` (card art blurred) |

## Description

Arcanum is a free, open-source client for tabletop card games, built with Godot. I wanted something that plays like
the digital clients do: phases move along on their own, costs get paid for you, combat damage just happens, and the
board stays clean enough that you can tell what's going on at a glance.

**One thing to know up front:** Arcanum is just the rules engine. All the content comes from a module, which is made
and shared separately from the game. Out of the box you get a handful of generic demo cards so you can try it. When
you want more, install a content module from its zip file. The game offers to do it the first time you open it, or
you can find it later under Extras > Install module from zip.

Where do you get a module? The project page lists the ones you can download:
https://github.com/cucsijuan/arcanum#content-modules

What you can do:

- Play against the computer, or online with friends
- Build decks, and play draft and sealed events if your module has them
- Start a career, if your module comes with one
- Add game modes, plugins that bring extra rules to a game
- Play with a mouse or a controller; there's a layout for small screens too

Arcanum is free software under the GNU Affero General Public License v3.0 or later. The source code, the docs and
every release are here: https://github.com/cucsijuan/arcanum

It's still in development, so if something breaks or feels off, leave a comment and let me know.

**A quick note:** Arcanum is an unofficial, non-commercial fan project. It isn't affiliated with, endorsed or
sponsored by any game publisher. Card names, rules text and card images belong to their owners. This project doesn't
distribute card images, and it isn't for sale.

## Install

Download the zip for your system, unzip it anywhere and run Arcanum (Arcanum.exe on Windows, Arcanum.x86_64 on Linux).
Installed with the itch app, the app keeps the game up to date; downloaded by hand, the game offers its own updates.
