// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Engine.Abilities;

/// <summary>Effects carried out in <c>Game.Horizons.cs</c> (copying many objects on the stack, sweeping it, choices of color and land type).</summary>
public abstract record HorizonsEffect : Effect;

/// <summary>"Exile all other spells and counter all abilities." Exiling a spell isn't countering it: spells that can't be countered go too.</summary>
public sealed record ExileOtherSpellsCounterAbilities : HorizonsEffect;

/// <summary>"Each player chooses a color. Then exile each permanent unless it's colorless or it's only the color its controller chose."</summary>
public sealed record EachPlayerChoosesColorExileOthers : HorizonsEffect;

/// <summary>
/// "Choose target [spell]. Each opponent may copy that spell and may choose new targets for the copy they control. You copy that spell once
/// plus an additional time for each opponent who copied the spell this way. You may choose new targets for the copies you control."
/// </summary>
public sealed record TemptingCopies(Subject What) : HorizonsEffect;

/// <summary>
/// "If another opponent controls one or more nonland permanents that spell could target, choose one of those permanents. Copy that spell.
/// The copy targets the chosen permanent" (about the spell the ability triggered on, whose single target an opponent controls).
/// </summary>
public sealed record CopyForAnotherOpponentsPermanent : HorizonsEffect;

/// <summary>"Copy all spells you control, then copy all other activated and triggered abilities you control. You may choose new targets for the copies."</summary>
public sealed record CopyAllYouControlOnStack : HorizonsEffect;

/// <summary>"Copy that ability. You may choose new targets for the copy": the one kept with the trigger (<see cref="State.TriggerInfo.AbilityObject"/>).</summary>
public sealed record CopyRememberedAbility : HorizonsEffect;

/// <summary>"Choose a nonbasic land type": kept as the source's chosen type.</summary>
public sealed record ChooseNonbasicLandType : HorizonsEffect;
