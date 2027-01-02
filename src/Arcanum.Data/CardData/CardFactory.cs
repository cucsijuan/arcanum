// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.RegularExpressions;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Mana;

namespace Arcanum.Data.CardData;

public enum CardSupport
{
    /// <summary>Everything on the card is understood by the engine.</summary>
    Full,
    /// <summary>The card has rules the engine can't run yet (no script, unsupported keyword or layout).</summary>
    Unsupported,
}

/// <summary>Turns imported <see cref="CardRecord"/>s into engine <see cref="CardDefinition"/>s.</summary>
public static partial class CardFactory
{
    /// <summary>Land types with an intrinsic mana ability (rule 305.6).</summary>
    private static readonly Dictionary<string, ManaType> BasicLandTypes = new(StringComparer.Ordinal)
    {
        ["Plains"] = ManaType.White, ["Island"] = ManaType.Blue, ["Swamp"] = ManaType.Black,
        ["Mountain"] = ManaType.Red, ["Forest"] = ManaType.Green,
    };

    // A meld card is a card with one face; the combined back face is a record of its own (linked by CardDatabase).
    private static readonly HashSet<string> SingleFaceLayouts = new(StringComparer.Ordinal) { "normal", "token", "saga", "meld", "mutate", "class", "case", "leveler", "prototype" };

    /// <summary>
    /// Keyword actions and ability words the card source lists as keywords but that only label rules text a card
    /// script spells out (scry, raid...). A card with them is supported once it has a script.
    /// </summary>
    private static readonly string[] ScriptedKeywords =
    {
        "Scry", "Surveil", "Collect evidence", "Cloak", "Suspect", "Earthbend", "Airbend", "Waterbend", "Firebending", "Fight", "Mill", "Treasure", "Food", "Investigate",
        "Raid", "Landfall", "Morbid", "Threshold", "Ferocious", "Hexproof from", "Affinity", "Double", "Formidable", "Alliance", "Crew", "Protection", "Vivid",
        "Amass", "Recruit", "Gift", "Behold", "Landwalk", "Goad",
        "Revolt", "Delirium", "Battalion", "Fateful hour", "Spell mastery", "Addendum", "Regenerate", "Triple", "Populate", "Exert",
        "Secret council", "Will of the council", "Council's dilemma", "Tempting offer", "Transform",
        "Afterlife", // the script's dies trigger creating the Spirit tokens (rule 702.135a)
        "Emerge", // the script's "emerge" cost (rule 702.119)
        "Bloodthirst", // the script's "entersWithCounters" (and "entersWithCountersIf" for a number) (rule 702.54)
        "Prowl", // the script's "spellsHaveProwl" (rule 702.76)
        "Lieutenant", "Enrage", "Celebration", "Pack tactics", "Imprint", "Living weapon", "Backup", "Proliferate", "Discover", "Read ahead",
        "Reconfigure", // the script's attach ("reconfigure": true) and "unattach" abilities (rule 702.151)
        "Endure", // a keyword action: the script's "endure" effect
        "Face a dilemma", // the script's "youFaceDilemma" trigger and "facedDilemmaThisTurn" condition
        "Assimilate", // a keyword action: the script's "assimilate" effect
        "Seek", // an ability word: the script's "draw" trigger with "nth": 2
        "Role token", // the script's Aura token with the Role subtype (one Role per controller on a permanent, rule 303.7)
        "Solved", // a Case: the script's end-step "solve" trigger and its "solved" conditions (rule 719.3)
        "Tiered", "Spree", // the script's modes carry their additional costs (rules 702.183, 702.172)
        "Entwine", // the script's "entwine" cost: all modes may be chosen for it (rule 702.42)
        "Meld", // the script's "meld" effect, with "meldsWith" and "meldInto"
        "Boast", "Spectacle", "Surge", "Overload", "Revolt", "Eminence", "Commander ninjutsu", "Ninjutsu", // scripted (activation limits, alternative costs)
        "Renown", // its trigger and the renowned designation come from the script (rule 702.112)
        "Venture into the dungeon", // the script's "venture" effect (rule 701.49)
        "Support", "Adapt", "Bolster", "Monstrosity", "Explore", "Connive", "Incubate", "Forage", // keyword actions: the script's effects (targets for support)
        "Prepared", "Empower Jace", // the script's "entersPrepared", "becomePrepared" and "empowerJace"
        "Power-up", // an activated ability the script marks "powerUp" (activate only once; cheaper the turn the permanent entered)
        "Exhaust", // an activated ability the script marks "onlyOnce" (rule 702.177: activate each exhaust ability only once)
        "Companion", // the script's "companion" deck condition (revealed before the game, put into the hand for {3})
        "Manifest", // the script's "manifest" effect (face-down 2/2; a creature card turns face up for its mana cost)
        "Manifest dread", // the script's "manifestDread" effect (rule 701.62)
        "Transmute", // an activated ability from the hand that searches for a card of the same mana value (rule 702.53)
        "Retrace", // the script's "graveyardCastCost": discard a land card (rule 702.81)
        "Graft", // the script's "entersWithCounters" and its "another creature enters" trigger with "moveCounters" (rule 702.58)
        "Eerie", "Survival", // ability words: the script's "youFullyUnlockRoom" / "yourSecondMainPhase" triggers
        "Clash", // the script's "clash" effect with "ifWin" / "else"
        "Champion", // the script's "champion" enters trigger, its "returnLinkedExiled" leaves trigger and "championed" triggers
        "Blight", // the script's "blight" cost or effect (put N -1/-1 counters on a creature you control)
        "Detain", // the script's "Can't attack" / "Can't block" and "cantActivateThisTurn" with "untilYourNextTurn" (rule 701.35)
        "Afflict", // the script's "becomesBlocked" trigger: the defending player loses N life (rule 702.130a)
        "Craft", // the script's "craft" ability (rule 702.167)
        "Descend", "Fathomless descent", // ability words: conditions and quantities over the permanent cards in your graveyard
        "Level up", // the script's level up ability (a level counter as a sorcery) and its level statics (rule 711)
        "Blitz", // the script's "blitz" cost (with "blitzExtra", "blitzFromGraveyard")
        // Keywords a script turns on with a card-wide rule ("multikicker": "{2}", "storm": true …).
        "Dethrone", "Hideaway", "Heal", "Aftermath", "Fuse",
        "Devour", "Amplify", "Multikicker", "Replicate", "Escalate", "Improvise", "Myriad", "Squad", "Dash", "Warp", "Sneak", "Splice", "Miracle", "Madness", "Cleave", "Awaken", "For Mirrodin!", "Storm", "Undaunted", "Delve", "Conspire",
        // Pairing rules for two commanders (deck construction); "Partner with" also has a trigger derived below.
        "Partner", "Partner with", "Friends forever", "Choose a background", "Doctor's companion",
    };

    /// <summary>Keywords the engine implements. Grows as keyword support lands.</summary>
    /// <remarks>Includes keywords whose rules this factory derives from rules text (Equip, Enchant). Read-only: cards are made on several threads at once.</remarks>
    public static IReadOnlySet<string> SupportedKeywords { get; } =
        new HashSet<string>(Engine.Cards.Keywords.SupportedNames.Concat(new[] { "Equip", "Enchant", "Kicker", "Flashback", "Disturb", "Jump-start", "Jump", "Ward", "Job select", "Convoke", "Unearth", "Rebound", "Foretell", "Plot", "Bargain", "Mayhem", "Teamwork", "Morph", "Megamorph", "Disguise", "Impending", "Offspring", "Evoke", "Encore", "Compleated", "Escape", "Toxic", "Vanishing", "Ravenous", "Mobilize", "Harmonize", "Beam me up", "Fabricate", "Eternalize", "Embalm", "Suspend", "Demonstrate", "Dredge", "Increment", "Paradigm", "Epic", "Offering", "Casualty", "Devoid", "Echo", "Cumulative upkeep", "Gravestorm", "Bestow", "Mutate", "Station", "Web-slinging", "Sunburst", "Modular", "Saddle", "Cipher", "Reinforce", "Scavenge", "Outlast", "Bushido", "Fading", "Annihilator", "Soulshift", "Recover", "Buyback", "Prototype", "Tribute", "Ingest" }).Concat(ScriptedKeywords),
            StringComparer.OrdinalIgnoreCase);

    /// <summary>Why <see cref="Create"/> finds the card unsupported (for tools): each failed requirement, by face.</summary>
    public static IReadOnlyList<string> Explain(CardRecord record, Scripts.CardScript? script)
    {
        var reasons = new List<string>();
        _reasons = reasons;
        try { Create(record, script); }
        finally { _reasons = null; }
        return reasons;
    }

    [ThreadStatic] private static List<string>? _reasons;

    private static bool Note(bool ok, CardRecord record, string what)
    {
        if (!ok) _reasons?.Add($"{record.Name}: {what}");
        return ok;
    }

    /// <summary>
    /// The name <see cref="Create"/> gives the card's definition, known without making it: the first face's for a card
    /// that is its first face (an adventurer, a preparation card, a double-faced card), else the card's own.
    /// </summary>
    public static string NameOf(CardRecord record) =>
        record.Layout is "adventure" or "prepare" or "transform" or "modal_dfc" or "flip" && record.Faces.Count == 2 ? record.Faces[0].Name : record.Name;

    /// <summary>The mana cost <see cref="Create"/> gives the definition of a card of a single face.</summary>
    internal static ManaCost CostOf(CardRecord record)
    {
        TryParseCost(record.ManaCost, out var cost);
        return cost;
    }

    /// <param name="script">The card's ability script from the content module, if it has one.</param>
    public static (CardDefinition Definition, CardSupport Support) Create(CardRecord record, Scripts.CardScript? script = null)
    {
        if (record.Layout == "adventure" && record.Faces.Count == 2) return CreateAdventurer(record, script);
        if (record.Layout == "prepare" && record.Faces.Count == 2) return CreatePreparationCard(record, script);
        if (record.Layout == "split" && record.Faces.Count == 2) return CreateSplit(record, script);
        if (record.Layout == "transform" && record.Faces.Count == 2) return CreateTransforming(record, script);
        if (record.Layout == "flip" && record.Faces.Count == 2) return CreateFlipCard(record, script);
        if (record.Layout == "modal_dfc" && record.Faces.Count == 2)
        {
            var (modal, modalSupport) = CreateTransforming(record, script);
            return (modal with { IsModalDoubleFaced = true }, modalSupport);
        }
        var (supertypes, types, subtypes) = TypeLine.Parse(record.TypeLine);
        var tapForMana = subtypes.Where(BasicLandTypes.ContainsKey).Select(t => BasicLandTypes[t]).ToList();
        tapForMana.AddRange(ManaAbilityTypes(record.OracleText));
        tapForMana = tapForMana.Distinct().ToList();

        bool costOk = TryParseCost(record.ManaCost, out var cost);
        var (derivedAbilities, enchant, entersTapped) = DeriveFromText(record.OracleText);
        var derived = DeriveCosts(record.OracleText);
        int? power = ParseStat(record.Power, out bool powerOk);
        int? toughness = ParseStat(record.Toughness, out bool toughnessOk);
        bool station = record.Keywords.Contains("Station", StringComparer.OrdinalIgnoreCase);
        // A station card's power/toughness box belongs to a station symbol: the card has no power or toughness except
        // through that symbol's static ability, which the script spells out (rule 721.2b, 721.2c).
        if (station) power = toughness = null;

        var definition = new CardDefinition
        {
            Name = record.Name,
            OracleId = record.OracleId,
            ManaCost = cost,
            NoManaCost = record.ManaCost.Length == 0 && record.Faces.Count == 0 && (types & CardType.Land) == 0,
            Types = types,
            Supertypes = supertypes,
            Subtypes = subtypes,
            Power = power,
            Toughness = toughness,
            Loyalty = int.TryParse(record.Loyalty, out int loyalty) ? loyalty : null,
            OracleText = record.OracleText,
            ColorIdentity = record.ColorIdentity,
            Keywords = PrintedKeywords(record),
            TapForMana = tapForMana,
            Spell = WithTokenImages(script?.Spell, record.RelatedTokens),
            Abilities = derivedAbilities.Concat((script?.Abilities ?? Array.Empty<Engine.Abilities.AbilityDefinition>()).Select(a => WithTokenImages(a, record.RelatedTokens)!)).ToList(),
            EnchantTarget = script?.Aura ?? enchant,
            EntersTapped = entersTapped || (script?.EntersTapped ?? false),
            EntersWithCounters = script?.EntersWithCounters ?? 0,
            Kicker = derived.Kicker,
            Kicker2 = derived.Kicker2,
            Flashback = derived.Flashback,
            ThisExiledInsteadOfGraveyard = record.OracleText.Split('\n').Any(l => ExilesItselfInstead(l, record.Name)),
            Foretell = ForetellCost(record.OracleText),
            Mayhem = KeywordLineCost(record.OracleText, MayhemLine()),
            Buyback = KeywordLineCost(record.OracleText, BuybackLine()),
            Fading = KeywordLineNumber(record.OracleText, FadingLine()) ?? 0,
            // A land's mayhem (no cost): it can be played from the graveyard the turn it was discarded.
            LandMayhem = record.TypeLine.Contains("Land") && ReminderText().Replace(record.OracleText, "").Split('\n').Any(l => l.Trim() == "Mayhem"),
            OptionalAdditionalCost = KeywordInstances(record.OracleText, "Bargain") > 0 ? BargainCost
                : KeywordLineNumber(record.OracleText, TeamworkLine()) is int teamwork and > 0 ? new Engine.Abilities.ExtraCost { CrewPower = teamwork, Teamwork = true } : null,
            Morph = KeywordLineCost(record.OracleText, MorphLine()) ?? KeywordLineCost(record.OracleText, MegamorphLine())
                ?? (MorphRevealsColor(record.OracleText) is null && MorphReturns(record.OracleText) is null ? null : ManaCost.Zero),
            MorphRevealsColor = MorphRevealsColor(record.OracleText),
            MorphExtraCost = MorphReturns(record.OracleText),
            Megamorph = KeywordLineCost(record.OracleText, MegamorphLine()) is not null,
            Disguise = KeywordLineCost(record.OracleText, DisguiseLine()),
            Impending = KeywordLineCost(record.OracleText, ImpendingLine()),
            Bestow = KeywordLineCost(record.OracleText, BestowLine()),
            Mutate = KeywordLineCost(record.OracleText, MutateLine()),
            Prototype = ReminderText().Replace(record.OracleText, "").Split('\n').Select(l => PrototypeLine().Match(l.Trim())).FirstOrDefault(m => m.Success) is { } proto
                ? new Engine.Cards.PrototypeFace(ManaCost.Parse(proto.Groups["cost"].Value), int.Parse(proto.Groups["p"].Value), int.Parse(proto.Groups["t"].Value)) : null,
            Offspring = KeywordLineCost(record.OracleText, OffspringLine()),
            Harmonize = KeywordLineCost(record.OracleText, HarmonizeLine()),
            BeamMeUp = KeywordLineCost(record.OracleText, BeamMeUpLine()),
            Warp = KeywordLineCost(record.OracleText, WarpLine()), // a script's "warp" still overrides it
            WarpLife = WarpLifeCost(record.OracleText),
            Sneak = KeywordLineCost(record.OracleText, SneakLine()), // a script's "sneak" still overrides it
            WebSlinging = KeywordLineCost(record.OracleText, WebSlingingLine()),
            Dredge = KeywordLineNumber(record.OracleText, DredgeLine()) ?? 0,
            SpliceOntoArcane = record.OracleText.Contains("Splice onto Arcane", StringComparison.Ordinal),
            Casualty = KeywordLineNumber(record.OracleText, CasualtyLine()) ?? 0,
            // Keywords the text states in full: a script may still give its own.
            Storm = KeywordInstances(record.OracleText, "Storm") > 0,
            Delve = KeywordInstances(record.OracleText, "Delve") > 0,
            Improvise = KeywordInstances(record.OracleText, "Improvise") > 0,
            Undaunted = KeywordInstances(record.OracleText, "Undaunted") > 0,
            Conspire = KeywordInstances(record.OracleText, "Conspire") > 0,
            Devour = KeywordLineNumber(record.OracleText, DevourLine()) ?? 0,
            Dash = KeywordLineCost(record.OracleText, DashLine()),
            Miracle = KeywordLineCost(record.OracleText, MiracleLine()),
            Madness = KeywordLineCost(record.OracleText, MadnessLine()),
            Replicate = KeywordLineCost(record.OracleText, ReplicateLine()),
            Spectacle = KeywordLineCost(record.OracleText, SpectacleLine()),
            Overload = KeywordLineCost(record.OracleText, OverloadLine()),
            Emerge = KeywordLineCost(record.OracleText, EmergeLine()),
            Splice = KeywordLineCost(record.OracleText, SpliceLine()),
            Escalate = KeywordLineCost(record.OracleText, EscalateLine()),
            Devoid = record.Keywords.Contains("Devoid", StringComparer.OrdinalIgnoreCase),
            // A color indicator (rule 204) or "this creature is all colors" (604.3): the colors aren't those of the mana cost.
            Colors = record.Faces.Count == 0 && !new HashSet<string>(ManaCost.Parse(record.ManaCost ?? "").Colors()).SetEquals(record.Colors) ? record.Colors : Array.Empty<string>(),
            Gravestorm = KeywordInstances(record.OracleText, "Gravestorm"),
            Paradigm = record.Keywords.Contains("Paradigm", StringComparer.OrdinalIgnoreCase),
            Epic = record.Keywords.Contains("Epic", StringComparer.OrdinalIgnoreCase),
            Cipher = record.Keywords.Contains("Cipher", StringComparer.OrdinalIgnoreCase),
            Evoke = KeywordLineCost(record.OracleText, EvokeLine()) ?? (EvokeExileColor(record.OracleText) is not null ? ManaCost.Zero : null),
            EvokeExtra = EvokeExileColor(record.OracleText) is { } evokeColor
                ? new Engine.Abilities.ExtraCost { ExileFromHand = new Engine.Abilities.ObjectFilter(Colors: new[] { evokeColor }, Controller: Engine.Abilities.ControllerFilter.Any) } : null,
            ImpendingCount = ImpendingCount(record.OracleText),
            Escape = KeywordLineCost(record.OracleText, EscapeLine()) ?? KeywordLineCost(record.OracleText, EscapeTypesLine()),
            EscapeExtra = KeywordLineNumber(record.OracleText, EscapeLine()) is int escapeExiles and > 0 ? new Engine.Abilities.ExtraCost { ExileFromGraveyard = escapeExiles }
                : KeywordLineNumber(record.OracleText, EscapeTypesLine()) is int escapeTypes and > 0 ? new Engine.Abilities.ExtraCost { ExileCardTypes = escapeTypes } : null,
            EscapesWithCounters = KeywordLineNumber(record.OracleText.Replace(record.Name, "~"), EscapesWithLine()) ?? 0,
            Toxic = KeywordLineNumber(record.OracleText, ToxicLine()) ?? 0,
            Vanishing = KeywordLineNumber(record.OracleText, VanishingLine()) ?? 0,
            VanishingWithoutNumber = KeywordInstances(record.OracleText, "Vanishing") > 0,
            Modular = KeywordLineNumber(record.OracleText, ModularLine()) ?? 0,
            ModularSunburst = ReminderText().Replace(record.OracleText, "").Split('\n').Any(l => l.Trim() == "Modular—Sunburst"),
            Cascade = KeywordInstances(record.OracleText, "Cascade"),
            Sunburst = KeywordInstances(record.OracleText, "Sunburst"),
            EntersWithXCounters = record.Keywords.Contains("Ravenous", StringComparer.OrdinalIgnoreCase), // 702.156a
            WardMana = derived.WardMana,
            WardLife = derived.WardLife,
            CantBeCountered = derived.CantBeCountered,
        };
        if (script is not null) definition = script.ApplyTo(definition);
        if (definition.Offspring is not null) definition = definition with { Abilities = definition.Abilities.Append(OffspringTrigger).ToList() };
        if (definition.Evoke is not null) definition = definition with { Abilities = definition.Abilities.Append(EvokeTrigger).ToList() };
        if (record.Keywords.Contains("Ravenous", StringComparer.OrdinalIgnoreCase)) definition = definition with { Abilities = definition.Abilities.Append(RavenousTrigger).ToList() };
        if (station) definition = definition with { Abilities = WithStation(definition.Abilities, record.OracleText) };
        if (WithCrew(definition.Abilities, record.OracleText) is { } crewed) definition = definition with { Abilities = crewed };
        if (WithReconfigure(definition.Abilities, record.OracleText) is { } reconfigured) definition = definition with { Abilities = reconfigured };
        if (WithNinjutsu(definition.Abilities, record.OracleText) is { } ninja)
            definition = definition with { Abilities = ninja, CommanderNinjutsu = definition.CommanderNinjutsu || NinjutsuCost(record.OracleText) is { Commander: true } };
        if (WithFirebending(definition.Abilities, record.OracleText) is { } firebending) definition = definition with { Abilities = firebending };
        if (definition.HexproofFromColors.Count == 0 && KeywordParts(record.OracleText).Contains("hexproof from each color", StringComparer.OrdinalIgnoreCase))
            definition = definition with { HexproofFromColors = new[] { "W", "U", "B", "R", "G" } };
        definition = definition with { Abilities = Engine.Abilities.AbilityDefinition.InClassLevelOrder(definition.Abilities) };

        // "*" power/toughness is fine when the script defines it (characteristic-defining ability).
        powerOk |= script?.PowerFrom is not null;
        toughnessOk |= script?.ToughnessFrom is not null;
        bool supported = Note(costOk, record, $"mana cost {record.ManaCost}") & Note(powerOk && toughnessOk, record, "power/toughness")
                         & Note(SingleFaceLayouts.Contains(record.Layout), record, $"layout {record.Layout}")
                         & record.Keywords.Aggregate(true, (ok, k) => Note(SupportedKeywords.Contains(k) || IsCycling(k) || IsLabel(record.OracleText.Replace(record.Name, "~"), k, record.Keywords, record.Name), record, $"keyword {k}") && ok)
                         & Note(script is not null || RulesTextIsCovered(record), record, "needs a script")
                         & Note(!MissesItsOwnProtection(record.OracleText, definition), record, "protection missing from the script")
                         & Note(!MissesItsCycling(record.OracleText, definition), record, "cycling missing")
                         & Note(!MissesItsRenown(record, definition), record, "renown missing from the script")
                         & Note(!record.Keywords.Contains("Offering", StringComparer.OrdinalIgnoreCase) || definition.Offering is not null, record, "offering missing from the script")
                         & Note(!MissesItsAffinity(record, definition), record, "affinity missing from the script")
                         & Note(KeywordInstances(record.OracleText, "Retrace") == 0 || definition.GraveyardCastCost is not null, record, "retrace missing from the script (\"graveyardCastCost\")")
                         & Note(!AfflictLine().IsMatch(record.OracleText) || definition.Abilities.Any(a => a.Text.StartsWith("Afflict", StringComparison.Ordinal)), record, "afflict missing from the script")
                         & Note(!MissesItsBuyback(record, definition), record, "buyback cost missing from the script (\"buybackCost\")")
                         & Note(!MissesItsBestowExtra(record, definition), record, "bestow cost part missing from the script (\"bestowExtra\")")
                         & Note(!MissesItsEnchantTarget(record, definition), record, "what it enchants missing from the script (\"aura\")");
        return (definition, supported ? CardSupport.Full : CardSupport.Unsupported);
    }

    /// <summary>
    /// An adventurer card (rule 715): the card is its first face; its second face is the Adventure, an instant or sorcery
    /// described by the script's "adventure" part. Both show the card's picture.
    /// </summary>
    private static (CardDefinition Definition, CardSupport Support) CreateAdventurer(CardRecord record, Scripts.CardScript? script)
    {
        CardRecord FaceRecord(CardFaceRecord face) => record with
        {
            Layout = "normal", Name = face.Name, ManaCost = face.ManaCost, TypeLine = face.TypeLine, OracleText = face.OracleText,
            Power = face.Power, Toughness = face.Toughness, Faces = Array.Empty<CardFaceRecord>(),
            // The card source lists the keywords of both faces together: each face keeps those its own text uses.
            Keywords = record.Keywords.Where(k => face.OracleText.Contains(k, StringComparison.OrdinalIgnoreCase) && !OnlyMentioned(k, face.OracleText)).ToList(),
        };
        var (card, cardSupport) = Create(FaceRecord(record.Faces[0]), script);
        var (adventure, adventureSupport) = Create(FaceRecord(record.Faces[1]), script?.Adventure);
        var face = record.Faces[1];
        var definition = card with
        {
            OracleText = $"{card.OracleText}\n\n{face.Name} {face.ManaCost} ({face.TypeLine})\n{face.OracleText}".Trim(),
            ImageKey = record.DefaultPrintingId,
            Adventure = adventure with { ImageKey = record.DefaultPrintingId },
        };
        bool supported = cardSupport == CardSupport.Full && adventureSupport == CardSupport.Full;
        return (definition, supported ? CardSupport.Full : CardSupport.Unsupported);
    }

    /// <summary>
    /// A preparation card: the card is its first face, a creature in every zone; its second face is its prepare spell, described by the
    /// script's "prepare" part, which is only ever cast as a copy while the creature is prepared. Both show the card's picture.
    /// </summary>
    private static (CardDefinition Definition, CardSupport Support) CreatePreparationCard(CardRecord record, Scripts.CardScript? script)
    {
        CardRecord FaceRecord(CardFaceRecord face) => record with
        {
            Layout = "normal", Name = face.Name, ManaCost = face.ManaCost, TypeLine = face.TypeLine, OracleText = face.OracleText,
            Power = face.Power, Toughness = face.Toughness, Faces = Array.Empty<CardFaceRecord>(),
            // The card source lists the keywords of both faces together: each face keeps those its own text uses.
            Keywords = record.Keywords.Where(k => face.OracleText.Contains(k, StringComparison.OrdinalIgnoreCase) && !OnlyMentioned(k, face.OracleText)).ToList(),
        };
        var (card, cardSupport) = Create(FaceRecord(record.Faces[0]), script);
        var (spell, spellSupport) = Create(FaceRecord(record.Faces[1]), script?.Prepare);
        var face = record.Faces[1];
        var definition = card with
        {
            OracleText = $"{card.OracleText}\n\n{face.Name} {face.ManaCost} ({face.TypeLine})\n{face.OracleText}".Trim(),
            ImageKey = record.DefaultPrintingId,
            PrepareSpell = spell with { ImageKey = record.DefaultPrintingId },
        };
        bool supported = cardSupport == CardSupport.Full && spellSupport == CardSupport.Full;
        return (definition, supported ? CardSupport.Full : CardSupport.Unsupported);
    }

    /// <summary>
    /// A nonmodal double-faced card (rule 712.2): the card is its front face, with its back face beside it. The script describes
    /// the front face as usual and the back face under <c>"back": { … }</c> (a script of its own). The back face has no mana
    /// cost; its colors are those of its color indicator. Supported only when both faces are.
    /// </summary>
    private static (CardDefinition Definition, CardSupport Support) CreateTransforming(CardRecord record, Scripts.CardScript? script)
    {
        CardRecord FaceRecord(CardFaceRecord face) => record with
        {
            Layout = "normal", Name = face.Name, ManaCost = face.ManaCost, TypeLine = face.TypeLine, OracleText = face.OracleText,
            Power = face.Power, Toughness = face.Toughness, Loyalty = face.Loyalty, Faces = Array.Empty<CardFaceRecord>(),
            // The card source lists the keywords of both faces together: each face keeps those its own text uses.
            Keywords = record.Keywords.Where(k => face.OracleText.Contains(k, StringComparison.OrdinalIgnoreCase) && !OnlyMentioned(k, face.OracleText)).ToList(),
        };
        var (front, frontSupport) = Create(FaceRecord(record.Faces[0]), script);
        var (back, backSupport) = Create(FaceRecord(record.Faces[1]), script?.Back);
        // A face without a mana cost has the colors of its color indicator (rule 202.2e); with one, its cost's.
        if (string.IsNullOrEmpty(record.Faces[1].ManaCost)) back = back with { Colors = record.Faces[1].Colors };
        // Disturb is printed on the front face; the card is cast with the back one.
        var definition = front with { BackFace = back with { Disturb = KeywordLineCost(record.Faces[0].OracleText, DisturbLine()) } };
        bool supported = frontSupport == CardSupport.Full && backSupport == CardSupport.Full;
        return (definition, supported ? CardSupport.Full : CardSupport.Unsupported);
    }

    /// <summary>
    /// A flip card (rule 710): the card is its top half, with its bottom half beside it for when it's flipped. The script describes the
    /// top half as usual and the bottom half under <c>"back": { … }</c>. The bottom half has the card's mana cost and colors (710.1a).
    /// </summary>
    private static (CardDefinition Definition, CardSupport Support) CreateFlipCard(CardRecord record, Scripts.CardScript? script)
    {
        CardRecord HalfRecord(CardFaceRecord face) => record with
        {
            Layout = "normal", Name = face.Name, ManaCost = record.Faces[0].ManaCost, TypeLine = face.TypeLine, OracleText = face.OracleText,
            Power = face.Power, Toughness = face.Toughness, Loyalty = face.Loyalty, Faces = Array.Empty<CardFaceRecord>(),
            Keywords = record.Keywords.Where(k => face.OracleText.Contains(k, StringComparison.OrdinalIgnoreCase) && !OnlyMentioned(k, face.OracleText)).ToList(),
        };
        var (top, topSupport) = Create(HalfRecord(record.Faces[0]), script);
        var (bottom, bottomSupport) = Create(HalfRecord(record.Faces[1]), script?.Back);
        var definition = top with { FlippedFace = bottom with { Colors = top.Colors, ImageKey = top.ImageKey } };
        bool supported = topSupport == CardSupport.Full && bottomSupport == CardSupport.Full;
        return (definition, supported ? CardSupport.Full : CardSupport.Unsupported);
    }

    /// <summary>
    /// A split card (rule 709): two halves, each castable on its own; everywhere but the stack the card has both halves'
    /// characteristics combined. An aftermath half (702.127) can be cast only from a graveyard, and is exiled afterwards.
    /// The script describes the halves under "split": [ { … }, { … } ].
    /// </summary>
    private static (CardDefinition Definition, CardSupport Support) CreateSplit(CardRecord record, Scripts.CardScript? script)
    {
        var halves = new List<CardDefinition>();
        bool supported = script?.Split is { Count: 2 };
        for (int i = 0; i < 2; i++)
        {
            var face = record.Faces[i];
            var faceRecord = record with
            {
                Layout = "normal", Name = face.Name, ManaCost = face.ManaCost, TypeLine = face.TypeLine, OracleText = face.OracleText,
                Power = face.Power, Toughness = face.Toughness, Faces = Array.Empty<CardFaceRecord>(),
                Keywords = record.Keywords.Where(k => face.OracleText.Contains(k, StringComparison.OrdinalIgnoreCase) && !OnlyMentioned(k, face.OracleText)).ToList(),
            };
            var (half, halfSupport) = Create(faceRecord, script?.Split is { Count: 2 } split ? split[i] : null);
            supported &= halfSupport == CardSupport.Full;
            halves.Add(half with { ImageKey = record.DefaultPrintingId, Aftermath = face.OracleText.StartsWith("Aftermath", StringComparison.Ordinal) });
        }
        var (supertypes, types, subtypes) = TypeLine.Parse(record.TypeLine);
        var definition = new CardDefinition
        {
            Name = record.Name,
            OracleId = record.OracleId,
            ManaCost = halves[0].ManaCost.Plus(halves[1].ManaCost),
            Types = types,
            Supertypes = supertypes,
            Subtypes = subtypes,
            ColorIdentity = record.ColorIdentity,
            OracleText = $"{halves[0].Name} {record.Faces[0].ManaCost}\n{record.Faces[0].OracleText}\n//\n{halves[1].Name} {record.Faces[1].ManaCost}\n{record.Faces[1].OracleText}",
            Keywords = PrintedKeywords(record),
            SplitHalves = halves,
            ImageKey = record.DefaultPrintingId,
            Fuse = record.Keywords.Contains("Fuse", StringComparer.OrdinalIgnoreCase),
        };
        if (definition.Fuse) supported &= CardDefinition.CanFuse(halves);
        return (definition, supported ? CardSupport.Full : CardSupport.Unsupported);
    }

    /// <summary>
    /// True when the rules text adds nothing beyond what the engine derives from card data: empty, reminder text,
    /// keyword lines, or a basic land type's mana ability.
    /// </summary>
    /// <summary>A keyword line of the card's own ("Protection from blue", "Flying, protection from red").</summary>
    private static readonly System.Text.RegularExpressions.Regex OwnProtectionLine =
        new(@"^(?:[A-Za-z ]+, )*protection from ", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Multiline);

    /// <summary>
    /// The card data names only "Protection" as a keyword, not what from: a script must give it. A card whose rules text gives
    /// itself protection but whose script doesn't isn't fully supported (it would play without protection).
    /// </summary>
    private static bool MissesItsOwnProtection(string? oracleText, CardDefinition definition)
    {
        if (oracleText is null || !OwnProtectionLine.IsMatch(oracleText)) return false;
        bool IsProtection(Engine.Cards.Keyword k) => k.ToString().StartsWith("Protection", StringComparison.OrdinalIgnoreCase);
        return !(definition.KeywordAbilities.Any(IsProtection)
                 || definition.ProtectionFromSubtypes.Count > 0
                 || definition.ProtectionFromManaValueAtLeast is not null
                 || definition.Abilities.OfType<Engine.Abilities.StaticAbility>().Any(a =>
                        a.Affects.Scope == Engine.Abilities.AffectedScope.Self && (a.ProtectionFromRingBearers || a.ProtectionFromChosenPlayer || a.ProtectionFromSubtypes is not null || a.ProtectionFromTypes != 0 || (a.Keywords ?? Array.Empty<Engine.Cards.Keyword>()).Any(IsProtection))));
    }

    /// <summary>"Bestow—{R}, Collect evidence 6": the part after the mana is the script's "bestowExtra".</summary>
    private static bool MissesItsBestowExtra(CardRecord record, CardDefinition definition) =>
        ReminderText().Replace(record.OracleText, "").Split('\n').Any(l => BestowLine().Match(l.Trim().TrimEnd('.')) is { Success: true } m && m.Groups["extra"].Success)
        && definition.BestowExtra is null;

    /// <summary>An Aura whose script doesn't say what it enchants couldn't be cast (rule 303.4a).</summary>
    private static bool MissesItsEnchantTarget(CardRecord record, CardDefinition definition) =>
        definition.Subtypes.Contains("Aura") && definition.EnchantTarget is null;

    /// <summary>"Buyback—Sacrifice a land" (a buyback cost that isn't mana) is the script's "buybackCost".</summary>
    private static bool MissesItsBuyback(CardRecord record, CardDefinition definition) =>
        ReminderText().Replace(record.OracleText, "").Split('\n').Any(l => l.Trim().StartsWith("Buyback—", StringComparison.Ordinal))
        && definition.BuybackExtra is null;

    /// <summary>Affinity (rule 702.41) is a cost reduction its script gives ("costReduction" per matching permanent).</summary>
    private static bool MissesItsAffinity(CardRecord record, CardDefinition definition) =>
        ReminderText().Replace(record.OracleText, "").Split('\n').Any(l => l.Trim().StartsWith("Affinity for ", StringComparison.Ordinal))
        && definition.SelfCostReduction is null;

    /// <summary>
    /// Renown is a keyword its script implements (a trigger that makes it renowned): a card with Renown whose script has no such
    /// trigger isn't fully supported.
    /// </summary>
    private static bool MissesItsRenown(CardRecord record, CardDefinition definition) =>
        record.Keywords.Contains("Renown", StringComparer.OrdinalIgnoreCase)
        && !definition.Abilities.OfType<Engine.Abilities.TriggeredAbility>().Any(a => a.Effects.OfType<Engine.Abilities.BecomeRenowned>().Any());

    private static bool RulesTextIsCovered(CardRecord record)
    {
        var text = ReminderText().Replace(record.OracleText, "");
        foreach (var rawLine in text.Split('\n'))
        {
            var line = WithoutLabel(rawLine.Trim().TrimEnd('.'));
            if (line.Length == 0) continue;
            if (line == "Job select" || DisturbLine().IsMatch(line) || ExilesItselfInstead(line, record.Name)) continue;
            if (TapForManaLine().IsMatch(line) || AnyColorManaLine().IsMatch(line)) continue;
            if (EntersTappedLine().IsMatch(line)) continue;
            if (KickerLine().IsMatch(line) || FlashbackLine().IsMatch(line) || WardLine().IsMatch(line) || line == "This spell can't be countered") continue;
            if (CyclingParts(line).Count > 0) continue;
            if (line == "Bargain" || MayhemLine().IsMatch(line) || (line == "Mayhem" && record.TypeLine.Contains("Land")) || TeamworkLine().IsMatch(line) || UnearthLine().IsMatch(line) || ForetellLine().IsMatch(line) || PlotLine().IsMatch(line) || MorphLine().IsMatch(line) || MorphRevealLine().IsMatch(line) || MorphReturnLine().IsMatch(line) || MegamorphLine().IsMatch(line) || DisguiseLine().IsMatch(line) || ImpendingLine().IsMatch(line) || OffspringLine().IsMatch(line)) continue;
            if (EvokeLine().IsMatch(line) || EvokeExileLine().IsMatch(line) || EncoreLine().IsMatch(line) || MobilizeLine().IsMatch(line) || HarmonizeLine().IsMatch(line) || BeamMeUpLine().IsMatch(line)) continue;
            if (FabricateLine().IsMatch(line) || EternalizeLine().IsMatch(line) || EmbalmLine().IsMatch(line) || SuspendLine().IsMatch(line) || DredgeLine().IsMatch(line) || line == "Demonstrate") continue;
            if (CasualtyLine().IsMatch(line) || EchoLine().IsMatch(line) || line == "Echo—Discard a card" || CumulativeUpkeepLine().IsMatch(line) || BestowLine().IsMatch(line) || MutateLine().IsMatch(line) || SaddleLine().IsMatch(line) || PrototypeLine().IsMatch(line)) continue;
            if (EscapeLine().IsMatch(line) || EscapeTypesLine().IsMatch(line) || EscapesWithLine().IsMatch(line.Replace(record.Name, "~")) || ToxicLine().IsMatch(line) || VanishingLine().IsMatch(line) || line == "Vanishing" || ModularLine().IsMatch(line) || line == "Modular—Sunburst") continue;
            if (CommanderPairingLine().IsMatch(line)) continue;
            if (line == "Ingest" || FadingLine().IsMatch(line) || AnnihilatorLine().IsMatch(line) || SoulshiftLine().IsMatch(line) || RecoverLine().IsMatch(line) || BuybackLine().IsMatch(line)) continue;
            if (line.StartsWith("Buyback—", StringComparison.Ordinal)) continue; // the script's "buybackCost" (MissesItsBuyback)
            if (ReinforceLine().IsMatch(line) || ScavengeLine().IsMatch(line) || OutlastLine().IsMatch(line) || BushidoLine().IsMatch(line)) continue;
            // "Proliferate." is an instruction its script carries out, not a keyword the card has.
            if (rawLine.TrimEnd().EndsWith('.')) return false;
            // A keyword line: "Flying" or "Flying, trample".
            if (line.Split(',').Select(k => k.Trim()).All(k => record.Keywords.Contains(k, StringComparer.OrdinalIgnoreCase) || WardLine().IsMatch(k))) continue;
            return false;
        }
        return true;
    }

    /// <summary>
    /// Points each token an ability creates at the exact token printing the card source lists for this card
    /// (matched by name, and by power/toughness when several share a name), so the client shows the right picture.
    /// </summary>
    private static T? WithTokenImages<T>(T? ability, IReadOnlyList<RelatedToken> tokens, bool replace = false) where T : Engine.Abilities.AbilityDefinition
    {
        if (ability is null || tokens.Count == 0) return ability;
        CardDefinition Pictured(CardDefinition token)
        {
            if (token.ImageKey is not null && !replace) return token;
            // A double-faced token is listed by both faces' names ("Incubator // Phyrexian").
            var candidates = tokens.Where(t => t.Name.Equals(token.Name, StringComparison.OrdinalIgnoreCase)
                                               || t.Name.StartsWith(token.Name + " // ", StringComparison.OrdinalIgnoreCase)).ToList();
            var match = candidates.Count <= 1 ? candidates.FirstOrDefault() : candidates.FirstOrDefault(t => MatchesStats(t, token)) ?? candidates[0];
            return match is null ? token : token with { ImageKey = match.Id };
        }
        // An emblem: the card's related emblem printing (by name when it lists several).
        string? EmblemPicture(Engine.Abilities.CreateEmblem emblem)
        {
            var emblems = tokens.Where(t => t.TypeLine.StartsWith("Emblem", StringComparison.Ordinal)).ToList();
            var byName = emblems.FirstOrDefault(t => t.Name.StartsWith(emblem.Name.Replace(" emblem", "", StringComparison.OrdinalIgnoreCase), StringComparison.OrdinalIgnoreCase));
            return (byName ?? (emblems.Count == 1 ? emblems[0] : null))?.Id;
        }
        return (T)Engine.Abilities.EffectTree.Map(ability, effect => effect switch
        {
            Engine.Abilities.CreateEmblem emblem when (emblem.ImageKey is null || replace) && EmblemPicture(emblem) is { } picture => emblem with { ImageKey = picture },
            Engine.Abilities.CreateTokens create => create with { Token = Pictured(create.Token) },
            Engine.Abilities.Amass amass => amass with { Token = Pictured(amass.Token) },
            Engine.Abilities.Recruit recruit => recruit with { Token = Pictured(recruit.Token) },
            Engine.Abilities.Incubate incubate => incubate with { Token = Pictured(incubate.Token) },
            _ => effect,
        });
    }

    /// <summary>
    /// The card as printed in <paramref name="printing"/>: same rules, with that printing's picture and the tokens
    /// printed alongside it.
    /// </summary>
    /// <param name="picture">The printing whose picture to show (the printing itself when null).</param>
    public static CardDefinition ForPrinting(CardDefinition definition, Printing printing, Printing? picture = null) => definition with
    {
        ImageKey = (picture ?? printing).Id,
        Spell = WithTokenImages(definition.Spell, printing.Tokens, replace: true),
        Abilities = definition.Abilities.Select(a => WithTokenImages(a, printing.Tokens, replace: true)!).ToList(),
        Adventure = definition.Adventure is { } adventure ? ForPrinting(adventure, printing, picture) : null,
        BackFace = definition.BackFace is { } back ? ForPrinting(back, printing, picture) : null,
    };

    /// <summary>
    /// Keywords the card really has. The card source lists "Hexproof" next to "Hexproof from" even when the card
    /// only has the "hexproof from …" form; that card doesn't have plain hexproof.
    /// </summary>
    private static IReadOnlyList<string> PrintedKeywords(CardRecord record)
    {
        // "Hexproof from monocolored", "trample over planeswalkers": the source names only the first word, the printed line all of it.
        var whole = KeywordParts(record.OracleText).Where(k => (k.StartsWith("hexproof from ", StringComparison.OrdinalIgnoreCase)
            || k.StartsWith("trample over ", StringComparison.OrdinalIgnoreCase)) && Engine.Cards.Keywords.TryParse(k, out _)).ToList();
        var own = record.Keywords.Any(k => OnlyMentioned(k, record.OracleText)) ? record.Keywords.Where(k => !OnlyMentioned(k, record.OracleText)).ToList() : record.Keywords;
        IReadOnlyList<string> keywords = whole.Count == 0 ? own : own.Concat(whole).ToList();
        bool hexproofFrom = record.Keywords.Contains("Hexproof from", StringComparer.OrdinalIgnoreCase);
        if (!hexproofFrom || PlainHexproof().IsMatch(ReminderText().Replace(record.OracleText, ""))) return keywords;
        return keywords.Where(k => !k.Equals("Hexproof", StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>Keyword abilities other texts often name ("target creature gains lifelink", "the number of abilities from among flying, …").</summary>
    private static readonly HashSet<string> OftenMentioned = new(StringComparer.OrdinalIgnoreCase)
    {
        "Flying", "First strike", "Double strike", "Deathtouch", "Haste", "Hexproof", "Indestructible", "Lifelink", "Menace", "Reach", "Trample", "Vigilance", "Defender",
    };

    /// <summary>
    /// The source lists the keyword (it lists both faces' together, and the ones a text counts), but this text only names it inside another
    /// ability: no line lists it as the object's own.
    /// </summary>
    private static bool OnlyMentioned(string keyword, string oracleText)
    {
        if (!OftenMentioned.Contains(keyword) || !oracleText.Contains(keyword, StringComparison.OrdinalIgnoreCase)) return false;
        foreach (var line in ReminderText().Replace(oracleText, "").Split('\n'))
            foreach (var part in line.Trim().TrimEnd('.').Split(new[] { ", ", "; " }, StringSplitOptions.None))
            {
                if (part.Split(' ').Length > 6) break; // a sentence, not a list of keywords
                if (part.Trim().Equals(keyword, StringComparison.OrdinalIgnoreCase) || part.StartsWith(keyword + " from ", StringComparison.OrdinalIgnoreCase)) return false;
            }
        return true;
    }

    /// <summary>"Hexproof" on its own (a keyword line or list), not followed by "from".</summary>
    [GeneratedRegex(@"(^|, )[Hh]exproof(?! from)\s*(,|$)", RegexOptions.Multiline)]
    private static partial Regex PlainHexproof();

    /// <summary>Related tokens carry no stats in the source's listing; their type line can still tell colors apart.</summary>
    private static bool MatchesStats(RelatedToken token, CardDefinition definition) =>
        definition.Colors.Count == 0 || definition.Colors.Any(c => token.TypeLine.Contains(ColorWord(c), StringComparison.OrdinalIgnoreCase));

    private static string ColorWord(string color) => color switch
    {
        "W" => "White", "U" => "Blue", "B" => "Black", "R" => "Red", "G" => "Green", _ => color,
    };

    /// <summary>
    /// Abilities written in a fixed form the engine understands without a script: "Equip {N}" (sorcery-speed
    /// attach to a creature you control), "Enchant creature/land/..." (an Aura's target) and "enters tapped".
    /// </summary>
    private static (List<Engine.Abilities.AbilityDefinition> Abilities, Engine.Abilities.TargetSpec? Enchant, bool EntersTapped) DeriveFromText(string oracleText)
    {
        var abilities = new List<Engine.Abilities.AbilityDefinition>();
        Engine.Abilities.TargetSpec? enchant = null;
        bool entersTapped = false;
        foreach (var rawLine in ReminderText().Replace(oracleText, "").Split('\n'))
        {
            var labelled = rawLine.Trim().TrimEnd('.');
            var line = WithoutLabel(labelled);
            if (line == "Job select") abilities.Add(JobSelect());
            var equip = EquipLine().Match(line);
            if (TypedEquipLine().Match(line) is { Success: true } typed)
                abilities.Add(new Engine.Abilities.ActivatedAbility
                {
                    Cost = new Engine.Abilities.AbilityCost(ManaCost.Parse(typed.Groups["cost"].Value)),
                    SorcerySpeed = true,
                    Targets = new[] { new Engine.Abilities.TargetSpec(Engine.Abilities.TargetKind.Creature, Engine.Abilities.ControllerFilter.You,
                        typed.Groups["type"].Value == "commander" ? new Engine.Abilities.ObjectFilter(Commander: true) : new Engine.Abilities.ObjectFilter(Subtype: typed.Groups["type"].Value)) },
                    Effects = new Engine.Abilities.Effect[] { new Engine.Abilities.AttachSelf(Engine.Abilities.Subject.TargetAt(0)) },
                    Text = labelled,
                    IsEquip = true,
                });
            if (equip.Success)
            {
                abilities.Add(new Engine.Abilities.ActivatedAbility
                {
                    Cost = new Engine.Abilities.AbilityCost(ManaCost.Parse(equip.Groups[1].Value)),
                    SorcerySpeed = true,
                    Targets = new[] { new Engine.Abilities.TargetSpec(Engine.Abilities.TargetKind.Creature, Engine.Abilities.ControllerFilter.You) },
                    Effects = new Engine.Abilities.Effect[] { new Engine.Abilities.AttachSelf(Engine.Abilities.Subject.TargetAt(0)) },
                    Text = labelled,
                    IsEquip = true,
                });
            }
            // Saddle N (rule 702.171a): "Tap any number of other untapped creatures you control with total power N or greater: This creature
            // becomes saddled until end of turn. Saddle only as a sorcery."
            if (SaddleLine().Match(line) is { Success: true } saddle)
                abilities.Add(new Engine.Abilities.ActivatedAbility
                {
                    Cost = new Engine.Abilities.AbilityCost(ManaCost.Zero) { Extra = new Engine.Abilities.ExtraCost { CrewPower = int.Parse(saddle.Groups["n"].Value), Saddle = true } },
                    SorcerySpeed = true,
                    Effects = new Engine.Abilities.Effect[] { new Engine.Abilities.BecomeSaddled() },
                    Text = labelled,
                });
            abilities.AddRange(CyclingParts(line).Select(part => CyclingAbility(part)!));
            if (UnearthAbility(line) is { } unearth) abilities.Add(unearth);
            // A keyword list ("Flying, protection from …, annihilator 6"): each keyword on its own.
            foreach (var keyword in line.Contains(',') ? line.Split(',').Select(k => k.Trim()).Where(k => k.Length > 0).Select(k => char.ToUpperInvariant(k[0]) + k[1..]) : new[] { line })
                abilities.AddRange(CounterKeywordAbilities(keyword));
            if (EncoreAbility(line) is { } encore) abilities.Add(encore);
            if (MobilizeTrigger(line) is { } mobilize) abilities.Add(mobilize);
            if (CumulativeUpkeepLine().Match(line) is { Success: true } cumulative)
                abilities.Add(new Engine.Abilities.TriggeredAbility
                {
                    // Cumulative upkeep (rule 702.24a): "At the beginning of your upkeep, if this permanent is on the battlefield, put an age counter on
                    // this permanent. Then you may pay [cost] for each age counter on it. If you don't, sacrifice it."
                    Trigger = Engine.Abilities.TriggerEvent.YourUpkeep,
                    Effects = new Engine.Abilities.Effect[]
                    {
                        new Engine.Abilities.AddCounters(new Engine.Abilities.Quantity(1), Engine.Abilities.Subject.Self, Engine.Abilities.CounterKind.Age),
                        new Engine.Abilities.MayPay($"Pay cumulative upkeep ({cumulative.Groups["cost"].Value} for each age counter)? (Otherwise sacrifice this permanent.)",
                            ManaCost.Parse(cumulative.Groups["cost"].Value), null, Array.Empty<Engine.Abilities.Effect>())
                        {
                            ManaTimes = new Engine.Abilities.Quantity(0, Engine.Abilities.QuantityKind.SourceCounters, Counter: Engine.Abilities.CounterKind.Age),
                            Else = new Engine.Abilities.Effect[] { new Engine.Abilities.SacrificeIt(Engine.Abilities.Subject.Self) },
                        },
                    },
                    Text = $"Cumulative upkeep {cumulative.Groups["cost"].Value} (At the beginning of your upkeep, put an age counter on this permanent, then sacrifice it unless you pay its upkeep cost for each age counter on it.)",
                });
            // "Echo—Discard a card" (rule 702.30a with a non-mana echo cost).
            if (line == "Echo—Discard a card")
                abilities.Add(new Engine.Abilities.TriggeredAbility
                {
                    Trigger = Engine.Abilities.TriggerEvent.YourUpkeep,
                    Condition = new Engine.Abilities.EchoDue(),
                    Effects = new Engine.Abilities.Effect[]
                    {
                        new Engine.Abilities.MayPay("Pay echo (discard a card)? (Otherwise sacrifice this permanent.)", ManaCost.Zero, new Engine.Abilities.ExtraCost(Discard: 1),
                            Array.Empty<Engine.Abilities.Effect>())
                        {
                            Else = new Engine.Abilities.Effect[] { new Engine.Abilities.SacrificeIt(Engine.Abilities.Subject.Self) },
                        },
                    },
                    Text = "Echo—Discard a card. (At the beginning of your upkeep, if this came under your control since the beginning of your last upkeep, sacrifice it unless you pay its echo cost.)",
                });
            if (EchoLine().Match(line) is { Success: true } echo)
                abilities.Add(new Engine.Abilities.TriggeredAbility
                {
                    // Echo (rule 702.30a): "At the beginning of your upkeep, if this permanent came under your control since the beginning of your last
                    // upkeep, sacrifice it unless you pay [cost]."
                    Trigger = Engine.Abilities.TriggerEvent.YourUpkeep,
                    Condition = new Engine.Abilities.EchoDue(),
                    Effects = new Engine.Abilities.Effect[]
                    {
                        new Engine.Abilities.MayPay($"Pay echo {echo.Groups["cost"].Value}? (Otherwise sacrifice this permanent.)", ManaCost.Parse(echo.Groups["cost"].Value), null,
                            Array.Empty<Engine.Abilities.Effect>())
                        {
                            Else = new Engine.Abilities.Effect[] { new Engine.Abilities.SacrificeIt(Engine.Abilities.Subject.Self) },
                        },
                    },
                    Text = $"Echo {echo.Groups["cost"].Value} (At the beginning of your upkeep, if this came under your control since the beginning of your last upkeep, sacrifice it unless you pay its echo cost.)",
                });
            // Each instance of increment triggers separately (rule 702.191b).
            foreach (var _ in line.Split(',').Where(k => k.Trim().Equals("Increment", StringComparison.OrdinalIgnoreCase))) abilities.Add(IncrementTrigger());
            // Modular N (rule 702.43a): it enters with N +1/+1 counters (Game.Zones) and has this dies trigger.
            // Modular—Sunburst (702.43b): the same dies trigger; the counters on entering come from sunburst (Game.Zones).
            if (ModularLine().Match(line) is { Success: true } || line == "Modular—Sunburst")
                abilities.Add(Scripts.CardScriptParser.Parse("""
                    { "abilities": [ { "trigger": "dies",
                      "targets": [ { "kind": "creature", "filter": { "types": ["artifact"] }, "text": "target artifact creature" } ],
                      "effects": [ { "may": "Put a +1/+1 counter on target artifact creature for each +1/+1 counter on this?",
                                     "effects": [ { "counters": { "counters": "+1/+1" }, "what": "target", "modular": true } ] } ],
                      "text": "When this dies, you may put a +1/+1 counter on target artifact creature for each +1/+1 counter on this." } ] }
                    """).Abilities[0] with { Text = line == "Modular—Sunburst" ? "Modular—Sunburst (This enters with a +1/+1 counter on it for each color of mana spent to cast it. When it dies, you may put its +1/+1 counters on target artifact creature.)" : $"{line} (This enters with {ModularLine().Match(line).Groups["n"].Value} +1/+1 counter{(ModularLine().Match(line).Groups["n"].Value == "1" ? "" : "s")} on it. When it dies, you may put its +1/+1 counters on target artifact creature.)" });
            if (FabricateLine().Match(line) is { Success: true } fabricate)
                abilities.Add(new Engine.Abilities.TriggeredAbility
                {
                    Trigger = Engine.Abilities.TriggerEvent.EntersBattlefield,
                    Effects = new Engine.Abilities.Effect[] { new Engine.Abilities.Fabricate(int.Parse(fabricate.Groups["n"].Value)) },
                    Text = $"{line} (When this permanent enters, put {fabricate.Groups["n"].Value} +1/+1 counters on it or create {fabricate.Groups["n"].Value} 1/1 colorless Servo artifact creature tokens.)",
                });
            if (ZombieCopyAbility(line) is { } zombieCopy) abilities.Add(zombieCopy);
            if (SuspendLine().Match(line) is { Success: true } suspend)
                abilities.Add(new Engine.Abilities.ActivatedAbility
                {
                    Cost = new Engine.Abilities.AbilityCost(ManaCost.Parse(suspend.Groups["cost"].Value)) { FromHand = true, ExileFromHand = true },
                    SpecialAction = true,
                    TimingAsCast = true,
                    Effects = new Engine.Abilities.Effect[] { new Engine.Abilities.SuspendFromHand(int.Parse(suspend.Groups["n"].Value)) },
                    Text = $"{line} (Rather than cast this card from your hand, pay {suspend.Groups["cost"].Value} and exile it with {suspend.Groups["n"].Value} time counters on it.)",
                });
            if (line == "Demonstrate")
                abilities.Add(new Engine.Abilities.TriggeredAbility
                {
                    Trigger = Engine.Abilities.TriggerEvent.CastThis,
                    Effects = new Engine.Abilities.Effect[] { new Engine.Abilities.Demonstrate() },
                    Text = "Demonstrate (When you cast this spell, you may copy it. If you do, choose an opponent to also copy it. Players may choose new targets for their copies.)",
                });
            if (ForetellLine().Match(line) is { Success: true }) abilities.Add(ForetellAbility);
            if (PlotLine().Match(line) is { Success: true } plot) abilities.Add(PlotAbility(ManaCost.Parse(plot.Groups[1].Value)));
            if (PartnerWithAbility(line) is { } partnerWith) abilities.Add(partnerWith);
            var enchantMatch = EnchantLine().Match(line);
            if (enchantMatch.Success)
            {
                bool opponent = enchantMatch.Groups[1].Value == "opponent";
                var kind = opponent ? Engine.Abilities.TargetKind.Player : Enum.Parse<Engine.Abilities.TargetKind>(enchantMatch.Groups[1].Value, ignoreCase: true);
                var controller = opponent ? Engine.Abilities.ControllerFilter.Opponent
                    : enchantMatch.Groups[2].Success ? Engine.Abilities.ControllerFilter.You : Engine.Abilities.ControllerFilter.Any;
                enchant = new Engine.Abilities.TargetSpec(kind, controller);
            }
            if (EntersTappedLine().IsMatch(line)) entersTapped = true;
        }
        return (abilities, enchant, entersTapped);
    }

    /// <summary>
    /// Job select (rule 702.182): "When this Equipment enters, create a 1/1 colorless Hero creature token, then attach this Equipment to it."
    /// </summary>
    private static Engine.Abilities.TriggeredAbility JobSelect() => new()
    {
        Trigger = Engine.Abilities.TriggerEvent.EntersBattlefield,
        Effects = new Engine.Abilities.Effect[]
        {
            new Engine.Abilities.CreateTokens(HeroToken, 1, Engine.Abilities.Subject.You, false),
            new Engine.Abilities.AttachSelf(new Engine.Abilities.Subject(Engine.Abilities.SubjectKind.Created)),
        },
        Text = "Job select (When this Equipment enters, create a 1/1 colorless Hero creature token, then attach this to it.)",
    };

    /// <summary>The 1/1 colorless Hero creature token job select creates.</summary>
    public static CardDefinition HeroToken { get; } = new()
    {
        Name = "Hero", Types = CardType.Creature, Subtypes = new[] { "Hero" }, Power = 1, Toughness = 1, IsToken = true,
    };

    /// <summary>
    /// A flavor word or ability word the card source lists as a keyword ("Gae Bolg — Equip {4}", "Wings of Light — Put …"): it only
    /// names the ability it starts (rules 207.2c-d) and has no rules of its own. True when every line using it starts with it, before
    /// " — ", directly or after a Saga's chapter numbers. A longer keyword containing it ("Lantern Jack" for "Jack") and the card's
    /// short name used outside a label ("Whenever Lantern Jack attacks" on "Lantern Jack, Unmoored") don't count as uses.
    /// </summary>
    private static bool IsLabel(string oracleText, string keyword, IReadOnlyList<string>? keywords = null, string? name = null)
    {
        var word = new Regex($@"(?<![\w']){Regex.Escape(keyword)}(?![\w'])");
        string shortName = name is not null && name.IndexOf(", ", StringComparison.Ordinal) is > 0 and var comma ? name[..comma] : "";
        var longer = (keywords ?? Array.Empty<string>()).Where(k => k.Length > keyword.Length && word.IsMatch(k)).ToList();
        string Uses(string line)
        {
            // The label itself may start with the short name ("Lizard Formula — When Lizard … enters"): it stays as it is.
            // A label that is the short name itself ("Mira — Draw a card." on Mira, the Fractured) is kept by the " — " lookahead alone.
            if (shortName.Length > 0) line = Regex.Replace(keyword == shortName ? line : line.Replace(keyword, "\u0001"), $@"(?<![\w']){Regex.Escape(shortName)}(?![\w'])(?! — )", "~").Replace("\u0001", keyword);
            foreach (var k in longer) line = line.Replace(k, "");
            return line;
        }
        var lines = ReminderText().Replace(oracleText, "").Split('\n').Where(l => word.IsMatch(Uses(l))).ToList();
        return lines.Count > 0 && lines.All(l => LabelOf(l.Trim()) is { } label && label == keyword);
    }

    /// <summary>The flavor or ability word a line starts with ("Gae Bolg — Equip {4}", "I, II — Wings of Light — Put …"), if any.</summary>
    private static string? LabelOf(string line)
    {
        var m = LabelledLine().Match(line);
        return m.Success ? m.Groups["label"].Value : null;
    }

    /// <summary>The line without a leading flavor or ability word ("Gae Bolg — Equip {4}" is "Equip {4}"); chapter lines stay as they are.</summary>
    private static string WithoutLabel(string line)
    {
        var m = LabelledLine().Match(line);
        return m.Success && !m.Groups["chapters"].Success && !line.StartsWith('•') ? line[m.Length..] : line;
    }

    [GeneratedRegex(@"^(?<chapters>[IVX]+(?:, [IVX]+)* — )?(?:• )?(?<label>[^—•]+?) — (?=\S)")]
    private static partial Regex LabelledLine();

    /// <summary>Cycling and typecycling keywords ("Cycling", "Mountaincycling", "Landcycling"): derived from their rules text.</summary>
    private static bool IsCycling(string keyword) => keyword.EndsWith("cycling", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The cycling abilities of a keyword line, each on its own: "Swampcycling {2}, mountaincycling {2}" is two (rule 702.29). Empty for a line
    /// that isn't only cycling abilities.
    /// </summary>
    private static IReadOnlyList<string> CyclingParts(string line)
    {
        var parts = line.Split(", ").Select(p => p.Length == 0 ? p : char.ToUpperInvariant(p[0]) + p[1..]).ToList();
        return parts.All(p => CyclingLine().IsMatch(p)) ? parts : Array.Empty<string>();
    }

    /// <summary>A card printed with cycling abilities the definition doesn't have (a cost or a wording the reader doesn't know and the script leaves out).</summary>
    private static bool MissesItsCycling(string oracleText, CardDefinition definition) =>
        ReminderText().Replace(oracleText, "").Split('\n').Select(l => WithoutLabel(l.Trim().TrimEnd('.')))
            .Where(l => PrintedCycling().IsMatch(l)).Sum(l => l.Split(", ").Count(p => PrintedCycling().IsMatch(p))) > definition.Abilities.Count(a => a is Engine.Abilities.ActivatedAbility { IsCycling: true });

    /// <summary>
    /// "Cycling {2}" ({2}, discard this card: draw a card), "Cycling—Pay 2 life", and "[Type]cycling {2}" ({2}, discard this card: search your
    /// library for a [type] card, reveal it, put it into your hand, then shuffle), activated from the hand (rule 702.29).
    /// </summary>
    private static Engine.Abilities.ActivatedAbility? CyclingAbility(string line)
    {
        var m = CyclingLine().Match(line);
        if (!m.Success) return null;
        // "Cycling—Pay 2 life": no mana, the life is the cost (rule 702.29a allows any cost).
        var cost = m.Groups["life"].Success
            ? new Engine.Abilities.AbilityCost(ManaCost.Zero) { FromHand = true, Extra = new Engine.Abilities.ExtraCost(PayLife: int.Parse(m.Groups["life"].Value)) }
            : new Engine.Abilities.AbilityCost(ManaCost.Parse(m.Groups["cost"].Value)) { FromHand = true };
        var type = m.Groups["type"].Value.Trim();
        Engine.Abilities.Effect effect;
        if (type.Length == 0) effect = new Engine.Abilities.DrawCards(1, Engine.Abilities.Subject.You);
        else
        {
            var filter = type.Equals("basic land", StringComparison.OrdinalIgnoreCase)
                ? new Engine.Abilities.ObjectFilter(CardType.Land, Supertype: Supertype.Basic, Controller: Engine.Abilities.ControllerFilter.Any)
                : type.Equals("artifact land", StringComparison.OrdinalIgnoreCase)
                ? new Engine.Abilities.ObjectFilter(CardType.Land, Controller: Engine.Abilities.ControllerFilter.Any) { AllTypes = CardType.Land | CardType.Artifact }
                : new Engine.Abilities.ObjectFilter(Subtype: char.ToUpperInvariant(type[0]) + type[1..], Controller: Engine.Abilities.ControllerFilter.Any);
            effect = new Engine.Abilities.SearchLibrary(filter, 1, Engine.State.Zone.Hand) { Reveal = true };
        }
        return new Engine.Abilities.ActivatedAbility { Cost = cost, Effects = new[] { effect }, Text = line, IsCycling = true };
    }

    /// <summary>"Foretell [cost]": the cost of casting the card from exile on a later turn after foretelling it.</summary>
    /// <summary>The cost on a keyword line such as "Morph {3}{R}{R}{R}" or "Impending 4—{2}{W}{W}" (the cost is the line's last group).</summary>
    private static ManaCost? KeywordLineCost(string oracleText, Regex line) =>
        ReminderText().Replace(oracleText, "").Split('\n').Select(l => line.Match(WithoutLabel(l.Trim().TrimEnd('.'))))
            .FirstOrDefault(m => m.Success) is { } m ? ManaCost.Parse(m.Groups["cost"].Value) : null;

    /// <summary>The color letter of "Morph—Reveal a white card in your hand"; null for any other morph.</summary>
    private static string? MorphRevealsColor(string oracleText) =>
        ReminderText().Replace(oracleText, "").Split('\n').Select(l => MorphRevealLine().Match(l.Trim().TrimEnd('.')))
            .FirstOrDefault(m => m.Success)?.Groups["color"].Value switch
            {
                "white" => "W", "blue" => "U", "black" => "B", "red" => "R", "green" => "G", _ => null,
            };

    /// <summary>"Morph—Return two Islands you control to their owner's hand": the permanents returned to pay it; null for any other morph.</summary>
    private static Engine.Abilities.ExtraCost? MorphReturns(string oracleText) =>
        ReminderText().Replace(oracleText, "").Split('\n').Select(l => MorphReturnLine().Match(l.Trim().TrimEnd('.'))).FirstOrDefault(m => m.Success) is not { } m ? null
            : new Engine.Abilities.ExtraCost { ReturnToHand = new Engine.Abilities.ObjectFilter(Subtype: m.Groups["type"].Value), ReturnToHandCount = m.Groups["n"].Value == "two" ? 2 : 1 };

    /// <summary>The number on a keyword line such as "Toxic 2" or "Escape—{3}{B}{B}, Exile four other cards from your graveyard" (its "n" group).</summary>
    private static int? KeywordLineNumber(string oracleText, Regex line) =>
        ReminderText().Replace(oracleText, "").Split('\n').Select(l => line.Match(WithoutLabel(l.Trim().TrimEnd('.'))))
            .FirstOrDefault(m => m.Success) is { } m ? m.Groups["n"].Value is not { Length: > 0 } n ? 1 // "with a +1/+1 counter"
            : Array.IndexOf(NumberWords, n.ToLowerInvariant()) is int i and >= 0 ? i : int.Parse(n) : null;

    /// <summary>Instances of a keyword on its keyword lines: "Cascade, cascade" is two (rule 702.85c), "Spells you cast have cascade" none.</summary>
    private static int KeywordInstances(string oracleText, string keyword) =>
        ReminderText().Replace(oracleText, "").Split('\n')
            .Sum(l => l.Trim().TrimEnd('.').Split(',').Count(part => part.Trim().Equals(keyword, StringComparison.OrdinalIgnoreCase)));

    private static readonly string[] NumberWords ={ "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten" };

    /// <summary>N of "Impending N—[cost]".</summary>
    private static int ImpendingCount(string oracleText) =>
        ReminderText().Replace(oracleText, "").Split('\n').Select(l => ImpendingLine().Match(l.Trim()))
            .FirstOrDefault(m => m.Success) is { } m ? int.Parse(m.Groups["count"].Value) : 0;

    private static ManaCost? ForetellCost(string oracleText) =>
        ReminderText().Replace(oracleText, "").Split('\n').Select(l => ForetellLine().Match(WithoutLabel(l.Trim().TrimEnd('.'))))
            .FirstOrDefault(m => m.Success) is { } m ? ManaCost.Parse(m.Groups[1].Value) : null;

    /// <summary>
    /// Foretelling (rule 702.143a): "During your turn, you may pay {2} and exile this card from your hand face down" — a special action,
    /// any time its owner has priority during their turn.
    /// </summary>
    private static readonly Engine.Abilities.ActivatedAbility ForetellAbility = new()
    {
        Cost = new Engine.Abilities.AbilityCost(ManaCost.Parse("{2}")) { FromHand = true, ExileFaceDown = true },
        SpecialAction = true,
        ActivationCondition = new Engine.Abilities.YourTurn(),
        Effects = Array.Empty<Engine.Abilities.Effect>(),
        Text = "Foretell: pay {2} and exile this card from your hand face down.",
    };

    /// <summary>
    /// Plotting (rule 702.170a): "Any time you have priority during your main phase while the stack is empty, you may exile this card from
    /// your hand and pay [cost]. It becomes a plotted card." A special action.
    /// </summary>
    private static readonly Engine.Abilities.ExtraCost BargainCost = new(Sacrifice: new Engine.Abilities.ObjectFilter(AnyOf: new[]
    {
        new Engine.Abilities.ObjectFilter(CardType.Artifact), new Engine.Abilities.ObjectFilter(CardType.Enchantment), new Engine.Abilities.ObjectFilter(Token: true),
    })) { Bargain = true };

    private static Engine.Abilities.ActivatedAbility PlotAbility(ManaCost cost) => new()
    {
        Cost = new Engine.Abilities.AbilityCost(cost) { FromHand = true, Plot = true },
        SpecialAction = true,
        SorcerySpeed = true,
        Effects = Array.Empty<Engine.Abilities.Effect>(),
        Text = $"Plot {cost}: exile this card from your hand. Cast it as a sorcery on a later turn without paying its mana cost.",
    };

    /// <summary>
    /// "Unearth [cost]" (rule 702.84a): "[Cost]: Return this card from your graveyard to the battlefield. It gains haste. Exile it at the
    /// beginning of the next end step. If it would leave the battlefield, exile it instead of putting it anywhere else. Activate only as a
    /// sorcery."
    /// </summary>
    /// <summary>"Encore [cost]" (rule 702.141a): "[Cost], Exile this card from your graveyard: …" as a sorcery.</summary>
    private static Engine.Abilities.ActivatedAbility? EncoreAbility(string line)
    {
        var m = EncoreLine().Match(line);
        if (!m.Success) return null;
        return new Engine.Abilities.ActivatedAbility
        {
            Cost = new Engine.Abilities.AbilityCost(ManaCost.Parse(m.Groups["cost"].Value), false, true) { FromGraveyard = true },
            SorcerySpeed = true,
            Effects = new Engine.Abilities.Effect[] { new Engine.Abilities.Encore() },
            Text = line,
        };
    }

    [GeneratedRegex(@"^Encore (?<cost>(\{[0-9WUBRGC/]+\})+)$")]
    private static partial Regex EncoreLine();

    /// <summary>"Mobilize N" (rule 702.181a): "Whenever this creature attacks, create N 1/1 red Warrior creature tokens…". "Mobilize X, where X is …" needs a script.</summary>
    private static Engine.Abilities.TriggeredAbility? MobilizeTrigger(string line)
    {
        var m = MobilizeLine().Match(line);
        if (!m.Success) return null;
        int n = int.Parse(m.Groups["n"].Value);
        return new Engine.Abilities.TriggeredAbility
        {
            Trigger = Engine.Abilities.TriggerEvent.Attacks,
            Effects = new Engine.Abilities.Effect[] { new Engine.Abilities.Mobilize(n) },
            Text = $"Mobilize {n} (Whenever this creature attacks, create {(n == 1 ? "a" : n.ToString())} tapped and attacking 1/1 red Warrior creature token{(n == 1 ? "" : "s")}. Sacrifice {(n == 1 ? "it" : "them")} at the beginning of the next end step.)",
        };
    }

    /// <summary>
    /// Increment (rule 702.191a): "Whenever you cast a spell, if this permanent is a creature and the amount of mana spent to cast that
    /// spell is greater than this creature's power or this creature's toughness, put a +1/+1 counter on this creature."
    /// </summary>
    private static Engine.Abilities.TriggeredAbility IncrementTrigger() => new()
    {
        Trigger = Engine.Abilities.TriggerEvent.YouCastSpell,
        Condition = new Engine.Abilities.IncrementHolds(),
        Effects = new Engine.Abilities.Effect[] { new Engine.Abilities.AddCounters(1, Engine.Abilities.Subject.Self) },
        Text = "Increment (Whenever you cast a spell, if the amount of mana you spent is greater than this creature's power or toughness, put a +1/+1 counter on this creature.)",
    };

    [GeneratedRegex(@"^Mobilize (?<n>[0-9]+)$")]
    private static partial Regex MobilizeLine();

    [GeneratedRegex(@"^Harmonize (?<cost>(\{[0-9WUBRGCX/]+\})+)$")]
    private static partial Regex HarmonizeLine();

    [GeneratedRegex(@"^Beam me up (?<cost>(\{[0-9WUBRGCX/]+\})+)$")]
    private static partial Regex BeamMeUpLine();

    [GeneratedRegex(@"^Echo (?<cost>(\{[0-9WUBRGCX/]+\})+)$")]
    private static partial Regex EchoLine();

    [GeneratedRegex(@"^Cumulative upkeep (?<cost>(\{[0-9WUBRGCX/]+\})+)$")]
    private static partial Regex CumulativeUpkeepLine();

    [GeneratedRegex(@"^Bestow(?: |—)(?<cost>(\{[0-9WUBRGCX/]+\})+)(?<extra>, .+)?$")]
    private static partial Regex BestowLine();

    [GeneratedRegex(@"^Mutate (?<cost>(\{[0-9WUBRGCX/]+\})+)$")]
    private static partial Regex MutateLine();

    /// <summary>"Prototype {3}{R} — 2/2" (rule 702.160).</summary>
    [GeneratedRegex(@"^Prototype (?<cost>(\{[0-9WUBRGCX/]+\})+) — (?<p>\d+)/(?<t>\d+)$")]
    private static partial Regex PrototypeLine();

    [GeneratedRegex(@"^Casualty (?<n>[0-9]+)$")]
    private static partial Regex CasualtyLine();

    [GeneratedRegex(@"^Dredge (?<n>[0-9]+)$")]
    private static partial Regex DredgeLine();

    [GeneratedRegex(@"^Fabricate (?<n>[0-9]+)$")]
    private static partial Regex FabricateLine();

    [GeneratedRegex(@"^Eternalize(?: |—)(?<cost>(\{[0-9WUBRGC/]+\})+)(?<discard>, Discard a card)?\.?$")]
    private static partial Regex EternalizeLine();

    [GeneratedRegex(@"^Embalm (?<cost>(\{[0-9WUBRGC/]+\})+)$")]
    private static partial Regex EmbalmLine();

    [GeneratedRegex(@"^Suspend (?<n>[0-9]+)—(?<cost>(\{[0-9WUBRGC/]+\})+)$")]
    private static partial Regex SuspendLine();

    /// <summary>
    /// "Eternalize [cost]" (rule 702.129a): "[Cost], Exile this card from your graveyard: Create a token that's a copy of it, except it's a
    /// 4/4 black Zombie with no mana cost. Activate only as a sorcery." Embalm (702.128a) the same, except a white Zombie, its size kept.
    /// </summary>
    private static Engine.Abilities.ActivatedAbility? ZombieCopyAbility(string line)
    {
        bool eternalize = EternalizeLine().Match(line) is { Success: true };
        var m = eternalize ? EternalizeLine().Match(line) : EmbalmLine().Match(line);
        if (!m.Success) return null;
        return new Engine.Abilities.ActivatedAbility
        {
            Cost = new Engine.Abilities.AbilityCost(ManaCost.Parse(m.Groups["cost"].Value), false, true) { FromGraveyard = true, Extra = m.Groups["discard"].Success ? new Engine.Abilities.ExtraCost(1) : null },
            SorcerySpeed = true,
            Effects = new Engine.Abilities.Effect[]
            {
                new Engine.Abilities.CreateTokenCopy(Engine.Abilities.Subject.Self, 1)
                {
                    SetPower = eternalize ? 4 : null, SetToughness = eternalize ? 4 : null, SetColors = new[] { eternalize ? "B" : "W" },
                    AddSubtypes = new[] { "Zombie" }, NoManaCost = true, Embalm = !eternalize, Eternalize = eternalize,
                },
            },
            Text = eternalize
                ? $"{line} ({m.Groups["cost"].Value}{m.Groups["discard"].Value}, Exile this card from your graveyard: Create a token that's a copy of it, except it's a 4/4 black Zombie with no mana cost. Eternalize only as a sorcery.)"
                : $"{line} ({m.Groups["cost"].Value}, Exile this card from your graveyard: Create a token that's a copy of it, except it's a white Zombie in addition to its other types and has no mana cost. Embalm only as a sorcery.)",
        };
    }

    /// <summary>
    /// Reinforce, scavenge, outlast and bushido, from their keyword lines:
    /// "Reinforce N—[cost]" (rule 702.77a): "[Cost], Discard this card: Put N +1/+1 counters on target creature", activated from the hand;
    /// "Scavenge [cost]" (rule 702.97a): "[Cost], Exile this card from your graveyard: Put a number of +1/+1 counters equal to this card's
    /// power on target creature. Activate only as a sorcery";
    /// "Outlast [cost]" (rule 702.107a): "[Cost], {T}: Put a +1/+1 counter on this creature. Activate only as a sorcery";
    /// "Bushido N" (rule 702.45a): "Whenever this creature blocks or becomes blocked, it gets +N/+N until end of turn".
    /// </summary>
    private static IEnumerable<Engine.Abilities.AbilityDefinition> CounterKeywordAbilities(string line)
    {
        if (ReinforceLine().Match(line) is { Success: true } reinforce)
        {
            var n = reinforce.Groups["n"].Value;
            var cost = reinforce.Groups["cost"].Value;
            yield return new Engine.Abilities.ActivatedAbility
            {
                Cost = new Engine.Abilities.AbilityCost(ManaCost.Parse(cost)) { FromHand = true },
                Targets = new[] { new Engine.Abilities.TargetSpec(Engine.Abilities.TargetKind.Creature, Engine.Abilities.ControllerFilter.Any) },
                Effects = new Engine.Abilities.Effect[]
                {
                    new Engine.Abilities.AddCounters(n == "X" ? new Engine.Abilities.Quantity(0, Engine.Abilities.QuantityKind.X) : int.Parse(n), Engine.Abilities.Subject.TargetAt(0)),
                },
                Text = $"{line} ({cost}, Discard this card: Put {(n == "1" ? "a" : n)} +1/+1 counter{(n == "1" ? "" : "s")} on target creature.)",
            };
        }
        if (ScavengeLine().Match(line) is { Success: true } scavenge)
            yield return new Engine.Abilities.ActivatedAbility
            {
                Cost = new Engine.Abilities.AbilityCost(ManaCost.Parse(scavenge.Groups["cost"].Value), false, true) { FromGraveyard = true },
                SorcerySpeed = true,
                Targets = new[] { new Engine.Abilities.TargetSpec(Engine.Abilities.TargetKind.Creature, Engine.Abilities.ControllerFilter.Any) },
                Effects = new Engine.Abilities.Effect[]
                {
                    new Engine.Abilities.AddCounters(new Engine.Abilities.Quantity(0, Engine.Abilities.QuantityKind.SourceCardPower), Engine.Abilities.Subject.TargetAt(0)),
                },
                Text = $"{line} ({scavenge.Groups["cost"].Value}, Exile this card from your graveyard: Put a number of +1/+1 counters equal to this card's power on target creature. Scavenge only as a sorcery.)",
            };
        if (OutlastLine().Match(line) is { Success: true } outlast)
            yield return new Engine.Abilities.ActivatedAbility
            {
                Cost = new Engine.Abilities.AbilityCost(ManaCost.Parse(outlast.Groups["cost"].Value), Tap: true),
                SorcerySpeed = true,
                Outlast = true,
                Effects = new Engine.Abilities.Effect[] { new Engine.Abilities.AddCounters(1, Engine.Abilities.Subject.Self) },
                Text = $"{line} ({outlast.Groups["cost"].Value}, {{T}}: Put a +1/+1 counter on this creature. Outlast only as a sorcery.)",
            };
        // Fading N (rule 702.32a): "This permanent enters with N fade counters on it" and "At the beginning of your upkeep, remove a fade
        // counter from this permanent. If you can't, sacrifice the permanent."
        if (FadingLine().IsMatch(line))
            yield return new Engine.Abilities.TriggeredAbility
            {
                Trigger = Engine.Abilities.TriggerEvent.YourUpkeep,
                Effects = new Engine.Abilities.Effect[]
                {
                    new Engine.Abilities.IfThen(new Engine.Abilities.SourceHasCounters(1, Engine.Abilities.CounterKind.Fade),
                        new Engine.Abilities.Effect[] { new Engine.Abilities.RemoveCounters(1, Engine.Abilities.Subject.Self, Engine.Abilities.CounterKind.Fade) },
                        new Engine.Abilities.Effect[] { new Engine.Abilities.SacrificeIt(Engine.Abilities.Subject.Self) }),
                },
                Text = $"{line} (This permanent enters with {line[7..]} fade counters on it. At the beginning of your upkeep, remove a fade counter from it. If you can't, sacrifice it.)",
            };
        // Ingest (rule 702.115a): "Whenever this creature deals combat damage to a player, that player exiles the top card of their library."
        if (line == "Ingest")
            yield return new Engine.Abilities.TriggeredAbility
            {
                Trigger = Engine.Abilities.TriggerEvent.DealsCombatDamageToPlayer,
                Effects = new Engine.Abilities.Effect[] { new Engine.Abilities.ExileTopOfLibrary(1, new Engine.Abilities.Subject(Engine.Abilities.SubjectKind.TriggeredPlayer)) },
                Text = "Ingest (Whenever this creature deals combat damage to a player, that player exiles the top card of their library.)",
            };
        // Annihilator N (rule 702.86a): "Whenever this creature attacks, defending player sacrifices N permanents."
        if (AnnihilatorLine().Match(line) is { Success: true } annihilator)
        {
            int n = int.Parse(annihilator.Groups["n"].Value);
            yield return new Engine.Abilities.TriggeredAbility
            {
                Trigger = Engine.Abilities.TriggerEvent.Attacks,
                Effects = new Engine.Abilities.Effect[]
                {
                    new Engine.Abilities.Sacrifice(n, new Engine.Abilities.ObjectFilter(CardType.Land | CardType.Creature | CardType.Artifact | CardType.Enchantment | CardType.Planeswalker | CardType.Battle,
                        Controller: Engine.Abilities.ControllerFilter.Any), new Engine.Abilities.Subject(Engine.Abilities.SubjectKind.DefendingPlayer)),
                },
                Text = $"{line} (Whenever this creature attacks, defending player sacrifices {n} permanent{(n == 1 ? "" : "s")}.)",
            };
        }
        // Soulshift N (rule 702.46a): "When this permanent is put into a graveyard from the battlefield, you may return target Spirit card
        // with mana value N or less from your graveyard to your hand."
        if (SoulshiftLine().Match(line) is { Success: true } soulshift)
        {
            int n = int.Parse(soulshift.Groups["n"].Value);
            yield return new Engine.Abilities.TriggeredAbility
            {
                Trigger = Engine.Abilities.TriggerEvent.Dies,
                Targets = new[] { new Engine.Abilities.TargetSpec(Engine.Abilities.TargetKind.GraveyardCard, Engine.Abilities.ControllerFilter.You,
                    new Engine.Abilities.ObjectFilter(Subtype: "Spirit", MaxManaValue: n)) },
                Effects = new Engine.Abilities.Effect[]
                {
                    new Engine.Abilities.MayDo("Return the Spirit card to your hand?", new Engine.Abilities.Effect[] { new Engine.Abilities.ReturnToHand(Engine.Abilities.Subject.TargetAt(0)) }),
                },
                Text = $"{line} (When this creature dies, you may return target Spirit card with mana value {n} or less from your graveyard to your hand.)",
            };
        }
        // Recover [cost] (rule 702.59a): "When a creature is put into your graveyard from the battlefield, you may pay [cost]. If you do,
        // return this card from your graveyard to your hand. Otherwise, exile this card." It works only from the graveyard.
        if (RecoverLine().Match(line) is { Success: true } recover)
        {
            var cost = recover.Groups["cost"].Value;
            yield return new Engine.Abilities.TriggeredAbility
            {
                Trigger = Engine.Abilities.TriggerEvent.CreatureDies,
                Filter = new Engine.Abilities.ObjectFilter(CardType.Creature, Controller: Engine.Abilities.ControllerFilter.Any, OwnedByYou: true),
                FromGraveyard = true,
                Effects = new Engine.Abilities.Effect[]
                {
                    new Engine.Abilities.MayPay($"Recover: pay {cost} to return this card to your hand? (Otherwise it's exiled.)", ManaCost.Parse(cost), null,
                        new Engine.Abilities.Effect[] { new Engine.Abilities.ReturnToHand(Engine.Abilities.Subject.Self) })
                    {
                        Else = new Engine.Abilities.Effect[] { new Engine.Abilities.ExileIt(Engine.Abilities.Subject.Self) },
                    },
                },
                Text = $"{line} (When a creature is put into your graveyard from the battlefield, you may pay {cost}. If you do, return this card from your graveyard to your hand. Otherwise, exile this card.)",
            };
        }
        if (BushidoLine().Match(line) is { Success: true } bushido)
        {
            int n = int.Parse(bushido.Groups["n"].Value);
            var text = $"{line} (Whenever this creature blocks or becomes blocked, it gets +{n}/+{n} until end of turn.)";
            foreach (var trigger in new[] { Engine.Abilities.TriggerEvent.Blocks, Engine.Abilities.TriggerEvent.BecomesBlocked })
                yield return new Engine.Abilities.TriggeredAbility
                {
                    Trigger = trigger,
                    Effects = new Engine.Abilities.Effect[] { new Engine.Abilities.PumpUntilEndOfTurn(n, n, Engine.Abilities.Subject.Self) },
                    Text = text,
                };
        }
    }

    [GeneratedRegex(@"^Reinforce (?<n>X|[0-9]+)—(?<cost>(\{[0-9WUBRGCX/]+\})+)$")]
    private static partial Regex ReinforceLine();

    [GeneratedRegex(@"^Scavenge (?<cost>(\{[0-9WUBRGCX/]+\})+)$")]
    private static partial Regex ScavengeLine();

    [GeneratedRegex(@"^Outlast (?<cost>(\{[0-9WUBRGCX/]+\})+)$")]
    private static partial Regex OutlastLine();

    [GeneratedRegex(@"^Fading (?<n>[0-9]+)$")]
    private static partial Regex FadingLine();

    [GeneratedRegex(@"^Annihilator (?<n>[0-9]+)$")]
    private static partial Regex AnnihilatorLine();

    [GeneratedRegex(@"^Soulshift (?<n>[0-9]+)$")]
    private static partial Regex SoulshiftLine();

    [GeneratedRegex(@"^Recover (?<cost>(\{[0-9WUBRGCX/]+\})+)$")]
    private static partial Regex RecoverLine();

    [GeneratedRegex(@"^Buyback (?<cost>(\{[0-9WUBRGCX/]+\})+)$")]
    private static partial Regex BuybackLine();

    [GeneratedRegex(@"^Bushido (?<n>[0-9]+)$")]
    private static partial Regex BushidoLine();

    private static Engine.Abilities.ActivatedAbility? UnearthAbility(string line)
    {
        var m = UnearthLine().Match(line);
        if (!m.Success) return null;
        return new Engine.Abilities.ActivatedAbility
        {
            // "Unearth—Pay eight {E}": the cost is energy, not mana.
            Cost = m.Groups["energy"].Success
                ? new Engine.Abilities.AbilityCost(ManaCost.Zero) { FromGraveyard = true, Extra = new Engine.Abilities.ExtraCost { Energy = Array.IndexOf(NumberWords, m.Groups["energy"].Value) } }
                : new Engine.Abilities.AbilityCost(ManaCost.Parse(m.Groups[1].Value)) { FromGraveyard = true },
            SorcerySpeed = true,
            Effects = new Engine.Abilities.Effect[]
            {
                new Engine.Abilities.PutOntoBattlefield(Engine.Abilities.Subject.Self) { ExileIfLeaves = true, AddKeywords = new[] { Engine.Cards.Keyword.Haste } },
                new Engine.Abilities.AtNextEndStepAbout(Engine.Abilities.Subject.Self, new Engine.Abilities.Effect[] { new Engine.Abilities.ExileIt(Engine.Abilities.Subject.Triggered) }),
            },
            Text = line,
        };
    }

    /// <summary>
    /// "Partner with [name]": when this creature enters, target player may put [name] into their hand from their
    /// library, then shuffle (rule 702.124j).
    /// </summary>
    private static Engine.Abilities.TriggeredAbility? PartnerWithAbility(string line)
    {
        if (!line.StartsWith("Partner with ", StringComparison.Ordinal)) return null;
        var name = line[13..].Trim();
        return new Engine.Abilities.TriggeredAbility
        {
            Trigger = Engine.Abilities.TriggerEvent.EntersBattlefield,
            Targets = new[] { new Engine.Abilities.TargetSpec(Engine.Abilities.TargetKind.Player, Engine.Abilities.ControllerFilter.Any) },
            Effects = new Engine.Abilities.Effect[]
            {
                new Engine.Abilities.SearchLibrary(new Engine.Abilities.ObjectFilter(Name: name, Controller: Engine.Abilities.ControllerFilter.Any), 1, Engine.State.Zone.Hand)
                {
                    Who = Engine.Abilities.Subject.TargetAt(0), Optional = true,
                },
            },
            Text = $"{line} (When this creature enters, target player may put {name} into their hand from their library, then shuffle.)",
        };
    }

    /// <summary>Lines that only matter for having two commanders: partner (with a name or a variant), friends forever, Backgrounds, Doctors.</summary>
    [GeneratedRegex(@"^(Partner|Partner with .+|Partner\u2014.+|Friends forever|Choose a Background|Doctor's companion)$")]
    private static partial Regex CommanderPairingLine();

    [GeneratedRegex(@"^(?<type>(?:(?:[Bb]asic|[Aa]rtifact) )?[A-Za-z]*?)[Cc]ycling(?: (?<cost>(\{[0-9WUBRGCX/P]+\})+)|\u2014Pay (?<life>[0-9]+) life)$")]
    private static partial Regex CyclingLine();

    /// <summary>The start of any cycling ability on a keyword line, whatever its cost.</summary>
    [GeneratedRegex(@"^(?:[A-Za-z]+ )?[A-Za-z]*[Cc]ycling(?: \{|\u2014)")]
    private static partial Regex PrintedCycling();

    /// <summary>"Kicker {2}", "Flashback {1}{R}", "Ward {2}" / "Ward—Pay 2 life" / "Ward—{3}, Pay 3 life", "This spell can't be countered".</summary>
    private static (ManaCost? Kicker, ManaCost? Kicker2, ManaCost? Flashback, ManaCost? WardMana, int WardLife, bool CantBeCountered) DeriveCosts(string oracleText)
    {
        ManaCost? kicker = null, kicker2 = null, flashback = null, ward = null;
        int wardLife = 0;
        bool uncounterable = false;
        foreach (var rawLine in ReminderText().Replace(oracleText, "").Split('\n'))
        {
            var line = rawLine.Trim().TrimEnd('.');
            if (KickerLine().Match(line) is { Success: true } k)
            {
                kicker = ManaCost.Parse(k.Groups[1].Value);
                if (k.Groups["second"].Success) kicker2 = ManaCost.Parse(k.Groups["second"].Value); // "Kicker {W} and/or {2}{B}" (rule 702.33c)
            }
            if (FlashbackLine().Match(line) is { Success: true } f) flashback = ManaCost.Parse(f.Groups[1].Value);
            // Ward can share a line with other keywords ("Trample, ward {4}").
            // A ward cost of two parts has a comma of its own ("Flying, ward—{2}, Pay 2 life").
            foreach (var part in WardCostComma().Replace(line, ";").Split(", "))
            {
                var w = WardLine().Match(part.Trim().Replace(";", ", "));
                if (!w.Success) continue;
                if (w.Groups["mana"].Success) ward = ManaCost.Parse(w.Groups["mana"].Value);
                if (w.Groups["life"].Success) wardLife = int.Parse(w.Groups["life"].Value);
            }
            if (line == "This spell can't be countered") uncounterable = true;
        }
        return (kicker, kicker2, flashback, ward, wardLife, uncounterable);
    }

    /// <summary>Mana from "{T}: Add {G}", "{T}: Add {R} or {G}" and "{T}: Add one mana of any color" lines.</summary>
    private static IEnumerable<ManaType> ManaAbilityTypes(string oracleText)
    {
        foreach (var rawLine in ReminderText().Replace(oracleText, "").Split('\n'))
        {
            var line = rawLine.Trim().TrimEnd('.');
            if (AnyColorManaLine().IsMatch(line))
            {
                foreach (var t in new[] { ManaType.White, ManaType.Blue, ManaType.Black, ManaType.Red, ManaType.Green }) yield return t;
            }
            else if (TapForManaLine().IsMatch(line))
            {
                foreach (System.Text.RegularExpressions.Match m in ManaSymbol().Matches(line[line.IndexOf("Add", StringComparison.Ordinal)..]))
                    if (ManaTypeExtensions.TryParse(m.Groups[1].Value[0], out var type)) yield return type;
            }
        }
    }

    private static bool TryParseCost(string text, out ManaCost cost)
    {
        try
        {
            cost = ManaCost.Parse(text);
            return true;
        }
        catch (FormatException)
        {
            cost = ManaCost.Zero; // hybrid, Phyrexian, X... arrive with the ability system
            return false;
        }
    }

    private static int? ParseStat(string? text, out bool ok)
    {
        ok = true;
        if (text is null) return null;
        if (int.TryParse(text, out int value)) return value;
        ok = false; // "*", "1+*" and friends need characteristic-defining abilities
        return null;
    }

    [GeneratedRegex(@"\([^)]*\)")]
    private static partial Regex ReminderText();

    [GeneratedRegex(@"^\{T\}: Add \{[WUBRGC]\}((, | or |, or )\{[WUBRGC]\})*$")]
    private static partial Regex TapForManaLine();

    [GeneratedRegex(@"^\{T\}: Add one mana of any color$")]
    private static partial Regex AnyColorManaLine();

    [GeneratedRegex(@"\{([WUBRGC])\}")]
    private static partial Regex ManaSymbol();

    [GeneratedRegex(@"^Equip ((\{[0-9WUBRGC/P]+\})+)$")]
    private static partial Regex EquipLine();

    [GeneratedRegex(@"^Equip (?<type>[A-Z][a-z]+|commander) (?<cost>(\{[0-9WUBRGC/P]+\})+)$")]
    private static partial Regex TypedEquipLine();

    [GeneratedRegex(@"^Enchant (creature|land|artifact|enchantment|permanent|player|opponent)( you control)?$")]
    private static partial Regex EnchantLine();

    [GeneratedRegex(@"^Kicker ((\{[0-9WUBRGCX/P]+\})+)( and/or (?<second>(\{[0-9WUBRGCX/P]+\})+))?(\. X can't be 0)?$")]
    private static partial Regex KickerLine();

    [GeneratedRegex(@"^Foretell ((\{[0-9XWUBRGC/P]+\})+)$")]
    private static partial Regex ForetellLine();

    [GeneratedRegex(@"^Saddle (?<n>[0-9]+)$")]
    private static partial Regex SaddleLine();

    [GeneratedRegex(@"^Reconfigure (?<cost>(\{[^}]+\})+)$")]
    private static partial Regex ReconfigureLine();

    /// <summary>
    /// Reconfigure [cost] (rule 702.151a): "[Cost]: Attach this permanent to another target creature you control. Activate only as a
    /// sorcery" and "[Cost]: Unattach this permanent. Activate only if this permanent is attached to a creature and only as a sorcery."
    /// Added from the rules text when the script doesn't spell them out (null when there's nothing to add).
    /// </summary>
    private static List<Engine.Abilities.AbilityDefinition>? WithReconfigure(IReadOnlyList<Engine.Abilities.AbilityDefinition> abilities, string oracleText)
    {
        if (abilities.Any(a => a.Text?.StartsWith("Reconfigure", StringComparison.Ordinal) == true)) return null;
        var line = ReminderText().Replace(oracleText, "").Split('\n').Select(l => ReconfigureLine().Match(l.Trim().TrimEnd('.'))).FirstOrDefault(m => m.Success);
        if (line is null) return null;
        var cost = line.Groups["cost"].Value;
        var added = Scripts.CardScriptParser.Parse($$"""
            {"abilities":[
              {"cost":"{{cost}}","sorcery":true,"targets":[{"kind":"creature","controller":"you","filter":{"other":true},"text":"another target creature you control"}],
               "effects":[{"attach":"target","reconfigure":true}],"text":"Reconfigure {{cost}}: Attach to target creature you control. Activate only as a sorcery."},
              {"cost":"{{cost}}","sorcery":true,"activateIf":"attachedToCreature","effects":[{"unattach":"self"}],
               "text":"Reconfigure {{cost}}: Unattach this Equipment. Activate only as a sorcery and only if it's attached to a creature."}]}
            """).Abilities;
        return abilities.Concat(added).ToList();
    }

    [GeneratedRegex(@"^Crew (?<n>[0-9]+)$")]
    private static partial Regex CrewLine();

    /// <summary>
    /// Crew N (rule 702.122a): "Tap any number of untapped creatures you control with total power N or more: This Vehicle becomes an
    /// artifact creature until end of turn." Added from the rules text when the script doesn't spell the ability out itself
    /// (null when there's nothing to add).
    /// </summary>
    private static List<Engine.Abilities.AbilityDefinition>? WithCrew(IReadOnlyList<Engine.Abilities.AbilityDefinition> abilities, string oracleText)
    {
        if (abilities.OfType<Engine.Abilities.ActivatedAbility>().Any(a => a.Cost.Extra is { CrewPower: > 0, Teamwork: false, Saddle: false })) return null;
        var crews = ReminderText().Replace(oracleText, "").Split('\n').Select(l => CrewLine().Match(l.Trim().TrimEnd('.'))).Where(m => m.Success).ToList();
        if (crews.Count == 0) return null;
        var added = crews.SelectMany(m => Scripts.CardScriptParser.Parse(
            $$"""{"abilities":[{"cost":"crew:{{m.Groups["n"].Value}}","effects":[{"become":"self","addTypes":["creature"]}],"text":"Crew {{m.Groups["n"].Value}}"}]}""").Abilities);
        return abilities.Concat(added).ToList();
    }

    /// <summary>The keywords of the card's keyword lines, each on its own: "Flying, hexproof from monocolored" is two.</summary>
    private static IEnumerable<string> KeywordParts(string oracleText) =>
        ReminderText().Replace(oracleText, "").Split('\n').SelectMany(l => l.Trim().TrimEnd('.').Split(", ")).Select(k => k.Trim());

    private static (ManaCost Cost, bool Commander)? NinjutsuCost(string oracleText) =>
        KeywordParts(oracleText).Select(k => NinjutsuLine().Match(k)).FirstOrDefault(m => m.Success) is { } m
            ? (ManaCost.Parse(m.Groups["cost"].Value), m.Groups["commander"].Success) : null;

    /// <summary>
    /// Ninjutsu [cost] (rule 702.49a): "[Cost], Reveal this card from your hand, Return an unblocked attacking creature you control to its owner's
    /// hand: Put this card onto the battlefield from your hand tapped and attacking." Null when the card has none or its script gives it.
    /// </summary>
    private static List<Engine.Abilities.AbilityDefinition>? WithNinjutsu(IReadOnlyList<Engine.Abilities.AbilityDefinition> abilities, string oracleText)
    {
        if (NinjutsuCost(oracleText) is not { } ninjutsu || abilities.OfType<Engine.Abilities.ActivatedAbility>().Any(a => a.Cost.Ninjutsu)) return null;
        return abilities.Prepend(new Engine.Abilities.ActivatedAbility
        {
            Cost = new Engine.Abilities.AbilityCost(ninjutsu.Cost) { Ninjutsu = true },
            Effects = new Engine.Abilities.Effect[] { new Engine.Abilities.NinjutsuEnter() },
            Text = $"{(ninjutsu.Commander ? "Commander ninjutsu" : "Ninjutsu")} {ninjutsu.Cost}",
        }).ToList();
    }

    /// <summary>
    /// Firebending N (rule 702.189a): "Whenever this creature attacks, add N {R}. This mana lasts until end of combat." Null when the card has none
    /// with a number or its script gives it.
    /// </summary>
    private static List<Engine.Abilities.AbilityDefinition>? WithFirebending(IReadOnlyList<Engine.Abilities.AbilityDefinition> abilities, string oracleText)
    {
        if (KeywordParts(oracleText).Select(k => FirebendingLine().Match(k)).FirstOrDefault(m => m.Success) is not { } m) return null;
        if (abilities.OfType<Engine.Abilities.TriggeredAbility>().Any(a => a.Trigger == Engine.Abilities.TriggerEvent.Attacks && a.Effects.OfType<Engine.Abilities.Firebend>().Any())) return null;
        int n = int.Parse(m.Groups["n"].Value);
        return abilities.Prepend(new Engine.Abilities.TriggeredAbility
        {
            Trigger = Engine.Abilities.TriggerEvent.Attacks,
            Effects = new Engine.Abilities.Effect[] { new Engine.Abilities.Firebend(n) },
            Text = $"Firebending {n} (Whenever this creature attacks, add {string.Concat(Enumerable.Repeat("{R}", n))}. This mana lasts until end of combat.)",
        }).ToList();
    }

    [GeneratedRegex(@"^(?:(?<commander>Commander ninjutsu)|Ninjutsu) (?<cost>(\{[0-9WUBRGC/P]+\})+)$", RegexOptions.IgnoreCase)]
    private static partial Regex NinjutsuLine();

    [GeneratedRegex(@"^Firebending (?<n>[0-9]+)$", RegexOptions.IgnoreCase)]
    private static partial Regex FirebendingLine();

    [GeneratedRegex(@"^Teamwork (?<n>[0-9]+)$")]
    private static partial Regex TeamworkLine();

    [GeneratedRegex(@"^Mayhem (?<cost>(\{[0-9WUBRGC/P]+\})+)$")]
    private static partial Regex MayhemLine();

    [GeneratedRegex(@"^Plot ((\{[0-9WUBRGC/P]+\})+)$")]
    private static partial Regex PlotLine();

    [GeneratedRegex(@"^Unearth(?: ((\{[0-9WUBRGC/P]+\})+)|—Pay (?<energy>[a-z]+) \{E\})$")]
    private static partial Regex UnearthLine();

    [GeneratedRegex(@"^Morph (?<cost>(\{[0-9WUBRGC/P]+\})+)$")]
    private static partial Regex MorphLine();

    [GeneratedRegex(@"^Morph—Reveal a (?<color>white|blue|black|red|green) card in your hand$")]
    private static partial Regex MorphRevealLine();

    [GeneratedRegex(@"^Morph—Return (?<n>an?|two) (?<type>Plains|Island|Swamp|Mountain|Forest)s? you control to (its|their) owner's hand$")]
    private static partial Regex MorphReturnLine();

    [GeneratedRegex(@"^Megamorph (?<cost>(\{[0-9WUBRGC/P]+\})+)$")]
    private static partial Regex MegamorphLine();

    [GeneratedRegex(@"^Disguise (?<cost>(\{[0-9WUBRGC/]+\})+)$")]
    private static partial Regex DisguiseLine();

    [GeneratedRegex(@"^Offspring (?<cost>(\{[0-9WUBRGC/P]+\})+)$")]
    private static partial Regex OffspringLine();

    /// <summary>Offspring's trigger (rule 702.175a), added to every card with an offspring cost.</summary>
    private static readonly Engine.Abilities.AbilityDefinition OffspringTrigger = Scripts.CardScriptParser.Parse("""
        { "abilities": [ { "trigger": "enters", "if": { "atLeast": "offspringPaid", "value": 1 },
          "effects": [ { "copy": "self", "setPower": 1, "setToughness": 1 } ],
          "text": "Offspring — When this creature enters, if its offspring cost was paid, create a token that's a copy of it, except it's 1/1." } ] }
        """).Abilities[0];

    [GeneratedRegex(@"^Afflict \d+", RegexOptions.Multiline)]
    private static partial Regex AfflictLine();

    [GeneratedRegex(@"^Dash (?<cost>(\{[0-9WUBRGCXP/]+\})+)$")]
    private static partial Regex DashLine();

    [GeneratedRegex(@"^Miracle (?<cost>(\{[0-9WUBRGCXP/]+\})+)$")]
    private static partial Regex MiracleLine();

    [GeneratedRegex(@"^Madness (?<cost>(\{[0-9WUBRGCXP/]+\})+)$")]
    private static partial Regex MadnessLine();

    [GeneratedRegex(@"^Replicate (?<cost>(\{[0-9WUBRGCXP/]+\})+)$")]
    private static partial Regex ReplicateLine();

    [GeneratedRegex(@"^Spectacle (?<cost>(\{[0-9WUBRGCXP/]+\})+)$")]
    private static partial Regex SpectacleLine();

    [GeneratedRegex(@"^Overload (?<cost>(\{[0-9WUBRGCXP/]+\})+)$")]
    private static partial Regex OverloadLine();

    [GeneratedRegex(@"^Emerge (?<cost>(\{[0-9WUBRGCXP/]+\})+)$")]
    private static partial Regex EmergeLine();

    [GeneratedRegex(@"^Splice onto (?:Arcane|instant or sorcery) (?<cost>(\{[0-9WUBRGCXP/]+\})+)$")]
    private static partial Regex SpliceLine();

    [GeneratedRegex(@"^Escalate (?<cost>(\{[0-9WUBRGCXP/]+\})+)$")]
    private static partial Regex EscalateLine();

    [GeneratedRegex(@"^Devour (?<n>\d+)$")]
    private static partial Regex DevourLine();

    [GeneratedRegex(@"^Evoke (?<cost>(\{[0-9WUBRGC/]+\})+)$")]
    private static partial Regex EvokeLine();

    /// <summary>"Warp {1}{G}" (rule 702.185a); the cost may have {X}. "Warp—{B}, Pay 2 life" adds life to pay.</summary>
    [GeneratedRegex(@"^Warp(?: |—)(?<cost>(\{[0-9WUBRGCX/]+\})+)(?:, [Pp]ay (?<life>\d+) life)?$")]
    private static partial Regex WarpLine();

    /// <summary>"Sneak {1}{U}": an alternative cost during the declare blockers step.</summary>
    [GeneratedRegex(@"^Sneak (?<cost>(\{[0-9WUBRGCX/]+\})+)$")]
    private static partial Regex SneakLine();

    /// <summary>"Web-slinging {W}": an alternative cost that also returns a tapped creature the caster controls to its owner's hand.</summary>
    [GeneratedRegex(@"^Web-slinging (?<cost>(\{[0-9WUBRGCX/]+\})+)$")]
    private static partial Regex WebSlingingLine();

    /// <summary>The life a "Warp—{cost}, Pay N life" line asks for (0 when none).</summary>
    private static int WarpLifeCost(string oracleText) =>
        ReminderText().Replace(oracleText, "").Split('\n').Select(l => WarpLine().Match(WithoutLabel(l.Trim().TrimEnd('.'))))
            .FirstOrDefault(m => m.Success) is { } m && m.Groups["life"].Success ? int.Parse(m.Groups["life"].Value) : 0;

    [GeneratedRegex(@"^Evoke—Exile an? (?<color>white|blue|black|red|green) card from your hand$")]
    private static partial Regex EvokeExileLine();

    /// <summary>The color of "Evoke—Exile a green card from your hand" (W, U, B, R or G), or null.</summary>
    private static string? EvokeExileColor(string oracleText) =>
        ReminderText().Replace(oracleText, "").Split('\n').Select(l => EvokeExileLine().Match(l.Trim().TrimEnd('.'))).FirstOrDefault(m => m.Success) is { } m
            ? m.Groups["color"].Value switch { "white" => "W", "blue" => "U", "black" => "B", "red" => "R", _ => "G" } : null;

    /// <summary>Evoke's trigger (rule 702.74a), added to every card with an evoke cost.</summary>
    private static readonly Engine.Abilities.AbilityDefinition EvokeTrigger = Scripts.CardScriptParser.Parse("""
        { "abilities": [ { "trigger": "enters", "if": "evoked", "effects": [ { "sacrificeIt": "self" } ],
          "text": "Evoke — When this creature enters, if its evoke cost was paid, its controller sacrifices it." } ] }
        """).Abilities[0];

    [GeneratedRegex(@"^Escape—(?<cost>(\{[0-9WUBRGC/P]+\})+), Exile (?<n>[a-z]+|[0-9]+) other cards from your graveyard$")]
    private static partial Regex EscapeLine();

    [GeneratedRegex(@"^Escape—(?<cost>(\{[0-9WUBRGC/P]+\})+), Exile any number of other cards from your graveyard with (?<n>[a-z]+|[0-9]+) or more card types among them$")]
    private static partial Regex EscapeTypesLine();

    [GeneratedRegex(@"^(?:~|This creature|This permanent) escapes with (?:an?|(?<n>[a-z]+|[0-9]+)) \+1/\+1 counters? on it$")]
    private static partial Regex EscapesWithLine();

    [GeneratedRegex(@"^Toxic (?<n>[0-9]+)$")]
    private static partial Regex ToxicLine();

    [GeneratedRegex(@"^Vanishing (?<n>[0-9]+)$")]
    private static partial Regex VanishingLine();

    [GeneratedRegex(@"^Modular (?<n>[0-9]+)$")]
    private static partial Regex ModularLine();

    /// <summary>Ravenous's trigger (rule 702.156a); its "enters with X +1/+1 counters" is <see cref="Engine.Cards.CardDefinition.EntersWithXCounters"/>.</summary>
    /// <summary>
    /// Station (rule 702.184a): "Tap another untapped creature you control: Put a number of charge counters on this permanent
    /// equal to the tapped creature's power. Activate only as a sorcery." It goes before the station symbols' abilities, as printed.
    /// </summary>
    private static readonly Engine.Abilities.AbilityDefinition StationAbility = Scripts.CardScriptParser.Parse("""
        { "abilities": [ { "cost": "tapCreatures:1", "sorcery": true, "effects": [ { "counters": "tappedPower", "kind": "charge", "what": "self" } ],
          "text": "Station (Tap another creature you control: Put charge counters equal to its power on this permanent. Station only as a sorcery.)" } ] }
        """).Abilities[0];

    /// <summary>The station ability, with the card's own reminder text, before the first station symbol's ability (rule 721.4).</summary>
    private static List<Engine.Abilities.AbilityDefinition> WithStation(IReadOnlyList<Engine.Abilities.AbilityDefinition> abilities, string oracleText)
    {
        var line = oracleText.Split('\n').FirstOrDefault(l => l.StartsWith("Station", StringComparison.Ordinal));
        var ability = line is null ? StationAbility : StationAbility with { Text = line };
        var list = abilities.ToList();
        int at = list.FindIndex(a => a is Engine.Abilities.StaticAbility { While: Engine.Abilities.SourceHasCounters { Kind: Engine.Abilities.CounterKind.Charge } });
        list.Insert(at < 0 ? list.Count : at, ability);
        return list;
    }

    private static readonly Engine.Abilities.AbilityDefinition RavenousTrigger = Scripts.CardScriptParser.Parse("""
        { "abilities": [ { "trigger": "enters", "if": { "atLeast": "X", "value": 5 }, "effects": [ { "draw": 1 } ],
          "text": "Ravenous — When this permanent enters, if X is 5 or more, draw a card." } ] }
        """).Abilities[0];

    [GeneratedRegex(@"^Impending (?<count>[0-9]+)—(?<cost>(\{[0-9WUBRGC/P]+\})+)$")]
    private static partial Regex ImpendingLine();

    /// <summary>"If [this card] would be put into a graveyard from anywhere, exile it instead."</summary>
    private static bool ExilesItselfInstead(string line, string name) =>
        line.Trim().TrimEnd('.') == $"If {name} would be put into a graveyard from anywhere, exile it instead";

    [GeneratedRegex(@"^Disturb (?<cost>(\{[0-9XWUBRGCP/]+\})+)$")]
    private static partial Regex DisturbLine();
    [GeneratedRegex(@"^Flashback ((\{[0-9XWUBRGCP/]+\})+)$")]
    private static partial Regex FlashbackLine();

    [GeneratedRegex(@"^[Ww]ard(?: (?<mana>(\{[0-9WUBRGC/P]+\})+)|—(?:(?<mana>(\{[0-9WUBRGC/P]+\})+), )?[Pp]ay (?<life>\d+) life)$")]
    private static partial Regex WardLine();

    /// <summary>The comma inside "ward—{2}, Pay 2 life".</summary>
    [GeneratedRegex(@"(?<=\b[Ww]ard—(\{[0-9WUBRGC/P]+\})+), (?=[Pp]ay )")]
    private static partial Regex WardCostComma();

    [GeneratedRegex(@"^(This land|This creature|This artifact|This permanent) enters tapped$")]
    private static partial Regex EntersTappedLine();
}
