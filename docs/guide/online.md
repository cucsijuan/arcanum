# Online

You can play with other people in two ways:

- On your local network, with no account needed. Other players find your lobby in the list, or join with its invite
  code or address.
- Over the internet. This needs a Discord or Google sign-in. Your online name and identity then follow your account to any
  computer you sign in on.

Every player needs the same game version and the same content module.

## Sign in for the internet

The first time you go online over the internet, the game asks:

- **Sign in with Discord** opens your browser to Discord. Allow the game there and it returns to Arcanum. On a system
  without a browser, the game shows a code instead: open the page it names on a phone or computer, type the code and
  sign in with Discord there. The game continues by itself.
- **Sign in with Google** works the same way. On a computer, the browser opens a Google sign-in page with the code
  already filled in. On a console, the game shows a code and a QR code instead, for a phone or computer.
- **Local network only** skips the sign-in. You can still host and join on your own network.

You can sign in or out later in **Settings**, under **Gameplay**, in the **Online** section, in the **Google account**
and **Discord account** rows. The game only learns your account id and name, never your Google email.

You can sign in with both. Use **Link** to attach the other account to your player, so either one reaches the same
player. **Unlink** removes an account again. The last account on a player can't be unlinked. An account that already has
its own player can't be merged into yours. You can play as that player instead, after a restart.

If the Discord app is open on this computer, your Discord profile can also show what you are doing in Arcanum, such as
the game's format or event, its turn and your life total, or the career screen you are on. This needs no sign-in. Turn it off with **Show activity on Discord**, in the same
**Online** section of the settings.

## Host a game

From the main menu, choose **Play**, then **Online** in the switch at the top. Choose the format on the left: a
constructed format, a variant, or a draft or sealed event. The middle holds the seats, each with its deck. The right
panel has the room's settings:

- **Players**: the number of seats. For a draft or sealed event, the **Table** size and **Matches** (best of one or
  three), and the **Boosters** source.
- **Port**: under **Advanced**. The port the game listens on. The default is 47013. Change it only if it is in use.

Click **Open room** (the **+** button on a controller). The room then opens on the online screen, with:

- The **invite code**, in the form `ABC-DEF`, with a **Copy** button. Give it to the players who should join.
- The addresses to give to players on other networks, each with a **Copy** button.
- The seats. Each seat shows a player or a free seat. A free seat can be given to the computer with **Put the computer
  here** (or **Computer**). **Free seat** removes whoever sits there.
- **Fill with the computer** gives the computer every seat nobody took.
- **Start game** (or **Start event**) starts it. **Close room** asks first and sends everyone in the room away.

The room is listed among the open rooms of the network or service it was opened on.

For a game on another network, the host's router must let the players in. The game tries this on its own (UPnP). If it
fails, forward the port yourself. A firewall on the host's computer must also allow the port.

## Join a game

Choose **Join game** on the main menu. The page has three ways in:

- **With a code**: type the code the host gave you and click **JOIN**.
- **With an address**: type the host's address and click **Join**. Use the host's local address on the same network.
- **Open rooms**: click **Refresh** to list the rooms that are open. The table shows the host, the game, the format,
  the players and whether the room is on the local network or the internet. Pick one and click **Join**. The list shows
  only rooms with the same game version and content module and with free seats.

To join another room, close the one you host first. Choose the deck you bring. Only decks legal in the room's format are
offered. In a draft or sealed event, you build your deck from the boosters you open in the event. In the room you have
joined, **Change deck** picks another deck and **Leave** leaves the room.

## Events

Hosting a draft or a sealed event works the same way. Players take their seats in the lobby, then draft or open their
boosters. The event itself is the same as in [Limited](limited.md).

Career events are not played online yet. The career screen says so. See [Career](career.md).

## Time limits

In **Settings**, under **Gameplay**, in the **Online** section, the **Time per decision** setting sets how long each
player has for a decision in a game you host: no limit, 30 seconds, 1 minute, 2 minutes or 5 minutes. When the time is
up, the computer makes the decision for that player. The player can keep playing afterwards. Passing with your own
stops never counts against the time.

## If someone disconnects

A player who loses the connection is marked **disconnected**, with a countdown. When the countdown ends, the computer
plays their seat. If you host the game, a button lets the computer take that seat at once.

If you were in an online game that has not finished, the game asks **Get back in** when it opens. Choosing it returns
you to your seat.

If your computer stopped hosting, **Resume interrupted game** (or **Resume interrupted event**) hosts the same game or
event again, and the players get back in with their seats.

## Leave a game

**Close room** in your room closes it. In a room you joined, **Leave** leaves it. In a game, the menu's **Main menu** item returns you to the main menu.
