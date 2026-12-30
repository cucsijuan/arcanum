# Card scripts

Content modules describe what cards do with small JSON files in `scripts/`, one per card, named after the
card's oracle id (`scripts/<oracle-id>.json`). A card needs a script only when its rules go beyond what the
engine derives from card data: type line, power/toughness, supported keywords and mana abilities written as
`{T}: Add {G}` / `{T}: Add {R} or {G}` / `{T}: Add one mana of any color`.

Comments (`//`) and trailing commas are allowed.

Also derived from rules text without a script: `Equip {N}`, `Enchant creature` (and land, artifact,
enchantment, permanent, "... you control"), "This land/creature enters tapped", cycling, `Modular N` (enters with N +1/+1
counters, and its dies trigger), `Station` (its ability) and "Partner with [name]" (its enters trigger). Partner, partner with, "Partner—[kind]", friends forever, "Choose a Background" and "Doctor's
companion" only decide which two cards can be commanders together.

## Structure

```json
{
  "spell":     { "targets": [...], "effects": [...], "text": "..." },
  "aura": "creature",
  "entersTapped": false,
  "entersWithCounters": 0,
  "abilities": [
    { "static": { ... }, "text": "..." },
    { "trigger": "enters", "targets": [...], "effects": [...], "text": "..." },
    { "cost": "{1}{R}, {T}", "targets": [...], "effects": [...], "sorcery": false, "text": "..." }
  ]
}
```

- `spell`: what an instant or sorcery does when it resolves.
- `aura`: for an Aura, what it enchants (same values as targets). Usually read from the "Enchant ..." line.
- `entersTapped` / `entersWithCounters`: replacement effects applied as the permanent enters.
- Card-wide rules (all optional): `"uncounterable": true`, `"kicker": "{2}"`, `"flashback": "{1}{R}"`,
  `"ward": "{2}"`, `"wardLife": 2`, `"givesHexproof": true` ("You have hexproof"), `"hexproofFrom": ["B"]`,
  `"playersCantGainLife": true`, `"attacksEachCombat": true`, `"doesntUntap": true`,
  `"additionalCost": { "discard": 1, "sacrifice": filter, "life": 2 }`,
  `"costReduction": { "amount": 3, "if": condition }` (or `"perPermanent": filter` / `"perGraveyardCard": filter`),
  `"entersWithCounters": "X"`. Kicker, flashback, ward and "can't be countered" are also read from the rules text.
  More card-wide keys: `"doublesCountersYouPut": true` (counters you put are doubled), `"damageCantBePrevented": true`,
  `"ignoresOpponentsHexproof": true` (while you control it, your spells and abilities can target your opponents and their hexproof permanents
  as though they didn't have hexproof), `"ignoresOpponentsHexproof": "creatures"` (API 65: the same, for creature cards only),
  `"revealsFirstDrawEachTurn": true` (the first card you draw on each of your turns is revealed; see `youRevealFirstDraw`),
  `"additionalSacrificeAny": filter` (an additional cost: sacrifice any number of matching permanents, {1} less for each),
  `"castFromGraveyard": filter` with `"castFromGraveyardCost"` (an extra cost) and `"castFromGraveyardWhile"` (a condition),
  `"entersAsCopyAddSubtypes": [...]`, `"entersAsCopyAddKeywords": [...]` and `"entersAsCopyAddAbilities": [ability, …]` (the copy also
  has these subtypes, keywords or abilities, rule 707.9b; the abilities are written like `abilities`, e.g.
  `{ "trigger": "becomesTargetOfAny", "effects": [ { "sacrificeIt": "self" } ], "text": "…" }`),
  `"entersAsCopyKeepName": true` (the copy keeps this card's name, rule 707.9b), `"entersAsCopySetPT": [p, t]` (the copy's power and
  toughness are p and t), `"entersAsCopyExileOriginal": true` (a reflexive trigger, "when you do, exile that card", exiles the card
  copied once this has entered as its copy),
  `"giftTapped": true` (the gift enters tapped), `"cardRulesLevel": N` (the card-wide rules apply from Class level N).
- `abilities`: a permanent's abilities. An entry with `static` is a static ability; one with `trigger` is a
  triggered ability; one with `cost` is an activated ability (`"sorcery": true` limits it to sorcery timing). An activated
  ability with `"effects": []` does nothing when it resolves. Rolling the planar die outside a planar game is one: the engine has
  no planar game mode, and the card's ruling gives the roll no effect, so its script is only the cost and timing.
- Creature types named without the word "creature" ("Goblins you control", "whenever a Goblin enters", "target Goblin", "sacrifice a
  Goblin") match any permanent of that type. So leave `types` out of the filter, use `permanentEnters` / `permanentDies` instead of
  `creatureEnters` / `creatureDies`, use target kind `permanent`, and write a tap cost as `tapPermanents:N:Goblin` (or `tapPermanents:N`
  with no kind for any permanent). `Permanent` is not a card type, so `tapPermanents:N:permanent` would look for a subtype named "permanent".
- The guard test `ScriptKeysAreReadTests` (`tests/Arcanum.Data.Tests`) fails on a script key the loader doesn't read, such as a misspelt
  one. To check the module's scripts too, run `ARCANUM_MODULE_PATH=<the module folder> dotnet test tests/Arcanum.Data.Tests --filter ScriptKeysAreReadTests`.

## Static abilities

```json
{ "static": { "affects": "creatures:you", "other": true, "subtype": "Goblin", "pump": [1, 1], "keywords": ["Haste"] } }
```

| `affects` | Applies to |
|-----------|------------|
| `self` | The permanent itself |
| `creatures:you` | Creatures you control |
| `creatures:opponents` | Creatures your opponents control |
| `creatures` | All creatures |
| `enchanted` | The permanent this Aura is attached to |
| `equipped` | The creature this Equipment is attached to |
| `selfAndPaired` | The source and the creature it is paired with (soulbond, see Keywords below); nothing while it is unpaired |

`other` excludes the source itself; `subtype` limits it to one creature type. `pump` adds power/toughness and
`keywords` grants keyword abilities while the source is on the battlefield.
- `text`: rules text shown to players for this ability (on the stack, in ability choosers and the log).

## Modal spells and abilities

Instead of `targets`/`effects`, a spell or ability can list `modes`:

```json
{ "spell": { "chooseCount": 1, "upTo": false, "modes": [
    { "text": "Deals 4 damage to target player.", "targets": ["player"], "effects": [{ "damage": 4, "to": "target" }] },
    { "text": "Draw a card.", "effects": [{ "draw": 1 }] } ] } }
```

Each mode's effects refer to its own targets (`"target"` is the mode's first target). Modes without legal
targets can't be chosen.

A spell or ability with `"targetRule": "allDifferent"` and one player target per mode ("each mode must target a different
player") needs the targets to be different players.

## Cost reductions

`{ "spellCost": { "spells": { "types": ["instant", "sorcery"] }, "amount": 1 } }` in `abilities`: spells you cast
matching the filter cost that much less (generic mana only). With `"color": "{U}"` the reduction takes that colored
symbol off the cost instead; it never pays generic mana.

Card-wide cost increase on targeting: `{ "targetingCostIncrease": { "filter": f, "amount": 2, "spells": true } }` in `abilities`. Spells
your opponents cast that target a matching permanent (the filter's controller defaults to `you`) cost `amount` more. `"abilities": true`
in the same object does the same for their activated abilities.

## Targets

Each entry adds one target, chosen when the spell is cast or the ability is put on the stack. Effects refer
to them as `"target"` (first), `"target2"`, `"target3"`, ...

| Value | Meaning |
|-------|---------|
| `any` | Creature, player or planeswalker |
| `creature`, `permanent`, `artifact`, `enchantment`, `land` | A permanent of that kind |
| `player` | Any player |
| `opponent` | An opponent |
| `spell` | A spell on the stack |
| `<kind>:you` / `<kind>:opponent` | Restricted by controller, e.g. `creature:you` |
| `graveyardCard` / `graveyardCard:you` | A card in a graveyard / in your graveyard |

A target can also be an object: `{ "kind": "permanent", "controller": "opponent", "filter": { "types": ["artifact", "enchantment"] }, "optional": true }`.
`filter` adds requirements (see Filters); `optional` makes it "up to one" (the player may choose none).
"You may [do something to] target X" is a required target plus a `may` effect, decided on resolution (`{ "may": "…", "effects": [ … ] }`),
not `"optional": true`, which is only for "up to one target X".
With `"onlyIfGiftNotPromised": true` the target is used only when no gift was promised (`"onlyIfGiftPromised"` is the reverse).
With `"onlyIfKicked": true` the spell has the target only when it was kicked (rule 601.2c).
With `"chosenByOpponent": true` on a target object, an opponent you choose picks that target after your targets are chosen.
A triggered ability with `"targetsChosenByTriggeredPlayer": true` has the triggered player choose its targets. A target object can add
`"opponentOfTriggeredPlayer": true` (the player is an opponent of the triggered player) or `"moreCardsInHandThanTriggeredPlayer": true`
(the player has more cards in hand than the triggered player).

## Subjects

Effects say who or what they affect with these values:

| Value | Meaning |
|-------|---------|
| `target`, `target2`, ... | A chosen target (ignored if it became illegal) |
| `you` | The controller of the spell or ability (default for player effects) |
| `opponents` | Each opponent |
| `everyone` | Each player |
| `activePlayer` | The player whose turn it is |
| `self` | The source permanent |
| `targetController` | The controller of the first target |
| `targetOwner` | The owner of the first target |
| `triggered` / `triggeredPlayer` | The object / player the trigger event was about ("that creature", "that player") |
| `triggeredPlayerOpponents` | The opponents of the triggered player |
| `chosenPlayer` | The player an earlier effect chose; if none did, the player chosen as the source entered (`"chooseOnEnter": "player"`) |
| `{ "each": filter }` | Every permanent matching the filter (controller defaults to any) |
| `{ "each": filter, "attachedTo": "target" }` | Every matching permanent attached to the first target (`"target2"` and so on work too) |
| `{ "each": filter, "attachedTo": "eachTarget" }` | Every matching permanent attached to any of the legal targets |

A `{ "choose": filter }` subject is valid only for attaching (`"attach"` with `"to"`). Anywhere else the parser rejects it.
Write a `"choose"` effect, then use `chosen` as the subject.

`"attackedByTriggered"` is the player or planeswalker that the triggering creature attacked (the trigger's
`TriggerInfo.AttackedPlaneswalker`). With no planeswalker, it is the defending player.

## Quantities

Numbers in effects can be `3`, `"X"`, `"-X"`, `"lifeGained"`, `"life"`, `"handSize"`, `"triggerAmount"`
("that much"), `"triggeredPower"`, or `{ "count": filter, "times": 2 }` (permanents), `{ "graveyard": filter }`,
`{ "attacking": filter }`, `{ "power": "self" | "target" }`, `{ "toughness": "target" }`, `{ "manaValue": "target" }`. `{ "power": "triggered" }` and `{ "toughness": "triggered" }` are the triggering object's power and
toughness (`"triggeredPower"` and `"triggeredToughness"` are the same). `{ "graveyard": filter, "of": "target" }` counts the target
player's graveyard or, when the target is a card, its owner's graveyard. `"equipmentAttachedToAffected"` (a quantity string) counts the Equipment
attached to the affected creature. `"timesYouCycledThisName"` counts the cards with this card's name that you cycled this game.
`"greatestOpponentLifeLostThisTurn"` is the most life any opponent lost this turn, and `"playersWhoDiscardedThisTurn"` is how many
players discarded a card this turn. `{ "creatureTypesAmongYours": 3 }` counts the creature types among creatures you control, at most
that many (no limit when 0). A creature with every creature type makes the count the limit.
`"timesKicked"` is how many times this spell was kicked; it is still set while the spell is on the stack, so its targets and
effects can use it. `"triggeredTimesKicked"` (in a trigger about a spell) is the same count for the spell the trigger is about:
its multikicker count, or the number of kicker costs paid for a spell with a plain or second kicker. `"unspentGreenMana"` is the
green mana in your mana pool. `{ "graveyard": filter, "of": "targetController" }` counts the graveyard of the first target's controller.
`"offset": n` works on any quantity, counts included: `{ "count": { "types": ["creature"], "controller": "you" }, "offset": 2 }` is the
number of creatures you control plus 2, and `{ "damage": { "count": …, "offset": 2 }, "to": "opponents" }` deals that much.

## Effects

| Effect | Example |
|--------|---------|
| Damage | `{ "damage": 3, "to": "target" }` |
| Draw cards | `{ "draw": 2 }` / `{ "draw": 1, "who": "target" }` |
| Gain / lose life | `{ "gainLife": 3 }` / `{ "loseLife": 2, "who": "opponents" }` |
| Destroy | `{ "destroy": "target" }` |
| Exile | `{ "exile": "target" }` |
| Return to hand | `{ "bounce": "target" }` |
| Tap / untap | `{ "tap": "target" }` / `{ "untap": "self" }` |
| Mill | `{ "mill": 3, "who": "target" }` |
| Counter a spell | `{ "counter": "target" }` |
| Until end of turn | `{ "pump": [3, 3], "what": "target", "keywords": ["Trample"] }` |
| Counters | `{ "counters": 1, "what": "self" }` / `{ "counters": 1, "what": "target", "kind": "-1/-1" }` |
| Attach this Aura/Equipment | `{ "attach": "target" }` |
| Tokens | `{ "tokens": 2, "token": { "name": "Soldier", "types": "Creature — Soldier", "power": 1, "toughness": 1, "keywords": [], "colors": ["W"] } }` |
| Predefined tokens | `{ "tokens": 1, "token": "Treasure" }` (also `"Food"`, `"Clue"`, `"Map"`; `"for": subject` says who gets them, default `you`, e.g. `"targetOwner"` or `"triggeredPlayer"`) |
| Scry / surveil | `{ "scry": 2 }` (`"who": subject` for another player, API 68) / `{ "surveil": 1 }` |
| Fight | `{ "fight": "target", "with": "target2" }` (or `"fight": "self"`) |
| Discard (the player chooses) | `{ "discard": 1, "who": "opponents" }` |
| Only if a condition holds | `{ "if": "raid", "then": [ ... ], "else": [ ... ] }` |
| Optional | `{ "may": "Draw a card?", "effects": [ ... ] }` |
| Put onto the battlefield | `{ "reanimate": "target", "tapped": true }` (under your control; `"ownerControl": true` for its owner's) |
| Search your library | `{ "search": filter, "count": 1, "to": "hand" \| "battlefield" \| "graveyard" \| "top", "tapped": true }` |
| Sacrifice | `{ "sacrifice": 1, "filter": { "types": ["creature"] }, "who": "opponents" }` |
| Top or bottom of library | `{ "toLibrary": "target" }` (its owner chooses) / `"bottom": true` |
| Gain control | `{ "gainControl": "target", "untilEndOfTurn": true }` |

The question of a prompt (`may`, `mayPay`, `mayPayX`, `opponentChooses`, `temptingOffer`, `label`) and the `text` of a target or
option (`targets`, `aura`, `chooseEffect`, `options`, `drawInstead`) are shown to players. A new prompt or target text needs its
translation in the module's `locale/<language>.po` (see [localization.md](localization.md)).

## Triggers

| Value | When |
|-------|------|
| `enters` | This permanent enters the battlefield |
| `"enchantedDealsDamage"` (API 72) | On an Aura: the enchanted creature deals damage. Once for each damage event, and the trigger amount is the total it dealt in it |
| `dies` | This creature goes from the battlefield to a graveyard |
| `attacks` | This creature attacks |
| `upkeep` | At the beginning of your upkeep |
| `endStep` | At the beginning of your end step |
| `combatDamageToPlayer` | This creature deals combat damage to a player |
| `blocks` / `attacksOrBlocks` | This creature blocks / attacks or blocks |
| `creatureEnters` | A creature matching `filter` enters (default: a creature you control) |
| `creatureDies` | A creature matching `filter` dies |
| `hauntedCreatureDies` | The creature that a card exiled with haunt is haunting dies. The ability is the haunting card's own, and its owner controls it (see Haunt below) |
| `landfall` | A land you control enters |
| `gainLife` | You gain life |
| `castSpell` | You cast a spell matching `filter` |
| `beginCombat` | At the beginning of combat on your turn |
| `youAttack` | You attack with one or more creatures |
| `opponentCastsSpell` | An opponent casts a spell matching `filter` |
| `creatureAttacks` | A creature matching `filter` attacks |
| `creatureCombatDamageToPlayer` | A creature matching `filter` deals combat damage to a player |
| `opponentLosesLife` | An opponent loses life |
| `draw` | You draw a card |
| `countersPlaced` | +1/+1 counters are put on a creature matching `filter` (`"onSelf": true`: on this one; `"orPlayer": true`: poison and experience counters put on a player too, the triggered player is that player) |
| `becomesTapped` | This permanent becomes tapped |
| `eachUpkeep` / `eachBeginCombat` / `eachEndStep` | At the beginning of each upkeep / combat / end step |
| `youForage` | You forage (see the section below) |
| `youExpend` | With `"expend": N`: the mana you spend on spells this turn first reaches N |
| `becomesLevel` | With `"level": N`: this Class becomes level N |
| `youGiveGift` | You give a gift |
| `youGainOrLoseLife` | You gain or lose life |
| `leavesWithoutDying` | This permanent leaves the battlefield to any zone but a graveyard |
| `becomesTargetOfYours` | A spell or ability you control targets this permanent (`"onSelf": true`) |
| `permanentBecomesTargetOfAny` | A permanent matching `filter` (default: a creature you control) becomes the target of a spell or ability, whoever controls it. `"other": true` leaves out the source |
| `cardsPutIntoLibrary` | One or more cards are put into a library from anywhere. One action triggers it once, however many cards it moves |
| `opponentMills` | An opponent mills one or more cards. Once per mill |
| `opponentShufflesLibrary` | An opponent shuffles their library (the triggered player is that opponent) |
| `yourSpellOrAbilityCountersSpell` | A spell or ability you control counters a spell |
| `yourSourceDealsDamageToOpponent` | A source you control deals damage to an opponent. It triggers once for each source and each opponent: the triggered object is that source and the triggered player is that opponent |
| `creatureCombatDamageToCreature` | A creature matching `filter` deals combat damage to a creature. The filter applies to the creature dealing the damage |
| `creatureDamageToPlayerOrPlaneswalker` | A creature matching `filter` deals damage, combat or not, to a player or planeswalker. The triggered object is that creature, the triggered player is the player (or the planeswalker's controller) and the amount is the damage |
| `youRevealFirstDraw` | You reveal the first card you draw on your turn (card-wide `"revealsFirstDrawEachTurn": true`). The filter applies to the revealed card, e.g. `{ "types": ["land"] }` |

`"nth": 2` limits a trigger to the Nth such event of the turn ("your second card each turn").

A trigger can have an intervening condition, `"if": ...`: it triggers only if the condition holds, and does
nothing on resolution unless it still holds.

### Filters

```json
{ "types": ["instant", "sorcery"], "not": ["creature"], "subtype": "Elf", "controller": "you", "other": true, "minPower": 4, "token": false }
```

Also: `hasCounters` (`true` or `false`: has, or has none of, +1/+1 counters), `hasAnyCounters` (`true` or `false`: has, or has none of, counters of any kind; API 68), `maxPower`, `maxPowerFrom` (a quantity: the power is at most that), `minToughness`, `minManaValue`, `maxManaValue`, `colors` (any of), `keyword` / `without`, `evenManaValue` (`true`: the mana value is even, zero included; API 72), `hasAwaken` (`true`: a card with awaken; API 72),
`kicked` (`true`: a spell for which a kicker or multikicker cost was paid), `tapped`, `inCombat` (attacking or blocking), `attacking`, `blocking`, `multicolored`, `colorless`, `enchanted` (an Aura is attached), `equipped`, `commander`, `supertype` (`"basic"`), `notSubtype`, `unblocked` (an attacking creature that isn't blocked; it matches from the declare blockers step
through the end of combat).

Every field is optional. `types` matches any of the listed card types, `not` excludes types, `controller` is
`you` (default), `opponent` or `any`, `other` excludes the source itself and `token` limits to (or excludes)
tokens.

Filter fields for copies, lands and level up: `"createdWithThis": true` matches tokens that this permanent created. `"played": true` (or `false`) matches lands that entered by being
played as a land play, not put onto the battlefield. `"withLevelUp": true` matches a permanent with a level up ability.
`"sharesNameWithYourGraveyard": true` matches a card with the same name as a card in the graveyard of the filter's controller (not the object itself).

## Conditions

| Value | True when |
|-------|-----------|
| `"raid"` | You attacked this turn |
| `"morbid"` | A creature died this turn |
| `"gainedLife"` / `{ "gainedLife": 3 }` | You gained (at least that much) life this turn |
| `"threshold"` / `{ "graveyard": 7 }` | That many cards are in your graveyard |
| `"ferocious"` | You control a creature with power 4 or greater |
| `{ "control": filter, "count": 2 }` | You control at least that many permanents matching the filter |
| `{ "life": 10 }` | You have at least that much life |
| `{ "not": condition }` | The condition is false |
| `"kicked"` | The spell (or the permanent, as it entered) was kicked |
| `{ "kickedWith": 1 }` / `{ "kickedWith": 2 }` | The first (1) or the second (2) kicker was paid (both paid: either one is true) |
| `"opponentLostLife"` | An opponent lost life this turn |
| `"yourTurn"` | It's your turn |
| `"extraTurn"` (API 62) | The current turn is an extra turn, of any player |
| `{ "counters": 3 }` | The source has at least that many +1/+1 counters |
| `"yourTurnBeforeAttackers"` | It's your turn and attackers haven't been declared yet (no combat yet this turn, or the first combat's beginning of combat step) |
| `"sourceWasNonlandCreature"` | The source was a nonland creature as it last existed (its last known information) |
| `"firstTappedThisTurn"` | The source became tapped this turn for the first time that turn (the tap count of this turn is one) |
| `"triggeredExploitedBySource"` | The creature the trigger is about was sacrificed to this source's exploit (rule 702.110), e.g. an `"if"` on a `creatureExploits` trigger |
| `{ "opponentHadEnter": ["creature"], "count": 2 }` | An opponent had at least `count` (default 1) permanents of the listed card types enter the battlefield under their control this turn. `"matching": filter` (optional) counts only the permanents that match the filter (its controller doesn't matter) |
| `"opponentGainedLifeThisTurn"` | An opponent gained life this turn |
| `{ "opponentDrew": 3 }` | An opponent drew at least that many cards this turn |
| `{ "opponentCardsToGraveyard": 3 }` | At least that many cards were put into an opponent's graveyard from anywhere this turn |
| `{ "creaturesDealtDamageToYou": 2 }` | At least that many different creatures (each as it was when it dealt the damage) dealt damage to you this turn |
| `"noncreaturePermanentDestroyedByOpponentThisTurn"` | A noncreature permanent you control was destroyed this turn by a spell or ability an opponent controlled |
| `"creatureSpellCounteredByOpponentThisTurn"` | A creature spell you cast this turn was countered by a spell or ability an opponent controlled |
| `{ "creaturesAttacking": 3 }` | At least that many creatures are attacking, whoever controls them |
| `"castAnotherSpellThisTurn"` (API 72) | You have cast a spell this turn other than this one. Used as the `"if"` of an `"alternativeCost"` (surge) |
| `{ "ownNamedInEachZone": "Name" }` (API 72) | You own a card with that name in exile, in your hand, in your graveyard and on the battlefield. Tokens and face-down cards don't count |

## Costs

Comma-separated: mana symbols (`{2}{R}`, `{X}`), `{T}` (tap this permanent), `sacrifice` (sacrifice this
permanent), `sacrifice:creature` (sacrifice another creature), `discard`, `discard:2`, `life:2`,
`removeCounters:3` (+1/+1 counters from this permanent) and `exileFromGraveyard` (the ability is activated
from your graveyard, exiling this card). The cost token `{Q}` (the untap symbol, rule 107.6) needs this permanent tapped (and, for a
creature, that it isn't summoning sick unless it can activate as though it had haste), and it untaps the permanent as part of paying.
`"fromGraveyard": true` beside `"cost"` on an activated ability makes it usable only from the
graveyard, and `exile` in that cost means "Exile this card from your graveyard" there (the same as `exileFromGraveyard`). An activated ability can add `"oncePerTurn": true` and
`"activateIf": condition`. `forage` in a cost means the forage choice (see the section below). With
`"tapCreaturesForMana": true`, each mana of the cost can be paid by tapping an untapped creature you control.

Snow mana: `{S}` in a spell's or an activated ability's mana cost (for example `{4}{S}{S}`) needs one mana from a snow source for
each symbol. The cost counts each `{S}` as one generic mana, so `{4}{S}{S}` is six mana, two of them from snow sources. The snow
mana is paid first, and a spell can't be cast unless enough snow sources are available.

## More vocabulary

### Card-wide rules
`hexproofFromTypes`, `opponentsCastOnlyFromHand` (root: opponents can cast spells only from their hands), `additionalCostOptions` (`[{ "cost": extra }, { "mana": "{3}{B}" }]`, pay one), `alternativeCost`
(`{ "cost": "{B}", "if": condition }`), `flashExtraCost`, `startsOnBattlefield` (from the opening hand),
`manaRider` (`HasteForDragonCreatureSpells`, `CopyRedInstantOrSorcery`, `NonHumanCreatureEntersWithCounter`), `manaOnlyFor` (filter: spells its mana can pay
for), `extraMana` (`[{ "types": "any", "amount": 1, "onlyFor": filter, "abilitiesToo": true }]`), `tapForMana`,
`manaAmount`, `manaAmountFrom`, `manaFromChosenColor`, `chooseOnEnter` (`color`, `creatureType`, `cardName`, `lookAtOpponentsHandThenCardName`, `nonbasicLandCardName`, `basicLandType`),
`countersPerChosenType`, `entersWithCounterKind`, `entersWithCountersIf`, `graveyardCastCost`, `powerFrom` /
`toughnessFrom` (quantities), `cantBeBlockedBy` (filter), `ontoBattlefieldIfDiscarded`, and `replaces`: a list of
`DoubleDamageToOpponents`, `DoubleCreatureDamage`, `DoubleTokens`, `DoubleCounters`, `PreventCombatDamageToAndBySelf`,
`PreventNoncombatDamageToYourOtherCreatures`, `ExtraLifeGain`, `YouCantLose`, `ExileInstantsAndSorceries`,
`OpponentsCreaturesEnterTapped`, `ShuffleIntoLibraryInsteadOfGraveyard`, `YourSpellsHaveFlash`,
`YourInstantsAndSorceriesCantBeCountered`, `NoMaximumHandSize`, `CastFromHandFree`, `CreaturesFromLibraryTop`,
`PlayStashedCards`, `PermanentsFromGraveyard`, `StopsChosenNameAbilities`, `AngelsEnterWithCounters`,
`AdditionalLandPlay`.

### Static abilities
Besides `affects`/`pump`/`keywords`: `filter`, `while` (condition), quantities in `pump`, `addSubtypes`, `addChosenType`,
`addTypes`, `grants` (abilities), `losesAbilities`, `setPower`, `setToughness`, `setTypes`, `setSubtypes`, `setColors`, `addColors` (API 68: the colors are added),
`setName`, `grantsMana` / `grantsManaAmount`, `givesControl`. Scope `permanents:you` affects all your permanents.
`grantsManaOnlyFor`: filter (with `grantsMana`) limits that mana to spells matching the filter. `{ "spellsHaveStorm": filter }`
gives storm to the spells you cast that match the filter. A granted restricted mana ability is written as static `grantsMana`
with `grantsManaOnlyFor`, not as a granted ability with `addMana` and `onlyFor`: the payment planner reads only `grantsMana`.
`"untargetableByOpponents": true` in a `static` object: the affected permanents can't be the targets of spells or abilities your
opponents control. (The effect of the same name, in an effect list, lasts only this turn.)

### Targets and spells
Target objects also take `anyNumber` (last requirement only), `attachedToTarget: "target"`, `singleTarget` (stack objects)
and `controlledByTriggeredPlayer`. Kinds: `planeswalker`, `creatureOrPlaneswalker`, `playerOrPlaneswalker`,
`spellOrAbility`. A spell or ability can set `targetRule` (`allDifferent`, `differentControllers`, `differentNames`, `sameGraveyard`),
`whenKicked` (a replacement spell definition used when kicked), `modesOnce`, and a spell `exileAfter`.
Subjects: `eachTarget`, `granter` (in granted abilities: who granted it), `granterPermanent`.

### Costs and triggers
Costs: loyalty `+1` / `-3`, `addCounters:1:page`, `removeCounters:3:incubation`, `returnToHand`, `exile`, `tapGranter`,
`tapCreatures:10:Elf`, `crew:3`. Abilities: `onlyOnce`. Triggers also: `selfSacrificed`, `noncombatDamageToOpponent`,
`creatureCombatDamage`, `dealsCombatDamage`, `opponentDiscards`, `becomesUntapped`, `opponentDraws`, `eachDrawStep`,
`anyPlayerCastsSpell`, with `targetsSource`, `fromGraveyard`, `counterKind`, `oncePerTurn`.

### Effects
`become`, `exileUntilLeaves`, `flicker`, `copy`, `sacrificeIt`, `exileIfDies`, `preventCombatDamage`, `lookAtTop`,
`discardChosen`, `exileGraveyard`, `doubleCounters`, `removeCounters`, `shuffleGraveyard`, `addMana`,
`addManaAnyColor`, `addManaUntilEndOfTurn`, `bite`, `reanimateAll`, `bounceAll`, `mayPay`, `mayPayX`,
`returnFromGraveyard`, `discardHand`, `millUntil`, `revealUntil`, `emblem`, `exileTopPlayable`, `divideDamage`,
`distributeCounters`, `keepOneOfEachType`, `destroySameName`, `unless`, `opponentMaySacrifice`, `piles`, `winGame`,
`loseGame`, `untapUpTo`, `poison`, `endTurn`, `additionalCombat`, `copySpell`, `copyNextInstantOrSorcery`,
`castFromLibraryTopsFree`, `returnExiledWithThis`, `searchExileWithThis`, `grantFlashback`,
`castFromGraveyardThisTurn`, `noMaxHandSize`, `returnNextEndStepOneFewer`, `destroyManaValueXDamaged`, `changeTarget`.
- `loseGame` with `"unlessControls": filter`: only the players who control no permanent matching the filter lose the game.
Quantities also: `sacrificedToughness`, `lifeLostThisWay`, `destroyedThisWay`, `excessDamage`, `triggeredColors`,
`opponentsGraveyards`, `greatestOtherPower`, `{ "milled": f }`, `{ "exiled": f }`, `{ "distinctManaValues": f }`,
`{ "spellsCast": f, "offset": -1 }`, `{ "counters": "soul" }`. Conditions also: `castFromHand`, `youSacrificed`,
`triggeredWasAttacking`, `{ "targetLifeExactly": 10 }`, `{ "xAtLeast": 10 }`, `{ "sourceWas": "Demon" }`,
`{ "sourceHadCounters": "revival" }`, `{ "differentNames": f, "count": 10 }`, `{ "resolvedThisTurn": 2 }`,
`{ "triggeredCounters": 3 }`, `{ "targetAttachedTo": "target2", "to": "target" }`, `{ "sourceIs": f }`,
`{ "atLeast": quantity, "value": 1 }`, `{ "lifeAboveStarting": 10 }`, `{ "totalPower": 8 }`, `{ "attackers": 3 }`.

### Exact timing
- A trigger's `"when"` is part of the trigger event ("whenever you attack with three or more creatures", "attacks
  while you control …"): checked only when the event happens. `"if"` is an intervening "if", checked again on
  resolution.
- `{ "whenYouDo": { "if": "createdThisWay", "targets": […], "effects": […], "text": "…" } }` creates a reflexive
  triggered ability once the effect before it happened; it chooses its own targets when it goes on the stack.
- `{ "doubleCounters": "target", "kind": "+1/+1" }` doubles one kind of counter (without `kind`: every kind).
- `{ "spellsCastBefore": f }` counts the spells you cast this turn before the spell that triggered the ability.
- `lookAtTop` takes `revealAll` ("reveal the top X cards") and `restAnyOrder` ("in any order": the player orders the cards
  left over, on the bottom or, with `"rest": "top"`, back on top; without it they go to the bottom in a random order).
- Copies of a token (`copy`) with `sacrificeAtEndStep` get the ability "At the beginning of the end step, sacrifice
  this token" as part of the copy.

## Adventures, Sagas and other card frames

- **Adventurer cards** (layout `adventure`): the script describes the card itself as usual and its Adventure under
  `"adventure": { "spell": { … }, "additionalCost": … }` (a script of its own). The card can be cast as its
  Adventure; once that spell resolves the card is exiled and its owner may cast the card itself from exile. A
  countered Adventure goes to the graveyard.
- **Preparation cards** (layout `prepare`): the script describes the creature face as usual and its prepare spell under
  `"prepare": { "spell": { … } }` (a script of its own). The card is a creature in every zone. Effects `{ "becomePrepared": subject }`
  and `{ "becomeUnprepared": subject }` prepare and unprepare it; only a creature with a prepare spell can become prepared, and one
  already prepared can't again. `"entersPrepared": true` prepares it as it enters. While it's prepared, a copy of the spell waits in
  exile; only the creature's current controller may cast it, at the spell's normal timing and cost, and casting it unprepares the
  creature. Unpreparing, or the creature leaving the battlefield, makes the copy cease to exist. Condition `"prepared"` (or
  `{ "not": "prepared" }`). The keyword `Prepared` is handled by these parts.
- **Empower Jace** (effect `{ "empowerJace": N }`, N a quantity): puts N loyalty counters on a Jace planeswalker token you control
  (you choose one if you control several; never a nontoken Jace). If you control none, a blue Jace token with 0 loyalty,
  "−1: Surveil 1" and "−3: Draw a card" is created first. The keyword `Empower Jace` is handled by this effect.
- **Transforming double-faced cards** (layout `transform`): the script describes the front face as usual and the back
  face under `"back": { "abilities": [ … ], … }` (a script of its own, with the same shape). The card is supported only
  when both faces are: a back face whose rules text needs a script stays unsupported until `"back"` has one. The card
  is cast with its front face, and has only the front face's characteristics everywhere but the battlefield; there it
  has the face that's up, and with its back face up its mana value is still the front face's. It enters front face up,
  and leaving the battlefield turns it front face up again.
  - Effect `{ "transform": "self" }` (or any subject: `"target"`, `"triggered"` …) turns a double-faced permanent over.
    It stays the same object: counters, damage, Auras and Equipment, tapped status and effects on it stay, and it
    doesn't enter or leave the battlefield. Anything that isn't a double-faced card or token doesn't transform. An
    ability of the permanent transforms it only if it hasn't transformed since that ability was put on the stack (for
    a delayed ability: since it was created), so two activations waiting on the stack turn it over once.
  - Putting a card onto the battlefield transformed: `"transformed": true` on `reanimate` (any subject, e.g.
    `{ "reanimate": "self", "transformed": true }` for "return it to the battlefield transformed") and `reanimateAll`.
    A card that isn't double-faced stays where it is.
  - Trigger `transforms`: "whenever this permanent transforms"; with `"onSelf": true` and a `"filter"`, "transforms into
    [a permanent matching it]" (judged right after it transformed); with only a `"filter"`, it watches other permanents
    ("whenever a creature you control transforms"). The abilities of the face that's now up are the ones that trigger.
  - Conditions `"transformed"` (the source is a double-faced permanent with its back face up) and `"frontFaceUp"`
    (a double-faced permanent with its front face up), usable in `"if"`, `"activateIf"` and static `"while"`.
    Filter `"transformed": true / false` ("a transformed permanent").
  - Copies copy the face that's up: a copy of a transformed permanent has the back face and mana value 0 and can't
    transform; a token copy of a double-faced permanent is a double-faced token, entering with the same face up.
  - Day/night cards (daybound, nightbound) are not run yet. Cards cast transformed with disturb are (see the Keywords of the almanac vocabulary).
- **Modal double-faced cards** (layout `modal_dfc`): the script is written like a transforming card, the front face at the
  root and the back face under `"back": { … }`, and the card is supported only when both faces are. Either face can be
  played: a land face is played as a land and enters with its back face up, and a spell face is cast with that face up,
  staying up on the stack and entering with it. A player picks the face in the cast or play list. An effect that casts
  the card asks its caster which face to cast (among the faces it may cast there); miracle casts the front face. Each face
  is judged as its own card, so a permission for lands or spells covers the face that matches. The back face's mana value
  is its own. A land face's mana ability comes from its rules text. When an effect puts it onto the battlefield, it enters
  front face up unless the effect says transformed, and it stays where it is when the face it would enter with isn't a
  permanent card.
- **Sagas** (layout `saga`): chapter abilities are triggered abilities with `"trigger": "chapter", "chapters": [3, 4]`.
  A Saga enters with a lore counter, gets one as its controller's precombat main phase begins, and is sacrificed
  once it has as many lore counters as its last chapter and no chapter ability is waiting or on the stack.
- **Class cards** (layout `class`): a Class enters at level 1. An ability with `"level": N` belongs to level N's section
  and is shown only once the Class is at level N or higher; abilities without `"level"` are always there. The level-up
  ability is `{ "cost": "{2}{R}", "levelUp": 2, "text": "{2}{R}: Level 2" }`: sorcery speed, only from level 1, it
  sets the level to 2. A trigger `{ "trigger": "becomesLevel", "level": 2, ... }` ("When this Class becomes level 2") fires
  when it reaches that level. A root `"cardRulesLevel": N` makes the card-wide rules (the `replaces` list and the other
  card-wide keys) apply only from level N. Each level change is announced ("X becomes level N") and shown in the card status panel.
- **Cycling and typecycling** (`Cycling {2}`, `Mountaincycling {2}`, …) are read from the rules text: activated from
  the hand by discarding the card. A cycling cost of life is read too: `Cycling—Pay 2 life` costs no mana, the life is paid
  to discard the card.
- `{ "handCardsHaveCycling": { "filter": filter, "cost": "{R}", "type": "Sliver", "eachPlayer": true } }` (API 68): each card in
  hand that matches the filter has cycling at that cost, while this permanent is on the battlefield. With `"type"` it is typecycling
  (`"Sliver"` is "slivercycling"): the cycling searches for a card of that type. `"eachPlayer": true` gives it to every player's hand;
  otherwise only the hand of the permanent's controller gets it.

## Offspring, forage, classes, expend and pawprint modes

Class cards are described with the other card frames above.

- **Offspring** (`Offspring {2}`, read from the rules text, no script needed): the optional extra cost is asked at cast,
  like kicker. If it was paid, the creature's enters trigger makes a 1/1 token copy of the card. Quantity `"offspringPaid"`
  (1 when paid). If the creature has left before the trigger resolves, the token is still made from its last known information.
- **Forage** (rule 701.61a): an extra cost `{ "forage": true }` (in `cost` objects, `mayPay` and `additionalCostOptions`),
  or `forage` in an activated cost (`"{T}, forage"`). The player chooses to exile three cards from their graveyard or to
  sacrifice a Food. Only the way that is possible is offered when just one is. The board shows "X forages", and the
  trigger is `youForage`.
- **Expend**: trigger `"youExpend"` with `"expend": N`. It fires when the mana you spend on spells this turn first
  reaches N, counting the mana actually paid:
  ```json
  { "trigger": "youExpend", "expend": 4, "effects": [ { "draw": 1 } ], "text": "Whenever you expend 4, draw a card." }
  ```
- **Valiant**: `"trigger": "becomesTargetOfYours"` with `"onSelf": true` and `"nth": 1`. It fires the first time each turn
  that a spell or ability you control targets this permanent.
- **Pawprint modes**: a spell lists `modes` (see Modal spells) and gives a budget with `"pawprints": N`. Each mode has its
  own `"pawprints": n`. The player chooses modes one at a time while the total still fits the budget, and may stop earlier.
  `"modesRepeat": true` lets a mode be chosen again.
  ```json
  { "spell": { "pawprints": 5, "modes": [
      { "text": "Draw a card.", "pawprints": 2, "effects": [ { "draw": 1 } ] },
      { "text": "Gain 3 life.", "pawprints": 3, "effects": [ { "gainLife": 3 } ] } ] } }
  ```

## More effects

| Effect | Example |
|--------|---------|
| Amass | `{ "amass": 2, "type": "Goblin", "who": "targetController" }` (count can be a quantity) |
| Endure | `{ "endure": 2, "what": "self" }` (`what` is any subject, default `"self"`; the count can be a quantity) |
| Mobilize | `{ "mobilize": 2 }` (count can be a quantity; see the Mobilize bullet below) |
| Recruit | `{ "recruit": true }` (draw, discard, a 1/1 white Human Soldier if a nonland card was discarded) |
| Attach something | `{ "attach": "created", "to": "target" }`, `{ "attach": { "choose": filter }, "to": "target" }` (chosen, optional) |
| Cards milled this way to hand | `{ "takeMilled": filter }` (all) / `{ "takeMilled": filter, "count": 2 }` (up to) |
| Cards milled this way onto the battlefield | `{ "takeMilled": filter, "to": "battlefield" }` |
| Remove every counter | `{ "removeAllCounters": "attached" }` |
| Remove the counters of one kind | `{ "removeAllCounters": "attached", "kind": "+1/+1" }` (only counters of that kind; `"countersRemovedThisWay"` counts them) |
| Exile and return at once | `{ "blink": "eachTarget" }` |
| Shuffle into its owner's library | `{ "shuffleIntoLibrary": "self" }` |
| Play an additional land | `{ "additionalLand": true }` |
| Players can't cast spells this turn | `{ "noSpellsThisTurn": true }` |
| Exchange control | `{ "exchangeControl": "target", "with": "target2" }` (with `"targetRule": "shareCardType"`) |
| At the beginning of the next upkeep | `{ "atNextUpkeep": { "effects": [ … ] }, "amount": "returned" }` (`"triggerAmount"` there) |
| Choose a creature type | `{ "chooseType": true }` (then filters with `"chosenType": true`) |
| Random card from the top | `{ "revealTopRandom": 13, "filter": f, "to": "battlefield" }` |
| Search hand and library | `{ "searchHandOrLibrary": f, "to": "battlefield" }` |
| Mana in any combination of colors | `{ "addManaCombination": 4, "onlyFor": filter }` |
| Behold | `{ "behold": filter, "effects": [ … ] }` (choose one you control or reveal one from your hand; if you do, …) |
| Cast from your graveyard now | `{ "castFromGraveyard": filter }` (an instant or sorcery cast this way is exiled afterwards) |
| Prevent all damage it would deal | `{ "preventDamageBy": "target" }` (while the source stays on the battlefield) |
| Players gain hexproof | `{ "gainHexproof": "you" }` (until end of turn) |
| Players gain shroud | `{ "gainShroud": "you" }` (until end of turn: nothing can target them, not even their own spells and abilities) |
| Cast the cards this effect exiled | `{ "castExiledThisWay": true }` (they stay exiled; mana of any type pays) |
| Exile permanents you control | `{ "exileYouControl": 1, "filter": f, "who": subject }` |
| Top card of library to hand | `{ "topCardToHand": "you" }` |
| Exile from hand | `{ "exileFromOwnHand": 1, "who": subject }` |
| Damage per own permanent | `{ "damageEachPlayerPer": filter }` (each player is dealt damage equal to their own matching permanents) |
| Reveal and exile one of each type | `{ "revealExileOnePerType": "X", "castIfAtLeast": 4 }` (reveal X cards, exile one of each card type among them, the rest go to the graveyard; a spell exiled this way may be cast free if at least `castIfAtLeast` cards were exiled; the other exiled cards go to hand) |

Existing effects take more options: `counter` (`"unlessPays": "{4}"`, `"exilePermanentPlayable": true`), `search`
(`"count"` as a quantity, `"split": true` for one onto the battlefield tapped and the rest into the hand), `reanimate`
and `reanimateAll` (`"attachTo"`, `"setTypes"`, `"setSubtypes"`, `"abilities"`), `lookAtTop` (`"tapped"`,
`"rest": "shuffle"`), `exileTopPlayable` (a quantity, `"of": "target"`, `"payLife"`, `"forever"`, `"faceDown"`,
`"while"`), `returnFromGraveyard` (`"withCounter": kind`, `"amongDestroyed": true`), `become` (`"untilYourNextTurn"`, `"statsIfCreature"`),
`blink` (`"counters": n`), `flicker` (`"withCounter": kind`), `putFromHand` (`"orGraveyard"`, `"withCounter"`), `lookAtTop` (`"take"` as a quantity,
`"battlefieldIfYourTurn": true`), `mayCastFromGraveyard` (`"cost"` as an extra cost, `"finality": true`),
`emblem` (`"untilEndOfYourNextTurn": true`; the emblem keeps the colors of the spell that made it), `greatestManaValueInGraveyard` (`"times": -1` is honored),
`revealUntil` (`"battlefieldIf": filter`, `"castByDiscarding": true`; with `"castFree"`, `"creatureHasteAndSacrifice": true`: if you cast a creature
spell this way, it gains haste and "At the beginning of the end step, sacrifice this creature."), `copy` (`"notLegendary"`), `become` (`"powerFrom"`,
`"toughnessFrom"`, `"continuous"`, `"whileSource"`), `pump` (`"whileSource"`), `returnExiledWithThis` and
`searchExileWithThis` (`"count"`), `emblem` (`"untilEndOfTurn"`), and `whenYouDo` (`"about"`: what "that creature" is,
`"amount"`: worked out as the reflexive ability is created), `"carryExiled": true` (the cards this spell or ability exiled go with the
reflexive ability, so its target can use the filter `amongFound`: "target creature card exiled this way").

Subjects also: `created`, `found` (cards found by a search), `amassed`, `{ "discarded": filter }`,
`{ "each": filter, "controlledBy": "target" }`, `{ "each": filter, "exceptTargets": true }`.
Quantities also: `{ "discarded": f }`, `{ "graveyardsWith": 7 }`, `"manaSpent"`, `"returned"`, `{ "power": "attached" }`,
`{ "toughness": "self" }`, `{ "count": f, "controlledBy": "target" }`.
Quantities also: `"triggeredPlayerHandSize"`, `{ "opponentsWithHandAtMost": 1 }`, `"opponentsWhoLostLifeThisTurn"`, `{ "ownedInExile": f }`,
`"cardTypesExiledWithSource"`, `"opponentsCreaturesExiledThisTurn"`, `"yourCreaturesDiedThisTurn"`.
Conditions also: `"enduringStory"`, `"castFromGraveyard"`, `"giftPromised"`, `{ "targetControlledByYou": "target" }`,
`{ "drawn": 2 }`, `{ "attackingPower": 12 }`, `{ "resolvedThisTurn": 2, "exactly": true }`.
Conditions also: `{ "cardsLeftYourGraveyard": 3 }` (at least that many cards left your graveyard this turn), `{ "targetLostLife": "target" }`.
Filters also: `inHand`, `fromBattlefieldThisTurn`, `paidWithTreasure`, `chosenParity`, `sharesNameWithYourLegendary`, `lesserManaValueThanTriggered`, `notName`, `notZone`, `maxManaValueSpent`.

## More triggers, abilities and card-wide rules

Triggers: `permanentEnters` (any permanent matching `filter`), `leavesGraveyard`, `precombatMain`, `putIntoGraveyard`
(any permanent), `becomesTarget` (of an opponent's spell or ability), `activateAbility` (you activate an ability of a
`filter` source), `playerLosesLife`, `youSacrifice`, `creatureExiledInstead` (with the replacement below; its rest is an ability with `"partOfReplacement": true`), `chapter`.
Trigger options: `"batched": true` ("whenever one or more …"), `"counterKind": "any"`, and `"nth"` also counts
another player's draws (`opponentDraws`) and spells (`opponentCastsSpell`).

Activated abilities: `"equip": true` marks equip abilities written in a script (`Equip—{2}, Pay 2 life`, `Equip Wizard
{1}`, `Equip commander {3}`). A plain `Equip {N}` line is never scripted: the engine derives it, and a script copy would duplicate it. `"costReductionPer": filter`, `"discardFilter": filter` (the discarded card must match). Costs:
`sacrifice:artifact|creature`, `sacrifice:Goblin` (another permanent with that subtype).

Static abilities: `"grantsWard": "{1}"`, `"extraTriggers": true` (triggered abilities of affected permanents trigger an
additional time), `"graveyardAbilities": filter` (has the activated abilities of matching cards in your graveyard; `"allGraveyards": true` is every
graveyard, mana abilities included).
`spellCost` also takes a quantity as `amount`, `"firstOfTurn"` and `"grantsFlash"`. `"perTarget": filter` (API 64): the amount is taken once for each different target of the spell that matches the filter ("costs {1} less for each creature it targets"). With `"extraTargetCost"`, only the targets that can be paid for are counted.

Card-wide rules: `"gift": "Treasure"` (or a token), `"flashIf": condition`, `"attackTax": "{1}"` with `"attackTaxIf"`,
`"additionalLandPlayIf"`, `"entersTappedUnless"`, `"equipDiscount": 2`, `"freeFirstEquipIf"`, `"manaOnlyForAbilitiesToo"`,
`"chooseOnEnter": "oddOrEven"`, `costReduction` with `"powerFilter"`, and `replaces` also `DrawTwoExceptFirstInDrawStep`
and `OpponentsCreaturesExiledInsteadOfDying`. Storied is a keyword: with three or more artifacts, legendaries and/or
Sagas, its controller has an enduring story for the rest of the game.

Counters with rules of their own: hone counters on an Equipment give the equipped creature +1/+0; trample counters give
trample. Counter kinds `flood`, `supply` and `coin` can be named as `kind`.

## The Ring, phasing, cascade and evasion

- `{ "ringTempts": true }`: the Ring tempts you; you choose a Ring-bearer. With 1 or more temptations it can't be
  blocked by creatures with greater power; 2: whenever it attacks, draw then discard; 3: creatures blocking it are
  sacrificed at end of combat; 4: when it deals combat damage to a player, each opponent loses 3 life. Trigger
  `ringTempts` ("whenever the Ring tempts you"), quantity `"ringLevel"`.
- `{ "phaseOut": subject }`: phases out until its controller's next untap step (with what's attached to it).
- `"cascade": 2` (card-wide): cascade instances. Without it, the count comes from the rules text ("Cascade, cascade" is two). `"minimumBlockers": 3`: can't be blocked except by that many creatures. `"cantBeBlockedUnlessAllBlock": true` (API 63): can't be blocked unless every creature the defending player controls blocks it; tapped creatures count too, so with one that can't block, it can't be blocked.
- Keywords `Islandwalk` (and the other landwalks), `Shadow`, `Ascend` (`"citysBlessing"` condition). Indestructible,
  lifelink and shadow counters give their keyword (a shadow counter also makes it a Wraith).
- `{ "playerProtection": true }`: you have protection from everything until your next turn.

More effects: `{ "castFromHandFree": filter, "maxManaValue": quantity }`, `{ "putFromHand": filter }`,
`{ "destroyAllBut": filter, "keep": 2 }`, `{ "handToBottom": 1 }`, `{ "tapAnyNumber": filter }` (then `"tapped"`),
`{ "opponentChooses": "prompt", "yes": [ … ], "no": [ … ] }`, `{ "castCopy": "target" }` (exile the card, copy it and
cast the copy free); `revealUntil` with `"from": "triggeredPlayer", "castFree": true`; `exileGraveyard` with
`"filter"` and `"playable"` (castable with mana of any type); `addMana` with `"times"`; `blink` with `"tapped"`; `pump`
with `"loseKeywords"`; `tokens` with `"attacking"`.
Triggers: `dealtNoncombatDamage`, `becomesBlocked`, `youScry`, `combatDamageToYou`, `finalChapterResolved`; option
`"exceptFirstInDrawStep"`. Abilities: `"modesOncePerTurn"`, `"extraModeIf"`, activated `"costReductionIf"` with
`"costReductionAmount"`. Card-wide: `"wardCost"` (a non-mana ward cost), `"othersEnterWithCounters"`,
`"chooseOnEnter": "payLifeOrTapped"` with `"enterLife"`, `costReduction` with `"amountFrom"`, `replaces`
`FoodAlsoTreasure` and `CastCreaturesFromLibraryTop`, `manaRider` `LegendaryUncounterable`. Costs:
`sacrifice:legendary artifact`. Quantities: `"greatestPower"`, `"greatestToughness"`, `{ "greatestAmongOpponents": f }`,
`{ "countersAmong": f, "kind": "lore" }`, `{ "countersAmong": f, "controlledBy": subject }` (API 68: the counters on the matching permanents those players control), `"otherSpellsManaValue"`, `"milledManaValue"`, `"tapped"`,
`{ "count": f, "controlledBy": "triggeredPlayer" }`. Conditions: `"opponentHasMostLife"`, `{ "attackersExactly": 1 }`,
`{ "attackedWith": 2 }`. Filters: `maxToughness`, `notChosenType`, `leastPower`, `damagedThisTurn`, `blockingSource`,
`dealtCombatDamageToYou`, `maxManaValueTriggerAmount`.

## Mana abilities with choices and costs, linked abilities

- `extraMana` entries also take `"oneOfEach": true` (one mana of each of its `types` at once, instead of `amount` mana of one type)
  and `"combination": true` ("add two mana in any combination of …": the player chooses
  each mana; the payment screen offers the combinations), `"lifeCost": 1` ("{T}, Pay 1 life: Add …") and `"rider"`
  (a mana rider for that ability only, e.g. `LegendaryUncounterable`).
- `{ "exile": "target", "linked": true }` with a `"leaves"` trigger doing `{ "returnLinkedExiled": true }`: the
  two linked abilities of "exile … / when this leaves the battlefield, return the exiled card" (rule 607). If the
  permanent left before its exile ability resolved, the card stays exiled.
- `{ "returnLinkedExiled": true, "to": "hand" }`: the exiled card goes into its owner's hand instead of the battlefield, e.g. a
  hideaway card put into hand when the source leaves.
- `{ "cantBlockThisTurn": filter }`: a rules effect for the turn (creatures that arrive later are affected too). With
  `"otherThanTarget": true` (API 65), the creatures that match except the target; with `"controlledByTargetController": true` (API 65),
  only those the target's controller controls. With `"controlledBy": subject` (API 68), only those the players given by the subject control.
- `{ "unblockableByMostLifePlayer": "target" }`: choose a player with the most life or tied (you included); the
  creature can't be blocked by creatures that player controls this turn.
- Conditions `{ "triggered": filter }` (the object the trigger was about, checked on resolution); subject
  `{ "damagedThisWay": filter }`; quantity `"attached"` (Auras and Equipment attached by this effect).
- The free first equip (`freeFirstEquipIf`) is offered as a choice. Attack taxes are paid as attackers are declared;
  an unpaid declaration is made again, and players see what attacking costs.

## Ring-bearers, keyword counters, lasting control and more

- **The Ring**: trigger `ringBearerChosen` ("whenever you choose a creature as your Ring-bearer"); a `ringTempts` trigger is
  about the creature chosen that time, so `"if": { "triggered": { "other": true } }` reads "if you chose a creature other
  than this". Conditions `"ringBearer"` (this is your Ring-bearer) and `"hasRingBearer"`; quantity `"ringBearerPower"`.
  `ringTempts` and `youScry` triggers also work from the graveyard (`"fromGraveyard": true`).
- **Counters**: keyword counters `first strike`, `double strike`, `deathtouch`, `flying`, `haste`, `hexproof`, `menace`,
  `reach`, `vigilance` (and `verse`). `{ "counterChoice": ["first strike", "vigilance"], "what": "self" }` puts the chosen
  one; `{ "countersOfTriggeredKinds": "target" }` puts one of each kind a batched `countersPlaced` trigger saw.
- **Durations**: `pump` and `gainControl` take `"whileYouControl": true` ("for as long as you control this Saga/creature");
  `pump` takes `"untilYourNextTurn": true`.
- **Choices on resolution**: `{ "chooseEffect": [{ "text": "Lifelink", "effects": [ … ] }, …] }`; `mayPay` takes
  `"options"` (pay one of several costs) and `"else"`; `may` takes `"oncePerTurn"` ("do this only once each turn").
- **Library**: `{ "toLibrary": "target", "position": 2 }` (second from the top), `{ "revealTop": filter, "optional": true,
  "effects": [ … ] }` (the revealed card is `"found"`), `revealUntil` with `"count"`, `"tapped"` and `"rest": "graveyard"` or `"rest": "hand"` (all the revealed cards go to the hand),
  `{ "piles": 4, "opponentSeparates": true }`, `{ "guessTop": 2, "right": [ … ], "wrong": [ … ] }`,
  `{ "revealTopPutAny": quantity, "filter": f }`, `lookAtTop` with a quantity.
- **Name and reveal**: `{ "nameNonlandRevealTop": 4 }`: choose a nonland card name, reveal the top N cards of your library, put those
  with the chosen name into your hand and the rest into your graveyard.
- **Reveal each top card**: `{ "eachRevealsTopGraveyardOrDraw": true }` (API 64): each player reveals the top card of their library. You may
  put those cards into their owners' graveyards; if you don't, each player draws a card.
- **Damage**: `damage` with `"excessToController": true`, `{ "damageCantBePrevented": true }`; triggers
  `excessNoncombatDamage` (amount: the excess) and `dealsDamageTo` (this creature dealt damage to a `filter` creature; a planeswalker
  filter works too, and the triggered object is the damaged permanent).
- **Combat**: `{ "goad": "target" }`, `{ "removeFromCombat": "self" }`, keywords `Must be blocked`, `Can't be blocked by more
  than one`, `Nonbasic landwalk`, `Assigns damage by toughness`, `Untaps by removing counter`; condition
  `{ "equippedInCombatWith": filter }`; trigger `equippedBlocksOrBlocked` with `{ "loseAllAbilities": "triggered" }`.
- **Protection**: `{ "protectionFromChosenType": "target" }`, `{ "protectionFromColorsOf": "target", "what": subject }`; card-wide
  `"protectionFromSubtypes": ["Demon", "Dragon"]` (protection from creature types: damage, enchanting/equipping, blocking and
  targeting by sources with any of them, as they last existed).
- **Triggers**: `tokenCreated` (each token), `youAttackPlayer` (once per player attacked; amount: how many attackers matched
  `filter`), `becomesTargetOfSpell`, `permanentBecomesTarget` (of an opponent's spell or ability), `phasesIn`; cast triggers
  take `"spellTargets": filter`.
- **Targets**: `"upTo": quantity` repeats a requirement ("up to X target creatures"), `targetRule: "sameController"`, kind
  `spellOrPermanent`, filters `historic`, `lesserPower`, `greaterPower`, `powerIsX` (X is announced first),
  `maxPowerTriggered`, `blockedOrBlockedByLegendary`, `sharesColorWithYourLegendary`, `noSharedCreatureType`,
  `damagedThisTurnByYourSpider`; subject `{ "each": f, "attachedTo": "target" }`.
- **Conditions**: `{ "yourCreaturesDied": 1 }`, `{ "sacrificedThisTurn": filter }`, `{ "sacrificed": filter }` (the
  sacrificed creature), `"yourPermanentLeft"`, `"attackedThisTurn"`, `"greatestPower"`, `"triggeredPlayerAttackedYou"`,
  `"triggeredPlayerIsYou"` (the player the event happened to is you: `"when": "triggeredPlayerIsYou"` on
  `creatureCombatDamageToPlayer` is "whenever a creature deals combat damage to you").
- **Quantities**: `{ "sum": [ … ] }`, `"permanentsSacrificedThisTurn"`, `"sacrificedThisWay"`, `"amassedPower"`,
  `{ "graveyard": f, "of": "target" }` / `"of": "affected"` (the player being affected).
- **Delayed and remembered**: `{ "atNextEndStepOf": "opponents", "effects": [ … ] }` (chooses an opponent; triggers at their
  next end step), `copy` with `setPower`, `setToughness`, `setColors`, `setTypes`, `setSubtypes`, `addKeywords`,
  `abilities`, `tapped`, `attacking`, `atNextEndStep` and `atNextEndStepUnless`; `exileTopPlayable` with `"whenPlayed"`;
  `{ "noteCreatureType": true }`; `{ "moveCounterOfEachMissingKind": … }`, `{ "moveCounters": …, "then": [ … ] }`;
  `{ "sacrificeAnyNumber": filter }`; `{ "exileHandDownTo": 4, "who": "targetController" }`.
- **Costs**: `sacrifice:Food*3` (three Foods), `exileGraveyardCards:3`. Abilities: `{ "abilityCost": { "sources": filter,
  "amount": 1, "equipOnly": true } }` ("activated abilities of Foods you control cost {1} less", "equip abilities you
  activate cost {1} less").
- **Card-wide**: `"opponentsCantGainLife"`, `"cantBeCopied"`, `extraMana` with `"colorsAmongGraveyardLegends"`, and
  `replaces` `ExtraFoodWithTokens`, `DrawTwoWithEmptyHand`, `DoubleLifeGainAtFiveOrLess`, `KeepGreenMana`,
  `ExtraCounterOnArmiesGoblinsOrcs`, `PreventDamageToSelfDuringYourTurn`, `EquipAtInstantSpeedOnYourTurn`,
  `ExtraTriggersFromLegendariesAndArtifactsMoving`, `AnyManaForItsAbilities` (also: it has the activated abilities of
  opponents' lands, which can't be activated unless they're mana abilities).
- A legendary instant or sorcery can be cast only with a legendary creature or planeswalker. "A deck can have up to nine
  cards named …" raises the copy limit; enters abilities that refer to X use the X the permanent was cast with.
- `{ "simultaneously": [ … ] }`: several effects that are one event ("put a +1/+1 counter and a lifelink counter on it",
  "each deal damage"), so "one or more" triggers see it once.
- Replacement effects on tokens and counters ("twice that many", "plus an additional Food", "a Food and a Treasure",
  "that many plus one") each apply once per permanent that has them; when more than one kind applies, the affected
  player chooses the order (rule 616.1). Damage doublers stack the same way. Quantities about a target that changed zones
  use the object as it last existed (a spell returned to hand keeps the mana value it had with its X).

## Combat requirements and restrictions

- Keywords (give them with a static `"keywords"`): `Can't attack alone`, `Can't block alone` (rule 506.5: only together with
  another attacking / blocking creature), `Can only attack alone` (it can't attack in the same declaration as another creature,
  rule 506.5; `{"static":{"affects":"self","keywords":["Can only attack alone"]}}`), `Can block any number of creatures` (it divides its combat damage among the attackers
  it blocks as its controller chooses, rule 510.1d), `All creatures able to block it do so` (also `Lure`: each creature able to
  block it has a requirement to block it). Blocks and attacks must obey as many requirements as possible without breaking a
  restriction (rules 508.1d, 509.1c), worked out exactly together with menace, "can't be blocked by more than one", "must be
  blocked", "attacks each combat", goad and the effects below.
- Card-wide `"cantAttackUnlessDefenderControls": filter` ("can't attack unless defending player controls an Island"): it can't
  attack a player who controls none, nor that player's planeswalkers.
- Card-wide `"attackCostReturn": filter` (API 63), "can't attack unless you return a [filter] you control to its owner's hand": a cost
  paid as attackers are declared (rule 508.1g). For each declared attacker with it, you choose one matching permanent you control (a
  different one each time) and it goes to its owner's hand. If you can't choose one, or don't, the declaration is made again; after
  five tries, the attackers that need one are left out. A creature returned this way doesn't attack. Attack requirements don't apply
  to such a creature.
- `{ "attacksYouThisTurn": "target" }`: the creature attacks the controller of this effect this turn if able (only attacking
  that player obeys it; never paid for, never against a restriction).
- `{ "skipNextUntap": subject }`: it doesn't untap during its controller's next untap step; with `"player": "target"` during
  that player's next untap step instead (Sleep). Either way the effect ends with that untap step.
- Triggers `blocksOrBlockedBy` ("whenever this creature blocks or becomes blocked by a creature") and `blocksCreature`
  ("whenever this creature blocks a creature"): once per creature on the other side, which is `"triggered"`. `blocks` triggers
  once however many creatures it blocks.
- Trigger `attacksPlayerUnblocked`: "whenever this creature attacks a player and isn't blocked". It is checked once blockers are
  declared, for attacks on a player (not on a planeswalker); the triggered player is the defending player.
- Effect `{ "assignsNoCombatDamageThisCombat": true }`: the source assigns no combat damage this combat (its combat damage is
  0). The effect lasts for that combat only.
- Filter `blockingSource` (creatures blocking the source) uses last known information when the attacking source has left the
  battlefield this combat (for example, it was sacrificed as a cost): the creatures that blocked it when it left still count.
  A blocker that leaves the battlefield or is removed from combat drops out.
- `{ "tapAllToDamage": filter, "to": "target" }`: taps all your untapped permanents matching the
  filter; each one tapped this way deals damage equal to its power to the target creature, which deals damage equal to its
  power divided as its controller chooses among them, all at once.
- Filter `"toughnessLessThanPower": true`: toughness less than the source's power (last known if it left the battlefield).
- An Aura's `aura` target with a filter (`{ "kind": "creature", "filter": { "tapped": true } }`, "enchant tapped creature") is
  checked as it is cast and all the time it is attached: once its object no longer matches, the Aura is put into its owner's
  graveyard (rules 303.4d, 704.5m).

## Multiplayer and commander rules

- **The monarch** (rule 724): `{ "becomeMonarch": "you" | "target" | "triggered" }` ("its controller becomes the monarch");
  `{ "exileUntilOpponentMonarch": "target" }`; conditions `"monarch"`, `"noMonarch"`; trigger `monarchEndStep` ("at the beginning
  of the monarch's end step", the monarch is `"triggeredPlayer"`); static `"givesControlToMonarch": true`. The monarch's own
  triggered abilities (draw at the end step, losing it to combat damage) are built in, and a player tag shows who has it.
- **Attack restrictions**: static `"cantAttackYou": true`, effects `{ "cantAttackYouThisCombat": "triggeredPlayer" }`,
  `{ "cantAttackPlayerThisTurn": "target" }`, `{ "playerMayPay": quantity, "who": subject, "ifNot": [ … ] }` ("may pay {X}. If they
  don't, …"); card-wide `"cantAttackIfPowerAboveHandSize"`. The keyword `Attacks each combat` can be granted.
- **Lingering restrictions** (effect `restrict`): `{ "restrict": subject, "goad": true, "cantAttackYou": true, "cantBlockYourCreatures": true }`.
  When it resolves, each permanent on the battlefield that the subject matches is goaded by you, can't attack you or planeswalkers you
  control, and/or can't block creatures you control, for as long as it stays on the battlefield. With `"whileCounter": "duty"` (a counter
  kind) the restrictions last only while it has a counter of that kind.
- **Goad while the source stays**: `{ "goad": "target", "whileSource": true }`: the goad lasts as long as the source stays on the
  battlefield, not until your next turn.
- **Counters and goads** (effect `eachPlayerMayPutCounters`): `{ "eachPlayerMayPutCounters": 1, "goadThem": true, "cantAttackYou": true }`.
  In APNAP order, each player who controls a creature may choose one of their creatures to put that many +1/+1 counters on. With
  `"goadThem"`, the creatures that got counters are goaded by you until your next turn. With `"cantAttackYou"`, each other player who put
  counters can't attack you until your next turn.
- **Voting** (rule 701.38): `{ "vote": ["option a", "option b"], "secret": true }`, or `"vote": "player"` / `"vote": "creature"` (with
  `"filter"`). After it: condition `{ "moreVotes": 0 }` (strictly more votes than every other option), quantity `{ "votes": 1 }`,
  `"votesReceived"` (for the player being affected), `"opponentsVotedOtherwise"`, subjects `opponentsWhoVotedWithYou` and
  `youAndOpponentsWhoVotedWithYou`, effects `{ "stunVoted": true }` and `{ "votersGiveCreatures": 0 }`. Trigger
  `playersFinishVoting` (it knows every vote). Effect `{ "gainVotersPermanents": 1 }` (after a `vote`): for each vote for option 1,
  the spell's controller chooses a permanent the voter owns (whoever controls it) and gains control of it indefinitely.
- `"vote": "anotherPlayer"`: like `"vote": "player"`, but each voter votes for a player other than themselves.
- **Secret choices** (effect `secretlyChoose`): `{ "secretlyChoose": ["option a", "option b"], "who": "opponents" }` (`who` defaults to
  `"opponents"`). Each player in APNAP order picks an option that the others don't see. Once all have picked, every pick is shown, and the
  picks count as votes, so conditions `{ "allChose": 0 }` (every voter picked the option with index 0; the first option is 0) and
  `{ "playerChose": 1 }` (the affected player picked option 1) can read them.
- `{ "eachPlayer": [ … ], "who": subject, "onlyIf": condition }`: each player does the effects as "you"; with a single `may`, every
  player decides first. `{ "repeat": quantity, "effects": [ … ] }` ("for each …, do this"). `{ "chooseOpponent": true }` then subjects
  `chosenPlayer` / `youAndChosenPlayer`; `{ "choose": filter, "chooser": subject }` then subject `chosen`.
- **Mana**: `extraMana` entries take `"commanderIdentity"`, `"opponentsLands"` (any color a land an opponent controls could produce),
  `"yourLands"` (any type a land you control could produce), `"damage": 1`, `"gainLife": 1`, `"while": condition`, and the riders
  `Uncounterable`, `InstantOrSorceryUncounterable`, `ScryIfSharesTypeWithCommander`. `{S}` in activation costs is paid with mana from
  a snow source. A land given a basic land type has its mana ability.
- **Entering**: `"chooseOnEnter": "revealOrTapped"` with `"enterReveal": filter`; `"entersTappedUnless": { "opponents": 2 }`; `"entersPrepared": true` (see the preparation cards above);
  `"startsOnBattlefield"` with `"startsIfNotStartingPlayer"`, `"startsWithCounter"`, `"startsExilingFromHand"`;
  `"graveyardEnterBonus": filter` (while this card is in your graveyard, those enter with an additional +1/+1 counter).

## Casting

Card-wide: `"multikicker"`, `"replicate"`, `"squad"`, `"dash"`, `"splice"`, `"miracle"` (costs), `"storm"`, `"undaunted"`, `"delve"`,
`"conspire"`, `"payXLife"`, `"entersWithXCountersTimes": 2`, `"flashbackExtra"` (non-mana flashback costs), `"flashbackExilesX"`,
`"flashbackReduction"` (quantity), `"devour": 3` with `"devourFilter"`, `"exert": true` with `"exertIf"`, `"cantBeSacrificed"`.
Split cards describe their halves under `"split": [ { … }, { … } ]`; an aftermath half is cast only from the graveyard. Two halves that are
both permanents make a Room (see "Rooms, dread, rule flags and face-down effects" below). A split card with the Fuse keyword can be cast
from its owner's hand with both halves; nothing to script beyond `"split"`.
Quantities `"timesKicked"`, `"squadPaid"`. Trigger `castThis` ("when you cast this spell"), `cycled` ("when you cycle this card",
amount: X), `exerted`. Cycling costs may include `{X}`. `"modesRepeat": true` ("you may choose the same mode more than once").

## More effects

`hideaway` and `playHiddenFree`, `regenerate` (and `destroy` with `"noRegeneration"`), `populate`, `becomeRenowned`,
`becomePrepared` and `becomeUnprepared`, `empowerJace` (see the preparation cards and Empower Jace above),
`preventDamage` (`"toYou"`, or with `"combatOnly"`, `"dealtBy"`, `"sources"`), `tripleDamage`, `cantLoseThisTurn`,
`ownersGainControl`, `protectionFromOpponents`, `drawUpTo`, `exileTopFaceDown` and `playOneExiledFree`, `takeCountersOfTriggered`,
`moveAllCounters`, `mayBounceSharingType`, `copyTriggeredAbility`, `swapGraveyardAndBattlefield`, `temptingOfferSearch`,
`copyEachYouControl`, `opponentsExileGreatestPower` (with `"damageIf"`), `copyIfOpponentsTopSharesType`, `suspendWhenResolves`,
`bounceSameManaValue`, `atNextEndStepAbout`, `destroyPowerAbove`, `exileFromGraveyardChosen` (then subject `exiled`),
`returnFromGraveyardAll`, `thisSpellToLibraryBottom`, `exileThisSpell`. Options: `castFromGraveyard` takes `"of"`, `"free"`,
`"maxManaValue"`, `"card"`, `"fromMilled"` (only among the cards milled this way) and `"anyMana"` (mana of any type can be spent to cast it); an instant or
sorcery cast with `castFromGraveyard` is exiled instead of going to a graveyard; `search` takes `"shareLandType"`, `"withExiled"` and
`"mayBattlefieldIf": condition` (decided once the card is found: if the condition holds, you may put that card onto the battlefield
tapped; if you don't, it goes into your hand); `returnFromGraveyard` takes `"differentManaValues"` and `"anyGraveyard"`; `revealUntil` takes
`"attachTo"`; `reanimate` takes `"counterKinds"`; `may` takes `"else"`; `atNextUpkeep` takes `"yours"`, `"theirs"`, `"player"` and `"unlessPaid"`; `mayPayX`
takes `"max"`; `piles` takes `"revealed"`; `exileTopPlayable` takes `"anyMana"` and several libraries; `tokens` takes `"size"` (an X/X
token); copies take `"exileAtEndOfCombat"`; `exileUntilLeaves` takes `"castable"`; `returnFromGraveyardAll` takes `"who"` (API 62, e.g.
`"everyone"`: the cards are returned from that player's graveyard, all at once).

Triggers: `opponentSacrifices`, `opponentActivatesAbility`, `opponentTapsArtifactForMana`, `creatureLeaves`, `creaturesAttackOpponent`
(subject `attackersOfTriggered`), `playerAttacks` (amount: creatures attacking you), `youActivateNonManaAbility`,
`damageToYouPrevented`. Static abilities: scope `permanents`, `"goads"`, `"protectionFromRingBearers"`, `"fromGraveyard"`,
`spellCostIncrease`. Keywords: `Split second`, `Skulk`, `Exalted`. Conditions: `"exertedThisTurn"`, `"renowned"`, `"prepared"`,
`"triggeredPlayerMostLife"`, `"castDuringMainPhase"`, `"triggeredHadCounters"`, `"hasAnyCounters"`, `{ "cardTypesInGraveyard": 4 }`,
`{ "opponentHasMore": "life" | "creatures" | "lands" | "cards" }`, `{ "enteredThisTurn": filter }`, `{ "opponents": 2 }`. Filters:
`renowned`, `attackingYou`, `fromGraveyard`, `hasX`, `castFromHand`, `exiledWithSource`, `manaValueIsX`,
`sharesCreatureTypeWithTriggered`; target kind `exiledCard`, target option `controlledByDefendingPlayer`. Costs: `returnExiled:creature`.
Quantities: `{ "attackingPower": filter }`, `"cardsInAllHands"`, `{ "damageTakenThisTurn": "target" }`, `{ "greatestPowerOf": "target" }`,
`"greatestCommanderManaValue"`, `"otherAttackersSharingType"`, `"opponentCount"`, `"affectedHandSize"`. Subjects: `playerToYourRight`,
`yourRingBearer`, `attackers`, `lastControlled`, `opponentsDamagedBySameName`. Replacements: `OpponentsCantLoseYouCantWin`,
`DamageCantReduceYourLifeBelowOne`, `StealsOpponentsExtraDraws`, `LookAtLibraryTop`, `PlayLandsFromLibraryTopWhileBehind`.

## Damage events, prevention and redirection

- **One damage event**: damage dealt at the same time (combat damage, "each creature and each player", a fight, divided damage, effects
  inside `simultaneously`) is one event. Before it's dealt, each part meets the replacement and prevention effects that apply to it; when
  several do, the affected player (or the affected permanent's controller) chooses their order (rule 616.1), and each applies once.
- **Prevention**: `preventDamage` with no qualifier prevents all (combat, with `"combatOnly": true`) damage this turn (Fog); qualifiers
  combine: `"dealtBy"`, `"sources"`, `"toYou": true`, `"toYourCreatures": true` ("to you and creatures you control": creatures that come
  under your control later in the turn too). With `"to"`: `"putCounters": true` ("if damage would be dealt to that creature this turn,
  prevent that damage and put that many +1/+1 counters on it": a replacement, so the counters are put as the damage is prevented);
  `"fromOpponents": true` (only damage from sources an opponent of the effect's controller controls); `"whenCreatureDamagePrevented":
  [effects]` with `"whenPreventedText"` ("whenever damage from a creature is prevented this way, …": a delayed triggered ability for
  the rest of the turn about the creature that would have dealt the damage, subject `"triggered"`; the text is its rules text).
  `"next": N` (a quantity, with `"to"`; the target may be a player): prevent the next N damage that would be dealt to that object or
  player this turn. The shield is used up after N damage is prevented.
  `"untilYourNextTurn": true` with `"to"` or `"dealtBy"`: the shield lasts until your next turn begins, not only this turn.
  Static: `"preventDamage": "all" | "noncombat"` (to the affected permanents, e.g.
  `"affects": "equipped"`). Replacements: `PreventOneDamageFromOpponentsSources` ("if a source an opponent controls would deal damage to
  you, prevent 1 of that damage", per source and event), `PreventDamageRemoveCounters` ("prevent that damage and remove that many +1/+1
  counters from it").
- **Redirection**: `{ "redirectDamage": 2, "to": "target" }`: "the next 2 damage that a source of your choice would deal to you and/or
  permanents you control this turn is dealt to [target] instead". The source is chosen as it resolves (a permanent, a spell, or an
  object referred to by something on the stack); the shield lasts across damage events until used up; when one event has more of it,
  its controller chooses which damage is redirected.
- **Dividing**: `divideDamage` and `distributeCounters` are divided as the spell is cast or the ability is put on the stack (rule 601.2d,
  at least 1 to each target, so no more targets than the amount); on resolution, what was assigned to a target that became illegal isn't
  dealt. `{ "divideEvenly": "X" }` ("X damage divided evenly, rounded down, among any number of targets") divides as it resolves, among
  the targets still legal. Card-wide `"extraTargetCost": 1`: "this spell costs {1} more to cast for each target beyond the first" (no
  more targets than can be paid for). A string instead, such as `"extraTargetCost": "{2}{R}"`, is that colored cost for each extra
  target (colored strive).
- **Randomness**: `discard` with `"random": true` ("discards N cards at random", all of them if fewer); `{ "destroyRandom": "eachTarget" }`
  ("destroy one of them at random", among the targets still legal).
- **Triggers**: `dealsDamageToOpponent` ("whenever this creature deals damage to an opponent", combat or not; `triggeredPlayer` is that
  player), `becomesTargetOfAny` ("when this becomes the target of a spell or ability", anyone's), `attachedBecomesTarget` ("when enchanted
  creature becomes the target of a spell or ability"), `counterRemoved` (once for each counter removed; `"counterKind"`, default +1/+1; `"batched": true` is once per removal event, "one or more
  counters are removed", with the amount the number removed),
  `playerTapsLandForMana` ("whenever a player taps a land for mana": not a mana ability, it goes on the stack, also when lands are tapped
  while paying). With `"filter"` (API 61), only the land the filter matches; `{ "self": true }` is "this land".
- **Static abilities**: `"loseKeywords": ["Flying"]` ("loses flying", in timestamp order with grants), `"cantActivate": true` ("its
  activated abilities can't be activated", mana abilities included).
- **Costs**: loyalty `-X` (X chosen as it's activated, at most its loyalty; `"X"` in its effects), card-wide `"xManaType": "{B}"` ("spend
  only black mana on X"), condition `{ "activatedThisTurn": 4 }` ("if this ability has been activated four or more times this turn",
  checked as it resolves).
- "Each player" and "each opponent" act in turn order starting with the active player (rule 101.4). "If this is untapped" uses the
  source as it last existed on the battlefield if it has left.

## Copies, libraries, continuous effects and visibility

- **Entering as a copy**: card-wide `"entersAsCopy": filter` ("You may have this creature enter as a copy of any creature on the
  battlefield"). As it enters, its controller chooses one matching permanent (not one entering at the same time) or none; it then
  has the copiable values of that object (rule 707.2: its printed values plus any copy effect on it, so copying a copy copies the
  original; never counters or other effects), including its "enters with counters" and "as this enters" rules and its enters
  triggers. It stays a card (copying a token doesn't make it a token). Choosing nothing leaves it as printed (Clone: a 0/0).
- **Auras entering without being cast** (any effect: `reanimate`, `reanimateAll`, `warpWorld` …): the player it enters for chooses
  what it enchants, among what its enchant ability allows that it isn't protected from and that isn't entering at the same time;
  with nothing legal it stays where it is (rules 303.4f–g).
- **Names**: `"chooseOnEnter": "cardName"` chooses any card name without looking at anything;
  `"lookAtOpponentsHandThenCardName"` first looks at an opponent's hand; `"nonbasicLandCardName"` offers only names of nonbasic land cards. Names come from the game's card database
  (`GameConfig.CardNames`) or, without one, from the cards the chooser knows of, so a hidden card is never given away.
- **Effects**: `{ "copySpell": "triggered", "eachOtherPlayer": true }` (each player other than the spell's controller copies it, in APNAP
  order; a spell that already left the stack is copied as it last existed there), `{ "warpWorld": true }` (each player shuffles their permanents into their library and puts that many back),
  `{ "rebuildLibraryFromExile": 7 }` (choose up to seven exiled cards and replace your library with them), `{ "exileGraveyardAndNamesakes": "target", "filter": f }` (the
  searcher may leave cards, rule 701.19b), `{ "searchThenNameCard": "triggeredPlayer", "filter": f }` (the searcher
  must find a card if there is one; the other player names a card without knowing it), `{ "playTopFree": true }` (reveal the top card,
  play it free or exile it; a land only on your turn with a land play left, and it counts as your land play), `{ "shuffle": "you" }`,
  `{ "opponentsCantCastSpells": true }` (this turn; "can't cast" also stops casting during an effect),
  `{ "opponentsCastOnlyFromHandUntilYourNextTurn": true }` (until your next turn, opponents can cast spells only from their hands).
- **Existing effects take more options**: `revealUntil` with `"rest": "shuffle"` and `"revealerPuts": true` (the revealing player puts
  the card onto the battlefield under their control), `revealTop` with `"else": [ … ]` (the revealed card is `"found"` there too),
  `reanimate` with `"addColors": ["B"]` ("is black in addition"), `become` with `"setColors"` (on a spell on the stack, the colors it has while it stays there), `reanimateAll` with `"from": "everyone"` and
  `"ownerControl": true`. `lookAtTop` with `"take": 0` only orders the cards.
- **Quantities**: `"halfLibrary"` (half the library of the player being affected, rounded down), `"otherCreaturesSharingType"` (in a static
  `pump`: worked out for each affected creature, counting other creatures sharing a creature type with it; changelings share every type).
- **Pump per object**: `{ "pump": [P, T], "what": subject, "perObject": true }` works out the quantities separately for each affected
  creature, with that creature as the subject. So `{ "count": filter, "controlledBy": "defendingPlayer" }` counts the permanents of the
  player that creature is attacking.
- **Statics and conditions**: `"setChosenLandType": true` (with `"chooseOnEnter": "basicLandType"`: the land's land type becomes the chosen
  one; it loses its old land types and the abilities of its rules text and has the new type's mana ability, rule 305.7);
  condition `{ "topOfLibrary": filter }`.
- **Copy spell options**: `{ "copySpell": "triggered", "by": subject }` makes the subject (e.g. `"triggeredPlayer"`) the player who copies
  the spell and controls the copy. `{ "copySpell": "self" }` copies this spell while it resolves.
- **Visibility (card-wide)**: `"opponentsPlayWithHandsRevealed": true` (its controller sees its opponents' hands) and
  `"playWithTopCardRevealed": true` (every player sees the top card of its controller's library).
- **Triggers**: `enchantedControllersUpkeep` ("at the beginning of the upkeep of enchanted creature's controller") and
  `enchantedControllersDrawStep` (API 65, the same at the draw step). That player is `"triggeredPlayer"`, and the enchanted
  permanent is the `"triggered"` object. **Filters**: `"notColors": ["B"]` ("nonblack"); with `cantBeBlockedBy` it reads "can't be blocked except by black
  creatures".
- **Tokens** take `"powerFrom"` / `"toughnessFrom"` (a characteristic-defining ability, e.g. "equal to your life total"). Such abilities
  work in every zone (rule 604.3): a card in a hand, library, graveyard or exile, or a spell, has the power and toughness they define.

## Costs, filters, triggers and effects for graveyard, blocking and targeting rules

- **Costs**: `sacrificeAny:creature` / `sacrificeAny:Goblin` is "sacrifice a creature / a Goblin" (the source may sacrifice itself;
  `sacrifice:…` is still "another"), and `exileGraveyardCards:1:creature` exiles a card of that kind from your graveyard (the source,
  if it is in the graveyard, never pays for itself; without a kind, any card).
- **Filters**: `"chosenName": true` (has the name the source chose as it entered: `chooseOnEnter: "cardName"`; the effect only reaches
  what matches, so a name that no land has does nothing), `"manaValueIsTriggerAmount": true` (mana value exactly the amount the
  ability is about, for a reflexive ability made with `"amount": "X"` after `mayPayX`), `"self": true` (only the source).
- **Conditions**: `"attackedOrBlockedThisTurn"` (the source attacked or blocked this turn). **Quantities**: `{ "halfUp": quantity }`
  (half, rounded up, rule 107.1a; with `eachPlayer` the quantity is the player's own: `"life"`, `"handSize"`, a `count`).
- **Triggers**: `youBecomeTargetOfOpponent` (you become the target of a spell or ability an opponent controls; once however often) with
  the effect `{ "counterTriggeringUnlessPays": "{1}" }` (counters that spell or ability unless its controller pays); `discardedByOpponent`
  ("when a spell or ability an opponent controls causes you to discard this card": the card's own ability, it triggers from the
  graveyard it went to, with an intervening `"if"` as usual); `dealtDamage` (this creature is dealt damage, combat or not; once for each
  source; amount: the damage); `attachedBlocks` ("when enchanted creature blocks", once however many it blocks; the creature is
  `"triggered"`); `permanentDies` (any permanent put into a graveyard from the battlefield that matches `filter`, e.g. a creature or
  a planeswalker you control: `{ "anyOf": [{ "types": ["creature"] }, { "types": ["planeswalker"] }] }`). An emblem's "at the beginning
  of your upkeep / beginning of combat / end step" abilities trigger like those of your permanents.
- **Effects**: `pump` takes `"cantBeBlockedBy": filter` (until end of turn, creatures matching the filter can't block it: `{ "maxPower": 2 }`;
  "can't be blocked except by Spirits" is `{ "notSubtype": "Spirit" }`, also card-wide as `"cantBeBlockedBy"`); `damage` takes
  `"cantBePrevented": true` (only that damage, rule 615.12); `{ "ignoreHexproof": true }` (until end of turn your spells and abilities can
  target hexproof opponents and their hexproof creatures; the card-wide `"ignoresOpponentsHexproof"` does it while you control the permanent); `{ "mayCastFromGraveyard": filter }` (until end of turn you may cast
  matching spells from your graveyard, paying their costs; they go to the graveyard as usual); `exileTopPlayable` takes `"castOnly": true`
  (spells only, no lands); `reanimate` takes `"exileIfLeaves": true` ("if it would leave the battlefield, exile it instead of putting it
  anywhere else") and counter kinds `corpse` and `gold` exist; `lookAtTop` takes `"required": true` ("put one of them into your hand",
  no "may").
- **Card-wide**: `"uncounterableIfXAtLeast": 5` ("if X is 5 or more, this spell can't be countered"), `replaces` `LandsFromGraveyard`
  ("you may play lands from your graveyard", not limited to one per turn beyond the land plays).
- **Keywords**: `Can attack as though it didn't have defender`; `Can block an additional creature each combat` (up to two attackers; the
  search for the most requirements to obey counts such a creature as blocking one, so a second block that would alone satisfy one more
  requirement isn't demanded, though it is always allowed).

## Continuous copies, state triggers, counter bans and more

- The keyword `Can attack as though it didn't have defender` (above) is granted with a static ability, e.g. with
  `"while": { "sourceIs": { "anyOf": [{ "enchanted": true }, { "equipped": true }] } }`.
- **Condition** `"dealtDamage"`: the source has dealt damage since it came to the battlefield ("as long as it hasn't dealt
  damage yet" is `{ "not": "dealtDamage" }`).
- **Quantities** `{ "greatestManaValue": filter }` (greatest mana value among matching permanents you control), `"-lifeGained"`
  (negated life gained this turn, for "-X/-X where X is the life you gained") and `"foundThisWay"` (cards a `lookAtTop` moved,
  usable as `{ "atLeast": "foundThisWay", "value": 1 }`; the subject `"found"` names them, so `whenYouDo` can be `"about": "found"`).
- **Continuous copy** ("As this Aura enters, choose a creature. Enchanted creature is a copy of the chosen creature", rule 613.1a):
  card-wide `"chooseOnEnter": "creature"` remembers a creature, and a static ability with `"copyOfChosen": true` and
  `"affects": "enchanted"` gives the enchanted permanent its copiable values. It follows the chosen creature while it stays on the
  battlefield and keeps the values it last had once it has left.
- **Counter on a permanent as it enters**: `"entersCounterOn": { "filter": { "types": ["artifact"] }, "kind": "phylactery" }` (one
  permanent you control matching the filter, chosen as this enters). Filter `"hasCounterKind": "phylactery"` matches permanents
  with a counter of that kind.
- **State triggers** (rule 603.8): `{ "trigger": "state", "when": condition, "effects": [...] }` triggers as soon as the condition is
  true and not again until it has left the stack, e.g. `"when": { "not": { "control": { "hasCounterKind": "phylactery" } } }`.
- **Counter bans**: effect `{ "cantHaveCounters": "target" }` (an object, or a player: "can't get counters") for as long as the
  source stays on the battlefield; `removeAllCounters` also works on players (poison and experience counters).
- **Replacement** `{ "exileUncastEntering": filter }` until end of turn: a matching card that would enter the battlefield without
  having been cast is exiled instead (it makes none of its entering choices).
- **One target per player** ("for each player, choose target permanent that player controls"): a target with `"perPlayer": true`
  becomes one requirement for each player who has a legal choice. `{ "sacrificeIt": "eachTarget" }` has each target's controller
  sacrifice it; subject `"sacrificers"` is the players who sacrificed a permanent this way; `{ "revealTopPut": filter, "who": subject }`
  has each of them reveal the top card of their library and put it onto the battlefield if it matches.
- `{ "exileLibraryAllBut": 1, "who": "target" }` exiles all but the bottom N cards of a library.
- `{ "blink": "self", "transformed": true }` exiles the subject and returns it transformed (a card that isn't double-faced stays exiled).
- A spell's additional cost that sacrifices or discards
  remembers the cards for `sacrificedPower`, `sacrificedToughness` and discard quantities.

## Combat, costs, filters and targeting

- **Block tax** (card-wide): `"blockTax": "{1}"` with `"blockTaxIf": "attacking"` ("as long as this creature is attacking,
  creatures can't block unless their controller pays {1} for each of those creatures"). Every permanent whose condition holds adds
  its tax; the defending player pays it for each blocking creature as blockers are declared (rules 509.1d, 509.1h-i), activating
  mana abilities as needed; a declaration that isn't paid for is made again (after a few, no blocks). While blocking costs
  something, no blocking requirement has to be obeyed (509.1c: a requirement is never paid for); the block request carries
  `TaxPerBlocker`. Together with `"attackTax": "{1}", "attackTaxIf": "untapped"` this gives both taxes.
- **Keyword** `Can block only creatures with flying` (grant it with a static `"keywords"`): a blocking restriction; requirements to
  block an attacker it can't block don't apply to it.
- **"Attacks alone"**: `{ "attackersExactly": 1 }` counts every attacking creature, whoever controls the ability; all attackers are
  declared before any attack trigger looks at the attack.
- **Costs**: `tapPermanents:2:artifact` ("tap two untapped artifacts you control"; `artifact|creature` for either kind): any
  untapped matching permanents you control, the source included, summoning sick or not (rule 302.6 is only about {T});
  `exileGraveyardCards:1:instant|sorcery` takes several card types. A spell's `additionalCost` takes `"exileGraveyard": 2` with
  `"exileGraveyardFilter": filter` ("as an additional cost to cast this spell, exile two creature cards from your graveyard").
- **Filters**: `"without": ["Flying", "Reach"]` (has none of them: `"cantBeBlockedBy": { "without": ["Flying", "Reach"] }` is "can't
  be blocked except by creatures with flying or reach"), `"powerNotEqualToughness": true`, `"notOwnedByYou": true` ("a permanent
  owned by another player", tokens included), `"notTriggered": true` (not the object the trigger is about: "+1/+1 for each other
  creature you control"), `"maxManaValueX": true` (mana value X or less, X being the resolving spell's) and `"targetsYou": true` (a
  spell with the ability's controller among its targets: "target instant or sorcery spell that targets you", checked as it is cast
  and as it resolves).
- `bounceAll` returns everything at once (one event).
- **Targeting restriction** (card-wide): `"cantBeTargetedBy": filter`, matched against the spell or the ability's source (as it last
  existed if it left the battlefield), for every player: `{ "notColors": ["G"] }` is "can't be the target of nongreen spells or
  abilities from nongreen sources" (colorless ones included).
- **Conditional uncounterability** (card-wide): `"uncounterableIf": condition` ("Spell mastery — If …, this spell can't be
  countered"), checked whenever something tries to counter the spell, for its controller. Only the exact line "This spell can't be
  countered" makes a card uncounterable from its rules text.
- **Effects**: `{ "copySpell": "target", "counteredThisWay": true }` copies the spells an earlier `counter` of the same spell or
  ability countered, as they last existed on the stack (the copy's controller may choose new targets); `{ "changeTarget": "target",
  "to": "self" }` is "you may change a target of target spell or ability to this creature": its controller picks one of the
  targets (of any number) for which the source is a legal choice (meets that target's requirement, isn't chosen twice for one
  "target" word, keeps the rules between targets, rule 115.7), or none; nothing changes once the source has left the battlefield.

## "This" as one object, last known renown and "up to N" targets

- **"This" is one object** (rule 400.7): every effect that refers to the source (`"self"`, `"attached"`, "this card in your
  graveyard", `"whileSourceRemains"` and the like) only finds the object that triggered or was activated. If the source left its
  zone and came back before the ability resolves, it is a new object and the ability does nothing to it (a renown trigger
  puts no counters on a creature flickered in response; a second "exile this, then return it transformed" does nothing).
  An effect of the ability that moves its own source can still find the object it became, so later effects follow it:
  `[{ "blink": "self" }, { "counters": 1, "what": "self" }]` puts the counter on the returned permanent. Delayed abilities
  created by a permanent's ability ("at the beginning of the next upkeep, …") remember the object that created them.
  Scripts don't need workarounds such as `"if": { "not": "transformed" }` for this any more (they stay harmless).
- **`"renowned"` uses last known information**: an intervening `"if": "renowned"` (or `{ "not": "renowned" }`) is checked on
  resolution against the source as it last existed on the battlefield if it left (rules 603.4, 608.2h).
- **"Up to N target …"**: a target with `"upTo": N` (a number or a quantity such as `"X"`) becomes N optional, different targets
  for spells, activated and loyalty abilities as well as triggered abilities. X is announced first (601.2b), so `"upTo": "X"`
  works with `{X}` in an activated ability's cost. A spell or ability whose only targets are "up to" ones can be cast or
  activated, and a trigger put on the stack, with no legal target at all. Effects use `"eachTarget"` (or `"target"`,
  `"target2"`, …). Writing the target out N times with `"optional": true` works the same way.

## Replacement effects, damage prevention and life

- **Prevention shield on one object**: `{ "preventDamage": true, "to": "target" }` (any subject, e.g. `"self"`): "prevent all damage that
  would be dealt to it this turn". The shield is on the object as it is now: if it leaves the battlefield and comes back it's a new object
  without the shield. Add `"combatOnly": true` for combat damage only. With `"untilYourNextTurn": true` it lasts until your next turn
  begins. Damage the object would deal is `{ "preventDamage": true, "dealtBy": "target", "untilYourNextTurn": true }`: "until your next
  turn, prevent all damage that would be dealt to and dealt by target permanent" is the two effects, one with `"to"` and one with `"dealtBy"`.
- **Damage plus N** (card-wide): `"damageBonus": { "sources": filter, "amount": 1 }` ("if another red source you control would deal damage
  to a permanent or player, it deals that much damage plus 1 instead": `"sources": { "colors": ["R"], "other": true }`). The filter's
  controller defaults to `you` and `other` excludes the permanent itself; a source that has just left the battlefield is judged as it last
  existed there, a spell as it is on the stack.
- **Prevent N of the damage to you** (card-wide): `"preventDamageToYou": { "sources": filter, "amount": 1 }` ("if a creature would deal
  damage to you, prevent 1 of that damage": `"sources": { "types": ["creature"] }`; the controller defaults to `any`). It applies once to
  each source's damage in each damage event.
- **Prevention options**: `preventDamage` also takes `"toYourPlaneswalkers": true` ("… and planeswalkers you control"), `"fromOthers": true`
  (only damage from sources you don't control) and `"immediately": true`. With `"whenPrevented"`, `"immediately"` makes those effects
  happen right after that damage event, not as a reflexive trigger.
- **Damage to you goes to one permanent**: `{ "damageToYouGoesTo": "target" }` (the subject's permanent on the battlefield, if any): for the
  rest of the turn, damage that would be dealt to you or to a permanent you control is dealt to it instead.
- **Damage doubled to opponents** (card-wide): `"doublesDamageToOpponents": true`: a source deals double damage to an opponent of this
  permanent's controller, whoever controls the source. `"doublesDamageToOpponentsAndTheirPermanents": true`: the same for permanents those
  opponents control.
- **Damage halved to you** (card-wide): `"preventsHalfDamageToYou": true`: if a source would deal damage to you or a permanent you control,
  prevent half that damage, rounded up.
- These, the damage doublers and the other prevention effects are ordered by the player being dealt damage (or the damaged permanent's
  controller) when more than one applies (rule 616.1); each applies once (rule 614.5).
- **Life gain replacements** (`replaces`): `DoubleLifeGain` ("if you would gain life, you gain twice that much life instead"),
  `OpponentsLifeGainBecomesLoss` ("if an opponent would gain life, that player loses that much life instead", lifelink included). With
  `ExtraLifeGain`, `DoubleLifeGainAtFiveOrLess` and these, the player who would gain life chooses the order (rule 616.1); once the gain
  has become a loss, the effects about gaining life no longer apply. A player who can't gain life gains (and loses) nothing.
- **Exile instead of dying** (`replaces`): `ExileInsteadOfDying` ("if this creature would die, exile it instead"), the creature's own
  ability (not while it has lost its abilities).
- **Tokens and "exile it instead"**: `exileUncastEntering` also exiles creature tokens that would be created (they cease to exist) unless
  its filter says `"token": false` ("nontoken creature"), and a copy of a permanent spell resolving wasn't cast either (rule 707.12).
- **Trigger** `endOfCombat`: "at end of combat" (the beginning of each end of combat step). **Condition**
  `{ "attackedThisCombatWithOthers": 2 }`: "if [this] and at least two other creatures attacked this combat" (declared as attackers this
  combat, even if they have left combat; this must be the object that attacked).
- **Effect** `{ "attacksSourceNextTurn": "target" }`: "[it] attacks [this planeswalker] during its controller's next turn if able" — a
  requirement for that creature during the next turn of the player controlling it as the effect happens, obeyed only by attacking this
  planeswalker (as the same object); it is never obeyed at the cost of a restriction.
- A planeswalker that is also a creature (an animated planeswalker) loses loyalty counters and has the damage marked on it (rules 120.3c,
  120.3e).

## Triggers and turn tracking (renown, blocks, targeting, last turn, damage this turn)

- **Triggers**: `becomesRenowned` ("when this creature becomes renowned") and `creatureBecomesRenowned` with a `filter` ("whenever a
  creature you control becomes renowned"; the watcher sees itself too; `"triggered"` is that creature): they trigger when a permanent
  goes from not renowned to renowned on the battlefield, whatever made it (`becomeRenowned`; renown itself stays a scripted
  trigger, rule 702.112). `creatureBecomesBlocked` with a `filter` ("whenever a creature you control becomes blocked"): once for each
  attacker as it becomes blocked, however many creatures block it (rule 509.3c); `"triggered"` is the attacker.
  `becomesTargetOfYours` with a `filter` ("whenever a creature an opponent controls becomes the target of a spell or ability you
  control"; subject: that permanent): spells and abilities the watcher's controller controls, as they are put on the stack and when
  one of their targets is changed to it. `permanentBecomesTarget` ("… of a spell or ability an opponent controls") now asks whether
  that spell or ability's controller is an opponent of the watcher's controller (multiplayer), and also sees changed targets.
- **Batching per player**: `"batchedPerPlayer": true` instead of `"batched": true` ("whenever one or more artifact creatures you
  control deal combat damage to a player"): once for each player the simultaneous events are about. `"batched"` alone stays once per
  event ("… to one or more players").
- **Batching per controller**: `"batchedPerController": true` instead of `"batched": true`: once for each controller of the card that
  the simultaneous events are about (the trigger's subject).
- **Conditions**: `{ "spellsCastLastTurn": 2 }` (a player cast that many spells during the previous turn, whoever's turn it was; usable
  as an intervening `"if"`), `"anotherCreatureEnteredLastTurn"` (you had another creature, not this object, enter the battlefield under
  your control last turn), `{ "dealtDamageThisTurn": 3 }` (the source has dealt that much damage this turn, all of it after prevention
  and replacement, combat or not; counted for the object it is: an ability resolving after its source left counts what that object
  dealt, rule 400.7).
- **Players dealt damage**: subject `"playersDamagedThisWay"` (players this spell or ability dealt damage to, prevented damage left out).
  `emblem` takes `"for": subject` (each of those players gets an emblem of their own: they own it, so its "your upkeep" is theirs, and
  "you" is its owner) and `"about": subject` (the object its abilities call "that creature", remembered as that object). Filter
  `"damagedThisTurnByThat": true` matches creatures dealt damage this turn by that object (as they last existed if they died), so an
  `"untilEndOfTurn"` emblem with a `creatureDies` trigger is "whenever a creature dealt damage by that creature this turn dies" (damage
  dealt before it was created counts; `"triggeredPlayer"` is the dying creature's last controller).
- Effects of an ability about its source (`"blink": "self"`, `"sacrificeIt": "self"`, `gainControl` with `"whileYouControl"`) only
  affect the object the ability came from, not a new object the card became (rule 400.7); `"sacrificeIt": "self"` sacrifices it only
  if the ability's controller controls it (rule 701.21a).

## Sweeps into libraries, casting while resolving, naming and storage counters

- `{ "shuffleIntoLibraries": "everyone", "hand": true, "graveyard": true }` ("each player shuffles their hand and graveyard into their
  library"): everything moves at once (one event), then each library is shuffled. `"permanents": true` adds the permanents each player
  owns (tokens too, which then cease to exist); `"drawThatMany": true` then has each player draw as many cards as they put into their
  library this way, tokens counted.
- `{ "eachPutsFromHand": filter, "who": "everyone" }`: each player, in turn order, chooses any number of matching cards from their hand;
  then all of them enter the battlefield at the same time under the control of the player who put them there. `"max": 1` limits each
  player to that many cards.
- `{ "revealTopCastFree": 7, "of": "target", "filter": f, "casts": 1, "moreCastsIf": condition, "moreCasts": 2, "rest": "graveyard" }`:
  the player reveals the top cards of their library; you may cast up to `casts` (or `moreCasts` when the condition holds as it resolves,
  e.g. spell mastery) matching spells from among them without paying their mana costs, while this resolves (rule 608.2g: timing doesn't
  matter, targets, additional costs and "can't cast" effects do); then the revealed cards not cast go to their owner's graveyard.
- `{ "nameAndExile": "target", "nameFilter": { "types": ["creature"] } }`: choose a creature card name (any creature card's name, from
  `GameConfig.CreatureCardNames`), then search that player's graveyard, hand and library for any number of cards with that name (the
  searcher sees the hand and library and may leave some, rule 701.19b), exile them, and that player shuffles. `"upTo": N` on it:
  at most N cards are exiled. `"drawForHand": true` on it: the player shuffles, then draws a card for each card exiled from
  their hand this way.
- `{ "exileFromOpponentsGraveyardThenNamesakes": true }`: exile a card from an opponent's graveyard (chosen, not targeted). Then
  search that card's owner's graveyard, hand and library for any number of cards with the same name, exile them, and that player
  shuffles and draws one card for each card exiled from their hand. No name is chosen.
- `discardChosen` takes `"optional": true` ("you may choose …") and `"else": [ … ]` ("if you don't, …", also when there was nothing to
  choose), done for that player (`"target"` still names them). `"then": [ … ]` is done for that player after the chosen cards are
  gone ("if you do, that player exiles that card, then draws a card").
- `keepOneOfEachType` takes `"chooser": "you"` ("for each player, you choose …"), `"kinds": ["artifact", "creature", "enchantment",
  "planeswalker"]` and `"nonlandOnly": true` ("sacrifices all other nonland permanents"). All choices are made first, in turn order; then
  every player sacrifices at the same time. One permanent can be chosen for each of its types.
- `copy` takes `"gainsHaste": true` ("that token gains haste"): an effect on the token, not one of its copiable values (rule 707.9b covers
  only "except …"; `"haste": true` is "except it has haste"). A copy of `"triggered"` whose object already left the battlefield uses its
  last known copiable values (rule 608.2h).
- `become` takes `"loseAbilities": true` ("loses all abilities and becomes …", one effect). `setSubtypes` on `become` and static abilities
  replaces only the subtypes of the same kind as the new ones (rule 205.1a): a land creature that becomes a Frog stays a Forest.
- `castFromGraveyardThisTurn` takes `"exileInstead": true` ("if that spell would be put into your graveyard, exile it instead"); a card
  that may also be cast from the graveyard some other way that turn is cast the way that doesn't exile it.
- Quantities `{ "power": "found" }` / `{ "toughness": "found" }`: the revealed card's (`revealTop`), as it was when revealed; `{ "manaValue":
  "affected" }` in a static ability: the mana value of each affected object. Static `"setPower"` / `"setToughness"` take quantities, worked
  out for each affected object in layer 7b ("base power and base toughness each equal to its mana value").
- Card-wide `"chooseOnEnter": "opponentsRevealHandsThenNonlandName"` (each opponent reveals their hand; you choose the name of a nonland
  card revealed this way, none without one) and `"opponentsCantCastChosenName": true` (a static ability: while the permanent is on the
  battlefield with its abilities, its controller's opponents can't cast spells with the chosen name; a split card can still be cast as a
  half with another name). Both also work with the other `chooseOnEnter` name choices.
- `extraMana` entries take `"removeCounters": "storage"`: "{T}, Remove any number of storage counters from this: Add {C} for each counter
  removed this way" (a mana ability, rule 605.1a). Paying a cost uses as many counters as needed; activated on its own, the player chooses
  how many. Counter kind `storage`.
- `endTurn` exiles the spell that ends the turn too (rule 723.1b).
- `shuffleIntoLibraries` takes `"permanentFilter": filter`: only the permanents that match the filter are shuffled (it also works
  with `"permanents": true`). `"revealCreatureIfNontokenShuffled": true`: each player who put a nontoken card into their library this
  way reveals cards from the top of that library until a creature card. That creature enters the battlefield under that player's control,
  all at the same time, and the other revealed cards are shuffled back.
- `{ "namesakesOfTargetGraveyardCard": true, "exileTargetFirst": true, "playOneWhileYouControl": true }`: as the namesakes effect above,
  but the target card is exiled first (and counts among the exiled cards). `"playOneWhileYouControl"`: you may play one of the exiled cards
  (any mana type may pay for it) for as long as you control the permanent that exiled them. Playing one ends the others' permission.
- `"piles": N` takes `"restOnBottom": true`: the pile you don't put into your hand goes on the bottom of your library.

## Cost filters, counts, conditions and casting restrictions

- **Trigger** `combatDamageToPlayerOrPlaneswalker`: "whenever this creature deals combat damage to a player or planeswalker", once for
  each player or planeswalker it damaged (amount: that damage; `"triggerAmount"` is "that many").
- **Cost filters** (activated abilities): `"sacrificeFilter": filter` says what a `sacrifice:` / `sacrificeAny:` cost sacrifices
  ("sacrifice another black creature": `"sacrifice:creature"` with `{ "types": ["creature"], "colors": ["B"] }`; `"other": true` in it makes a
  `sacrificeAny:` cost take another permanent, as `sacrifice:` does, API 68); `"tapFilter": filter`
  says what a `tapPermanents:` / `tapCreatures:` cost taps ("tap three untapped Zombies you control": `"tapPermanents:3:creature"` with
  `{ "types": ["creature"], "subtype": "Zombie" }`, the source included). With `"other": true` (API 63) in the `"tapFilter"`, the source
  isn't one of them. A `sacrifice:` cost with a second `:` is a script error (API 63): `sacrifice:` already means "another", so other
  limits go in `"sacrificeFilter"`. Cost `life:commanderColors` is "pay life equal to the number of
  colors in your commanders' color identity" (none without a commander).
- **Filters**: `"allTypes": ["artifact", "creature"]` needs every listed type ("artifact creature"), where `types` needs any one.
- **Quantities**: `"triggeredToughness"` (the toughness of the object the trigger was about), `{ "halfDown": quantity }` (half, rounded
  down), `{ "devotion": "B" }` (devotion to black, rule 700.5; a list for several colors), `{ "graveyard": f, "of": "everyone" }` /
  `"of": "opponents"` (all graveyards / your opponents' graveyards), `"playersWhoDrewThisWay"` (players who drew a card in an earlier
  draw effect of the same spell or ability: "for each opponent who drew a card this way"), `{ "opponentsWithMore": "cards" }` (opponents
  with more cards in hand than you; also `"life"`, `"creatures"`, `"lands"`).
- **Conditions**: `{ "opponentDealtDamage": 7 }` (an opponent was dealt that much damage this turn), `{ "greatestManaValue": filter }`
  (you control the matching permanent with the greatest mana value or one tied for it), `{ "sameName": filter, "count": 3 }` (you
  control that many matching permanents with the same name), `{ "opponentControls": filter, "count": 4 }` (an opponent controls that
  many), `"attachedControllerIsMonarch"` (the controller of the permanent this is attached to is the monarch).
- **Static abilities**: `"preventDamage": "combat"` (prevent all combat damage that would be dealt to the affected permanents).
- **Card-wide**: `"cantCastDuringFirstTurns": 3` ("you can't cast this spell during your first, second, or third turns of the game", for
  every way of casting it), `"graveyardCastIf": condition` ("you may cast this card from your graveyard as long as you control a
  Zombie"), `replaces` `OpponentsNontokenCreaturesExiledInsteadOfDying` (with the `creatureExiledInstead` trigger).
- Triggered ability flag `"partOfReplacement": true` (on the `creatureExiledInstead` trigger, for the rest of the replacement): "instead
  exile that card and create a 2/2 token". Its effects happen at once, without the stack, as the move is done. A "When you do, create…" that
  is a normal trigger has no flag and goes on the stack as usual.
- Ability words `Lieutenant`, `Enrage`, `Celebration`, `Pack tactics` and `Imprint` only label rules text the script spells out.
- **Damage from another object**: `damage` takes `"from": subject` ("it deals X damage", "it deals damage equal to its power"): that object
  deals the damage (its deathtouch and lifelink apply); with `"triggered"`, an object that has left the battlefield still deals it as it
  last existed.
- **Trigger** `permanentLeaves` with a `filter` ("whenever another permanent you control leaves the battlefield", judged as it last
  existed; permanents leaving at the same time see each other), usually with `"if": "triggeredHadCounters"`. `permanentBecomesTarget`
  and `becomesTargetOfYours` now make `"triggeredPlayer"` the controller of the spell or ability ("deals 3 damage to that player").
- **Filters**: `"attackingYouDirectly": true` (attacking you, not one of your planeswalkers: "creatures attacking you"), `"greatestPower":
  true` (a creature with the greatest power among those its controller controls).
- **Casting**: card-wide `"escalate": "{G}"` (paid once for each mode chosen beyond the first; no more modes than can be paid for),
  `"improvise": true` (each untapped artifact tapped while paying pays for {1}), `alternativeCost` with `"extra"` (a non-mana part, e.g.
  `{ "tap": { "types": ["creature"], "keyword": "Flying" }, "tapCount": 4 }`), `"gift": "card"` (the promised opponent draws a card). A
  permanent spell's promised gift is given as it enters (a triggered ability), an instant's or sorcery's before its other effects; a target
  with `"onlyIfGiftPromised": true` exists only if the gift was promised.
- **Effects**: `{ "myriad": true }` (rule 702.116: for each opponent other than the defending player, you may create a token copy tapped
  and attacking that player or a planeswalker they control, exiled at end of combat), `{ "doublePowerAndToughness": subject }` (until end
  of turn). Card-wide `"attackTaxPlayerOnly": true` limits an `attackTax` to attacks on the player ("creatures can't attack you unless …").
- Quantity `"greatestCommanderManaValueAnywhere"` (among your commanders wherever they are); ability word `Living weapon` labels the
  scripted enters trigger (a 0/0 black Phyrexian Germ token, then `{ "attach": "created" }`).
- **More**: `replaces` `KeepRedMana` ("you don't lose unspent red mana as steps and phases end"); `mayPayX` takes `"manaType": "{R}"` ("pay
  any amount of {R}"); `{ "proliferate": true }` (rule 701.34: the controller picks permanents with counters and players with poison
  counters); `divideDamage` takes a quantity (`"greatestPower"`), worked out as the division is announced; `bite` takes `"excessIfTrample":
  true`; trigger `diesOrExiled` ("when this dies or is put into exile from the battlefield"; `"self"` then finds the card in the graveyard or
  exile); card-wide `"entersAsCopyUntilEndOfTurn"` and `"entersAsCopyWithHaste"` with `entersAsCopy`; `"othersEnterFilter": filter` limits
  `othersEnterWithCounters` ("each Dragon you control", `{ "chosenType": true }`); `{ "enteredThisTurn": filter, "count": 2 }`
  (celebration); static `"cantBeBlockedBy": filter`; quantity `"triggeredPlayerAttackers"` (creatures the player the trigger is about attacks
  with this combat).
- **Costs**: `returnPermanent:artifact` ("return an artifact you control to its owner's hand", the source too).
- **Subjects**: `"otherOpponents"` (each opponent other than the player the trigger is about), `"attackedBySelf"` (the player or planeswalker
  the source is attacking).
- **Mana**: `replaces` `ExtraColorlessWhenTappedForColorless` ("whenever you tap a permanent for {C}, add an additional {C}": abilities that
  add only {C} produce one more, which mana payment knows about); `addManaCombination` takes `"abilitiesToo": true`.
- **Imprint**: static `"creatureTypesOfLastExiled": true` with `"setPower": "lastExiledCreaturePower"`, `"setToughness":
  "lastExiledCreatureToughness"` and `"while": "creatureCardExiledWithThis"` (cards exiled with `{ "exile": …, "linked": true }`).
- **Effects**: `{ "tokensFightOpponentsCreatures": token }` (a token for each creature your opponents control, each fighting a different one,
  all damage at once); `{ "reselectAttack": subject }` (choose again what an attacking creature attacks, never its controller or their
  permanents) with condition `{ "step": "DeclareAttackers" }`; `{ "discover": 10 }` (rule 701.57; `"anyNonland": true` stops at any nonland
  card, castable free only within the mana value, and `"restStaysExiled": true` leaves the others in exile; quantity `"discoverShortfall"`);
  `{ "discardAnyNumber": true }` (then `{ "discarded": {} }` counts them); `exileTopPlayable` takes `"untilYourNextEndStep": true` and
  `"damagePerStillExiled": 2` (at your next end step, that much damage to each opponent for each of the cards still exiled).
- `{ "additionalBeginningPhase": true }` (effect): there is an additional beginning phase after the current one, with untap, upkeep and
  draw steps (rule 500.8). The steps are inserted once the current phase ends.
- `{ "ownerMayCastWhileExiled": subject }` (effect): for as long as each matching nonland card stays in exile, its owner may cast it, paying
  its costs as usual. Lands can't be played this way.
- **Card-wide**: `"readAhead": true` (a Saga's controller chooses its starting chapter as it enters; earlier chapters don't trigger),
  `"chooseOnEnter": "option"` with `"enterOptions": ["Khans", "Dragons"]` and condition `{ "chosenOption": "Khans" }`,
  `"castFromLibraryTop": filter` with `"castFromLibraryTopHaste": true` ("you may cast creature spells with power 4 or greater from the top of
  your library; if you do, it gains haste").

## Heroes, summons and jobs

- **Card frames**: `layout: meld` cards are single-faced; `"meldsWith": name`, `"meldInto": name` name the partner and the combined
  face, and effect `{ "meld": true }` exiles both and returns them melded (rule 701.42; its mana value is the sum). The combined face is
  found by name but never listed, searched, collected or allowed in a deck. Flavor words and ability words before " — " ("Gae Bolg —
  Equip {4}") only label the line, so keywords after them are still derived. `Job select` is derived (create a 1/1 Hero, attach this).
- **Costs**: Phyrexian symbols `{B/P}` (pay the colored mana or 2 life); `"tiered"` spells give each mode a `"cost"` (rule 702.183; only
  affordable modes are offered); `"overload": cost` with `"overloaded": spell` (702.96); `"ninjutsu"` / `"commanderNinjutsu"` with ability
  cost `"…, ninjutsu"` and effect `"ninjutsuEnter"`; `"kickerCost"`, `"discardUpTo"`, `"returnToHand"` extra costs; `"minX"`,
  `"cantBeCopied"` on abilities; mana options `exileSelf`, `copyNextInstantOrSorcery` (`copies`), `equipOnly`, `addsCounter`, `times`,
  `abilitiesToo`, `onlyFor`.
- **Counters**: stun counters stop any untap (one is removed instead, 122.1d); finality counters exile instead of the graveyard;
  `blight` and `point` kinds. `"countersUpTo"`, `"removeCounterFromAnyNumber"`, `"putSourceCountersOn"`, `"entersWithAdditionalCounters"` (with `"kind"`, API 70: the kind of counter; +1/+1 without it).
- **Licid** (`"becomeLicidAura": "<cost>"`, with `"curse": true` when the Aura hurts the creature it enchants, so computer players aim it
  at an opponent's creature): the source loses this ability and becomes an Aura enchantment with enchant creature, attached to the
  ability's target. Its activating player may pay the cost as a special action any time they have priority, to end the effect: the
  permanent is a creature again, unattached. If the ability's target is the source itself, it isn't attached, and the Aura rule puts it
  in the graveyard (704.5m).
- **Effects**: `flipCoin` (`won` / `lost`), `rollDie`, `additionalEndStep` (`"ifFirst"`), `copyAbility` (target `ability:you`, `count`),
  `copyNextInstantOrSorcery`, `meld`, `ninjutsuEnter`, `searchLibraryOrGraveyard`, `attachFormerlyAttached`, `attachAnyNumber`,
  `unattachAtNextEndStep`, `unattachWhenControlLost`, `revealAndAlternate`, `rememberChosen`, `exileTop` (`playableDuringLoreTurns`,
  `playableThisTurn`), `nextCreatureSpell` (`haste`, `counters`, `flash`, `uncounterable`), `eachExilesTopPlayLesser`, `exileRandomPermanentCardCopyTapped`,
  `shuffleFromGraveyard`, `lookHandLandsGraveyard`, `doubleDamageUntilYourNextTurn`, `eachDealsDamageEqualToPower`, `doublePower` /
  `triplePowerAndToughness`, `thisSpellOntoBattlefieldTransformed`, `castExiledNow`, `handToTop`, `commanderToHand`,
  `damageRandomOpponent`, `addManaOneColor`, `addManaCombination` (`types`), `exileUntilLesserCastFree`, `revealOnePerCardType`;
  `gainControl` with `"to"` gives a permanent away; `putFromHand` `tappedAttackingIf`; tokens `attackingEachOpponent` /
  `attackingChosenDefender`; `mayPay` `lifeFrom`; counter spells `unlessPays`, `exileIfCountered`; `sacrificeAtNextUpkeep`,
  `sacrificeAtYourNextEndStep`, `sacrificeAtEndOfCombat` on copies; search `differentNames`; `bite` `times`.
- **Quantities**: `manaSpent` (on the triggering spell), `{ "manaValueSum": f }`, `controlGainedThisWay`, `foundManaValue`,
  `{ "found": f }`, `discardedManaValue`, `discardedPower`, `cardTypesAmongDiscarded`, `creaturesDiedThisTurn`, `countersRemovedThisWay`, `rolled`,
  `opponentsDealtCombatDamage`, `{ "dividedDown": q, "by": N }` (API 64): q divided by N, rounded down ("for each five counters removed this way").
- **Subjects**: `defendingPlayer`, `{ "milled": f }`, `enteredThisWay`, `exceptChosen`.
- **Filters**: `notSubtypes`, `zone`, `hasFlashback`; target kinds `ability`, graveyard-or-exiled card; `targetsTotalManaValueAtMost`.
- **Triggers**: `youSurveil`, `dealsDamage` (once per event, the total), `attachedDealtDamage`, `equippedAttacks`,
  `equippedCombatDamageToPlayer`, `opponentGainsControlFromYou`, `chosenCreatureLeaves`, `chosenPlayerLoses`, `asTransformsInto`,
  `postcombatMain`, `mainPhase`, `cardPutIntoGraveyard`; `fromCommandZone` (eminence).
- **Conditions**: `opponentsCreaturesDied`, `lifeAtMostHalfStarting`, `playerDealtCombatDamage`, `opponentDealtCombatDamageByLegendary`,
  `firstCombatPhase`, `yourTurnNumberAtMost`, `crewedBySource`, `duringCombat`, `addedManaWithThisThisTurn`.
- **Static abilities**: `extraTriggersAttached`, `grantsDyingTriggerBonus`, `removeTypes`; `become` with `whileCounter`,
  `loseLandTypes`, `grantsMana`.
- **Card-wide**: `payLifeForBlackMana`, `winsDrawingFromEmptyLibrary`, `extraLandPlays`, `opponentsCastAtSorcerySpeed`,
  `opponentsCantCastNoncreatureSpells`, `libraryTopSpellsForLife`, `tripleManaFromPermanents`, `extraManaFromNonlandPermanents`,
  `extraTriggersFromAttacking`, `playFromGraveyardOnYourTurn`, `playFromLibraryTop` / `playFromLibraryTopIf`, `graveyardArtifactsForLife`,
  `wardLifeFromPower`; `replaces` `ExtraColorlessWhenLandTappedForColorless`, `FirstCoinFlipEachTurnWins`, `OpponentsMillFourMore`,
  `OpponentsNontokenCreaturesExiledGainTwoLife`, `DamageNotRemovedInCleanup`, `RedirectYourDamageToSelf`, `DoubleWizardDamage`,
  `DoubleCreaturePlusOneCounters`, `ExtraFrogWithTokens`, `ExtraTriggersFromLandsAndBirdsEntering`, `YouHaveProtectionFromOpponents`,
  `YourLandsEnterUntapped`, `ExileInsteadOfYourGraveyard`.
- `{ "shuffleFromGraveyard": filter, "upTo": quantity }`: you choose up to that many matching cards in your graveyard to shuffle into
  your library. Without `"upTo"`, all the matching cards are shuffled in.

## Commander decks of the heroes set

- **Keywords** (from the card's keyword line; no script key): `Intimidate` (rule 702.13: can't be blocked except by artifact
  creatures and/or creatures that share a color with it), `Melee` (702.121: +1/+1 until end of turn for each opponent attacked
  this combat), `Evolve` (702.100: a built-in trigger with its intervening "if"), `Training` (702.149), `Convoke` (702.51: each
  tapped creature pays {1} or one mana of its color), `Unearth [cost]` (702.84a), `Rebound` (702.88a: the delayed cast from exile
  without paying its mana cost), `Foretell {cost}` (702.143: the cost to cast it from exile on a later turn).
- **Blitz** (rule 702.152): `"blitz": cost` (the mana part), `"blitzExtra": cost` (the non-mana part), `"blitzFromGraveyard": true`
  (may be cast from the graveyard using blitz). The keyword gives haste, a draw when it dies and a sacrifice at the next end step.
- **Keyword actions**: `"adapt": N` (701.46a: N +1/+1 counters if it has none) and `"monstrosity": N` (701.37a: N counters, and it
  stays monstrous until it leaves the battlefield); both take `"what"` (default: the source). `"explore": subject` (701.44a: a land
  goes to hand; otherwise a +1/+1 counter, and the card may go to the graveyard). `"connive": subject` (701.50a: draw, then discard;
  a nonland discard puts a +1/+1 counter). `Support N` is a keyword action whose counters and targets are ordinary script effects.
- **Shield counters** (kind `shield`, rule 122.1c): damage dealt to the permanent is prevented and one shield counter is removed. A
  destroy effect removes one instead; when that and regeneration both apply, the controller chooses.
- **Effects**:
  - `"sacrificeAllBut": N` with `"filter"`, `"who"` (default `you`), `"exactly": true` (keep as many as they can, up to N, not fewer),
    `"putCounter": kind` (a counter on each kept permanent) and `"keptCantAttackYou": true` (with `putCounter`: the kept permanents
    can't attack you or your planeswalkers while they have it). Each player chooses in turn order, then all sacrifice at once (101.4).
  - `"opponentSplitsExiled": true`: an opponent chooses one of the cards exiled with the cost; you put it on the bottom of your
    library and return the others tapped. Only cards still in exile are chosen or returned.
  - `"opponentsChooseFromYourGraveyard": filter`: starting with the next opponent in turn order, each opponent chooses one matching
    card in your graveyard that hasn't been chosen; those return to the battlefield under your control.
  - `"exileRandomFromOpponentsGraveyards": true`: exile a random card from each opponent's graveyard.
  - `"castExiledFreeAnyNumber": true` with `"ownersLoseLife": true`: cast any number of the exiled cards without paying their mana
    costs; with `ownersLoseLife`, each owner loses life equal to the mana value of their card cast this way.
  - `"chooseOneOf": subject`: the player chooses one of the objects in the subject ("return one of them").
  - `"exileWithSameNameTokens": subject`: exile the target and all tokens its controller has with the same name (one event).
  - `"putExiledWithThis": filter` with `"counterKinds": [kinds]`: put one matching card exiled with this object onto the battlefield
    under your control, with those counters.
  - `"putExiledWithThis"` with `"required": true` (API 62): one matching card must be put, when one matches (no "you may"). With
    `"addSubtypes": ["Nightmare"]` (API 62), the card put gets those creature types, in addition to its other types, and keeps them.
    A filter with `"manaValueIsX": true` (API 62) matches only cards with the mana value of the X paid for the ability.
  - `{ "putExiledThisWay": filter }` (API 62), after `"exileTop"`: you may put any number of the matching cards that this effect
    exiled onto the battlefield, all at once.
  - `"whenDiesThisTurn": subject` with `"effects": […]` and `"text"`: a delayed trigger about that object (rule 603.7). The default
    text is "When that creature dies this turn". `"underYourControl": true`: only if you controlled it as it died. `"lasting": true`:
    no duration, the watch lasts until the object dies or leaves. `"orExiled": true`: "when it dies or is exiled".
  - `"attackTaxUntilYourNextTurn": "{cost}"`: creatures can't attack you unless their controller pays the cost for each.
  - `"distributeCountersFromSelf": kind`: move any number of those counters, one creature at a time, onto other creatures.
  - `"becomeCopy": subject` with `"target"` (default: the first target), `"exceptName"`, `"lasting": true`, `"keywords": […]`
    and `"keepThisAbility": true`. Without `"lasting"` the copy lasts until cleanup. `"lasting"` gives no duration ("you may have
    this become a copy of that creature"); a later lasting copy overrides an earlier until-end-of-turn one. An until-end-of-turn
    copy over a lasting copy restores the lasting copy at cleanup. `"keywords"` and `"keepThisAbility"` are exceptions to the copy
    ("… and it has vigilance and this ability"), part of its copiable values (707.9b).
  - `"exileOneFromEachGraveyard": filter`: the controller chooses one matching card in each graveyard that has one; they are
    exiled together, linked to this object.
  - `"warpStrike": "self"`: exile it. At the beginning of its owner's next declare attackers step it returns under the owner's
    control, tapped and attacking (the owner chooses the player it attacks), and it can't be blocked that combat. A creature put
    onto the battlefield attacking doesn't skip the blocker and damage steps unless no creature was declared as an attacker or put
    there attacking (508.8).
  - Engine (no key): a creature put onto the battlefield attacking (tapped-and-attacking tokens, `putFromHand` attacking,
    warp strike) has its controller choose any opponent, or a planeswalker an opponent controls, for it to attack (508.4). It isn't
    limited to the players the other attackers attack.
  - `"adventureFromGraveyardUntilYourNextTurn": subject` (on a dies trigger): the card may be cast from its owner's graveyard only as
    its Adventure, until the end of its owner's next turn.
  - `"playExiledWithThisThisTurn": true` with `"costLess": N`: until end of turn the controller may play the cards exiled with this
    object, including cards exiled later that turn (607.2a). Spells cast this way cost {N} less.
  - `castExiledNow` takes `"oneOf": filter` (the caster picks one of the matching cards exiled with it that can be cast, or none)
    and `"anyMana": true` (mana of any type can be spent to cast it).
  - `exileTopFaceDown` takes `"optional": true`: look at the top card of your library; you may exile it face down. The player decides
    after looking, and can still look at it in exile.
  - `"moveCounters"` takes `"count": 1` (in the move, exactly one counter of a kind the player chooses, when there is one).
  - `"choose"` takes `"perOpponent": true` (one choice for each opponent, among what that player controls).
  - `mayPay` takes `"payZero": true` (with `lifeFrom`: X may be 0, and paying 0 life still does the effects).
  - `mayPay` takes `"who": subject`: that player decides whether to pay and pays (the controller when absent). The effects that follow
    a payment still run for the ability, so "you" in them is still its controller.
  - `exileTopPlayable` takes `"untilAnotherExiled": true` ("you may play that card until you exile another card with this").
  - Modes: `"randomMode": true` on an ability or spell with `modes` (choose one at random, rule 700.2).
- **Subjects**: `exiledWithThis` (cards in exile that the source object exiled, rule 607.2a), `sourceController` (the controller of
  the source, e.g. "your graveyard" inside "each opponent …"), `convokers` (the creatures that convoked the spell, 702.51c),
  `opponentsWhoDiscardedHand` (the opponents who discarded their hand this way).
- **Quantities**: strings `colorsAmongYourPermanents` (0 to 5), `counterKindsOnSelf` (kinds of counters on the source),
  `playersWhoLostLifeThisTurn`, `greatestPowerAsCast` (the greatest power among your creatures as you cast the spell),
  `triggeredCounterCount` (counters of every kind on the object the trigger is about, as it last was on the battlefield),
  `sacrificedManaValue` (total mana value of the permanents sacrificed this way), `opponentsCombatDamagedBySelfOrDragon` (opponents
  dealt combat damage this turn by the source or by a Dragon). Objects: `{ "manaValue": "exiled" }` (total mana value of the cards
  exiled this way), `{ "opponentsControlling": filter }`, `{ "diff": [a, b] }` (a minus b).
- **Conditions**: `castFromExile` (this spell was cast from exile, 702.143), `triggeredControllerHasMoreLands` (that player controls
  more lands than you), `youPutCounterOnCreatureThisTurn`, `counterPutOnSelfThisTurn` (a counter was put on this object this turn),
  `cardLeftYourGraveyardThisTurn`, `youLostLifeThisTurn`, `{ "playerLostLife": N }` (a player lost N or more life this turn),
  `fullParty` (rule 700.8), `attackersMatchChosenNumber` (the creatures attacking the player the trigger is about have power or
  toughness equal to the number chosen as it entered), `attachedToCreature` (the source is attached to a creature),
  `creatureBlocking` (a creature is blocking), `triggeredPlayerIsActive`, `{ "opponentGraveyard": N }` (an opponent has N or more
  cards in their graveyard), `{ "blockedAttackingYourOpponent": N }` (the attacker attacks one of your opponents or their
  planeswalker and is blocked by at least N creatures).
- **Triggers**: `youPlayLand` (whenever you play a land, rule 305.1: playing it, not putting it onto the battlefield; with `"filter"`
  `"fromExile": true`), `castOrCopy` (you cast or copy a spell matching the filter), `attackedUnblockedByOpponent` (once for each
  opponent with an unblocked creature attacking you; `"triggeredPlayer"` is that opponent), `youWinCoinFlip`,
  `opponentBecomesMonarch` (`"triggeredPlayer"` is that opponent), `creaturesTargetedByActivatedAbility` (once for each such
  ability; `"triggeredPlayer"` is its controller), and `countersPlaced` with `"perCounter": true` (once for each counter).
- **Filters**: `fromExile` (a spell cast from exile, or a permanent or land that entered from exile), `enteredOrCastFromGraveyard`,
  `enteredThisTurn` (a permanent that entered the battlefield this turn), `ownedByYou` (owned by the controller of the ability,
  whoever controls it), `amongFound` (one of the cards a reflexive ability carries, e.g. "target creature card exiled this way"),
  `modified` (rule 700.9: it has a counter on it, is equipped, or is enchanted by an Aura its controller controls), `blocked` (an
  attacking creature that a creature blocked this combat), `greatestManaValueAmongTheirs` (the creature with the greatest mana value
  among the creatures its controller controls).
- **Static abilities**: `"filter"` (a filter, see above) narrows the affected objects, e.g.
  `{ "static": { "affects": "creatures:you", "filter": { "token": true }, "pump": [1, 1] } }` ("creature tokens you control get +1/+1").
- **Card-wide and costs**: `"flashIfTargets": filter` (cast as though it had flash only if it targets a matching object);
  `"escalateExtra": cost` (a non-mana escalate cost, paid once for each mode beyond the first); `"castFromLibraryTopIf": condition`
  (cast creature spells from the top of your library while it holds); `"opponentsCantCastDuringYourTurnWhileAttached": true`;
  `"creaturePlusOneCountersPlusOne": true` (+1/+1 counters put on your creatures: one more than they would be);
  `"entersRemovingCountersFrom": filter` (as it enters, remove all counters from any number of matching permanents; it enters with
  twice that many +1/+1 counters); `"graveyardCastOncePerTurn": { "filter", "notFromBattlefieldThisTurn", "entersTapped" }` (once during each of your turns
  you may cast a matching spell from your graveyard; `notFromBattlefieldThisTurn` limits it to cards put there from anywhere
  other than the battlefield this turn; `entersTapped` makes a permanent cast this way enter tapped; `"lands": true` lets land cards
  matching the filter be played this way too; `"grants": [ability, …]` gives the permanent played or cast this way those abilities,
  for as long as it stays on the battlefield);
  `spellCost` takes `"nth": N` (only the Nth spell you cast each turn); `{ "spellsHaveImprovise": filter }` (ability: matching spells
  you cast have improvise while this is on the battlefield, 702.126).

## More vocabulary (turn tracking, loyalty, discards and quantities)

### Costs, tokens and card-wide rules
- **Discard this card**: `"discardThis"` in a cost (`"cost": "discardThis, {1}"`). The ability is activated from the hand, and the card
  is discarded as part of the cost.
- **Land tokens**: a token with a basic land type (`"types": "Land Creature — Forest"`) taps for that type's color, as a land does.
- **Token mana**: `"tapForMana": "{R}{G}"` (the token taps for one of those colors) or `"tapForMana": "any"` (any of the five colors).
  `"sacrificeForMana": true` with `"manaAmount": 3` makes its mana ability sacrifice the token and add that much mana (default 1).
  The text lists the types to choose from, and the amount is given with `"manaAmount"` (`"grantsManaAmount"` for `"grantsMana"`); a repeated type such as `"{C}{C}"` is a parse error.
- **Token mana cost**: `"manaCost": "{1}"` in a token spec gives the token that mana cost (default none).
- **Taxes on opponents**: `{ "spellCostIncrease": { "spells": { "controller": "opponent" }, "amount": 1 } }` as an entry of `"abilities"` ("spells your
  opponents cast cost {1} more"). The filter's `controller` picks whose spells are taxed; the default taxes all spells.
- **Damage plus N, narrowed**: in `damageBonus`, `"noncombat": true` (only noncombat damage) and `"toOpponents": true` (only damage to
  an opponent of the source's controller, or to a permanent an opponent controls).
- **Extra prowess**: `"extraProwess": 1` gives one more instance of prowess ("Prowess, prowess"); each instance triggers.
- **Casting restriction**: `"castOnlyIf": condition` ("you can't cast this spell unless …"). It is checked for the caster, however the
  spell is cast.
- **Keyword Exhaust**: the script marks the activated ability `"onlyOnce": true`, so it can be activated once in the game.
- **Card-wide rules** (booleans on the card, in effect while it is on the battlefield):
  `"enteringArtifactsAndCreaturesDontTrigger"` (artifacts and creatures entering don't cause any ability to trigger),
  `"yourInstantsAndSorceriesHaveSplitSecond"`, `"noSpellsOrAbilitiesDuringCombat"` (no spells or non-mana abilities during combat, for
  everyone), `"yourPlaneswalkersSurviveZeroLoyalty"` (your planeswalkers with 0 loyalty stay on the battlefield), and
  `"artifactTokensBecomeDragons"` (artifact tokens you create are created as Dragons instead).
- **Free casting from hand**: `"castFromHandFreeUpTo"` takes a quantity. You may cast spells from your hand with mana value up to that
  quantity without paying their mana costs. The quantity is read from the permanent that grants it.
- **Casting exiled cards**: `"castExiledWithThisIf"` takes a condition. While it holds, you may cast the cards exiled with this card, and
  mana of any type can be spent to cast them.
- **Behold as a cost**: `"behold": filter` in an additional cost (`"additionalCost"`) or in a `mayPay` cost. The spell or ability can
  only be paid for while a matching object can be beholded.
- **Behold on entering**: `chooseOnEnter: "beholdOrTapped"` (you may behold a matching card as this enters, or it enters tapped); the
  filter is `"enterReveal"`.
- **Cost reduction per target counter**: `"costReductionPerTargetCounter": true` on an activated ability reduces its generic cost by the
  most +1/+1 counters on any of its targets (used with equip).
- **Keywords for planeswalkers and attackers**: `OneAttackerAtMost` ("No more than one creature can attack this planeswalker each combat")
  and `AssignsNegativePowerAsPositive` ("Assigns combat damage as though its negative power were positive"), in `keywords`.
- **Spell cost from the command zone**: `spellCost` takes `"fromCommandZone": true` (eminence): the reduction also applies while its
  source is in the command zone.
- **Mana of colors among a filter**: an `extraMana` entry `{ "colorsAmong": filter }` adds one mana of any color among the permanents
  you control that match the filter (`"oneOfEach": true` for one of each), e.g. `{ "colorsAmong": { "types": ["creature", "planeswalker"], "supertype": "legendary" } }`.
  Without a filter it counts all your permanents, as `"colorsAmongYourPermanents"` does.
- **Targets**: a target object with `"triggeredOnly": true` (for `"kind": "spellOrAbility"`) can only be a triggered ability on the
  stack, not a spell or an activated ability.
- **Vanishing**: `"vanishing": 3` on the card (rule 702.63): it enters with three time counters, one is removed at the beginning of
  your upkeep, and it is sacrificed when the last is removed. With `"entersAsCopy"`, `"copyGetsVanishingIfNone": 3` makes the copy
  enter with vanishing 3 when the copied creature doesn't have vanishing.
- **More card-wide rules**: `"artifactsAndLandsEnterTapped"` (every player's artifacts and lands enter tapped),
  `"yourCreaturesCantHaveMinusCounters"` (creatures you control can't have -1/-1 counters put on them),
  `"unspentManaBecomesColorless"` (unspent mana you would lose becomes colorless instead), `"skipYourDrawStep": true`, and
  `"yourMaximumHandSize": 4` (your maximum hand size is 4).

### Triggers
- `youScryOrSurveil`: whenever you scry or surveil. One event for either.
- `youActivateLoyaltyAbility`: whenever you activate a loyalty ability. The amount is the loyalty counters removed to activate it.
- `opponentActivatesLoyaltyAbility`: whenever an opponent activates a loyalty ability. The triggered player is that opponent.
- `opponentDealtNoncombatDamage`: whenever an opponent is dealt noncombat damage, by any source. The triggered player is that
  opponent and the amount is the damage. Works with `"batched"`.
- `discardedThis`: when you discard this card, whatever caused it, from wherever it went.
- `playerDiscards`: whenever a player discards one or more cards. The triggered player is the discarder. Use `"batchedPerPlayer": true`:
  discarding several cards in one event is one event.
- `playerCycles`: whenever a player cycles a card. The triggered player is the one who cycled, and the card cycled is the card the
  trigger is about. `"when": "triggeredPlayerIsYou"` makes it "whenever you cycle": `{ "trigger": "playerCycles", "when": "triggeredPlayerIsYou", "effects": [ … ], "text": "…" }`.
- `eachUpkeep` with `"fromGraveyard": true`: the ability works from its owner's graveyard, at the beginning of each upkeep.
- Cast triggers: `"spellTargetsOpponent": true` (the spell may target an opponent instead of a matching object, with `"spellTargets"`), and
  `"orSpellTargets": true` (the spell matches the filter or targets what `"spellTargets"` describes).
  With `"spellTargets"`, the subject `"batch"` is the objects the spell targets that match it, as they were when the trigger happened
  ("those creatures").
- `creatureBlocks`: whenever a creature blocks, any creature. The triggered player is the blocker's controller.
- `opponentsDealtCombatDamageDuringYourTurn`: during your turn, when an opponent is dealt combat damage. The triggered player is you.
- `creaturesAttackOpponent` with `"playersOnly": true`: only attacks on a player trigger it, not attacks on a planeswalker.
- `youAttackWith` with `"filter"`: whenever one or more creatures matching the filter that you control attack. Once per declaration
  of attackers; the amount is how many matched. `{ "trigger": "youAttackWith", "filter": { "types": ["creature"], "subtype": "Wizard",
  "controller": "you" }, "effects": [ … ] }`.
- `combatDamageToYou`: the subject `"batch"` is the creatures that dealt combat damage to you this step. Each permanent of yours with
  the ability sees the same batch.

### Conditions
- `"scriedOrSurveilledThisTurn"`: you have scried or surveilled this turn.
- `"opponentDealtNoncombatDamageThisTurn"` / `"opponentDealtNoncombatDamageLastTurn"`: an opponent was dealt noncombat damage (from any
  source) this turn / last turn.
- `"activatedLoyaltyAbilityThisTurn"`: you have activated a loyalty ability this turn. `{ "not": "activatedLoyaltyAbilityThisTurn" }`
  is "if you didn't activate a loyalty ability this turn".
- `"dealtCombatDamage"` (on the source): the source has dealt combat damage since it entered. Use `{ "not": "dealtCombatDamage" }` for
  "hasn't dealt combat damage yet".
- `"triggeredAttacksPlayerAlone"`: the creature that triggered the ability attacks a player (not a planeswalker), and no other creature
  attacks that player.
- `"triggeredAttacksPlayer"`: the creature that triggered the ability attacks a player (not a planeswalker); others may attack too.
- `"libraryEmpty"`: your library has no cards.
- `{ "opponentsControlTotal": filter, "count": 3 }`: your opponents together control at least `count` (default 1) objects matching
  the filter; the count is across all opponents. Used by `"entersTappedUnless"`.

### Quantities
- `{ "divide": quantity, "by": 3 }`: the quantity divided by N, rounded down ("for every three …").
- Strings: `"cardTypesInAllGraveyards"` (card types among cards in all graveyards), `"drawnThisWay"` (cards drawn by an earlier effect of
  this spell or ability), `"domain"` (basic land types among lands you control), `"distinctPowers"` (different powers among your creatures),
  `"damagedThisWay"` (distinct objects damaged by an earlier effect of this spell or ability), `"opponentsAttackedThisTurn"` (opponents you
  attacked this turn), `"exiledForCostManaValue"` (total mana value of the cards exiled to pay this spell's cost).
- `{ "counters": "+1/+1", "on": "target" }`: the counters of that kind on the first target.
- Objects: `{ "loyalty": "target" }` (loyalty counters on the first target), `{ "greatestManaValueInGraveyard": filter }` (the greatest
  mana value among matching cards in your graveyard, 0 if none), `{ "milledThisTurn": "target" }` (cards put into the first target
  player's graveyard from their library this turn); `{ "opponentsWhoDiscardedFewer": n, "filter": f }` (the number of opponents who discarded fewer
  than n cards this turn; only cards matching `"filter"` are counted, and `"filter"` is optional).
- Strings also: `"discardedThisTurn"` (cards you discarded this turn) and `"planeswalkerTypes"` (the different subtypes among
  planeswalkers you control).
- `"unspentMana"`: the unspent mana you have (the mana in your pool).

### Filters
- `"preparedSpell": true`: a copy of a prepare spell cast from exile (see the preparation cards above).
- `"greatestManaValueAmongTheirs"` compares among the permanents of the filter's types, so with creatures and planeswalkers listed it
  compares both. Without types, it compares creatures.
- `"remembered": true`: only the object the source has remembered matches (same card and version).
- `"toughnessAbovePower": true`: the object's toughness is greater than its power.
- `"noCounterKind": "+1/+1"`: the object has no counters of that kind.
- `"maxManaValueYourCounters": true`: the object's mana value is no more than the number of counters on permanents you control.

### Effects
- `{ "loyaltyAtInstantSpeed": "Seer" }`: until end of turn, you may activate the loyalty abilities of planeswalkers you control with
  that subtype at instant speed, on any turn. Still one loyalty ability per planeswalker each turn.
- `{ "extraLoyaltyActivationEachPlaneswalker": true }`: each planeswalker you control at resolution may activate one more loyalty
  ability this turn, as though none had been activated. Planeswalkers that come under your control later don't get it.
- `{ "removeUpToCounters": 3, "from": subject }`: you choose how many counters of each kind to remove from each permanent of the
  subject (`"from"` defaults to `"target"`), at most 3 in all. `"kind": "<counter kind>"` limits it to one kind, and `"among": true`
  makes the limit apply to all the permanents together, not to each.
- `{ "nextSpellUncounterable": true }`: the next spell you cast this turn can't be countered.
- `{ "noLegendRuleThisTurn": true }`: the legend rule doesn't apply to your legendary permanents this turn.
- `{ "mountainsAddExtraRedThisTurn": true }`: until end of turn, whenever you tap a Mountain for mana, add an additional {R}.
- `{ "surveilledToHand": filter, "maxManaValue": quantity }`: each card the spell or ability surveilled that is still in a graveyard and
  matches the filter goes to your hand, if its mana value is at most the quantity (`"maxManaValue"` is optional).
- `{ "exileTopMayCast": true, "ifNot": [effects] }`: exile the top card of your library. You may cast it (not a land). If you don't, or
  you can't, the `"ifNot"` effects happen. They also happen if your library is empty.
- `{ "ownerMayPutOnTop": subject, "ifTop": [effects] }`: the owner of each battlefield permanent the subject matches chooses to put it on
  top of its library or on the bottom. The `"ifTop"` effects happen when it goes on top.
- `{ "discardChosen": subject, "exileInstead": true }`: you choose a card from the subject's hand, and it is exiled instead of discarded.
- `{ "discardHand": "opponents", "filter": { "types": ["creature"] } }`: each of them reveals their hand and discards only the matching
  cards. The rest stay in hand.
- `{ "emblem": "name", "untilYourNextTurn": true }`: the emblem's ability lasts until your next turn, not only until end of turn.
- `copy` with `"each": true`: makes a token copy of each object the subject matches, instead of one copy.
- `{ "goad": "target", "forRestOfGame": true }`: the goad lasts for the rest of the game, not only until the goader's next turn.
- `{ "eachToADifferentOpponent": subject }`: for each permanent of the subject, choose a different opponent; each opponent gains
  control of the permanent chosen for them.
- `{ "cantAttackYourPlaneswalkers": subject, "subtype": "Seer" }`: until end of turn, creatures the subject controls can't attack
  planeswalkers you control with that subtype.
- `{ "protectionAndLifeLock": subject }`: until that player's next turn, they have protection from everything and their life total
  can't change.
- `{ "payLifeRounds": [ effects ] }`: starting with you, each player may pay any amount of life, repeated until no one pays.
  Then the effects happen for each player, with `"X"` as the life that player paid.
- `{ "moveCounter": { "kind": "+1/+1", "from": "self", "to": "triggered", "count": 1 } }`: moves counters of that kind from the first
  subject to the second (`count` defaults to 1). Used for graft.
- `{ "payAnyLife": true, "effects": [ … ] }`: you may pay any amount of life. If you do, the effects happen; `"X"` in them is the life
  paid.
- `{ "revealTwoFromOutsideOpponentChooses": true }`: you may reveal two cards with different names from outside the game (your
  sideboard). An opponent chooses one, and you put it into your hand.
- `castFromGraveyard` takes `"perPlayer": true` (with `"fromMilled": true`: for each player, you may cast a card that player milled
  this way, one choice per player in turn order) and `"noExile": true` (a spell cast this way is not exiled afterwards).

## Commander deck vocabulary (toxic, impending, incubate and more)

### Tokens, counters and destruction
- **Destroy all others except created tokens**: `"exceptCreated": true` on `destroy` skips the tokens this spell or ability created.
  `{ "destroy": { "each": { "types": ["creature"], "other": true } }, "exceptCreated": true }`.
- **Incubate**: `{ "incubate": N }` (rule 701.53): creates an Incubator token that enters with N +1/+1 counters on it. The number is a
  quantity, e.g. `{ "incubate": "triggerAmount" }`. The Incubator is predefined: an artifact with "{2}: Transform this artifact", whose
  back face is a 0/0 Phyrexian artifact creature.
- **Map token**: `"token": "Map"` (predefined): a colorless Map artifact with "{1}, {T}, Sacrifice this token: Target creature you control
  explores. Activate only as a sorcery." `{ "tokens": 1, "token": "Map" }`.
- **Toxic on a token**: `"toxic": N` in a token spec (rule 702.164): combat damage the creature deals to a player also gives that player N
  poison counters. `{ "tokens": 1, "token": { "name": "Mire Thrall", "types": "Creature — Phyrexian Zombie", "power": 1, "toughness": 1,
  "keywords": [], "colors": ["B"], "toxic": 1 } }`.
- **Creatures with toxic**: `"hasToxic": true` in a filter. `{ "types": ["creature"], "hasToxic": true }`.
- **Story counters**: `"kind": "story"` in counter effects. `{ "counters": 1, "what": "self", "kind": "story" }`.

### Triggers and conditions
- **Whenever you create one or more tokens**: trigger `tokensCreated` with a `"filter"`. It triggers once for each effect that creates
  tokens, if any token it created matches the filter; the amount is how many were created. `{ "trigger": "tokensCreated", "filter":
  { "types": ["creature"], "token": true }, "effects": [ … ] }`.
- **The card the trigger is about, still in a graveyard**: the condition `"triggeredInGraveyard"` holds while the card is in a graveyard as
  the same object. `{ "if": "triggeredInGraveyard", "then": [ … ] }` (e.g. "you may exile that card from your graveyard").
- **Poison in a condition**: `{ "atLeast": "greatestOpponentPoison", "value": 3 }` ("if an opponent has three or more poison counters").

### Quantities
- `"affectedLifeLostThisTurn"`: the life the player being affected lost this turn. `{ "loseLife": "affectedLifeLostThisTurn", "who":
  "opponents" }` ("each opponent loses life equal to the life that player lost this turn").
- `"greatestOpponentPoison"`: the most poison counters any opponent has.

### Effects
- **Card exiled with this, to the graveyard**: `{ "putExiledWithThisIntoGraveyard": true, "ifLand": [ … ], "ifNonland": [ … ] }`. The
  controller chooses one of the cards this object exiled and puts it into its owner's graveyard. Then the `"ifLand"` effects happen if
  it was a land card, and the `"ifNonland"` effects if it was a nonland card.
- **At the beginning of the next end step**: `{ "atTheNextEndStep": { "effects": [ … ], "text": "…" }, "amount": "returned" }`. A delayed
  ability like `atNextUpkeep`, at the next end step instead of the next upkeep. The amount is worked out now and read as `"triggerAmount"`.
- **Next upkeep of one player**: `atNextUpkeep` with `"theirs": true` and `"player": subject` triggers only at the upkeep of that player,
  not at the next upkeep of anyone. Without a `"player"` subject nothing is created. `"unlessPaid": "{2}"` lets that player pay the cost
  any time they have priority, as a special action. Paying removes the delayed ability. The pay choice is offered as a button
  ("Pay to avoid … at your next upkeep").
- **Reveal until, rest on the bottom in any order**: `"rest": "bottomAnyOrder"` on `revealUntil`. The revealing player puts the other
  cards on the bottom of their library in an order they choose. `{ "revealUntil": { "types": ["creature"] }, "to": "hand", "rest":
  "bottomAnyOrder" }`.
- **Exile until a match, which gains abilities**: `{ "exileUntil": filter, "gains": [ abilities ] }`. Cards are exiled from the top of
  your library until one matches the filter; the others stay exiled. That card gains the abilities while it remains that object in
  exile. A granted ability with `"fromExile": true` works there.
- **Protection from the chosen type** (existing `protectionFromChosenType`): the chosen types now include kindred.

### Card-wide rules
- **Choose a card type as it enters**: `"chooseOnEnter": "CardType"` with `"protectionFromChosenCardType": true`. You and creatures you
  control have protection from the chosen card type: players can't be targeted by, and damage is prevented from, sources of that type,
  and creatures get protection from that type. The choices are the traditional card types, including kindred. The computer players pick
  creature.
- **Impending**: the cost and N are read from the rules text line "Impending N—{cost}" (rule 702.176), so no script key is needed. The
  `"impending"` key still overrides them: `"impending": { "count": 3, "cost": "{1}{B}" }`. It can be cast for the cost; then it enters
  with N time counters and isn't a creature while it has one. At the beginning of its controller's end step, a time counter is removed from it.
- **Morph**: the cost is read from the rules text line "Morph {cost}" (rule 702.37), so no script key is needed. A card with morph in
  hand can be cast face down as a 2/2 creature for {3}. A face-down permanent can be turned face up for its morph cost at any time its
  controller has priority. A land with morph isn't supported yet.
- **Morph—Reveal a [color] card in your hand**: the line is read from the rules text (rule 702.37) and the turn-up costs no mana.
  It is offered only while the controller has a card of that color in hand. With more than one such card, the player chooses which
  one is revealed, and it is shown to everyone. The face-down cast still costs {3}.
- **Morph—Return a/an/two [basic land type](s) you control to its/their owner's hand** (API 60): the line is read from the rules text
  (rule 702.37), with no script key. The type is one of Plains, Island, Swamp, Mountain or Forest. The turn-up costs no mana: the lands
  are returned as the cost is paid, and it is offered only while the controller controls that many of them. The face-down cast still
  costs {3}.
- **Megamorph**: the line "Megamorph {cost}" (rule 702.37b) is read the same way, its cost is the morph cost. A permanent turned face up for
  that cost gets a +1/+1 counter. Turning it face up for a mana cost (a manifested card) doesn't add the counter.
- **Attack triggers doubled for one option**: `"extraTriggersFromAttacking": true` with `"extraTriggersFromAttackingOption": "<option>"`
  (and `"chooseOnEnter": "option"` with `"enterOptions"`): the doubling works only while that option was chosen as it entered.
  `{ "chooseOnEnter": "option", "enterOptions": ["Ashen", "Tide"], "extraTriggersFromAttacking": true, "extraTriggersFromAttackingOption":
  "Ashen" }`. Triggers from "whenever you attack with one or more creatures" count as triggers caused by attacking.

## More Commander deck vocabulary

### From the rules text (no script key)
- **Escape**: the cost and the exile count are read from the line "Escape—{cost}, Exile N other cards from your graveyard", and the
  counters from "escapes with N +1/+1 counters". The card can be cast from the graveyard for the escape cost (rule 702.138).
  Root `"rules": ["GraveyardNonlandCardsHaveEscape"]`: each nonland card in your graveyard has escape, its mana cost and the exile of
  three other cards. A card with no mana cost (empty printed cost) gets no escape.
- **Ravenous**: "Ravenous" makes the creature enter with X +1/+1 counters, where X is the value chosen for its cast. It draws a card if X is 5 or more.
- **Toxic N**, **Vanishing N** and **Fear** are read from the rules text.
- **Enchant player** and **Enchant opponent**: an Aura that is attached to a player. The Aura is shown on that player's side of the board.
  Effect `{ "attachToRandomOtherOpponent": true }`: the Aura becomes attached to another opponent of its controller, chosen at random
  (it stays where it is if there is none). The board announces the new player.

### Card-wide
- `clueFoodTreasureEach`: "If you would create a Clue, Food, or Treasure token, instead create one of each" (each such token about to be made becomes one of each).
- `tokensPlusThatManySquirrels`: "If one or more tokens would be created under your control, those tokens plus that many 1/1 green Squirrel creature tokens are created instead."
- `"gift": "extraTurn"`: the player who receives the gift takes an extra turn after this one.
- `eachPlayerExtraLandPlays: N`: each player may play N more lands each turn.
- `preventCombatDamageToYourAttackers`: "Prevent all combat damage that would be dealt to attacking creatures you control." Combat
  damage only; other damage still gets through.
- `yourCreaturesActivateAsThoughHaste`: "You may activate abilities of creatures you control as though those creatures had haste."
  It covers abilities with {T} in their cost and mana abilities that tap a creature.
- `everythingIsChosenColor` with `"chooseOnEnter": "color"`: the source chooses a color as it enters. While it is on the battlefield,
  every card in every zone (spells and permanents too) has that color in addition to its own colors.
- `everythingIsColorless: true`: every card that is not on the battlefield is colorless, spells included. The permanents part is a
  static `{ "affects": "permanents", "setColors": [] }`. Chosen colors from `everythingIsChosenColor` follow timestamp order: a chosen
  color whose source entered before this one is lost, one whose source entered after it stays.
- `playersSpendManaAsAnyColor: true`: every player may spend mana as though it were mana of any color, for any cost. A {C} symbol
  still needs colorless mana.
- `landsTappedProduceBlackInstead: true`: each land tapped for mana produces one {B} instead of any other type and amount. The land's
  other effects still happen, and a spending restriction on its mana stays. Mana doublers apply to that {B}. Mana added by triggered
  mana abilities is not replaced.
- `landsTappedForTwoProduceColorless: true`: each land tapped for two or more mana produces one {C} instead of any other type and
  amount. A land tapped for one mana is not changed. The replacement comes before the mana doublers, so a doubler still
  doubles the {C}.
- `chooseColorOtherThan: "R"` with `manaAlsoChosenColor`, `chooseOnEnter: "color"` and `tapForMana`: the color chosen as it enters
  can't be red. With `manaAlsoChosenColor`, the mana ability also makes mana of the chosen color.
  `{ "chooseOnEnter": "color", "chooseColorOtherThan": "R", "tapForMana": true, "manaAlsoChosenColor": true }`.
- `enchantedLandExtraGreen`: on an Aura, the enchanted land has an extra green mana ability.
- `yourForestsExtraGreen`: each Forest you control taps for an extra green mana.
- `opponentsDrawAtMostOne`: each opponent can't draw more than one card each turn.
- `playersDrawAtMostOne` (API 63): each player can't draw more than one card each turn.
- `firstTreasureSpellHasCascade`: the first spell with a Treasure cast each turn has cascade.
- `creatureSpellsGainOffspring: "{2}"`: creature spells you cast gain offspring with that cost.
- `yourCreaturesAreEveryType`: creatures you control are every creature type.
- `sacrificeAnyNoReduction`: the sacrifice-any additional cost (`additionalSacrificeAny`) doesn't reduce the spell's cost.
- `copyPerSacrificed`: when you sacrifice any number of permanents to cast the spell, it makes a copy for each one sacrificed.
- `replaces` `ExtraTriggersFromPermanentsEntering`: when a permanent enters and triggers an ability of a permanent you control,
  that ability triggers one more time for each instance of this replacement.
- `"spellsFromHandGainEvoke": { "filter": f, "cost": "{1}{U}" }`: permanent spells matching the filter that you cast from your
  hand gain evoke with that cost. They get the sacrifice trigger of evoke too.
- `"firstTokensCopyEquipped": true` (on Equipment): the first time you would create one or more tokens each turn, you may create
  that many tokens that are copies of the equipped creature instead.
- `"castExiledWithThis": { "filter": f, "yourTurn": true, "extra": cost }`: you may cast spells matching the filter from among the
  cards you own that this permanent exiled. `yourTurn` allows it only on your turn. `extra` is an additional cost paid to cast them. `"play": true` also allows playing
  the exiled lands, and `"while": condition` allows it only while the condition holds. `"eachPlayerNotOwned": true` lets the active
  player, on their own turn, cast the cards exiled with this that they don't own. `"anyMana": true` lets mana of any type be spent
  to cast them.
- `"typeChoices": ["Elemental", "Elf"]` with `"chooseOnEnter": "creatureType"`: the creature type chosen as it enters is one of the
  listed types. Without the list, any creature type.
- `"spellsHaveConvoke": filter` and `"spellsHaveConspire": filter`: spells you cast that match the filter have convoke or conspire.
- `"landManaBonus"`: `"enchantedAnyColor"` (an enchanted land adds one more mana of any color when tapped for mana),
  `"enchantedTwoAnyColors"` (API 64: it adds two more mana in any combination of colors, each color chosen as the mana is added),
  `"enchantedChosenColor"` (one more mana of the permanent's chosen color) or `"basicSameType"` (whenever a player taps a basic
  land for mana, that player adds one more mana of any type that land produced), or `"anyLandSameType"` (whenever any land is
  tapped for mana, its controller adds one more mana of a type that land produced).
- `"yourSpellsCantBeCountered": true`: spells you control can't be countered.
- `"doublesDamageOfChosenType": true`: double all damage that sources you control of the chosen type would deal.
- `"allDamageWither": true`: all damage is dealt as though its source had wither.
- `"playersCantDraw": true`: no player can draw cards.

### Abilities and statics
- `{ "spellsHaveCascade": filter }`: spells that match the filter have cascade.
- `{ "replacesTokenSubtype": "Fish", "instead": token }`: a token of that subtype is made as the given token instead. Works with `"level"`.
- Activated ability with `"fromCommandZone": true`: the ability can be activated from the command zone.
- Activated ability with `"fromExile": true`: the ability works only while its card is in exile, and its owner activates it.
- Static scope `"permanents:opponents"`: the static ability applies to permanents your opponents control.
- Static `"exiledCreatureAbilities": true`: the source has the activated abilities of the creature cards exiled with it.
- Static `{ "affects": "self", "otherPlaneswalkersLoyaltyAbilities": true }`: the source has all loyalty abilities (as printed) of all
  other planeswalkers on the battlefield. Activating one of them uses this permanent's loyalty.
- Static `grantsManaOnlyFor`: restricts the mana the static grants to the given use.
- Activated ability with `"onlyOpponents": true`: only the controller's opponents may activate it. The controller can't.
- Activated ability with `"anyPlayer": true`: any player may activate it ("Any player may activate this ability").
- Static `"protectionFromColorsOutsideCommanderIdentity": true`: protection from each color outside the commander's color identity.
  With no commander, it is protection from every color (rule 903.4f).
- `extraMana` entries take `"cantPayGeneric": true`: the mana can pay colored and {C} symbols only, not generic costs.
- Static `"everyCreatureType": true`: the affected creatures are every creature type.
- Static `"setChosenColor": true`: the affected object becomes the source's chosen color.
- Static `"grantsWardLife": 2`: the affected objects have "Ward—Pay 2 life".
- Keywords `CantBecomeUntapped` (can't be untapped), `CantHaveCounters` (no counters can be put on it), `HexproofFromItsColors`
  (hexproof from each of its colors, as they are now), `Persist` and `Undying`. When such a permanent dies without a -1/-1 counter
  (Persist) or a +1/+1 counter (Undying), it returns once with a -1/-1 or a +1/+1 counter.

### Costs
- `"sacrificeAny:Squirrel*X"`: sacrifice X Squirrels, with X announced as the ability is activated.
- `"tapTokens:X"`: tap X untapped tokens.
- `"removeCounters:4:hoofprint"`: remove 4 hoofprint counters.
- `"beholdChooseType": true` (with `"behold": filter` and `"beholdCount": N`, default 1): as the spell is cast, its controller
  chooses a creature type that at least N beholdable objects have. Beholdable objects are permanents you control and cards in your
  hand, other than the source. The beheld objects must have that type, and the spell's chosen type becomes that type.
- `"beholdExile": true` (behold): when exactly one card is beheld, it is exiled, linked to the permanent the spell becomes, instead
  of being revealed.
- Cost token `removeCounterFrom:self` (or `removeCounterFrom:self:N`): remove N counters (default 1) of any kind from this permanent.
  `removeCounterFrom:nonland` removes a counter from a nonland permanent you control, and `removeCounterFrom:permanent` from any
  permanent.

### Triggers
- `cardPutIntoYourGraveyard`: a card you own is put into your graveyard from anywhere. Use `"batched": true` for "one or more".
- `attackBetweenYouAndEnchanted`: a creature attacks between you and the enchanted player.
- `creatureCombatDamageToPlayerOrPlaneswalker`: a creature deals combat damage to a player or planeswalker. Filters on the creature apply.

### Effects
- `{ "temptingOffer": prompt, "effects": [ … ] }`: the effects happen for you. Then each opponent, in turn order, may accept. For each
  accepting opponent the effects happen for that opponent, and then once more for you.
- `{ "parley": true }`: each player reveals the top card of their library, in turn order. Quantity `"nonlandRevealed"` counts the
  nonland cards revealed.
- `{ "chooseOpponent": true }` then `{ "each": f, "controlledBy": "chosenPlayer" }`: choose an opponent, then act on the cards that player controls.
- `{ "repeatProcess": true }`: inside a `mayPay` or a clash's `ifWin`, repeats the effects of the spell or ability from the start. The
  cards "milled this way" and the cards found this way are cleared before each repetition, so a quantity or condition on them counts
  only that time through. For example, reveal the top card; if it's a land, put it into your graveyard and repeat. Works in spells
  as well as abilities.
- `{ "lookAtTopMayBottom": "target" }`: look at the top card of a target library, and may put it on the bottom.
- `{ "exileLibrary": "target" }`: exile the target player's library.
- `{ "shuffleHandIntoLibrary": "target" }`: the target player shuffles their hand into their library.
- `{ "copiesOfDestroyedHalved": 2 }`: for each destroyed creature, makes that many token copies (2 here) with half its power and
  toughness, rounded up.
- `{ "eachDrawsDamageDealtToThis": true }`: each player draws a card for each point of damage they dealt to it this turn.
- `{ "returnAtEndOfCombat": "found" }`: a delayed trigger that returns each card found, if it is still on the battlefield, to its owner's hand at the end of combat.
- `{ "revealTopCastOneFree": quantity, "filter": f }`: reveal the top cards and cast one of those matching the filter for free.
- `{ "fromOutsideOrExileToHand": filter }`: put a matching card from outside the game or from exile into your hand.
- `{ "attackersAttackAgainNotYou": true }`: the attacking creatures attack again, but not you.
- `{ "linkedExiledOwnerCreates": token }`: the owner of the card this exiled creates the token. Its X/X is the exiled card's mana value.
- `{ "creatureSpellsUncounterableThisTurn": true }`: creature spells can't be countered this turn.
- `sacrifice` with `"otherwiseDiscard": 1`: a player who sacrifices nothing discards that many cards instead.
- `blink` with `"underYourControl": true`: the card returns under your control.
- `gainControl` with `"whileCounter": "shield"`: control lasts while the permanent has a shield counter.
- Emblem with `"preventAllButOneToYouAnd": filter`: the emblem's version of the card-wide key (damage to you or to a `filter` permanent you
  control: all but 1 is prevented).
- Emblem with `"replaces"` and `"emblemText"`: the emblem replaces the named rule, and `emblemText` is its text.
- Emblem with `"grantsRetraceInGraveyard": filter`, `"abilities": []` and `"emblemText"`: the cards in its owner's graveyard that match
  have retrace (rule 702.81), so each can be cast from there by discarding a land card as well as paying its other costs.
- Copy with `"attackingTriggeredPlayer": true`: the copy's target is the player attacked by the triggering creature.
- `{ "counterAllOfOpponents": true }`: counter every spell and ability your opponents control. With `"spellsOnly": true` (API 65),
  only the spells that you don't control.
- `{ "sacrificeNotSharingTypeWithChosen": true }`: for each player, you choose a creature that player controls. Then each player
  sacrifices the other creatures they control that don't share a creature type with that creature.
- `{ "revealFromHandYouChooseExile": 2, "who": "target" }`: the player reveals that many cards from their hand. You choose one, and
  they exile it. If it is an instant or sorcery, you may cast it for as long as you control the source, and mana of any type can be
  spent on it. `who` defaults to `"target"`.
- `{ "revealNonlandExileOnePerColor": true }`: reveal from the top until X nonland cards, where X is the number of colors among
  permanents you control. For each of those colors you may exile one card of that color from the revealed cards. Then shuffle, and
  you may cast the exiled cards this turn.
- `{ "exileWithCounterWhenResolves": "dream" }`: the spell the trigger is about is exiled with a counter of that kind, instead of
  going to the graveyard as it resolves.
- `{ "chooseColor": true }`: the controller chooses a color as it resolves. It becomes the source's chosen color.
- `{ "exchangeLifeWithToughness": "you" }`: the player gains or loses life to the creature's toughness, and the creature's base
  toughness becomes the old life total. Nothing happens if either can't change.
- `{ "exileFromHand": 2, "who": "target" }`: each of those players chooses and exiles that many cards from their hand. `who`
  defaults to `"you"`.
- `{ "graveyardToLibraryBottom": "you" }`: that player puts all cards from their graveyard on the bottom of their library, in a random order.
- `{ "addManaAnyColor": 1, "commanderIdentity": true }`: one mana of any color in your commander's color identity (none if that identity is colorless).
- `"rider": "commanderEntersWithCastCountCounters"` on `addManaAnyColor`: if you spend this mana to cast your commander, the commander
  enters with a +1/+1 counter for each time it has been cast from the command zone (this cast included), for each such mana.
- `{ "addManaAnyColor": 1, "sourceBecomesThatColor": true }`: the creature becomes that color until end of turn.
- `{ "addManaOneColor": 2, "onlyFor": filter }`: that mana can be spent only to cast spells matching the filter.
- `{ "become": subject, "everyCreatureType": true }`: the subject gains all creature types. `"setTypes": ["Artifact"]` sets its card
  types from now on, in place of the types it has.
- `{ "copySpell": "target", "spellsGain": ["Haste"] }`: the original and its copies have those keywords while they are on the stack.
- `{ "chooseOneOf": subject, "filter": f }`: the choice is limited to matching permanents on the battlefield.
- `{ "becomeCopy": { "each": filter }, "target": "target" }`: the subject can be `{ "each": filter }`, a set of objects matching the filter.
- `{ "revealUntil": f, "sharesCreatureTypeWith": "target" }`: the revealed card must also share a creature type with that object, as it last existed.
- `{ "search": f, "to": "hand", "battlefieldInsteadIf": condition, "battlefieldInsteadIfFound": f }`: when the condition holds and
  the found card matches the filter, it goes onto the battlefield instead of to its destination.
- `{ "takeMilled": f, "to": "top" }`: the milled cards go on top of the library instead of into the hand.
- `{ "lookAtTop": 1, "to": "graveyard" }`: the card taken from the top goes into the graveyard. It is not a mill.
- `{ "toLibrary": "target", "position": 2, "orBottom": true }`: second from the top, or on the bottom. The owner chooses between them.
- `{ "toLibrary": "target", "position": { "sum": [<count>, 1] } }` (API 64): just beneath the top `<count>` cards. The count is worked out
  before anything moves. In a shorter library, the card goes on the bottom.
- `{ "exileTopPlayable": N, "untilTotalManaValue": 10 }`: exile cards until they have a total mana value of at least that much.
  `"onceEachTurnThisTurn": true` allows one cast per turn among the cards exiled this way. `"maxManaValue": quantity` allows only
  spells with mana value at most that, checked when the spell would be cast.
- `{ "castFromGraveyard": f, "fromExile": true }`: cast a matching card from among the cards you own in exile. It goes where it would.
- `{ "putFromHand": f, "maxManaValue": quantity }`: only cards with mana value at most that can be put onto the battlefield.
- `{ "preventDamage": …, "untilYourNextTurn": true }`: the prevention lasts until your next turn.
- `{ "atNextEndStepOf": "opponents", "about": subject, "effects": [ … ] }`: the subject is the object the delayed ability is about
  ("that creature"). Its effects reach it as "triggered".
- `{ "poison": 1, "upTo": 9 }`: the players get poison counters up to 9 in all. Each gets the difference to 9, or none if they have 9 or more.
  The `poison` count is ignored.
- `{ "removeUpToCounters": 3, "from": subject }`: the number removed is the quantity `countersRemovedThisWay`.
- `{ "revealUntil": f, "anyNumber": true }`: put any number of the found cards onto the battlefield. The controller chooses which of them move.

### Targets, subjects, quantities and conditions
- Target spec `"attackingTriggeredPlayer": true`: targets the player attacked by the triggering creature.
- Subjects `"playersWhoDrewThisWay"` and `"enchantedPlayer"`.
- Quantities `"creaturesAttackedThisTurn"`, `"defendingPlayerHandSize"` and `"-handSize"` (the negative of the hand size).
- Conditions `"cardsExiledWithThis"`, `"createdTokenThisTurn"`, `"enchantedPlayersTurn"`, `{ "classLevelAtLeast": 2 }`, and
  `{ "counters": 20, "kind": "any" }` (counters of every kind).
- Target kind `spellOrCreature`: a spell on the stack (not this source) or a creature permanent ("target spell or creature"); a filter applies to both.
- Target kind `ability` with `"triggeredOnly": true`: a triggered ability only.
- Target rule `"targetRule": "shareCreatureType"`: all the targets share a creature type. A mode takes its own `targetRule`.
- Target rule `"allDifferent"` on a spell or ability: its targets are all different from each other (see "Modal spells" above for modes).
- Subjects `sourceOwner` (the source's owner), `playersOtherThanSourceOwner` (each player except that owner, in turn order) and
  `triggeredController` (the controller of the triggering object).
- Conditions `"creatureAttackingYou"` (a creature is attacking you), `"yourMainPhase"`, `"foretold"`, `{ "spentToCast": "{W}{W}" }`
  (at least that much of those colors was spent to cast it) and `{ "attackedWith": 2, "filter": f }` (at least that many of your
  attackers matching the filter attacked this turn).
- Quantities `{ "greatestPowerAmong": filter }` (the greatest power among the matching permanents), `"spellsAndAbilitiesCounteredThisWay"`,
  `"colorsSpentToCast"` (the colors of mana spent to cast the source), `"chosenPlayerExtraCardsInHand"` (how many more cards the chosen
  player has than you, at least 0), `"triggeredPowerToughnessDifference"` (the absolute difference between the power and toughness of
  the triggered object) and `"chosenPowerDifference"` (the difference between the powers of two chosen objects; 0 unless two are chosen).

### Filters and counters
- Filters `lessManaValueThanSourcePower`, `attackingYourOpponent`, `basePower: 1`, `basePowerOrToughness: 1`, `wasCast: false`,
  `atMostManaValueOfTriggered` and `notPutByThis`.
- Counter kinds: `hoofprint`, `ingredient`, `acorn` and `growth`.
- Predefined token: `"Blood"`.
- Filters `powerGreaterThanEachOther` (its power is greater than each other creature's), `maxPowerPlusToughness: 5` (power plus
  toughness at most that), `maxManaValueTriggeredCounters` (mana value at most the counters on the triggered creature),
  `notTriggeredCard` (not the card the trigger is about) and `singleTarget` (a spell with a single target).
- Counter kinds `dream` and `tower`.

### Champion (rule 702.72)
- Effect `{ "champion": filter }`: when the source enters, its controller may exile another permanent they control that matches
  the filter. The exiled card is linked to the source, and the trigger `"championed"` runs about that card. If no card is
  exiled, the source is sacrificed.
- A champion card's script pairs that enters effect with a `"leaves"` trigger whose effect is `{ "returnLinkedExiled": true }`:
  when the source leaves the battlefield, the linked card comes back.
- `Champion` is a scripted keyword (`CardFactory`), so the script carries these triggers.

## Blight, evoke, encore, clash, manifest and companion

- **Blight N** (put N -1/-1 counters on a creature you control, chosen as it happens):
  - Cost token `blight:N` in an activated cost (`"{1}, blight:2"`). In an extra-cost object (`additionalCost`,
    `additionalCostOptions`, a `mayPay` `cost`, `wardCost`, `kickerCost`): `"blight": N`, or `"blight": "X"` (N is the X
    announced as the spell is cast). As a cost it can't be paid without a creature that can take -1/-1 counters.
  - Effect `{ "blight": N, "who": subject }` (`who` defaults to `"you"`; also `"opponents"` or `"target"`). Each player
    chooses in APNAP order, then the counters go on together. A player with no creature does nothing. The choice has
    purpose `Weaken`; bots put the counters on the least valuable creature that survives them.
  - The board shows "X blights N: card". The blighted creatures are "found" for the next effects.
- **Optional additional cost** (card-wide): `"optionalAdditionalCost": extra` is "As an additional cost to cast this spell,
  you may [cost]". It is asked as the spell is cast, and only when the spell can be cast with it. Condition
  `"additionalCostPaid"`. A spell's `"whenAdditionalCostPaid": { … }` replaces the spell when the cost is paid, like
  `whenKicked` (for example "choose both instead"). It is not kicker: `"kicked"` doesn't see it. Copies keep it.
- **`"maxX": quantity`** (card-wide): "X can't be greater than [quantity]" when casting, e.g. `"greatestToughness"`.
  `"additionalCost": { "blight": "X" }` makes the spell ask for X even with no {X} in its cost.
- **Wither**: a keyword read from the card data, no script. Damage that a source with wither deals to a creature is
  -1/-1 counters put on it by the source's controller. It is still damage for lifelink, deathtouch and triggers.
- **Evoke**: read from the rules text ("Evoke {1}{G}", hybrid allowed, or "Evoke—Exile a green card from your hand"), no
  script. Each card with evoke gets the trigger "when this enters, if its evoke cost was paid, its controller sacrifices
  it", an enters trigger like any other, so the card's own enters abilities can be ordered before it and still resolve.
  Condition `"evoked"`. Bots don't evoke when they can pay the full cost.
- **Encore**: read from the rules text ("Encore {cost}"), no script. Activated from the graveyard as a sorcery, and the card
  is exiled as the cost is paid. For each opponent, one token copy attacks that opponent this turn if able, with haste (not
  copiable values). Each is sacrificed at the next end step.
- **Endure N**: effect `{ "endure": N, "what": subject }` (`what` defaults to `"self"`). The controller of each permanent chosen
  by the subject is asked yes or no: yes puts N +1/+1 counters on it; no, or when it can't have counters, creates an N/N white
  Spirit token. Endure 0 does nothing. If the permanent ("self" or "triggered") has left the battlefield, the ability's controller
  creates the token. The rules text "Endure N" is not read; the card needs the script.
- **Mobilize N**: read from the rules text ("Mobilize 2"), no script. It is a trigger "whenever this creature attacks" that
  creates N 1/1 red Warrior tokens tapped and attacking (the controller chooses what each one attacks), sacrificed at the
  beginning of the next end step. For "Mobilize X, where X is …", the script needs the trigger `"attacks"` with the effect
  `{ "mobilize": quantity }` (the quantity is X).
- **Harmonize**: read from the rules text ("Harmonize {cost}"), no script. The card can be cast from the graveyard for that cost
  only, unless something else lets it be cast from there. As it is cast, the caster may tap an untapped creature they control;
  the spell costs {X} less, X being that creature's power. That creature is tapped as the cost is paid, and its mana can't
  pay for the spell. The spell is exiled when it leaves the stack.
- **Compleated**: a keyword read from the card data, no script. The permanent enters with two fewer loyalty counters for
  each of its own Phyrexian symbols paid with life. Life pays the symbols that other effects made Phyrexian first.
- **Clash**: effect `{ "clash": true, "ifWin": [ … ], "else": [ … ] }`. The controller chooses an opponent, and both reveal
  the top card of their library. Each, in APNAP order, puts theirs on the top or the bottom (bots choose as they do for
  scry). The greater mana value wins; a tie runs `else`. An empty library reveals nothing, which any card beats.
  `"repeatProcess": true` in `ifWin` repeats the spell's or ability's effects from the start, so the clash happens again.
  The board shows "X clashes with Y: A vs B — X wins".
  `"with": "defendingPlayer"` in the clash effect: the clash is against the defending player of the attack that triggered the ability,
  not an opponent the controller chooses (with no such player, the controller chooses as usual). If that player has lost, there is no
  clash and the `else` effects run. Trigger `youWinClash` (see the triggers below): each permanent the winner controls triggers.
- **Manifest**: effect `{ "manifest": N, "who": subject }` (`who` defaults to `"you"`, e.g. `"targetController"`). The top card
  of that library goes onto the battlefield face down as a 2/2 creature. A manifested creature card can be turned face up
  for its mana cost (X = 0) as a special action, besides morph if it has morph. No other card can be turned face up this way.
- **Companion**: card-wide `"companion"` is either `"noRepeatedManaSymbols"` (the enum `CompanionCondition`: no card in the starting
  deck has the same mana symbol twice in its mana cost) or an object of conditions that must all hold (API 77): `"among"` (the cards
  the rest is about, a card description), `"each"` (what each of those cards must be), `"differentNames": true`, `"shareCardType": true`
  (they all share a card type) and `"extraCards": N` (at least N cards more than the format's minimum deck size). A card description
  takes `"types"`, `"not"` (none of these card types), `"subtypes"`, `"minManaValue"`, `"maxManaValue"`, `"evenManaValue"` or
  `"oddManaValue"`, and `"hasActivatedAbility"`. Outside the game a card has its front face's characteristics, and a split card's mana
  value is that of both halves together. Before the game, each player in APNAP order may reveal a companion
  from outside the game whose condition their starting deck (library and commanders) meets. Once per game, at sorcery
  timing, they may pay {3} to put it into their hand (a button on the board). In Commander, one companion may wait in the
  sideboard, within the color identity; the deck check warns when the deck misses the condition. Commander games pass the
  companions as the cards outside the game.

## Keywords, costs, triggers, conditions, quantities and special effects

### Keywords read from the card data or rules text
- **Ninjutsu**, **firebending N**, **Ward—{2}, Pay 2 life**, **Equip commander {N}** and **Hexproof from each color**: read from the printed keyword line
  (`CardFactory`). No script is needed.
- A card is unsupported when its Aura has no `"aura"` in its script (what it enchants), or when a printed line is only an action word
  with a period ("Proliferate.") and its script doesn't carry it out.
- **Storm, Delve, Improvise, Undaunted, Conspire, Devour N, Dash, Miracle, Madness, Replicate, Spectacle, Overload, Emerge, Splice onto ...
  and Escalate with a mana cost** (API 67): read from the card's printed keyword line (`CardFactory`). A script gives them only to
  override the printed line, or when the cost isn't mana. A card with **Retrace** or **Afflict** whose script lacks it is reported as
  unsupported: Retrace needs `"graveyardCastCost"`, and Afflict needs a script ability whose text starts with "Afflict".
- **Decayed**, **Flanking**, **Battle cry**, **Mentor** and **Hexproof from monocolored**: keywords read from the card data, no
  script. Decayed: it can't block; when it attacks, it is sacrificed at end of combat (a trigger). Flanking: each blocker without
  flanking gets -1/-1 until end of turn (one trigger per blocker). Battle cry: when it attacks, each other attacking creature gets
  +1/+0 (one trigger per instance). Mentor: when it attacks, a +1/+1 counter goes on target attacking creature with lesser power.
  Hexproof from monocolored: opponents' monocolored spells and abilities from monocolored sources can't target it.
- **Banding** (rule 702.22): a keyword read from the card data, no script. As attackers are declared, the attacking player may form a
  band: each attacking creature with banding picks its band mates from the other attackers at the same player or planeswalker, any
  with banding and at most one without. A band lasts for the rest of combat, and a creature is in one band at most. If a band member
  is blocked, the blocker blocks every other member of the band too (702.22h). Dividing combat damage: when an attacking creature is
  blocked by a creature with banding, the defending player divides its damage (702.22j); when a blocking creature blocks a creature with
  banding, the active player divides its damage (702.22k). When the dividing player is the opponent of the creature's controller, the
  suggestion puts all the damage on the creature that survives it best, or on the least valuable one when none survives. The computer player forms a
  band with every other attacker with banding and the best one without.
- **Graft N**: scripted, not derived. The creature enters with `"entersWithCounters": N`. Its trigger is `creatureEnters` with a filter
  for other creatures (any controller), `"if": { "counters": 1 }` (it has a +1/+1 counter), `"may"`, and `{ "moveCounter": … }` from
  itself to the triggered creature (rule 702.58).
- **Riot**: a keyword read from the card data, no script. As it enters, its controller answers yes (a +1/+1 counter) or no
  (haste). One answer for each instance.
- **Fabricate N**: read from the rules text, no script. When it enters, its controller may put N +1/+1 counters on it; if not,
  N 1/1 colorless Servo artifact creature tokens are created (effect `Fabricate`, see Endure above for the same choice).
- **Eternalize {cost}** and **Embalm {cost}**: read from the rules text, no script. Activated from the graveyard as a sorcery; the
  card is exiled as the cost is paid. The token copy has no mana cost. Eternalize: a 4/4 black Zombie. Embalm: a white Zombie,
  its size kept.
- **Suspend N—{cost}**: read from the rules text, no script. Cast from the hand for the suspend cost, rather than its mana cost: the
  card is exiled with N time counters and is suspended. Only when the card could be cast from where it is now, with its own
  timing (flash included).
- **Dredge N**: read from the rules text, no script. When its controller would draw a card, they may mill N cards instead and
  return this card from their graveyard to their hand. Only with at least N cards in the library. The player is asked before the
  draw; declining lets another draw replacement apply.
- **Demonstrate**: read from the rules text, no script. When its controller casts it, they may copy it; if they do, an opponent
  they choose also copies it. Each copy may have new targets chosen.
- **Omen**: an Adventure whose spell half has the Omen type. As the spell resolves, it is shuffled into its owner's library, not
  exiled.
- **Myriad**: `"myriad": true` (see above). Its tokens are exiled at end of combat. Options on the effect: `"mandatory": true` (no
  choice to skip an opponent), `"playerOnly": true` (only the defending player is attacked, not their planeswalkers), `"notLegendary": true`
  (the copies aren't legendary) and `"sacrificeAtEndOfCombat": true` (the copies are sacrificed, not exiled).
- **Plot {cost}**: read from the rules text, no script. A special action at sorcery speed: from the hand, the card is exiled face
  up and pays the cost, and it becomes plotted. On a later turn it can be cast from exile without paying its mana cost, only at
  sorcery speed (even an instant or a card with flash). `Card.PlottedTurn` holds the turn it was plotted.
- **Mayhem {cost}**: read from the rules text, no script. The card may be cast from its owner's graveyard for the mayhem cost, only
  on the turn it was discarded (`Card.DiscardedTurn`). Lands can't be cast with a mayhem cost; a land whose Mayhem line has no cost
  is played from the graveyard instead (see "Web-slinging and mayhem" below).
- **Bargain**: read from the rules text, no script. An optional additional cost: "you may sacrifice an artifact, enchantment, or
  token" as the spell is cast. Condition `"additionalCostPaid"` (it was bargained). It works like the card-wide
  `"optionalAdditionalCost"`, derived from the keyword.
- **Teamwork N**: read from the rules text, no script. An optional additional cost: tap creatures you control with total power N
  or more. It is not crewing: a creature's crew bonus (`crewsAsThoughPowerGreater`) doesn't count. Condition `"additionalCostPaid"`.
- **Collect evidence N**, **Earthbend N** and **Airbend** are keywords the card's script spells out (see Costs and Effects below).
- **Soulbond** (rule 702.95): a keyword read from the card data, no script. When a soulbond creature enters, its controller may
  pair it with one other unpaired creature they control (up to one). When another creature enters under that controller's
  control and both are unpaired, the controller may pair the two (yes or no). A pair holds until either creature leaves the
  battlefield, stops being a creature or changes control; then it ends for good (rule 702.95e). The shared part is a static with
  the scope `"affects": "selfAndPaired"`, e.g. `{ "static": { "affects": "selfAndPaired", "keywords": ["Deathtouch"] } }`. It applies
  to the source and its partner while they are paired, and to nothing otherwise.
- **Haunt** (rule 702.55): a keyword read from the card data, no script. When a creature with haunt dies, its controller exiles it
  haunting target creature (a triggered ability with a target, rule 702.55a). A haunt instant or sorcery
  does the same when it is put into a graveyard after resolving. The exile applies to that same object only. While it is haunting,
  a `"hauntedCreatureDies"` ability on the exiled card triggers when the haunted creature dies, and its owner controls it. The
  haunting ends when either card leaves its zone.
- **Assist** (rule 702.132): a keyword read from the card data, no script. When the spell is cast, after convoke is paid and before
  the caster pays mana, the caster chooses another living player or "No one", if the cost left has generic mana. The chosen player
  chooses how much generic mana to pay (0 up to the generic part of the cost) and pays it from their own mana; the caster pays the
  rest. A payment is announced as a choice. A computer player never helps.

### Costs
- `life:X`: "Pay X life", with X announced with the other costs.
- `discardHand`: "Discard your hand". An empty hand pays it too.
- `discard:creature`: discard a creature card from the hand (any card type name works in place of `creature`).
- `exileGraveyardCards:X`: exile X cards from your graveyard, X announced. Add a type to choose the kind: `exileGraveyardCards:X:creature`.
- `returnPermanent:land*2`: return two lands you control to their owner's hand (the number after `*`).
- `sacrificeEach:Swamp+Forest`: sacrifice one of each named subtype, each a different permanent.
- `sacrificeEachNamed:First Name+Second Name`: sacrifice one creature with each name, each a different creature.
- `returnToHand`: return this permanent to its owner's hand as the cost.
- `discardThis` (activated from the hand, e.g. channel): see "Discard this card" above.
- `exileCardFromHand`: "Exile a card from your hand" (any card, chosen as the cost is paid). Different from `exileFromHand`, which
  exiles this card from your hand.
- `"costReductionPerTargetColor": true` on an activated ability: it costs {1} less to activate for each color of the creature
  it targets. The cost shown before targets are chosen uses the best legal target.
- `"xFromDiscardedManaValue": true` (API 72) on an activated ability with a discard cost: X is the mana value of the card discarded, and
  only cards with that mana value can be discarded. X is announced before the ability is activated, among the values that give it a legal
  target; with one such value, it is taken without a question.
- `"xFromSacrificedManaValue": {"targetOffset": 1}` on an activated ability: "Sacrifice a creature you control with mana value X:
  return target creature card with mana value X plus 1". X is announced first, then the sacrificed permanent's mana value must
  be X and the target's must be X plus the offset (the offset defaults to 0).
- Counter kinds `-0/-1`, `rally` and `void` (for `addCounters`, `removeCounters` and the rest). Experience counters belong to
  the player, not to a card: the effect `"getExperienceCounter": true` adds one, the quantity `experience` counts them. The board
  shows them on the player's side.
- `"collectEvidence": N` in an optional or additional cost object (`"optionalAdditionalCost": { "collectEvidence": 6 }`): collect
  evidence N (rule 701.59a). As the cost is paid, the player exiles any number of cards from their graveyard with total mana value N
  or more. The cost can't be paid without enough mana value; the computer player picks the fewest cards that reach the total.
- Activated ability `"powerUp": true`: "Activate only once", and it costs less when the permanent entered the battlefield this turn.
  Each colored symbol of the permanent's mana cost takes one of that color off the ability's cost (or, when the cost has no such
  symbol, one generic), then the generic part of the permanent's mana cost is taken off too.

### Triggers
- `opponentSearchesLibrary`: whenever an opponent searches their own library (the opponent is the triggered player). Every search
  of a player's own library counts, whichever effect does it.
- `enchantedPlayerAttacked`: "whenever enchanted player is attacked", for an Aura that enchants a player. The triggered player is
  the attacking player. Planeswalkers of that player don't count.
- `opponentsDealtCombatDamage`: any turn, when an opponent is dealt combat damage. It triggers once per combat damage step; its
  batch is the creatures that dealt the damage. (The "during your turn" variant is `opponentsDealtCombatDamageDuringYourTurn`.)
- `becomesMonstrous`: when the permanent becomes monstrous (its monstrosity ability resolved).
- Trigger options, on the ability object next to `trigger`:
  - `"spellsToo": true`: a becomes-the-target trigger also counts creature spells you control on the stack ("a creature you
    control or a creature spell you control").
  - `"fromZone": "library"`: a put-into-graveyard trigger only counts cards that came from that zone.
  - `"sumAmounts": true`: a batched trigger's amount is the total of the batch (`"triggerAmount"` reads it).
  - `"firstCountersThisTurn": true`: a counters-placed trigger only fires the first time counters are put on that creature this turn.

### Conditions
- `{ "batchHas": filter }`: the trigger's batch (as it last existed) has a card or permanent matching the filter, e.g. "if any of
  that damage was dealt by a Warrior".
- `"castThisWay"`: true when an earlier effect of the same ability cast a spell ("if you do", after "you may cast that card").
  The `castFromGraveyard` effect sets it.
- `"youAttackedWithCommanderThisTurn"`: during any turn you attacked with a commander (a commander attacked under your control
  this turn).
- `"yourEndStep"`: during your end step.
- `"descended"`: you descended this turn, i.e. a permanent card (not a token) of an artifact, creature, enchantment, land,
  planeswalker or battle type was put into your graveyard from anywhere this turn. Also usable with a spell's `extraModeIf`.
- `{ "not": … }` inside an effect's `if` is judged with what the effect knows: the triggered player and the results of the
  earlier effects.

### Quantities
Numbers in effects can also be these strings:
- `"totalToughness"`: the total toughness of the creatures you control.
- `"lifeLost"`: the life you lost this turn.
- `"countersOnSelf"`: the counters of every kind on the source.
- `"tokensCreatedThisTurn"`, `"nontokenCreaturesDiedThisTurn"` (any controller), `"cardsToGraveyardFromHandOrLibraryThisTurn"`.
- `"commanderCasts"`: the times you cast a commander from the command zone this game.
- `"counterKindsAmongYourCreatures"`: the different kinds of counters among the creatures you control.
- `"affectedHalfLife"`: half the affected player's life, rounded up. `"attackersOfAffectedPlayer"`: the creatures attacking that
  player (not their planeswalkers).
- `"cardsInAllGraveyards"`: the cards in all graveyards.
- `"triggeredPlusOneCounters"`: the +1/+1 counters on the trigger's object, as it last existed.
- `"destroyedToughness"`: the toughness of the creatures destroyed this way, as they last existed.
- `"triggeredSpellTargets"`, `"triggeredSpellPermanentOrPlayerTargets"`: the targets of the spell the trigger is about (all, or the
  permanents and players among them).
- `"greatestOtherToughness"`: the greatest toughness among your creatures other than the source.
- `"experience"`: your experience counters. `"cardsExiledWithSource"`: the cards exiled with the source, as it is now.
- `"differentlyNamedTokens"`: the number of differently named tokens you control.
- `"youSacrificedThisTurn"`: the permanents you sacrificed this turn. `{ "youSacrificedThisTurn": filter }`: only those that match the filter.

### Tokens
- `"Gold"` (a predefined token name, like `"Treasure"`): a colorless Gold artifact token, "Sacrifice this artifact: Add one mana
  of any color."
- `"crewsAsThoughPowerGreater": N` (token): it crews Vehicles and saddles Mounts as though its power were N greater. Not for
  teamwork. Ignored once it has lost all its abilities.
- `"crewOnly": true` (token, with `"crewsAsThoughPowerGreater"`): the bonus applies only when it crews. Saddling ignores it.

### Targets
- `"distinctFrom": n` on a target: this target must be different from the other targets from slot n on (not from the earlier
  ones). "Tap two target permanents" after other targets is one use.
- `"countOf": quantity` on a repeated target: "each of X target …", exactly that many (not "up to"). With a cost
  `sacrifice:creature*X` or `"removeCounters:X"` (API 63), `"countOf": "X"` on the targets announces X before the targets are chosen.
- `"upTo": n` on a target: up to that many targets. `n` can be a number (such as 100) or a quantity.
- `"ownedByTarget": "target"` (or `"target2"`): a target card in a graveyard that is owned by the player chosen for that earlier
  target.

### Effects and options
- `divideDamage` with `"notAmongLast": n`: the last n targets are not part of the division (for example "Tap two target permanents"
  after the damage targets).
- `become` with `"addColors": ["B"]`: the object is that color in addition to its other colors.
- `returnFromGraveyard` with `"differentNames": true` (no two chosen cards share a name) or `"tapped": true` (they enter tapped).
  `"totalManaValueAtMost": N` (up to that many cards with total mana value N or less): chosen one at a time, within what is left
  of the total.
- `{ "earthbend": N, "what": subject }` (what defaults to the first target, a land you control): earthbend N. The land becomes a
  0/0 creature with haste that is still a land, with N +1/+1 counters on it. When it dies or is exiled, it returns to the
  battlefield tapped (a lasting `whenDiesThisTurn`, see below). Write the target in the ability's `targets`.
- `{ "search": …, "withCounter": kind, "withCounterCount": N }`: a card found and put onto the battlefield enters with N counters
  of that kind (default 1).
- `returnExiledWithThis` with `"to": "battlefield"`: the cards exiled with the source return to the battlefield at once, under their
  owners' control, instead of to the hand.
- `lookAtTop` with `"rest": "hand"`: the cards not put elsewhere go into the hand.
- `exileTopPlayable` with `"anyColorMana": true`: you may spend mana as though it were mana of any color to cast those cards; a
  {C} symbol still needs colorless mana. `"while": condition` limits the play permission to while the condition holds.
- `castFromHandFree` with `"lesserSharingTypeWithTriggered": true`: the spell cast free has a lesser mana value and shares a card
  type with the triggering spell.
- `youCantCastSpellsThisTurn`: "You can't cast additional spells this turn." (flag)
- `"youCantCastSpellsUntilYourNextTurn": true`: you can't cast spells until your next turn begins (the restriction ends as your turn starts).
- `doubleTokensThisTurn`: until end of turn, each time tokens would be created under your control, twice that many are created
  instead (flag).
- `mayChooseModes`: on a modal ability with `"chooseCount": 2`, "you may choose two": exactly that many modes, or none. With none,
  the ability does nothing.
- `"exiledCardAbilities": filter` (a static ability, `"static"` object): the affected permanents have the activated and mana
  abilities of the cards exiled with the source.

### Special effects of the set's cards
Each is one flag or one value, in the effect list. Where each one runs is in docs/engine-map.md.
- `castFromGraveyardFree`: filter. The controller may cast one matching spell card from their graveyard without paying its mana
  cost, as the effect resolves. `"maxManaValue"` (quantity) and `"exileAfter": true` ("if it would be put into your graveyard,
  exile it instead") are optional. `"anyNumber": true` lets the controller cast any number of matching cards this way, one at a time,
  until they stop.
- `exilesCreatureAndGraveyard`: subject. Each such player exiles a creature they control, then exiles their graveyard. The
  player chooses the creature.
- `exileRandomFromGraveyardPlayable`: flag. Exile a random card from your graveyard; you may play it this turn.
- `searchOneOfEachColor`: a list of colors, with `"to": "graveyard"` (default: hand). One card of each color is searched for, each
  one chosen separately; then the library is shuffled.
- `graveyardToLibraryTop`: number. Put that many cards from your graveyard on top of your library, in the order you choose.
  With `"filter"` and `"upTo": true` (API 61), only the matching cards are offered, and up to that many may be put (none is allowed).
- `lookTopToHandOrGraveyard`: filter. Look at the top card: if it matches, you may reveal it and put it into your hand; if not
  put into your hand, you may put it into your graveyard.
- `preventNextFromChosenSource`: `{ "effects": [ … ], "text": "…" }`. The next damage from a source you choose to you this turn is
  prevented; the effects run as a reflexive trigger about that source (with `"immediately": true`, right after the damage event).
  `"amount"` (a quantity) prevents up to that much damage instead of only the next damage. `"andYourPermanents": true` prevents the
  damage to permanents you control too. With `"amount"`, `"triggerAmount"` in the effects is the amount prevented (as a reflexive trigger, or right after the damage event with `"immediately": true`);
  with `"immediately"` the effects can name the targets the spell was cast with (for example
  "that much damage to any target"). A target that has left the battlefield (or a player who has left the game) is not used.
- `counterPerColorWinOnFive`: filter. For each color, put a +1/+1 counter on a permanent you control of that color that matches the
  filter. Putting counters on five of them this way wins the game.
- `exiledCopyAttackingEachOpponent`: flag. For each opponent, a tapped token copy of the card exiled with the source attacks that
  opponent. At your next end step those tokens are sacrificed.
- `opponentChoosesFromYourGraveyard`: filter. You pick an opponent, who chooses a matching card from your graveyard; it goes to your
  hand.
- `handBottomExileOfThree`: flag. Look at the top three cards: one goes to your hand, one to the bottom of the library, one is
  exiled and playable this turn. Fewer cards fill the slots in that order.
- `eachKeepsTotalPowerAtMost`: number. Each player chooses any number of creatures they control with total power N or less; then
  they sacrifice all other creatures they control.
- `attackRandomOpponentNotAttackedLastCombat`: flag. The creature attacks a random opponent it didn't attack in your last combat, if
  able. If there is no such opponent, it is tapped.
- `playOpponentsExiledWithCounterFree`: a counter kind. Choose an exiled card an opponent owns with that counter; you may play it this
  turn without paying its mana cost.
- `opponentShufflesOneCastRestFree`: flag. An opponent chooses one of the cards found and exiled; it is shuffled into your library.
  You may cast the other cards without paying their mana costs, one at a time, in any order.

- `blocksThisCombatIfAble`: the subject that must block. `"attacker"` (a subject, default `"self"`) is the creature it must block. With
  `"thisTurn": true` the requirement holds in every combat this turn, not only the next one.
- `untargetableByOpponents`: subject. Each such object can't be the target of spells or abilities the effect's controller's opponents
  control this turn.
- `doubleDamageOfYourSources`: flag. This turn, if any source you control would deal damage to a permanent or player, it deals double
  that damage instead.
- `tokenWithDestroyedStats`: a token spec (as in `tokens`). After a `destroy` in the same effect list, for each creature destroyed this
  way that died (an indestructible one doesn't), a token with its last power and toughness is created.
- `selfAndBlockedOnTopThenShuffle`: flag. Put this creature and each creature it's blocking on top of their owners' libraries, then
  those players shuffle. `"andBlocking": true` (API 63): also each creature blocking this creature (or, if it has left the battlefield,
  each creature that was blocking it).
- `skipNextTurn`: subject. Each such player skips their next turn. Each use adds one more turn to skip.
- Counter kind `eon` exists (for example, an extra turn paid with an eon counter).

### Card-wide flags
- `"canAttackPlayersWhoAttackedYou": true`: the creature can attack players who attacked you during their last turn as though it
  didn't have defender. It can't attack their planeswalkers this way.
- `"opponentsCardsExiledWithVoid": true`: a card that would be put into an opponent's graveyard from anywhere is exiled with a
  void counter on it instead (not a token, not a spell copy).
- `"opponentsCantCastDuringYourTurn": true`: your opponents can't cast spells during your turn.
- `"untapDuringOthersUntapSteps": true`: untap all permanents you control during each other player's untap step. A stun counter
  still stops that untap.
- `"untapCreaturesDuringOthersUntapStepsWhile": <condition>`: while the condition holds for the permanent, its controller untaps each
  creature they control during each other player's untap step (a condition as in the Conditions table, e.g. `{ "control": filter, "count": 2 }`).
- `"yourSpellsHaveDelve": true`: spells you cast have delve.
- `"spellsCantBeCountered": true`: spells can't be countered.
- `"playLandsFromGraveyard": true`: you may play lands from your graveyard. With `"playLandsFromGraveyardOption"`, only while the
  option chosen as it entered applies.
- `"graveyardInstantsAndSorceriesHaveFlashback": true`: each instant and sorcery card in your graveyard has flashback; the flashback
  cost is its mana cost.
- `"creatureTokensBecomeAngels": true`: if one or more creature tokens would be created under your control, that many 4/4 white
  Angel creature tokens with flying and vigilance are created instead.
- `"instantSorceryTriggersTwice": true`: when you cast or copy an instant or sorcery, a triggered ability of a permanent you control
  that it causes to trigger triggers one more time.
- `"opponentsGroundCantBlockSmall": true`: creatures your opponents control without flying or reach can't block creatures with
  power 2 or less.
- `"xIsSacrificeCount": true`: X is the number of permanents sacrificed for a "sacrifice X" additional cost (announced with it).
- `"doublesDamageOfCreaturesEnteredThisTurn": true`: a creature you control that entered this turn deals twice that much damage.
- `"castSpellsFree": filter`: you may cast spells matching the filter without paying their mana costs.
- `"costIncreaseIfTargets": { "amount": 2, "filter": filter }`: the spell costs {2} more to cast if it targets a matching object. It
  applies only once targets are chosen.
- `"enterUntappedIfControl": filter`: with a reveal-or-tapped choice as it enters, the permanents matching the filter that you
  control let it enter untapped instead. `"enterAlsoChooseColor": true` adds "choose a color as it enters" to that choice.
- `"graveyardCastFinality": true`: a permanent cast from the graveyard this way enters with a finality counter on it.
- `"countersPerArtifactManaSpent": true`: each creature you control enters with an additional +1/+1 counter for each mana from an
  artifact source spent to cast it.
- `"doublesDamageOfYourCreaturesWithCounters": true`: double all damage that creatures you control with counters on them would deal.
- `"preventsDamageToYourOtherCreaturesForCounters": true`: damage that would be dealt to another creature you control is prevented,
  and that many +1/+1 counters are put on that creature instead.
- `"extraMutagenWithTokens": true`: if one or more tokens would be created under your control, those tokens plus a Mutagen token are
  created instead.
- `"drawTriggersTwice": true`: each triggered ability of a permanent you control that triggers on a draw (you draw, an opponent draws,
  a player draws) triggers one more time, once more for each such permanent.
- `"nontokenCreaturesYouControlHaveRiot": true`: nontoken creatures you control have riot.
- `"opponentsSkipExtraTurns": true`: when an opponent would begin an extra turn, that player skips it instead.
- `"enterLife": N` with `"chooseOnEnter": "basicLandType"`: as it enters, choose a basic land type; then you may pay N life (only
  if you have that much), or it enters tapped.
- `"damageHealsOtherDamage": true`: damage that would be dealt to this is dealt instead, and all other damage already dealt to it
  is healed (rule 614.1a).
- `"enteringCreaturesDontTrigger": true`: while this is on the battlefield, creatures entering the battlefield don't cause abilities
  to trigger.
- `"allExiledInsteadOfGraveyard": true`: while this is on the battlefield, a card or token that would be put into a graveyard from
  anywhere is exiled instead.
- `"libraryBottomInsteadOfDying": true`: if this creature would die, it goes to the bottom of its owner's library instead.
- `"opponentsCantCastChosenColor": true` (with `"chooseOnEnter": "color"`): your opponents can't cast spells of the color chosen as this
  permanent entered. You can still cast them.

## Sacrifice deck vocabulary

- Keyword `Extort` (rule 702.101a) needs no script: it is read from the card data. Whenever its controller casts a spell, they may
  pay {W/B}. If they do, each opponent loses 1 life and they gain life equal to the total life lost this way. One trigger per
  permanent with it, for each spell its controller casts.
- Trigger `"youCommitCrime"` (rule 700.13): you cast a spell, activate an ability or put a triggered ability on the stack that
  targets an opponent, a permanent or spell an opponent controls, or a card in an opponent's graveyard. It triggers once per spell
  or ability; a copy of a spell isn't cast. `"fromGraveyard": true` makes it work from the graveyard.
- Card-wide `"yourSwampsExtraBlack": true`: "Whenever you tap a Swamp for mana, add an additional {B}." Like `yourForestsExtraGreen`.
- Condition `{ "opponentLifeAtMost": 10 }`: an opponent has that much life or less. Often a static's `"while"`.
- Effect option `"devotionToThatColor": true` on `{ "addManaAnyColor": 1 }`: adds mana of the chosen color equal to your devotion
  to that color (rule 700.5).
- Effect `{ "opponentsMaySacrificeSharingType": { "loseLife": 2, "draw": 1 } }`: after this ability sacrificed a permanent (`"it"` is
  the last one sacrificed this way, as with `"if": "youSacrificed"`), each opponent in turn order may choose a permanent they control
  that shares a card type with it. The chosen permanents are sacrificed together. For each opponent who doesn't choose, that player
  loses `loseLife` life and you draw `draw` cards.
- Card-wide `"yourDyingTriggersExtra": true`: "If a creature dying causes a triggered ability of a permanent you control to trigger,
  that ability triggers an additional time." It counts each such permanent you control, including one that left the battlefield in
  the same event (rule 603.10a). An ability that works from a graveyard isn't a permanent's, so it doesn't get the extra trigger.

## Rooms, dread, rule flags and face-down effects

### Rooms and doors
- **Room**: a card with `"split": [ door, door ]` whose two halves are both permanents (rule 709.5). Each door is a full script, so
  its abilities and rules are its own. The door's name, mana cost and oracle text come from the card data. On the battlefield a
  Room has the name, mana cost, text and rules of its unlocked doors (both, when both are unlocked). With both doors locked it has no
  name, cost or text. A Room spell enters with the door it was cast as unlocked.
  `{ "split": [ { "abilities": [ { "trigger": "youUnlockThisDoor", "effects": [ { "draw": 1 } ], "text": "…" } ] }, { "abilities": [] } ] }`
- Unlocking is a special action at sorcery speed: the controller pays the door's mana cost, and it doesn't use the stack. A locked
  door of a Room you control can be unlocked any time you could cast a sorcery.
- Root `"unlockCostsLess": 1`: "Unlock costs you pay cost {1} less" (summed over your permanents with text abilities).
- Mana for doors: `"forUnlock": true` on a mana option (`extraMana`) or an `addMana` effect lets the mana pay to unlock a door.
  `"onlyFor": filter` on `addMana` limits the spells it may pay for. `"onlyFor": "none"` on an `extraMana` option means it pays for no
  spell (only for unlocking or turning a permanent face up). Example: `{ "addMana": "{U}", "onlyFor": filter, "forUnlock": true }`.
- Effect `{ "unlockDoor": "target" }`: unlock a locked door of that Room. `{ "unlockDoor": true }` (no subject): unlock a locked door of
  a Room you control, chosen as it resolves, not targeted. Add `"orLock": true` to lock or unlock a door instead.
- Triggers on a door: `youUnlockThisDoor` ("when you unlock this door", also when the Room enters with that door unlocked, from the
  door the ability is printed on). `youFullyUnlockRoom` ("whenever you fully unlock a Room", on any permanent of yours with the ability).

### Dread, face-down and rule-flag vocabulary
- Effect `{ "manifestDread": true, "who": subject, "times": quantity }` (rule 701.62a): look at the top two cards of the library, manifest
  one and put the other into the graveyard. `who` defaults to `"you"`. `"times"` repeats it. Trigger `youManifestDread` ("whenever you
  manifest dread").
- Effect `{ "manifestFromHand": true }`: manifest a card from your hand (rule 701.40a).
- Effect `{ "turnFaceUp": "target" }`: turn that creature face up (rule 708.8; no cost). `{ "revealFaceDown": "target" }`: reveal a
  face-down permanent; if it's a creature card, its controller may turn it face up.
- Trigger `turnedFaceUp`: when this permanent is turned face up. Trigger `yourPermanentTurnedFaceUp` with `"filter"`: whenever a
  matching permanent you control is turned face up (the observer sees itself too).
- Condition `"faceDownActivityThisTurn"`: a permanent entered face down under your control this turn, or you turned one face up this turn.
- Filter `"faceDown": true` (a face-down permanent) or `false` (a face-up one).
- `reanimate` and `reanimateAll` take `"faceDown": true` (it returns face down, a 2/2), `"faceUpOrDown": true` (its controller
  chooses) and `"faceDownAs": token spec` (the characteristics the face-down permanent has, written as a token).
- `"controllersMayExile": "chosen"` (effect): for each permanent chosen this way, its controller may exile it.
- Root `"rules": [ … ]`: card-wide rules that are flags, in effect while the permanent is on the battlefield with its abilities. Names are
  the `ExtraRules` flags, camelCase, in any case: `"noLossForZeroLife"`, `"yourSpellsForFiveColors"`, `"playForestsFromGraveyard"`,
  `"freeFromExileOncePerTurn"`, `"freeFromHandOrTopOncePerTurn"`, `"lifeCastFromHandOncePerTurn"`, `"lifeCastEnchantmentOncePerTurn"`,
  `"graveyardEnchantmentsHaveEscape"`, `"handEnchantmentsHaveMiracle"`, `"yourNonlandPermanentsAndPermanentSpellsAreEnchantments"`,
  `"yourCreatureSpellsHaveConvoke"`, `"untapYourCreaturesDuringOthersUntap"`, `"opponentsCreaturesTargetableAndWardless"`,
  `"opponentsCardsExiledInsteadOfGraveyard"`, `"opponentsCardsExiledWithThis"`, `"playExiledWithThisOnYourTurnForLife"`,
  `"playExiledWithThisOnYourTurnIfOpponentLostLife"`, `"yourDamageToOpponentsMillsInstead"`, `"yourNoncombatDamageDoubledWithDelirium"`,
  `"yourCreaturesAreChosenType"`, `"enchantedCantBeTurnedFaceUp"`, `"opponentsHandSizeSevenMinusCardTypes"`,
  `"enchantedPlayerCantGainLife"`, `"opponentsStunCountersStay"`, `"lookAtOpponentsFaceDownCreatures"`. Example:
  `{ "rules": [ "noLossForZeroLife" ], "abilities": [ … ] }`.
- Root `"rules": ["landsTappedAddOneAndDamageWhileTapped"]` (a creature): "Whenever a player taps a land for mana, if this creature is
  tapped, that player adds one mana of any type that land produced. Then that land deals 1 damage to that player."
- Root `"creatureOffBattlefield": [power, toughness, "Subtype"]`: "As long as this isn't on the battlefield, it's a P/T [subtype]
  creature in addition to its other types." Example: `"creatureOffBattlefield": [2, 2, "Spirit"]`. For commander eligibility, a
  legendary card with it counts as a legendary creature (rule 903.3).
- Root `"playFromLibraryTopCost": { "sacrifice": filter }`: you may cast spells from the top of your library by paying that extra cost
  in addition to their other costs. Example: `{ "sacrifice": { "types": ["creature"], "controller": "you" } }`.
- Root `"attackTax"` may be a quantity (an object) instead of a mana cost. Its generic amount is that quantity, read as the tax applies.
  Example: `"attackTax": { "greatestManaValueInGraveyard": { "types": ["creature"] } }`.
- Keys next to `"cost"` on an activated ability: `"exileYouControl": filter` (exile a matching permanent you control as the cost)
  and `"exileGraveyardFilter": filter` (the other graveyard cards exiled for the cost must match the filter). `"discardFilter"` and
  `"sacrificeFilter"` are read from the same object. `"removeCounterKinds"` (API 58) limits a `removeCounterFrom:` cost to counters of
  the listed kinds.

### Triggers
- `yourSecondMainPhase`: at the beginning of your second main phase, on each of your turns.
- `anyPlayerDraws`: whenever a player draws a card. The triggered player is the drawer.
- `thisPutIntoGraveyard`: when this is put into a graveyard from anywhere (it triggers from there).
- `becomesTargetOfOpponentSpell`: whenever this becomes the target of a spell an opponent controls. The triggered player is that opponent.
- `creatureDiesOrExiled` with `"filter"`: whenever a matching creature dies or is put into exile from the battlefield (last known
  information). The filter's controller defaults to you. Example: `{ "trigger": "creatureDiesOrExiled", "filter": { "types": ["creature"] }, … }`.
- `yourCreaturesAttackPlayer` with `"filter"`: whenever one or more matching creatures you control attack a player. Once for each player
  attacked, and that player is the triggered player.
- `enchantedPlayerDealtDamage`: whenever the player this Aura enchants is dealt damage. The amount is that damage.
- `enchantedPlayerCastsSpell` with `"filter"`: whenever the player this Aura enchants casts a matching spell. The triggered player is the caster.
- `onlyOnce`: `"onlyOnce": true` on a triggered ability: it triggers only once, for as long as the object stays where it is.
- Cast triggers with `"spellTargets": filter` and `"spellTargetsOnlyOne": true`: the spell targets only a single matching object.
- Target spec `"notTriggeredPlayer": true`: another target player, not the player the trigger is about.
- Target spec `"onlyIfMainPhase": true`: the target exists only if the spell was cast during your main phase.

### Conditions
- `"coven"`: you control three or more creatures with different powers.
- `"sourcePowerEven"` / `"sourcePowerOdd"`: this permanent's power is even / odd. `"primeLandCount"`: you control a prime number of lands.
- `"sourceEnteredThisTurn"`: this entered the battlefield this turn. `"youDiscarded"`: the resolving effect made you discard a card.
  `"milledShareAllTypes"`: two cards that share all their card types were milled this way.
- `"triggeredPlayerFirstLossOnTheirTurn"`: the player who lost life, on their own turn, for the first time that turn.
- `"always"`: no condition (for a permission such as "you may cast this from your graveyard").
- `{ "creatureDied": filter }`: a creature matching the filter died this turn (the bare `"morbid"` is any creature).
- `{ "aPlayerLifeAtMost": 5 }`: a player (you included) has 5 life or less.
- `{ "aPlayerLifeAtMost": "halfStarting" }`: a player (you included) has at most half the starting life (twice their life is at most the starting life).
- `{ "defendingPlayerControls": filter }`: the player this attacking source attacks controls a matching object.
- `{ "sourceHadCounters": "any" }`: the source had counters of any kind.

### Quantities
- Strings: `"yourUnlockedDoors"` (unlocked doors among Rooms you control), `"yourUnlockedDoorNames"` (different names among them),
  `"cardTypesInGraveyard"` (card types among cards in your graveyard), `"beheldPower"` (the power of the behold choice, as it is or
  as it last was), `"spellX"` (the X of the source spell), `"opponentsLifeLostThisTurn"`, `"destroyedManaValue"` (total mana value
  destroyed this way), `"targetsOnBattlefield"` (targets still on the battlefield), `"cardTypesAmongBatch"` (card types in the trigger's batch).
- Objects: `{ "greatestPowerInGraveyard": filter }` (0 without a match), `{ "counters": "any" }` (counters of every kind on the source).
- `{ "quantity": quantity, "times": -1 }`: any quantity, multiplied ("-X/-X, where X is …").

### Filters
- `"notAttachedToSource": true`: not the permanent the source is attached to ("other than enchanted creature").
- `"notNamedLikeYourRooms": true`: a Room card whose name isn't the name of a Room you control.
- `"powerParityChosen": true`: its power has the parity the source chose (see `chooseParity` below).
- `"twoOrMoreCardTypes": true`: a card with two or more card types.

### Effects and options
- `{ "chooseParity": true }`: choose odd or even as it resolves; the source remembers the choice.
- `{ "millTwoWhileSharingType": true }`: mill two cards; if two cards that share a card type were milled this way, draw a card and repeat.
- `{ "opponentsCreaturesMustAttackOthers": true }`: until your next turn, your opponents' creatures attack each combat if able and
  attack a player other than you if able.
- `{ "eachPlayerReanimates": filter }`: each player puts a matching card from their graveyard onto the battlefield (they choose, and the
  cards enter together).
- `{ "shardsBecomeCopies": subject }`: your Shards become copies of that card until the next end step.
- `{ "nthResolutionThisTurn": [ [ effects ], [ effects ] ], "otherwise": [ effects ] }`: the first list the first time this ability
  resolves this turn, the second list the second time, and `"otherwise"` after the last.
- `{ "eachCreatureDamagesController": 1 }`: each creature deals that much damage to its controller.
- `{ "reanimateRandom": 2, "filter": filter }`: return that many matching cards at random from your graveyard to the battlefield. `"from": subject` (API 61) takes them from the graveyard of the player the subject matches instead.
  With `"exileIfLeaves": true`, each one that returns is exiled instead when it leaves the battlefield. The cards that entered
  this way are the subject `"enteredThisWay"` for the later effects.
- `{ "returnRandomToHand": quantity }`: return that many cards at random from your graveyard to your hand (all of them if fewer).
- `{ "eachPlayerChoosesCreatureToDestroy": true }`: starting with the next opponent, each player chooses a creature you don't control;
  the chosen ones are destroyed.
- `{ "handTopBottom": true }`: look at the top three cards; put one into your hand, one on top and one on the bottom.
- `{ "randomGraveyardCardBack": true }`: a random card in your graveyard: a creature goes onto the battlefield, anything else into your hand.
- `{ "exiledForCostPlayable": true }`: you may play the cards the cost exiled this turn.
- `{ "attacksRandomOpponent": true }`: an opponent is chosen at random; this creature attacks that player this combat if able.
- `{ "attacksPlayerUntilEndOfYourNextTurn": "self", "player": subject }` (API 68): the creature (the first subject) attacks the player
  (the second subject) each combat if able, until the end of your next turn. It is set up at resolution; it ends at the end of your
  next turn, and a creature that leaves the battlefield and comes back is no longer bound.
- `{ "exileGraveyardWithTypesReturnOne": 4 }`: you may exile any number of graveyard cards with four or more card types among them; if
  you do, put a permanent card from among them onto the battlefield with a finality counter.
- `{ "sacrificeSharingTypeToReturnTarget": true }`: you may sacrifice a permanent sharing a card type with the chosen card in your
  graveyard; if you do, return that card to the battlefield.
- `{ "revealTopCastIfLesser": true }`: reveal the top card; you may cast it free if it's a spell with lesser mana value than the trigger's spell.
- `{ "exileTopCastOnePerType": 8 }`: exile that many cards from the top; you may put a land from among them onto the battlefield, and
  until end of turn cast one spell of each nonland card type among them without paying its mana cost.
- `{ "exileAllCreaturesFractals": token spec }`: exile all creatures; each player creates a 0/0 Fractal with counters equal to the total
  power they had exiled.
- `{ "wheneverCreatureDiesThisTurn": [ effects ], "text": "…" }`: a delayed trigger until end of turn: whenever a creature dies this turn.
  An optional `"filter"` limits it to the creatures that match.
- `{ "reorderTopOf": "you", "count": 3 }`: look at the top cards of that library and put them back in any order; you choose the order.
- `{ "revealTopDifferentPowers": quantity, "filter": filter }`: reveal the top cards; put any number of matching cards with different
  powers into your hand, the rest on the bottom in a random order.
- `{ "revealOnePerColorPair": N }`: reveal the top N cards. For each of the ten two-color pairs you choose one revealed card that is
  exactly those two colors (you must, when there is one). A card can be chosen once. The chosen cards go to your hand, the rest to
  the bottom in a random order.
- `{ "unlessSacrificesTarget": "target", "otherwise": [ effects ] }`: its controller may sacrifice it; if they don't, the `"otherwise"` effects happen.
- `{ "targetControllerChooses": [ effects ] }`: the controller of the first two targets chooses one; the effects then use the chosen one
  as "target" and the other as "target2".
- `{ "cantGainLifeForRestOfGame": subject }`: that player can't gain life for the rest of the game.
- `{ "exile": subject, "mayPlayThisTurn": true }`: exile it; you may play it this turn.
- `{ "exileTopPlayable": 3, "fromBottom": true }`: the bottom card of each library instead of the top.
- `{ "exileTopPlayable": 3, "castOnly": true, "permanentsOnly": true }`: you may cast permanent spells from among the exiled cards only.
- `{ "exileTopPlayable": 3, "castOnly": true, "castTypes": ["instant", "sorcery"] }`: you may cast only spells with one of those card
  types from among the exiled cards. The face actually cast counts, so an Adventure, a split half or a back face must have one of those types too.
- `{ "exileTopPlayable": 3, "notCastTypes": ["creature"] }`: you may cast noncreature spells from among the exiled cards (the opposite of
  `castTypes`: spells with one of those types are not allowed). The face actually cast counts, as with `castTypes`.
- `{ "exileTopPlayable": 3, "free": true }`: the cards may be played without paying their mana costs.
- `{ "exileTopPlayable": 3, "chooseOne": false }`: all of the exiled cards may be played, not just one (`chooseOne` defaults to true).
- `{ "exileTopPlayable": 3, "whileSourceOnBattlefield": true }`: the exiled cards stay playable only while the source object stays on the
  battlefield. Whoever controls the source does not matter.
- `{ "exileLibraryAllBut": 6, "faceDown": true }`: the rest of that library is exiled face down.
- `{ "searchHandOrLibrary": filter, "alsoGraveyard": true }`: search your graveyard, hand and library.
- `{ "castCopy": subject, "payManaCost": true }`: you may cast the copy paying its own mana cost (not free).
- `{ "castCopy": "self", "payManaCost": true }` from an ability of a card in exile: copies that card where it is (it isn't moved).
- `{ "castCopy": subject, "must": true }`: the copy is cast if able. It is not a choice.
- `{ "copy": subject, "addColors": ["red"] }`: the copy is also those colors, in addition to its copied colors.
- `{ "preventDamage": …, "whenPrevented": [ effects ], "whenPreventedText": "…" }`: for each 1 damage prevented this way, the effects happen.
- `{ "counter": subject, "exilePlayable": true, "ifPaid": [ effects ] }`: the countered spell is exiled instead of going to the graveyard,
  and its caster's opponent may cast it for free while it stays exiled. `"ifPaid"` happens when the player pays the `"unlessPays"` cost.
- `{ "revealUntil": filter, "to": "graveyard" }`: the cards revealed until the match go to the graveyard.
- `"untapUpTo"` takes a quantity as well as a number: `{ "untapUpTo": quantity, "filter": filter }`.
- `{ "exileYouControl": 1, "filter": filter }`: exile that many permanents you control matching the filter.

### Counter kinds
- `Pressure` is a counter kind too (`"pressure"` where the script takes a kind).
- `Delay` is a counter kind too. It is put on a spell exiled with `"delayCounters"` (see `exileSpell` under Effects).
- `Possession`, `Nest`, `Rev` and `Slumber` are counter kinds, named wherever the script takes one (for example
  `{ "counters": "possession" }` in a quantity).
- `Hour` and `Skewer` are counter kinds too (`"hour"` and `"skewer"` where the script takes a kind).
- `Film`, `Ingenuity` and `Fuse` are counter kinds too (`"film"`, `"ingenuity"` and `"fuse"` where the script takes a kind).
- `Manifestation` is a counter kind too (`"manifestation"` where the script takes a kind) (API 63).

## Academy set vocabulary

### Keywords
- **Increment** (rule 702.191a): a keyword line, no script. Whenever you cast a spell, if this is a creature and the mana spent on
  that spell is more than its power or its toughness, put a +1/+1 counter on it. One trigger per instance.
- **Paradigm** (rule 702.192a): read from the card data, no script. When it resolves, it is exiled instead of going to the graveyard.
  The first time a spell with this name resolves for its controller, that player gets a delayed ability: at the beginning of each of
  their precombat main phases for the rest of the game, they may cast a copy from exile without paying its mana cost. A copy that
  isn't cast ceases to exist.
- **Casualty N** (rule 702.153a): read from the rules text, no script. When it is cast, its controller may sacrifice a creature
  with power N or greater. Each one sacrificed makes a copy when the spell is cast; the copy may choose new targets.
  Card-wide `"spellsHaveCasualty": filter` (with `"spellsHaveCasualtyN": N`, default 1) gives matching spells their controller
  casts casualty N, once for each permanent that controller has with it.
- **Bestow {cost}** (rule 702.103a): read from the rules text, no script. Cast for the bestow cost, it becomes an Aura that enchants
  a creature and isn't a creature while bestowed. If its target is illegal as it resolves, it enters as a creature. If it later
  becomes unattached or attached illegally, it stops being an Aura and is a creature on the battlefield.
- **Echo {cost}** (rule 702.30a): read from the rules text, no script. At the beginning of its controller's upkeep, if it came
  under their control since their last upkeep, they may pay the echo cost. If they don't, they sacrifice it.
- **Gravestorm** (rule 702.69): read from the rules text, no script. When it is cast, it is copied for each permanent put into a
  graveyard from the battlefield this turn (tokens too). One trigger for each instance of the keyword.
- **Devoid** (rule 702.114a): read from the card data, no script. The card is colorless, in every zone.
- **Protection from multicolored** (rule 702.16): a keyword line, no script. Protection from sources with two or more colors.
- **Spree** (rule 702.172): `{ "spell": { "chooseCount": N, "upTo": true, "modes": [ { "cost": "{1}", "text": "…", "effects": [ … ] } ] } }`.
  Each mode adds its `"cost"` to the spell's total. Casting offers one mode at a time while the total (mana cost plus the chosen
  modes' costs) can still be paid. At least one mode must be chosen.
- **Infect**: a keyword line, no script. Damage dealt to creatures is dealt as -1/-1 counters, as with wither. Damage
  dealt to players gives them poison counters instead of loss of life.
- **Warp {cost}** (rule 702.185a): the root `"warp": "{W}"`, no other script. Offered from the hand only, for the warp cost. The
  permanent is exiled at the beginning of the next end step, and its owner may cast it from exile on a later turn. A token is not
  cast later.
- **Case** (layout `case`, rule 719.3): a single-face card. The "To solve" line is a triggered ability:
  `{ "trigger": "endStep", "if": { "all": [{ "not": "solved" }, <condition>] }, "effects": [{ "solve": true }] }`. The solve effect
  makes it solved, announced as a choice. "Solved —" abilities use `"activateIf": "solved"`. The keyword `"Solved"` is scripted; the
  solved state ends when the Case leaves the battlefield.

### Card-wide rules
- `"graveyardAlternativeCost": "{2}{W}"`: you may cast this card from your graveyard for that cost rather than its mana cost.
- `"attackTaxPerCounter": true`: each creature with counters on it can't attack you or your planeswalkers unless its controller
  pays {X}, where X is the number of counters on that creature.
- `"plusOneCountersPlusOneOn": filter`: if +1/+1 counters would be put on a permanent you control that matches the filter, that
  many plus one are put on it instead.
- `"manaOnlyForXCosts": true`: the mana this card's mana abilities make may be spent only on costs that contain {X}.
- `"rules": ["EffectDiscardsMayGoOnTop"]`: if an effect makes you discard a card, you may put it on top of your library instead of
  into your graveyard. Costs and cleanup discards aren't affected.
- `"rules": ["YouCantCastPermanentSpells"]`: you can't cast creature, artifact, enchantment, planeswalker or battle spells.

### Static abilities
- `"protectionFromTypes": ["creature"]` (static): the affected objects have protection from those card types (rule 702.16).
- `"protectionFromChosenColor": true` (on an Aura): the enchanted creature has protection from the color the Aura's source chose.
  That protection doesn't remove the Aura.
- `"cantAttackYouOrPlaneswalkers": true` (static, with `affects`): the affected creatures can't attack you or planeswalkers you control.
- `"cantBlockYourCreatures": true` (static, with `affects`): the affected creatures can't block creatures you control.

### Tokens
- Role token: `"types": "Enchantment — Aura Role"`, `"aura": "creature"`, and static abilities for the enchanted creature. Of the
  Roles one player controls on the same permanent, only the newest stays (rule 704.5y).

### Filters
- `"maxManaValueSourceX": true`: mana value X or less, X being the X the source permanent was cast with.
- `"maxManaValueLifeGained": true`: mana value X or less, X being the life you gained this turn.
- `"maxManaValueColorsSpent": true`: mana value no more than the number of colors of mana spent to cast it.
- `"monocolored": true`: exactly one color.
- `"enchantedByYours": true`: enchanted by an Aura you control.
- `"attachedToCreature": true`: an Aura that is attached to a creature.
- `"targets": filter`: a spell on the stack that targets a permanent matching the filter.

### Triggers
- `"playerAttacksYourOpponent"`: whenever a player attacks one of your opponents. It triggers once for each opponent attacked by
  creatures of the attacking player. The triggered player is the attacker and the defending player is that opponent.
- `"creaturesAttackMatching"` with `"filter": filter`: whenever one or more creatures matching the filter attack, whoever controls
  them. Once per declaration of attackers.
- `"exiledFromLibraryOrGraveyard"` with `"batched": true`: whenever one or more cards are put into exile from your library and/or
  your graveyard.
- `"enchantedAttacks"`: the same as `"equippedAttacks"`, for an Aura's own ability. The enchanted creature is the triggered object.

### Conditions
- `"defenderHasMoreLifeThanAnotherOpponent"`: the defending player of the trigger has more life than another of your opponents.
- `{ "anyPlayerHandAtMost": N }`: some player has N or fewer cards in hand.
- `"triggeredAbilityCostHasX"`: the activated ability the trigger is about has {X} in its cost.
- `{ "foundHas": filter }`: a card the effect found (took or revealed) matches the filter.
- `"triggeredPlayerFirstLossThisTurn"`: the life loss the trigger is about is all the life that player lost this turn.
- `"modifiedCreatureDiedThisTurn"`: a modified creature (with counters, an Equipment, or an Aura you controlled) died under your
  control this turn.
- `"youPutCounterOnSelfThisTurn"`: you put a counter on this creature this turn.
- `{ "cardsExiledThisTurn": N }`: N or more cards were put into exile this turn, from anywhere.
- `{ "castXAtLeast": N }`: the X the source was cast with is at least N (0 if it wasn't cast).
- `{ "opponentCastSpellThisTurn": filter }`: an opponent cast a spell this turn that matches the filter.

### Costs
- `alternativeCost` with `"extra": { "life": N, "exileFromHand": filter }`: as part of the alternative cost, exile a matching card
  from your hand (for example `{ "colors": ["U"] }`) and pay the life.

### Quantities
- String quantities: `"cardsDrawnThisTurn"` (cards you drew this turn), `"triggeredSpellX"` (the X of the spell the cast
  trigger is about), `"manaSpentOnThis"` (mana spent to cast this spell; 0 for a copy), `"manaSpentOnTarget"` (mana spent to cast the
  target spell), `"triggeredSpellColorsSpent"` (colors of mana spent on the spell the trigger is about), `"targetHandSize"` (cards in
  the target opponent's hand), `"affectedHalfLifeRoundedDown"`, `"affectedHalfHandRoundedDown"` and `"affectedHalfPermanentsRoundedDown"`
  (half of the affected player's life, hand or permanents, rounded down), `"yourNontokenCreaturesDestroyedThisWay"` (your nontoken
  creatures destroyed by the effect, counted as each last was on the battlefield),
  `"targetCommanderCasts"` (times the commander the trigger is about was cast from the command zone, by its owner),
  `"triggeredPlayerAttackersAtYou"` (creatures of the trigger's player attacking you or your planeswalkers),
  `"yourAurasOnTriggeredAtDeath"` (Auras you controlled that were attached to the creature the trigger is about as it died),
  `"countersRemovedThisWay"` (counters removed by the `removeAllCounters` before it).
- `{ "greatestManaValueCast": filter }`: the greatest mana value among the spells you cast this turn that match the filter, as they
  were on the stack (X included).
- `{ "enteredThisTurn": filter, "evenIfGone": true }`: the permanents that entered under your control this turn, including those
  that have left (as they last existed).
- `{ "twoToThe": quantity }`: 2 to the power of the quantity (capped where no library holds that many cards).
- `{ "differentlyNamed": filter }`: the number of different names among your permanents matching the filter.

### Effects and options
- `{ "nameNonlandDiscardAll": subject }`: the controller names a nonland card. Each player of the subject reveals their hand and
  discards every card with that name.
- `extraMana` option `"whenNextCast": { "spells": filter, "effects": [ … ], "text": "…" }`: when the mana is added, a delayed
  ability starts: when you next cast a matching spell this turn, the effects happen (the spell is the one the trigger is about).
- `extraMana` option `"rider": "scryCommanderCasts"`: when you spend this mana to cast your commander, scry X, where X is the
  number of times it has been cast from the command zone this game.
- `{ "atYourNextMainPhase": { "effects": [ … ], "text": "…" }, "amount": quantity }`: at the beginning of your next main phase
  (precombat or postcombat, whichever comes first). The amount is worked out when the effect happens, and is "triggerAmount"
  in the effects.
- `{ "whenDealsCombatDamageThisCombat": subject, "effects": [ … ], "text": "…" }`: whenever that creature deals combat damage to a
  player this combat. "Triggered" in the effects is that creature.
- `{ "whenYourCreatureDealsCombatDamageThisTurn": subject, "effects": [ … ], "text": "…" }`: whenever a creature you control deals
  combat damage to a player this turn. "Triggered" in the effects is the first object of the subject.
- `{ "atNextCombatThisTurn": subject, "effects": [ … ], "text": "…" }`: at the beginning of the next combat this turn, the effects
  happen for each object the subject names that is on the battlefield as this resolves. "Triggered" in the effects is that object.
  It lapses if no combat begins that turn. With `"anyTurn": true` (API 61), it waits for the next combat of any turn and doesn't lapse.
  With `"aboutAll": subject` (API 61), the effects are about the objects the subject matches as one batch ("those cards").
- `{ "atEndOfCombat": true, "effects": [ … ], "text": "…" }`: a delayed ability at the next end of combat. With `"aboutAll": subject`
  (API 62), the effects are about the objects the subject matches as one batch. With `"thisTurn": true` (API 62), it happens only
  at the end of combat of this turn; it does nothing at the end of combat of a later turn.
- `{ "doubleTriggeredSpellX": true }`: double the X of the spell the trigger is about, while it is on the stack.
- `{ "exileTopAsYouChooseCastIfTotalAtMost": N }`: as many times as you choose, exile the top card of your library. If the total
  mana value of the cards exiled this way is N or less, you may cast any number of them without paying their mana costs.
- `{ "eachExilesUntilNonlandOpponentPicks": N }`: each player exiles from the top of their library until a nonland card is exiled.
  An opponent chooses one of the nonland cards, which you can't cast. You may cast up to N of the other exiled cards without paying
  their mana costs.
- `{ "exiledPilesOpponentChooses": N }`: exile the top N cards face down, then the top N face up. An opponent chooses a pile, which
  goes to your graveyard. You may cast a spell from the other pile without paying its mana cost; the rest go to your hand.
- `{ "copyForEachOtherCreatureItCouldTarget": true }`: the player who controls the spell copies it for each other creature they
  control that the spell could target. Each copy targets a different one of those creatures.
- `"payEach": 2` with `"copyForEachOtherCreatureItCouldTarget"` (same effect object): the effect's controller chooses which of those
  creatures to copy the spell for, as many as they can pay for, and pays that much mana for each copy.
- `{ "castExiledFreeThisTurnBottomInstead": subject }`: you may cast the exiled card this turn without paying its mana cost. If it
  would go to a graveyard, it goes to the bottom of its owner's library instead.
- `{ "returnCopiedCardToGraveyard": true }`: on a token copy of an exiled card: when the token leaves the battlefield, the card it
  copied goes to its owner's graveyard.
- `{ "revealTopDuel": subject }`: you and the target opponent each reveal the top card of your library. Each of you loses life equal
  to the mana value of the card the other revealed, then each puts the card you revealed into your hand.
- `{ "animateEnchantedCard": true }` (an Aura's ability): return the enchanted creature card from a graveyard to the battlefield under
  your control, and attach the Aura to it. `{ "sacrificeAnimated": true }` (an Aura's ability): sacrifice the creature that Aura
  returned, if it is still that card. Root `"aura": { "kind": "graveyardCard", … }` lets an Aura enchant a creature card in a
  graveyard; it stays attached while that card is there.
- `{ "becomeAuraAnimating": subject }` (an enchantment's ability): the first card matching the subject in a graveyard goes onto the
  battlefield under your control, and this enchantment becomes an Aura attached to it. If that creature isn't on the battlefield when
  state-based actions are checked, the enchantment goes to its owner's graveyard.
- `{ "chooseLandCardName": true }`: choose a land card name; the source remembers it, as for "as this enters, choose".
- `{ "flipCoinsSkipTurns": 5, "who": subject }`: flip five coins; the subject (default: the target) skips that many of its next turns,
  one for each heads.
- `{ "moveCountersOfKind": { "from": subject, "to": subject }, "count": quantity, "kind": "+1/+1" }`: move up to `count` counters of
  that kind from the first object to the second, if both are on the battlefield.
- `{ "eachDealsDamageEqualToPower": …, "to": "itself" }`: each creature deals damage to itself equal to its power.
- `pump` with `"cantHave": true`: keywords it removes can't be gained again this turn. The loss applies after every gain.
- `copyNextInstantOrSorcery` with `"copies": "commanderCasts"`: copy the next instant or sorcery you cast this turn once for each
  time you cast your commander from the command zone this game.
- `spellCost` with `"ifTargets": filter`: the cost reduction applies only when the spell targets a matching object.
- `reanimate` (and `reanimateAll`) with `"addTypes": [ … ]`: the card also has those card types as it enters.
- `revealTopCastFree` with `"exileRestToBottom": true`: the cards are exiled and cast from exile; the rest go to the bottom of your
  library in a random order.
- `becomeCopy` with `"mayChooseAmong": filter`: you may choose which matching artifact or creature card, from any zone, it copies.
- `revealUntil` with `"mayBattlefield": true` (you may put the card onto the battlefield) and, with `castFree`, `"hitStaysExiled": true`
  (the card revealed stays exiled if it isn't cast; the rest go to the bottom of the library).
- `distributeCounters: "X"`: the total is worked out as the division is announced.
- `choose` with `"among": subject`: choose among the cards that subject gives. When the filter names a `"zone"`, those cards may be
  in that zone rather than on the battlefield.
- `addManaUntilEndOfTurn` with `"times": quantity`: the mana is added that many times.
- `lookAtTop` with `"maxTotalManaValue": N`: take any number of matching cards whose total mana value is N or less.
- `exile` with `"ownerMayPlayUntilEndOfNextTurn": true`: its owner may play it until the end of their next turn.
- `exile` with `"airbend": true` (airbend): each card exiled this way may be cast by its owner for {2} rather than its mana cost while it
  stays exiled. Spells only. Another permission to cast it from exile still offers its mana cost too.
- Tokens (`tokens` effect): `"attackingTriggerDefender": true` (tapped and attacking the trigger's defending player),
  `"forEachOpponentMustAttack": true` (for each opponent, the tokens attack that opponent this turn if able), `"attachTo": subject`
  (an Aura token enters attached to the first of these it can enchant). The token's `"aura"` key is the target spec of an Aura token,
  for example `"creature"`.
- `"blockingTriggered": true` on `tokens` (API 63): the token enters blocking the attacking creature the trigger is about (rule 509.4),
  if that creature is still attacking the token's controller. The creature is then blocked by the token; if it wasn't blocked before,
  its "becomes blocked" triggers happen.
- `exileUntilLesserCastFree` with `"untilEndOfTurn": true`: the card hit stays exiled and may be cast free this turn. The rest go to
  the bottom of the library in a random order.
- `preventNextFromChosenSource` with `"immediately": true`: the effects happen right after the damage event, not as a reflexive
  trigger. Their `"text"` is worded as "If damage is prevented this way, …".
- `{ "castFreeNow": subject, "most": 1 }`: while it resolves, you may cast up to `most` of the subject's cards without paying their
  mana costs. `"exiled"` is the cards exiled this way. With `"exileInstead": true`, a spell cast this way is exiled instead of going to its graveyard.
- `{ "revealToHandLoseLifeRepeat": true }`: reveal the top card of your library and put it into your hand. You lose life equal to
  its mana value. You may repeat this.
- `{ "cantLoseGameThisTurn": true }`: you can't lose the game this turn, and your opponents can't win it this turn.
- `{ "damageCantReduceLifeBelowOneThisTurn": true }`: damage can't reduce your life total below 1 this turn.
- `{ "yourSpellsCantBeCounteredThisTurn": true }`: your spells can't be countered this turn.
- `{ "hexproofFromColorsThisTurn": ["U", "B"] }`: you and the permanents you control now have hexproof from those colors this turn.
- `{ "controllersSearchBasicPerExiled": true }`: for each creature exiled this way, its controller searches their library for a basic
  land card and puts it onto the battlefield tapped. This is done in turn order, starting with the active player.
- `{ "whenYouNextCastThisTurn": { "spells": filter, "effects": [ … ], "text": "…" } }`: a delayed trigger from any ability. When you
  next cast a matching spell this turn, the effects happen. The trigger amount is the spell's mana value. The `whenNextCast` mana
  option works the same way.
- `{ "drawTwoPayOrReturnDrawn": true }`: you may draw two more cards. Then choose two cards in your hand that were drawn this turn.
  For each, pay 4 life or put it on top of your library.
- `{ "exileFromHandUntilLeaves": filter, "of": subject }` (`of` defaults to the first target): look at that player's hand. The
  source's controller may exile a matching card from it until the source leaves the battlefield, and then it returns to its owner's
  hand. Nothing is exiled if no card matches or the source has already left. With `"revealed": true`, the hand is revealed to
  everyone and the controller must choose a matching card (one is required, not optional).
- Subject `{ "eachTarget": filter }`: the targets that match the filter, e.g. "each of those creatures you don't control".
- On an enters-the-battlefield trigger, `"countOf"` and `"upTo"` with X use the X paid as the permanent was cast.
- `{ "castFromGraveyardThisTurnEach": filter }`: each matching card in your graveyard gains "You may cast this card from your
  graveyard" until end of turn. Only the cards there when it resolves.

## Station, warp, copies, control and other vocabulary

### Card-wide rules
- `"stationsWithToughness": true`: each creature you control with toughness greater than its power stations permanents using its
  toughness (the tapped creature's toughness counts for a station cost). The `Station` line itself needs no script.
- A station symbol ability ("N+ | …") is a static on `self` with `"while": { "counters": N, "kind": "charge" }`; for a symbol that
  makes the permanent a creature, add `"addTypes": ["creature"]`, `"setPower"` and `"setToughness"`, and give its keywords and
  abilities with `"keywords"` and `"grants"` in the same static. Text: `"N+ | "` followed by the ability text.
- `"warpFromGraveyard": true`: you may cast this card from your graveyard using its warp ability.
- `"grantsWarp": { "filter": f, "cost": "{2}{R}" }`: the cards in your hand that match the filter have warp with that cost.
- `"firstSpellEachTurnFree": true`: the first spell each player casts during each of their turns may be cast without paying its
  mana cost.
- `"yourCreatureSpellsCantBeCountered": true`, `"combatDamageCantBePrevented": true`, `"proliferateTwice": true` (if you would
  proliferate, proliferate twice instead) and `"firstTokensCopyEnchanted": true` (on an Aura: the first time you would create
  tokens each turn, you may create copies of the enchanted permanent instead).
- `"doublesCountersOnYour": filter`: if counters would be put on a permanent you control that matches the filter, twice that many
  of each kind are put on it instead. Like `doublesCountersYouPut`, but for the filter.
- `"drawsOneMoreWithOneOrFewerInHand": true`: while you have one or fewer cards in hand, you draw one more card whenever you draw.
- `"drawTwoInstead": condition` with `"drawTwoInsteadLoseLife": N` (API 64): "if you would draw a card while …, instead you draw two cards and you
  lose N life" (once for the replaced draw; the two draws can be replaced by other effects).
- `"chooseCardTypeFrom": ["artifact", "creature", …]`: the card types offered by `"chooseOnEnter": "cardType"`.
- `"entersAsCopyAddTypes": [ … ]`: card types the copy also has. `"entersAsCopyFromGraveyards": true`: the copy is of a card in a
  graveyard, not on the battlefield. `"entersTappedAsCopy": true`: the copy enters tapped.
- `graveyardCastOncePerTurn` takes `"while": condition`: the permission applies only while the condition holds.
- `graveyardCastOncePerTurn` takes `"exileInstead": true`: a spell cast this way is exiled instead of going to your graveyard.
- `"cantSpendManaToCast": true`: you can't spend mana to cast this spell. It can be cast only when convoke or delve pays all of its
  mana cost (a cost of zero is fine).
- `"rules": ["EachPlayerOneNoncreatureSpellPerTurn"]`: while a permanent you control has it, each player can cast only one
  noncreature spell each turn.

### Costs
- Activated ability `"costOptions": [{ "cost": "{3}", "label": "Pay {3}" }, { "cost": "removeCounterFrom:self", "label": "Remove a counter" }]`:
  the controller picks one of the costs as they activate it. Each option is paid like `"cost"`.
- Activated ability `"costReductionFrom": quantity`: it costs that much generic mana less.
- Cost tokens: `exileGranter` (exile the permanent that granted the ability, e.g. an Equipment's granted ability); `unattachGranter`
  (unattach the Equipment that granted the ability; the ability works only while that Equipment is still attached to this permanent);
  `tapPermanents:X:filter` (announce X, tap X untapped matching permanents you control); `removePlusOneCounterFrom:filter` (remove a
  +1/+1 counter from a matching permanent you control); `removeXCountersFrom:filter` (announce X, remove X counters from one matching
  permanent you control); `removeCountersFromAmong:N:filter` (remove N counters of any kind from one or more matching permanents you
  control; add `:other` to leave out the source).
- Extra-cost objects (`additionalCost`, `alternativeCost` `extra`, `castFromGraveyardCost`, `castExiledWithThis` `extra`):
  `"discardAtRandom": true` (the discard is at random), `"removeCountersKind": "+1/+1"` (only counters of that kind),
  `"removeCountersFromDifferent": true` (each counter comes from a different permanent), `"opponentGainsLife": N` (an opponent of the
  caster's choice gains N life; not payable when no opponent can gain life, API 58), `"beholdWarpedExile": true` (with
  `"behold"`, a warped creature card you own in exile can be beholded).

### Mana
- `extraMana` options: `"types": "chosen"` (the color chosen as the permanent entered), `"abilitiesOnly": true` (the mana can only
  activate abilities of the `onlyFor` sources, not spells), `"opponentsGainLife": N` (each opponent gains N life when the mana
  ability is activated).

### Static abilities
- Static `setLandType` (a land type name): the affected lands lose their other land types and have that one, in the land-type
  layer (like `setChosenLandType`).

### Triggers, conditions and filters
- Triggers: `opponentPlaysLand` (whenever an opponent plays a land), `opponentCommitsCrime` (rule 700.13; the opponent is the triggered
  player), `attachedBecomesTapped` (the creature this is attached to becomes tapped), `cardPutIntoAnyGraveyard` (a card matching
  the filter is put into any graveyard, the battlefield included), `enchantedPlayersFirstUpkeep` (an Aura on a player: the enchanted
  player's first upkeep each turn).
- Conditions: `{ "lessThan": [quantity, quantity] }`; `{ "aPlayerControlsNone": filter }` (some player, you included, controls no
  matching permanent); `"void"` (a nonland permanent left the battlefield this turn, or a spell was warped this turn).
- Filters: `"manaValueParityChosen": true` (the mana value has the parity the source chose), `"chosenCardType": true` (the card type
  the source chose), `"maxToughnessX": true` (toughness X or less), `"notCastFromHand": true`, `"hasWarp": true` (has warp), and
  `"castForWarp": true` (a permanent that resolved as a warped spell).

### Quantities
- Strings: `"affectedAttacksThisTurn"` (times the affected object attacked this turn, in a static), `"tappedPower"` (power of the
  creatures tapped to pay the cost), `"halfStartingLife"` (half the starting life total, rounded up).
- `{ "putIntoGraveyardThisWay": filter }`: the matching cards put into a graveyard by this ability's `toGraveyard` effect.
- `{ "manaValue": "self" }`: the source's mana value.

### Effects
- `additionalUpkeepStep: true` (rule 500.8): the active player gets an additional upkeep step after this one.
- `additionalCombatAfterThisMain: true` with `"atItsBeginning": [ … ]` and `"text"`: if it's your main phase, an additional combat phase
  follows this phase. Its beginning-of-combat effects are the `atItsBeginning` effects.
- `controlPlayerNextTurn: subject`: you control that player during that player's next turn (rule 722).
- `switchPowerToughness: subject`: switch its power and toughness until end of turn.
- `discardOrSacrifice: [subject, subject]`: each listed player discards a card or sacrifices a permanent, each choosing in turn order,
  then it all happens at once.
- `gainSunburst: subject`: the spell on the stack enters with sunburst counters, as if it had the keyword.
- `discard` with `"otherwiseLoseLife": N`: a player with no cards in hand loses N life instead.
- `may` with `"who"`: the player who makes the choice.
- `destroy` with `"manaValueIs": quantity`: only permanents with that mana value are destroyed.
- `toGraveyard: subject`: put each of those cards into its owner's graveyard at once (not a mill or a discard).
- `lifeBecomes: quantity` with `"who"`: that player's life total becomes the quantity (they gain or lose the difference).
- `flicker` with `"tapped": true`: the permanent returns tapped.
- `copy` with `"addLegendary": true`: the copy is legendary in addition to its other types.
- `reanimate` with `"noAbilities": true`: the permanent has no abilities.
- Tokens with `"sacrificeAtEndStepOfYourNextTurn": true`: sacrificed at the end step of your next turn.
- Tokens with `"sacrificeAtYourNextUpkeep": true`: sacrificed at the beginning of your next upkeep (a delayed trigger, rule 603.7).
- `exileFromHand` with `"ownerMayPlay": true` (the owner may play those cards later), `"playCostMore": N` (each costs N more) and
  `"landsEnterTapped": true`.
- `proliferate` with `"thenPhaseOutChosen": true`: then the chosen permanents that had counters put on them phase out.
- `discardAnyNumber` with `"filter"`: only cards matching it can be discarded.
- `shuffleHandIntoLibrary` with `"withGraveyard": true`: the graveyard goes into the library too. With `"drawThatMany": true`, then
  each player draws as many cards as they shuffled from their hand.
- `surveil` takes a quantity as well as a number (`{ "surveil": quantity }`).
- `revealUntil` with `"castThisTurn": true`: the cards stay exiled, and you may cast the matching card this turn.

## Auras, tapping, damage, graveyards and counting vocabulary

### Card-wide rules
Each of these flags is read from the card while it is on the battlefield, and applies to every object it covers.
- `"opponentsArtifactsAndCreaturesEnterTapped": true`: artifacts and creatures your opponents control enter tapped, tokens too.
- `"graveyardCardsCantBeTargeted": true`: no card in a graveyard can be targeted.
- `"doublesEveryonesTokens": true`: if one or more tokens would be created under any player's control, twice that many are created.
- `"doublesPlusOneCountersOnAnyCreature": true`: +1/+1 counters put on any creature are doubled.
- `"triplesDamageOfYourSources": true`: damage dealt by sources you control is tripled.
- `"damageToYouAsInfectAtZeroLife": true`: while you have 0 or less life, damage dealt to you gives you poison counters, as if the
  source had infect. Pair it with `"rules": ["NoLossForZeroLife"]`.
- `"creaturesDontUntap": true`: creatures don't untap during their controllers' untap steps.
- `"extraGreenWhenYouTapCreatureForMana": true`: whenever you tap a creature for mana, add an additional {G} (a triggered mana ability).
- `"freeUpToTimeCountersOncePerTurn": true`: once each turn you may cast a spell with mana value up to the number of time counters on
  this permanent, without paying its mana cost.
- `"yourEnchantmentSpellsCantBeCountered": true`: enchantment spells you control can't be countered.
- `"yourInstantSorcerySpellsHaveLifelink": true`: instant and sorcery spells you control have lifelink.
- `"tripleManaFromBasicLands": true`: a basic land you control taps for three times as much mana.
- `"payLifeExilesLibraryInstead": true`: when a player who controls this permanent pays life, that player exiles that many cards
  from the top of their library instead, if the library has that many cards.
- `"anyColorForYourCreatureAbilities": true`: you may spend mana as though it were mana of any color to activate abilities of
  creatures you control. A {C} symbol still takes colorless mana.
- `"playFromLibraryTopOncePerTurn": true`: the top-of-library permission this permanent grants (`"playFromLibraryTop"`) is used
  once each turn.
- `"entersWithMoreCounters": { "lifelink": 1 }` (root): besides `"entersWithCounters"`, under the same condition, the permanent
  enters with these counters of other kinds.
- `"opponentSpellsTargetingThisCostLife": n` (root): while this permanent is on the battlefield, an opponent who casts a spell that
  targets it must pay n life as the spell is cast.
- `"rules": ["EachPlayerOneSpellPerTurn"]`: each player can cast only one spell each turn.
- `"rules": ["ArtifactTokensTappedAddOne"]`: whenever you tap an artifact token for mana, add one mana of any type that token
  produced (a triggered mana ability).
- `"rules": ["LibraryTopHasPlot"]`: the top nonland card of your library has plot, for its mana cost, and you may plot it from the
  library.

### Triggers and conditions
- Triggers: `"enchantedDealsDamageToOpponent"` (on an Aura: whenever the enchanted creature deals damage to an opponent of the
  Aura's controller; the damage is the trigger amount, `"triggerAmount"`), `"creatureDealtDamage"` (whenever a creature is dealt
  damage; the damage is the trigger amount), `"opponentDestroysYourPermanent"` (a spell or ability an opponent controls destroys a
  permanent you control; the trigger's filter is judged as the permanent last existed on the battlefield, and the destroyed
  permanent's own abilities see it too), `"youTapOpponentsCreature"` (whenever you tap a creature an opponent controls),
  `"yourSpellDamagesItsOnlyCreatureTarget"` (an instant or sorcery spell you control deals damage to the creature it targets as its
  only target; the damage is the trigger amount), and `"becomesAttached"` (whenever an Aura you control becomes attached to a
  creature you control: the Aura is the trigger's `"filter"`, and the host is `"attachedTo": filter`, which defaults to a permanent
  you control).
- Conditions: `{ "createdHas": filter }`: a token created by this effect matches the filter ("if the token is an Aura").
- Trigger `"yourSourceNoncombatDamageEqualToToughness"`: whenever a source you control deals noncombat damage to a creature on the
  battlefield equal to that creature's toughness. The damage is the trigger amount.
- Trigger `"youActivateNonManaAbility"` with `"targetsCreatureOrPlayer": true`: only when the ability you activated targets a
  creature or a player. It also takes a `"filter"` on the source of the ability.
- Trigger `"becomesAttached"` with `"onSelf": true`: only for this Aura's own attachment. With `"attachedToManaValueAtMostAttachment":
  true`: only when the host's mana value is at most the Aura's.
- Conditions: `{ "chosenIs": filter }`: a card chosen earlier in the same effect matches the filter.
- Conditions: `"targetGreatestPower": "target"` (or `"target2"` and so on): that target is a creature on the battlefield with the
  greatest power among the creatures on the battlefield.
- Root `"asCastCondition": condition`: checked as the spell is cast. The condition `"asCastConditionHeld"` is true when it held as
  the spell was cast (for example "if you controlled a Faerie as you cast this spell").

### Filters
- `"attachedToYours": true`: an Aura attached to a permanent you control.
- `"enchantedByAnotherAura": true`: the creature has an Aura other than this one attached to it.
- `"attachedToSourcesHost": true`: attached to the same permanent as the source (an Aura or Equipment on that permanent).
- `"powerGreaterThan": quantity` and `"powerLessThan": quantity`: power above or below the quantity (for example `"handSize"`).
- `"hasAdventure": true`: a card that has an Adventure. An Omen card does not count.
- `"notNamedLikeYourTokens": true`: doesn't have the name of a token you control. `"notNamedLikeYourOtherPermanents": true`: doesn't
  have the name of another permanent you control.
- `"enteredOrCastFromExile": true`: a permanent that entered from exile or was cast from exile.
- `"manaValuePowerOrToughnessIsChosenNumber": true`: a spell with mana value, power or toughness equal to the source's chosen number.
- `"castWithMana": true`: a spell that was cast with mana spent on it.
- `"castFromGraveyardOrExile": true`: a card in a graveyard or exile, or a spell on the stack that was cast from one of them.
- `"modal": true`: a spell with modes. On the stack, the spell had modes chosen; elsewhere, the card's spell has modes.

### Quantities
- Strings: `"permanentTypesInGraveyard"` (the permanent types among cards in your graveyard), `"cardTypesYouSacrificedThisTurn"` (each
  card type among permanents you sacrificed this turn, as they last existed on the battlefield), `"damageDealtToSelfThisTurn"` (the
  damage dealt to the source this turn), `"opponentsWhosePermanentsReturned"` (each opponent who controlled a creature returned this
  way counts once), `"manaValueOwnedInExile"` (the total mana value of the cards you own in exile), and
  `"cardsPutIntoGraveyardThisTurn"` (the cards put into the affected player's graveyard from anywhere this turn, else yours; tokens
  don't count).
- `{ "destroyed": filter }`: the cards destroyed this way that match the filter, as they last existed on the battlefield.
- `"affectedHalfHandRoundedUp"` and `"affectedHalfCreaturesRoundedUp"`: half of the affected player's hand or creatures, rounded up.
- `"triggeredManaValue"`: the mana value of the trigger's subject. A spell on the stack counts its X.
- `"triggeredModeChoices"`: the number of modes chosen for the triggering spell.
- `"triggeredPlayerNoncreatureSpells"`: the noncreature spells the triggering player cast this turn.
- `"crewersThisTurn"`: the number of different creatures that crewed this source this turn.
- `{ "targetPlayersNotDiscarding": filter }`: the number of target players who did not discard a card matching the filter in this
  effect.

### Effects and options
- `{ "exileTopOfLibrary": quantity, "who": subject }`: the player exiles that many cards from the top of their library, face up.
  `who` defaults to you.
- `{ "exileTop": quantity, "faceDown": true }`: the cards are exiled face down.
- `"aurasOntoCreated": true` (after a token effect): for each of those tokens, you may put an Aura card from your hand or graveyard
  onto the battlefield attached to it.
- `reanimateAll` with `"aurasEnchantCreaturesOnly": true`: the Auras among the returned cards can enchant only creatures.
- Trigger `"countersPlaced"` with `"reachesCount": N`: it fires only for the placement that brings the counters on the permanent to
  N (for example `{ "trigger": "countersPlaced", "counterKind": "hour", "reachesCount": 12 }`).
- `playOneExiledFree` with `"castOnly": true`: the card may only be cast, not played as a land.
- Activated ability `"onlyChosenColorMana": true`: its mana must be mana of the source's chosen color.
- `{ "abilityCostIncrease": { "amount": N, "opponentsOnly": true, "while": condition } }` as an entry of `"abilities"`: activated
  abilities cost N generic mana more. `"opponentsOnly"` limits it to the abilities opponents activate; `"while"` is optional.
  With `"sources": filter`, it applies to the activated abilities of the matching permanents (any controller, unless
  `"opponentsOnly"`) and, unlike the default, to their "{T}: Add" mana abilities too. A mana ability that costs more is not tapped
  automatically in a payment: the player activates it as an action and pays the extra mana.
  `{ "abilities": [{ "abilityCostIncrease": { "amount": 3, "sources": { "hostOfSource": true } } }] }` on an Aura: the activated
  abilities of the enchanted creature cost {3} more.
- `{ "spellCostIncrease": { "spells": f, "amount": N, "while": condition } }` as an entry of `"abilities"`: the `"while"` condition
  is optional; without it the increase always applies (while the source is on the battlefield). `"perOtherSpellThisTurn": true`:
  the increase is `amount` for each other spell that player has cast this turn (the spell being cast is not counted).
- `{ "abilityCost": { "sources": filter, "amount": N, "leavesOneMana": true } }` as an entry of `"abilities"`: an activated ability
  costs less. `"amount"` may be a quantity. `"leavesOneMana": true`: the reduction can't take that cost below one mana.
- `castFoundFreeElseToHand`: `{ "filter": f, "castIf": condition }`, after a search. For each card the search found, you may cast it
  without paying its mana cost if it matches the filter and `castIf` holds. A card not cast this way goes to your hand.
- `{ "spellsCostLessThisTurn": { "filter": f, "amount": quantity } }`: the spells you cast this turn that match the filter cost that
  much less. The amount is fixed as the effect resolves.
- `exileFromGraveyardChosen` with `"anyNumber": true`: exile any number of matching cards from your graveyard, chosen as it happens.
- `"zeroModesAllowed": true` on a modal spell or ability: the controller may choose no mode, as `"upTo"` allows.
- Predefined token by its Role name: `"Cursed Role"`, `"Monster Role"`, `"Royal Role"`, `"Sorcerer Role"`, `"Virtuous Role"`,
  `"Wicked Role"` and `"Young Hero Role"` are the Aura tokens with that Role (rule 111.10).
- Token effect with `"attachTo"` and `"attachToEach": true`: one token for each of those hosts, each attached to its host.
- `costReduction` with `"ifAdditionalCostPaid": true`: the reduction applies only if the additional cost was paid.
- A target with `"onlyIfAdditionalCostPaid": true`: the spell has that target only if its optional additional cost was paid (for
  example "if this spell was bargained, target land you control").
- `returnFromGraveyard` with `"count"` as a quantity: the number of cards is that quantity.
- `lookAtTop` with `"required": true`: take exactly as many matching cards as there are (no "may"). With `"revealAll": true`, no
  choice is asked when every matching card is taken.
- `search` with `"each": [filter, …]`: one card is found for each filter, in turn. The count is the number of filters.
- `search` with `"faceDown": true`: the card found is exiled face down.
- `bounce` with `"oneToBattlefield": filter`: you may put one of those cards that matches the filter onto the battlefield instead of
  into your hand. `"oneToBattlefieldIf": condition` makes that option apply only while the condition holds.
- `exile` with `"ownerMayPlay": true`: the owner may play the exiled card.
- `chooseOnEnter: "number"` with `"numberRange": [min, max]`: the number chosen as it enters is between min and max. Without a
  range it is 0 to 99.
- `become` with `"setName"` (the permanent's name) and `"addSupertypes": ["legendary", …]`. `becomeCopy` with `"ofGraveyardCard": true`:
  the copy is of a card in a graveyard.
- `atNextCombatThisTurn` with `"targets"` and `"targetRule"`: the delayed ability has its own targets, given in those keys.
- `"exileTargetThenNamesakes": true`: exile the target card from an opponent's graveyard, then the cards with its name, as
  `exileFromOpponentsGraveyardThenNamesakes` does for the card it names.
- `"wheneverCreatureEntersThisTurn"` (an effect): `{ "wheneverCreatureEntersThisTurn": [effects], "filter": f, "text": "…" }`:
  for the rest of the turn, whenever a creature matching the filter enters, the effects happen. The filter's own controller key
  decides whose creatures count.
- `{ "wheneverCreatureDealsCombatDamageThisTurn": [effects], "filter": f, "to": player, "text": "…" }`: for the rest of the turn,
  whenever a creature matching the filter deals combat damage to a player, the effects happen. `"to"` limits it to that player.
- `lookAtTop` with `"rest": "mayBottom"`: for each card left over, you may put it on the bottom of the library. The others stay on top.
- `exileFromOwnHand` with `"filter"` and `"upTo": true`: exile cards from your hand that match the filter. With `"upTo"` you may
  choose fewer. With `"faceDown": true` (API 65), they are exiled face down.
- `exileFromGraveyardChosen` with `"upToOneFromAnyGraveyard": true`: you may exile one card from any graveyard, or none.
- `becomeCopy` with `"ofExiledCard": true`: the copy is of a card exiled by an earlier part of the same effect.
- `{ "plotOnResolution": "triggered" }`: a nonpermanent spell that would go to the graveyard as it resolves is exiled instead, and
  becomes plotted.
- `{ "exileSpell": "target", "plotted": true }`: the target spell is removed from the stack and exiled. With `"plotted"`, it becomes
  plotted if it is in exile afterwards.
- `{ "putExiledIntoGraveyard": "triggeredPlayer" }`: you may put one face-up card that player owns from exile into that player's
  graveyard. `"filter": filter` (API 68): only a card matching it may be put.
- `copyNextInstantOrSorcery` with `"eachThisTurn": true`: "until end of turn, whenever you cast a spell, copy it": every spell you
  cast this turn (any type) is copied once.
- `repeat` with `"fresh": true`: each repetition starts with new results, so what earlier repetitions exiled or discarded is not
  counted.
- `{ "additionalUpkeepsAfterPhase": quantity }`: you get that many additional upkeep steps after the current phase (rule 500.8).
- `{ "noncombatDamagePlusThisTurn": quantity }` (an activated ability's effect): this turn, a source you control that would deal
  noncombat damage deals that much more.
- `chooseEffect` with `"upTo": quantity`: choose up to that many different options. They happen in printed order.
- `gainControl` with `"whileAttachmentAttached": true`: control lasts for as long as the Aura that the trigger is about stays
  attached.
- `"copyExiledWhileAttached": true` (Equipment): the creature it is attached to is a copy of a creature card exiled with it while
  attached.
- `"yourCreatureCountersPlusOneThisTurn": true`: until end of turn, if you would put +1/+1 counters on a creature you control, put one
  more.
- `abilityCost` with `"plotOnly": true`: the reduction applies only to the plot special action.

### Keywords
- `"Umbra armor"` (or `UmbraArmor`): if the enchanted permanent would be destroyed, instead remove all damage from it and destroy
  this Aura. The controller chooses when more than one Aura has it.
- `"May assign combat damage as though it weren't blocked"` (or `MayAssignDamageAsThoughUnblocked`): the attacking creature's
  controller may have it assign all its combat damage to the player or planeswalker it attacks (rule 510.1c).
- `"Afterlife"` is a scripted keyword: the keyword does nothing by itself. The script's dies trigger creates the Spirit tokens
  (rule 702.135a).

## Commander, special-guest and bonus-sheet vocabulary

Keys that are not listed in the earlier sections of this file.

### Root keys
- `"madness": "{1}{R}"`: Madness (rule 702.35). A card with this key that is discarded is exiled instead of going to the graveyard.
  Its owner may cast it for the madness cost. If they don't, it goes to the graveyard.
- `"cleave": "{2}{W}"` with `"cleaved": { "targets": […], "effects": […], "text": "…" }`: Cleave (rule 702.148). The spell may be cast
  for the cleave cost. Then it uses the `"cleaved"` ability: its text with the words in square brackets removed.
- `"spectacle": "{1}{R}"`: Spectacle (rule 702.137). The spell may be cast for this cost instead of its mana cost, if an opponent
  lost life this turn.
- `"minX": 1`: the smallest X that can be announced as the spell is cast ("X can't be 0"). Kicker {X} uses the same minimum.
- `"protectionFromManaValueAtLeast": 3`: protection from sources with that mana value or more (rule 702.16).
- `"graveyardCardsHaveEncore": filter`: each card in your graveyard that matches the filter has encore {X}, where X is its mana value.
- `"graveyardCardsHaveUnearth": { "filter": filter, "cost": "{2}" }`: each card in your graveyard that matches the filter has unearth
  with that cost (rule 702.84a). The unearthed creature has haste, and it is exiled if it would leave the battlefield or at the next
  end step.
- `"entersAsCopy": filter` with `"entersAsCopyExilingTwo": true`: as it enters, you may exile two cards from graveyards that match the
  filter. If you do, it enters as a copy of one of them, with +1/+1 counters equal to the power of the other.
- `"doublesDamageOfYourSources": true`: damage dealt by sources you control is doubled (card-wide).
- `"doublesAllDamage": true` (API 64): if a source would deal damage to a permanent or player, it deals double that damage instead. Every
  source counts, whoever controls it.
- `"cantAttackPlayerAttackedThisTurn": true`: the creature can't attack a player it already attacked this turn. The record is kept
  per creature and cleared at the start of each turn.
- `"allCreaturesBlockIfAble": true` (card-wide): while this permanent is on the battlefield, every creature that can block must
  block each combat if able, whoever controls it (rule 509.1c). The block must satisfy it as far as the other requirements allow.
- `"attackingPlayerChoosesBlocks": true` (card-wide): while this permanent is on the battlefield, the active player declares the
  blocks of every defending player's creatures. The defending player still pays any block tax for those blocks.
- `"emerge": "{6}{U}"`: Emerge (rule 702.119). The spell may be cast for this cost by sacrificing a creature you control. The cost is
  reduced by that creature's mana value. The choice of creature is offered when the spell is cast.
- `"spellsHaveProwl": { "filter": f, "cost": "{R}" }`: spells you cast that match the filter have prowl (rule 702.76) with that cost.
  Prowl checks the creature types that dealt combat damage to a player this turn (`ProwlTypesThisTurn`), cleared each turn.
- `"othersEnterWithCounterKindsOfThis": filter`: for each kind of counter on this permanent, each other permanent you control that
  matches the filter enters with one counter of that kind.
- `"entersDiscardingForKeywordCounters": filter`: as this enters, you may discard any number of matching cards from your hand. It
  enters with one counter for each keyword kind (flying, first strike, …) that a discarded card has.
- `"oneAttackerAgainstYou": condition`: while the condition holds, no more than one creature can attack you each combat.
- `"sacrificeAnyReduction": N` (with `"additionalSacrificeAny"`): each permanent sacrificed takes {N} off the cost instead of {1}.
- `"entersAsCopyIfEmbalmed": true` (with `"entersAsCopy"`): if the card was embalmed, the copy has no mana cost, is white, and is a
  Zombie as well as its other types. A token made by an effect offers its `"entersAsCopy"` choice as it enters too, so an embalmed
  or eternalized copy can copy another permanent.
- `"asEntersExileFromGraveyard": { "filter": f, "countersEach": 3 }`: as it enters, you may exile up to X cards from your graveyard
  that match the filter (X is the spell's X). They are linked to it, and it enters with `"countersEach"` +1/+1 counters for each card
  exiled this way.
- `"cantBeAttackedWhileAttached": true`: a planeswalker that is also an Equipment can't be attacked while it is attached to a creature.
- `"crewsWithToughness": true`: this creature crews Vehicles with its toughness, not its power. `"crewsAsThoughPowerGreater"` still adds
  to that number.
- `"surveilExtraCards": 2`: while this permanent is on the battlefield, its controller may look at up to that many more cards each time
  they surveil (they choose how many, from 0 up). Scry isn't affected.
- `"playSurveilledForLife": true`: while you control this permanent, cards you own that you surveilled this turn can be played from your
  graveyard this turn: lands and spells. A spell is cast by paying life equal to its mana value instead of its mana cost.
- `"sacrificeAtCleanupIfFlashed": true`: a permanent with this, cast at a time a sorcery couldn't have been cast (at instant speed), is
  sacrificed in the next cleanup step.
- `"winInsteadOfEmptyLibraryDraw": true`: while this permanent is on the battlefield, its controller wins the game when they would draw
  from an empty library: each opponent loses, and the draw doesn't happen.
- `"firstTokensCopyChosenCreatureOnYourTurn": true`: on your turn, the first time tokens would be created under your control that turn,
  you may choose a creature on the battlefield other than this one. Those tokens are copies of it instead.
- `"otherSubtypeHaveUnleash": "Dog"`: a creature of that subtype that you control and that enters gets one unleash instance (rule 702.98b)
  for each other permanent you control with this key.

### Effects
- `"copy": subject` with `"for": subject`: each player named by `"for"` creates one token copy of the subject, once each, in turn
  order from the active player.
- `"copy": "triggered"`: a copy of the triggered permanent. If it has left the battlefield, the copy uses its last known copiable
  values (rule 608.2h).
- `"gainControlOfSpell": "target"`: you gain control of the target spell. You may choose new targets for it.
  `"inExchangeFor": subject` (API 63): you may exchange control of the permanent the subject matches and that spell instead. You are asked
  yes or no first. If yes, the permanent goes to the spell's controller and the spell goes to the permanent's controller. Nothing happens
  if the permanent or the spell is gone, or if both have the same controller.
- `"chooseNewTargetsForOthers": true`: for each spell and ability on the stack that has targets, you are asked whether to choose new
  targets for it. If yes, you choose them.
- `"counter": "target"` with `"battlefieldInsteadIf": filter`: if the countered spell's card matches the filter (its controller
  part is ignored), that card goes onto the battlefield under the countering spell's controller's control instead of into its
  owner's graveyard. Tokens and spells that are not on the stack are not affected.
- `"revealUntilPerDestroyed": filter`: for each permanent destroyed this way, its controller reveals cards from the top of their
  library until one matches the filter, and exiles it. The exiled cards go onto the battlefield, then the libraries are shuffled.
- `"millTwoWhileSharingColor": "target"`: the player mills two cards. If two cards that share a color were milled, repeat this.
- `"chooseEffect": [ … ]` with `"atRandom": true`: the option is chosen at random, not by the player.
- `"eachExilesTopPlayableUntilYourNextTurn": 2`: each player exiles the top 2 cards of their library. Until your next turn, players
  may play the cards they exiled this way, and they can't play cards from their hand.
- `{ "untilYourNextTurnWhenever": { "trigger": …, "filter": f, "effects": [ … ], "text": "…" } }`: a delayed triggered ability that
  lasts until your next turn. The engine checks it for `permanentBecomesTapped` triggers only. It ends as your next turn begins.
- `{ "atNextEndStepAbout": subject, "targets": [ … ], "effects": [ … ], "text": "…" }`: the delayed end-step ability can have its own
  targets.
- `{ "chooseOpponent": true, "atRandom": true }`: the opponent is chosen at random, not by the player.
- `{ "chooseOpponent": true, "secret": true }`: the player chooses secretly; the board doesn't show the chosen opponent.
- `{ "become": subject, "whileYouControlSource": true }`: the effect lasts while you control the source.
- `{ "opponentsBlockWithOneThisCombat": true }`: each opponent can't block with more than one creature this combat.
- `"putRandomExiledWithThis": {}` (optional `"tapped": true`): a random card exiled with this permanent goes onto the battlefield,
  tapped if `"tapped"` is true.
- `"lookAtTopExileOneFaceDown": 3` with `"of": subject`: look at the top 3 cards of that library, and exile one of them face down (`"exileCount": N` exiles N). You
  may cast that card for as long as it stays exiled, and mana of any type may be spent to cast it. The others go in a random order to
  the bottom of the library. `"rest": "graveyard"` puts them in the graveyard instead. `"castOnly": true` allows casting only, and
  `"anyColorMana": true` allows any type of mana to be spent as though it were any color. `"castTypes": [types]` allows only spells of
  those types. `"normalMana": true` means the mana is spent as usual (no "mana of any type"). `"restAnyOrder": true` puts the rest on the
  bottom in an order you choose, not a random one.
- `"eachOpponentChooses": [ "fame", "fortune" ]` with `"then": [ [ effects ], [ effects ] ]`: each opponent chooses an option, in turn
  order. Then each option's effects happen once for each player who chose it, and that player is the chosen player.
- `"mayRemoveCounterFromExiled": "hit"` with `"then": [ … ]`: you may remove a counter of that kind from a card that the `"ownedBy"`
  subject (default you) owns in exile. If you do, the `"then"` effects happen.
- `"castFromHandOfFree": subject` with `"theyChoose": quantity`: look at that player's hand, and you may cast a spell from among those
  cards without paying its mana cost. With `"theyChoose"`, that player first chooses that many cards from their hand, and you choose
  from those. With `"revealed": filter`, the hand is revealed and only the cards matching the filter can be cast.
- `"putExiledOntoBattlefield": filter` with `"ownedBy": subject`: you may put any number of matching cards that the `"ownedBy"` subject
  (default you) owns from exile onto the battlefield under your control.
- `"castCopiesOfExiledFree": 6`: copy the cards exiled this way. You may cast any number of the copies with total mana value 6 or less
  without paying their mana costs. The copies not cast cease to exist. `"castCopiesOfExiledFree": "exiledWithThis"` uses the cards
  exiled with this permanent, with no mana value limit.
- `"exileRandomFromGraveyard": 1` with `"filter": f` (and `"linked": true`): exile that many cards at random from your graveyard that
  match the filter. Linked, they stay linked to the source.
- `"exileMostVoted": true`: exile each permanent with the most votes, or tied for the most.
- `"exile": subject` with `"youMayPlayAnyMana": true`: for each card exiled this way, you may play it for as long as it stays exiled, and
  mana of any type may be spent to cast it.
- `"exile": subject` with `"alsoSameName": true`: also exile every other permanent with the same name, at the same time.
- `"exileSpell": "target"` with `"linked": true`: the spell is exiled, linked to the source.
- `{ "exileSpell": "target", "delayCounters": quantity }`: the spell is exiled with that many delay counters. At the beginning of each
  upkeep of the player who controlled the spell, if that card is still exiled, a delay counter is removed. With none left, the card is
  put onto the stack as a copy of the original spell, with its original targets, modes, X and kicker. It is not cast, so there are no
  cast triggers and no costs. Root `"minX": 1` gives "X can't be 0" for the spell.
- Whenever a player casts an instant or sorcery card, exile it, then that player copies each card exiled with this and may cast the
  copies free: `{ "exileSpell": "triggered", "linked": true }`, then `{ "eachPlayer": [ { "castCopiesOfExiledFree": "exiledWithThis" } ],
  "who": "triggeredPlayer" }`. Give the filter `"token": false` so the copies (which are tokens) don't count as cards.
- `"nextSpellThisTurnHas": "storm"` (or `"cascade"`) with `"filter": f`: the next spell you cast this turn that matches the filter has
  that keyword.
- `"spellsCostLessThisTurn": { "filter": f, "amount": quantity, "next": true }`: spells you cast this turn that match the filter cost
  that much less. With `"next"`, only the next such spell is reduced, and the reduction is used up when it is cast.
- `"nextSpellMayPayLife": true`: rather than pay the mana cost of the next spell you cast this turn, you may pay life equal to its
  mana value.
- `"playersCantGainLifeThisTurn": true`: no player gains life this turn.
- `"addManaOneColor": 1` with `"onlyFor": filter` and `"abilitiesToo": true`: that mana may also pay for activated abilities of the
  matching sources, not only spells.
- `"addManaColorsAmong": filter`: a mana ability. Add one mana of each color among the matching permanents you control.
- `extraMana` entry `{ "yourBasicLands": true }`: one mana of any color a basic land you control could produce.
- `"manifest": 1` with `"of": subject`: that many top cards of that subject's library are manifested.
- `"exileTopPlayable"` with `"oneOfThemThisTurn": true`: until end of turn, you may play one of the cards exiled this way.
- `{ "atYourNextFirstMainPhase": { "effects": […], "text": "…" }, "amount": quantity }`: as `atYourNextMainPhase`, but only at your
  next precombat main phase.
- `"castExiledFreeAnyNumber": true` with `"filter": f`, `"rest": "graveyard"` and `"among": subject`: cast any number of the matching
  cards among those the subject gives, without paying their mana costs. The rest go to the graveyard, or with
  `"rest": "bottomRandom"` to the bottom of your library in a random order.
- `"moveCounters": { "to": subject, "fromEach": filter, "kind": "+1/+1" }` (`"from"` is optional, and `"then"` sits on the effect): you
  choose how many counters of each kind (or of `"kind"` only) to move from each matching permanent other than the target onto the target.
- `"copySpell": "castThisWay"`: copies each spell that an earlier part of the same ability cast (see the subject below).
- `"mayPayX": "…"` (the prompt) with `"eachTime": "{2}{R}"`: you may pay the `"eachTime"` cost any number of times, and X is the number
  of times it is paid, all at once. With `"plus": "{R}"`, the `"plus"` mana is paid besides X, once ("pay {X}{R}").
- `"grantEmbalm": "target"`: the target creature card in your graveyard gains embalm until end of turn. Its embalm cost is its mana cost.
- `{ "eachPlayerChoosesToDestroy": filter, "startWithYou": true, "may": true }`: each player chooses a permanent matching the filter that you (the controller) don't control,
  and the chosen permanents are destroyed. Without `"startWithYou"`, the choosing starts with the next opponent in turn order. `"may"`
  lets each player choose none.
- `{ "atBeginningOfEachCombatThisTurn": [ … ], "text": "…" }`: a delayed trigger. At the beginning of each combat this turn, its
  effects happen.
- `{ "addManaOneColor": 2, "who": subject }`: the mana goes to that player (default: you).
- `{ "exileFromHand": 2, "upTo": true, "filter": f, "linked": true }`: `"upTo"` lets each player exile fewer cards. `"filter"` limits
  the cards to those that match. `"linked"` links the exiled cards to the source.
- `{ "getEnergy": 2 }` (or a quantity): you get that many energy counters.
- `"increaseSpeed": true`: your speed goes up by 1, up to 4, and only for a player who has speed.
- `{ "reduceSpeedIfFastest": subject }`: that player's speed goes down by 1 if it is greater than each other player's speed, not below 1.
- `{ "doublePlayerCounters": subject }`: each kind of counter that player has (poison, experience, energy) is doubled.
- `{ "becomeSaddled": subject }`: that Mount becomes saddled until end of turn.
- `"copyNextExhaustThisTurn": true`: when you next activate an exhaust ability that isn't a mana ability this turn, copy it. You may
  choose new targets for the copy.
- `becomeCopy` with `"addTypes"`, `"setPower"` and `"setToughness"`: the copy also has those card types, and that power and toughness.
- `search` with `"manaValueIs": quantity`: the cards it finds must have exactly that mana value.
- `extraMana` option `"colorsAmongExiledWithThis": true`: one mana of any color among the cards exiled with this permanent.

### Subjects
- `"triggeredOwner"`: the owner of the triggered object.
- `"triggeredControllerOpponents"`: the opponents of the triggered object's controller (last known, if it has left).
- `"castThisWay"`: the spells that an earlier part of the same ability cast and that are still on the stack.
- `"attackersBlockedByTarget"`: the attacking creatures blocked by the target creature.
- `"playersWithoutMaxSpeed"`: the players whose speed is below 4.

### Quantities
- `{ "count": filter, "controlledBy": "defendingPlayer" }`: the permanents the defending player controls that match the filter.
- `"distinctManaValuesInGraveyard": filter`: the number of different mana values among matching cards in your graveyard.
- `"cardTypesInOpponentsGraveyards"`: the number of card types among cards in your opponents' graveyards.
- `"enteredThisWay"`: the number of objects that entered the battlefield this way.
- `"greatestDiscardedByAPlayer"`: the most cards that one player discarded this way.
- `"desertManaSpent"`: one for each mana from a Desert spent to cast this spell.
- `"affectedThirdLifeRoundedUp"`: a third of the affected player's life, rounded up (or yours, if there is no affected player).
- `"damageToOpponentsThisTurn"`: the total damage dealt to your opponents this turn.
- `"energy"`: the controller's energy counters. `"speed"`: the controller's speed.
- `{ "quantity": …, "offset": n }`: the wrapper's offset is added to the inner quantity's own offset, so both apply.
- `"targetsTotalPower"`: the total power of the distinct creatures among the legal targets that are still on the battlefield (a negative
  power counts as 0).
- `"opponentsBelowHalfStartingLife"`: the number of opponents with less than half their starting life.
- `"opponentsWhoDrewTwoThisTurn"`: the number of opponents who have drawn at least two cards this turn.
- `"opponentsWithTwoLandsEnteredThisTurn"`: the number of opponents who have had at least two lands enter the battlefield this turn.
- `"affectedCardsDrawnThisTurn"`: the number of cards the affected player has drawn this turn. In a damage effect, the affected player is
  each player dealt that damage.

### Conditions
- `"alternativeCostPaid"` (a string): the spell was cast for an alternative cost.
- `"opponentSearchedLibraryThisTurn"` (a string): an opponent searched a library this turn.
- `{ "opponentCastSpellsThisTurn": 2 }`: an opponent cast at least that many spells this turn.
- `"maxSpeed"` (a string): the controller's speed is 4.
- `{ "cardsInExile": 5 }`: at least that many cards are in exile, counting every player's exile zone together.
- `{ "playerCombatDamagedBy": "Subtype" }`: some player was dealt combat damage this turn by a source with that subtype.
- `{ "playersLostAtLeast": 2 }`: at least that many players have lost the game (any players, you included).
- `"sourceInExile"`: the source is in exile.
- `"opponentsEndStep"`: it is the end step of an opponent's turn.
- `"opponentBelowHalfStartingLife"`: an opponent has less than half their starting life.
- `{ "sameNameAtLeast": 3, "filter": f }`: you control at least that many permanents that match the filter and share a name.
- `{ "triggeredPlayerHasMore": "life" }`: the player the trigger is about has more of the measure than you. The measures are `"life"`,
  `"creatures"`, `"lands"` and `"cards"` (in hand).

### Filters
- `"targetsYouOrYourPermanent": true`: the target is you or a permanent you control.
- `"notNamedLikeSource": true`: the matching object does not have the source's name.
- `"maxManaValueControllersGraveyard": true`: mana value at most the number of cards in its controller's graveyard.
- `"attackedThisCombat": true`: the object attacked in the current combat.
- `"notOwnedByController": true`: the object's owner is not its controller.
- `"dealtDamageToYouThisTurn": true`: the object dealt damage this turn to you (the controller of the ability or static ability).
- `"controlledByChosenPlayer": true`: the object is controlled by the player the source chose.

### Costs
- `"exileFromHandCount": 2` with `"exileFromHand": filter`: the cost exiles that many matching cards from your hand. The default is 1.
- `"processExiled"` (a cost token, like `"sacrifice:"`): put a card an opponent owns from exile into that player's graveyard.
- `"sacrificeDifferentNames": true` with `"sacrificeFilter"` (activated abilities): the sacrificed permanents must have different names.
- `"costReductionPer": { … }`: a filter with `"zone": "graveyard"` counts the matching cards in that zone.
- `"manaRider": "MayExileSmallInstantOrSorceryWithSource"` (root): when the spell is cast, its controller may exile an instant or
  sorcery with the source as it resolves.
- Static `"grantsMana": "{C}"` with `"grantsManaSacrifice": true`: the granted mana ability sacrifices its source as part of its cost.
- Cost token `energy:N` (comma-separated, like `crew:3`): pay N energy counters ({E}).
- Cost token `exert`: "Exert this creature" as part of the cost. The permanent is exerted as the cost is paid.
- Cost token `sacrifice:Food*X` (also `sacrifice:creature*X`): "Sacrifice X Foods". X is announced as the ability is activated, and
  the sacrifice count is X. The ability's `"minX"` sets the smallest X.
- `"mayPay"` with `"energyFrom": quantity`: the payment is that many energy counters.
- `"mayPayX"` with `"energy": true`: X is paid in energy counters, not mana.
- `{ "abilityCost": { "sources": filter, "amount": N, "exhaustOnly": true } }`: the reduction applies only to exhaust abilities.
- `{ "abilityCost": { "sources": filter, "amount": N, "while": "yourTurn" } }`: the reduction applies only while the condition holds
  (here, during your turn). The condition is any card condition, such as `"yourTurn"`.
- `{ "abilityCost": { "amount": N, "firstOfArtifactEachTurn": true } }`: the first activated ability of an artifact that you activate each
  turn costs that much less. Mana abilities count as activations for this too.
- `"revealChosenPlayer": true` (on an activated ability, next to its `"cost"`): the ability can be activated only while its source has a
  chosen player, and activating it shows that player's name on the board.

### Rules flags
Names for the root's `"rules"` array:
- `"GraveyardDinosaursHaveEscape"`: each Dinosaur card in your graveyard has escape, with its mana cost as the escape cost.
- `"PlayDesertsFromGraveyard"`: you may play Desert lands from your graveyard.
- `"ExtraTriggersFromLandsEntering"`: if a land entering causes a triggered ability of a permanent you control to trigger, that ability
  triggers one more time.
- `"ExtraTriggersFromCombatDamageToPlayer"`: the same, for a creature you control dealing combat damage to a player.
- `"YourLandCardsOffBattlefieldAreDeserts"`: land cards you own that are not on the battlefield are Deserts too.
- `"RedirectYourDamageToEnchanted"`: damage that would be dealt to you is dealt to the enchanted creature instead.
- `"OpponentsCantCastOrActivateDuringYourTurn"`: during your turn, your opponents can't cast spells or activate abilities of
  artifacts, creatures or enchantments.
- `"ExtraMapWithArtifactTokens"`: if you would create one or more artifact tokens, you create those plus one more Map token.

### Triggers
- `"youSacrifice"` also sees the sacrificed permanent itself, and the other permanents that leave at the same time (rule 603.10a).
- `"creatureExploits"`: a creature you control exploits a creature. The trigger sees the exploited creature as it last existed on the
  battlefield.
- `"youCopySpell"`: you copy a spell. Only copies count, unlike `"castOrCopy"`, which also counts casts.
- A delayed trigger from `"atNextEndStepAbout"` keeps the battlefield version of a card that has left the battlefield.
- An enters trigger sees the X that the spell was cast with (rule 107.3m).
- `"crewsOrSaddles"`: whenever this creature saddles a Mount or crews a Vehicle. The trigger is about that Mount or Vehicle.
- `"exiledFromGraveyardOrBattlefield"`: a card is exiled from a graveyard or the battlefield. The trigger is about that card.
- `"youActivateExhaust"`: whenever you activate an exhaust ability (mana abilities too).
- `"youWinClash"`: whenever you win a clash (the `clash` effect, see the Blight, evoke, encore, clash section). Each permanent you control
  triggers, and you are the triggered player.

### Keywords
- `Cipher`: a keyword in the card's keyword list. When the spell resolves, you may exile it encoded on a creature you control. That
  creature then has a combat damage trigger that casts a copy of the card without paying its mana cost, for as long as the card stays
  in exile and the creature stays on the battlefield (rule 702.99a).
- `Exploit` (rule 702.110): in the card's keyword list. When this creature enters, you may sacrifice a creature. A creature sacrificed
  this way is exploited, so the `"creatureExploits"` triggers of your permanents see it.
- `Madness`, `Cleave` and `Spectacle`: the `"madness"`, `"cleave"` and `"spectacle"` root keys above. The keywords are listed in the
  card's keyword list, as the rules text gives them.
- `Jump-start` (rule 702.133): the card may be cast from its owner's graveyard by paying its mana cost and discarding a card. It is
  exiled as it leaves the stack.
- `Desertwalk` (rule 702.14): the creature can't be blocked as long as the defending player controls a Desert.
- `Kicker {X}`: read from the rules text ("Kicker {X}", optionally followed by ". X can't be 0"). X is announced as the spell is cast,
  and the kicker cost includes it.
- `Start your engines!` (rule 702.179): in the card's keyword list. A player who controls a permanent with it and has no speed gets
  speed 1. Speed goes up to 4. While a player's speed is below 4, it rises by 1 whenever an opponent loses life during that player's
  turn, once each turn.
- `"maxSpeed": true` on an ability: a "Max speed —" ability (rule 702.178). It works only while its controller's speed is 4.
- `"exhaust": true` on an activated ability, or text that starts with "Exhaust —": an exhaust ability (rule 702.177). It can be
  activated only once, and `"youActivateExhaust"` triggers on it.
- `Blocks each combat if able` (rule 509.1c): in the card's keyword list. The creature must block in each combat if it can. Like other
  block requirements, the block must satisfy it as far as the other requirements allow.

### Counter kinds
- `hit` and `bounty` are counter kinds (`"hit"` and `"bounty"` where the script takes a kind).
- `duty` is a counter kind (`"duty"` where the script takes a kind). A `restrict` effect with `"whileCounter": "duty"` lasts while the
  permanent has a duty counter.
- `ice` and `age` are counter kinds (`"ice"` and `"age"` where the script takes a kind). Age counters are how cumulative upkeep counts
  upkeeps (see the section below).

## Copies, target changes, library routes and turn rules

### Card-wide rules
- `"noLegendRuleForYou": true` in a `static` ability: the legend rule doesn't apply to your permanents. Put it in
  `entersAsCopyAddAbilities` too when a copy should keep it.
- `"additionalCost": { "sacrifice": filter, "sacrificeHalf": true }`: an additional cost. Sacrifice half of the permanents you control
  that match the filter, rounded up.

### Effects
- `{ "copyEachOf": filter, "of": "target" }`: create a token copy of each permanent that matches the filter and that the subject
  (`"of"`) controls.
- `{ "eachPlayerDiscardsHandDrawsOneFewer": true }`: each player, starting with the active player, discards their whole hand. Then each
  player who discarded more than one card draws one fewer than the number discarded.
- `{ "skipCombatPhasesNextTurn": "opponents" }`: the subject's next turn has no combat phases. The subject is any subject value.
- `{ "getExperienceCounters": 2 }`: you get that many experience counters (a quantity). The one-counter form is `"getExperienceCounter": true`.
- `{ "lookAtTopRoutes": [ { "filter": filter, "to": "battlefield" | "hand" | "graveyard", "reveal": true }, … ], "otherwise": "graveyard" }`:
  look at the top card of your library. You choose one of the routes whose filter the card matches (`"reveal"` shows the card first), or
  leave it on top. With `"otherwise": "graveyard"`, a card that doesn't match the last route's filter can also go to your graveyard.
- `{ "searchLibraryTakeOnto": filter, "whose": "opponents" }`: look through that player's library (`"whose"` is a subject; the default is
  the target) and put a card matching the filter onto the battlefield under your control. That player shuffles.
- `{ "changeTarget": "target", "allTargets": true }`: you may choose new targets for the target spell or ability, all of its targets.
  `{ "chooseNewTargetsForOthers": true }` does the same for each spell or ability on the stack that has targets.
- `"setName"` and `"grantsMana"` on a `reanimate` effect: the card enters with that name, or with a mana ability for that mana, as it
  enters the battlefield (`"grantsMana": "{C}"` is an example). They go with the other options of the same effect, such as `"setTypes"`.
- `{ "mayPay": "text", "mana": "{1}", "manaTimes": quantity }`: the mana cost is paid that many times, as one payment (the quantity,
  not below zero). Cumulative upkeep uses this with the age counters as the quantity.

### Keywords
- `Cumulative upkeep {cost}` is read from the rules text. At each of your upkeeps the permanent gets an age counter. Then you may pay
  the cost once for each age counter, or sacrifice the permanent. No script is needed.

## Starship-set and bonus-sheet vocabulary

Keys used by the starship set's cards, its commander decks and its bonus sheet that the earlier sections don't list.

### Card-wide rules (root keys)
- `"castFromExile": true`: you may cast this card from your own exile (a face-up card that is not a land).
- `"cantBeTargetedByOpponentsAbilities": filter`: the permanent can't be targeted by abilities (not spells) of opponents' sources
  that match the filter. It takes the same filter as `"cantBeTargetedBy"`, which covers spells too.
- `"nonbasicLandsEnterTapped": true`: while this permanent is on the battlefield, nonbasic lands enter tapped, whoever controls them.
- `"unspentManaBecomesRed": true`: while this permanent is on the battlefield, unspent mana that would be lost as steps and phases
  end becomes red instead.
- `"lifeGainTriggersTwice": true`: each triggered ability you control that triggers when you gain life triggers one more time, for
  each permanent you control with this key.
- `"yourSpellsHaveLifelink": filter`: spells you cast that match the filter have lifelink.
- `"doublesCountersYouPutOnYour": filter` (with `"doublesCountersYouPutKind": "+1/+1"` to limit it to one kind): when you put counters
  on a permanent you control that matches the filter, twice that many are put on it instead. Unlike `"doublesCountersOnYour"`, only
  counters you put count.
- `"graveyardBeamMeUp": true`: while this permanent is on the battlefield, during your main phase you may cast an instant or sorcery
  card you own from your graveyard for its mana cost, by returning a creature you control other than this permanent to its owner's
  hand. The card is exiled as it leaves the stack.
- `"graveyardFlashback": [ { "filter": f, "cost": "{…}", "yourTurn": true } ]`: each card in your graveyard that matches a filter has
  flashback (rule 702.34). `"cost"` is its flashback cost; without it, the card's mana cost is the flashback cost. `"yourTurn": true`
  limits it to your turn.
- `"untapArtifactsDuringOthersUntapSteps": true`: each artifact you control untaps during each other player's untap step.
- `"untapSelfDuringOthersUntapSteps": true`: this permanent untaps during each other player's untap step. For both, a stun counter is
  removed instead of untapping.
- `"noPlaneswalkerLoyaltyAbilities": true`: while this permanent is on the battlefield, no player can activate loyalty abilities of
  planeswalkers.
- `"creaturesEnterAttackingWhileAttacking": true`: while this permanent is on the battlefield, another creature you control that enters
  while you control an attacking creature enters tapped and attacking. It attacks the player or planeswalker that one of your attackers
  attacks; you choose when there is more than one.
- `"otherCreaturesWithCountersSurviveDestruction": true`: if another creature you control with a +1/+1 counter would be destroyed, its
  +1/+1 counters are removed instead, and the damage dealt to it is healed.
- `"entersAsCopyNotLegendary": true` or `"entersAsCopyLegendary": true` (with `"entersAsCopy"`): the copy is not legendary, or is
  legendary, as it enters.
- `"entersAsCopyPowerToughnessFrom": quantity` (with `"entersAsCopy"`): as the copy enters, its power and toughness are that quantity.
- `"entersAsCopyWithItsCounters": true` (with `"entersAsCopy"`): a copy of a permanent on the battlefield also enters with that
  permanent's counters.
- `"countersPlusOneKind": "charge"`: the kind of counter that `"plusOneCountersPlusOneOn"` applies to, instead of +1/+1.
- `"crewsAndStationsTripled": true`: this creature's power counts three times for crew and for station.
- `"drawRevealKindInstead": true`: when you would draw, you may instead choose land or nonland, and reveal cards until you reveal one
  of that kind and put it into your hand (as `"revealUntil"` does). This is one of the draw replacements, so it is offered with the
  others. Choosing to draw instead keeps the draw.
- `"opponentsMillTwice": true`: while you control this permanent, each opponent who would mill one or more cards mills twice that many.
  With `"opponentsMillFourMore"` as well, the milling player chooses which applies first.
- `"permanentsCantPhaseIn": true` (a token key): while the token is on the battlefield, phased-out permanents don't phase in during
  the untap step.

### Static abilities
- `"grantsManaAbilitiesToo": true` with `"grantsMana"` and `"grantsManaOnlyFor"`: the granted mana may also pay for activated abilities of
  the matching sources.
- `"chosenExiledCardAbilities": true`: the permanent has all activated and triggered abilities of the card chosen with
  `"chooseExiledWithThis"`.
- `"spellsHaveReplicate": filter` with `"cost": "{…}"` in the same object: spells you cast that match the filter have replicate with that
  cost. Each instance of the ability adds its own replicate, paid and triggered separately.

### Effects
- `{ "endCombatPhase": true }`: end the combat phase (rule 723.2). Spells and abilities on the stack are exiled, waiting triggered
  abilities are dropped, creatures leave combat, and the turn goes to the postcombat main phase. It does nothing outside a combat phase.
- `{ "shareCombatKeywords": true }`: until end of turn, creatures you control gain each of flying, fear, first strike, double strike,
  trample and vigilance that a creature you control has. Each landwalk and each protection quality is shared on its own.
- `{ "additionalCombat": true, "onlyAttackers": filter }`: the additional combat phase allows only creatures that match the filter to attack.
- `{ "additionalCombatAfterSecondMain": true, "atItsBeginning": { "effects": [ … ], "text": "…" } }`: after this turn's second main phase,
  there is an additional combat phase and then an additional main phase. The effects happen at the beginning of that combat. Nothing
  happens if the second main phase is over.
- `{ "opponentsRevealUntilCreatureAssimilateOne": true }`: each opponent reveals cards from the top of their library until they reveal a
  creature card. You assimilate one of the creature cards revealed. The other cards go to the bottom of that opponent's library in a
  random order.
- `{ "assimilate": subject, "chooseOne": true, "ifCant": [ … ] }`: each creature card the subject names goes onto the battlefield under
  your control with a +1/+1 counter. A creature already on the battlefield is put under your control and gets the counter. With
  `"chooseOne"`, you choose one of them. `"ifCant"` happens if none is assimilated.
- `{ "addCounterOfChosenKind": subject }`: you choose a kind of counter on the subject and put another counter of that kind on it.
- `{ "playerCantAttackThisTurn": subject }`: that player can't attack this turn (no creature they control can attack).
- `"creaturesCantAttackYouUntilYourNextTurn": true`: creatures can't attack you until your next turn.
- `{ "extraTriggersWhileTapped": subject }`: for as long as this source stays tapped, a triggered ability of the subject triggers one more time.
- `{ "lookAtHand": subject }`: you look at that player's hand. Nothing else happens. With `"reveal": true` (API 65), every player
  sees that hand.
- `{ "controlPlayerNextCombat": subject }`: you control that player during that player's next combat phase only.
- `{ "lifeCantChangeThisTurn": subject }`: that player's life total can't change this turn. It is cleared at cleanup.
- `{ "lockAndPlayFromHand": subject }`: that player can't cast spells or activate abilities this turn, and their hand is revealed to all.
  You may play lands and cast spells from that player's hand this turn.
- `"keepRedManaThisTurn": true`: until end of turn, unspent red mana isn't lost as steps and phases end.
- `{ "chooseExiledWithThis": true }` (or a filter object): you choose a card exiled with this that matches the filter. It is remembered for
  `"chosenExiledCardAbilities"`.
- `"copyCausedAbility": true`: you may copy the triggered ability that a creature's attack caused, while it is on the stack. You may
  choose new targets for the copy.
- `{ "eachPlayerChoosesToExile": filter, "startWithYou": true, "may": true }`: starting with you, each player chooses up to one permanent
  that matches the filter from among the permanents your opponents control. Those permanents are exiled. `"may"` lets each player choose
  none.
- `{ "revealTopCastAtMostOrLandThenDraw": quantity }`: reveal the top card of your library. You may cast it without paying its mana cost
  if its mana value is at most the quantity. If it is a land, you may put it onto the battlefield tapped. If it is still on top of your
  library, draw a card.
- `{ "targetMayCastFreeYouCopyElseDraw": true }` (on a target player): the target may cast a spell from their hand without paying its mana
  cost. If they do, you copy that spell and may choose new targets for the copy. If they don't, you draw a card.
- `{ "exileFromGraveyardChosen": filter, "upToOne": true, "linked": true }`: `"upToOne"` lets you exile no card. `"linked"` links the
  exiled cards to this permanent.
- `{ "putOneExiledOntoBattlefield": filter, "all": true }`: every matching card exiled this way goes onto the battlefield together, with
  no choice. Without `"all"`, you may put up to one.
- `{ "reanimateAll": …, "exceptSacrificed": true }`: the cards sacrificed by an earlier part of the same ability are not returned.
- `search` with `"opponentChoosesToGraveyard": N`: an opponent chooses N of the cards found, and those go to the graveyard. The rest go
  where the search sends them.
- `{ "blink": …, "underAnOpponentsControl": true }`: the card returns under an opponent's control.
- `{ "nextSpellThisTurnHas": "undaunted", "filter": f }`: the next spell you cast this turn that matches the filter has undaunted.
- `{ "searchLibraryTakeOnto": filter, "exilePlayable": true }`: the card you find is exiled instead of put onto the battlefield, and you may
  play it this turn. The library is shuffled as usual.
- `{ "exileTopPlayable": …, "chooseOnePerOwner": filter, "player": subject }`: for each owner, you choose one card that matches the filter
  from those that player owns and that were exiled this way. `"player"` is the player who exiles the top cards (default: you).
- `{ "castCopy": …, "times": quantity }`: the cast-copy is done that many times. The copies are made together, and cast one at a time.
- `{ "putFromHand": …, "enterCountersIf": [ { "kind": "+1/+1", "count": quantity, "if": filter } ] }`: the permanent enters with that many
  counters of each kind whose `"if"` filter the entering card matches.
- `{ "exileOneFromEachGraveyard": filter, "waterbendCast": true }`: while you control this, you may cast the exiled card during your turn by
  waterbending {X} rather than paying its mana cost, where X is its mana value.
- `{ "firebend": N }`: firebending N. Add N {R}, which lasts until end of combat. The ability's controller does the firebending.
- `{ "become": subject, "protectionFromChosenColor": true }`: the affected creature has protection from the color chosen for the source.

### Costs
- Cost token `fromhand` (comma-separated, like `energy:N`): the ability can be activated from your hand, and the card stays in your hand.
  The cost is only its mana cost. No card is discarded.
- Cost token `bottomfromgraveyard`: as part of the cost, this card goes from your graveyard to the bottom of your library. The ability is
  activated from the graveyard.
- Cost token `sacrifice:nontoken creature`: a sacrifice cost of another nontoken permanent of that type.
- Cost token `removeCountersFromAmong:N:type[:kind][:other]`: remove N counters from among permanents of the type you control. With a kind,
  only counters of that kind count. `other` leaves out the source. With `X` in place of N (`removeCountersFromAmong:X:creature:+1/+1`),
  X is chosen as the cost is paid, and the counters may come from several of the matching permanents (unlike `removeXCountersFrom`,
  which takes them from one).
- Cost token `sacrificeAny:artifact&creature`: sacrifice a permanent that is every listed type (an artifact creature).
- `"waterbend": N` (or `"waterbend": "X"`) in an extra cost object: the cost is paid with waterbending. The generic cost is N (or the
  spell's X), and the artifacts and creatures you control may be tapped to pay it, each for {1}. Ward and unless costs can use it too.
- `"waterbend": true` on an activated ability: the generic mana of its cost is a waterbend cost.

### Triggers
- `opponentActivatesAnyAbility`: whenever an opponent activates an ability of a source with the chosen name. Any ability counts, mana
  abilities too, from any zone.
- `youBend`: whenever you waterbend, earthbend, firebend or airbend.
- `blockedByCreature`: whenever a creature blocks this creature. It triggers once per blocking creature, and the subject is that creature.
- `yourCreatureAttackingTriggersItsAbility`: whenever a creature you control, while attacking, causes a triggered ability of that creature to
  trigger. The subject is that creature.
- `youFaceDilemma`: whenever you face a dilemma. That is each time you choose one or more modes for a spell or ability.
- `countersPlaced` with `"firstOfKindThisTurn": true`: only the first time this turn that counters of that kind are put on the permanent.

### Conditions
- `"triggeredNameUnique"`: the triggered card's name is not shared with another creature you control or a creature card in your graveyard.
- `"firstSpellOfGame"`: this spell is the first spell you cast this game.
- `"begunExtraTurnThisGame"`: you have begun an extra turn this game.
- `"permanentReturnedToYourHandThisTurn"`: a permanent was returned to your hand from the battlefield this turn.
- `"cardsExiledWithThisShareType"`: at least one card is exiled with this, and all of them share a card type.
- `"facedDilemmaThisTurn"`: you faced a dilemma this turn.
- `"bentAllFour"`: you have done all four bending actions this turn (waterbend, earthbend, firebend and airbend).

### Quantities
- `"putIntoLibraryThisWay"`: the number of cards that an effect of this spell or ability put into a library.
- `"countersPutThisWay"`: the number of counters that this spell's or ability's counter effects put on creatures.
- `"greatestCommanderManaValueYouControl"`: the greatest mana value among commanders you control on the battlefield. (For commanders
  wherever they are, see `"greatestCommanderManaValueAnywhere"`.)
- `"nonartifactCreaturesDestroyedThisWay"`: the number of nonartifact creatures destroyed this way, as they last existed on the battlefield.
- `"greatestManaValueRevealed"`: the greatest mana value among the cards revealed this way.
- `"yourCreaturesSharingACreatureType"`: the greatest number of creatures you control that share a creature type.
- `"creatureTypesAmongNonBorg"`: the number of creature types among creatures you control that aren't Borg (a changeling
  counts as a Borg, so it adds none).

### Subjects
- `"randomOpponent"`: one opponent still in the game, picked at random as the effect is applied.
- `"foughtThisWay"`: the creatures that fought in an earlier fight of this spell or ability.
- `"sacrificed"`: the permanents sacrificed by this ability's cost or an earlier effect, wherever they are now.
- `"assimilatedWithThis"`: the permanents assimilated with the source that are still the same objects.

### Filters
- `"manaValueIsChosenNumber": true`: the mana value is the number chosen as the source entered.
- `"hasAttachedSubtype": "Subtype"`: the permanent has an attached permanent of that subtype (for example, an Aura with that subtype).
- `"enteredFromExile": true`: the permanent was put onto the battlefield from exile, not cast from there.
- `"youPutCounterOnThisTurn": true`: you put a counter on the permanent this turn.

### Targets and modes
- `"activePlayer": true` on a player target: only the active player can be chosen.
- `{ "chooseUpTo": quantity }` in a modal object, in place of `"chooseCount"`: the player chooses up to that many modes, and zero is allowed.

### Bending
- Waterbend, firebending, airbend and earthbend are keyword actions. The waterbend cost is `"waterbend"` in an extra cost object (see
  Costs), and the ability key `"waterbend": true`. The firebend effect is `"firebend": N` (see Effects). Earthbend and airbend are in the
  sections above. Each action done is counted for `"youBend"` and `"bentAllFour"`, and the kinds done this turn are kept on the player.

## Super-hero set vocabulary

Keys used by the super-hero set and its commander decks that the earlier sections don't list. The engine side of each is in
[engine-map.md](engine-map.md).

### Keywords and card-wide rules
- `"entwine": "{2}"` (root): the entwine cost. The Entwine keyword is accepted; paying the entwine cost chooses every mode (rule 702.42).
- Web-slinging `{cost}` is read from the rules text (no script key). It is an alternative cost that also returns a tapped creature you
  control to its owner's hand.
- `"rules": ["FreeNoncreatureOrRobotFromHandOncePerTurn"]`: once during each of your turns, you may cast a noncreature or Robot spell
  from your hand without paying its mana cost.
- `"rules": ["HandNonlandsHaveMiracleZero"]`: nonland cards in your hand have miracle {0}.
- `"noLegendRuleForYourCreatures": true` (in a `static` ability): the legend rule doesn't apply to creatures you control.
- `"countersPlusOneAnyKind": true` (root): when one or more counters of any kind would be put on a permanent you control by an effect
  you control, that many plus one are put instead.
- `"preventDamageToYouAddCounter": "<counter kind>"` (root): damage to you that a source would deal is prevented, and a counter of that
  kind is put on this permanent instead.
- `"preventsDamageToEquippedForCounters": true` (root, on an Equipment): damage to the equipped creature is prevented, and that many
  +1/+1 counters are put on it instead.
- `"doublesEquippedDamage": true` (root, on an Equipment): damage the equipped creature would deal is doubled.
- `"doublesOwnDamage": true` (root, on a creature): damage this creature would deal is doubled.
- `"preventAllButOneToYouAnd": filter` (root): each time damage would be dealt to you or to a creature you control that matches the
  filter, all but 1 of that damage is prevented. An emblem takes the same key (see Emblem above).
- `"attacksMostLifeOpponentUnless": "Card name"` (root): the creature attacks the opponent with the most life each combat, unless you
  control a permanent with that name.
- `"entersAsCopyExtraCounter": true` (root, with `"entersAsCopy"`): a copy of a creature enters with one more +1/+1 counter, and a copy
  of a planeswalker with one more loyalty counter.
- `"controlsOpponentsSearches": true` (root): you make the decisions for each opponent's library searches. A card found that way is
  exiled instead, and you may play it for as long as it stays exiled, spending mana as though it were mana of any color.
- `"playersCantSearchLibraries": true` (root): players can't search libraries. A player who can't search finds nothing and looks at
  nothing, and the game announces "<player> can't search libraries". A mandatory "then shuffle" still happens. An optional search
  (`"optional": true`, or a "may" whose first effect is a search) isn't offered, so there is no shuffle.
- `"opponentsCantMakeThemSearch": true` (root): spells and abilities your opponents control can't cause their controller to search
  their library. The controller of the spell or ability being carried out is the one who causes it. A player searching their own
  library because of their own spell finds nothing, and the game announces that they can't search.
- `"opponentsCantMakeYouDiscardOrSacrifice": true` (root): spells and abilities your opponents control can't cause you to discard
  cards or sacrifice permanents. Costs you pay for your own spells and abilities are not affected. Mana abilities count as their
  activator's.
- `"searchBanIgnoreCost": "{2}"` (root, with `"playersCantSearchLibraries"`): any player may pay this cost for that player to ignore
  the ban until end of turn. Each such permanent offers the choice to any player with priority who can pay it. The computer player
  doesn't pay it.
- `"castWhileSearchingLibrary": true` (root): while you search your library, you may cast this card from your library. You are asked
  yes or no for each such card you can cast, and it is cast normally (its costs paid) during the search.
- `"firstDrawEachTurnFourInstead": true` (root): the first card you draw each turn outside the draw step draws four cards instead of one.
- `"manaOnlyForAnyAbility": true` (root): the mana can also be spent on any activated ability.
- `"givesHexproofWhile": condition` (root): you have hexproof while the condition holds.
- `"wardCost": { "poison": N }`: the ward cost is N poison counters.
- `"wardCostOrMana": "{2}"` (root, with `"wardCost"`): the ward payment is the `"wardCost"` or this mana cost.
- `"damageBonus"` (root): an object with `"sources"` (a filter) and `"amount"`. `"amountFrom"` in that object takes the amount from a quantity.

### Power-up
- `"powerUpExtraActivation": true` (root): each permanent you control with this lets you activate one more power-up ability each turn.
  A power-up ability can be activated once, plus once for each such permanent.
- `"freeFirstPowerUp": true` (root): you may pay {0} rather than the power-up cost of the first power-up ability you activate each turn.
- `"powerUpOnly": true` (in an `"extraMana"` entry, or in an `"abilityCost"` object): the mana or cost applies to power-up abilities only.
- `"noPowerUp": true` on `"extraTurn"`: power-up abilities can't be activated during that extra turn.
- `{ "extraTurn": true, "atItsEndStep": { "effects": [ … ], "text": "…" } }` (API 61): a delayed ability at the beginning of that extra
  turn's end step, for that turn only. It doesn't happen if that turn is skipped.

### Costs
- `"exileBlackSymbols": N` (in a cost): exile any number of black cards from your graveyard whose mana costs have N or more black
  mana symbols in total.
- `"cost": "removeCounters:X"` (on this permanent, optionally `:kind`): remove X counters from this permanent, X chosen as the cost is
  paid. Use X in the effects as `"tokens": "X"` or as a quantity.
- `"flashExtraCost": { "teamwork": N }`: teamwork as an optional additional cost (see the Teamwork entry earlier in this file).

### Triggers
- `"yourAbilityTargets"`: whenever an ability you control targets a permanent or player. Each target is one event.
- `"youActivatePowerUp"`: whenever you activate a power-up ability.
- `"tappedForTeamwork"`: whenever this creature becomes tapped to pay a teamwork cost.
- `"creatureConnives"` (with a `"filter"`): whenever a creature you control connives.
- `"permanentLeavesWithoutDying"` (with a `"filter"`): whenever a permanent leaves the battlefield without dying.
- `"creatureDealsDamageToYou"`: whenever a creature deals damage to you.
- `"yourSourceDealsDamageToYou"`: whenever a source you control deals damage to you.
- `"toPlayerOrPlaneswalker": true` (in a `"whenDealsCombatDamageUntilYourNextTurn"` effect): the trigger also counts combat damage
  to a planeswalker.
- `"when": "triggeredInHand"` and `"when": "triggeredInExile"` (on a trigger): the card the event is about is in its owner's hand, or in
  exile.
- Delayed triggers made by effects:
  - `"whenAttacksThisTurn": subject, "when": condition, "effects": […], "text": "…"`: this turn, whenever the subject attacks, the
    effects happen.
  - `"whenDealsCombatDamageUntilYourNextTurn": subject, "effects": […], "text": "…"`: until your next turn, whenever any creature of the
    subject deals combat damage to a player, the effects happen.
  - `"whenYourCreatureDealsCombatDamageThisTurn": subject, "creatureWithChosenName": true, "effects": […], "text": "…"`: this turn,
    whenever a creature deals combat damage to a player, the effects happen. With `"creatureWithChosenName": true`, only creatures with the
    name from `"chooseCardName"` count.
  - `"wheneverYouCastThisTurn": { "spells": filter, "targets": […], "effects": […], "text": "…" }`: this turn, whenever you cast a spell
    matching `"spells"` (any spell without it), the ability happens.

### Conditions
- `"playerAttackedYouDuringTheirLastTurn"`: an opponent attacked you during their last turn.
- `"youControlYourCommander"`: you control your commander.
- `"defenderHasMoreLifeThanYou"`: on an attack trigger (`"trigger": "attacks"`), the player being attacked has more life than you.
- `"defenderIsMonarch"`: on an attack trigger, the player being attacked is the monarch.
- `"defenderIsOpponentMonarch"`: on an attack trigger, the player being attacked is an opponent and the monarch.
- `"harnessed"`: this permanent has been harnessed (see the `"harness"` effect).
- `"dealtDamageToAnotherCreatureThisTurn"`: this creature dealt damage to another creature this turn.
- `{ "controlGreaterManaValueThanTarget": filter }`: you control a permanent matching the filter with a greater mana value than the target.

### Quantities
- `"triggeredBlueSymbols"`: the blue mana symbols in the mana cost of the triggering spell.
- `"colorsAmongYourPermanentsAndSpellsThisTurn"`: the number of colors among your permanents and spells this turn.
- `"blockersOfTriggered"`: the number of creatures blocking the triggered creature.
- `"unattachedManaValue"`: the mana value of the permanent that was unattached as part of a cost.
- `{ "absDiff": [quantity, quantity] }`: the absolute difference of two quantities, for example
  `{ "absDiff": ["triggeredManaValue", "foundManaValue"] }`.
- `{ "power": "found" }` and `{ "toughness": "found" }`: the power or toughness of the found card.
- `"manaValue": "triggered"` and `"manaValue": "found"`: the mana value of the triggering card or of the found card.

### Subjects
- `"controllersOfExiled"`: the controllers of the cards this ability exiled, as they were when exiled.

### Targets
- `"permanentOrPlayer"` (target kind): a permanent or a player.
- `"controlledByPlayerTarget": "target"` (in a target object): the target must be controlled by the player chosen as the earlier target
  named in the value (`"target"` or `"target2"`), as in "up to one target creature they control".

### Filters
- `"attackingAlone": true`: the creature is the only creature attacking.
- `"castUsingTeamwork": true` (on a `"castSpell"` trigger's filter): the spell was cast with its teamwork cost paid.
- `"castNotFromHand": true`: the spell was cast from a zone other than its owner's hand.
- `"firstTappedThisTurn": true`: the permanent was tapped for the first time this turn.
- `"monstrous": true`: the creature has become monstrous.
- `"sharesCreatureTypeWithSource": true`: the object shares a creature type with the source.
- `"controlledByDefender": true`: the creature is controlled by the player that the source creature is attacking.
- `"attackingTriggeredDefender": true`: the creature is attacking the player that the triggered attack is against.
- `"youPutPlusOneCounterOnThisTurn": true`: you put a +1/+1 counter on the permanent this turn.
- `"modified": true`: the permanent is modified (it has a counter, is equipped, or is enchanted by an Aura its controller controls).
- A filter inside an `"each"` subject can use these keys, for example `{ "each": { "types": ["creature"], "attackingAlone": true } }`.

### Effects
- `"anotherCounterOfEachKind": subject`: each permanent in the subject gets one more counter of each kind it already has. A player gets
  one more poison, experience or energy counter for each of those kinds they have.
- `"toughnessAboveAssignsThisTurn": true`: this turn, your creatures whose toughness is greater than their power assign combat damage
  as though their power were their toughness.
- `"villainousChoice": subject, "options": [ { "text": "…", "effects": […] }, { "text": "…", "effects": […] } ]`: each player the subject
  names chooses one of the two options. The option's effects happen with that player as the triggered player.
- `"castExiledThisTurnAnyMana": subject`: the cards the subject exiled may be cast this turn, and mana of any type may be spent on them.
- `"keepFromLibraryAndGraveyard": N`: look at your library and graveyard, and choose N cards to keep. The other cards there are exiled.
  A kept card from the graveyard goes to the library. The kept cards are put on top of the library in the order you choose.
- `"exileSuspended": subject, "timeCounters": N`: exile the subject with N time counters on each. Each card has suspend.
- `"cantAttackYouDuringTheirNextTurn": subject`: the subject (opponents of yours) can't attack you during their next turn.
- `"keywordCountersFrom": "target"`: put one keyword counter on this creature for each keyword the target creature has that this creature
  doesn't have.
- `"harness": subject`: harness the subject. A harnessed permanent matches `"when": "harnessed"`.
- `"redirectYourDamageToThisTurn": subject`: until the end of this turn, damage that would be dealt to you or to creatures you control is
  dealt to the chosen permanent instead.
- `"revealTopOneToBattlefieldOneToHand": N, "filter": filter, "withCounter": kind`: reveal the top N cards of your library. You may put
  one matching card onto the battlefield (with one counter of `"withCounter"`, if given). You may then put one more matching card from
  the revealed cards into your hand. The other revealed cards go to the graveyard.
- `"exileFromRevealedHandOrCreatureUntilLeaves": "target", "creature": "target2", "filter": filter`: the player in the subject reveals
  their hand. You may exile one matching card from it, or one of the creatures, until the source leaves the battlefield.
- `"attachSelfToPlayer": subject`: an Aura that enchants a player moves to the subject player, if the enchant rule allows it.
- `"moveAllCounters": { "from": subject, "to": subject, "kind": "kind" }`: move all counters (or only counters of `"kind"`) from one
  permanent to another.
- `"nextSpellFree": filter`: the next spell you cast this turn that matches the filter can be cast without paying its mana cost.
- `"castOneExiledWithThisFree": true` with `"filter": filter`: you may cast one card exiled with this permanent without paying its
  mana cost. With `"otherThanExiledThisWay": true` (for "if you do, you may cast a spell from among other cards exiled with this"),
  nothing happens unless this ability's own exile happened, and the cards this ability exiled aren't options.
- `"castCopiesOfExiledFree": "exiledForCost"` with `"max": N`: cast copies of the cards exiled to pay this ability's cost, without paying
  their mana costs. `"max"` limits how many are cast.
- `"chooseCardName": true`: choose a card name. The source remembers it.
- `"discover": N` with `"notCastStaysExiled": true`: a card that isn't cast stays exiled.
- `"exile"` with `"youMayPlayWhileYouControlThis": true`: the exiled card may be played for as long as you control this permanent.
- `"exile"` with `"mayCastThisTurnAnyMana": true`: you may cast the exiled card this turn, spending mana as though it were mana of any
  type; if it would then go to a graveyard, it is exiled instead.
- `"copy"` (token copy) with `"addLegendary": true`: the token is legendary in addition to its other types. `"addLegendary": true` in a
  `static` ability makes the affected permanents legendary.
- `"mayPay"` with `"must": true`: the payment is made without asking (the cost is not optional).
- `"randomMode": true` with `"randomModeUnless": condition`: the mode is chosen at random unless the condition holds, in which case
  the controller chooses it.
- `"discardChosen": N` with `"revealCount": quantity`: the player who chooses first reveals that many cards from their hand (they choose
  which), when the hand has more cards than that.
- `"revealUntil": filter` with `"foundOnly": true`: the cards from the top are exiled face up until one matches. The matching card is
  only noted as found (`"found"`) for the effects that follow. It gets no permission to be cast.
- `"flicker": subject` with `"landsTapped": true`: the lands that return from exile come back tapped.
- `"becomeCopy": "self"` with `"untilSourceLeaves": true`: the copy effect ends when the source leaves the battlefield, and the object
  goes back to what it was.
- `"distributeCounters": N` with `"leadingTargets": K`: the first K targets are not among those the counters are distributed among. The
  counters are distributed among the rest, at least one each.
- `"addMana": "{W}{U}"` with `"notForSpellsFromHand": true`: the mana can't be spent on spells cast from hand.

## Web-slinging, mayhem, land plays and other vocabulary

Keys that the earlier sections don't list, grouped by topic. The engine side of each is in [engine-map.md](engine-map.md).

### Web-slinging and mayhem
- `"grantsWebSlinging": { "filter": filter, "cost": "{G}{W}{U}" }` (root): each spell you cast that matches the filter has web-slinging
  with that cost.
- `"webSlingingCountersFromReturned": true` (root): a creature cast using web-slinging enters with X +1/+1 counters, X being the mana
  value of the creature returned to hand for its web-slinging cost.
- `"returnFilter": filter` (in a cost object): says what a `returnPermanent:` cost returns (for example a tapped creature you control).
- `"graveyardNonlandHaveMayhem": true` (root): each nonland card in your graveyard has mayhem, and its mayhem cost is its mana cost.
- Land mayhem: no script key. A land whose text has a Mayhem line with no cost may be played from your graveyard if you discarded it
  this turn.

### Card-wide rules
- `"otherSubtypeHaveRiot": "Spider"` (root): other creatures of that creature type you control have riot. The choice is made as each
  of them enters (rule 614.12).
- `"spellsAndAbilitiesCantBeCountered": true` (root): spells and abilities can't be countered. (`"spellsCantBeCountered"` covers spells
  only.)
- `"lookAtOpponentsHandFirst": true` (root): as this enters, look at an opponent's hand, then choose a card type.
- `"preventsDamageToSelfForCounters": true` (root): damage that would be dealt to this creature is prevented, and that many +1/+1
  counters are put on it instead.
- `"redirectsYourDamageToEnchanted": true` (root, on an Aura): all damage that would be dealt to you is dealt to the enchanted
  creature instead.

### Static abilities
- `"noLegendRuleFor": filter` (in a `static` ability): the legend rule doesn't apply to the permanents the filter matches, for
  example the Spiders you control.

### Triggers
- `"nthOrEarlier": true` (on a trigger with `"nth": N`): the trigger also happens on the earlier events of the turn, so "your first or
  second card each turn" is `"nth": 2` with `"nthOrEarlier": true`.
- `"trigger": "eachPrecombatMain"`: at the beginning of each player's first main phase. The triggering player is the active player.
- `"trigger": "youPlayLand"` with `"filter": { "castNotFromHand": true }`: only lands played from a zone other than your hand.

### Conditions
- `"playedOrCastNotFromHandThisTurn"`: you have played a land or cast a spell this turn from a zone other than your hand. It is reset
  at the start of each turn.
- `"castUsingWebSlinging"`: this was cast using web-slinging (as a spell, and as the permanent it became).
- `"mayhemPaid"`: this spell was cast for its mayhem cost.

### Filters
- `"manaValueIsSourcePower": true`: the mana value of the object is equal to the source's power.
- `"allSubtypes": ["Spider", "Hero"]`: the object has every one of these subtypes.

### Targets
- `"targetRule": "differentNames"`: the targets are different objects with different names.

### Effects
- `"eachCreatureMustAttackOthers": true`: until your next turn, each creature attacks each combat if able, and attacks a player other
  than you if able. It is the every-creature form of `"opponentsCreaturesMustAttackOthers"`.
- `"copySpell": "target"` with `"gainsHaste": true`: the copy gains haste, and so does the permanent it becomes if it is a permanent
  spell (rule 707.10f).
- `"exileWhenSourceLeaves": subject`: the objects in the subject (for example tokens this created) are exiled when this source leaves
  the battlefield. It is a delayed trigger (rule 603.7).
- `"revealTopLoseOthersManaValue": subject`: you and the subject each reveal the top card of your library. Each of you loses life equal
  to the mana value of the card the other one revealed. Then each of you puts the card revealed into your hand.
- `"exchangeLifeTotals": subject`: you and the subject exchange life totals (rule 701.12b).
- `"playFromLibraryTopThisTurn": true` with `"forLife": true`: until the end of this turn you may play cards from the top of your
  library. If you cast a spell this way, you pay life equal to its mana value rather than its mana cost.
- `"takeMilled": filter` with `"fromGraveyardOf": subject`: the cards are taken from the graveyard of the players in the subject, not
  from the cards milled this way.
- `"counters": quantity` with `"by": subject`: the subject puts the counters (the controller when absent).
- `"addMana": "{C}"` with `"who": subject`: the subject adds the mana (you when absent).

## Reprint set vocabulary

Keys that the earlier sections don't list, from a set of reprints with retro frames and etched foils. The engine side of each is in
[engine-map.md](engine-map.md).

### Keywords read from the card data
- **Reinforce N—{cost}** (rule 702.77a): read from the keyword line, no script. Activated from the hand: `{cost}`, discard this card, put
  N +1/+1 counters on target creature. `Reinforce X—{X}{R}{R}` takes X.
- **Scavenge {cost}** (rule 702.97a): read from the keyword line, no script. Activated from the graveyard as a sorcery: exile the card, put
  counters equal to its power on target creature.
- **Outlast {cost}** (rule 702.107a): read from the keyword line, no script. `{cost}, {T}`: put a +1/+1 counter on this creature, as a
  sorcery.
- **Bushido N** (rule 702.45a): read from the keyword line, no script. Whenever this creature blocks or becomes blocked, it gets +N/+N
  until end of turn. A granted bushido is written as the two triggers inside a `become` with an `"abilities"` list: one `blocks` and one
  `becomesBlocked` trigger, each with `{ "pump": [N, N], "what": "self" }`. These are the triggers `CardFactory` builds the printed bushido from.
- **Artifact landcycling {cost}**: a typecycling line whose type is "artifact land" searches your library for an artifact land (a land
  that is also an artifact). Other types work as before.
- **Vanishing** with no number: a bare `Vanishing` line (with its reminder text) gives vanishing with no number. The permanent doesn't
  enter with time counters, and it is sacrificed when a time counter is removed from it and none are left.

### Keywords (scripted)
- `"keywords"` in a `static` ability gives the keyword to the affected permanents. For the card's own keyword, use a static with
  `"affects": "self"`, for example `{ "static": { "affects": "self", "pump": [0, 0], "keywords": ["Artifact landwalk"] }, "text": "Artifact landwalk" }`.
  Keyword names are the display names; the enum names (such as `ArtifactLandwalk`) parse too.
- `"Artifact landwalk"`: landwalk for artifact lands (the defending player controls an artifact land). It needs a script.
- `"Trample over planeswalkers"`: trample for an attacker that attacks a planeswalker. The damage left after lethal damage to the
  blockers and to the planeswalker may go to the planeswalker's controller. It needs a script (it is named in a `"keywords"` list, with
  Trample from the card's text).
- `"Protection from colorless"`: protection from colorless sources. It needs a script.
- `"Protection from permanents with corruption counters on them"`: protection from permanents with a corruption counter. Abilities
  of those permanents can't target the creature. It needs a script. Corruption is a counter kind (`"corruption"` in a counter name).

### Costs
- `"costReductionPerCountersOn": filter` (on an activated ability): the ability costs {1} less for each +1/+1 counter on the permanents
  that match the filter. The filter is read as "you control" unless it says otherwise. Example:
  `{ "cost": "{5}{G}, {T}", "costReductionPerCountersOn": { "types": ["creature"] }, "effects": [{ "draw": 1 }] }`.
- `"cost": "{1}, revealFromHand"` (on an activated ability): reveal this card from your hand as part of the cost. The ability is
  activated from the hand and the card stays there (forecast). Example:
  `{ "cost": "{1}, revealFromHand", "activateIf": "yourUpkeep", "oncePerTurn": true, "effects": [{ "gainLife": 1 }] }`.
- `"cost": "{1}{R}, alsoFromGraveyard"` (on an activated ability): the ability can be activated from the battlefield or from your graveyard.
- **Echo—Discard a card**: the keyword line is read from the rules text, no script. At the beginning of your upkeep, if this came under
  your control since your last upkeep, you may discard a card. If you don't, sacrifice it.

### Conditions
- `"yourUpkeep"` (a condition, for example `"activateIf": "yourUpkeep"`): it is your upkeep.
- `"moreLifeThanAnOpponent"` (a condition): you have more life than an opponent. Example: `"if": "moreLifeThanAnOpponent"` on an `"enters"` trigger.
- `"cascadeIf"` (root, a condition): the spell has cascade as long as the condition holds, checked as it is cast. Example:
  `{ "cascadeIf": { "cardTypesInGraveyard": 2 }, "spell": { … } }`.

### Triggers and subjects
- `"trigger": "exploits"` (this creature): when this creature exploits a creature.
- `"trigger": "dealsCombatDamageToCreature"`: whenever this creature deals combat damage to a creature.
- `"trigger": "creatureExiledFromBattlefield"`: whenever a creature is exiled from the battlefield. A `"filter"` can narrow it.
- `"becameCreature"` (a subject): the permanents that became creatures earlier in the same ability, if they are still creatures on the
  battlefield.
- `"exileTopPlayable": N` with `"duringYourNextTurn": true`: you may play the exiled card during your next turn.
- `"exileTopPlayable": N` with `"untilYourNextTurn": true`: the permission lasts until your next turn begins. Contrast `"untilNextTurn": true`,
  which lasts until the end of your next turn.

### Quantities
- `{ "greatestPowerPutIntoGraveyardThisWay": filter }`: the greatest power among the cards matching the filter that were put into a
  graveyard earlier in this ability.
- `{ "allCountersOn": "target" }`: the number of counters of every kind on the target (its last known counters if it has left).
- `"allSpellsCastThisTurn"`: the number of spells cast this turn by all players.
- `"coinFlipsWon"` and `"coinFlipsLost"`: the coin flips won or lost earlier in this ability (from `"flipCoin"`).
- `"chosenNumber"`: the number chosen by `"chooseNumber"`.
- `"phasedOutThisWay"`: the permanents phased out by `"phaseOut"` earlier in this ability.
- `{ "delved": filter }`: the cards exiled with delve to cast this spell that match the filter.

### Filters and targets
- `"couldProduceColorless": true` (filter): the permanent has a mana ability that can add {C}.
- `"snowOrCouldProduceColorless": true` (filter): the permanent is snow, or it can add {C}.
- `"manaCostIs": ["{2}"]` (filter): the card's mana cost is one of the listed costs. Lands and cards with no mana cost don't match.
- `"loyaltyOnly": true` (on a target of `"kind": "ability"`): the target must be a loyalty ability.
- `"singlePermanentOrPlayerTarget": true` (on a target of `"kind": "spell"`): only spells that target a single permanent or player
  (one object, however many times it targets it) match.

### Effects
- `"gainHexproof": subject` with `"untilYourNextTurn": true`: the subject players have hexproof until your next turn. Without it, until
  end of turn.
- `"chooseColorOrColorless": true`: the controller chooses colorless or a color as the effect resolves. The source remembers the choice.
- `"chooseNumber": [min, max]`: the controller chooses a number from min to max. Read it with the `"chosenNumber"` quantity. Example:
  `{ "chooseNumber": [1, 5] }`, then `{ "repeat": "chosenNumber", … }`.
- `"castFromHandFreeThisTurn": true`: you may cast spells from your hand this turn without paying their mana costs.
- `"eachPlayerChoosesTypeReanimate": true` (spell): in turn order, each player chooses a creature type. Then each player returns all
  creature cards of a type chosen this way from their graveyard to the battlefield.
- `"stealCopyRetargetAtRandom": "target"` (spell, with `"singlePermanentOrPlayerTarget"`): gain control of the target spell, copy it,
  and choose new targets at random for the spell and the copy. The new targets can't be you or a permanent you control.
- `"chooseUnchosenNameCreateCopy": true` (with the root key `"namedCardChoices"`): choose a name from the list that hasn't been chosen by
  this permanent. Create a copy of that card in exile. You may cast the copy (you pay its costs). If you don't, it ceases to exist.
- `"phaseOut": subject`: the subject phases out. With `"untilLeaves": true`, it stays phased out until the source leaves the battlefield.
  Without it, until its controller's next untap step.
- `"warpWorld": true` with `"yoursPermanentsThenAuras": true`: only your permanents are shuffled into your library. The permanent cards
  revealed (not Auras) go onto the battlefield, then the Aura cards, and the rest go to the bottom in a random order.
- `"revealUntil": filter` with `"to"`: the zone the found card goes to: `"hand"` (the default), `"battlefield"`, `"graveyard"`,
  `"exile"` or `"library"`.
- `"returnWithSameName": "target"` (on a graveyard target): return the target card to your hand, and each other card with the same name
  from that graveyard too.
- `"mayCastFromGraveyard": filter` with `"oneSpell": true`: you may cast one spell matching the filter from your graveyard this turn. The
  right ends after that spell is cast.

### Root keys
- `"extraManaFromLands": true`: whenever you tap a land for mana, add one mana of any type that land produced. Each such mana ability is a
  triggered mana ability. `"extraManaFromNonlandPermanents"` does the same for nonland permanents.
- `"givesShroud": true`: you have shroud while this is on the battlefield.
- `"noncreatureSpellsWithChosenManaValueCantBeCast": true` (with `"chooseOnEnter": "number"`): noncreature spells with the chosen mana
  value can't be cast by any player while this is on the battlefield. Example:
  `{ "chooseOnEnter": "number", "numberRange": [0, 20], "noncreatureSpellsWithChosenManaValueCantBeCast": true }`.
- `"escapesWithCounterChoice": ["+1/+1", "flying"]`: a permanent that escapes enters with one counter of a kind its controller chooses
  from this list.
- `"notLegendaryIfToken": true`: the card isn't legendary if it is a token.
- `"modularCountersPlusOne": true`: while this is on the battlefield, a modular trigger that would put +1/+1 counters on a creature you
  control puts one more.
- `"exiledInsteadOfGraveyard": filter`: while this is on the battlefield, a card that would go to a graveyard and matches the filter is
  exiled instead. Example: `{ "exiledInsteadOfGraveyard": { "colors": ["B"] } }`.
- `"loyaltyAbilitiesCostExtra": N`: while this is on the battlefield, each loyalty ability you activate costs N more loyalty. The net
  change is the ability's loyalty cost plus N.
- `"namedCardChoices": ["Name", …]`: the card names that `"chooseUnchosenNameCreateCopy"` may choose. The card is supported only when each
  named card is fully supported.
- `"asEntersExileFromGraveyard": { "filter": filter, "oneFromAnyGraveyard": true }`: as this enters, exile one matching card from any
  graveyard (any player's), if one can be.
- `"rules": ["YouOneSpellPerTurn"]`: you can cast only one spell each turn.
- `"preventDamageToYou": { "sources": filter, "amount": N }` (root): damage to you from matching sources is prevented, up to N. With
  `"amount": "all"`, all of that damage is prevented.
- `"preventsNoncombatDamageToYouAndOtherPermanents": true` (root): all noncombat damage that would be dealt to you and to other
  permanents you control is prevented.

## Mana, draw, casting, damage and attack vocabulary

Keys that the earlier sections don't list. The engine side of each is in [engine-map.md](engine-map.md).

### Quantities, filters and subjects
- `{ "opponentsWithHandAtLeast": 2 }` (quantity): the number of opponents with at least that many cards in hand.
- Filter `"manaValueIsSourceCounters": "+1/+1"`: the object's mana value equals the number of counters of that kind on the source.
  It matches nothing when there is no source.
- Filter `"manaValueGreaterThan": quantity`: the object's mana value is more than the quantity.
- Filter `"sameManaValueAsTriggered": true`: the object has the same mana value as the object the trigger is about.
- Filter `"hasModular": true`: the object has modular and its text abilities.
- Subject `"targetPlayerOrController"`: the target player, or the controller of a target permanent (its last known controller if it
  has left).

### Costs and casting
- Cost `"exileTopmost": true` with `"exileGraveyardFilter": filter`: the cost exiles only the topmost matching card of the graveyard.
- Cost `"discardDifferentNames": true` next to `"discardFilter"` (an ability's discard cost): the discarded cards have different names.
- Root `"prowl": "{cost}"` (rule 702.76): the card can be cast for that cost if a creature you control dealt combat damage to a player
  this turn and shares a creature type with the card. A changeling shares every type.
- Condition `"escaped"` or `"prowled"` (a string): the source entered the battlefield from a cast for its escape or prowl cost.
- Effect `{ "opponentSpellsCostMoreUntilYourNextTurn": filter, "amount": n }`: until your next turn, spells your opponents cast that
  match the filter cost `n` more. The effect ends when your turn begins.
- Effect `{ "cantCastNoncreatureUntilYourNextTurn": subject }`: the subject players can't cast noncreature spells until your next turn.
- Effect `{ "cantCastSpellsThisTurn": subject }`: the subject players can't cast spells this turn.
- Root `"opponentsCantCastExiledName": true`: while this is on the battlefield, opponents can't cast a spell with the name of a card
  exiled with it.

### Mana and abilities
- Effect `{ "addManaAnyColor": n, "eachSeparately": true }`: each of the n mana is chosen as its own color.
- Effect `{ "addMana": "{G}", "abilitiesToo": true }`: the mana can also pay for activated abilities, not only spells.
- `"abilityCost": { …, "everyone": true }` (a static): the cost reduction applies to every player's abilities, not only the
  controller's.
- Static `"setTypes"`: the new types replace the card's types. Subtypes that don't fit the new types are dropped. A land type set by
  another static (`setLandType`) still applies after this.

### Damage, protection and combat
- `{ "eachDealsDamageEqualToPower": sources, "to": … }` with `"to"`:
  - no `"to"`: the damage goes to the target. Only creatures count, each dealing its power.
  - `"itself"`: each source deals the damage to itself.
  - `"itsController"`: each source's controller is dealt the damage.
  - `"attachedTo"`: the permanent each source is attached to is dealt the damage (only if it is on the battlefield).
  - With `"amount": n`, each source deals n. With `"itsController"` or `"attachedTo"`, sources that are not creatures count too.
- Static `"protectionFromOwnColors": true` (on an Aura): the enchanted permanent has protection from each of its own colors.
- Static `"protectionFromEachColor": true`: the affected objects have protection from each color. The Aura that gives it stays; other Auras too only with
  the card-wide `"protectionDoesntRemoveAuras": true`.
- Static `"protectionFromColorsAmongYourPermanents": true`: the enchanted permanent has protection from each color among the
  permanents its source's controller controls.
- Rule `"YourCreaturesCombatDamageUnpreventable"` in `"rules"`: combat damage dealt by creatures you control can't be prevented.
- Card `"attackTaxFilter": filter`: an `"attackTax"` applies only to attackers that match the filter.
- An `"attackTax"` quantity also honours `"attackTaxPlayerOnly": true`: attacks on planeswalkers are not taxed.
- Target flag `"combatDamagedBySourceThisTurn": true` (in a player target): the player was dealt combat damage this turn by the
  source. After the source has left, its last known version counts.

### Draws
- Card `"drawInstead": { "effects": […], "optional": true, "emptyLibraryOnly": true, "text": "…" }`: the controller's draws are
  replaced by the effects. `"optional"` asks first, `"emptyLibraryOnly"` applies only when the library is empty, and `"text"` names
  the choice. When more than one replacement applies to a draw, the controller chooses one.
- Effect `{ "nextDrawThisTurnInstead": [effects], "text": "…" }`: the next time the controller would draw this turn, the effects happen
  instead. The effect lasts only for the turn it was made in.
- `"anyPlayer": true` inside `"drawInstead"`: the replacement applies to every player's draws, not only the controller's. The drawing
  player is "you" for its effects, and that player makes the choice when `"optional"` is set.
- `"while": condition` inside `"drawInstead"`: the replacement applies only while the condition holds. Otherwise the draw is not replaced.

### Triggers, choices and search
- Trigger `becomesMonstrous`: the trigger amount is X of the monstrosity, read as `"triggerAmount"`.
- `"divideDamage": "triggerAmount"` in a triggered ability: the damage to divide is the trigger amount. The division is sized when the
  trigger's targets are chosen.
- Effect `{ "anyPlayerMayPay": extraCost, "effects": […] }`: each player may pay the extra cost, in turn order from the active player.
  The first player who pays gets the effects, and no one else is asked.
- Root `"playersPlayWithTopCardRevealed": true`: while this is on the battlefield, the top card of every library is revealed to all players.
- Search `"count"` of 100 or more: the search asks for any number of cards.

## Flip cards, enter bonuses, amplify and other vocabulary

### Root keys
- Root `"amplify": N` (rule 702.38a): as the creature enters, its controller may reveal any number of creature cards from hand that
  share a creature type with it. It enters with N +1/+1 counters for each card revealed. The choice is asked as it enters.
- Root `"entersWithIf": [ { "if": condition, "counters": n, "keywords": [...], "abilities": [...] } ]`: as the permanent enters, each
  entry whose condition holds adds its counters, keywords and abilities. Use it for enter bonuses that depend on a kicker, e.g.
  `{ "if": { "kickedWith": 1 }, "counters": 2 }`.
- Second kicker: `"Kicker {W} and/or {2}{B}"` in the rules text is read as the second kicker (rule 702.33c, `Kicker2`, no script key).
  The caster chooses whether to pay it; a permanent records the kickers paid, for `{ "kickedWith": 2 }`.
- Root `"playFromGraveyard": true`: you may play lands and cast spells from your graveyard on any turn (`"playFromGraveyardOnYourTurn":
  true` only on your turn). Pair it with `"rules": ["YouOneSpellPerTurn"]` (one spell a turn) and `"replaces": ["ExileInsteadOfYourGraveyard"]`
  (cards that would go to your graveyard are exiled instead) when the text says so.
- Root `"topOfLibraryIfOpponentMakesYouDiscard": true`: when an opponent's spell or ability makes you discard this card, you may reveal
  it and put it on top of your library instead.
- Root `"preventsDamageToSelfForCountersWhile": condition`: while the condition holds, damage to this creature is prevented and that many
  +1/+1 counters are put on it instead. `"preventsDamageToSelfForCounters": true` does the same all the time.
- Root `"firstSpellEachTurnHasCascade": true`: the first spell you cast each turn has cascade. Each such permanent you control adds one
  cascade.
- Root `"additionalVotes": N`: each permanent you control with this gives you N more votes in a vote.
- Root `"countersRemainExceptHandOrLibrary": true`: the permanent's counters stay on it as it moves to any zone except a hand or a library.
  When it leaves the battlefield, this applies only if it still had the ability there.
- Root `"offering": filter` (rule 702.48a), e.g. `{ "subtype": "Goblin" }`: the card's Offering keyword needs this key. Without it the card
  is unsupported ("offering missing from the script"). As the card is cast, its caster may sacrifice a permanent matching the filter. The
  total cost is reduced by that permanent's mana cost, symbol by symbol: each symbol removes the same symbol, otherwise that much generic
  is removed. With offering the card can be cast any time its caster could cast an instant. If only the offering way can pay, or the
  timing needs it, the sacrifice is required.

### Flip cards (rule 710)
- Layout `flip`: a two-faced card. The script's top-level abilities are the top half, and `"back": { … }` is the bottom half
  (`CardDefinition.FlippedFace`, built by `CreateFlipCard`). The bottom half has the card's mana cost and colors.
- Effect `{ "flip": "self" }` (or another subject) turns a flip card on the battlefield to its bottom half. The top half is back when
  it leaves the battlefield. The board announces the flip and turns the picture around.

### Effects
- `"copy": subject` with `"oneOf": true` (or `"oneOf": filter`): the controller chooses one of the matching permanents the subject
  names on the battlefield, when more than one matches, and copies only that one.
- `"copy": subject` with `"forItsController": true`: the token is controlled by the controller of the copied object, not by the effect's controller.
- `{ "become": subject, "loseCreatureTypes": true }`: the subject loses all its creature types.
- `{ "namesakesOfTargetSpell": true }`: the first target is a spell. Its controller's graveyard, hand and library are searched for cards
  with its name, and any number of them are exiled. `"drawForHand": true` on it: the searched player shuffles, then draws a card
  for each card exiled from their hand this way.
- `{ "cantBecomeMonarchThisTurn": subject }`: the subject players can't become the monarch this turn.
- `{ "graveyardPilesOpponentExiles": filter }`: you separate the cards in your graveyard that match the filter into two piles, choosing
  the first pile. An opponent picks the pile that is exiled, and the other pile returns to the battlefield under your control.
- `{ "rotateNonlandControl": true }`: choose left or right. Each player gains control of all nonland permanents other than this one that the
  next player in that direction controls.
- `{ "revealTop": filter, "lookFirst": true }`: the top card is looked at first. Only a matching card may be revealed (kinship).
- `{ "playTopFree": true, "staysOnTop": true }`: a card you don't play stays on top of the library instead of being exiled, and it isn't
  revealed to the other players.
- `{ "gainsBloodthirst": N, "what": subject }`: the subject (a creature spell on the stack) gains bloodthirst N (rule 702.54): it enters with
  N +1/+1 counters if an opponent was dealt damage this turn.
- `{ "castFromHandFree": filter, "sharingTypeWithTarget": true }`: the spells you may cast must share a card type with the first target
  (for a countered spell, its card types).
- `{ "revealRandomFromHand": subject }`: the subject reveals a random card from their hand. That card is found (use `"found"` in later effects).
- `{ "thisSpellToHand": true }`: as this spell resolves, it goes to its owner's hand instead of its graveyard.
- `{ "bothSecretlyChooseCreatureToSacrifice": subject }`: you and the subject player each secretly choose a creature the subject
  controls. Nothing is shown until both have chosen, then the chosen creatures are sacrificed at the same time.

### Land types and landwalk
- `"chooseOnEnter": "landType"`: as it enters, its controller chooses any land type: the five basic land types, or Cave, Desert, Gate,
  Lair, Locus, Mine, Planet, Power-Plant, Sphere, Tower, Town or Urza's. The choice is the card's chosen type. The computer player picks
  the land type its opponents' lands have most.
- Static `"landwalkChosenType": true`: the affected creature has landwalk of the chosen type. A creature can't be blocked by a creature
  whose controller controls a land of that type.

### Statics, activated abilities and costs
- Static `"protectionFromChosenPlayer": true`: the affected permanent has protection from the player chosen for the source.
- Activated ability `"xIs": quantity`: X is not chosen. It is the quantity's value when the ability is activated (e.g. a card's mana value).
- Additional cost `"discard": "X"`: discard X cards, with X announced as the spell is cast or the ability is activated.
- Effect `{ "exile": subject, "maxManaValue": quantity }`: only the objects with mana value less than or equal to the quantity are exiled.
  The quantity is worked out as the effect happens, so it can read `"countersRemovedThisWay"` from an earlier `removeAllCounters`.
- Effect `{ "flipCoin": true, "heads": [effects], "tails": [effects] }`: a flip nobody calls. Nobody wins or loses it, so "win a coin flip"
  triggers and `"coinFlipsWon"` / `"coinFlipsLost"` don't count it. The first coin flip each turn still comes up heads with
  `FirstCoinFlipEachTurnWins`, and "flip two coins, ignore one" still applies. Contrast `{ "flipCoin": true, "won": [effects], "lost": [effects] }`,
  where the player wins or loses the flip.
- Target option `"controlledByPlayerTarget": "target"`: the second target is controlled by the first target, which may be a player or a
  planeswalker (then it means that planeswalker's controller).
- `{ "addManaAnyColor": 2, "differentColors": true }`: "add two mana of different colors". Each mana is chosen separately and a color
  can't repeat. It works with `"onlyFor"`.
- Keyword `Epic` (rule 702.50a): read from the keyword, no script key. As the spell resolves, its controller can't cast spells for the rest
  of the game. At the beginning of each of that player's upkeeps, a copy of the spell as it resolved is made without epic, and its
  controller may choose new targets for the copy.

## Horizons set vocabulary

### Root keys
- `"doubleManaFromPermanents": true`: if you tap a permanent for mana, it produces twice as much of that mana instead. Each such permanent
  you control doubles it again. The multiplier also covers a `{T}` mana ability written as an activated ability.
- `"playsMilledCards": true`: during each of your turns you may play a land and cast a spell from among cards in any graveyard that were put
  there from a library this turn. Each such permanent gives one land play and one spell cast a turn. When a card can be played this way and
  some other way too, the game asks which way to use.
- `"everyNonbasicLandType": true`: this land is every nonbasic land type, in every zone (a characteristic-defining ability). Its own mana
  ability is written as usual, e.g. `"tapForMana": "{C}"`.
- `"othersHaveBloodthirst": N`, with `"othersBloodthirstFilter": filter`: each other creature you control that matches the filter has
  bloodthirst N. Each instance counts on its own.
- `"extraEnergy": true`: each permanent you control with it adds 1 to each amount of energy you get. `"doubleEnergy": true`: each such
  permanent you control doubles the energy you get.
- `"spellsHaveDemonstrate": filter`: each creature spell you cast that matches the filter has demonstrate. Each such permanent gives its own
  instance, and each instance triggers.
- `"doublesDamageToChosenPlayer": true` (with `"chooseOnEnter": "player"`): damage from any source to the chosen player or a permanent they
  control is doubled.
- `"graveyardLandsHaveDredge": N`: land cards in your graveyard have dredge N. Each instance is a way to dredge them.
- `"creatureSpellsHaveEmerge": true`: each creature spell you cast has emerge, and its emerge cost is its mana cost. With `"emergeFrom":
  "artifact"` the permanent sacrificed for emerge is an artifact.
- `"spellsForEnergy": { "filter": f, "energy": N, "flash": true }`: a spell matching the filter may be cast by paying N energy (N defaults to
  1) instead of its mana cost. With `"flash"` it may be cast as though it had flash.
- `"bestowExtra": { … }` (for example `{ "collectEvidence": 6 }`): the non-mana part of a bestow cost ("Bestow—{R}, Collect evidence 6").
  A card whose bestow line has that part is unsupported without this key. `"bestowFromGraveyard": true`: you may cast the card from your
  graveyard using its bestow ability.
- `"replicateEnergy": N`: the replicate cost is N energy for each copy instead of a mana cost. The caster chooses how many copies.
- `"openingHandReveal": { "effects": […], "text": "…" }` (a triggered ability object): the card may be revealed from the opening hand. If it
  is, its ability happens at the beginning of its owner's first upkeep.
- `"retraceYourTurnOnly": true`: the retrace this permanent gives to its controller's cards works only during that player's turn.
- `"untapAtMostOneNonbasicLand": true`: players can't untap more than one nonbasic land during their untap steps. The player chooses which.
- `"entersWithIf"` entries take `"counterKinds": { kind: N }`: the counters of other kinds (for example `{ "trample": 1 }`) the permanent
  enters with, if the entry's condition holds.

### Static abilities
- `"static": { "everyLandType": true }`: the land is every land type in addition to its other types (layer 4). Its basic land types give it
  their mana abilities (rule 305.6).
- `"static": { "affects": …, "filter": f, "extraTriggers": true, "extraTriggersSpells": true }`: the triggered abilities of spells you control
  that match the filter (for example a colorless spell) trigger an extra time.

### Effects
- `{ "exileOtherSpellsCounterAbilities": true }`: exile every other spell on the stack, including spells that can't be countered (exile is not
  a counter). Then counter every ability on the stack.
- `{ "eachPlayerChoosesColorExileOthers": true }`: each player, in turn order, chooses a color. Then each permanent is exiled unless it is
  colorless or its controller chose only its color.
- `{ "temptingCopies": "target" }`: the target spell is copied by each opponent who chooses to (in turn order, each may choose new targets for
  their copy), and you copy it once plus once for each opponent who copied it. You may choose new targets for your copies.
- `{ "copyForAnotherOpponentsPermanent": true }`: in a trigger about a spell with a single target, if another opponent controls a nonland
  permanent that spell could target, you choose one of those permanents and copy the spell so that the copy targets it. Otherwise nothing.
- `{ "copyAllYouControlOnStack": true }`: copy each spell you control on the stack, then each other activated and triggered ability you control.
  You may choose new targets for the copies.
- `{ "chooseNonbasicLandType": true }`: choose a nonbasic land type. The choice is the source's chosen type.
- `{ "fabricate": N }`: a granted "fabricate N" (rule 702.123): the same choice as the keyword, counters or Servo tokens.
- `{ "grantJumpStart": subject }`: the target instant or sorcery card in your graveyard gains jump-start until the end of the turn (rule 702.133).
- `{ "attach": "target", "reconfigure": true }`: attach this Equipment with reconfigure (rule 702.151). While it is attached this way it is not a
  creature. The form with `"to"` doesn't reconfigure.
- `{ "unattach": subject }`: unattach the subject (for example an Equipment with reconfigure, which is then a creature again).
- `{ "whenLeaves": subject, "effects": […], "text": "…", "carryExiled": true }`: a delayed triggered ability about that object (rule 603.7),
  as in "when that token leaves the battlefield". `"carryExiled"`: the cards this ability exiled are found for its effects.
- `{ "takeMilled": filter, "to": "battlefield", "tapped": true }`: the milled cards are put onto the battlefield tapped.
- `{ "revealUntil": filter, "castFree": true, "castForLife": true }`: the found card may be cast by paying life equal to its mana value instead
  of its mana cost. `"castForEnergy": true` does the same with energy (with `"castFree"`).
- `{ "copy": "chosen", "setPowerFrom": quantity, "setToughnessFrom": quantity }` (for example `"chosenTotalPower"`): the token copy's power and
  toughness are the quantities, worked out as the effect resolves. They replace `"setPower"` and `"setToughness"`. `"attachTo": subject` makes an Aura or Equipment copy
  enter attached to that creature.
- `{ "becomeCopy": subject, "keepPrintedAbilities": true }`: the copy also has every ability printed on the object that becomes the copy.
- `{ "exileHand": subject }`: exile every card in the player's hand at once (they are "exiled this way").
- `{ "exileHandCardOrPermanent": "opponents" }`: each of those players chooses a card from their hand or a permanent they control
  (in turn order), then the chosen cards are exiled at once.
- `{ "turnExiledFaceUp": subject }`: the cards exiled face down are turned face up. They are revealed and found for what follows.
- `{ "revealAnyNumberFromHand": filter }`: reveal any number of matching cards in your hand. The revealed cards are found.
- `{ "revealHandOrTopPut": filter }`: reveal a card from your hand or the top card of your library. If it matches, put it onto the battlefield.
- `{ "removeACounter": subject }`: remove one counter of a kind the controller chooses from the subject (a permanent or a player).
- `{ "manifestFromHand": N, "who": subject }`: the `who` players (default: you) each manifest N cards from their hand. They act in turn order,
  one at a time.
- `{ "chooseAmong": subject, "upTo": N, "filter": f, "required": true }`: the controller chooses up to N of the subject's objects that match the
  filter, or exactly N with `"required"`. The chosen objects are the subject `chosen`.
- `{ "exileTop": N, "who": subject, "andAtRandomFrom": ["graveyard", "hand"] }`: in the same event, one card at random is also taken from each
  listed zone.
- `{ "lookAtTop": N, "beforeTake": […], "takeIf": condition, "elseOneToHand": true }`: the `beforeTake` effects happen after the cards are
  looked at and before the choice. A card is taken only if `takeIf` holds afterwards. `"elseOneToHand"`: if none is taken, one of the cards
  goes to the hand.
- `{ "putFromHand": filter, "who": subject }`: the `who` player (default: you) may put a matching card from their own hand onto the
  battlefield. `"attackingSameDefender": true`: the card enters tapped and attacking the same defender as the triggering creature.
- `{ "mayPayX": …, "energy": true, "evenZero": true }`: pay X energy. The effects happen even when X is 0.
- `{ "playableThisTurn": subject, "untilEndOfYourNextTurn": true, "ownedOnly": true, "filter": f, "free": true }`: the options of
  `playableThisTurn`. `"untilEndOfYourNextTurn"`: until the end of your next turn instead of this turn. `"ownedOnly"`: only cards you own.
  `"filter"`: only cards matching it. `"free"`: cast without paying the mana cost.
- `{ "spellsCostLessThisTurn": { "filter": f, "amount": quantity, "untilYourNextTurn": true } }`: the reduction lasts until your next turn.
- `{ "atTheNextEndStep": { … }, "aboutAll": subject, "if": condition }`: the delayed ability is about all the objects of one batch ("those
  cards"). `"if"` is checked when it triggers, and `{ "batchCount": … }` counts how many objects the event had, also those that have left since.
- `{ "connive": subject, "count": quantity }`: connive N (rule 701.50e).

### Triggers
- Trigger `enchantedPlayersPostcombatMain`: at the beginning of the postcombat main phase of the enchanted player. That player is the
  triggered player.
- `"timesPerTurn": N` on a triggered ability: it triggers at most N times each turn for each object. The count is kept per granter and
  ability text.
- `"notFromZone": zone` on a triggered ability: it triggers only when the object enters from a zone other than that zone. It is the opposite of
  `"fromZone"`.

### Conditions
- `"returnedHadNonbasicLandType"` (string): a permanent returned to hand to pay the ability's cost had a nonbasic land type, as it last
  existed on the battlefield.
- `"spellCouldTargetAnotherOpponentsPermanent"` (string): another opponent controls a nonland permanent that the spell in the trigger could
  target.
- `"attachedToAnotherPlayers"` (string): the permanent this is attached to is controlled by another player.
- `{ "additionalCostOptionPaid": N }`: the spell was cast paying the additional cost alternative with index N.
- `{ "control": filter, "exceptTarget": true }`: you control a matching permanent other than the first target.

### Quantities
- `{ "greatestPowerInAllGraveyards": filter }`: the greatest power among matching cards in all graveyards (the power a characteristic-defining
  ability gives counts).
- `{ "colorsOf": "target" }` (a target, or `"target2"` and so on): the number of colors of that target, as it last existed if it left.
  `{ "colorsOf": "affected" }` (API 61): the number of colors of the object a static ability affects ("gets +1/+0 for each of its colors").
  Any other `"colorsOf"` value is an error.
- `"chosenTotalPower"` and `"chosenTotalToughness"` (strings): the total power or toughness of the objects this effect chose (see
  `chooseAmong`).
- `"playersWhoLostTheGame"` (string): how many players have lost the game.
- `"yourNontokenCreaturesDiedThisTurn"` (string): nontoken creatures that died under your control this turn.
- `"batchCount"` (string): how many objects the trigger's batch had, also those that have left since (see `aboutAll`).
- `"energyPaidOrLostThisTurn"` (string): the energy you paid or lost this turn.
- `"createdThisWay"` (string): how many objects this effect created.
- `"greatestManaValueInExile"` (string): the greatest mana value among cards in exile.
- `"triggeredExcessDamageThisTurn"` (string): the excess damage (rule 120.4a) the triggering creature was dealt this turn.
- `"maxManaValue"` takes a quantity in the search effects and in `lookAtTop` (the filter is worked out after its `beforeTake` effects).

### Filters
- `"minPowerFrom": quantity`: power at least the quantity (with `"maxPowerFrom"`, power equal to it).
- `"basePowerOrToughnessAtMost": N`: base power or base toughness of at most N (rule 208.4).
- `"devoid": true`: has devoid (rule 702.114).
- `fromExile` (on a permission to cast) also matches a card in exile that is being cast.

### Subjects
- `"tappedThisWay"`: the permanents this effect tapped.
- `"nontokenAttachedToTriggered"`: the nontoken permanents attached to the triggering object.
- `"eachDestroyedToGraveyardController"`: the controller of each permanent destroyed and put into a graveyard this way, once per permanent.
- `{ "inYourGraveyard": filter }`: the cards in your graveyard that match the filter.

### Targets
- `"targetRule": "targetPlayersGraveyard"`: each target card is in the graveyard of the player targeted before it.
- Target `"playerOpponent": true`: "target permanent or opponent" where the player choices are the controller's opponents.
- Target `"onlyIfNotKicked": true`: the target exists only if the spell was not kicked.

### Costs and mana
- Cost token `energy:X` ("Pay X {E}"): X is announced as the ability is activated, before targets, up to the energy the player has.
- Extra cost `"process": true` (or `"process": N`): put N cards your opponents own from exile into their owners' graveyards (one when N is
  not given).
- `addMana` with `"rider"`: `"copySpellOrAbility"` (when you spend this mana to cast a spell or activate an ability, copy that spell or
  ability; you may choose new targets) and `"hasteForCreatureSpells"` (a creature spell paid with it has haste).
- `"xCostsOnly": true` on `addMana`: the mana can be spent only on costs that contain {X}.
- `"youMayCastColorlessAsAnyColor": true` on an exile effect that lets you cast the card: colorless mana may be spent as mana of any color
  to cast it.

### Keywords and rules text
- Keyword display names (in a `"keywords"` list): `Hexproof from activated and triggered abilities` (rule 702.11d) and `Protection from spells
  and from permanents that were cast this turn` (rule 702.16).
- Read from the rules text, no key: `Prototype {cost} — power/toughness` (rule 702.160; layout `prototype`, a single face whose prototype cost
  and size replace the card's while it is cast or on the battlefield as prototyped). `Unearth—Pay N {E}` (the cost is energy). The escape line
  `Exile any number of other cards from your graveyard with four or more card types among them` (rule 702.138): the number of card types is read from it.

### Counter kinds
- `oil`, `fate`, `everything`, `collection` and `exalted` are counter kinds (`"oil"` and so on where the script takes a kind). Exalted counters
  are keyword counters: each one is an extra instance of exalted.

## Ninjutsu, exile-and-play, copies and counter vocabulary

### Root keys
- `"handCreaturesHaveNinjutsu": "{2}{U}{B}"`: each creature card in your hand has ninjutsu with that cost, while this permanent is on the
  battlefield under your control. Activating one fires `youActivateNinjutsu` (below).
- `"entersAsCopySetTypes": ["artifact"]`: the copy that this permanent enters as has these card types instead of the original's. Subtypes
  that no longer fit the types are dropped (rule 205.3d). Use it with `"entersAsCopy"`, `"entersAsCopyAddSubtypes"` and
  `"entersAsCopyAddAbilities"`.
- `"equippedHasKeywordsOfExiled": ["Flying", "protection"]`: the equipped creature has each listed keyword that a card exiled with this
  Equipment has (layer 6). `"protection"` stands for every protection keyword.
- `"yourSpellsCostLessPerTarget": true`: for each permanent you control with it, each spell you cast costs {1} less for each of its
  targets. `"opponentSpellsCostMorePerTarget": true`: for each permanent an opponent controls with it, each spell that opponent casts costs
  {1} more for each of its targets.
- `"sacrificeToSaveEnchanted": true` (on an Aura): when the enchanted permanent would be destroyed, this Aura is sacrificed instead and the
  permanent survives. If other destruction replacements also apply, its controller picks one.
- `"loyaltyAtInstantSpeedIfEnteredThisTurn": true` (a planeswalker): its loyalty abilities can be activated at instant speed on the turn
  it entered.
- `"additionalExileFromHandAny": filter`: casting this spell may exile any number of cards from your hand that match the filter as an
  additional cost (the caster chooses how many). Each one reduces the cost by {2}.
- `"additionalTapAny": filter`: casting this spell may tap any number of permanents you control that match the filter as an additional
  cost. Each one reduces the cost by {1}.
- `"asCastQuantity": quantity`: a quantity fixed as the spell is cast. The quantity string `"asCastQuantity"` reads the value in effects.
- `"costReduction": [ {…}, {…} ]`: an array of cost reductions, each applied in turn (see Costs below).
- `"grantsReplaces": ["YouCantLose"]` on a static ability: the replacement names listed (names of the replacement enum) are granted to the
  card for as long as the static ability applies.

### Costs
- `"abilityCost": { "amount": 1, "ninjutsuOnly": true }`: a cost reduction for the ninjutsu abilities you activate, not for other abilities.
- `"cost": "…", "exileYouControl": filter, "exileYouControlCount": N`: exile N permanents you control that match the filter as the cost
  (N defaults to 1).
- `"xFromSacrificedManaValue": { "targetBelowX": true }` on an ability: the targets must be cards with a mana value below X, the mana
  value of the sacrificed permanent.
- `"costReduction"` as an array: each entry is one reduction. The entries are applied one after another.
- Phyrexian hybrid symbols in a mana cost string: `"{G/U/P}"` is paid with G, with U, or with 2 life (rule 107.4f). No key is needed.

### Triggers
- `"trigger": "youActivateNinjutsu"`: whenever you activate a ninjutsu ability, including one granted by `handCreaturesHaveNinjutsu`.
- `"trigger": "permanentReturnedToHand"` with a `"filter"`: whenever a permanent matching the filter goes from the battlefield to hand.
  `"batched": true` and `"oncePerTurn": true` work as on other triggers.
- `"trigger": "becomesCrewed"`: on a Vehicle, whenever a crew ability of it resolves. The trigger is about that Vehicle, and the crews made
  this turn count for `"nth"`.
- `"trigger": "equippedBecomesBlocked"`: on an Equipment, whenever the creature it is attached to becomes blocked.
- `"trigger": "dealsDamageToPlayer"` reads `"sourceDamageToTriggeredPlayerThisTurn"` (quantity below) for the damage it dealt that player
  this turn.

### Conditions
- `{ "enchantmentPutIntoYourGraveyardFromBattlefieldThisTurn": true }`: an enchantment was put into your graveyard from the battlefield
  this turn.

### Quantities
- `"sourceDamageToTriggeredPlayerThisTurn"`: the damage this source dealt to the triggered player this turn. Only that source's damage counts.
- `"timesThisResolvedThisTurn"`: how many times this ability has resolved this turn. The current resolution counts.
- `"asCastQuantity"`: the value fixed as the spell was cast (root key above).
- `"otherCreaturesYouControlNamedLikeAffected"`: the number of other creatures you control with the name of the affected creature.
- `{ "graveyard": filter, "of": "defendingPlayer" }`: counts the graveyard of the defending player (the player being attacked).

### Filters
- `"notNamedLikeYour": "Aura"` (with `"subtype": "Aura"` on a search, for example): the object can't have the name of a permanent you
  control that has that subtype. The name is compared, not the type.
- `"maxToughnessFrom": quantity` and `"maxManaValueFrom": quantity`: the object's toughness or mana value is at most the quantity. The
  quantity is read for the source's controller.
- `"enteredFromHand": true`: the permanent entered the battlefield from its owner's hand.
- `"dealtDamageThisTurnByYourSource": true`: the creature was dealt damage this turn by a source you control.
- `"manaValueLessThanX": true`: the object's mana value is less than the X announced for the spell (used on targets).

### Effects
- `{ "castFromGraveyard": filter, "alsoFromHand": true, "count": N, "totalManaValueAtMost": N, "free": true }`: you may cast up to N
  matching cards from your graveyard, or from your hand with `"alsoFromHand"`, with the total mana value at most N when that is given.
  `"free"` makes them cost no mana.
- `{ "search": filter, "libraryOf": subject, "to": "exile" }`: search every library the subject names (for example `"everyone"`), one
  after the other in turn order. Each library's owner shuffles it.
- `{ "search": filter, "to": "battlefield", "attachTo": "self" }`: a found Aura is attached to the subject when it enters the battlefield
  (rule 303.4g). `"attachTo"` takes a subject, for example `"target"`.
- `{ "search": filter, "sameNameAs": subject }`: the search finds cards with the same name as the subject.
- `{ "exileTopPlayable": N, "playLimit": M }`: the cards exiled this way may be played, and you may play M of them in total (the rest stay
  playable until the last allowed one is played).
- `{ "lookAtTop": 3, "take": 1, "to": "exile", "faceDown": true, "exileCounter": "hatching" }`: the card exiled face down gets a counter of
  that kind (`"exileCounter"` takes a counter kind).
- `{ "opponentChoosesFromYourGraveyard": filter, "chooser": subject }`: a card from your graveyard that matches the filter returns to your
  hand. The chooser (the named subject, or an opponent you choose when none is named) picks it, and the chosen card is the found card.
- `{ "addOrRemoveEachCounterKind": subject }`: for each kind of counter on the subject (a permanent), you choose to put another counter of
  that kind on it or to remove one. Each kind is a choice of its own.
- `{ "distributeCountersAmong": filter, "count": N, "kind": "+1/+1", "controlledBy": subject }`: the targets must be controlled by the
  subject (for example `"opponent"`).
- `{ "nextEnchantmentCreaturesEnterWithCounters": N }`: the next time one or more enchantment creatures you control enter this turn, each
  of them enters with N +1/+1 counters.
- `{ "creaturesExiledIfDieThisTurn": true }`: until end of turn, each creature (of any player) that would die is exiled instead.
- `{ "opponentsCantCastSameManaValueUntilYourNextTurn": true }` (on a cast trigger): opponents can't cast spells with the mana value of the
  spell that was cast, until your next turn. X spells are checked after X is chosen.
- `{ "whenLeaves": subject, "effects": […], "carryExiledForCost": true }`: the cards exiled to pay the ability's cost are carried into the
  delayed ability, so its effects can refer to them (for example to return them when the object leaves the battlefield).

### Keywords and rules text
- `"keywords": ["CantCrew"]`: it can't be tapped to pay a crew cost (a Vehicle can't be crewed by it).
- `"keywords": ["CantActivateNonManaAbilities"]`: its activated abilities can't be activated unless they are mana abilities.
- Read from the rules text, no key: a `Reconfigure {cost}` line gives both reconfigure abilities (attach and unattach, rule 702.151), unless a
  script ability's text starts with `Reconfigure`. A `Crew N` line gives the crew ability when the script has no crew cost ability.

## Phyrexian set vocabulary

### Root keys
- `"playersCantCastExiledName": true`: no player can cast spells with the name of a card exiled with this permanent. Unlike
  `"opponentsCantCastExiledName"`, the controller is bound too.
- `"cantAttackUnlessDefenderPoisoned": true`: this creature can't attack unless the player it attacks has a poison counter.
- `"spendOnlyCreatureManaToCast": true`: only mana produced by creatures can be spent to cast this spell. Mana from other sources
  can't pay for it. Abilities are not affected.
- `"youCantGetPoisonCounters": true`: you can't get poison counters. Poison is not put on you by infect or toxic damage, by an effect
  that gives poison, by proliferate or by doubling counters. A cost that needs you to get poison counters can't be paid.
- `"extraManaOfChosenColorFromLands": true` (with `"chooseOnEnter": "color"`): when a land you control adds mana of the chosen color,
  it adds one more mana of that color (rule 605.1b).
- `"opponentsMaximumHandSizeReduction": N`: each opponent's maximum hand size is reduced by N, at the cleanup step. The maximum hand size
  effects (`"yourMaximumHandSize"`, `"yourMaximumHandSizeFrom"`, the reductions, "no maximum hand size") apply in timestamp order, so a
  reduction counts only when it is newer than the latest setter, and the maximum is never below 0. Several reductions add up.

### Triggers
- `"opponentTapsLandForMana"`: whenever an opponent taps a land for mana. It works like `"playerTapsLandForMana"` (not a mana ability).
- `"opponentCastsFirstSpellOfGame"`: only in `"openingHandReveal"`: when an opponent casts their first spell of the game.
- `"openingHandReveal"` triggers (the trigger key of the object): `"eachUpkeep"` happens at the beginning of the first upkeep of the
  game, whoever's it is. `"precombatMain"` happens at the beginning of the owner's first main phase of the game (the first main phase
  only). Without a key, the default is the owner's first upkeep.

### Subjects
- `"blockedBySelfThisCombat"`: each creature the source blocked in this combat that is still on the battlefield. The source may
  have left the battlefield.
- `{ "anyOf": [ subject, … ] }` (API 62): the objects of all those subjects together, e.g. "that card and the sacrificed card".
  With `"aboutAll"` on `"atNextUpkeep"`, they are one batch.
- `"blockedByBatchThisTurn"` (API 62): each attacker blocked this turn by an object of the ability's batch, even one that has
  left the battlefield.
- `"attachedOwner"`: the owner of the permanent the source is attached to.

### Quantities
- `{ "poisonCounters": subject }`: the poison counters that player has. The subject is a player.
- `"creaturesPutIntoYourGraveyardFromBattlefieldThisTurn"`: the creatures you own that died this turn, tokens included.

### Filters
- `"phyrexianManaInCost": true`: the card's mana cost has a Phyrexian symbol, or a hybrid symbol with one.
- `"sameNameAsExiledWithSource": true`: the card has the same name as a face-up card exiled with the source.

### Effects and options
- `{ "exileTopLandOrCastFree": subject }`: the subject player exiles the top card of their library. A land goes onto the battlefield
  under their control. Any other card is cast without paying its mana cost, if it can be cast. A cast the player backs out of is
  offered again while the card can still be cast.
- `{ "permanentsEnterTappedThisTurn": true }`: until end of turn, each permanent that enters the battlefield enters tapped.
- `{ "restartGame": true, "keepExiledWithSource": filter }`: the game in progress ends with no winner, and a new game begins (rule 727).
  Every card of the game becomes a new object in its owner's library. Commanders go to the command zone, and cards outside the game
  stay outside. A card exiled with the source that matches the filter (not a token) stays in exile and is put onto the battlefield
  under the restarter's control, after the opening hands and before the first turn. The restarter starts. Players start over, and a
  player who has left stays out. The filter names card types: "permanent" is not one, so list the permanent types, for example
  `{ "types": ["artifact", "creature", "enchantment", "land", "planeswalker"] }`. Without `"keepExiledWithSource"`, no card is kept.
- `{ "exileFromOwnHand": 1, "linked": true }`: the exiled card is linked to the source, as exiled with it.
- `{ "lookAtTop": 4, "of": subject, "take": 1 }`: the cards looked at are the top of another player's library (`"of"` is that
  player, a subject). The effect's chooser looks and takes as usual.
- `"rest": "bottomAnyOrder"` (with `"lookAtTop"`): the cards not taken go to the bottom of the library in an order the player chooses.
  The default for the rest is a random order on the bottom.
- `{ "exchangeLifeTotals": subject, "with": subject }`: the two subjects exchange life totals (rule 701.12b).
- `{ "changeTarget": "target", "must": true }`: the new targets must be chosen. There is no option to keep the current targets.
- `{ "searchLibraryTakeOnto": filter, "exileFaceDownPlayable": true }`: the card found is exiled face down. The searcher may look at it
  and play it as long as it stays exiled.
- `{ "searchLibraryTakeOnto": filter, "count": N }`: up to N cards are found (the default is 1).
- `{ "searchLibraryTakeOnto": filter, "to": "graveyard" }`: the cards found go to the graveyard.
- `{ "removeUpToCounters": quantity, "from": subject }`: the number of counters removed is at most that quantity (for example a
  quantity for X). A plain number works as before.
- `"exactly": true` on `removeUpToCounters` (API 68): the counters are removed, not "up to": as many as there are, at most that
  number. Only the kinds are chosen.
- `{ "pump": [1, 0], "protectionFromTypes": ["artifact"] }`: until end of turn, the creature has protection from those card types.
- `{ "copyForEachOtherCreatureItCouldTarget": filter }`: the spell's controller copies the spell for each permanent that matches the
  filter, of any controller, other than the spell's targets. The copies are for permanents the spell could target. The `true` form
  copies for each other creature the controller controls.
- `{ "counter": "triggered", "unlessPays": "{1}" }`: on a cast trigger, the spell the trigger is about is countered unless its
  controller pays. `"unlessPays"` works on `"triggered"` as well as on targets.

## Masters set vocabulary

### Root keys
- `"cantBeTargetedBySpells": filter`: can't be the target of spells the filter matches (for example blue or black spells). Only spells
  are stopped: abilities can still target the permanent. As with `"cantBeTargetedBy"`, the controller part of the filter is not used.
- `"counterBecomesExileAndPlay": true`: while this permanent is on the battlefield, a spell or ability its controller controls that
  would counter a spell exiles that spell instead, so it isn't countered. Its controller may cast the card without paying its mana
  cost, if it can be cast. A copy is exiled and not offered.
- `"preventsDamageToSelfSourceControllerDraws": true`: all damage a source would deal to this creature is prevented, and that source's
  controller draws that many cards. The draws happen once the damage event is over.
- `"extraXCountersIfXAtLeast": N` (with `"entersWithCounters": "X"`): if X is N or more, the permanent enters with X more counters of
  that kind, in addition to the X counters.
- `"entersWithCountersIf": "alternativeCostPaid"` works for a card cast from the graveyard for its `"graveyardAlternativeCost"`, which
  counts as an alternative cost.
- `"untapAtMostOneCreature": true`: players can't untap more than one creature during their untap steps. The active player chooses
  the creature that untaps; the others stay tapped.
- `"creatureCardsInGraveyardsAndLibrariesCantEnter": true`: creature cards in graveyards and libraries can't enter the battlefield.
  Such a card stays where it is.
- `"playersCantCastFromGraveyardsOrLibraries": true`: no player can cast spells from graveyards or libraries.

### Costs
- Cost token `unattachSelf` ("Unattach this Equipment", on the Equipment's own ability): the ability can be activated only while the
  Equipment is attached. Paying the cost unattaches it.

### Effects
- `{ "searchAndCastFree": filter }`: search your library for a card matching the filter. The matches are shown revealed, and you may
  choose one to cast without paying its mana cost. A card that can't be cast stays in the library. Then shuffle.
- `"discardChosen"` with `"bottomInstead": true`: the chosen card is revealed and put on the bottom of its owner's library instead
  of being discarded. Like `"exileInstead"`. `"then"` takes effects that are done after the chosen cards are gone, for example
  `"then": [ … ]` with "that player draws a card".
- `{ "counter": "target", "toHandIfCountered": true }`: a countered spell goes to its owner's hand instead of its graveyard. A spell
  cast with flashback is still exiled, and `"battlefieldInsteadIf"` takes precedence over this.
- `{ "counter": "target", "topOrBottomIfCountered": true }` (API 58): a countered spell goes to the top or the bottom of its owner's
  library, as the caster chooses, instead of its graveyard. See "Almanac vocabulary".
- `{ "cantBlockSourceThisTurn": subject }`: the subject creature can't block this creature this turn. The restriction is for that
  pair of creatures. A creature that leaves and returns is a new object, so the restriction doesn't apply to it.
- `{ "cantBlockThisCombat": subject }` (API 63): each creature the subject matches that is on the battlefield can't block in the current
  combat; a later combat of the same turn isn't affected.
- `{ "mayPayX": …, "evenZero": true }` with a mana payment (no `"energy"`): the effects happen with X = 0 when you choose 0, or when
  no X above 0 can be paid.
- `{ "permanentPilesSacrifice": subject }`: the effect's controller separates all permanents the subject player controls into two
  piles. That player chooses one pile and sacrifices every permanent in it. A player with no permanents does nothing.
- `{ "eachPlayerSacrificesRandomPile": N }` (API 63): starting with you, in turn order, each player separates all permanents they control
  into N piles (the player chooses the cards of each pile but the last, which gets the rest). Then a pile is picked at random for each
  player, and every permanent in it is sacrificed, all at the same time. A player with no permanents has empty piles.
- `"searchLibraryOrGraveyard"` with `"to": "battlefield"` and `"attachTo": subject`: the found Aura enters the battlefield attached to
  the creature the subject matches. An Aura that can't enchant that creature stays where it is (rule 303.4g).
- `{ "searchDifferentNamesOpponentPicks": N, "picks": M, "chooser": subject }`: search your library for up to N cards with different
  names and reveal them. The chooser picks M of them to go to your graveyard, and the rest go to your hand. Then shuffle. `"picks"`
  defaults to 2. `"chooser"` defaults to the first target; with no target, an opponent of the controller chooses. When M or fewer cards
  are found, no one chooses: all of them go to the graveyard.

### Conditions
- `{ "attachedIs": filter }`: the permanent this Aura or Equipment is attached to matches the filter, for example
  `{ "attachedIs": { "types": ["creature"], "tapped": false } }` (an untapped creature). False when it isn't attached.

### Triggers and filters
- Trigger `"playerSacrifices"`: whenever any player sacrifices a permanent matching the filter. Unlike `"youSacrifice"`, which is
  only for sacrifices by the permanent's controller.
- Filter `"namedLikeSource": true`: the object has the same name as the source ("with the same name as this creature").

### Keywords and rules text
- "Protection from spells that are one or more colors" (rule 702.16): the permanent can't be the target of colored spells. Abilities
  can still target it, and so can colorless spells.
- A keyword line with commas is read one keyword at a time, so `Flying, annihilator 6` gives both. Keywords with a number (annihilator
  N, soulshift N) work in such a list.

### Counter kinds
- `ki` is a counter kind (`"ki"` where the script takes a kind).

## Splice, suspend and turn vocabulary

### Root keys
- `"splitSecondIfKicked": true`: the spell has split second only when it was kicked. The check is for the spell on the stack, so it
  counts the kicker paid for that spell.
- `"spendOnlyBasicLandManaToCast": true`: only mana produced by basic lands can pay for this spell's cost. Abilities are not affected.
- `"spliceExtra": { … }`: the non-mana part of a splice cost, with the keys of an extra cost (`"discard"`, `"sacrifice"` with
  `"sacrificeCount"`, `"life"`, `"tap"`). It is added when the spell is cast with the card spliced onto it, for example
  `{ "discard": 1 }`. The card's `"splice"` mana cost is still paid too.
- `"oneNonartifactSpellEachTurn": true`: while this permanent is on the battlefield, once a player has cast a nonartifact spell this
  turn, they can't cast another nonartifact spell that turn. Artifact spells are not affected.
- Splice: a card with `"splice"` whose text says "Splice onto Arcane" can be spliced only onto an Arcane spell. The game offers it
  when an Arcane spell is cast, shows the price, and adds the spliced card's targets after the spell's own targets.

### Costs
- Cost token `exileCardFromHand:nonland`: exile a nonland card from your hand as part of the cost. The exiled card is the subject
  `"exiledForCost"` in the effects of the same ability.
- Cost token `removeTimeCounterFromPermanentOrSuspended`: remove a time counter from a permanent you control or a suspended card you
  own. The target kind is `permanentOrSuspendedCard`.

### Conditions
- `"sourceSuspended"`: the source is a suspended card in exile (rule 702.62).

### Triggers
- Trigger flag `"whileSuspended": true` on a cast trigger (`"opponentCastsSpell"`, `"youCastSpell"`, `"anyPlayerCastsSpell"`): the
  trigger works while the card is suspended in exile.
- `"becomesTargetFirstTimeEachTurn"`: a permanent on the battlefield becomes the target of a spell or ability for the first time this
  turn. A target that was countered still counts. The spell or ability that targeted it is the one the trigger is about.
- `"fromZone": "library"` on `"thisPutIntoGraveyard"`: the trigger works only when this card is put into a graveyard from that zone.

### Effects
- `{ "skipNextUntapStep": subject }`: each subject player skips their next untap step. The whole untap step is skipped, so none of
  their permanents untap that step.
- `{ "counterTriggering": true }`: counters the spell or ability that caused the trigger. Used with `"becomesTargetFirstTimeEachTurn"`.
- `{ "searchLibraryTakeOnto": filter, "to": "exile", "exactly": true }`: the card found is exiled. `"exactly"` means you take exactly
  `"count"` cards when that many match, not up to that many.
- `{ "bounce": "target", "alsoSameName": true }`: also returns every other permanent with the same name as the target, all at once.
- `{ "namesakesOfTargetGraveyardCard": true, "all": true }`: every card with the target's name in its owner's graveyard is exiled,
  without a choice. Cards with that name in the owner's hand and library are still chosen.
- `{ "preventDamage": true, "to": "target", "next": N, "whenPrevented": [ effects ], "immediately": true }`: on a creature target,
  the effects happen as the damage is prevented, one time for each damage prevented, with the spell's own targets.
- `{ "lookAtTopMayBottom": "target", "count": N, "ifYouDo": [ … ], "otherwise": [ … ] }`: look at the top N cards of the target
  library. You may put all of them on the bottom in any order, or none. With `"count"` above 1, `"ifYouDo"` happens when you put them
  on the bottom, and `"otherwise"` when you don't, including when there are no cards.
- `{ "gainControl": "target", "whileSourceTapped": true }`: control lasts while the source stays tapped. It ends when the source
  untaps or leaves. If the source is already untapped when this resolves, nothing happens (rule 611.2b).

### Keywords and rules text
- "Modular—Sunburst" (rule 702.43b): read from the rules text, no script. The permanent enters with one +1/+1 counter for each color of
  mana spent to cast it, and has modular. Filter `"hasModular": true` matches it.

### Counter kinds
- `spore` is a counter kind (`"spore"` where the script takes a kind).

## Bolster, manifest, block choice and damage watch vocabulary

### Effects
- `{ "bolster": N }`: the controller puts N +1/+1 counters on one creature they control with the least toughness (rule 701.39).
  `N` is a quantity. If several creatures are tied for the least toughness, the controller chooses one of them. Nothing happens
  when they control no creature.
- `{ "manifestCards": subject }`: manifests each card of the subject, in random order (e.g. `"exiled"`).
- `{ "manifestOneOfTop": N }`: look at the top N cards of your library. You choose one to manifest. Then, for each other card, you
  choose whether it goes on the bottom; a card you don't put on the bottom stays on top. With one card, it is manifested without a
  choice.
- `{ "becomeAuraManifesting": true }`: the source gets the Aura subtype until end of turn, with enchant creature, and you manifest
  the top card of your library. If the source is still on the battlefield and the manifested card is a creature on the
  battlefield that the source can enchant, the source attaches to it. Otherwise the source is put into its owner's graveyard
  as a state-based action (rule 704.5m).
- `{ "preventDamage": true, "toYourPermanents": true }`: prevents damage dealt to any permanent you control. The narrower
  `"toYourCreatures"` and `"toYourPlaneswalkers"` still exist. With `"immediately"` and `"whenPrevented"`, the all-damage shield passes
  the spell's own targets to those effects too.
- `{ "exileTopOfLibrary": quantity, "faceDown": true }`: the cards are exiled face down.
- `{ "whenDealtDamageThisTurn": subject, "effects": [ … ], "text": "…" }`: a delayed trigger for the subject creature. Each time that
  creature is dealt damage this turn, the effects run. It works only while the creature stays on the battlefield as the same object.
  The creature is the triggering object and `"triggerAmount"` is the damage dealt. `"text"` is optional.
- `{ "opponentsBlockThisTurnYouChoose": true }`: this turn, the creatures your opponents control must block if able, and you choose
  how they block. The defending player is told what you chose.
- `{ "nextInstantSorceryFromHandToHand": true }`: the next instant or sorcery spell you cast from your hand this turn goes back to
  your hand as it resolves, instead of into your graveyard. If that spell also has rebound, a yes-or-no question decides: yes puts it
  into your hand, no lets rebound apply.

### Triggers
- `"dealsCombatDamageToCreature"` with `"filter"`: the filter is about the creature that was dealt the damage, not about the source
  (e.g. `{ "blocking": true }`). Use `"batched": true` for "one or more".
- `"atNextUpkeep"` with `"aboutAll": subject`: the delayed trigger is about each object the subject matches. Its effects read them as
  subject `"batch"`. `"reanimateAll"` fills `"enteredThisWay"` with the cards it returned.

### Subjects
- `{ "each": filter, "exceptTriggered": true }`: each matching object except the one that caused the trigger.
- `{ "each": filter, "controlledBy": "defendingPlayer" }`: each matching object controlled by the defending player of the attacking
  creature that caused the trigger.

### Conditions and quantities
- `"greatestToughness"`: you control a creature with the greatest toughness among the creatures on the battlefield. A tie counts.
- `{ "delvedCreatureWith": "Flying" }`: a creature card exiled to pay this card's delve has that keyword.

### Costs, mana and static abilities
- `extraMana` with `"types": "{W}{U}{B}{R}{G}"`, `"combination": true` and `"removeCounters": "storage"`: remove any number of storage
  counters from the source, then add that much mana in any combination of the listed colors. The player chooses the number first,
  then the mana. The payment panel shows the same choice.
- `targetingCostIncrease` with `"orYou": true`: the increase also applies when the spell or ability targets you, the controller of
  the permanent, and not only when it targets a matching permanent.
- `targetingCostIncrease` with `"while": condition`: the increase applies only while the condition holds.
- Card-wide `"defendingPlayerCantCastWhileAttacking": true`: while a creature with this attacks the defending player, that player
  can't cast spells.

## Reveal, exile, tribute and fight vocabulary

### Root keys
- `"mayRevealFromHand": filter`: as you cast this spell (rule 601.2b), you may reveal a card from your hand that matches the filter.
  The reveal is an additional cost. You are asked only when you control no permanent matching the filter and such a card is in your
  hand. The condition `"revealedOrControlledAsCast"` is true when you revealed a card or controlled a matching permanent as the spell
  was cast. The result stays on the card as it moves from the stack to the battlefield.
  `{ "mayRevealFromHand": { "subtype": "Dragon" }, "spell": { "targets": ["creature"], "effects": [{ "damage": 3, "to": "target" }, { "if": "revealedOrControlledAsCast", "then": [{ "damage": 3, "to": "targetController" }] }] } }`
- `"entersWithCountersIf": "revealedOrControlledAsCast"` with `"entersWithCounters": N` (a permanent spell): the counters are put on
  it as it enters only when the condition holds.
- `"attackOrBlockCost": N`: "This creature can't attack or block unless you pay {N}." The attack cost is an attack tax, paid with the
  other attack taxes. The block cost is paid as blocks are declared. A requirement to block (rule 509.1c) doesn't count a creature whose
  cost isn't paid. An Aura's `"enchantedAttackOrBlockCost"` adds the same kind of cost to the creature it enchants (see below).
  `{ "attackOrBlockCost": 2 }`
- `"tribute": N`: tribute (rule 702.104a). As this permanent enters, its controller chooses an opponent. That opponent decides whether
  N +1/+1 counters go on it. The choice is announced. `{ "tribute": 2, "abilities": [{ "trigger": "enters", "effects": [{ "if": "tributeNotPaid", "then": [{ "draw": 1 }] }] }] }`
- `"blocksAsThoughReach": filter`: this creature can block the attacking creatures that match the filter as though it had reach. The
  filter is about the attacker. `{ "blocksAsThoughReach": { "subtype": "Dragon" } }`
- `"attachOnlyTo": filter`: an Aura or Equipment can be attached only to a permanent that matches the filter (rule 301.5c). Equip and
  attach skip other hosts, and a state-based action unattaches it when its host stops matching. The rule is checked while the card has
  its script abilities. `{ "attachOnlyTo": { "minToughness": 4 }, "abilities": [ … ] }`
- `"graveyardCastMoreFor": quantity` with `"graveyardCastIf"`: you may cast this card from your graveyard, and it costs {1} more for each
  counted object (the quantity, as generic mana). `{ "graveyardCastIf": { "all": [] }, "graveyardCastMoreFor": { "graveyard": { "types": ["creature"], "other": true } } }`
- `"dashCostsLess": N`: while this permanent is on the battlefield, each dash cost its controller pays costs {N} less generic mana.
  `{ "dashCostsLess": 2 }`
- `"asEntersExileFromGraveyard": { "filter": filter, "oneFromYourGraveyard": true }`: as this card enters, you exile one card that
  matches the filter from your graveyard. Other values can read the exiled card, e.g. `"powerFrom": "manaValueExiledWithSource"`.
  `{ "asEntersExileFromGraveyard": { "filter": { "types": ["instant", "sorcery"] }, "oneFromYourGraveyard": true }, "powerFrom": "manaValueExiledWithSource", "toughnessFrom": "manaValueExiledWithSource" }`
- `"rules": ["LookAtFaceDownCreaturesYouDontControl"]`: card-wide rule. You may look at face-down creatures you don't control at any
  time. `{ "rules": ["LookAtFaceDownCreaturesYouDontControl"] }`
- `"castExiledWithThis"` options (see the costs section below): `"anyOwner": true` and `"oneSpellPerTurn": true`.

### Triggers
- `"creatureFights"` with `"filter"`: fires for each creature that fights (rule 701.14), so both fighters are checked against the
  filter. `{ "trigger": "creatureFights", "filter": { "types": ["creature"], "controller": "you" }, "effects": [{ "counters": 1, "what": "triggered" }] }`

### Subjects
- `"eachDestroyedController"`: the controller of each permanent destroyed this way, once per permanent. It is used as the `"who"` of an
  effect. `{ "loseLife": 2, "who": "eachDestroyedController" }`

### Filters
- `"sharesNameWithItsControllersGraveyard": true`: the object has the same name as a card in the graveyard of its controller. The
  object itself doesn't count. `{ "types": ["creature"], "sharesNameWithItsControllersGraveyard": true }`

### Quantities and conditions
- `{ "count": filter, "controlledBy": "affected" }`: the permanents the affected player controls. With `"who": "everyone"`, each player
  gets their own count. `{ "lifeBecomes": { "count": { "types": ["creature"] }, "controlledBy": "affected" }, "who": "everyone" }`
- `"tributeNotPaid"` (condition): true while this permanent is on the battlefield and no tribute counters were put on it as it entered.
- `"revealedOrControlledAsCast"` (condition): see `"mayRevealFromHand"` above.

### Effects
- `{ "lookAtFaceDown": subject }`: the controller looks at the face-down creatures the subject matches that they don't control.
  `{ "spell": { "targets": ["creature"], "effects": [{ "lookAtFaceDown": "target" }] } }`
- `{ "blink": "self", "faceDown": true }`: exile this permanent, then return it to the battlefield face down, as a 2/2 with no name,
  text or mana cost. `{ "abilities": [{ "cost": "{1}", "effects": [{ "blink": "self", "faceDown": true }] }] }`
- `{ "toLibrary": "eachTarget", "bottom": true }` with several cards: cards that go to the same end of one library are ordered by their
  owner (rule 401.4). The first card chosen goes deepest. `{ "spell": { "targets": ["creature", "creature"], "effects": [{ "toLibrary": "eachTarget", "bottom": true }] } }`
- `{ "opponentsCantGainLifeThisTurn": true }`: your opponents can't gain life this turn. You can.
  `{ "spell": { "effects": [{ "opponentsCantGainLifeThisTurn": true }] } }`
- `{ "yourPermanentsUntargetableBySpells": spellFilter }`: this turn, permanents you control can't be targeted by spells your opponents
  control that match the spell filter. `{ "spell": { "effects": [{ "yourPermanentsUntargetableBySpells": { "colors": ["U", "B"] } }] } }`
- `"emblem"` with `"opponentsCantCastNoncreatureSpells": true`: the emblem stops your opponents from casting noncreature spells. The same
  key as an effect (without `"emblem"`) does it for this turn. `{ "spell": { "effects": [{ "emblem": "Silence emblem", "opponentsCantCastNoncreatureSpells": true, "emblemText": "Your opponents can't cast noncreature spells.", "abilities": [] }] } }`

### Costs and mana
- `"exileGraveyardCards:X"` in an activated ability's cost with no `{X}`: X is chosen when the ability is activated, as the number of
  cards to exile (rule 107.3a). "One or more" sets the minimum to 1. The effects can use X.
  `{ "abilities": [{ "cost": "{1}, exileGraveyardCards:X", "effects": [{ "counters": "X", "what": "self" }] }] }`
- `extraMana` with `"forMorph": true`: the mana may pay a morph cost, and a manifested creature's mana cost, to turn it face up.
  `"onlyFor": { "faceDown": true }` limits the option to face-down permanents. `{ "extraMana": [{ "types": "{C}", "onlyFor": { "faceDown": true }, "forMorph": true }] }`
- `"castExiledWithThis"` with `"anyOwner": true`: the controller of the permanent may cast the cards exiled with it, whoever owns them.
  With `"oneSpellPerTurn": true`, only one spell per turn may be cast from those cards. Lands don't count against it. The land
  permission needs `"play": true`. `{ "castExiledWithThis": { "filter": {}, "play": true, "anyOwner": true, "oneSpellPerTurn": true } }`

## Extra turns, mana costs and delayed attacks vocabulary

### Root keys
- `"playersSkipExtraTurns": true`: if a player would begin an extra turn, that player skips it. This is for every player, not only
  opponents (`"opponentsSkipExtraTurns"` is for opponents only). `{ "playersSkipExtraTurns": true }`
- `"exiledForExtraTurnInsteadOfGraveyard": true`: if this permanent would be put into a graveyard from the battlefield, it is exiled
  instead, and its controller takes an extra turn after this one. `{ "exiledForExtraTurnInsteadOfGraveyard": true }`
- `"untapDuringOthersUntapStepsEach": filter`: during each other player's untap step, untap each matching permanent you control.
  `{ "untapDuringOthersUntapStepsEach": { "types": ["creature"], "hasCounterKind": "gem" } }`
- `"equipCostsLessIfTargets": { "filter": filter, "less": N }`: this Equipment's equip ability costs {N} less if it targets a matching
  creature, whoever controls it. Before targets are chosen, any legal target that matches counts.
  `{ "equipCostsLessIfTargets": { "filter": { "subtype": "Dragon" }, "less": 2 } }`
- `"enchantedAttackOrBlockCost": N` (on an Aura): the enchanted creature can't attack or block unless its controller pays {N}. The
  cost adds to the creature's own `"attackOrBlockCost"`, if it has one. Attacks pay it with the other attack taxes, and blocks pay it
  as blocks are declared (see `"attackOrBlockCost"` above). `{ "enchantedAttackOrBlockCost": 2 }`

### Triggers
- `"exiledFromGraveyard"`: whenever one or more cards are put into exile from your graveyard. Use `"batched": true` and a filter of
  `{ "controller": "you" }`. Cards exiled together by delve, a cost or an exile-graveyard effect are one event. The quantity
  `"batchCount"` is how many cards it was. `{ "trigger": "exiledFromGraveyard", "batched": true, "filter": { "controller": "you" }, "effects": [{ "counters": "batchCount", "what": "self" }] }`
- `"youActivateThisOutlast"`: whenever you activate this creature's outlast ability. The outlast line itself is read from the keyword
  line (see Keywords and rules text). `{ "trigger": "youActivateThisOutlast", "effects": [{ "draw": 1 }] }`

### Filters
- `"ownedByOpponent": true`: the object is owned by an opponent of the source's controller. It is used in
  `"exiledInsteadOfGraveyard"`: `{ "exiledInsteadOfGraveyard": { "types": ["creature"], "token": false, "ownedByOpponent": true } }`
  exiles a nontoken creature an opponent owns when it would die, and a creature card an opponent owns that would go to a graveyard
  from anywhere else.
- `"hostOfSource": true`: the permanent the source is attached to. The source is an Aura or Equipment. It is used in
  `"abilityCostIncrease"` sources: `{ "sources": { "hostOfSource": true } }`.

### Effects
- `{ "exileReturnAttackingNextTurn": subject }`: exile the subject. On your next turn it returns under your control, tapped and
  attacking, at the beginning of the declare attackers step. A turn with no declare attackers step (its combat was skipped) doesn't
  count, and the return is lost. `{ "exileReturnAttackingNextTurn": "self" }`

### Costs and mana
- `"abilityCostIncrease"` with `"sources"` also taxes the "{T}: Add" mana abilities of the matching permanents (see
  `"abilityCostIncrease"` in the auras section above).
  The source isn't tapped for a payment that needs that mana. The player activates the ability as an action and pays the extra mana.
  Such an ability is listed only when the player can pay for it.

### Counter kinds
- `gem` is a counter kind (`"gem"` where the script takes a kind).

## Curses, transform bans, molds and wards vocabulary

These keys need content API 50 or later.

### Root keys
- `"doublesDamageToEnchantedPlayer": true` (on an Aura that enchants a player): damage dealt to the enchanted player is doubled.
  `{ "doublesDamageToEnchantedPlayer": true }`
- `"enchantedPlayerOneSpellPerTurn": true` (on an Aura that enchants a player): the enchanted player can cast only one spell each turn.
  `{ "enchantedPlayerOneSpellPerTurn": true }`
- `"chosenNameCantBeCast": true` with `"chooseOnEnter": "nonlandCardName"`: the nonland card name chosen as this enters can't be cast.
  This is for every player, not only opponents (`"opponentsCantCastChosenName"` is for opponents only).
  `{ "chooseOnEnter": "nonlandCardName", "chosenNameCantBeCast": true }`
- `"yourCreaturesEnterAsCopies": true`: creatures and tokens you control enter as a copy of this permanent. The entering creature's own
  "as this enters" and "enters with" abilities no longer apply. With several different such permanents, the player chooses one.
  `{ "yourCreaturesEnterAsCopies": true }`
- `"combatDamageToPlayersMillsInstead": filter`: combat damage that a matching creature would deal to a player is not dealt. That player
  mills that many cards instead. This is a replacement, not prevention. `{ "combatDamageToPlayersMillsInstead": { "types": ["creature"], "controller": "you" } }`
- `"doublesEquippedCombatDamage": true` (on Equipment): the equipped creature's combat damage is doubled.
- `"doublesCombatDamageToEquipped": true` (on Equipment): combat damage another creature deals to the equipped creature is doubled.
- `"preventsDamageToSelfRemovingCounter": true` (on a creature): damage dealt to it is prevented, and a +1/+1 counter is removed from it.
  Only one counter is removed per damage event, however many sources dealt the damage. If the damage can't be prevented, the counter is
  still removed (rule 615.12). `{ "preventsDamageToSelfRemovingCounter": true }`
- `"cantTransform": filter`: matching permanents you control can't transform while this permanent is on the battlefield.
  `{ "cantTransform": { "types": ["creature"] } }`
- `"additionalCost": { "exileGraveyard": "X" }`: as an additional cost, exile X cards from your graveyard. X is announced with the spell.

### Costs
- `"payExiledCardsCost"` with `"exileGraveyardCards:1:creature"`: exile a creature card from your graveyard and pay its mana cost. The card is
  chosen first. The mana to pay is the exiled card's own mana cost. The subject `"exiledForCost"` is that card.
  Both tokens go in the ability's cost, together.
- `"removeCounters:all:<kind>"`: remove all counters of that kind from this permanent. X is how many were removed.
  `"removeCounters:all:eyeball"`

### Triggers
- `"playerLoses"`: whenever a player loses the game.
- `"equippedBlockedByCreature"`: whenever a creature blocks the equipped creature. It triggers once for each blocking creature, and that
  creature is the triggered object. With `"filter"` (API 72), only the blocking creatures that match the filter trigger it.
- `"cardPutIntoAnyGraveyard"` honours `"fromZone"` and `"notFromZone"`.
- `"creatureDealsDamageToYou"` and `"equippedBlocksOrBlocked"` honour `"filter"`, which matches the other creature: the one that dealt the
  damage, or the one that blocked or was blocked by the equipped creature.
- `"equippedBlocksOrBlocked"` with `"batched": true` (API 64): "blocks or becomes blocked by one or more creatures", once. The creatures
  are the subject `"batch"`, e.g. `{ "choose": { "types": ["creature"] }, "among": "batch", "optional": true }` then
  `{ "exile": "chosen", "linked": true }` for "you may exile one of those creatures".
- At the beginning of the enchanted player's upkeep: `{ "trigger": "eachUpkeep", "when": "enchantedPlayersTurn" }`, with the subject
  `"activePlayer"` in its effects.

### Conditions
- `"triggeredPlayerIsEnchanted"`: the triggered player is the player the source Aura enchants.
- `"spellsCastLastTurn": N` is true when some player cast at least N spells last turn. Transform by last turn's spells:
  `"if": { "not": { "spellsCastLastTurn": 1 } }` and `"if": { "spellsCastLastTurn": 2 }`.

### Filters
- `"controlledByEnchantedPlayer": true`: controlled by the player the source Aura enchants.
- `"attachedToEnchantedPlayer": true`: attached to the player the source Aura enchants.
- `"attachedToYou": true`: attached to you (a player).
- `"notNamedLikeCursesOnEnchantedPlayer": true`: its name is not the name of a Curse attached to the enchanted player.
- `"sharesCreatureTypeWithHost": true`: shares a creature type with the permanent the source is attached to. That permanent itself is not
  matched (API 72).

### Subjects
- `"enchantedPlayer"` also works as last known information after the Aura has left the battlefield.

### Quantities
- `"exiledForCostPower"`: the total power of the cards exiled to pay the cost of this spell or ability.
- `"greatestManaValueMilled"`: the greatest mana value among the cards milled this way.
- `"revealedUntilThisWay"`: the number of cards revealed by `"millUntil"`.
- `{ "countersOnCreator": "<kind>" }`: only as a token's `"powerFrom"` or `"toughnessFrom"`. It counts the counters of that kind on the
  permanent that made the token, fixed to that permanent. It is 0 once that permanent is gone.

### Effects and options
- `"mill"` with `"fromBottom": true`: the bottom cards of the library go to the graveyard. It isn't milling: what changes or watches mills doesn't apply.
- `"returnRandomToHand"` with `"filter"`: returns that many random cards matching the filter to hand.
  `{ "returnRandomToHand": 1, "filter": { "types": ["creature"] } }`
- `"keepOneOfEachType"` with `"destroyRest": true`: the chooser keeps one of each kind (`"kinds"`, card types by default), and the
  rest are destroyed. `"nonlandOnly": true` leaves out lands. `"chooser"` names who chooses.
- `"exileFromHand"` with `"youMayPlay": true`: the cards exiled from the hand may be played by you.
- `"copySpell"` with `"eachOtherPlayer": true`: each other player copies the spell, in turn order. With `"optional": true`, each of them
  may decline.
- `"exileFromGraveyardChosen"` with `"count"`: exiles that many chosen cards from a graveyard.
  `{ "exileFromGraveyardChosen": { "types": ["creature"] }, "count": 2 }`
- `"revealTop"` with `"lookFirst": true` and `"revealAny": true`: the top card is looked at first. With `"revealAny"`, it is revealed
  whether or not it matches the filter.
- `"search"` with `"attachTo"` naming a player: for an Aura that enchants players, the found card is attached to that player.
  `"mayBattlefieldUntapped": true` beside `"mayBattlefieldIf"`: the card the player may put onto the battlefield enters untapped.
- `"copy"` and `"tokens"` with `"exileAtEndOfCombat": true`: the tokens made are exiled at end of combat.
- `"atNextEndStepAbout": "self"` in a `"dies"` trigger: the delayed ability at the next end step is about the card in the graveyard.
- `"pump"` with `"protectionFrom": filter`: until end of turn, the creature has protection from the objects that match the filter.
- `{ "shuffleSelfRevealNamed": "Name" }`: this creature's owner shuffles it into their library. If that player does, they reveal cards
  from the top until a card named Name is revealed. That card goes onto the battlefield, and the other revealed cards go to the graveyard.
- `{ "gainActivatedAbilitiesOf": subject }`: this permanent gains all activated abilities of that card until end of turn, mana abilities
  included.
- `{ "mayCastThisTurnWhenYouDo": "target", "effects": [ … ], "text": "…" }`: you may cast the target card from a graveyard this turn. When
  you cast it this turn, the effects happen. The delayed ability is about that object only.
- `{ "damagePlayerOrTheirPlaneswalker": 1, "who": subject }`: deals that damage to the player or to a planeswalker that player controls.
  It is not a target, and the effect's controller chooses which.
- `{ "youGainProtectionFromChosenColor": true }`: after a `"chooseColor"` effect, you gain protection from the chosen color until end of turn.
- `{ "wardYourSpellsAndCreaturesFromSpells": filter }`: until end of turn, your spells can't be countered by the spells that match the
  filter, and your creatures can't be the targets of them, whoever controls those spells.

### Keywords and rules text
- A flashback line with X in its cost, such as `"Flashback {X}{R}"`, is read.

### Counter kinds
- `slime` and `eyeball` are counter kinds (`"slime"`, `"eyeball"` where the script takes a kind).

## Rules flags, unattaching, levels and reveals vocabulary

These keys need content API 51 or later.

### Root keys
- Root `"rules"` flags, in effect while the permanent is on the battlefield with its abilities:
  - `"YourLifeTotalCantChange"`: your life total can't change. `{ "rules": ["YourLifeTotalCantChange"] }`
  - `"ChosenNameCantBeActivated"` with `"chooseOnEnter": "nonlandCardName"`: activated abilities of sources with the chosen name can't
    be activated. Mana abilities are included, in any zone. A split card counts under either of its names.
    `{ "chooseOnEnter": "nonlandCardName", "rules": ["ChosenNameCantBeActivated"] }`
  - `"OpponentsCantMakeYouSacrifice"`: spells and abilities your opponents control can't make you sacrifice permanents.
  - `"PreventsDamageToSelfForMinusCounters"` (on a creature): damage dealt to it is prevented, and it gets one -1/-1 counter for each
    point prevented.
  - `"DoublesDamageOfYourRedInstantsAndSorceries"`: a red instant or sorcery spell you control deals double damage.
- `"cantBeBlockedIfDefenderControls": filter` (on a creature): it can't be blocked as long as the defending player controls a
  permanent that matches the filter. `{ "cantBeBlockedIfDefenderControls": { "types": ["artifact"] } }`
- Ability `{ "spellsHaveRebound": filter, "text": "…" }`: spells that match the filter and that you control have rebound (rule 702.88),
  as if they had the keyword. `{ "spellsHaveRebound": { "types": ["instant", "sorcery"] }, "text": "…" }`

### Triggers
- `"permanentDealsDamageToYou"`: whenever a permanent deals damage to you. The triggered object is that permanent, as it last existed
  if it has left the battlefield.
- `"becomesUnattached"`: whenever this becomes unattached from a permanent, for any reason. That includes the attachment leaving the
  battlefield and moving to another permanent. The triggered object is the permanent it was attached to. To sacrifice that permanent
  only when you control it: `{ "if": { "triggered": { "controller": "you" } }, "then": [{ "sacrificeIt": "triggered" }] }` in the trigger's effects.
- `"blocksOrBecomesBlocked"`: whenever this creature blocks or becomes blocked. It triggers once per combat, however many creatures
  block it.
- `"youBecomeTargetOfSpell"`: whenever you become the target of a spell, anyone's. It triggers once for each spell, however many times
  that spell targets you.

### Conditions
- `"if": "defendingPlayerPoisoned"`: on a trigger about an attack, the defending player has one or more poison counters.
- `{ "triggeredControllerHadAnotherEnter": filter }`: the controller of the permanent the trigger is about had another permanent that
  matches the filter enter under their control this turn. Permanents that entered at the same time count. The filter's controller is
  not used.
  `{ "if": { "triggeredControllerHadAnotherEnter": { "types": ["land"] } } }`

### Filters
- `"sharesCardTypeWithExiledWithSource": true`: shares a card type with a face-up card exiled with the source.
- `"sharesNameWithAPermanent": true`: has the name of a permanent on the battlefield. The object itself doesn't count.
- `"countersAtLeast": { "kind": "level", "count": 3 }`: has that many counters of that kind or more.

### Quantities
- `"revealedForCostManaValue"`: the mana value of the card revealed from hand to pay the cost (see `"revealFromHand"` below).
- `"revealedForCostPower"` (API 72): the power of the card revealed from hand to pay the cost.
- `"lowestLifeTotal"`: the lowest life total among the players still in the game.

### Costs
- `"additionalCost": { "revealFromHand": filter }`, and the other extra costs: reveal a card from your hand that matches the filter.
  The source is never one of those cards. The player chooses the card. The cost can't be paid if no card matches.
  `{ "additionalCost": { "revealFromHand": { "types": ["creature"] } } }`

### Static abilities
- `"preventsFromEachSource": N` (in a `"static"`): if a source would deal damage to you or a creature you control, prevent N of that
  damage. Each such permanent prevents N from each source, so two of them prevent 2N in total.
  `{ "static": { "affects": "self", "preventsFromEachSource": 1 } }`

### Effects and options
- `{ "revealTopOf": subject }`: the subject reveals the top card of their library. The card stays there. Later effects of the same
  ability can use it as the card found. `{ "revealTopOf": "target" }`
- `{ "lookAtLibraryTop": 1, "of": subject }`: you look at the top cards of that library. Only you see them. `of` defaults to you.
  `{ "lookAtLibraryTop": 1, "of": "target" }`
- `{ "anyOpponentMay": "Question?", "effects": [ … ], "otherwise": [ … ] }`: each opponent, in turn order, is asked the question. The
  first one who says yes gets the `"effects"`. If no opponent says yes, the `"otherwise"` effects happen.
- `{ "cantBeBlockedThisTurn": filter }`: the matching creatures can't be blocked this turn. Creatures that arrive later this turn are
  affected too. `{ "cantBeBlockedThisTurn": { "types": ["creature"] } }`
- `{ "shuffleFromHand": N }`: you choose N cards from your hand (or all of them, if you have fewer) and shuffle them into your library.
  Then the library is shuffled.
- `{ "castFromOutsideFree": filter }`: you may cast the nonland cards you own outside the game that match the filter without paying
  their mana costs. You cast them one at a time, as this resolves, and you may stop at any time.
- `"preventDamage"` also takes `"fromChosenSource": true`: prevent all damage a source of your choice would deal (to you, with
  `"toYou": true`). The source is chosen as the effect resolves. `{ "preventDamage": true, "toYou": true, "fromChosenSource": true }`
- `"preventDamage"` with `"to": "you"` and `"next": N`: prevent the next N damage that would be dealt to you.
  `{ "preventDamage": true, "to": "you", "next": 3 }`
- `"discardChosen"` with `"shuffleInstead": true`: the chosen card is shuffled into that player's library instead of discarded.
- `"lookAtTopExileOneFaceDown"` with `"noPlay": true`: the card is only exiled with the source. It can't be played.
- `"searchDifferentNamesOpponentPicks"` with `"filter"`: only the cards that match the filter can be found.
- `{ "attacksSourceNextTurn": "target" }` with a player as the target: every creature that player controls attacks this planeswalker
  during their next turn, if able. Creatures that come under their control later that turn are affected too.
- `"sacrificeAllBut": 0` keeps no permanent, so the player isn't asked which to keep. The matching permanents are all sacrificed.

### Level up (leveler cards)
- The level up ability is an ordinary sorcery-speed activated ability that puts a level counter on the source. Its text starts with
  "Level up". This is not the Class `"levelUp"` key.
  `{ "cost": "{1}", "sorcery": true, "effects": [ { "counters": 1, "what": "self", "kind": "level" } ], "text": "Level up {1}" }`
- A level band is a static with `"while"` on the level counters. `"atMost"` is optional and sets the top of the band. The band's
  `"setPower"`, `"setToughness"`, `"keywords"` and `"grants"` apply while it holds.
  `{ "static": { "affects": "self", "while": { "counters": 2, "kind": "level", "atMost": 3 }, "setPower": 3, "setToughness": 3, "keywords": ["Flying"] } }`
- A band that changes other permanents is a separate static with the same `"while"`:
  `{ "static": { "affects": "creatures:you", "other": true, "subtype": "Merfolk", "while": { "counters": 4, "kind": "level" }, "pump": [1, 1] } }`

### Counter kinds
- `awakening` and `level` are counter kinds (`"awakening"`, `"level"` where the script takes a kind).

## Party, kicker, life cost and enter counter vocabulary

These keys need content API 52 or later.

### Root keys
- `"alsoSubtypes": ["Cleric", "Rogue"]`: the card is also those creature types, in every zone. They are added to the subtypes its type line gives.
- `"opponentsNonbasicLandsEnterTapped": true`: while this permanent is on the battlefield, nonbasic lands your opponents control enter tapped.
- `"rules": ["NoLifeOrNonlandSacrificeForCosts"]`: while this permanent is on the battlefield, players can't pay life or sacrifice nonland
  permanents to cast spells or activate abilities. A cost paid as an effect resolves is still allowed.
- `"entersWithCounters"` can be a quantity, such as `"manaSpentToCast"`. `"entersWithCountersIf"` also conditions that worked-out count:
  `{ "entersWithCounters": "manaSpentToCast", "entersWithCountersIf": "alternativeCostPaid" }`
- `"awaken": cost` with `"awakened": { spell }`: an alternative cost. When it is paid, the `"awakened"` form of the spell is used. Its
  effects, such as putting counters on a land you control, are written in that form. It works like `"cleave"` with `"cleaved"`, so the
  two keys share one path. The keywords Awaken and For Mirrodin! are accepted by the card factory; the script gives their abilities.

### Quantities
- `"convokedCount"`: the number of creatures that convoked this spell or permanent, whatever became of them.
- `"partySize"`: the number of your creatures that fill the party roles (a Cleric, a Rogue, a Warrior and a Wizard, rule 700.8). Each
  creature fills one role. A changeling can fill any role.
- `"highestLifeTotal"`: the highest life total among the players still in the game.
- `"plusOneCountersPutOnYourCreaturesThisTurn"`: the +1/+1 counters you put this turn on creatures that were under your control then.
- `"manaSpentToCast"`: the mana spent to cast this card. It is the source's own mana, so it can be used for `"entersWithCounters"`.

### Filters
- `"hasKicker": true`: the card has a kicker or multikicker cost.
- `"blockedThisTurn": true`: the creature blocked a creature this turn.
- `"controllerGraveyardAtLeast": N`: the object's controller has N or more cards in their graveyard.
- `"maxPowerFrom"` works in target filters too.

### Conditions
- `"plusOneCounterPutOnYourPermanentThisTurn"`: a +1/+1 counter was put on a permanent you control this turn.
- `{ "opponentControlsNone": filter }`: some opponent controls no permanent that matches the filter ("if an opponent controls no
  basic lands").

### Subjects
- `"playersAttackedBySelfThisTurn"`: each player this creature attacked this turn. Attacks on planeswalkers don't count.

### Triggers
- `"creatureCombatDamageToPlaneswalker"`: whenever a creature that matches the filter deals combat damage to a planeswalker. The
  triggered object is the planeswalker.
- `"permanentBecomesTargetOfOpponentSpell"`: whenever a spell an opponent controls targets a permanent that matches the filter. The
  triggered object is that permanent, and the triggered player is the caster.
- `"creatureAttacksUnblocked"`: whenever a creature that matches the filter attacks and isn't blocked.
- `"countersPlaced"` with `"fromGraveyard": true`: the ability works from the graveyard, so it watches counters placed while its card is there.

### Targets
- `"targetRule": "differentManaValues"`: the targets have different mana values.

### Effects and options
- `"additionalLand"` takes a quantity: `{ "additionalLand": 2 }`. `true` still means one.
- `{ "yourLandsEnterTappedThisTurn": true }`: lands you control enter tapped this turn.
- `{ "unattachFromYourCreature": "Question?", "effects": [ … ] }`: you may choose an Equipment, whoever controls it, attached to a
  creature you control (the text is the prompt). It is unattached, then the effects happen, with that creature "found". Choosing none does nothing.
- `{ "handToBottom": "any" }`: you put any number of cards from your hand on the bottom of your library. `"putIntoLibraryThisWay"` counts them.
  `{ "handToBottom": "all" }` (API 61): the whole hand goes to the bottom of your library, in any order. `"putIntoLibraryThisWay"` counts them.
  Any other text in place of a number or `"any"` / `"all"` is an error.
- `"outsideCardToHand"` with `"filter"`: the card from outside the game must match the filter. It is revealed.
- `"opponentChoosesFromYourGraveyard"` with `"chooseOnly": true`: the chosen card stays in the graveyard and is "found".
- `"copyNextInstantOrSorcery"` with `"maxManaValue": N`: only spells with mana value N or less are copied.
- `"cantActivateThisTurn"` with `"untilYourNextTurn": true`: the restriction lasts until your next turn. With `"permanent": true`, it
  lasts for as long as the subject is on the battlefield.
- `"draw"` with `"reveal": true`: the cards drawn are revealed and "found".
- `"lookAtTop"` with `"enterCountersIf": { "count": 3, "kind": "counter kind", "if": filter }`: a card you put onto the battlefield
  from the top that matches the filter enters with that many counters of that kind.
- `"copy"` with `"setLoyalty": N`: the copy has loyalty N.
- `"exileTopPlayable"` with `"linked": true`: the exiled cards are linked to the source, so they are exiled with it.
- `"preventDamage": "toPlayers"`: the turn-long prevention covers only damage dealt to players.
- `"putFromHand"` with `"faceDownAs": token spec`: the card enters the battlefield face down, with the characteristics the token spec
  gives.
- `{ "mayCastFromGraveyardOf": subject, "filter": f, "anyColorMana": true }`: you may cast one spell matching the filter from that
  player's graveyard this turn. Mana of any type may be spent on it.

### Static keys
- `"losesLandTypes": true`: the affected lands lose their land types.
- `"grantsManaLifeCost": N` with `"grantsMana"`: the granted mana costs N life to produce.

### Spells and mana
- `"kicked"` works in a `"spellCost"` filter (with `"firstOfTurn"`, the first kicked spell of the turn) and in a mana ability's `"onlyFor"` filter.
- `"castFromGraveyardThisTurn": "self"` works for a card's own graveyard ability.

## Madness, emerge and targeting-cost vocabulary

These keys need content API 53 or later.

### Root keys
- `"offBattlefieldMadness": filter`: each card you own that matches the filter and isn't on the battlefield has madness when you
  discard it from your hand. Its madness cost is its mana cost.
- `"doublesDamageToYou": true`: if a source would deal damage to you, it deals double that damage to you instead.
- `"doublesDamageToSelf": true`: if a source would deal damage to this permanent, it deals double that damage instead. It works
  while the permanent is on the battlefield.
- `"opponentsCantCastManaValueAtMost": N`: your opponents can't cast spells with mana value N or less while this permanent is on the
  battlefield. A spell with {X} is checked with the X it is cast for.
- `"opponentsCantCastEvenManaValues": true` (API 72): your opponents can't cast spells with an even mana value (zero included) while this
  permanent is on the battlefield.

### Mana options
- `"colorsAmongGraveyard": true` (in an `"extraMana"` option): the option makes one mana of a color of a card in its controller's
  graveyard, chosen when the mana is made.
- `"eachPlayerLosesLife": N` (in an `"extraMana"` option): each player loses N life when the ability is activated.

### Spell costs
- `"opponentsSpellsTargetingThis": true` in a `"spellCost"`: the reduction is for your opponents' spells that target this permanent.
  Before targets are chosen, it applies when this permanent is a legal target.
- `"ifTargetsEnchantedPlayer": true` in a `"spellCost"`: the reduction is for your spells that target the player this Aura enchants.

### Conditions
- `"madnessCostPaid"`: "if this spell's madness cost was paid" (rule 702.35). True for a spell cast for its madness cost.
- `"attachedDealtNoCombatDamageToCreatureThisTurn"`: the permanent this is attached to hasn't dealt combat damage to a creature this
  turn. It is the permanent it is attached to now.
- `{ "eachPlayerLifeAtMost": N }`: each player has N life or less.

### Quantities
- `"allHandSizes"`: the total number of cards in all players' hands.
- `{ "either": [a, b], "if": condition }`: `a` while the condition holds, `b` otherwise. Both are quantities.

### Subjects
- `{ "playersWithLife": N }`: each player with exactly N life.
- `"opponentsWhoDiscardedSharingType"`: each opponent who discarded, this way, a card that shares a card type with a card you discarded.
- `"chosenPlayer"` after `"anyOpponentMay"`: the opponent who said yes.

### Triggers
- `"dealsDamageToCreatures"`: whenever this deals damage to one or more creatures. It is one trigger for the damage event, however
  many creatures it hit.
- `"opponentSourceDamagesYouOrYours"`: whenever a source an opponent controls deals damage to you or a permanent you control. It fires
  once for each player or permanent hurt. The triggered player is the source's controller.
- `"sacrificedForEmerge"`: when you sacrifice this creature while casting a spell with emerge. It looks back at the creature it was
  (rule 603.10a).
- `"targetedBySpell": filter` on a "becomes the target" trigger: the trigger happens only when a spell, not an ability, targets the
  permanent, and the spell matches the filter. Example: `{ "types": ["instant", "sorcery"] }`.
- A `"playerDiscards"` trigger honours its `"filter"`: it fires only for a card that matches it.

### Filters
- `"sameNameAsTriggered": true`: with the same name as the object the ability triggered about (as it was then, if it has moved since).

### Static keys
- `"mustBeBlockedBy": filter` in a `"static"`: the affected creatures must be blocked by a creature that matches the filter, if able
  (rule 509.1c). Each affected creature needs one matching blocker.

### Keywords
- `Can block an additional seven creatures each combat`: the creature can block seven more attackers each combat.
- `Can't transform`: the permanent can't transform (rule 701.27).

### Effects and options
- `"sacrifice"` with `"and"` (a filter): the player sacrifices one permanent that matches `"filter"` and one that matches `"and"`, if
  able. A permanent of both kinds can be only one of them. The count isn't used.
- `"discardChosen"` with `"and"` (a filter): if the player has another card in hand that matches the filter, you choose one more card
  for them to discard.
- `"piles"` takes a quantity, worked out as the piles are made: `{ "piles": quantity }`. `"separator"` (a subject) names the player who
  separates the piles with `"opponentSeparates"`. Without it, an opponent you choose separates them.
- `"search"` with `"oneToHandRestToGraveyard": true`: when more than one card is found, one goes to hand and the rest go to the graveyard.
- `"controlPlayerNextTurn"` with `"thenExtraTurn": true`: after the turn you control, that player takes an extra turn.
- `"atYourNextMainPhase"` with `"thisTurn": true` (in the same effect as `"atYourNextMainPhase"`): the effect does nothing unless the
  next main phase is in this turn.
- `"castFromHandFree"` with `"manaValue"` (a quantity): the spell must have exactly that mana value. `"maxManaValue"` means at most.
- `"reanimate"` with `"attachTo"` naming a player: an Aura returned this way is attached to that player. If the Aura may not enchant
  that player, it stays where it is.
- `"becomeCopy"` with `"target": "self"`: the copy is of the source as it last existed on the battlefield, if it has left.
- `"ownersMayCastLinkedFree": true`: the owner of each card exiled with this permanent may cast it without paying its mana cost.
- `"noteStats": subject`: remembers the subject's power and toughness as they are now. `{ "power": "found" }` and
  `{ "toughness": "found" }` read them later.
- `"tokenPower"` and `"tokenToughness"` (quantities) in a token effect: the token's stats, worked out as it is created.
- `"namesakesOfExiled": subject`: the cards with the same name as the card exiled by the earlier effect, taken from that player's
  graveyard, hand and library.
- A `"discard"` by several players (a `"who"` naming more than one, not random and without `"otherwiseLoseLife"`): each player chooses
  in turn order without revealing, then all the chosen cards are discarded at the same time.

## Boast, foretell and snow vocabulary

These keys need content API 54 or later.

### Ability keys
- `"boast": true` in an activated ability: a boast ability (rule 702.142). It can be activated only if the creature attacked this
  turn, and only once each turn. On its controller's own turn it can be activated twice when that player controls a permanent with
  `"yourCreaturesBoastTwice"`.
- `"boastOnly": true` in an `"abilityCost"` reduction: the reduction applies only to boast abilities.

### Card-wide keys
- `"yourCreaturesBoastTwice": true`: your creatures can boast twice during each of your turns, not once.
- `"foretellReduction": N`: foretelling a card from your hand costs {N} less. The reductions of all your permanents add up.
- `"foretellOnAnyTurn": true`: you can foretell cards from your hand on any player's turn.
- `"handCardsHaveForetell": N`: each nonland card in your hand without foretell has foretell. Its foretell cost is its mana cost less
  {N}. A card with no mana cost gets no foretell. `0` does nothing.
- `"firstForetellEachTurnFree": true`: the first card you foretell each turn costs {0} to foretell.
- `"doublesDamageOf": filter`: if a source you control that matches the filter would deal damage to a permanent or player, it deals
  double that damage instead.
- `"halvesCountersOpponentsPut": true`: when an opponent would put counters on a permanent or player, they put half that many of each
  kind instead, rounded down.
- `"nonlandPermanentCardsInGraveyardsAndLibrariesCantEnter": true`: nonland permanent cards in graveyards and libraries can't enter the
  battlefield.
- `"opponentsPermanentsEnterTapped": filter`: permanents your opponents control that match the filter enter tapped.
- `"preventsFromEachOpponentSource": N`: if a source an opponent controls would deal damage to you or a permanent you control, N of
  that damage is prevented.
- `"opponentsNontokenCreaturesExiledWithCounter": kind`: if a nontoken creature an opponent controls would die, it is exiled with a
  counter of that kind instead.
- `"castOpponentsExiledWithCounterSnow": kind`: you may cast spells from among cards in exile that your opponents own and that have a
  counter of that kind. You may spend mana from snow sources as though it were mana of any color to cast them.
- `"spellsAlternativeCost": { "spells": filter, "cost": "{...}" }`: you may pay the cost instead of the mana cost for spells you cast
  that match the filter.
- `"graveyardAlternativeCost"` with `"graveyardAlternativeCostIf": condition`: the graveyard alternative cost can be used only while the
  condition holds.
- `"graveyardAlternativeCostExile": true`: a spell cast for the graveyard alternative cost is exiled instead of going to a graveyard.
- `"entersAsCopySnow": true`: as this card enters as a copy of another permanent, it is snow in addition to its other types.
- `"entersAsCopyCreatureCounters": N`: if the copy is a creature, it enters with N more +1/+1 counters.
- `"entersAsCopyCreatureKeywords": [keywords]`: if the copy is a creature, it also has these keywords.
- `"entersEmblem": { "emblem": name, "emblemText": text }`: as this enters, you get an emblem with that name and text. It lets you
  play the cards exiled with this permanent and spend mana of any color to cast them. It keeps working after this permanent is gone,
  for the cards exiled with it.

### Triggers
- `"youActivateBoast"`: whenever you activate a boast ability.
- `"youForetell"`: whenever you foretell a card. Only the foretell special action from hand counts. A card that an effect makes
  foretold (`"foretellFromHand"`) doesn't.
- `"excessDamage"`: whenever a permanent is dealt excess damage (damage beyond what it could take: lethal damage for a creature,
  loyalty for a planeswalker). It fires once for each permanent in a damage event, for combat and noncombat damage alike. The amount
  is the excess. `"excessNoncombatDamage"` covers planeswalkers too.
- `"youExileFromHandOrBattlefield"`: whenever you exile cards from your hand or the battlefield. With `"batched": true` it is one
  trigger for the whole batch, and `"batchCount"` is the number of cards in it.
- `"upkeep"` with `"fromGraveyard": true`: the triggered ability works while its card is in a graveyard.

### Filters
- `"hasForetell": true`: the object has foretell, printed or granted.
- `"snowManaOfItsColorsSpent": true`: snow mana was spent to cast the object, and at least one of that mana is one of the object's
  colors.
- `"damagedThisTurnByYourPermanentOrSpell": filter`: the object was dealt damage this turn by a permanent or spell you control that
  matches the filter.
- `"attachedToThis": true`: the object is attached to the permanent this ability is on.

### Quantities
- `"snowManaSpent"`: the number of snow mana spent to cast the source.
- `"foretoldInExile"`: the number of foretold cards in your exile.
- `"batchCount"`: the number of cards in the batch of a `"batched"` trigger.
- `{ "opponentsWithFewer": measure }`: the number of opponents with less of the measure than you. The measures are the ones of
  `"opponentsWithMore"`, for example `"creatures"`.

### Conditions
- `{ "castNth": N }`: the source is the Nth spell cast this turn.
- `{ "sourceWas": filter }` (an object): the source matched the filter as it last was (last known information).

### Subjects
- `"otherPlayers"`: each player except you.

### Static keys
- `"addSnow": true` in a `"static"`: the affected permanents are snow in addition to their other types.

### Mana options
- `"forForetell": true` in an `"extraMana"` option, or with `"onlyFor"` in an `"addMana"` effect: the mana can be spent only to pay
  foretell costs.
- Mana from snow sources is snow mana. So is mana from `"addMana"`, `"addManaUntilEndOfTurn"` and extra land mana when the source is snow.
- A suggested payment uses snow sources first when the spell counts the snow mana spent on it: its rules text has "{S} spent" or
  "{S} was spent", or it is a creature that has a trigger with a `"snowManaOfItsColorsSpent"` filter. The player can still choose the
  payment.

### Effects: foretell
- `"foretellFromHand": N`: exile a card from your hand face down, and it becomes foretold. Its foretell cost is its mana cost less {N}.
  You choose the card when there is more than one.

### Effects: exile and return
- `"castFreeFromHandGraveyardOrExile": filter`: you may cast one card that matches the filter from your hand, your graveyard or your
  exile without paying its mana cost.
- `"exileSelfGaining"`: an object with `"trigger"`, `"filter"` (optional), `"effects"` and `"text"`. It exiles this permanent, and the
  triggered ability it gives works while the card stays that object in exile.
- `"counterOnExiledSelfOrReturn": "question text"` with `"kind"`: you may put a counter of that kind on the card in exile. If you don't,
  it returns to the battlefield with that many +1/+1 counters, and you draw that many cards.
- `"exileAnyNumberUntilLeaves": filter`: you may exile any number of your permanents that match the filter until this leaves the
  battlefield.
- `"eachOpponentRevealsExileUntilLeaves": filter`: each opponent reveals their hand, and for each one you exile a matching card they
  revealed until this leaves the battlefield.
- `"exileDyingPermanentsAndReturn": true`: this turn, permanents you control that would go to a graveyard from the battlefield are
  exiled instead. They return to the battlefield under their owner's control at the beginning of the next end step.
- `"returnSelfAsAura": { "enchant": target, "abilities": [abilities] }`: return this card from the graveyard to the battlefield as an
  Aura. It keeps its own abilities and gets the given ones, with the enchant target.
- `"millThenCastDifferentNamed": subject` with `"upTo": N`: choose 1 to N at random, and that player mills that many. Then they exile
  cards from the top until they exile a nonland card with a different name than the spell targeted (the spell is the first target).
  They may cast that card without paying its mana cost. The exiled cards go to the bottom in random order.

### Effects: copies and entering
- `"nextEnteringAreCopiesOf": subject`: the next creatures or planeswalkers that enter this turn enter as copies of the chosen one.
  Each waiting effect is used by what enters at the same time as it.
- `"copyChosenWithDifferentNames": filter`: choose any number of your permanents that match the filter, with different names. Create a
  token copy of each.
- `"equipmentOntoCreated": true`: for each token this created, you may attach an Equipment you control to it.
- `"chooseCardType": true`: choose a card type. It is kept as the source's chosen type (filter `"chosenCardType"`).

### Effects: other
- `"redirectYourCreaturesDamageTo": subject` (for example `"chosen"`): until your next turn, all damage that would be dealt to
  creatures you control is dealt to that creature instead.
- `"addManaOfTwoColors": N` with `"onlyFor": filter`: add N mana of one color and N of another color you choose. Spend it only to cast
  spells that match the filter.
- `"shuffleChosenFromEachGraveyard": N`: choose N cards in each graveyard. Their owners shuffle them into their libraries.
- `"lookAtTopMayGraveyard": subject`: look at the top card of each player's library. You may put it into its owner's graveyard.
- `"drawUpToLargestHand": true`: each player with fewer cards in hand than the player with the most draws the difference.

### Effects and options: small keys
- `"search"` with `"sharesCreatureTypeWithSacrificed": true`: the cards found must share a creature type with the creature you sacrificed.
  Nothing is searched if no creature was sacrificed.
- `"searchDifferentNamesOpponentPicks"` with `"exactly": true`: the cards are taken only when the full number is found. The opponent
  picks them. With `"chosenToHand": true`, the cards the opponent picks go to hand and the rest to the graveyard. Otherwise the
  reverse.
- `"outsideCardToHand"` with `"toLibraryTop": true`: the card from outside the game goes to the top of your library, not your hand.
- `"copy"` (a token copy) with `"enterCounters": N`: the token enters with N +1/+1 counters.
- `"becomeCopy"` with `"required": true`: you must choose the card the source becomes a copy of, if there are choices. A card that has
  just left the battlefield is copied as it last existed there.
- `"playExiledWithThisThisTurn"` with `"filter"`: only the exiled cards that match the filter can be played. With `"oneSpell": true`, you
  may cast only one spell that way.
- `"castFromGraveyardThisTurn"` with `"entersTapped": true`: a card played this way enters tapped.
- `"exileTopPlayable"` with `"landsOnly": true`: the cards exiled this way can be played only if they are lands.
- `"whenDealsCombatDamageThisTurn"` with `"anyDamage": true`: the trigger is any damage that creature deals this turn, not only combat
  damage to a player.
- `"targetRule"` between two targets: the first target offered is only one that leaves a legal second target.
- Counter kinds `night`, `voyage` and `ghostform` (as `"kind"` values).

## Adamant, spell limits and quiet deaths vocabulary

These keys need content API 55 or later.

### Card-wide keys
- `"dyingCreaturesDontTrigger": true`: while this is on the battlefield, creatures dying don't cause abilities to trigger. A creature
  that dies at the same time as this one, and this creature itself, don't cause abilities to trigger either. It works like
  `"enteringCreaturesDontTrigger"`.
- `"preventsDamageToSelfWhileCountered": true`: if damage would be dealt to this creature while it has a +1/+1 counter on it, prevent
  that damage and remove a +1/+1 counter from it. Damage from several sources at the same time removes only one counter.
- `"youCastOnlyDuringYourTurn": true`: while this is on the battlefield, you can cast spells only during your turn.
- `"yourSpellsPerTurnLimit": N`: while this is on the battlefield, you can cast no more than N spells each turn. Spells cast before
  this entered count.
- `"playersHaveNoMaximumHandSize": true`: while this is on the battlefield, players have no maximum hand size.
- `"cantAttackUnlessDefenderGraveyard": N`: this creature can't attack unless the defending player has N or more cards in their
  graveyard.

### Conditions
- `{ "sameColorSpent": N }`: at least N mana of one color was spent to cast it. Colorless mana isn't a color. Use `"spentToCast"` for
  specific mana symbols.

### Effects: exile and cast
- `{ "exileChosenFromHandOrGraveyard": subject, "filter": filter }`: the subject (for example `"target"`) reveals their hand. You choose
  a card from their hand or graveyard that matches the filter (any card when there is no filter) and exile it. A controller in the
  filter is ignored. You may cast that card for as long as it stays exiled, and you may spend mana as though it were mana of any
  color. If no card matches, nothing happens.

### Effects: spell limits
- `{ "onlyMoreSpellsThisTurn": N }`: you can cast only N more spells this turn, counting the spells you cast this turn so far. If a
  lower limit was set earlier this turn, the lower one applies.
- `{ "spellsForbiddenUntilEndOfYourNextTurn": filter }`: players can't cast spells that match the filter until the end of your next
  turn.

### Effects: adapt and attack tax
- `{ "nextAdaptAsWithoutCounters": subject }`: the next time that creature adapts this turn, it adapts as though it had no +1/+1
  counters on it. Only creatures on the battlefield are affected.
- `"planeswalkersToo": true` next to `"attackTaxUntilYourNextTurn"`: the tax also applies to attacks on planeswalkers you control.

### Triggers
- `"yourSourceDealsDamageToPlayer"`: whenever a source you control deals damage to a player. The filter matches the source, not the
  player. The source is the trigger's subject.

### Filters
- `"isSpell": true`: the object is a spell on the stack, not a card or permanent.
- `"asAdventure": true`: the object is a spell cast as its Adventure.

### Quantities
- `"cardTypesAmongPermanentsAndGraveyard"` (string): card types among permanents you control and cards in your graveyard.
- Graveyard quantity with `"of": "attachedController"`: the graveyard of the controller of the permanent the source is attached to.

### Subjects
- `"attachedController"`: the controller of the permanent the source is attached to. It is also a value for `"of"` in a graveyard
  quantity.

### Counter kinds
- `knowledge` (as a `"kind"` value).

### Changed keys
- In an extra cost, a `"tap"` part without `"tapCount"` taps one permanent.
- `{ "copySpell": "self" }` also works in a `"castThis"` trigger while the spell is on the stack.
- `"batchCount"` counts every object of the event, also those that have left since.

## Almanac vocabulary

These keys need content API 56 or later. Keys marked "(API 57)" need content API 57 or later, keys marked "(API 58)" need content API 58 or later, keys marked "(API 59)" need content API 59 or later, keys marked "(API 60)" need content API 60 or later, and keys marked "(API 61)" need content API 61 or later.

### Effects: names, reveals and control
- `{ "eachNamesThenRevealsTop": subject }`: each player in the subject names a card name. Then each of them reveals the top card of
  their library. A revealed card with the name that player chose goes to their hand. Any other card goes to the bottom of the library.
- `{ "revealRandomPutLandOrCastFree": subject }`: each player in the subject reveals a random card from their hand. A land goes onto
  the battlefield under their control. Any other card is cast without paying its mana cost, if able. An empty hand does nothing.
- `{ "scrambleControl": filter }`: for each permanent that matches the filter, a player is chosen at random. Each player gains control
  of the permanents they were chosen for, and those permanents are untapped.
- `{ "searchNamesakesOfYours": filter, "card": filter }`: for each permanent you control that matches the first filter, you may search
  your library for a card matching the `"card"` filter with the same name as that permanent. The cards found go onto the battlefield,
  then the library is shuffled.
- `{ "searchOneOfEach": [ filter, filter ], "to": "hand", "reveal": true }`: search your library for up to one card matching each
  filter. The cards found go to the zone named by `"to"`, then the library is shuffled. `"reveal"` reveals them.
- `{ "copyOneExiledThisWay": filter, "times": N }`: choose a card matching the filter that was exiled this way, and copy it N times
  (`"times"` defaults to 1). You may cast the copies without paying their mana costs.
- `{ "guessHandCardManaValue": subject, "greaterThan": N }`: you choose a card in your hand. The subject guesses whether its mana value
  is greater than N. If the guess is wrong, you may cast the card without paying its mana cost.
- `{ "nameThenRevealUntil": true }` (API 57): you name a card. Reveal cards from the top of your library until you reveal the named
  card. That card goes to your hand, and the other revealed cards are exiled. You lose 1 life for each card exiled this way.
- `{ "searchHandOrLibrary": filter, "to": "battlefield", "attachTo": subject }` (API 57): the search offers only Auras that can enchant
  the subject. The Aura enters attached to it.
- `"become"` with `"setChosenColor": true` (API 57): the subject becomes the color chosen by an earlier `"chooseColor"` effect.
- `{ "rememberPlayer": subject }` (API 60): the first player the subject matches becomes the source's chosen player, so `"chosenPlayer"`
  in its later abilities means that player. It does nothing when the source isn't on the battlefield.
- `{ "revealLibraryOpponentChooses": [ filter, filter ] }` (API 61): reveal your library. An opponent you choose picks one card for each
  filter that has a match, and those cards go to your hand. The library isn't shuffled; a `"shuffle"` effect is a separate effect.

### Effects: combat, casting and damage
- `{ "skipNextCombatPhase": subject }`: each player in the subject skips their next combat phase.
- `{ "cantBeRegeneratedThisTurn": subject }`: the subject can't be regenerated this turn.
- `{ "youChooseBlocksThisCombat": true }`: you choose which creatures block this combat and how they block. Unlike
  `"opponentsBlockThisTurnYouChoose"`, nothing has to block.
- `{ "nextSpellFlash": filter }`: the next spell you cast this turn that matches the filter can be cast as though it had flash.
- `"castCopy"` with `"must": true`: the copy is cast if able. It is not a choice.
- `"cantActivateThisTurn"` with `"permanent": true`: the activated abilities of the subject can't be activated for as long as it is on
  the battlefield. There is no duration.
- `"castFromHandOfFree"` with `"revealed": filter`: the subject's hand is revealed. You may cast only the cards matching the filter from
  among those cards.
- `"mayPayX"` with `"plus": "{R}"`: "pay {X}{R}". The `"plus"` mana is paid besides X, once.
- `"preventDamage"` with `"to"` naming a player target and no `"next"`: all damage that would be dealt to that player this turn is
  prevented. With `"next": N`, the prevention is the next N damage. `"whenPrevented"` works with `"next"`:
  `{ "preventDamage": true, "to": "target", "next": 2, "whenPrevented": [ effects ] }`.
- `"preventDamage"` with `"fromChosenSource": true` and `"sources": filter` (API 57): the source is chosen among the sources that match
  the filter. Only matching sources are offered. `{ "chosenColor": true }` offers the sources of the color chosen by an earlier
  `"chooseColor"` effect.
- `{ "anyPlayerMayTakeDamage": N, "ifNoOne": [ effects ] }` (API 60): each player, in turn order from the active player, is asked
  whether the source deals N damage to them. The first who accepts takes it, and the others aren't asked. A player who accepts counts
  even if the damage is prevented. The `"ifNoOne"` effects run only when no one accepts.
- `{ "redirectDamageFromThisTurn": subject, "to": subject }` (API 60): all damage that would be dealt to each permanent the first
  subject matches is dealt to the permanent the second subject matches instead, this turn. `"to"` defaults to `"target"`. The receiver
  is the first matching permanent on the battlefield, and it takes the damage only while it is a creature.
- `"pump"` with `"permanent": true`: the change has no duration. It is not until end of turn.
- `"nextCreatureSpell"` with `"uncounterable": true`: that spell can't be countered. It can be combined with `"flash"` and `"counters"`.

### Effects: lands and counters
- `{ "makeUncounterable": "target" }` (API 58): the spells that the subject matches, while they are on the stack, can't be countered.
- `{ "destroyLandOfEachBasicType": true }` (API 58): for each basic land type (Plains, Island, Swamp, Mountain, Forest) that a permanent
  on the battlefield has, the controller chooses one of those permanents. One permanent may be chosen for several types. A type with
  a single permanent takes it without a choice. The chosen permanents are destroyed together.
- `{ "counter": "target", "topOrBottomIfCountered": true }` (API 58): a countered spell goes to the top or the bottom of its owner's
  library, as the caster chooses, instead of its graveyard. A spell cast with flashback is still exiled.
- `{ "sacrificeEachUnlessPaysLife": filter, "life": quantity }` (API 59): for each permanent that matches the filter, its controller
  sacrifices it unless they pay that much life. Each player, in turn order, chooses which of their permanents to pay for, and a player
  can't pay for more than their life allows. Then all the life is paid, and the permanents not paid for are sacrificed at the same time.
- `{ "sacrificeUnlessPaysManaCost": subject, "reducedBy": N }` (API 60): for each permanent the subject matches that the ability's
  controller controls, the controller may pay its mana cost reduced by N (`"reducedBy"` defaults to 0, and X is 0). Otherwise it is
  sacrificed. A permanent with no mana cost can't be paid for, so it is sacrificed.

### Effects: put and exiled cards
- `{ "putFromHand": filter, "ifYouDo": [ effects ] }` (API 59): the effects run if a card was put onto the battlefield this way. A
  `{ "repeatProcess": true }` effect inside the list repeats the process from the start.
- `{ "fromOutsideToHand": filter }` (API 60): you may put a matching card you own from outside the game into your hand. Unlike
  `"fromOutsideOrExileToHand"`, cards in exile aren't offered.
- `"totalManaValueAtMost": N` in a `"search"` effect (API 60): the cards found have total mana value N or less. The player chooses one
  card at a time, and only cards within what is left of the total are offered. The search ends when no card fits or the player chooses
  none. Use `"count": 100` for any number.
- `"exileTopPlayable"` with `"castFilter": filter` (API 59): only spells matching the filter can be cast from among the exiled cards. The
  filter is checked on the face being cast.
- `"exileTopPlayable"` with `"playableIf": filter` (API 59): only the exiled cards that match the filter get the permission, as in "if it's
  red, you may cast it".

### Quantities
- `"startingLife"`: the starting life total of the game.
- `"opponentsOwnedInExile"`: the number of cards in exile that opponents own.
- `"damageDealtThisWay"`: the damage this spell or ability has dealt so far.
- `"toughnessExiledWithSource"`: the total toughness of the cards exiled with the source.
- `"discardedPower"` (API 58): the total power of the cards discarded this way.
- `{ "power": subject }` (API 58): the subject is `"self"`, `"target"` (or `"target2"` and so on), `"attached"` or `"triggered"`. Any other
  subject is a script error.

### Conditions
- `"youLostLifeLastTurn"` and `"opponentLostLifeLastTurn"`: you, or an opponent, lost life on the previous turn (the turn before this one,
  whoever's it was).
- `"controlEachGreatestPower"`: you control each creature on the battlefield with the greatest power. It is false with no creatures.
- `{ "youDealtDamage": N }` (API 59): you were dealt at least N damage this turn. Compare `{ "opponentDealtDamage": N }`.
- `"controlledSinceTurnStart"` (API 60): the source has been under its controller's control since the turn began. Its negation,
  `{ "not": "controlledSinceTurnStart" }`, is "came under your control this turn".

### Triggers
- `"combatDamageToYouOrPlaneswalker"`: combat damage is dealt to you or to a planeswalker you control. The trigger happens once for you
  and once for each planeswalker, in each combat damage step, however many creatures dealt the damage. It works with `"fromGraveyard"`.
- `"dealtCombatDamage"`: whenever this creature is dealt combat damage. It happens once for each source. Use `"batched": true` with
  `"sumAmounts": true` for once for all of the damage together.
- `"youActivateNonManaAbility"` takes a `"filter"` on the source of the ability: an ability of an artifact, for example.
- `"putIntoHandFromGraveyard"` (API 57): an ability of the card itself. It triggers when the card is put into a hand from a graveyard,
  wherever the card is by then.
- Triggers on casting a spell with `"fromGraveyard": true` (API 57) work only from the graveyard.
- `"gainLife"` triggers work on an emblem (API 57), for example "whenever you gain life this turn" with `"untilEndOfTurn"`.
- `"spellCausesYouToGainLife"` (API 61) with `"filter"` on the spell: "whenever a white instant or sorcery spell causes you to gain life". The
  life comes from the spell's effect or from its own lifelink, not from an ability.
- `{ "spellsHaveRipple": filter, "ripple": N }` (API 61), an ability: a spell you cast that matches the filter has ripple N (rule 702.60).
  As it is cast, you may reveal the top N cards of your library. You may cast any of them that have the same name as the spell and aren't
  lands, one at a time, without paying their mana costs. The rest go to the bottom of your library in any order. Each instance of ripple
  triggers separately.

### Costs
- `"exileFromHandSetsX"` (API 57) in the cost of an `"alternativeCost"` with `"exileFromHand"`: X is the mana value of the card exiled.
  The player chooses it among the possible values.
- `"discardIncluding": filter` (API 57): one of the cards discarded as a cost must match the filter.
- `"revealFromHand:X"` as an activated ability's cost token (API 57), with `"revealFilter": filter`: X cards matching the filter are revealed from the hand.
- `"flashbackExtra": { "discard": "X" }` (API 57): X is announced, and that many cards are discarded.
- `"opponentGainsLife": 3` (API 58) in an extra-cost object: paying the cost has an opponent of the caster's choice gain 3 life. The cost
  can't be paid if no opponent can gain life.
- `"removeCounterKinds": ["+1/+1", "charge"]` (API 58) next to `"cost"` on an activated ability: with a "remove counters from your
  permanents" cost (`removeCounterFrom:`), only counters of these kinds pay it.

### Filters
- `"attackingEnchantedPlayer": true` (API 57): on an Aura that enchants a player, matches creatures attacking that player. Attacks on
  planeswalkers don't match.
- `"controlledByChosenPlayer": true` (API 57): matches permanents controlled by the player chosen with `"chooseOnEnter": "opponent"`.
- Write "this creature or another nontoken creature you control" as `{ "anyOf": [ { "self": true }, { ... } ] }`. The `"self"` branch
  makes a token copy of the card count itself (API 59).

### Subjects and targets
- `"attachedHost"`: the creature that the Equipment is attached to, when this source is an Aura attached to that Equipment.
- A target with `"opponentOfTriggeredPlayer": true` also works for a permanent target. Its controller is the player compared.
- `"chosenPlayer"` on a source that has left the battlefield (API 60): the player chosen for it while it was there, so a trigger that
  happens as it leaves can use the player set by `"rememberPlayer"`.

### Statics
- `"preventDamage": "dealtBy"`: prevent all damage that the affected permanents would deal. Damage dealt to them is not prevented.
- `"protectionFromEachColor": true`: the affected objects have protection from each color. The Aura that gives it stays; other Auras too only with
  the card-wide `"protectionDoesntRemoveAuras": true`.

### Keywords
- `Horsemanship` (API 58, rule 702.31): can't be blocked except by creatures with horsemanship.
- `Disturb` (API 59, rule 702.146): read from the "Disturb {cost}" line of the front face. Nothing to script. The `"back"` face is what
  is cast from the graveyard, for the disturb cost. A line "If [name] would be put into a graveyard from anywhere, exile it instead." on
  the back face is read from the text too, with no script needed.
- `Detain` (API 61, rule 701.35): the keyword action is recognised in the text. The script writes its effect with `"Can't attack"` and
  `"Can't block"` and with `"cantActivateThisTurn"` with `"untilYourNextTurn": true`.

### Card-wide keys
- `"defense": N` (API 59): a battle's printed defense. It enters with that many defense counters. A battle with the subtype Siege:
  as it enters, its controller chooses an opponent to protect it. Other battles are protected by a player its controller chooses
  from all the players still in the game. Damage removes defense counters. When the last one is removed, a Siege is exiled, and its
  controller may cast it transformed (its `"back"` face) without paying its mana cost. All of that is built in: the script gives only
  `"defense"`, the abilities and `"back"`.
- `"copyAsTurnedFaceUp": true` (API 60, root, with `"entersAsCopy"`): the copy choice is also made as the card is turned face up, if it
  has no copy yet, and it is face up as that copy from then on. The copy ends when the card is turned face down.
- `"spellsCostAtLeastWhileUntapped": 3` (API 58): while this permanent is untapped and on the battlefield, each spell that would cost
  less than 3 mana costs 3. The minimum is applied after every increase and reduction. Phyrexian symbols count as one mana. When several
  permanents have it, the highest number applies.
- `"opponentsWhoCastCantAttack": true`: each opponent who cast a spell this turn can't attack with creatures.
- `"opponentsWhoAttackedCantCast": true`: each opponent who attacked with a creature this turn can't cast spells.
- `"damageCantReduceYourLifeBelow": N`: while you have N or more life, damage that would reduce your life total to less than N reduces
  it to N instead.
- `"preventDamageToYou"` with `"while": condition`: the prevention applies only while the condition holds.
- `"asEntersExileFromGraveyard"` with `"anyNumber": true`: as this enters, you exile any number of matching cards from your
  graveyard, not up to X.
- `"cantBeTargetedByOnlyOpponents": true`: with `"cantBeTargetedBySpells"`, the restriction applies only to spells that an opponent of
  this permanent's controller controls.
- `"youCantPlayLands": true`: you can't play lands.
- `"exileHandInsteadOfMulligan": true` (API 57): on a mulligan, you may exile your hand and draw that many cards instead.
- `"youHaveProtectionFromChosenName"` (API 57) with `"chooseOnEnter": "cardName"`: you have protection from the name chosen as this enters.
- `"uncastNontokenCreaturesExiled": true` (API 57): a nontoken creature that would enter the battlefield without being cast is exiled instead,
  while this permanent is on the battlefield.
- `"spellsThatCantBeCast": [ filter, ... ]` (API 57): spells matching any of the filters can't be cast while this permanent is on the battlefield.
- `"chooseOnEnter": "opponent"` (API 57): as this enters, you choose an opponent, who is the chosen player. An `"entersWithCounters"`
  count is set after that choice, for example with the `"controlledByChosenPlayer"` filter.
- `"protectionDoesntRemoveAuras": true`: the protection an Aura gives doesn't remove Auras. Any Aura already attached stays.
- `"preventsFromEachSourceToEquipped": quantity`: if a source would deal damage to the equipped creature, prevent that much of the damage.
- `"yourMatchingSpellsCantBeCountered": filter` (API 61): spells you control that match the filter can't be countered, as "green spells you
  control can't be countered".
- `"playFromLibraryTopAsThoughFlash": true` (API 61) with `"playFromLibraryTop"`: the spells you may cast from the top of your library under
  that permission can be cast any time you could cast an instant.
- `"othersEnterAddSubtypes": ["Mutant"]` (API 61) with `"othersEnterWithCounters"`: the creatures that get those counters also enter with
  these creature types, in addition to their other types.
- `"circlesTwoColors": true` (API 61): a land whose owner circles two colors as the deck is made. Each copy of the card in the deck is asked
  for before the game starts, before companions are revealed. In a game with a commander, only the colors of its color identity are offered.
  The circled colors become the card's mana ability and color identity, and its text gets them. A commander deck with such a card needs a
  commander with two or more colors.

### Counter kinds
- `petrification` (as a `"kind"` value).
- `invitation` and `omen` (API 59, as a `"kind"` value).
- `plot` (API 60, as a `"kind"` value).

### Behavior
- `"lookAtTop"` with `"revealAll": true` and `"required": true`: when every matching card is taken, no choice is asked.
- A spell with a `"manaValueIsX"` or `"powerIsX"` target (API 57): the X values offered are only those that have a legal target.
- A single-faced card whose record colors differ from the colors of its mana cost (a color indicator, or "is all colors") has the
  record's colors. No script key is needed.
- A card that enters face down (a morph or manifest) is not asked for its `"entersAsCopy"` choice (API 60). It can still make that
  choice later with `"copyAsTurnedFaceUp"`.

## Guilds vocabulary

Keys marked "(API 65)" need content API 65 or later.

### Root keys
- `"preventsCombatDamageToSelfFrom": filter` (API 65): prevent all combat damage that would be dealt to this creature by a source
  matching the filter. Combat damage from other sources is not prevented.
- `"graveyardCardsHaveScavenge": filter` (API 65): each card in your graveyard that matches the filter has scavenge (rule 702.97a).
  Its scavenge cost is its mana cost, with an X counted as 0. A card with no mana cost gets none. The ability is sorcery speed
  and puts +1/+1 counters on a target creature, equal to the power of the card.
- `"mayLookAtExiledWithThis": true` (API 65): you may look at the cards exiled with this.

### Static abilities
- `"grantsUntapDuringOthersUntapSteps": true` (API 65): the permanents the static ability affects have "Untap this during each other
  player's untap step".

### Triggers
- `"trigger": "equippedAbilityActivated"` (API 65): whenever an ability of the equipped creature is activated, if it isn't a mana
  ability. The triggered object is that creature, the triggered player is the player who activated the ability, and the amount is
  the ability's id on the stack. The equipment's own abilities don't count.
- `"trigger": "yourSpellDealsDamage"` (API 65), with `"filter"` on the spell: once for the damage a spell you control deals at one
  time. The triggered object is the spell, the triggered player is its controller, and the amount is all the damage it dealt in that
  event. Without a filter, any spell counts.
- `"trigger": "creatureCombatDamageToThis"` (API 65): whenever a creature deals combat damage to this creature. The triggered object
  is that creature, the triggered player is its controller, and the amount is the damage.
- `"trigger": "evolves"` (API 65): whenever this creature evolves (rule 702.100b), that is, its evolve ability put one or more
  +1/+1 counters on it. The evolve keyword itself is built in.
- `"trigger": "youTapThisForMana"` (API 65): whenever you tap this permanent for mana. Only its controller's taps count, and the
  triggered player is that controller.

### Chosen colors and names
- `"chooseOnEnter": "twoColors"` (API 65): as it enters, choose two colors. The source keeps them for `"chosenColors"` filters and
  `"triggeredChosenColors"` quantities.
- `"chooseOnEnter": "noncreatureNonlandCardName"` (API 65): as it enters, choose the name of a noncreature, nonland card.
- Filters `"chosenColors": true` (API 65): the object has one or more of the colors the source chose. `"castFromLibrary": true`
  (API 65): a spell cast from a library. `"blockingOrBlockedBySource": true` (API 65): a creature blocking or blocked by the source.
- Quantities `"triggeredChosenColors"` (API 65): how many of the source's chosen colors the triggering spell has. `"creaturesBlockedBySource"`
  (API 65): the number of creatures the source is blocking.

### Counter kinds
- `Filibuster` and `Muster` are counter kinds too (`"filibuster"` and `"muster"` where the script takes a kind) (API 65). The engine
  gives them no rules of their own.

### Costs
- `"exileSpell": filter` (API 65), next to `"cost"` on an activated ability: exile an instant or sorcery spell you control that
  matches the filter and is on the stack, as the cost. It can't be the source card.
- `"discardSameName": true` (API 65), next to `"cost"` with `discard:N`: the N discarded cards have the same name. A `"discardFilter"`
  limits which cards may be discarded.
- An X in `removeCounters:X` or in a `sacrifice:…*X` cost (API 65), with a target `"filter": { "maxPowerFrom": "X" }` ("power X or
  less"): X is announced when the ability is activated, before its targets are chosen. Only the X values with a legal target are
  offered: from the smallest of those up to the most the cost allows (the counters on the source, or the permanents that can be
  sacrificed). With `"removeCounters:all"` (and an optional kind) the most is taken, with no choice.

### Targets
- `"lostLifeThisTurn": true` (API 65) on a player target: the player lost life this turn.
- `"word": N` (API 65) on a target: which "target" word of the text the requirement belongs to. Two requirements that are the same
  (same kind, filter and word) can't choose the same object (rule 115.3). Requirements with another word may. Modes, the two halves
  of a fused spell and spliced text get their own words by themselves, so their targets don't need a `"word"`. A second "target" word
  that may choose the same object as the first is written with its own number, for example `{ "kind": "creature", "word": 2 }`.
- `"targetRule": "allDifferent"` is the rule for "another target …" on a spell or ability with several targets. Never write it as
  `"other": true`: that filter means "other than this object".

### Effects
- `{ "revealTopMayPut": quantity, "filter": filter, "who": subject }` (API 65): each player in the subject, in turn order (default
  you), reveals that many cards from the top of their library. They may put one matching card onto the battlefield under their
  control, then the other revealed cards go to their graveyard.
- `"enteredFightEachOther": true` (API 65): after an effect that put creatures onto the battlefield in the same ability (such as
  `revealTopMayPut`), if exactly two creatures entered, they fight each other.
- `{ "exiledWithThisToHand": filter }` (API 65): you choose one card exiled with this that matches, and it goes to its owner's hand.
  With one matching card there is no choice. A face-down card is shown to you only if you may look at it.
- `{ "yourCreaturesEnterWithCountersThisTurn": quantity }` (API 65): this turn, each creature you control enters with that many more
  +1/+1 counters. The number is worked out as the effect resolves, and it is at least 0.
- `{ "forEachTarget": [ effects ] }` (API 65): the effects run once for each target that is still legal, and "target" in them is
  that target.
- `{ "revealTopLoseLifeToHand": subject }` (API 65): each player in the subject, in turn order, reveals the top card of their library
  and loses life equal to its mana value. Then those cards go to their owners' hands at the same time.
- `"shuffleSelfAndTargetsIntoLibraries": true` (API 65): this source and the targets go into their owners' libraries at the same
  time, then each of those libraries is shuffled.
- `{ "searchRevealRandomToHand": filter, "count": N }` (API 65): search your library for up to N matching cards and reveal them. If
  they have N different names, one of them at random goes to your hand. Then the library is shuffled.
- `{ "sacrificeOneOfEach": [ kind, … ], "who": subject }` (API 65): each player in the subject, in turn order, chooses one permanent
  for each entry, as many different permanents as they can. A kind is a card type name (`"artifact"`) or a filter. All the chosen
  permanents are sacrificed at the same time. `who` defaults to you.
- `"exileForSharedTypeCastFree": true` (API 65), in a trigger about a spell: that spell is exiled from the stack, then cards are
  exiled from the top of its caster's library until one shares a card type with it. The caster may cast that card without paying
  its mana cost. Then the cards exiled this way go to the bottom of the library in a random order.
- `{ "changeColorOrLandTypeText": subject }` (API 65): until end of turn, the text of each permanent on the battlefield that the subject
  matches changes: one color word, or one basic land type, is replaced with another (rule 612). You choose the words, from those its
  text mentions.
- `{ "cantAttackThisCombat": subject }` (API 65): each creature the subject matches on the battlefield can't attack this combat.
- `{ "blocksThisCombat": subject }` (API 65): each creature the subject matches on the battlefield blocks this combat if able. This is
  not `blocksThisCombatIfAble`, which names an attacker.
- `{ "cantCastNoncreatureSpellsThisTurn": subject }` (API 65): the players the subject matches can't cast noncreature spells this turn.
- Two damage effects in a row, one to each creature and one to each player, with the same amount and source (the text "deals N damage
  to each creature and each player" written as two effects), are one damage event (rule 120.3). The parser joins them in one
  `simultaneously`, so "whenever a spell deals damage" sees it once (API 65).
- `{ "millUntil": filter, "who": subject, "count": quantity }` (API 65): "until they reveal X cards that match": the quantity is how many
  matching cards stop it (default 1).
- `{ "sacrificeIt": subject, "by": subject }` (API 65): with `"by"`, the permanent is sacrificed only while that player controls it.
- `{ "discardChosen": subject, "countFrom": quantity }` (API 65): the number of cards chosen is the quantity worked out as it happens,
  instead of `"count"`.
- `"search"` with `"noShuffle": true` (API 65): the library isn't shuffled yet; another part of the same search follows.

## Angels vocabulary

Keys for a set of angels and creatures that are paired (soulbond). All are API 67.

### Effects
- `{ "gatherAuras": "self" }` (API 67): the subject creature is the host. Its controller may attach to it any number of Auras on the
  battlefield that could enchant it, then put onto the battlefield attached to it any number of Aura cards from their graveyard and
  hand that could enchant it.
- `{ "eachPlayerExilesPermanentsOrHand": quantity }` (API 67): each player, in turn order from the active player, chooses that many
  permanents they control and/or cards in hand (all of them when they have fewer). The chosen cards are exiled at the same time.
- `{ "sacrificeTypesInChosenOrder": ["artifact", "creature", "land"] }` (API 67): the controller of the spell or ability orders the
  listed card types. Each player sacrifices one permanent of the first type, two of the second, and so on, chosen by that player.
- `{ "sacrificeAtRandomUntilLand": "target" }` (API 67): the subject, in turn order, sacrifices a permanent it controls chosen at
  random. If that permanent isn't a land, the process repeats; it stops after a land.
- `"exileTopPutPermanentRepeat": true` (API 67): exile the top card of your library. If it's a permanent card and you put it onto the
  battlefield, repeat. A card that isn't a permanent, or one you don't put onto the battlefield, ends the process.

### Card-wide rules
- `"damageBySelfCantBePrevented": true` (API 67): damage that would be dealt by this creature can't be prevented, as it is or last was
  on the battlefield.
- `"combatDamageToSelfExilesLibrary": true` (API 67): if combat damage would be dealt to this creature, it is prevented, and its
  controller exiles that many cards from the top of their library. Damage that can't be prevented is still dealt, and the cards are
  still exiled.
- `"nontokenCreaturesEnterAsEnchanted": true` (API 67): while this Aura is attached to a creature, nontoken creatures its controller
  controls enter as a copy of that creature.
- `"tapAnyNoReduction": true` (API 67), with `"additionalTapAny"`: the creatures tapped for that additional cost don't reduce the
  spell's cost.
- `"rules": ["NoLifeOrCreatureSacrificeForCosts"]` (API 67): while this permanent is on the battlefield, players can't pay life or
  sacrifice creatures to cast spells or activate abilities.

### Prevention and static abilities
- `{ "preventDamage": true, "to": "you" }` (API 67): prevents damage dealt to you. Add `"toYourPermanents": true` to prevent damage
  dealt to permanents you control as well.
- `"exceptTarget": true` (API 67), on `preventDamage` with `"sources"`: the prevention doesn't cover damage from the first target.
  It covers damage from the other sources that match.
- Static `"protectionFromCreaturesOfChosenType": true` (API 67): the affected creatures have protection from creatures of the type
  chosen for the source (`"chooseOnEnter": "creatureType"`).

### Filters
- `"targetsAPlayer": true` (API 67): a spell on the stack that targets a player.
- `"spellNumberOfTurn": N` (API 67): a spell that is the Nth spell cast this turn, whoever cast the others.
- `"onlyCreatureOfItsController": true` (API 67): its controller controls no other creatures. Use it in an `"attachedIs"` condition,
  for example `"while": { "attachedIs": { "onlyCreatureOfItsController": true } }`.

### Triggers and subjects
- `"trigger": "attachedBecomesTargetOfSpell"` (API 67): whenever a spell targets the creature this Aura is attached to.
- Subject `"pairedWithTarget"` (API 67): the creature paired with the first target (soulbond). No creature when the target isn't paired
  or its partner has left the battlefield.

### Quantities and conditions
- `"highestOpponentLifeTotal"` (API 67): the highest life total among your opponents. For half of it, rounded up, use
  `{ "halfUp": "highestOpponentLifeTotal" }`, for example in `powerFrom`.
- `"tappedForCost"` (API 67): the number of creatures tapped for the spell's `"additionalTapAny"` cost.
- Condition `"pairedWithSoulbond"` (API 67): this creature is paired with a creature that has soulbond, for example
  `"while": { "not": "pairedWithSoulbond" }`.

### Copies
- `becomeCopy` with `"target": "attached"` (API 67) also works when the Aura is gone. It copies the creature the Aura was last attached
  to, as it is, or as it last was on the battlefield.

## Shards vocabulary

Keys for a block of five three-colored worlds. All are API 69.

### Costs
- `"cost": "{T}, sacrificeEachColor:W+U+B"`: sacrifice a white creature, a blue creature and a black creature, one of each color,
  all different creatures. The colors are letters, joined with `+`.

### Effects
- `{ "onlyMayAttackThisTurn": subject }`: no creature other than the subject can attack this turn. That includes creatures that enter
  later. Once the subject has left the battlefield, no creature can attack this turn.
- `{ "enterUnderYourControlThisTurn": filter }`: matching permanents that would enter under an opponent's control this turn enter
  under your control instead. When several such effects apply, the player the permanent would enter under chooses which one.
- `{ "revealTopCards": quantity }`: reveal that many cards from the top of your library. They stay there. They are the cards "found"
  for the effects that follow, for example `{ "bounce": "found" }`.
- `{ "searchNamesakesOfChosen": N, "tapped": true }`: choose N permanents you control (all of them when you control fewer). One search
  of your library: for each name of those permanents, you may find up to as many permanent cards with that name as there are
  permanents with it. All the cards found enter the battlefield together, tapped with `"tapped": true`. Then the library is shuffled.
- `{ "exilePilesPlayOne": N }`: exile the top N cards of your library. An opponent separates them into two piles, and you choose one.
  You may play lands and cast spells from that pile without paying their mana costs, in any order. The cards you don't play stay exiled.
- `counter` with `"topIfCountered": true`: if the spell is countered this way, it goes on top of its owner's library instead of into
  its owner's graveyard.
- `{ "bounceAll": filter, "andGraveyards": true }`: also return the matching creature cards in graveyards to their owners' hands.
- `{ "become": subject, "setLandType": "choice" }`: the land becomes the basic land type of the controller's choice, made as the
  effect resolves. A type name works too, for example `"setLandType": "Island"`. The land loses its other land types and the
  abilities of its rules text.
- Static `"setLandType": ["Mountain", "Forest", "Plains"]`: the affected land has these land types and loses its other land types.
  A single type name works too.
- `{ "nameAndExile": subject, "all": true, "damagePerRevealed": N }`: `"all": true` exiles every card with the chosen name, not just
  one. `damagePerRevealed` deals N damage to that player for each card with the chosen name in their revealed hand, before the cards
  are exiled.
- A token's `"devour": N` (in its `token` object): as it enters, its controller may sacrifice any number of creatures, and it enters
  with N +1/+1 counters for each one.
- `{ "preventDamage": true, "toMatching": filter }`: prevents all damage that would be dealt to matching permanents this turn. The
  filter is checked as the damage would be dealt.
- `{ "exileFromGraveyardChosen": filter, "count": quantity }`: the number of cards exiled is the quantity, worked out as it happens.
  A number works as before.
- `{ "atNextUpkeep": { … }, "player": subject, "unlessPaid": "{U}" }`: the player who may pay the mana cost to avoid the delayed ability
  is the current controller of the `about` permanent, while that permanent is still the same one on the battlefield. Otherwise it is
  the player given by `"player"`.

### Card roots
- `"loseGameInstead": [effects]`: if you would lose the game, these effects happen instead. They are done by the player who would lose,
  who doesn't lose the game. Conceding doesn't count, and neither does an opponent winning the game. If several of the player's permanents
  would replace the loss, the player chooses which one applies, and the others' effects don't happen. A `shuffleIntoLibraries` with
  `"permanents": true` in the list: permanents owned by that player that go to the graveyard at the same time are shuffled into their
  library, except those their controller chooses to put into the graveyard.
- `"entersRevealingForCounters": filter`: as it enters, its controller may reveal any number of other cards matching the filter from
  their hand. It enters with a +1/+1 counter for each card revealed. Cards that enter from the hand with it still count.
- `"preventDamageToYou"` with `"then": [effects]`: after the damage is prevented, the effects happen once for each 1 damage prevented.
- `"alternativeCost"` with `"flash": true` (in the alternative cost object): paying it, the spell can be cast any time its caster
  could cast an instant.

### Static abilities and counters
- Static `"topOfLibraryAbilities": filter`: while the top card of your library matches, the permanent has all the activated
  abilities of that card, mana abilities included.
- `"landManaBonus": "anyLandSameType:Mountain+Forest+Plains"`: as `anyLandSameType`, but only for lands with one of the listed land
  types.
- Counter kind `"bribery"` (for example `"counters": 1, "kind": "bribery"`): a counter kind of its own. Its effect comes from the cards
  that use it, through `"hasCounterKind": "bribery"` in a filter.

### Filters, conditions and quantities
- `leastPowerOnBattlefield: true` (filter): a creature with the least power among the creatures on the battlefield. Tied creatures all match.
- `damagedByAttached: true` (filter): a permanent dealt damage this turn by the creature this is attached to.
- `{ "triggeredPlayerCastSpellThisTurn": filter }` (condition): the player the trigger is about cast a spell matching the filter this turn.
- `chosenPlayerHandSize` (quantity): the number of cards in the chosen player's hand. Zero once that player has left the game.

### Triggers
- `"trigger": "equippedBlocksCreature"`: whenever the equipped creature blocks a creature. The triggered object is the creature it blocks.
- `"trigger": "opponentSourceDamagesYou"`: whenever a source an opponent controls deals damage to you. The triggered object is the
  source, and `triggerAmount` is the damage dealt.
- `"trigger": "attachedDealsDamageToPlayer"`: whenever the enchanted or equipped creature deals damage to a player. That player is the
  `triggeredPlayer`.

## Inventions vocabulary

Keys for a block about inventors and vehicles. All are API 70.

### Costs
- `"cost": "removeLoyaltyInsteadOfCrew"` (on a Vehicle's crew ability): you may remove a loyalty counter from a planeswalker you control
  rather than pay the crew cost. The ability crews the Vehicle when it resolves, like any crew ability.

### Effects
- `{ "anotherCounterOfChosenKind": subject }`: for each permanent the subject matches that has counters, you choose one kind of counter
  it has and it gets another counter of that kind. For each player the subject matches that has player counters, you choose one kind
  and that player gets another. With only one kind there is no choice.
- `{ "moveAnyNumberOfCounters": { "from": subject, "to": subject }, "kind": "lore" }`: you may move any number of counters of the kind
  (`"kind"` is +1/+1 when left out) from the permanent the first subject matches onto the one the second subject matches. You choose the
  number, zero included. Nothing moves when either permanent isn't on the battlefield, when they are the same permanent, or when the
  other one can't have counters of that kind.
- `"exchangeHandCardsWithLibraryTop": true`: you exile any number of cards from your hand face down (zero is allowed). Then that many
  cards from the top of your library go into your hand (as many as there are, when the library is shorter). They aren't drawn. Then the
  exiled cards go on top of your library, one at a time, in an order you choose: the last one put back is on top.
- `{ "opponentMayTakeOneOfExiled": subject }`: after the effects before it exiled or found cards, the first player the subject matches
  (an opponent) may choose one of those cards to put onto the battlefield under their control. The rest go onto the battlefield under
  your control, together. When the subject matches no player, all of them go under your control.
- `"playExiledThisTurn": true`: you may play the cards the effects before it exiled, until the end of this turn, paying their costs.
- `{ "payEnergyOrElse": 2, "else": [ effects ] }`: if you have at least that much energy, you pay it. Otherwise the `else` effects
  happen. This is not a choice.
- `"changeTarget": "triggered", "to": "attached", "must": true` (in an Aura's trigger, for example on an opponent's spell): the spell's
  target becomes the permanent the Aura is attached to, when that permanent is a legal target for it. Otherwise nothing changes.
- `entersWithAdditionalCounters` takes `"kind"` (API 70), for example `{ "entersWithAdditionalCounters": "triggered", "count": 1, "kind": "loyalty" }`.

### Card roots
- `"yourMaximumHandSizeFrom": quantity`: your maximum hand size is that quantity, for example `{ "counters": "hour" }`, never below 0.
  It is one of the maximum hand size effects, applied in timestamp order (see `"opponentsMaximumHandSizeReduction"`).
- `"untapAtMost": N`: players can't untap more than N permanents during their untap steps. The active player chooses which ones untap.
  With several such limits, the smallest one holds. With `"untapAtMostWhileUntapped": true`, the limit applies only while this permanent
  is untapped, as the untap step's permanents are decided.
- `"opponentsUntapAtMost": N` (root): your opponents can't untap more than N permanents during their untap steps. The same key works on an
  emblem: `{ "emblem": "…", "opponentsUntapAtMost": 2, "abilities": [], "emblemText": "…" }`. The smallest limit holds.
- `"countersPlusOneByAnyone": true` (with `"plusOneCountersPlusOneOn"` and `"countersPlusOneAnyKind": true`): the plus-one applies to
  counters of any kind put on those permanents by anyone, not only by you.
- `"yourPlayerCountersPlusOne": true`: when you would get one or more player counters (energy, poison, experience), you get that many
  plus one of each of those kinds instead. Getting two energy gives three.
- `"landManaBonus": "basicChosenColor"` (with `"chooseOnEnter": "color"`): each basic land, whoever controls it, adds one more mana of
  the chosen color when it is tapped for that color.
- `"landManaBonus": "namesakeOfExiledSameType"`: a land with the name of a face-up card exiled with this permanent adds one more mana of
  each type it produces when it is tapped for mana. Use it with an enter trigger that exiles a land with `"linked": true`.
- Spell cost increase in `"abilities"`: `{ "spellCostIncrease": { "spells": {}, "amount": 3, "exceptOnCastersTurn": true } }` adds nothing
  to a spell cast during its caster's own turn.

### Conditions and quantities
- Condition `"attackedOrBlockedThisCombat"` (as `"if"`): this permanent attacked or blocked this combat, for example an `endOfCombat`
  trigger that puts a counter on it.
- Condition `"triggeredPlayerIsChosen"` (as `"when"`): the player the trigger is about is the player this permanent chose as it entered
  (`"chooseOnEnter": "opponent"`).
- Quantity `"revealedUntilThisWay"`: the cards revealed by the `revealUntil` effect before it, for example
  `[ { "revealUntil": { "types": ["artifact"] }, "to": "battlefield" }, { "damage": "revealedUntilThisWay", "to": "you" } ]`.
- A name choice for a nonartifact, nonland card offers no artifact card names and no land names, basic lands included.

### Counters
- Counter kind `"velocity"` (for example `"kind": "velocity"`): a counter kind of its own, with no rule of its own. The cards that use it
  give it its meaning.

## Monuments vocabulary

Keys for a block about monuments. All are API 71.

### Root keys
- `"noncombatDamageToOpponentsCreaturesAsMinusCounters": true`: if a source you control would deal noncombat damage to a creature an
  opponent controls, that many -1/-1 counters are put on that creature instead.
- `"yourCreaturesMinusCountersMinusOne": true`: if one or more -1/-1 counters would be put on a creature you control, that many minus one
  are put on it instead. Each permanent you control with this key takes one off, so two of them take off two.
- `"opponentsSearchTopOnly": N`: if an opponent would search a library, that player searches the top N cards of that library instead.
  The limit is set as the search begins. With several such permanents, the smallest N holds.
- `"freeCyclingWithHandSize": N`: as long as you have N or more cards in hand, you may pay {0} rather than pay a cycling cost. The
  ability offers both costs as a choice.
- `"noCountersOnPlayersOrMostPermanents": true`: players can't get counters, and counters can't be put on artifacts, creatures,
  enchantments or lands.
- `"enchantedPlayerOnlyManaAndLoyaltyAbilities": true` (on an Aura that enchants a player): the enchanted player can activate only mana
  abilities and loyalty abilities.
- `"yourCyclingCardsExiledUnlessCycled": true`: a card with a cycling ability that would go into your graveyard from anywhere is exiled
  instead, unless it was cycled.
- `"castFromGraveyardMatching": filter`: a card in its owner's graveyard that matches the filter can be cast from there, while its owner
  controls this permanent. Its costs are paid, with no limit on how many times. Lands are excluded. For example
  `{ "hasCycling": true }` lets cards with cycling be cast from the graveyard.
- `"additionalCost": { "putMinusCountersOnYourCreature": N }`: as an additional cost, put N -1/-1 counters on a creature you control, as
  blight does. It isn't blight: no blight event is made, so nothing that watches for blight sees it.

### Effects
- `"emblem"` effect with `"youCantLoseWhileControlling": filter` (and `"emblemText"`): as long as you control a permanent that matches the
  filter, you can't lose the game and your opponents can't win the game.
- `{ "keepGraveyardCards": N, "who": subject }`: each player the subject matches (you, by default) chooses N cards of their graveyard, in
  turn order. Every other card in that graveyard is exiled at once. A player with N cards or fewer keeps them all.
- `"opponentsCantCastANameUntilYourNextTurn": true`: you choose a card name. Your opponents can't cast spells with that name until your
  next turn.
- `{ "searchLibraryAndGraveyardForNames": [ "name", "name" ] }`: for each name, in order, you may search your library and graveyard for a
  card with that name. A matching card in your graveyard has to be found when one is there. The cards found are revealed, put into your
  hand, and then the library is shuffled.
- `{ "revealHandExileNamesakes": subject }`: the subject is an object, usually the target as it last existed. Its controller reveals their
  hand, and each card in it with the same name as that object is exiled. A face-down creature has no name, so nothing is exiled.
- `{ "creaturesOfPlayerAttackThisTurn": subject }`: each creature the player the subject matches controls attacks this turn if able. That
  includes creatures that come under their control later in the turn.
- `{ "dontUntapNextStep": filter, "who": subject }`: the permanents that match the filter, and that the player the subject matches (you, by
  default) controls in their next untap step, don't untap. Permanents that come under their control later count too. The controller in
  the filter is not used.
- `{ "distributeCounters": N, "kind": "-1/-1" }`: the kind of counter to distribute. `"kind"` is +1/+1 when left out.
- `{ "unless": subject, "options": [ … ], "otherwise": [ … ], "must": true, "notTheTarget": true }`: with `"must"`, the choice isn't
  optional: one of the costs is paid whenever it can be. With `"notTheTarget"`, a sacrifice option can't sacrifice the target.
- `{ "toLibrary": "self" }`: puts the source into a library. It also works for the spell that is resolving.
- `{ "copy": subject, "each": true }`: for each object the subject matches, a token copy is created. All of the tokens enter at the same
  time, as one event.
- `{ "preventDamageToYou": … }` with `"toYourPermanents"` (`true` for all your permanents, or a filter) and `"notToYou": true`: the
  prevention covers damage to your permanents, and not damage to you.

### Costs and abilities
- `"cost": "{T}, exert"`: exert the creature as a cost. An exerted creature doesn't untap during its controller's next untap step
  (rule 701.39a). That is recorded for the player who exerted it, so it holds whoever controls the creature by then. The same goes for a
  creature that is exerted as it attacks.
- Exert, as a cost or as an attack, also triggers `"trigger": "exerted"` abilities. Use `"controller": "you"` in the filter for "whenever you
  exert a creature".
- `{ "abilityCost": { "sources": filter, "amount": N, "inYourGraveyard": true } }` (in `abilities`): the cost reduction also applies to
  the abilities of cards in your graveyard that match the filter. Without `"inYourGraveyard": true`, a reduction applies only to abilities
  of permanents, except plot, ninjutsu and `"sources": {}`.
- Eternalize with a discard cost: the eternalize line may read `Eternalize—{cost}, Discard a card`, and the card reads the discard from it.
- An extra mana option takes `"gainLifeIf": condition`, for example `{ "types": "{G}{U}", "gainLife": 2, "gainLifeIf": { "control": { "subtype": "Knight" } } }`.
  The life is gained only when the condition is true.

### Triggers, conditions and filters
- `"trigger": "youActivateEmbalmOrEternalize"`: whenever you activate an embalm or eternalize ability.
- Condition `"castAnotherSpellOfThisNameThisGame"` (as `"if"`, or in `"all"`): you have cast another spell with this card's name this game.
  The spell itself, when it was cast, isn't counted.
- Filter `"blockedOrBlockedBy": filter`: the creature blocked, or was blocked by a creature matching the filter, this turn. A creature that
  has left the battlefield is judged as it last was.
- Filter `"hasCycling": true`: the card has a cycling ability, its own or one it was given (typecycling counts).
- Filter `"hasEmbalmOrEternalize": true`: the card has an embalm or eternalize ability, its own or one it was given.
- Filter `"discardedThisTurn": true`: the card in a graveyard was discarded this turn.

### Counter kinds
- Counter kind `"Brick"` (for example `"kind": "Brick"`): a counter kind of its own, with no rule of its own. The cards that use it
  give it its meaning.

## Voyages vocabulary

Keys for a block about voyages, dinosaurs and lost cities. All are API 71.

### Root keys
- `"opponentsMustAttackYouWithOne": true`: your opponents must attack you or a planeswalker you control with at least one creature each
  combat, if able. It is obeyed together with the other attack requirements, as many as possible (rule 508.1d).
- `"playersCantCastFromGraveyards": true`: players can't cast spells from graveyards while a permanent with this key is on the battlefield.
- `"graveyardCardAbilitiesCantBeActivated": true`: players can't activate abilities of cards in graveyards while a permanent with this key
  is on the battlefield.
- `"doublesOwnCombatDamageToPlayers": true`: if this creature would deal combat damage to a player, it deals double that damage instead.
- `"entersAsCopyIf": condition` (with `"entersAsCopy"`): the card may enter as a copy only if the condition holds, for example
  `{ "entersAsCopy": { "types": ["creature"] }, "entersAsCopyIf": "raid" }`.

### Effects
- `{ "revealTopIntoHandUnlessOpponentPaysLife": N, "life": M }`: reveal the top N cards of your library. For each of them, put it into your
  hand unless an opponent pays M life. Opponents are asked in turn order, and an opponent with fewer than M life can't pay (rule 119.4).
  The cards not put into your hand are exiled.
- `{ "exiledPilesOntoBattlefield": subject }`: the subject is the exiled cards, for example `"exiled"` after an `exile` effect. An opponent
  (you choose one if there are several) separates them into two piles. You choose a pile: it goes onto the battlefield under your control,
  and the other pile goes into its owners' graveyards. Both piles move at once.
- `"opponentsTokensAreYoursThisTurn": true`: each token that would be created under an opponent's control this turn is created under your
  control instead.
- `{ "cantCastDuringNextTurn": filter, "who": subject }`: each player the subject matches (you, by default) can't cast spells the filter
  matches during that player's next turn. The controller in the filter is not used. For example
  `{ "cantCastDuringNextTurn": { "types": ["instant", "sorcery"] }, "who": "opponents" }`.
- `{ "spellsFlashThisTurn": filter }`: you may cast the spells the filter matches this turn as though they had flash, any number of them.
  For example `{ "spellsFlashThisTurn": { "subtype": "Dinosaur" } }`.
- `{ "spellGainsAbilities": subject, "abilities": [ … ] }`: the spells the subject matches, while on the stack, gain these abilities. The
  permanent a spell becomes has them as it enters. A spell that is not on the stack is not changed. Use `"triggered"` as the subject in a
  `castSpell` trigger, for example `{ "spellGainsAbilities": "triggered", "abilities": [ { "trigger": "enters", … } ] }`.
- `{ "noteAmount": quantity }`: works out the quantity now, for the effects after it in the same spell or ability. Read it back with the
  quantity `"notedAmount"`. For example `{ "noteAmount": { "totalPowerOf": … } }`, then `{ "destroy": … }`, then `{ "damage": "notedAmount", "to": "target" }`.
- `{ "ownerMayCastWhileExiled": subject, "free": true }`: with `"free": true`, the owner may cast the exiled cards without paying their mana
  costs. Lands are not affected.
- `{ "exileHand": subject }` with `"faceDown": true` and/or `"linked": true`: `"faceDown"` exiles the cards face down. `"linked"` links each
  card to this source, so a later effect can read them as linked cards (for example `"returnLinkedExiled"`).

### Quantities and conditions
- Quantity `{ "distinctManaValuesOf": subject }`: the number of different mana values among the objects the subject matches. A face-down
  card is not counted.
- Quantity `{ "totalPowerOf": subject }`: the total power of the objects the subject matches.
- Quantity `"notedAmount"`: the amount that the `noteAmount` effect noted earlier in the same spell or ability.
- Condition `"discardedSharingCardType"` (as `"if"`): two of the cards this spell or ability made anyone discard share a card type. For
  example a `{ "discard": 2, "who": "you" }` effect, then `{ "if": "discardedSharingCardType", "then": [ { "gainLife": 3 } ] }`.

### Abilities, costs and mana
- Static key `"losesNonManaAbilities": true` (in a `"static"` ability with `"affects"` and `"filter"`): the affected permanents lose all
  abilities except mana abilities. For example `{ "static": { "affects": "permanents", "filter": { "types": ["land"], "controller": "any" }, "losesNonManaAbilities": true } }`.
  A land that enters while such an effect applies to it enters without its own "enters tapped" and "enters with counters" effects (rule
  614.12). The same goes for a land whose land types are set by an effect, or that loses all its abilities.
- Extra mana entry with `"rider": "CopyInstantOrSorcery"`: when this mana is spent to cast an instant or sorcery spell, that spell is
  copied. A spell of another type paid with it is not copied. For example `{ "tapForMana": "{R}", "extraMana": [ { "types": "any", "rider": "CopyInstantOrSorcery" } ] }`.
- Additional cost `{ "revealFromHandOrPay": filter, "orPay": N }`: the caster may reveal a card the filter matches from their hand. If they
  don't, the total cost includes {N}. The cost is offered only if the caster can pay it.

### Counter kinds
- Counter kind `"prey"` (for example `"kind": "prey"`): a counter kind of its own, with no rule of its own. The cards that use it
  give it its meaning.

## Moons vocabulary

Keys for a block about day and night, training, choices from graveyards and libraries, and damage and life rules. All are API 71.

### Root keys
- `"becomesDayAsItEnters": true`: if it's neither day nor night as this permanent enters, it becomes day.
- `"enchantedPlayersCreaturesEnterTapped": true` (on an Aura that enchants a player): the creatures that player controls enter tapped.
- `"notesLifeAsItEnters": true`: as this enters, its controller's life total is noted. Read it back with the quantity `"notedLifeTotal"`.
- `"preventsSpellDamageToYouAndOtherPermanents": true`: if a spell would deal damage to you or to another permanent you control, that
  damage is prevented.
- `"spellDamageToOpponentsPlus": N`: if a spell would deal damage to an opponent or to a permanent an opponent controls, it deals N more.
- `"exilesOpponentsDying": true`: if a creature an opponent controls would die, it is exiled instead.
- `"zeroLifeTransformsInto": N`: if your life total would go to 0 or less, this permanent transforms instead, and your life total becomes N.
  If it didn't transform, you lose the game (unless you can't lose).
- `"playsOwnExiledWithCounter": "kind"`: you may play lands and cast spells from among the cards you own in exile that have counters of that
  kind on them.
- `"othersEnterWithCounters": quantity` with `"othersEnterIf": condition`: the counters this permanent gives the other permanents you control
  as they enter come only while the condition holds.
- `"additionalExileAnyFromGraveyard": { "filter": filter, "reducesEach": N }`: as an additional cost to cast this spell, you may exile any
  number of cards matching the filter from your graveyard. This spell costs {N} less for each card exiled.
- `"preventsDamageToSelfRemovingCounters": ability`: if damage would be dealt to this permanent while it has +1/+1 counters on it, that damage
  is prevented and that many +1/+1 counters are removed. The ability's effects happen when counters are removed this way.
- `"castExiledWithThis": { "filter": filter, "play": true, "yourTurn": true, "oncePerTurn": true, "free": true }`: you may cast the spells
  among the cards exiled with this that match the filter. `"play"` also lets you play the lands among them, `"yourTurn"` allows it only
  during your turn, `"oncePerTurn"` allows one land or spell each turn in all, and `"free"` casts them without paying their mana costs.
- `"madnessExtra": cost`: what madness costs besides its mana cost, as an extra cost object (for example `{ "life": 3 }`).
- `"flashbackExtra": cost`: the extra cost of flashback, as an extra cost object. It can take `"removeCountersX": true`, `"removeCountersFrom":
  filter` and `"removeCountersKind": "kind"` to remove counters as part of the cost.

### Effects
- `{ "itBecomes": "day" }`, `"night"` or `"other"`: it becomes day, or night. `"other"` makes it the other one, and night if it's neither.
- `"attachToChosenPlayer": true`: an Aura that a permanent has just transformed into is attached to a player its controller chooses among
  those it can enchant. If there is none, it goes to the graveyard.
- `{ "chooseDifferentPowers": filter }`: choose any number of creatures matching the filter with different powers, one at a time. A power
  already chosen is not offered again. With `"every": true` beside it, for each different power among creatures on the battlefield, choose
  one creature with that power, and one is required for each power. The chosen creatures are the chosen ones of what follows.
- `{ "chooseFromGraveyards": filter, "owner": subject }`: for each player in turn order, choose a card matching the filter in that player's
  graveyard. The caster chooses them all, unless `"owner"` names the players, and then each of them chooses from their own graveyard. The
  chosen cards are the chosen ones of what follows.
- `"noteLifeTotal": true`: note your life total. Read it back with the quantity `"notedLifeTotal"`.
- `{ "exileFromMilled": filter, "count": N }`: you may exile up to N (one by default) cards matching the filter from among the cards milled
  by this spell or ability.
- `{ "moveCurseToOpponent": [ effects ] }`: you may attach a Curse attached to you to one of your opponents. If you do, the effects in the
  list happen.
- `{ "returnWithTotalPower": filter, "atMost": quantity }`: return any number of cards matching the filter from your graveyard to the
  battlefield under your control, with a total power at most the quantity.
- `"chooseOpponentWithMoreLands": true`: choose an opponent who controls more lands than you. The difference is noted for what follows, read
  with the quantity `"notedAmount"`. It is 0 when no opponent controls more lands.
- `{ "voteToReturnFromGraveyard": filter }`: each player votes for a card matching the filter in your graveyard. Each card with the most
  votes, or tied for the most, returns to your hand.
- `"reduceMaximumHandSize": N`: your maximum hand size is reduced by N for the rest of the game.
- `"creaturesUntilNextTurn": N`: until your next turn, you may cast creature spells as though they had flash, and each creature you control
  enters with N more +1/+1 counters.
- `{ "hexproofFromChosenColor": subject }`: the subject's permanents on the battlefield gain hexproof from the color chosen just before, until
  end of turn. Choose the color earlier in the same spell or ability with `{ "chooseColor": true }`.
- A pump with `"cantBeBlockedBy": { "types": ["creature"], "chosenColor": true }`: the affected creatures can't be blocked by creatures of
  the color chosen just before.
- `{ "sacrificeAnyNumber": filter, "max": N }`: sacrifice any number of permanents matching the filter. With `"max"` it is at most N; without
  it there is no limit.
- `{ "opponentMaySacrifice": filter, … }` with `"otherwise": [ … ]`: any opponent may sacrifice a permanent matching the filter. If one does,
  the other effects in the same object happen. If none does, the `"otherwise"` effects happen.
- `{ "copy": subject, "each": true, "onlyMatching": filter, "loseKeywords": [ "keyword" ], "addKeywords": [ "keyword" ] }`: token copies. With
  `"each"`, a copy is made for each object the subject matches, and they all enter at the same time. `"onlyMatching"` takes only the objects
  that match the filter. The copies lose the keywords in `"loseKeywords"` and gain those in `"addKeywords"`.
- `{ "extraTurn": true, "who": subject, "damageCantBePrevented": true }`: an extra turn for the subject. Damage can't be prevented during that
  turn.
- `{ "returnExiledWithThis": true, "to": "battlefield", "keywords": [ "keyword" ], "count": N }`: the cards exiled with this return. With
  `"to": "battlefield"` they enter, under their owners' control unless `"underYourControl": true`, and each gains the keywords until end of
  turn. With `"count"`, you choose that many when more are exiled.
- `{ "becomeCopy": subject, "addColors": [ "B" ], "ofChosenExiledCard": true }`: with `"ofChosenExiledCard": true` the copy is of the card
  chosen among the cards exiled with this, instead of the target. `"addColors"` adds colors to the copy, as in `"setColors"`.
- Subject `"targetsNotChosen"`: the targets of the spell or ability that are not among the cards chosen earlier in it.

### Conditions
- `"itsNight"` (as `"if"`): it's night. `"itsDay"` (as `"if"`): it's day.
- `"playerDamagedThisWay"` (as `"if"`): the effects earlier in this spell or ability dealt damage to a player.

### Quantities
- `"notedLifeTotal"`: the life total noted with `"noteLifeTotal"` or `"notesLifeAsItEnters"`. Without a noted life total it is a very large
  number.
- `"greatestSacrificedPower"`: the greatest power among the permanents sacrificed by this spell or ability (last known power once they have
  left).
- `"yourNontokenPermanentsReturned"`: the number of nontoken cards returned this way that were under your control when they left.
- `"opponentsControllingEntered"`: the number of opponents who control a permanent that entered this way and is still on the battlefield.
- `{ "combatKeywordsAmong": filter }`: the number of combat keywords (flying, first strike, double strike, deathtouch, haste, hexproof,
  indestructible, lifelink, menace, reach, trample, vigilance) among the matching creatures, each counted once. Hexproof from a quality
  counts as hexproof.
- `{ "greatestCountOfAPlayer": filter }`: the greatest number of matching permanents that one player controls. With `"controller": "any"` in
  the filter, every player's permanents count.
- `{ "countersOnAffected": "kind" }`: the number of counters of that kind on the object that a continuous effect affects.

### Filters
- `"hasDisturb": true`: the card has disturb, on its front or back face.
- `"castWithDisturb": true`: the card has disturb and can be cast with it from its graveyard, or as the transformed spell on the stack.
- `"hasManaAbility": true` (or `false`): the card has a mana ability (or has none).
- `"sharesNoLandTypeWithYours": true`: the card shares no land type with a land you control.

### Static abilities
- `"loseCreatureTypes": true` (in a `"static"` ability): the affected permanents lose all their creature types.
- `"preventDamage": "CombatDealtBy"` (in a `"static"` ability): all combat damage that would be dealt by this creature is prevented.

### Triggers
- `"trigger": "trains"`: whenever this creature trains. Training puts one or more +1/+1 counters on it (rule 702.149c).
- `"trigger": "dayNightChanges"`: whenever it becomes day or night, from one to the other. It doesn't fire when day or night is first set.
  With `"fromGraveyard": true` the ability works from the graveyard too.
- `"trigger": "youPlayExiledWithThis"`: when you play a card exiled with this: a land played, or a spell cast, from among those cards.
- `"trigger": "permanentDealtDamage"`: whenever a permanent you control is dealt damage. It fires once for each source, and the amount is the
  damage.
- `"trigger": "enchantedPlayerCopiesSpell"`: whenever the enchanted player copies a spell.
- Trigger key `"notFirstOfTurn": true`: a trigger for a spell being cast doesn't fire for the first spell its controller cast this turn.
- Trigger key `"notAsAttacker": true`: a "becomes tapped" trigger doesn't fire for a creature that is tapped as it is declared as an attacker.

### Keywords
- Keywords `Daybound` and `Nightbound` (rule 702.145): the day and night turn these permanents over.
- Keyword "Exiled instead of dying" (engine only, not printed on any card): a creature with it is exiled instead of dying. `"reanimate"` grants
  it with `"keywords": ["Exiled instead of dying"]`, for as long as the card stays on the battlefield.

### Counter kinds
- Counter kinds `"valor"`, `"ember"`, `"flame"`, `"ritual"`, `"judgment"`, `"bloodline"`, `"suspect"` and `"croak"`: a counter kind of its own,
  with no rule of its own. The cards that use them give them their meaning.

## Tides vocabulary

Keys for a block about surge, converge, cohort, rally, awaken and ingest, even mana values, damage prevention, copies and names in every
zone. The new keys are API 72. Surge, converge, cohort, rally and awaken use keys that were already there; the notes below say so.

### Keywords
- **Ingest** (rule 702.115a): read from the card's printed keyword line by `CardFactory`, with no script key. Whenever the creature deals
  combat damage to a player, that player exiles the top card of their library.
- **Surge** (rule 702.117a): the script gives the surge cost as an alternative cost, with the condition `"castAnotherSpellThisTurn"` as its
  `"if"`. For example `"alternativeCost": { "cost": "{1}{R}", "if": "castAnotherSpellThisTurn" }`. The condition is true when you have cast
  a spell this turn other than this one. Inside the spell, `"alternativeCostPaid"` is true when the surge cost was paid.
- **Converge**: the quantity `"colorsSpentToCast"` (the colors of mana spent to cast the source). For a spell whose rules text says "color of
  mana spent" or "colors of mana spent", or that has sunburst, the suggested payment spends as many different colors as it can. The generic
  part is paid first, with colors that are not spent yet.
- **Cohort**: an activated ability with the cost `"{T}, tapPermanents:1:Ally"` (the existing `tapPermanents:N:kind` cost): tap this, and tap
  an untapped Ally you control.
- **Rally**: the trigger `"permanentEnters"` with a `"filter"` (the existing form): whenever a permanent matching the filter enters.
- **Awaken**: the existing `"awaken"` cost with the `"awakened"` form (see `"awaken"` earlier in this file). The filter `"hasAwaken": true`
  matches the cards with awaken.

### Root keys
- `"opponentsCantCastEvenManaValues": true`: your opponents can't cast spells with an even mana value, zero included, while this permanent is
  on the battlefield.
- `"opponentsCantBlockWith": filter`: your opponents can't block with creatures that match the filter. The controller part of the filter is
  not used: each creature an opponent controls is checked against the rest of it.
- `"entersMayPay": { "question": "…", "cost": extra cost, "counters": N }`: as this enters, its controller may pay the cost. The question is
  asked as a yes or no question, with the card's name in front of it. If they pay, it enters with N +1/+1 counters on it. The cost is offered
  only if it can be paid. For example `"entersMayPay": { "question": "Pay 2 life for a counter?", "cost": { "life": 2 }, "counters": 1 }`.

### Effects
- `{ "ownerCantCastSameName": subject }`: the owner of each face-up card the subject matches can't cast spells with that card's name until
  your next turn.
- `"revealYourHand": true`: you reveal your hand.
- `"counterTriggeringUnlessCost": extra cost`: counter the triggering spell unless its controller pays the cost, for example by discarding a
  card. Use it with the trigger `"becomesTargetOfOpponentSpell"`: the spell that targeted the permanent is the one countered.
- `"becomeCopy"` with `"ofLibraryCard": true`: the copied card can be a card in a library (one revealed from it). It works like
  `"ofGraveyardCard"`.
- `"bite"` with several creatures as the subject: they all deal their damage at once, in one damage event, each with its own power.
- `"preventDamage"` with `"nextTime": true` and `"dealtBy"`: the next damage event from that source this turn is prevented in full, whoever
  it would be dealt to. The prevention is used up once it has prevented damage.
- `"preventDamage"` with `"sourcesControlledBy": subject` (and the `"sources"` filter): only damage from the sources that the subject's
  player controls is prevented.

### Costs and mana
- `"xFromDiscardedManaValue": true` on an activated ability with a discard cost: X is the mana value of the card discarded (see the activated-ability
  keys earlier in this file). Only cards with that mana value can be discarded for it.
- `"extraMana"` entry with `"forColorlessCosts": true`: the mana may also be spent on a cost that contains {C}, as well as the spells it is
  limited to with `"onlyFor"`.

### Quantities and conditions
- Quantity `"revealedForCostPower"`: the power of the card revealed from hand to pay the cost.
- Quantity `{ "colorsAmong": filter }`: the number of colors among your permanents that match the filter. Without a filter it is the same as
  `"colorsAmongYourPermanents"`.
- Condition `"castAnotherSpellThisTurn"` (as `"if"`): you have cast a spell this turn other than this one.
- Condition `{ "ownNamedInEachZone": "Name" }`: you own a card with that name in exile, in your hand, in your graveyard and on the
  battlefield. Tokens and face-down cards don't count.

### Filters
- `"evenManaValue": true`: the mana value is even. Zero is even.
- `"hasAwaken": true`: the card has awaken.
- `"sharesCreatureTypeWithHost": true` never matches the permanent the source is attached to, only the others that share a creature type with it.

### Triggers
- `"enchantedDealsDamage"` (on an Aura): whenever the enchanted creature deals damage. It triggers once for each damage event, and the
  trigger amount is the total the creature dealt in that event.
- `"equippedBlockedByCreature"` with `"filter"`: only the blocking creatures that match the filter trigger it.

### Counter kinds
- Counter kinds `"crystal"` and `"isolation"`: a counter kind of its own, with no rule of its own. The cards that use them give them their
  meaning.

## Dungeons and dice

Keys for a block about dungeons (venturing into them, their rooms and completing them) and dice (rolls, results tables and the abilities
that trigger on rolls). All are API 73.

### The dungeons file
Dungeons are not card scripts. A module lists them in `dungeons.json`, in its folder. `ContentModule.LoadDungeons` reads the file. Each
dungeon is an object with:
- `"name"`: the dungeon's name.
- `"image"`: the printing id of its picture.
- `"rooms"`: the rooms, the topmost one first. Each room has a `"name"`, a `"text"` (shown to the player), `"leadsTo"` (the names of the
  rooms its arrows lead to), `"targets"` and `"effects"`. The effects are the room's ability, and they work like the effects of a triggered
  ability. A room without `"leadsTo"` is the bottommost room.

For example `{ "name": "Mine Shaft", "image": "<printing id>", "rooms": [{ "name": "Entrance", "text": "You gain 1 life.", "leadsTo":
["Tunnel"], "effects": [{ "gainLife": 1 }] }, { "name": "Tunnel", "text": "Draw a card.", "effects": [{ "draw": 1 }] }] }`.

Each room name in `"leadsTo"` must be a room of the same dungeon. A mistake in the file leaves out every dungeon in it, and the error is
logged. Without a `dungeons.json` (or with no dungeons in it), venturing does nothing. The dungeons are kept in `CardDatabase.Dungeons`
and `GameConfig.Dungeons`.

The order in the file is the order the computer prefers. It starts the dungeon it has completed the fewest times, and the earlier one in the
file when they are tied.

### Effects
- `{ "venture": true }` (rule 701.49): venture into the dungeon. If the marker is on a room with arrows, it moves to one of the rooms those
  arrows lead to. The player who ventures chooses it, unless there is only one. If the marker is on the bottommost room, or the player has no
  dungeon, the dungeon is completed first. Then a dungeon is started (the one the computer prefers, or the one the player chooses when there
  are several), with the marker on its topmost room. The room's ability then triggers.
- `{ "playExiledNow": true }`, after `{ "exileTop": N }`: the exiled cards are played while this effect resolves, and spells are cast for
  their costs. The player picks one card at a time from those that can be played now, until they pick none. A land can be played only on your
  turn and when you have a land play left. A card that can be played either way asks whether to play it as a land.
- `{ "castFreeNow": "found" }`, after `{ "draw": N, "reveal": true }`: you may cast one of the drawn cards from your hand without
  paying its mana cost.
- `{ "rollDie": sides, … }`: roll dice (see Dice below).

### Root keys
- `"roomAbilitiesTriggerAgain": true`: each room ability of a dungeon you own triggers one more time, for each permanent you control with
  this key.
- `"opponentsVentureOncePerTurn": true`: while this permanent is on the battlefield, each opponent of its controller can venture only once
  each turn. A second venture that turn does nothing.
- `"rollsExtraDie": true`: when you roll one or more dice, roll that many dice plus one, and ignore one more of the lowest rolls. Each permanent
  you control with this key adds one die and one more ignored roll.

### Dice
- `{ "rollDie": sides }` (rule 706): roll dice with that many sides, one die unless `"count"` says more. The keys are:
  - `"count"`: a quantity, the number of dice. Nothing is rolled when it is zero or less.
  - `"ignoreLowest"`: the number of the lowest rolls to ignore.
  - `"add"` and `"subtract"`: quantities added to, or taken from, the result.
  - `"chooseOne"`: with two dice, the player picks one of the two results (the additions apply to both).
  - `"table"`: rows of `{ "min", "max", "effects", "mayRollAgain" }`. Both ends of a row are included. A row without `"min"` or `"max"` has no
    limit on that side. The row that holds the result applies, and a result that no row holds does nothing.
  - `"mayRollAgain": true` on a row: after the row's effects, the player may roll again (a yes or no question). The whole roll is made again.
- The result is the total of the kept dice, plus the additions. It is read with the quantity `"rolled"`. With `"chooseOne"`, the quantity
  `"otherRolled"` is the result of the other die.
- An ignored roll never happened (rule 706.6). It doesn't trigger anything.

For example `{ "rollDie": 20, "count": 2, "ignoreLowest": 1, "table": [{ "max": 9, "effects": [{ "loseLife": 2, "who": "opponents" }] },
{ "min": 10, "effects": [{ "gainLife": "rolled" }] }] }`.

### Quantities and conditions
- Quantity `"rolled"`: the result of the roll (see Dice).
- Quantity `"otherRolled"`: the result of the die not chosen with `"chooseOne"`.
- Quantity `"dungeonsCompleted"`: the number of differently named dungeons you have completed. The same dungeon completed twice counts once.
- Condition `"completedDungeon"` (as `"if"`), or `{ "completedDungeon": "Name" }`: you have completed a dungeon, or the one with that name.

### Triggers
- `"youRollDice"`: whenever you roll one or more dice. It triggers once for the roll, not once for each die. The trigger amount is the
  highest kept result, plus the additions.
- `"youRollNatural20"`: once for each kept die showing 20.
- `"youRollHighestNatural"`: once for each kept die showing its highest face.
- `"youCompleteDungeon"`: whenever you complete a dungeon. Add `"fromGraveyard": true` to make it work from the graveyard too, for the
  player who completed the dungeon.

## Exile, treasure, rolls and blocks vocabulary

Keys for playing cards from exile and from other libraries, Treasure mana, rolls on entering and as a cost, fixed target counts and blocks
chosen by another player. All are API 74.

### Root keys
- `"firstExileSpellEachTurnHasCascade": true`: the first spell you cast from exile each turn has cascade. Each permanent you control with
  this key adds one cascade trigger to that spell.
- `"exilesYourDying": filter`: "If a [filter] you control would die, exile it instead." The filter is for the card that would die. For
  example `"exilesYourDying": { "subtype": "Warlock" }`.
- `"chooseOnEnter": "revealForCounters"` with `"enterReveal": filter` and `"entersWithCounters": N`: as this enters, if you control a
  matching permanent other than this one, it enters with N counters. Otherwise you may reveal one matching card from your hand (a choice
  of none or one); if you do, it enters with N counters. Without a reveal it enters without them.
- `"countersPerTreasureManaSpent": true`: other creatures you control enter with an additional +1/+1 counter for each mana from a Treasure
  spent to cast them. It works like `"countersPerArtifactManaSpent"`. A creature with the key doesn't count itself.

### Costs
- `"costReduction": { "amount": 0, "color": "{U}", "colorTimesAmount": true, "amountFrom": quantity }`: the cost is reduced by one {U} for
  each point of the quantity. Colored symbols of that color come off first, and the generic part comes off for any left over. For example
  `"amountFrom": { "spellsCast": { "types": ["instant", "sorcery"] } }`.
- `"costReductionPerTargetPower": true` on an activated ability: it costs {X} less, where X is the power of the creature it targets. Before
  targets are chosen, X is the greatest power among the creatures it could target (zero when there are none). For example
  `{ "cost": "{10}", "costReductionPerTargetPower": true, "targets": ["creature:you"], "effects": [{ "destroy": "target" }] }`.
- `"cost": "life:handSize"`: pay 1 life for each card in your hand. For example `{ "cost": "life:handSize", "effects": [{ "gainLife": 3 }] }`.
- `"cost": "rolldie:N"` (in a cost string, with the other parts): roll one die with N sides as part of paying the cost. The effects read the
  result as the quantity `"rolled"`. For example `{ "cost": "{6}, rolldie:8", "effects": [{ "gainLife": "rolled" }] }`.
- `"cost": "exile, exileEachNamed:A+B"`: exile this permanent, and one artifact you control for each name listed (the names are separated by
  `+`). A token effect with `"withTriggersOfExiledForCost": true` gets the triggered abilities of the cards exiled for the cost. For example
  `"cost": "{T}, exile, exileEachNamed:Gear Alpha+Gear Beta"`, and a `"tokens"` effect with `"withTriggersOfExiledForCost": true`.

### Mana for Class levels
- `"forClassLevels": true` in an `"extraMana"` option: the mana may also be spent to gain a Class level (a level-up ability), whatever the
  option's `"onlyFor"` says.
- `"grantsManaForClassLevels": true` on a static ability that grants mana (`"grantsMana"`): the granted mana may also be spent to gain a
  Class level.

### Triggers
- `"playerPlaysExiledWithThis"`: whenever a player plays a land or casts a spell from among the cards exiled with this permanent (see
  `"castExiledWithThis"` below). The trigger is for the player who played it, so its effects can use `"triggeredPlayer"`. The controller of
  the permanent controls the ability. For example `{ "trigger": "playerPlaysExiledWithThis", "effects": [{ "exileTop": 1, "who":
  "triggeredPlayer", "linked": true }] }`.
- `"youCastFromLibraryTopWithThis"`: whenever you cast a spell from the top of your library through a permanent with `"castFromLibraryTop"`.
  Its `"filter"`, if any, must match the spell. The effects act on that spell, for example `"spellGainsAbilities": "triggered"`.

### Conditions
- `"castOnlyIf": "beforeBlockers"`: the spell can be cast only before blockers are declared. That is when no combat has started yet this turn
  and it is before the postcombat main phase, or in the beginning of combat or the declare attackers step.
- `"if": "triggeredPlayerIsGranter"` on a triggered ability that was granted: the triggered player is the player who made the effect that
  granted the ability (for example the caster of the spell).

### Quantities
- `"treasureManaSpent"`: the mana from Treasure spent to cast the source, or to activate the ability.
- `"targetsTotalManaValue"`: the total mana value of the legal targets of the ability.
- `"tappedThisWayPower"`: the total power of the creatures tapped by a `"tapAnyNumber"` effect earlier in the same resolution. Power below
  zero counts as zero.
- `"yourSacrificedToughness"`: the total toughness of the permanents you controlled that were sacrificed earlier in the same resolution.

### Dice
- `"entersRollingCounters": { "die": N, "count": quantity }` (root key): as this enters, roll `count` dice with N sides. It enters with
  +1/+1 counters equal to the total. Nothing is rolled when the count is zero or less. The count is worked out with X as it was cast, so
  `"count": "X"` works. For example `{ "entersRollingCounters": { "die": 6, "count": "X" } }`.

### Effects
- `{ "youChooseBlocksThisTurn": true }`: until the end of this turn, the controller of the spell or ability chooses how the creatures of the
  defending players block, in place of each defending player except the controller. Use it with `"castOnlyIf": "beforeBlockers"`.
- `{ "playOneFromOutsideThisTurn": true }`: this turn, you may play one card you own from outside the game. Playing one clears the offer for
  the rest of the turn.
- `{ "lockAndPlayLibraryTop": subject }`: for each player the subject matches (usually a target opponent), that player can't cast spells this
  turn. You may play the top card of their library this turn, and spend mana as though it were mana of any color to do so. For example
  `"targets": ["opponent"]` with `{ "lockAndPlayLibraryTop": "target" }`. You see the top card of that library at any time meanwhile, and the board shows a button to play it.
- `{ "exchangeHandAndLibrary": true }`: your hand goes into your library and your library goes into your hand, then your library is shuffled.
- `{ "bounceHalfCreaturesOf": subject }`: the subject's player returns half the creatures they control to their owner's hand, rounded up.
  The controller of the spell or ability chooses which ones, unless all of them go back.
- `{ "eachRollsCantAttackHighest": N }`: each player, in turn order, rolls a die with N sides. Each opponent who had the highest result can't
  be attacked by this creature this combat. The effect does nothing if the creature has left the battlefield.
- `{ "exileSpellWithThisAsItResolves": true }`: in a trigger for a spell cast (for example `"trigger": "anyPlayerCastsSpell"`), the spell is
  exiled instead of going to a graveyard as it resolves. It is exiled with this permanent, so `"castExiledFreeAnyNumber"` with `"among":
  "exiledWithThis"` can cast it later.
- `"exiledWithThisToHand": filter` with `"upTo": quantity`: you choose up to that many cards exiled with this that match the filter, and they go
  to their owners' hands.
- `"tapAnyNumber": filter` with `"max": N`: tap up to N of the matching permanents. Without `"max"` it is any number.
- `"putFromHand": filter` with `"attachTo": subject`: the card that is put onto the battlefield is attached to the subject when it enters,
  as an Aura or Equipment is. The subject can be a player, for an Aura that enchants players.
- `"returnFromGraveyard"` with `"to": "battlefield"` and `"counters": quantity`: each card returned enters with that many +1/+1 counters.
  `"count"` can also be a quantity.
- `"returnFromGraveyardAll"` with `"to": "battlefield"`: every matching card goes onto the battlefield instead of into your hand.
- `"revealUntil"` with `"manaValue": quantity`: reveal until a card with exactly that mana value is found. The quantity is worked out as the
  effect resolves.
- `{ "become": subject, "ward": "{1}" }`: the subject has ward with that cost while the effect lasts.
- `"copy"` (a token copy) with `"enterCounters"`: the number of +1/+1 counters can also be a quantity.
- `{ "addManaCombination": N, "keepThisTurn": true }`: the mana stays in the pool until the end of the turn, and is not lost when the step or
  phase ends. It can be combined with `"onlyFor"`.
- `"castExiledFreeAnyNumber"` with `"totalManaValueAtMost": "X"`: the spells you cast this way have a total mana value of X or less, where X is
  the value announced for the cost.

### Permissions for cards exiled with a permanent
- `"castExiledWithThis"` with `"eachPlayer": true`: during each player's turn, the active player may cast the spells from among the cards
  exiled with this permanent, whoever owns them. Lands need `"play": true`, as with the other permissions.
- `"castExiledWithThis"` with `"anyColorMana": true`: mana of any color may be spent on those spells, as though it were mana of any color.
  {C} stays colorless.

### Targets and triggers (rules)
- A fixed number of targets (`"countOf"` with a number, not `"upTo"`): the spell or ability can be cast or activated only when at least that
  many legal targets exist.
- `"trigger": "endOfCombat"` on an emblem: the emblem's end-of-combat triggers trigger, as the triggers of permanents do.

## Precincts vocabulary

Keys for a block about coin flips and rolls, names and sweeps, planeswalkers and graveyards, counters, auras and lands. All are API 76.

### Root keys
- `"youCantCastNoncreatureSpells": true`: you can't cast noncreature spells.
- `"youCantPlayFromHand": true`: you can't play lands or cast spells from your hand.
- `"opponentsNoncreatureSpellsUpToTheirLands": true`: each opponent of the controller can't cast noncreature spells with mana value
  greater than the number of lands that opponent controls. The limit is checked again once X is announced.
- `"graveyardCardsUntargetableByOpponents": filter`: cards in graveyards that match the filter can't be the targets of spells or
  abilities the controller's opponents control. For example `{ "types": ["land"] }`. The filter's controller part is ignored.
- `"opponentsCantPlayLandsFromGraveyards": true`: the controller's opponents can't play land cards from graveyards.
- `"mayRevealFirstDrawEachTurn": true`: as you draw your first card each turn, you may reveal it (yes or no). Each permanent you control
  with this key asks. A card revealed this way fires the permanent's `"youRevealFirstDraw"` triggers, with the card as the trigger's
  subject. For example `{ "trigger": "youRevealFirstDraw", "filter": { "types": ["instant", "sorcery"] }, "effects": [...] }`.
- `"preventsDamageRemovingThatManyCounters": true`: damage that would be dealt to this creature while it has a +1/+1 counter on it is
  prevented, and that many +1/+1 counters are removed from it instead. For example `{ "entersWithCounters": "X",
  "preventsDamageRemovingThatManyCounters": true }`.
- `"entersUnderOpponentsControl": true`: as this enters, its controller chooses an opponent, and that opponent controls it.
- `"yourInstantSorcerySpellsHaveDeathtouch": true`: instant and sorcery spells you control have deathtouch while they are on the stack.
- `"entersMayReturn": { "filter": filter, "counters": N }`: as this enters, you may return a permanent you control that matches the filter
  to its owner's hand. If you do, this enters with N +1/+1 counters. For example `{ "entersMayReturn": { "filter": { "not": ["land"] },
  "counters": 1 } }`.
- `"combatDamageToPlayersCountersAndMill": true`: if this would deal combat damage to a player, put that many +1/+1 counters on this
  instead, and that player mills that many cards.
- `"landManaBonus": "yourLandSameType"`: whenever you tap a land you control for mana, add one mana of any type that land produced.

### Effects
- `{ "flipCoinForEach": filter, "heads": [effects], "tails": [effects] }`: flip a coin for each permanent that matches the filter. The
  `"heads"` effects happen once, with the permanents whose coin came up heads as "found"; the `"tails"` effects happen once in the same
  way. Nobody calls the flips. If you have the replacement that makes the first coin flip each turn come up heads, and this is the turn's
  first flip, all of these coins come up heads.
- `{ "flipUntilYouLose": true }`: flip coins until you lose a flip. The flips you won are the quantity `"coinFlipsWon"`.
- `{ "opponentLeavesInGraveyard": N, "of": subject }`: the subject's cards in graveyards are the cards. If there are more than N, an
  opponent of the controller's choice chooses N of them to stay in the graveyard, and the rest go to their owners' hands. With N or fewer,
  all of them stay. For example `{ "opponentLeavesInGraveyard": 2, "of": "eachTarget" }`.
- `{ "exileOnResolutionThenToHand": true }`: in the effects of a trigger for a spell (such as `"castSpell"`), the spell is exiled instead of
  going to its graveyard as it resolves, and it returns to its owner's hand at the beginning of the next end step. If the spell also has
  flashback, buyback or rebound, its controller chooses yes or no.
- `{ "reanimateOneOfEach": [filter, filter, ...] }`: for each filter in order, the controller chooses one card in their graveyard that
  matches it. A filter with no card left is skipped, and a card can't be chosen twice. The chosen cards enter the battlefield together. For
  example one filter for mana value 1, then one for mana value 2, then one for mana value 3, each with `"types": ["creature"]`.
- `{ "youChooseAttackersThisTurn": true }`: until the end of this turn, the controller of the spell or ability chooses which creatures
  attack, when that player isn't the active player. The active player still chooses what each attacker attacks, when there are two or more
  things to attack.
- `{ "revealTopOpponentChooses": N, "restCounter": "kind" }`: reveal the top N cards of your library. If there are more than one, an
  opponent of your choice chooses one of them to put into your hand. The others are exiled, each with a counter of that kind. For example
  `"restCounter": "silver"`.
- `{ "putExiledIntoHand": filter }`: put a card you own that matches the filter from exile into your hand. You choose when more than one
  matches. For example `{ "putExiledIntoHand": { "hasCounterKind": "silver" } }`.
- `{ "revealHandForChosenName": subject, "effects": [effects] }`: each player the subject matches reveals their hand. If a card with the
  name chosen by this source (`"chooseCardName": true`) is in a hand revealed this way, the effects happen for that player. For example
  `{ "revealHandForChosenName": "opponents", "effects": [{ "gainLife": 5 }] }`.
- `{ "redirectDamage": N, "from": "target", "to": "target2" }`: the next N damage that would be dealt to the `"from"` creature this turn,
  from any source, is dealt to the `"to"` target instead. Without `"from"` the source is chosen as the effect resolves.

### Options of existing effects
- `{ "castCopy": subject, "inPlace": true, "costLess": N }`: the card copied stays where it is. The copy is cast for its costs, alternative
  ones included, less N generic mana. For example `{ "castCopy": "triggered", "inPlace": true, "costLess": 2 }`.
- `{ "exileUntilLeaves": subject, "andSameName": filter, "castable": true }`: the exile lasts until the source leaves the battlefield. The
  other permanents that match the filter, that the same player controls and that have the same name as the subject, are exiled too. With
  `"castable"`, the controller of the effect may cast it while it stays exiled, spending mana of any type.
- `{ "flicker": subject, "withCounter": "+1/+1", "counterIfCreature": true }`: the counter is put on only when the card returns as a
  creature.
- `{ "exileGraveyard": subject, "filter": filter, "castableThisTurn": true }`: the exiled cards (those matching the filter, if any) may be
  cast by you this turn, spending mana of any type. They can't be played as lands.
- `{ "exileChosenFromHandOrGraveyard": subject, "filter": filter, "noCasting": true }`: the chosen card is exiled, and nobody may cast it.
  Without `"noCasting"`, you may cast it while it stays exiled, spending mana of any type.
- `{ "copyForEachOtherCreatureItCouldTarget": filter, "chooseOne": true }`: the filter says which creatures count. With `"chooseOne"`,
  the controller chooses one of those creatures, and one copy is made that targets it. Without it, a copy is made for each of them.
- `{ "reanimate": subject, "matching": filter }`: of the cards it puts onto the battlefield, only the ones that match the filter do so.
- `{ "removeUpToCounters": N, "from": "target" }` with a player as the target: the controller chooses how many poison, energy and
  experience counters to remove from that player, up to N in all. N can be a quantity.
- `{ "cantBlockThisTurn": filter }` with `"maxPowerFrom": quantity` in the filter: the matching creatures with power at or below the
  quantity can't block. The quantity is worked out as the effect resolves. For example `{ "cantBlockThisTurn": { "types": ["creature"],
  "controller": "opponent", "maxPowerFrom": { "countersAmong": { "types": ["creature"], "controller": "you" }, "kind": "+1/+1" } } }`.
- `{ "counter": "target", "exileIfCountered": true }`: on a plain counterspell, the countered spell is exiled instead of going to its
  owner's graveyard.
- `"extraMana"` option with `"yourLandsWithSubtype": "Gate"` (and `"yourLands": true`): the mana is of any type that one of your lands with
  that subtype could produce.
- `"emblem"` effect with `"castFromGraveyardExiling": filter`: the emblem's controller may cast the spells that match the filter from their
  graveyard. A spell cast this way that would go to the graveyard is exiled instead.

### Quantities
- `{ "ownedInExile": filter, "by": subject }`: the cards you own in exile that match the filter. With `"by"`, the owner is the first player
  the subject names.
- `{ "discarded": filter, "by": subject }`: the cards discarded earlier in the same resolution that match the filter and whose owner is one
  of the players the subject names.
- `"totalManaValueOf": subject`: the total mana value of the cards the subject names.
- `{ "affectedControls": filter }`: the number of permanents that match the filter and that each affected player controls, counted for
  that player. Combine it with `"halfUp"` or `"halfDown"`, for example `{ "halfUp": { "affectedControls": filter } }`.

### Conditions
- `"spectaclePaid"`: the spell's spectacle cost was paid (rule 702.137), for the spell and for the permanent it becomes. For example
  `"if": "spectaclePaid"` on an enters trigger.
- `"surveilledThisTurn"`: you have surveilled this turn. For example `"while": "surveilledThisTurn"` on a static ability.
- `"enteredOrCastFromLibrary"`: the card entered from your library or was cast from it. For example `"if": "enteredOrCastFromLibrary"`
  inside an effect, with `"then"` and `"else"` lists.
- `"beforeAttackers"`: before attackers are declared, on any player's turn. For example `"castOnlyIf": "beforeAttackers"`.

### Triggers
- `"permanentDiesOrExiled"`: a permanent that matches the trigger's filter dies, or is put into exile from the battlefield. The filter can
  use `"attachedToSource": true` for the permanent the source is attached to. For example `{ "trigger": "permanentDiesOrExiled", "filter":
  { "controller": "any", "attachedToSource": true }, "effects": [{ "reanimate": "triggered" }] }`.
- `"youPayLife"`: whenever you pay life. `"triggerAmount"` is the life paid.
- `"opponentAttacksYourPlaneswalker"`: an opponent attacks a planeswalker you control. The attacking player is `"triggeredPlayer"`, and
  `"triggerAmount"` is the number of creatures attacking that planeswalker.
- `"playerActivatesAbility"`: whenever any player activates an ability that isn't a mana ability. `"triggeredPlayer"` is that player. For
  example `{ "trigger": "playerActivatesAbility", "effects": [{ "damage": 1, "to": "triggeredPlayer" }] }`.

### Static abilities and keywords on spells
- A static with `"otherCreaturesAbilities": filter`, for example `{ "static": { "affects": "self", "otherCreaturesAbilities": { "types":
  ["creature"], "hasCounterKind": "+1/+1" } } }`: this has all the activated abilities of each other creature that matches the filter, whoever
  controls it.
- `{ "spellsHaveReplicate": filter, "cost": "manaCost" }` as an ability: each spell you cast that matches the filter has replicate. With
  `"cost": "manaCost"` the replicate cost is the spell's own mana cost. Any other `"cost"` is a mana cost.

### Mana riders
- `"rider": "CreatureGainsRiot"` on an `"extraMana"` option, or on `"addManaAnyColor"` or `"addManaColorsAmong"`: mana spent on a creature
  spell gives that creature riot.
- `"rider": "MulticoloredCreatureEntersWithCounter"` on the same places: mana spent on a multicolored creature spell gives that creature an
  additional +1/+1 counter for each such mana.

### Filters
- `"notPutThereThisCombat": true`: a card in a graveyard that wasn't put there this combat.
- `"hasNonManaActivatedAbility": true`: a permanent with an activated ability that isn't a mana ability.

### Targets and subjects
- `{ "kind": "ability", "activatedOnly": true }`: a target that is an ability. With `"activatedOnly"` it must be an activated ability.
- `{ "kind": "permanentOrGraveyardCard", "controller": ..., "filter": filter }`: a permanent or a card in a graveyard. The filter applies to
  both. Creature-or-graveyard-card targets also respect the `"graveyardCardsUntargetableByOpponents"` root key.
- `"targetRule": "shareCreatureType"`: the targets must all share one creature type. A target that would not share one with the others
  can't be chosen.
- A subject `{ "each": filter, "targetAndSharingColor": true }`: the target at that position, and each other permanent that matches the
  filter and shares a color with it.

### Keywords
- Afterlife, Spectacle and Transmute do nothing by themselves. The script carries the rule. For Afterlife, the script's dies trigger makes
  the Spirit tokens. For Spectacle, the root key `"spectacle"` gives the cost, and `"spectaclePaid"` is the condition on the trigger.
- Transmute is an activated ability from the hand, at sorcery speed, that searches for a card with the same mana value. For example
  `{ "cost": "{1}{B}{B}, discardThis", "sorcery": true, "effects": [{ "search": filter, "manaValueIs": { "manaValue": "self" } }] }`.

### Counter kinds
- `"silver"`: a counter kind that has no rule of its own. The card that uses it says what it does, for example the `"restCounter"` of
  `revealTopOpponentChooses`.

## Mutate and merged permanents vocabulary

Mutate (rule 702.140) and permanents made of several cards (rule 731). All are API 77.

### Root keys
- `"mutateFromGraveyard": true`: you may cast this card from your graveyard using its mutate ability.
- The mutate cost comes from the printed `Mutate {cost}` line, with no key. The cast is offered only when a non-Human creature with
  the same owner as the spell can be chosen, and that creature is its target (rule 702.140a).

### Behavior
- A mutating creature spell that resolves doesn't enter the battlefield. The controller chooses whether it goes on top of the creature
  or under it. The top card gives the name, types, mana cost, color, power and toughness. Every card keeps its abilities.
- The creature stays the same permanent, with its counters, damage and attachments. The number of times it has mutated is kept
  (quantity `"timesMutated"`).
- When the permanent leaves the battlefield, its other cards go with it, to the same zone (a token part ceases to exist). A
  commander part may go to the command zone instead. Cards put into a library are put in the order their owner chooses.
- Transforming a merged permanent turns each of its double-faced cards. A merged permanent with a double-faced card can't be turned
  face down.

### Triggers, filters and quantities
- `"mutates"`: whenever this creature mutates. Every card of the merged permanent that has it triggers.
- `"creatureMutates"` with a `"filter"`: whenever a creature matching the filter mutates, seen by the card with the ability. Without a
  filter it is the same as `"mutates"`.
- Filter `"hasMutate": true`: the card has a mutate cost.
- Quantity `"timesMutated"`: how many times this permanent has mutated.

## Apex vocabulary

Keys for a block about counters, cycling, combat limits, copies and mana spending, flickers, and cards in graveyards. All are API 77.

### Card-wide keys
- `"entersWithCounterChoice": [kinds]`: as it enters, you choose a counter from among these kinds (rule 614.12). With
  `"entersWithCounterChoices": N` you choose N different ones (1 when absent).
- `"preventsNoncombatDamageToSelfForCounters": true`: noncombat damage to it is prevented, and a +1/+1 counter goes on it for each
  1 damage prevented this way.
- `"yourCreaturesLethalDamageByPower": true`: lethal damage to creatures you control is decided by their power, not their toughness.
- `"cyclingDrawsCastSharedTypeInstead": true`: if a cycling ability of another nonland card would draw you a card, instead exile cards
  from the top of your library until one shares a card type with the cycled card. You may cast that card without paying its mana cost.
- `"firstCyclingEachTurnFree": true`: you may pay {0} rather than the cycling cost of the first card you cycle each turn.
- `"playersCantCastChosenCardType": true`: no player can cast spells of the card type chosen as it entered.
- `"oneAttackerEachCombat": true` and `"oneBlockerEachCombat": true`: no more than one creature can attack, or block, each combat.
- `"copiesOfYourSpellsPlusOne": true`: when an effect copies one of your spells, it makes one more copy. You may choose new targets
  for it.
- `"spendAnyColorOnOwnAbilities": true`: you may spend mana as though it were mana of any color to pay the activation costs of its
  abilities.
- `"choosesColorAsAttached": true`: as it becomes attached to a creature, you choose a color.
- `"playsCardsYouExiledWithCounter": { "kind": "fetch", "spells": filter }`: you may play lands, and cast the spells that match the
  filter, from among cards you exiled that have a counter of that kind. You may spend mana as though it were mana of any color for them.

### Effects
- `{ "randomMissingCounter": [kinds], "what": subject }`: choose at random a kind from the list that the subject doesn't have, and
  put a counter of that kind on it. `"what"` defaults to this card.
- `{ "flickerAnyNumber": filter }`: exile any number of permanents that match the filter. They return at the beginning of the next end step.
- `{ "moveAnyCountersFromAmong": filter, "to": subject }`: move any number of counters of any kinds, the number of each chosen, from the
  matching permanents onto the subject.
- `{ "revealTopOnePerKeyword": N, "keywords": ["Flying", …] }`: reveal the top N cards. For each keyword in turn, choose a revealed card
  with it. One chosen card goes onto the battlefield, the other chosen cards go to your hand, and the rest go to your graveyard.
- `{ "keywordCountersForGraveyard": [kinds] }`: for each keyword counter kind in the list, if a creature card in your graveyard has that
  keyword, put a counter of that kind on a creature you control, chosen each time.
- `{ "protectionFromPlayerUntilYourNextTurn": subject }`: you and planeswalkers you control gain protection from the subject player until
  your next turn.
- `{ "bounceUnlessControllerHasYouDraw": subject }`: return the subject to its owner's hand unless its controller has you draw a card.
  Each controller decides in turn order. The draws happen first, then the cards that weren't drawn for return together.
- `{ "eachChoosesFromGraveyardForYou": filter, "who": subject }`: each player in `"who"` (`"opponents"` when absent) chooses a card in their
  graveyard that matches the filter, and you put those cards onto the battlefield under your control.

### Counter kinds
- `"foreshadow"` and `"fetch"`: counter kinds with no rule of their own. The card that uses them says what they do. `"fetch"` is the kind
  of `"playsCardsYouExiledWithCounter"`.

## Options of existing keys (API 77)

### Filters
- `"oddManaValue": true`: the mana value is odd (the pair of `"evenManaValue"`).
- `"noXInCost": true`: the mana cost has no {X}.
- `"greaterManaValueThanExiled": true` (on the filter of `revealUntil`): the mana value is greater than that of the card the effect
  before it exiled last, as it last existed. With nothing exiled, nothing is found.
- `"blockingTriggered": true` (on the filter of `sacrifice`): the creature sacrificed is blocking the attacking creature the trigger is
  about. On `tokens` it is the token that enters blocking that creature.

### Costs and abilities
- Reduction `{ "abilityCost": { "sources": filter, "amount": N, "cyclingOnly": true } }`: the reduction applies to cycling only. It also
  reduces the cycling of cards in your hand, not only the cycling of the permanents that give it.
- The same reduction with `"notManaAbilities": true`: it doesn't apply to mana abilities, or to suspend, foretell or plot costs.
- Activated ability `"onlyAttackedPlayer": true`: it can be activated only while its source attacks the player who would activate it
  (not a planeswalker).

### Statics
- `"minimumBlockers": N`: the creatures it gives can be blocked only by N or more creatures.
- `"protectionFromChosenParity": true`: the affected permanents have protection from anything whose mana value has the parity its
  source chose (`"chooseParity"`).
- `"keywordsFromGraveyards": true`: the affected creatures have the keywords of the creature cards in all graveyards. The keywords
  `"Landwalk"` and `"Protection"` of `"keywordsFromExiled"` work here too, for the graveyards' creature cards.
- `"keywordsFromExiled"` takes `"Landwalk"` (any landwalk keyword) and `"Protection"` (the protection keywords of the cards exiled with
  the source, and hexproof too unless `"keywordsFromGraveyards"` is set).
- `"allLandsAbilities": true`: the abilities this static gives go to every other land, whoever controls it.

### Triggers
- `"nth": N` on `tokensCreated`: the trigger fires only when its controller creates tokens for the Nth time that turn, whatever the
  tokens were. The filter still has to match one of those tokens.
- `"fromGraveyard": true` on a `"yourEndStep"` trigger: it works from the graveyard too.

### Effects
- `{ "revealUntil": filter, "rest": "exile" }`: the other revealed cards stay in exile.
- `{ "addManaCombination": N, "types": "{C}" }`: `"types"` lists the mana types to choose from, as `"any"` or mana symbols. `"{C}"` is
  colorless only.
- `{ "search": filter, "underControlOf": subject }`: the found card enters under the control of the player the subject names.
- `{ "reselectAttack": subject, "playersOnly": true }`: the new defender must be a player, not a planeswalker.
- `"mayPlayUntilEndOfNextTurn": true` on `exile`: you may play the card, a land too and not only cast it, until the end of your next turn.

### Subjects and quantities
- Subject `"tappedForCost"`: the creatures tapped for the spell's or ability's `"additionalTapAny"` cost.
- Quantity `"cycledThisTurn"`: the number of cards you cycled this turn.
- Quantity `"destroyedThisWayTheirs"`: how many of the permanents destroyed this way the affected player controlled (you, when no
  player is affected).
