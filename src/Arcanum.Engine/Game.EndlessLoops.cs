// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.State;

namespace Arcanum.Engine;

public sealed partial class Game
{
    /// <summary>A resolution nobody had a say in: which ability, and everything a loop could be using up as it began to resolve.</summary>
    private sealed record ForcedResolution(string What, IReadOnlyList<int> Left);

    /// <summary>The resolutions in a row since a player last did anything but pass priority, or was last asked to choose something.</summary>
    private readonly List<ForcedResolution> _forcedResolutions = new();

    /// <summary>A player has been asked for something since this was last cleared (a target that is the only legal one isn't a choice).</summary>
    private bool _asked;

    /// <summary>How many times the same abilities must have resolved in the same order, with nothing used up, to be an endless loop.</summary>
    private const int LoopRepetitions = 25;

    /// <summary>The most abilities one round of a loop may have to be noticed.</summary>
    private const int LongestLoop = 24;

    /// <summary>
    /// Mandatory actions that repeat with no way to stop are a draw (rules 104.4b, 732.4). Called with the ability about to resolve after every
    /// player passed; true when the game has just ended so. The same abilities must have resolved in the same order
    /// <see cref="LoopRepetitions"/> times without anyone being asked anything, and no round may have used up what could end
    /// it (life, cards in a zone, permanents, counters, toughness, abilities waiting on the stack): a loop that drains somebody ends by itself.
    /// </summary>
    private bool EndsInEndlessLoop()
    {
        if (_asked || State.Stack[^1] is not AbilityOnStack ability)
        {
            _forcedResolutions.Clear();
            _asked = false;
            if (State.Stack[^1] is not AbilityOnStack) return false;
            ability = (AbilityOnStack)State.Stack[^1];
        }
        _forcedResolutions.Add(new ForcedResolution($"{ability.Controller.Value}|{State.GetCard(ability.Source).Name}|{ability.Ability.Text}", WhatIsLeft()));
        int count = _forcedResolutions.Count;
        for (int length = 1; length <= LongestLoop && length * (LoopRepetitions + 1) <= count; length++)
            if (Repeats(length))
            {
                EndInADraw(ability.Source);
                return true;
            }
        if (count > LongestLoop * (LoopRepetitions + 1)) _forcedResolutions.RemoveAt(0);
        return false;

        bool Repeats(int length)
        {
            for (int i = count - 1; i >= count - length * LoopRepetitions; i--)
            {
                var (now, before) = (_forcedResolutions[i], _forcedResolutions[i - length]);
                if (now.What != before.What || now.Left.Count != before.Left.Count) return false;
                for (int k = 0; k < now.Left.Count; k++) if (now.Left[k] < before.Left[k]) return false;
            }
            return true;
        }
    }

    /// <summary>The game ends in a draw: what is happening would go on forever (rules 104.4b, 732.4).</summary>
    private void EndInADraw(CardId source)
    {
        Emit(new ChoiceMade(source, "these abilities would go on forever: the game is a draw") { Sentence = true });
        State.IsGameOver = true;
        State.Winner = null;
        State.PriorityPlayer = null;
        Emit(new GameEnded(null));
    }

    /// <summary>The rounds of a process a resolving spell or ability repeats.</summary>
    private sealed class ProcessRounds
    {
        /// <summary>"Repeat this process" was carried out: the effects happen again from the start.</summary>
        public bool Again { get; set; }

        /// <summary>The rounds in a row that used up no card anywhere, so that nothing they do brings the end closer.</summary>
        public int Idle { get; set; }

        /// <summary>The process goes around in circles: who repeats it has to choose something else (rule 732.3).</summary>
        public bool MustChange => Idle >= LoopRepetitions;

        /// <summary>The opponent of the last clash.</summary>
        public PlayerId? LastClash { get; set; }
    }

    /// <summary>
    /// Carries out a spell's or ability's effects, and again each time they say "repeat this process". The rounds follow one another
    /// instead of nesting, however many they are. Life doesn't end them (a player at 0 loses only after the resolution), only cards
    /// do: when no round uses up any, different choices are required, and if every card has had its turn since, the game is a draw.
    /// </summary>
    private async Task ApplyProcessAsync(IReadOnlyList<Effect> effects, EffectContext ctx)
    {
        var process = ctx.Process;
        List<int>? before = null;
        while (true)
        {
            process.Again = false;
            await ApplyAllAsync(effects, ctx);
            if (!process.Again || State.IsGameOver) return;
            var now = State.Players.SelectMany(p => new[] { p.Library.Count, p.Hand.Count, p.Graveyard.Count, State.PermanentsControlledBy(p.Id).Count() }).ToList();
            process.Idle = before is not null && now.Zip(before).All(x => x.First >= x.Second) ? process.Idle + 1 : 0;
            before = now;
            if (process.Idle < LoopRepetitions + 2 * State.Players.Max(p => p.Library.Count)) continue;
            EndInADraw(ctx.Source.Id);
            return;
        }
    }

    /// <summary>What a loop could be running down: if none of these ever falls from one round to the next, nothing ends it.</summary>
    private List<int> WhatIsLeft()
    {
        var left = new List<int> { State.Stack.Count };
        foreach (var player in State.Players)
        {
            left.Add(player.HasLost ? 0 : 1);
            left.Add(player.Life);
            left.Add(-player.Poison);
            left.Add(player.Energy);
            left.Add(player.Experience);
            left.Add(player.Library.Count);
            left.Add(player.Hand.Count);
            left.Add(player.Graveyard.Count);
            left.Add(player.Exile.Count);
            left.Add(player.ManaPool.Total);
            int permanents = 0, untapped = 0, counters = 0, power = 0, toughness = 0;
            foreach (var card in State.PermanentsControlledBy(player.Id))
            {
                permanents++;
                if (!card.Tapped) untapped++;
                foreach (var (_, n) in card.Counters) counters += n;
                if (!card.IsCreature) continue;
                power += card.Power;
                toughness += card.Toughness - card.Damage;
            }
            left.AddRange(new[] { permanents, untapped, counters, power, toughness });
        }
        return left;
    }
}
