# Localization

The game's screens can be shown in other languages. The English text in the code is the key. Each language is a
gettext file, `locale/<language>.po`, built into the game assembly (`locale/*.po` in `Arcanum.csproj`).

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

## The tool

```
dotnet run --project tools/ExtractTexts            # updates locale/arcanum.pot and every locale/*.po
dotnet run --project tools/ExtractTexts -- --check # writes nothing; fails when the files are out of date
                                                   # or a translation's values don't fit the text
```

The tool gathers the texts from `scripts/` and `src/` into `locale/arcanum.pot`. New texts come in empty. Texts gone
from the code go out. Translations stay.

## Adding a language

1. Create `locale/<code>.po` with these headers: `Language`, `Content-Type: text/plain; charset=UTF-8`,
   `Plural-Forms`, `X-Language-Name` (the language's own name) and `X-Offered: no`.
2. Run `dotnet run --project tools/ExtractTexts`.
3. Translate the empty texts with any `.po` editor.
4. If the language has a plural rule that is not in `Catalog.PluralForms`, add it there.
5. Set `X-Offered: yes` when the translation is complete enough to offer. Players then see it in the Language row of
   Settings. That row appears when at least one language is offered.

## Testing

- `ARCANUM_LANGUAGE=es` shows a language for one run. It also works for a language not offered yet.
- `ARCANUM_LANGUAGE=test` shows every translatable text as `[[like this]]`. Texts that are not marked yet stand out.
- Translations are often longer than English. Check each changed screen, and the handheld layout too
  (`ARCANUM_SMALL_SCREEN=1`).
- `tests/Arcanum.Data.Tests/LocalizationTests.cs` covers the lookup, plurals, contexts, broken translations, ordinals and
  the translation files.

## State

- Marked and translated to Spanish so far: the main menu, settings, play setup, online rooms, account sign-in, limited
  (draft and sealed) screens, the deck picker, the deck builder, extras, the draft tables and the booster opening.
- To do: the career screens, the game board, the texts in `src/`, and the content module's texts.
- Cards stay in English.
