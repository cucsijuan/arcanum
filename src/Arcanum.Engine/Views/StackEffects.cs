// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.Concurrent;
using System.Reflection;
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Core;
using Arcanum.Engine.State;

namespace Arcanum.Engine.Views;

/// <summary>
/// Which players a spell or ability on the stack does something to, for the board to say ("— Affects: Kofi"). "You" in its
/// text is its controller (rule 109.5); "each opponent" and "each player" are worked out now; a target that is a player,
/// and the controller or owner of a target, are those. Said only when every effect can be told this way: an effect on
/// cards other than its targets, a player chosen as it resolves, or an effect whose players aren't written as a subject
/// leaves the answer unknown (null), so the board never names a player it isn't sure of.
/// </summary>
public static class StackEffects
{
    /// <summary>Effects that act on their controller without naming a player ("the Ring tempts you", "scry 2").</summary>
    private static readonly HashSet<Type> ActOnController = new() { typeof(RingTemptsYou), typeof(Scry), typeof(Surveil) };

    /// <summary>The players <paramref name="item"/> affects, in seat order; null when that can't be told, or when it affects no player.</summary>
    public static IReadOnlyList<PlayerId>? AffectedPlayers(GameState state, StackItem item)
    {
        var ability = item switch
        {
            AbilityOnStack a => a.Ability,
            SpellOnStack s => s.Ability ?? state.GetCard(s.Card).Definition.Spell,
            _ => null,
        };
        // Modes not narrowed to the chosen ones: what it does isn't settled.
        if (ability is null || ability.Modes is not null) return null;
        var players = new HashSet<PlayerId>();
        var living = state.LivingPlayers.Select(p => p.Id).ToList();
        PlayerId? TargetPlayer(int index) => index < item.Targets.Count ? item.Targets[index].Target.Player : null;
        Card? TargetCard(int index) => index < item.Targets.Count && item.Targets[index].Target.Card is { } c ? state.GetCard(c) : null;
        foreach (var effect in EffectTree.All(ability))
        {
            var (subjects, nested) = Shape(effect.GetType());
            if (subjects.Length == 0)
            {
                if (ActOnController.Contains(effect.GetType())) players.Add(item.Controller);
                else if (!nested) return null; // its players aren't written as a subject
                continue;
            }
            foreach (var property in subjects)
            {
                var value = property.GetValue(effect);
                var list = value switch
                {
                    Subject one => new[] { one },
                    IEnumerable<Subject> many => many.ToArray(),
                    _ => Array.Empty<Subject>(),
                };
                foreach (var subject in list)
                {
                    switch (subject.Kind)
                    {
                        case SubjectKind.You:
                            players.Add(item.Controller);
                            break;
                        case SubjectKind.SourceController:
                            players.Add(state.GetCard(item.SourceCard).Controller);
                            break;
                        case SubjectKind.EachOpponent:
                            foreach (var p in state.OpponentsOf(item.Controller).Where(living.Contains)) players.Add(p);
                            break;
                        case SubjectKind.EachPlayer:
                            foreach (var p in living) players.Add(p);
                            break;
                        case SubjectKind.FixedPlayer when subject.Player is { } fixedPlayer:
                            players.Add(fixedPlayer);
                            break;
                        // A target: a player is affected; a card target is said as the target.
                        case SubjectKind.Target:
                            if (TargetPlayer(subject.Index) is { } targeted) players.Add(targeted);
                            else if (TargetCard(subject.Index) is null) return null;
                            break;
                        case SubjectKind.EachTarget:
                            foreach (var t in item.Targets)
                                if (t.Target.Player is { } p) players.Add(p);
                            break;
                        case SubjectKind.TargetController when TargetCard(subject.Index) is { } controlled:
                            players.Add(controlled.Controller);
                            break;
                        case SubjectKind.TargetOwner when TargetCard(subject.Index) is { } owned:
                            players.Add(owned.Owner);
                            break;
                        default:
                            return null; // cards besides its targets, or a player known only as it resolves
                    }
                }
            }
        }
        return players.Count == 0 ? null : state.Players.Select(p => p.Id).Where(players.Contains).ToList();
    }

    private static readonly ConcurrentDictionary<Type, (PropertyInfo[] Subjects, bool Nested)> Shapes = new();

    /// <summary>An effect's subject properties, and whether it holds other effects (theirs are walked on their own).</summary>
    private static (PropertyInfo[] Subjects, bool Nested) Shape(Type type) => Shapes.GetOrAdd(type, t =>
    {
        var properties = t.GetProperties(BindingFlags.Public | BindingFlags.Instance);
        var subjects = properties.Where(p => p.PropertyType == typeof(Subject) || typeof(IEnumerable<Subject>).IsAssignableFrom(p.PropertyType)).ToArray();
        bool nested = properties.Any(p => typeof(Effect).IsAssignableFrom(p.PropertyType) || typeof(IEnumerable<Effect>).IsAssignableFrom(p.PropertyType));
        return (subjects, nested);
    });
}
