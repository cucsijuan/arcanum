// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Reflection;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;

namespace Arcanum.Engine;

/// <summary>"Restart the game" (rule 727): the game in progress ends, with no winner, and a new one begins.</summary>
public sealed partial class Game
{
    /// <summary>Thrown by the effect that restarts the game; <see cref="RunAsync"/> catches it once everything in progress has unwound.</summary>
    private sealed class GameRestartException(PlayerId restartedBy, IReadOnlyList<CardId> held) : Exception("The game restarts.")
    {
        public PlayerId RestartedBy { get; } = restartedBy;

        /// <summary>The cards that stay in exile and are put onto the battlefield under <see cref="RestartedBy"/>'s control.</summary>
        public IReadOnlyList<CardId> Held { get; } = held;
    }

    /// <summary>The cards of the game (not tokens, emblems or copies), as it began: what a restarted game is played with.</summary>
    private HashSet<CardId>? _gameCards;

    /// <summary>A restarted game's starting player and the cards it then puts onto the battlefield for them (null: a game started normally).</summary>
    private GameRestartException? _restart;

    /// <summary>
    /// Ends the game in progress and sets up the new one (rule 727): every card of the game becomes a new object in its owner's library,
    /// commanders in the command zone and cards outside the game staying outside; the held cards stay in exile. Players start over (life,
    /// counters, everything), players who have left the game stay out of it, and every effect of the old game ends.
    /// </summary>
    private void RestartGame(GameRestartException restart)
    {
        var old = State;
        var players = old.Players.Select(p => new Player(p.Id, p.Name, Config.StartingLife) { HasLost = p.HasLost }).ToList();
        var fresh = new GameState(players);
        var held = restart.Held.ToHashSet();
        foreach (var id in (_gameCards ?? old.Cards.Keys.ToHashSet()).OrderBy(i => i.Value))
        {
            if (!old.Cards.TryGetValue(id, out var was)) continue;
            var owner = players[was.Owner.Value];
            var card = new Card(id, was.PrintedDefinition, was.Owner) { IsCommander = was.IsCommanderCard };
            fresh.Cards.Add(id, card);
            if (owner.HasLost || was.Zone == Zone.Outside) { card.Zone = Zone.Outside; owner.Outside.Add(id); }
            else if (held.Contains(id)) { card.Zone = Zone.Exile; owner.Exile.Add(id); }
            else if (was.IsCommanderCard) { card.Zone = Zone.Command; owner.Command.Add(id); }
            else owner.Library.Add(id);
        }
        // The game's own fields start over too (pending triggers, copy groups, the turn's position), keeping its wiring, its log and its
        // random numbers; the state object stays the same one, with everything in it new.
        var template = new Game(Config, _controllers.Select((c, i) => new PlayerSetup(old.Players[i].Name, c, Array.Empty<Cards.CardDefinition>())).ToList());
        foreach (var field in typeof(Game).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            if (!KeptOnRestart(field)) field.SetValue(this, field.GetValue(template));
        foreach (var field in typeof(GameState).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            field.SetValue(old, field.GetValue(fresh));
        _restart = restart;
        Emit(new GameRestarted(restart.RestartedBy));
    }

    private static bool KeptOnRestart(FieldInfo field) =>
        field.Name is nameof(_log) or nameof(_controllers) or nameof(_ct) or nameof(EventRaised) or nameof(KnowledgeLost) or nameof(_replayView)
            or nameof(_modeHost) or nameof(_gameCards)
        || field.Name == $"<{nameof(Config)}>k__BackingField" || field.Name == $"<{nameof(State)}>k__BackingField"
        || field.Name == $"<{nameof(Rng)}>k__BackingField" || field.Name == $"<{nameof(TokenPicture)}>k__BackingField"
        || field.Name == $"<{nameof(TimeCalledAt)}>k__BackingField" || field.Name == $"<{nameof(Breathe)}>k__BackingField";

    /// <summary>"Then put those cards onto the battlefield under your control": after the restarted game's opening hands, before its first turn.</summary>
    private async Task PutRestartCardsOntoBattlefieldAsync()
    {
        if (_restart is not { } restart) return;
        _restart = null;
        BeginSimultaneous();
        foreach (var id in restart.Held)
            if (State.Cards.TryGetValue(id, out var card) && card.Zone == Zone.Exile)
                await MoveCardAsync(id, Zone.Battlefield, controller: restart.RestartedBy);
        EndSimultaneous();
    }
}
