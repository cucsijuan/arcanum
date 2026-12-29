// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Engine.Mana;

/// <summary>
/// Mana with strings attached (rule 106.6): it can only be spent on what <see cref="OnlyFor"/> allows (spells, and
/// abilities too when <see cref="AbilitiesToo"/>), or something happens when it is spent (<see cref="Rider"/>).
/// </summary>
public sealed record ManaUnit(ManaType Type, Core.CardId Source, Abilities.ObjectFilter? OnlyFor, bool AbilitiesToo, Abilities.ManaRider Rider)
{
    /// <summary>Produced by a snow source ({S} can be paid with it, rule 107.4h).</summary>
    public bool Snow { get; init; }

    /// <summary>Besides the spells it may pay for, it may pay for equip abilities only (<see cref="Cards.ManaOption.EquipOnly"/>).</summary>
    public bool EquipOnly { get; init; }

    /// <summary>It may pay for power-up abilities only (<see cref="Cards.ManaOption.PowerUpOnly"/>).</summary>
    public bool PowerUpOnly { get; init; }

    /// <summary>"This mana can't be spent to cast spells from your hand."</summary>
    public bool NotForSpellsFromHand { get; init; }

    /// <summary>It pays only for abilities (of <see cref="OnlyFor"/> sources), never for spells (<see cref="Cards.ManaOption.AbilitiesOnly"/>).</summary>
    public bool AbilitiesOnly { get; init; }

    /// <summary>Besides the spells it may pay for, it may pay for any activated ability (<see cref="Cards.ManaOption.AnyAbility"/>).</summary>
    public bool AnyAbility { get; init; }

    /// <summary>It may be spent only on costs that contain {X} (<see cref="Cards.ManaOption.XCostsOnly"/>).</summary>
    public bool XCostsOnly { get; init; }

    /// <summary>Besides the spells it may pay for, it may pay to unlock a door (<see cref="Cards.ManaOption.ForUnlock"/>) or turn a permanent face up.</summary>
    public bool ForUnlock { get; init; }
    public bool ForFaceUp { get; init; }
    /// <summary>It may pay a morph cost or a manifested creature's mana cost to turn it face up (<see cref="Cards.ManaOption.ForMorph"/>).</summary>
    public bool ForMorph { get; init; }

    /// <summary>"This mana can't be spent to pay generic mana costs": only colored (or colorless) symbols.</summary>
    public bool CantPayGeneric { get; init; }

    /// <summary>Produced by an artifact source ("for each mana from an artifact source spent to cast it"), otherwise plain mana.</summary>
    public bool FromArtifact { get; init; }

    /// <summary>Produced by a Desert ("for each mana from a Desert spent to cast this spell").</summary>
    public bool FromDesert { get; init; }

    /// <summary>Produced by a Treasure ("if mana from a Treasure was spent to cast this spell").</summary>
    public bool FromTreasure { get; init; }

    /// <summary>"… or to gain a Class level" (besides the spells of <see cref="OnlyFor"/>).</summary>
    public bool ForClassLevels { get; init; }

    /// <summary>Produced by a creature ("spend only mana produced by creatures to cast this spell").</summary>
    public bool FromCreature { get; init; }

    /// <summary>"Spend this mana only to foretell a card from your hand" (besides the spells of <see cref="OnlyFor"/>).</summary>
    public bool ForForetell { get; init; }

    /// <summary>"… or pay a cost that contains {C}" (besides the spells of <see cref="OnlyFor"/>).</summary>
    public bool ForColorlessCosts { get; init; }

    /// <summary>It doesn't empty between steps until the end of the turn.</summary>
    public bool UntilEndOfTurn { get; init; }

    /// <summary>Produced by a basic land ("spend only mana produced by basic lands to cast this spell").</summary>
    public bool FromBasicLand { get; init; }

    /// <summary>Stands for ordinary pool mana when asking whether a payment may use it (<see cref="Rules.ManaPayment.ApplyPool"/>).</summary>
    public static readonly ManaUnit Ordinary = new(ManaType.Colorless, default, null, true, Abilities.ManaRider.None);
}

public sealed class ManaPool
{
    private readonly int[] _amounts = new int[6];

    /// <summary>Restricted or rider mana, kept apart so it is only spent where it may be.</summary>
    private readonly List<ManaUnit> _special = new();

    public IReadOnlyList<ManaUnit> Special => _special;

    public void AddSpecial(ManaUnit unit) => _special.Add(unit);

    public void RemoveSpecial(ManaUnit unit)
    {
        if (!_special.Remove(unit)) throw new InvalidOperationException("That mana isn't in the pool.");
    }

    /// <summary>Mana that doesn't empty between steps until the end of the turn ("you don't lose this mana").</summary>
    private readonly int[] _untilEndOfTurn = new int[6];

    /// <summary>Ordinary mana of a type (spendable on anything).</summary>
    public int this[ManaType type] => _amounts[(int)type];

    /// <summary>All mana of a type, including restricted mana.</summary>
    public int AllOf(ManaType type) => _amounts[(int)type] + _special.Count(u => u.Type == type);

    public int Total => _amounts.Sum() + _special.Count;

    public bool IsEmpty => Total == 0;

    public void Add(ManaType type, int amount = 1) => _amounts[(int)type] += amount;

    public void Remove(ManaType type, int amount = 1)
    {
        if (_amounts[(int)type] < amount) throw new InvalidOperationException($"Not enough {type} mana in pool.");
        _amounts[(int)type] -= amount;
        // Spend ordinary mana first, then mana that lasts until end of combat, then mana that lasts until end of turn.
        int i = (int)type;
        _untilEndOfCombat[i] = Math.Min(_untilEndOfCombat[i], Math.Max(0, _amounts[i] - _untilEndOfTurn[i]));
        _untilEndOfTurn[i] = Math.Min(_untilEndOfTurn[i], _amounts[i]);
    }

    /// <summary>Mana that doesn't empty between steps until the end of combat ("this mana lasts until end of combat", firebending).</summary>
    private readonly int[] _untilEndOfCombat = new int[6];

    /// <summary>Adds mana that stays until the end of combat.</summary>
    public void AddUntilEndOfCombat(ManaType type, int amount = 1)
    {
        _amounts[(int)type] += amount;
        _untilEndOfCombat[(int)type] += amount;
    }

    /// <summary>Adds mana that stays until the end of the turn.</summary>
    public void AddUntilEndOfTurn(ManaType type, int amount = 1)
    {
        _amounts[(int)type] += amount;
        _untilEndOfTurn[(int)type] += amount;
    }

    /// <summary>Empties the pool between steps (rule 500.4), keeping mana that lasts until end of turn unless <paramref name="endOfTurn"/>.</summary>
    /// <param name="keep">Mana of this type isn't lost ("you don't lose unspent green mana as steps and phases end").</param>
    /// <param name="endOfCombat">The end of combat step is ending: mana that lasts until end of combat goes too.</param>
    public void Clear(bool endOfTurn = true, IReadOnlyCollection<ManaType>? keep = null, bool endOfCombat = false)
    {
        if (endOfTurn) Array.Clear(_untilEndOfTurn);
        if (endOfTurn || endOfCombat) Array.Clear(_untilEndOfCombat);
        for (int i = 0; i < _amounts.Length; i++)
            if (keep is null || !keep.Contains((ManaType)i)) _amounts[i] = Math.Max(_untilEndOfTurn[i] + _untilEndOfCombat[i], 0);
        _special.RemoveAll(u => (endOfTurn || !u.UntilEndOfTurn) && (keep is null || !keep.Contains(u.Type)));
    }

    /// <summary>"If you would lose unspent mana, that mana becomes colorless instead": every mana in the pool becomes {C} (restrictions stay).</summary>
    public void MakeColorless() => MakeAll(ManaType.Colorless);

    /// <summary>
    /// "If you would lose unspent mana, that mana becomes [type] instead": every mana in the pool becomes that type (restrictions stay,
    /// and mana that lasts until end of turn or combat still does).
    /// </summary>
    public void MakeAll(ManaType type)
    {
        Collapse(_amounts, type);
        Collapse(_untilEndOfTurn, type);
        Collapse(_untilEndOfCombat, type);
        for (int i = 0; i < _special.Count; i++) _special[i] = _special[i] with { Type = type };
    }

    private static void Collapse(int[] counts, ManaType type)
    {
        int total = counts.Sum();
        Array.Clear(counts);
        counts[(int)type] = total;
    }

    /// <summary>
    /// The mana added since <paramref name="before"/> is added again until there are <paramref name="times"/> times as much, with the same
    /// restrictions and duration ("it produces twice as much of that mana instead").
    /// </summary>
    /// <returns>The type of each mana added.</returns>
    public IReadOnlyList<ManaType> MultiplyAddedSince(ManaPool before, int times)
    {
        var added = new List<ManaType>();
        for (int i = 0; i < _amounts.Length; i++)
        {
            int extra = Math.Max(0, _amounts[i] - before._amounts[i]) * (times - 1);
            _untilEndOfTurn[i] += Math.Max(0, _untilEndOfTurn[i] - before._untilEndOfTurn[i]) * (times - 1);
            _untilEndOfCombat[i] += Math.Max(0, _untilEndOfCombat[i] - before._untilEndOfCombat[i]) * (times - 1);
            _amounts[i] += extra;
            added.AddRange(Enumerable.Repeat((ManaType)i, extra));
        }
        foreach (var unit in _special.Skip(before._special.Count).ToList())
            for (int n = 1; n < times; n++)
            {
                _special.Add(unit);
                added.Add(unit.Type);
            }
        return added;
    }

    /// <summary>
    /// When two or more mana were added since <paramref name="before"/>, that mana becomes one mana of <paramref name="type"/> instead
    /// ("it produces {C} instead of any other type and amount"), keeping the first added mana's spending restriction and duration.
    /// </summary>
    /// <returns>Whether the mana was replaced.</returns>
    public bool ReplaceAddedSinceWithOne(ManaPool before, ManaType type, Core.CardId source)
    {
        int added = Enumerable.Range(0, _amounts.Length).Sum(i => Math.Max(0, _amounts[i] - before._amounts[i])) + Math.Max(0, _special.Count - before._special.Count);
        if (added < 2) return false;
        var firstSpecial = _special.Skip(before._special.Count).FirstOrDefault();
        bool untilEndOfTurn = Enumerable.Range(0, _amounts.Length).Any(i => _untilEndOfTurn[i] > before._untilEndOfTurn[i]);
        bool untilEndOfCombat = Enumerable.Range(0, _amounts.Length).Any(i => _untilEndOfCombat[i] > before._untilEndOfCombat[i]);
        before._amounts.CopyTo(_amounts, 0);
        before._untilEndOfTurn.CopyTo(_untilEndOfTurn, 0);
        before._untilEndOfCombat.CopyTo(_untilEndOfCombat, 0);
        _special.RemoveRange(before._special.Count, _special.Count - before._special.Count);
        if (firstSpecial is not null) _special.Add(firstSpecial with { Type = type });
        else if (untilEndOfCombat) AddUntilEndOfCombat(type);
        else if (untilEndOfTurn) AddUntilEndOfTurn(type);
        else Add(type);
        return true;
    }

    public ManaPool Clone()
    {
        var copy = new ManaPool();
        _amounts.CopyTo(copy._amounts, 0);
        _untilEndOfTurn.CopyTo(copy._untilEndOfTurn, 0);
        _untilEndOfCombat.CopyTo(copy._untilEndOfCombat, 0);
        copy._special.AddRange(_special);
        return copy;
    }
}
