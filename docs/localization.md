# Localization

The game's screens can be shown in other languages. The English text in the code is the key. Each language is a
gettext file, `locale/<language>.po`, built into the game assembly (`locale/*.po` in `Arcanum.csproj`).

## The rule

Every new or reworded English text is translated to every offered language in the same change, before the commit.

1. Write the text with `Loc` (see "Writing texts in code").
2. Run `dotnet run --project tools/ExtractTexts`. The new text comes in empty in every `locale/*.po`.
3. Fill the empty entries of every `locale/<language>.po`. For the content module, run the tool with
   `-- --module ../arcanum-classic` and fill its `locale/*.po` (see "The tool").
4. Run the tool with `--check`, for the game and for the module.
5. Look at the changed screen in that language (`ARCANUM_LANGUAGE=es`).

What enforces it:

- `LocalizationTests.ALanguageOfferedToPlayersHasEveryText` (the game's tests) fails when an offered language has an
  empty entry.
- CI (`.github/workflows/ci.yml`) runs `ExtractTexts -- --check`.
- The game's release workflow runs the same check. `tools/release.sh` checks the game. `tools/release_dev.sh` checks the
  game and the module.
- The module's release workflow runs `ExtractTexts -- --module` with `--check`.

## How it works

- `Loc` (`src/Arcanum.Data/Localization/Loc.cs`) looks up a text in the catalog of the language in use. A text
  with no translation, a fuzzy one, or a broken one shows its English text.
- Numbers and dates use the language's culture (`Loc.Culture`).
- `Languages` (`scripts/Client/Languages.cs`) reads the built-in `.po` files and applies the language when the game
  starts and when the player changes it in Settings.
- Card text stays in English. The engine reads it.

## Writing texts in code

```csharp
Loc.T("Settings");                                  // a plain text
Loc.T($"Pack {n} of {total}");                      // a text with values
Loc.N(n, $"{n} card", $"{n} cards");                // a text with a number: its plural form is picked by n
Loc.C("main menu", "Play");                         // the same English text, told apart by context
Loc.T($"Finished {new Ordinal(n)}");                // "8th" in English
```

- Write the text in the call. Do not put it in a variable.
- Both texts of `Loc.N` start with the same values, in the same order.
- Pieces joined with `+` must all be `$"..."` strings.
- Do not put words inside a value, such as `{(n == 1 ? "" : "s")}`. Use `Loc.N`, or two whole texts.
- Translate whole sentences, never glued fragments.
- `Ordinal` writes "8th" in English. A translation can write the bare number with `{0:n}`.
- Names of players, decks and cards, and log lines, are not translated.
- Rewording an English text changes its key. Its translation must be done again. `ExtractTexts` prints the translations
  it lost.
- A text the code's logic uses is not translated. This covers a text that is compared, a dictionary key, a file or
  texture name, and a text sent to another player. Keep an id for it instead.
- A text kept in a static field or a `const` stays in the language the game started with. Use a property (`=>`) so it
  is looked up each time.

## Texts from the content module and texts made in English

- `Loc.Content(text)` is a text that comes from the content module: an event's name, a mail, a format's name or
  description. Its translation is in the module's `locale/<language>.po`. The game loads that file with
  `Languages.UseModule` and again when the language changes.
- `Loc.Said(text)` is a text made in English in `src/`, or received in English: the engine's questions and reasons,
  career notes, deck problems, refusals from the service or from another player. It is kept in English in the state and
  on the network, and translated only when it is shown. It is matched against the `phrase` entries (`msgctxt "phrase"`) of
  the catalog, values included: `Loc.Said("Bought a deck for $15.00")` finds the entry "Bought {0} for {1}", and the value
  "a deck" is translated too when it is a text of the catalog.
  A text with no match shows in English. `ExtractTexts` finds these texts without a `Loc` call, in `src/Arcanum.Engine`
  and in the files listed in `tools/ExtractTexts/Program.cs`. A new file in `src/` that makes texts players see must be
  added to that list.
- A card's question is written "card name: question" (for example "Sample Card: Draw a card?"). Only the question after
  the name is translated.

Card text stays in English: names, types, rules text, abilities and modes. The questions the cards ask and the targets
they name are translated. In a content module, `ExtractTexts --module` picks up the texts of the `may`, `mayPay`,
`mayPayX`, `opponentChooses`, `temptingOffer` and `label` keys, and the `text` of `targets`, `aura`, `chooseEffect`,
`options` and `drawInstead` (see `../arcanum-classic/docs/set-workflow.md`).

## The tool

```
dotnet run --project tools/ExtractTexts            # updates locale/arcanum.pot and every locale/*.po
dotnet run --project tools/ExtractTexts -- --check # writes nothing; fails when the files are out of date, a translation's
                                                   # values don't fit the text, or an offered language has texts left
dotnet run --project tools/ExtractTexts -- --module ../arcanum-classic         # the same for a content module:
dotnet run --project tools/ExtractTexts -- --module ../arcanum-classic --check # its locale/module.pot and locale/*.po
```

The tool gathers the texts from `scripts/` and `src/` into `locale/arcanum.pot`. New texts come in empty. Texts gone
from the code go out. Translations stay. With `--module`, it gathers the module's texts from its career, formats, ratings,
sets and card scripts into the module's `locale/module.pot`, and updates the module's `locale/*.po` the same way.

## Adding a language

1. Create `locale/<code>.po` with these headers: `Language`, `Content-Type: text/plain; charset=UTF-8`,
   `Plural-Forms`, `X-Language-Name` (the language's own name) and `X-Offered: no`.
2. Run `dotnet run --project tools/ExtractTexts`.
3. Translate the empty texts with any `.po` editor.
4. If the language has a plural rule that is not in `Catalog.PluralForms`, add it there.
5. Set `X-Offered: yes` when the translation is complete enough to offer. Players then see it in the Language row of
   Settings. That row appears when at least one language is offered. From then on `--check` fails while it has empty
   texts.
6. The content module needs its own `locale/<code>.po` with the same headers. Run `ExtractTexts -- --module <module dir>`
   to fill it in.

## Testing

- `ARCANUM_LANGUAGE=es` shows a language for one run. It also works for a language not offered yet.
- `ARCANUM_LANGUAGE=test` shows every translatable text as `[[like this]]`. Texts that are not marked yet stand out.
- Translations are often longer than English. Check each changed screen, and the handheld layout too
  (`ARCANUM_SMALL_SCREEN=1`).
- `tests/Arcanum.Data.Tests/LocalizationTests.cs` covers the lookup, plurals, contexts, broken translations, ordinals and
  the translation files.

## State

- Spanish (`es`) is complete and offered: the whole game and the content module. `--check` passes for both.
- Cards stay in English.
