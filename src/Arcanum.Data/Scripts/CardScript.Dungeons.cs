// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;

namespace Arcanum.Data.Scripts;

/// <summary>Vocabulary for dungeons and dice (see "Dungeons and dice" in docs/card-scripts.md).</summary>
public static partial class CardScriptParser
{
    /// <summary>Null when the effect isn't one of these.</summary>
    private static Effect? ParseDungeonsEffect(JsonElement e)
    {
        if (e.TryGetProperty("venture", out _)) return new VentureIntoDungeon();
        if (e.TryGetProperty("playExiledNow", out _)) return new PlayExiledNow();
        if (e.TryGetProperty("playOneFromOutsideThisTurn", out _)) return new PlayOneFromOutsideThisTurn();
        if (e.TryGetProperty("lockAndPlayLibraryTop", out var locked)) return new LockAndPlayLibraryTop(ParseSubject(locked));
        if (e.TryGetProperty("exchangeHandAndLibrary", out _)) return new ExchangeHandAndLibrary();
        if (e.TryGetProperty("bounceHalfCreaturesOf", out var half)) return new BounceHalfCreaturesOf(ParseSubject(half));
        if (e.TryGetProperty("eachRollsCantAttackHighest", out var each)) return new EachRollsCantAttackHighest(each.GetInt32());
        if (e.TryGetProperty("forEachOpponent", out var forEach)) return new ForEachOpponent(EffectList(forEach));
        if (e.TryGetProperty("rollDie", out var die))
            return new RollDie(die.GetInt32())
            {
                Count = e.TryGetProperty("count", out var count) ? ParseQuantity(count) : null,
                IgnoreLowest = e.TryGetProperty("ignoreLowest", out var ignore) ? ignore.GetInt32() : 0,
                Add = e.TryGetProperty("add", out var add) ? ParseQuantity(add) : null,
                Subtract = e.TryGetProperty("subtract", out var subtract) ? ParseQuantity(subtract) : null,
                ChooseOne = e.TryGetProperty("chooseOne", out var one) && one.GetBoolean(),
                Table = e.TryGetProperty("table", out var table)
                    ? table.EnumerateArray().Select(r => new DieRow(
                        r.TryGetProperty("min", out var min) ? min.GetInt32() : int.MinValue,
                        r.TryGetProperty("max", out var max) ? max.GetInt32() : int.MaxValue,
                        Effects(r)) { MayRollAgain = r.TryGetProperty("mayRollAgain", out var again) && again.GetBoolean() }).ToList()
                    : Array.Empty<DieRow>(),
            };
        return null;
    }

    /// <summary>
    /// The dungeon cards of a module's dungeons.json: [{ "name", "image", "rooms": [{ "name", "text", "leadsTo": [names], "targets", "effects" }] }],
    /// the topmost room first.
    /// </summary>
    public static IReadOnlyList<CardDefinition> ParseDungeons(string json)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        return doc.RootElement.EnumerateArray().Select(d =>
        {
            string name = d.GetProperty("name").GetString()!;
            var rooms = d.GetProperty("rooms").EnumerateArray().ToList();
            var names = rooms.Select(r => r.GetProperty("name").GetString()!).ToList();
            var plan = rooms.Select((r, i) => new DungeonRoom(names[i],
                new TriggeredAbility { Trigger = TriggerEvent.DungeonRoomEntered, Targets = Targets(r), Effects = Effects(r), Text = Text(r) },
                r.TryGetProperty("leadsTo", out var to) ? to.EnumerateArray().Select(t => names.IndexOf(t.GetString()!) is var at and >= 0 ? at
                    : throw new FormatException($"{name}: no room named {t.GetString()}")).ToList() : new List<int>())).ToList();
            if (plan.Count == 0) throw new FormatException($"{name} has no rooms");
            return new CardDefinition
            {
                Name = name,
                ImageKey = d.TryGetProperty("image", out var image) ? image.GetString() : null,
                OracleText = string.Join("\n", plan.Select(r => $"{r.Name} — {r.Ability.Text}"
                    + (r.LeadsTo.Count > 0 ? $" (Leads to: {string.Join(", ", r.LeadsTo.Select(i => names[i]))})" : ""))),
                Dungeon = new DungeonPlan(plan),
            };
        }).ToList();
    }
}
