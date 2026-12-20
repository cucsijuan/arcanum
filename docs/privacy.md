# Arcanum privacy policy

Last updated: 2026-12-19

This policy covers the Arcanum game and its career service.

## Who makes Arcanum

Arcanum is free, open-source fan software made by one individual developer. It is licensed under AGPL-3.0-or-later.
The source code is at https://github.com/cucsijuan/arcanum.

To ask a question or make a request about your data, open an issue at https://github.com/cucsijuan/arcanum/issues.

## The short version

- The game has no ads, no analytics, no telemetry and no crash reporting. The career service keeps only usage totals
  (see "Usage counts" under "The career service").
- Nothing is sold or shared for marketing.
- You can play without signing in. Offline play keeps everything on your device.

## Playing offline

Your settings, decks, offline career, recordings, card data and picture caches stay on your device, in the game's
data folder. Arcanum does not send them anywhere when you play offline.

## Signing in

Signing in is optional. You only need it for internet play and the online career.

- **Discord** (available now). Arcanum asks for the `identify` scope only. The game reads your Discord display name,
  which is offered as your player name. You can change it. The game does not read your email address.
- **Google** (available now). Arcanum asks for the basic sign-in scopes `openid` and `profile`. The game reads
  at most your name. It does not read your email address.

The sign-in token is exchanged by the career service, so the app's secret stays on the server. The service keeps
nothing from that exchange.

The device keeps a refresh token in the game's data folder. Only your user account on the device can read it.

Signing in from a device without a browser uses a short code. The code is valid for 10 minutes and is kept only in
the service's memory.

## Online services

Your online identity is the user id that the online services provider gives you. The game uses Epic Online Services
for lobbies. When you sign in, the game passes your sign-in provider's token to Epic Online Services. Epic Online
Services' own privacy policy applies to what it does with that data.

## The career service

The career service is run by the developer. It stores the following, keyed by your online user id:

- your career save (its actions and state),
- your cloud save files,
- relay keys for online play,
- online event data: check-ins, tables and results.

The service does not store your email address or your Discord id. It keeps no record of your IP address with your
data: requests are rate limited by IP address in memory only, and the server's own logs may contain connection
addresses for a short time, for running and debugging it.

The service makes daily backups. The last 3 days of backups are kept.

### Usage counts

The service counts how it is used, so the developer can run it. Per day, it counts:

- requests of each kind, and how each was answered,
- sign-ins, by provider,
- career syncs, and their results,
- cloud file uploads,
- internet lobbies, and the game traffic relayed through the service,
- the game and content versions that clients report.

These are totals only.

To count active and new players without keeping who they are, the service keeps, for each day, a one-way keyed hash of
the online user id of each player who signed in that day, and the kind of account they signed in with (for example
Discord or Google). The hashes are kept for 90 days. It also keeps the day each hash was first seen. The hash can't be turned back
into the user id, but the service can work out the hash of a user id it is given; that is how a deletion request removes your
entries.

No IP addresses, names or ids are part of the counts. Only the developer sees them, on a page that is protected by a
secret.

## What other players can see

- Your player name and your results appear in event standings and leaderboards.
- Your player name and results are visible at the tables you play at.
- When you host an online game, your player name and the address needed to connect are shared with the players who
  join.

## Discord activity

While the Discord app runs on your computer, Arcanum can show on your Discord profile which screen or game you are
in. This is on by default. To turn it off, open Settings and switch off "Show activity on Discord".

## Requests to other sites

- **Update checks.** The game checks for new releases on the game's release host, GitHub.
- **Content module.** The content module you install chooses where card data, card pictures and deck information
  are downloaded from. Those sites receive requests from your device, as any website does when you visit it. Their
  own policies apply to what they do with those requests.

## Your choices

- You can play offline and never sign in.
- You can sign out in Settings.
- To have your career data deleted from the server, open an issue at https://github.com/cucsijuan/arcanum/issues.
  The developer deletes it, including your entries in the usage counts (see "Usage counts" above). There is no self-service
  delete yet.

## Children

Arcanum is not directed at children under 13.

## Changes to this policy

Updates are published in this file. The date at the top changes with each update.
