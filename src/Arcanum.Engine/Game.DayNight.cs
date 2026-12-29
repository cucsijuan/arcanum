// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.State;

namespace Arcanum.Engine;

/// <summary>Day and night (rule 731), daybound and nightbound (rule 702.145).</summary>
public sealed partial class Game
{
    private bool _settlingDayNight;

    /// <summary>Permanents that transformed because of the day or night and whose "as this transforms into …" is still to be carried out.</summary>
    private readonly List<(CardId Card, int Version)> _asTransformedByDayNight = new();

    /// <summary>It becomes day (<paramref name="day"/>) or night. Every permanent with daybound or nightbound follows at once.</summary>
    private void BecomeDayOrNight(bool day)
    {
        if (State.IsDay == day) return;
        bool first = State.IsDay is null;
        State.IsDay = day;
        Emit(new DayNightChanged(day, first));
        SettleDayNight();
    }

    /// <summary>
    /// The turn-based action of the untap step (rules 502.2, 731.2): by day, if the previous turn's active player cast no spells during that
    /// turn, it becomes night; by night, if they cast two or more, it becomes day.
    /// </summary>
    private void TurnDayOrNight()
    {
        if (State.IsDay is not { } day || State.PreviousTurnActiveSpells is not { } cast) return;
        if (day ? cast == 0 : cast >= 2) BecomeDayOrNight(!day);
    }

    /// <summary>
    /// What daybound and nightbound do at any time (rules 702.145c, d, f, g): with neither day nor night it becomes day if there is a permanent
    /// with daybound, or else night if there is one with nightbound; by night a front face with daybound transforms, by day a back face with
    /// nightbound. It isn't a state-based action.
    /// </summary>
    private void SettleDayNight()
    {
        if (_settlingDayNight) return;
        List<Card>? bound = null;
        foreach (var id in State.Battlefield)
            if (State.GetCard(id) is var card && (card.Has(Keyword.Daybound) || card.Has(Keyword.Nightbound))) (bound ??= new()).Add(card);
        if (bound is null) return;
        if (State.IsDay is null)
        {
            BecomeDayOrNight(bound.Any(c => c.Has(Keyword.Daybound)));
            return;
        }
        _settlingDayNight = true;
        try
        {
            foreach (var card in bound)
            {
                bool turns = State.IsDay.Value ? card.Transformed && card.Has(Keyword.Nightbound) : !card.Transformed && card.Has(Keyword.Daybound);
                if (!turns || !TransformPermanent(card, byDayNight: true)) continue;
                if (card.Definition.AsTransformsInto is not null) _asTransformedByDayNight.Add((card.Id, card.Version));
            }
        }
        finally { _settlingDayNight = false; }
    }

    /// <summary>"As this transforms into …" for the permanents that the day or night has just turned over.</summary>
    private async Task CarryOutTransformedByDayNightAsync()
    {
        while (_asTransformedByDayNight.Count > 0)
        {
            var (id, version) = _asTransformedByDayNight[0];
            _asTransformedByDayNight.RemoveAt(0);
            var card = State.GetCard(id);
            if (card.Zone != Zone.Battlefield || card.Version != version) continue;
            await AsItTransformedAsync(card);
        }
    }

    private async Task AsItTransformedAsync(Card card)
    {
        if (card.Definition.AsTransformsInto is { } effects)
            await ApplyAllAsync(effects, new EffectContext(card.Controller, card, Array.Empty<ChosenTarget>(), Array.Empty<bool>()));
    }

    /// <summary>"If it is night, this permanent enters transformed" (daybound, rule 702.145b).</summary>
    private bool EntersNightSide(Card card) => State.IsDay == false && EntersNightSide(card.PrintedDefinition);

    private bool EntersNightSide(CardDefinition definition) =>
        State.IsDay == false && definition.BackFace is not null && !definition.IsModalDoubleFaced && definition.KeywordAbilities.Contains(Keyword.Daybound);

    /// <summary>"If it's neither day nor night, it becomes day as this creature enters."</summary>
    private void BringsTheDay(Card entering)
    {
        if (State.IsDay is null && entering.HasTextAbilities && entering.Definition.BecomesDayAsItEnters) BecomeDayOrNight(true);
    }
}
