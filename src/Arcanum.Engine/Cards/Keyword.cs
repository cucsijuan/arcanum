// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Engine.Cards;

/// <summary>Keyword abilities the engine implements directly (rule 702).</summary>
public enum Keyword
{
    Flying,
    Reach,
    Vigilance,
    Haste,
    Defender,
    Menace,
    Trample,
    Deathtouch,
    Lifelink,
    FirstStrike,
    DoubleStrike,
    Indestructible,
    Hexproof,
    Shroud,
    /// <summary>Can be cast any time its controller could cast an instant (rule 702.8).</summary>
    Flash,
    /// <summary>"Whenever you cast a noncreature spell, this creature gets +1/+1 until end of turn" (rule 702.108).</summary>
    Prowess,
    /// <summary>"This object is every creature type" (rule 702.73).</summary>
    Changeling,
    /// <summary>"This creature can't block." (not a printed keyword; used by static abilities).</summary>
    CantBlock,
    /// <summary>"This creature can't be blocked."</summary>
    CantBeBlocked,
    /// <summary>"This creature can't attack."</summary>
    CantAttack,
    /// <summary>"This permanent doesn't untap during its controller's untap step."</summary>
    DoesntUntap,
    /// <summary>"Must be blocked this turn if able."</summary>
    MustBeBlocked,
    /// <summary>Protection from everything (rule 702.16): can't be targeted, blocked, damaged, enchanted or equipped.</summary>
    ProtectionFromEverything,
    /// <summary>Protection from a color (rule 702.16): the same, against sources of that color.</summary>
    ProtectionFromWhite,
    ProtectionFromBlue,
    ProtectionFromBlack,
    ProtectionFromRed,
    ProtectionFromGreen,
    /// <summary>Protection from multicolored (rule 702.16): from sources with two or more colors.</summary>
    ProtectionFromMulticolored,
    /// <summary>"If you control three or more artifacts, legendaries, and/or Sagas, you have an enduring story for the rest of the game."</summary>
    Storied,
    /// <summary>"If you control ten or more permanents, you get the city's blessing for the rest of the game" (rule 702.131).</summary>
    Ascend,
    /// <summary>Can block or be blocked only by creatures with shadow (rule 702.28).</summary>
    Shadow,
    /// <summary>Landwalk (rule 702.14): can't be blocked as long as the defending player controls a land of that type.</summary>
    Islandwalk,
    Swampwalk,
    Forestwalk,
    Mountainwalk,
    Plainswalk,
    /// <summary>When cast, exile cards from the top until a cheaper nonland card, which may be cast free (rule 702.85).</summary>
    Cascade,
    /// <summary>"Can't be blocked by more than one creature."</summary>
    CantBeBlockedByMoreThanOne,
    /// <summary>Nonbasic landwalk (rule 702.14c): can't be blocked as long as the defending player controls a nonbasic land.</summary>
    NonbasicLandwalk,
    /// <summary>"If this creature would untap during your untap step, remove a +1/+1 counter from it instead. If you do, untap it."</summary>
    UntapsByRemovingCounter,
    /// <summary>"Assigns combat damage equal to its toughness rather than its power" (rule 510.1c).</summary>
    AssignsDamageByToughness,
    /// <summary>"Attacks each combat if able" (rule 508.1d), when an effect gives it.</summary>
    AttacksEachCombat,
    /// <summary>While this spell is on the stack, players can't cast spells or activate abilities that aren't mana abilities (rule 702.61).</summary>
    SplitSecond,
    /// <summary>Can't be blocked by creatures with greater power (rule 702.118).</summary>
    Skulk,
    /// <summary>Can't be blocked except by creatures with horsemanship (rule 702.31).</summary>
    Horsemanship,
    /// <summary>Whenever a creature you control attacks alone, it gets +1/+1 until end of turn (rule 702.83).</summary>
    Exalted,
    /// <summary>"All creatures able to block this creature do so" (a blocking requirement for each of them, rule 509.1c).</summary>
    Lure,
    /// <summary>"This creature can block any number of creatures" (rule 509.1a).</summary>
    CanBlockAnyNumber,
    /// <summary>"This creature can't attack alone" (rule 506.5): it attacks only if another creature also attacks.</summary>
    CantAttackAlone,
    /// <summary>"This creature can't block alone" (rule 506.5): it blocks only if another creature also blocks.</summary>
    CantBlockAlone,
    /// <summary>"Can attack as though it didn't have defender" (rule 702.3b).</summary>
    CanAttackWithDefender,
    /// <summary>"This creature can block an additional creature each combat" (rule 509.1a).</summary>
    CanBlockAdditional,
    /// <summary>"This creature can block only creatures with flying" (a blocking restriction, rule 509.1b).</summary>
    CanBlockOnlyFlyers,
    /// <summary>On a planeswalker: "No more than one creature can attack this planeswalker each combat" (an attack restriction).</summary>
    OneAttackerAtMost,
    /// <summary>"If its power is negative, it assigns combat damage as though its power were positive."</summary>
    AssignsNegativePowerAsPositive,
    /// <summary>Can't be blocked except by artifact creatures and/or creatures that share a color with it (rule 702.13).</summary>
    Intimidate,
    /// <summary>Can't be blocked except by artifact creatures and/or black creatures (rule 702.36).</summary>
    Fear,
    /// <summary>"Whenever this creature attacks, it gets +1/+1 until end of turn for each opponent you attacked with a creature this combat" (rule 702.121).</summary>
    Melee,
    /// <summary>
    /// "Whenever a creature you control enters, if that creature's power and/or toughness is greater than this creature's, put a +1/+1
    /// counter on this creature" (rule 702.100).
    /// </summary>
    Evolve,
    /// <summary>"Whenever this creature attacks with another creature with greater power, put a +1/+1 counter on this creature" (rule 702.149).</summary>
    Training,
    /// <summary>Damage it deals to a creature is dealt as -1/-1 counters its controller puts on that creature (rules 702.80, 120.3d).</summary>
    Wither,
    /// <summary>"Can't become untapped": nothing untaps it, so a stun counter on it isn't removed either (rule 122.1d).</summary>
    CantBecomeUntapped,
    /// <summary>"Can't have counters put on it."</summary>
    CantHaveCounters,
    /// <summary>"When this permanent is put into a graveyard from the battlefield, if it had no -1/-1 counters on it, return it with a -1/-1 counter" (rule 702.79).</summary>
    Persist,
    /// <summary>The same with +1/+1 counters (rule 702.93).</summary>
    Undying,
    /// <summary>"Hexproof from each of its colors": opponents' sources sharing a color with it can't target it (rule 702.11d).</summary>
    HexproofFromItsColors,
    /// <summary>"This creature can't block. When this creature attacks, sacrifice it at end of combat" (rule 702.147a).</summary>
    Decayed,
    /// <summary>
    /// "If it is night, this permanent enters transformed", "as it becomes night, if this permanent is front face up, transform it", and "this
    /// permanent can't transform except due to its daybound ability" (rule 702.145b).
    /// </summary>
    Daybound,
    /// <summary>"As it becomes day, if this permanent is back face up, transform it", and "this permanent can't transform except due to its nightbound ability" (rule 702.145e).</summary>
    Nightbound,
    /// <summary>"Whenever this creature becomes blocked by a creature without flanking, the blocking creature gets -1/-1 until end of turn" (rule 702.25a).</summary>
    Flanking,
    /// <summary>"Whenever this creature attacks, each other attacking creature gets +1/+0 until end of turn" (rule 702.91a).</summary>
    BattleCry,
    /// <summary>"Whenever this creature attacks, put a +1/+1 counter on target attacking creature with lesser power" (rule 702.134a).</summary>
    Mentor,
    /// <summary>"This creature enters with your choice of a +1/+1 counter on it or haste" (rule 702.136a).</summary>
    Riot,
    /// <summary>
    /// "Whenever this creature attacks, for each opponent other than defending player, you may create a token that's a copy of this creature
    /// that's tapped and attacking that player or a planeswalker they control. Exile the tokens at end of combat" (rule 702.116a).
    /// </summary>
    Myriad,
    /// <summary>"Hexproof from monocolored": opponents' monocolored spells and abilities from monocolored sources can't target it (rule 702.11d).</summary>
    HexproofFromMonocolored,
    /// <summary>
    /// "Whenever you cast a spell, you may pay {W/B}. If you do, each opponent loses 1 life and you gain life equal to the total life
    /// lost this way" (rule 702.101a).
    /// </summary>
    Extort,
    /// <summary>Damage it deals to a creature is -1/-1 counters, and to a player poison counters instead of life loss (rules 702.90, 120.3b).</summary>
    Infect,
    /// <summary>"If enchanted permanent would be destroyed, instead remove all damage marked on it and destroy this Aura" (rule 702.89a).</summary>
    UmbraArmor,
    /// <summary>"[Its controller] may have it assign its combat damage as though it weren't blocked" (rule 510.1c).</summary>
    MayAssignDamageAsThoughUnblocked,
    /// <summary>Desertwalk (rule 702.14): can't be blocked as long as the defending player controls a Desert.</summary>
    Desertwalk,
    /// <summary>"When this creature enters, you may sacrifice a creature" (rule 702.110a).</summary>
    Exploit,
    /// <summary>Start your engines! (rule 702.179a): a player who controls a permanent with it and has no speed gets speed 1 (704.5z).</summary>
    StartYourEngines,

    /// <summary>"If this creature would die, exile it instead", gained from an effect.</summary>
    ExiledInsteadOfDying,
    /// <summary>"Blocks each combat if able" (rule 509.1c), or "blocks this turn if able" when given until end of turn.</summary>
    BlocksEachCombat,
    /// <summary>"You may have this permanent enter with an additional +1/+1 counter on it" and "This permanent can't block as long as it has a +1/+1 counter on it" (rule 702.98a).</summary>
    Unleash,
    /// <summary>"Hexproof from multicolored": opponents' multicolored spells and abilities from multicolored sources can't target it (rule 702.11d).</summary>
    HexproofFromMulticolored,
    /// <summary>"Can't be beamed up": it can't be the creature returned to pay a beam me up cost.</summary>
    CantBeBeamedUp,
    /// <summary>Artifact landwalk (rule 702.14c): can't be blocked as long as the defending player controls an artifact land.</summary>
    ArtifactLandwalk,
    /// <summary>Trample over planeswalkers (rule 702.19c): trample, and damage to a planeswalker it attacks past lethal may go to that planeswalker's controller.</summary>
    TrampleOverPlaneswalkers,
    /// <summary>Protection from colorless (rule 702.16): from colorless sources.</summary>
    ProtectionFromColorless,
    /// <summary>"Protection from permanents with corruption counters on them" (rule 702.16): from permanents with a corruption counter.</summary>
    ProtectionFromCorruptedPermanents,
    /// <summary>"Can block an additional ninety-nine creatures each combat" (rule 509.1a): it can block up to one hundred attackers.</summary>
    CanBlockAdditionalNinetyNine,
    /// <summary>"This creature can block an additional seven creatures each combat."</summary>
    CanBlockAdditionalSeven,
    /// <summary>"Enchanted creature can't transform" (rule 701.27: whatever would transform it does nothing).</summary>
    CantTransform,
    /// <summary>"Can only attack alone" (rule 506.5): it can't attack while other creatures attack.</summary>
    CanOnlyAttackAlone,
    /// <summary>Soulbond (rule 702.95): pairs with another unpaired creature you control when either enters.</summary>
    Soulbond,
    /// <summary>Haunt (rule 702.55): exiled haunting a creature when it dies (or, for a spell, after it resolves).</summary>
    Haunt,
    /// <summary>Assist (rule 702.132): another player can pay up to the generic part of this spell's total cost.</summary>
    Assist,
    /// <summary>Banding (rule 702.22): attacks in bands; the attacking player divides the damage of creatures blocking it, the defending player that of creatures it blocks.</summary>
    Banding,
    /// <summary>"Hexproof from activated and triggered abilities" (rule 702.11d): opponents' activated and triggered abilities can't target it.</summary>
    HexproofFromAbilities,
    /// <summary>"Protection from spells and from permanents that were cast this turn" (rule 702.16).</summary>
    ProtectionFromSpellsAndCastThisTurn,
    /// <summary>"Can't crew Vehicles": it can't be tapped to pay a crew cost.</summary>
    CantCrew,
    /// <summary>"Its activated abilities can't be activated unless they're mana abilities."</summary>
    CantActivateNonManaAbilities,
    /// <summary>"Protection from spells that are one or more colors" (rule 702.16): from colored spells, not from permanents or abilities.</summary>
    ProtectionFromColoredSpells,
}

public static class Keywords
{
    private static readonly Dictionary<string, Keyword> ByName = Enum.GetValues<Keyword>()
        .Select(k => (Name: Normalize(k.ToString()), Keyword: k))
        // Printed names too ("Can block any number of creatures"), where they differ from the enum's.
        .Concat(Enum.GetValues<Keyword>().Select(k => (Name: Normalize(DisplayName(k)), Keyword: k)))
        .DistinctBy(x => x.Name)
        .ToDictionary(x => x.Name, x => x.Keyword);

    /// <summary>Printed names of supported keywords ("First strike", ...), for card support checks.</summary>
    public static IReadOnlyCollection<string> SupportedNames { get; } = Enum.GetValues<Keyword>().Select(DisplayName).ToList();

    public static bool TryParse(string name, out Keyword keyword) => ByName.TryGetValue(Normalize(name), out keyword);

    public static IReadOnlySet<Keyword> ParseAll(IEnumerable<string> names)
    {
        var set = new HashSet<Keyword>();
        foreach (var name in names)
            if (TryParse(name, out var k)) set.Add(k);
        return set;
    }

    public static string DisplayName(Keyword keyword) => keyword switch
    {
        Keyword.FirstStrike => "First strike",
        Keyword.DoubleStrike => "Double strike",
        Keyword.CantBlock => "Can't block",
        Keyword.CantBeBlocked => "Can't be blocked",
        Keyword.CantAttack => "Can't attack",
        Keyword.DoesntUntap => "Doesn't untap",
        Keyword.CantBeBeamedUp => "Can't be beamed up",
        Keyword.CantCrew => "Can't crew Vehicles",
        Keyword.CantActivateNonManaAbilities => "Its activated abilities can't be activated unless they're mana abilities",
        Keyword.ProtectionFromEverything => "Protection from everything",
        Keyword.ProtectionFromWhite => "Protection from white",
        Keyword.ProtectionFromBlue => "Protection from blue",
        Keyword.ProtectionFromBlack => "Protection from black",
        Keyword.ProtectionFromRed => "Protection from red",
        Keyword.ProtectionFromGreen => "Protection from green",
        Keyword.ProtectionFromMulticolored => "Protection from multicolored",
        Keyword.MustBeBlocked => "Must be blocked",
        Keyword.CantBeBlockedByMoreThanOne => "Can't be blocked by more than one creature",
        Keyword.NonbasicLandwalk => "Nonbasic landwalk",
        Keyword.ArtifactLandwalk => "Artifact landwalk",
        Keyword.TrampleOverPlaneswalkers => "Trample over planeswalkers",
        Keyword.ProtectionFromColorless => "Protection from colorless",
        Keyword.ProtectionFromCorruptedPermanents => "Protection from permanents with corruption counters on them",
        Keyword.UntapsByRemovingCounter => "Untaps only by removing a +1/+1 counter",
        Keyword.AssignsDamageByToughness => "Assigns combat damage equal to its toughness",
        Keyword.AttacksEachCombat => "Attacks each combat if able",
        Keyword.BlocksEachCombat => "Blocks each combat if able",
        Keyword.SplitSecond => "Split second",
        Keyword.BattleCry => "Battle cry",
        Keyword.HexproofFromMonocolored => "Hexproof from monocolored",
        Keyword.HexproofFromMulticolored => "Hexproof from multicolored",
        Keyword.HexproofFromAbilities => "Hexproof from activated and triggered abilities",
        Keyword.ProtectionFromSpellsAndCastThisTurn => "Protection from spells and from permanents that were cast this turn",
        Keyword.ProtectionFromColoredSpells => "Protection from spells that are one or more colors",
        Keyword.Lure => "All creatures able to block it do so",
        Keyword.CanBlockAnyNumber => "Can block any number of creatures",
        Keyword.CantAttackAlone => "Can't attack alone",
        Keyword.CantBlockAlone => "Can't block alone",
        Keyword.CanAttackWithDefender => "Can attack as though it didn't have defender",
        Keyword.CanBlockAdditional => "Can block an additional creature each combat",
        Keyword.CanBlockOnlyFlyers => "Can block only creatures with flying",
        Keyword.CanBlockAdditionalSeven => "Can block an additional seven creatures each combat",
        Keyword.CantTransform => "Can't transform",
        Keyword.CanBlockAdditionalNinetyNine => "Can block an additional ninety-nine creatures each combat",
        Keyword.CanOnlyAttackAlone => "Can only attack alone",
        Keyword.Soulbond => "Soulbond",
        Keyword.Haunt => "Haunt",
        Keyword.Assist => "Assist",
        Keyword.Banding => "Banding",
        Keyword.OneAttackerAtMost => "No more than one creature can attack this planeswalker each combat",
        Keyword.AssignsNegativePowerAsPositive => "Assigns combat damage as though its negative power were positive",
        Keyword.CantBecomeUntapped => "Can't become untapped",
        Keyword.CantHaveCounters => "Can't have counters put on it",
        Keyword.HexproofFromItsColors => "Hexproof from each of its colors",
        Keyword.UmbraArmor => "Umbra armor",
        Keyword.MayAssignDamageAsThoughUnblocked => "May assign combat damage as though it weren't blocked",
        Keyword.StartYourEngines => "Start your engines!",
        Keyword.ExiledInsteadOfDying => "Exiled instead of dying",
        _ => keyword.ToString(),
    };

    /// <summary>The protection keyword for a color letter (W, U, B, R, G).</summary>
    public static Keyword? ProtectionFrom(string color) => color switch
    {
        "W" => Keyword.ProtectionFromWhite, "U" => Keyword.ProtectionFromBlue, "B" => Keyword.ProtectionFromBlack,
        "R" => Keyword.ProtectionFromRed, "G" => Keyword.ProtectionFromGreen, "C" => Keyword.ProtectionFromColorless, _ => null,
    };

    private static string Normalize(string name) => name.Replace(" ", "").Replace("-", "").Replace("'", "").ToLowerInvariant();
}
