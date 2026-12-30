// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Arcanum.Engine.Cards;

public sealed partial record CardDefinition
{
    /// <summary>
    /// Mutate [cost] (rule 702.140a): "You may pay [cost] rather than pay this spell's mana cost. If you do, it becomes a mutating creature spell
    /// and targets a non-Human creature with the same owner as this spell." Null: no mutate.
    /// </summary>
    public Mana.ManaCost? Mutate { get; init; }

    /// <summary>"You may cast this card from your graveyard using its mutate ability."</summary>
    public bool MutateFromGraveyard { get; init; }

    /// <summary>What a mutating creature spell targets (rule 702.140a); null for any other object.</summary>
    public Abilities.TargetSpec? MutateTarget { get; init; }

    /// <summary>The card as a mutating creature spell, kept per definition object (not in a field: "with" would copy it).</summary>
    private static readonly ConditionalWeakTable<CardDefinition, CardDefinition> MutatingSpells = new();

    /// <summary>What a mutating spell targets, as the question asks for it (on its own, so it is listed among the texts to translate).</summary>
    private static readonly string MutateTargetWords = "non-Human creature to mutate onto";

    /// <summary>This card cast for its mutate cost: still a creature spell, with a target.</summary>
    public CardDefinition AsMutating() => MutatingSpells.GetValue(this, _ => this with
    {
        MutateTarget = new Arcanum.Engine.Abilities.TargetSpec(Arcanum.Engine.Abilities.TargetKind.Creature, Arcanum.Engine.Abilities.ControllerFilter.Any)
        {
            Filter = new Arcanum.Engine.Abilities.ObjectFilter(Types: CardType.Creature, ExcludedSubtype: "Human", Controller: Arcanum.Engine.Abilities.ControllerFilter.Any) { SameOwnerAsSource = true },
            Text = MutateTargetWords,
        },
    });

    /// <summary>What a merged permanent has only from its topmost card or token (rule 731.2a): everything that isn't an ability.</summary>
    private static readonly HashSet<string> TopmostOnly = new()
    {
        nameof(OracleId), nameof(Name), nameof(ManaCost), nameof(NoManaCost), nameof(Types), nameof(Supertypes), nameof(Subtypes), nameof(Power), nameof(Toughness),
        nameof(Loyalty), nameof(Defense), nameof(Colors), nameof(ColorIdentity), nameof(IsEmblem), nameof(IsToken), nameof(ImageKey), nameof(ImageByName), nameof(Foil),
        nameof(Surge), nameof(Etched), nameof(SpecialFoil), nameof(OracleText), nameof(BackFace), nameof(FlippedFace), nameof(IsModalDoubleFaced), nameof(MeldResult),
        nameof(IsMeldResult), nameof(SplitHalves), nameof(Adventure), nameof(Prototype), nameof(Mutate), nameof(MutateTarget), nameof(Spell), nameof(EnchantTarget), nameof(Abilities),
    };

    private static readonly CardDefinition Plain = new() { Name = "" };

    /// <summary>The properties an ability of a card can be written in, each with the value that means "none".</summary>
    private static readonly Lazy<IReadOnlyList<(PropertyInfo Property, object? None)>> AbilityProperties = new(() =>
        typeof(CardDefinition).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanWrite && p.GetIndexParameters().Length == 0 && !TopmostOnly.Contains(p.Name))
            .Select(p => (p, p.GetValue(Plain))).ToList());

    /// <summary>
    /// The characteristics of a permanent represented by several cards or tokens (rules 702.140e, 731.2a): those of the topmost one, with the
    /// abilities of all of them. <paramref name="parts"/> goes from top to bottom; <paramref name="Age"/> is the order in which they came
    /// together, so an ability keeps its place among the permanent's abilities when another card merges with it.
    /// </summary>
    internal static CardDefinition Merge(IReadOnlyList<(CardDefinition Definition, int Age)> parts)
    {
        var top = parts[0].Definition;
        if (parts.Count == 1) return top;
        var merged = top with
        {
            Abilities = parts.OrderBy(p => p.Age).SelectMany(p => p.Definition.Abilities).ToList(),
            OracleText = string.Join("\n", parts.Select(p => p.Definition.OracleText).Where(t => t.Length > 0)),
        };
        foreach (var (property, none) in AbilityProperties.Value)
        {
            var values = parts.Select(p => property.GetValue(p.Definition)).Where(v => !IsNone(v, none)).ToList();
            if (values.Count == 0 || values.Count == 1 && ReferenceEquals(values[0], property.GetValue(top))) continue;
            property.SetValue(merged, values.Count == 1 ? values[0] : Combined(property.PropertyType, values));
        }
        return merged;
    }

    private static bool IsNone(object? value, object? none) =>
        value is null || Equals(value, none) || value is ICollection { Count: 0 } || value is IEnumerable list and not string && !list.GetEnumerator().MoveNext();

    /// <summary>The same kind of ability on more than one part: every flag, every listed element; otherwise the one nearest the top.</summary>
    private static object? Combined(Type type, IReadOnlyList<object?> values)
    {
        if (type == typeof(bool)) return true;
        if (type.IsEnum && type.IsDefined(typeof(FlagsAttribute), false))
            return Enum.ToObject(type, values.Aggregate(0L, (all, v) => all | Convert.ToInt64(v)));
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IReadOnlyList<>))
        {
            var all = Array.CreateInstance(type.GetGenericArguments()[0], values.Sum(v => ((IEnumerable)v!).Cast<object?>().Count()));
            int i = 0;
            foreach (var element in values.SelectMany(v => ((IEnumerable)v!).Cast<object?>())) all.SetValue(element, i++);
            return all;
        }
        return values[0];
    }
}
