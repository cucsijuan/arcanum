// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using Godot;

namespace Arcanum.UI.Board;

/// <summary>
/// Strip of turn steps with the current one highlighted. Each step has two stop markers: the upper one stops
/// during opponents' turns, the lower one during your own turn. Includes a "full control" toggle.
/// </summary>
public partial class PhaseBar : PanelContainer
{
    internal static (Step Step, string Short, string Name)[] Steps => new[]
    {
        (Step.Upkeep, Loc.C("step, short", "UPK"), Loc.T("Upkeep")),
        (Step.Draw, Loc.C("step, short", "DRW"), Loc.T("Draw")),
        (Step.PrecombatMain, Loc.C("step, short", "M1"), Loc.T("Main 1")),
        (Step.BeginCombat, Loc.C("step, short", "BC"), Loc.T("Beginning of combat")),
        (Step.DeclareAttackers, Loc.C("step, short", "ATK"), Loc.T("Declare attackers")),
        (Step.DeclareBlockers, Loc.C("step, short", "BLK"), Loc.T("Declare blockers")),
        (Step.CombatDamage, Loc.C("step, short", "DMG"), Loc.T("Combat damage")),
        (Step.EndCombat, Loc.C("step, short", "EC"), Loc.T("End of combat")),
        (Step.PostcombatMain, Loc.C("step, short", "M2"), Loc.T("Main 2")),
        (Step.End, Loc.C("step, short", "END"), Loc.T("End step")),
    };

    /// <summary>When a stop happens, and how to act before combat damage.</summary>
    internal static string StopHint => "\n" + Loc.T(
        "A stop gives you priority after that step's action happens (e.g. at BLK, once blockers are declared)." +
        "\nCombat damage is dealt as soon as DMG begins, so tricks before damage go at BLK." +
        "\nWhen your creatures are in combat, the game also stops at BLK if you can play something.");

    internal static readonly Color OwnStop = BoardStyle.Playable;
    internal static readonly Color OpponentStop = BoardStyle.Blocking;

    /// <summary>
    /// Touching the bar opens the stops panel instead of toggling its small markers (the compact board, on a touch
    /// screen).
    /// </summary>
    public bool OpensPanel
    {
        get => _opensPanel;
        set
        {
            _opensPanel = value;
            foreach (var (opponent, _, _, own) in _chips.Values)
                opponent.MouseFilter = own.MouseFilter = value ? MouseFilterEnum.Ignore : MouseFilterEnum.Stop;
            _fullControl.MouseFilter = value ? MouseFilterEnum.Ignore : MouseFilterEnum.Stop;
            TooltipText = value ? Loc.T("Stops: touch to choose where the game stops for you") : "";
        }
    }

    private bool _opensPanel;

    /// <summary>The bar was touched or clicked while it <see cref="OpensPanel"/>.</summary>
    public event Action? PanelRequested;

    public override void _GuiInput(InputEvent @event)
    {
        if (!_opensPanel || @event is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) return;
        PanelRequested?.Invoke();
        AcceptEvent();
    }

    private readonly Dictionary<Step, (Button Opponent, Panel Chip, Label Label, Button Own)> _chips = new();
    private readonly Button _fullControl = BoardStyle.MakeButton(Loc.C("full control, short", "FULL"), 11, plain: true);
    private AutoPassPolicy? _policy;
    private Step? _current;
    private bool _ownTurn = true;
    private readonly Label _turnOwner = BoardStyle.MakeLabel("", 11, bold: true);

    public PhaseBar()
    {
        AddThemeStyleboxOverride("panel", BoardStyle.Box(new Color(0.06f, 0.06f, 0.07f, 0.9f), 8, BoardStyle.PanelBorder, 1));
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 3);

        _turnOwner.CustomMinimumSize = new Vector2(64, 0);
        _turnOwner.ClipText = true;
        _turnOwner.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _turnOwner.VerticalAlignment = VerticalAlignment.Center;
        _turnOwner.MouseFilter = MouseFilterEnum.Pass;
        row.AddChild(_turnOwner);

        var legend = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        legend.AddThemeConstantOverride("separation", 4);
        legend.AddChild(BoardStyle.MakeLabel(Loc.T("Their turn"), 9, OpponentStop));
        legend.AddChild(BoardStyle.MakeLabel("", 9));
        legend.AddChild(BoardStyle.MakeLabel(Loc.T("Your turn"), 9, OwnStop));
        row.AddChild(legend);

        foreach (var (step, shortName, name) in Steps)
        {
            var column = new VBoxContainer();
            column.AddThemeConstantOverride("separation", 2);
            var opponent = Marker(Loc.T($"Stop at {name} during opponents' turns"), () => _policy?.ToggleStop(ownTurn: false, step));
            var own = Marker(Loc.T($"Stop at {name} during your turn"), () => _policy?.ToggleStop(ownTurn: true, step));
            opponent.TooltipText += StopHint;
            own.TooltipText += StopHint;
            var chip = new Panel { CustomMinimumSize = new Vector2(38, 22), MouseFilter = MouseFilterEnum.Ignore };
            var label = BoardStyle.MakeLabel(shortName, 11);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.SetAnchorsPreset(LayoutPreset.FullRect);
            chip.AddChild(label);
            column.AddChild(opponent);
            column.AddChild(chip);
            column.AddChild(own);
            row.AddChild(column);
            _chips[step] = (opponent, chip, label, own);
        }

        _fullControl.ToggleMode = true;
        _fullControl.CustomMinimumSize = new Vector2(44, 0);
        _fullControl.TooltipText = Loc.T("Full control: stop at every priority, even with nothing to do");
        _fullControl.Toggled += on => _policy?.SetFullControl(on);
        row.AddChild(_fullControl);
        AddChild(row);
    }

    public void Bind(AutoPassPolicy policy)
    {
        if (_policy is not null) _policy.Changed -= UpdateVisuals;
        _policy = policy;
        _policy.Changed += UpdateVisuals;
        UpdateVisuals();
    }

    public void SetCurrentStep(Step? step)
    {
        _current = step;
        UpdateVisuals();
    }

    /// <summary>Whose turn it is: shown beside the steps; the current step is blue in another player's turn (like their stop chips).</summary>
    public void SetActivePlayer(string? name, bool ownTurn, Color color)
    {
        _turnOwner.Text = name ?? "";
        _turnOwner.TooltipText = name is null ? "" : ownTurn ? Loc.T($"{name}: your turn") : Loc.T($"{name}'s turn");
        _turnOwner.AddThemeColorOverride("font_color", color.Lerp(Colors.White, 0.25f));
        _ownTurn = ownTurn;
        UpdateVisuals();
    }

    private static Button Marker(string tooltip, Action onPressed)
    {
        var marker = new Button { CustomMinimumSize = new Vector2(38, 9), FocusMode = FocusModeEnum.None, TooltipText = tooltip };
        marker.Pressed += onPressed;
        return marker;
    }

    private readonly Dictionary<Step, (bool OpponentStop, bool OwnStop, bool Current, bool OwnTurn)> _looks = new();
    private bool? _fullShown;

    private void UpdateVisuals()
    {
        foreach (var (step, (opponent, chip, label, own)) in _chips)
        {
            bool opponentStop = _policy?.HasStop(ownTurn: false, step) ?? false, ownStop = _policy?.HasStop(ownTurn: true, step) ?? false;
            bool current = step == _current;
            // Only what changed is styled again: the bar follows every refresh of the board.
            var look = (opponentStop, ownStop, current, current && _ownTurn);
            if (_looks.TryGetValue(step, out var shown) && shown == look) continue;
            _looks[step] = look;
            StyleMarker(opponent, opponentStop, OpponentStop);
            StyleMarker(own, ownStop, OwnStop);
            chip.AddThemeStyleboxOverride("panel", BoardStyle.Box(current ? (_ownTurn ? BoardStyle.ActiveBorder : OpponentStop) : new Color("1c1d21"), 4,
                current ? null : BoardStyle.PanelBorder, current ? 0 : 1));
            label.AddThemeColorOverride("font_color", current ? new Color("16171a") : BoardStyle.TextDim);
        }
        _fullControl.SetPressedNoSignal(_policy?.FullControl ?? false);
        if (_fullShown == _fullControl.ButtonPressed) return;
        _fullShown = _fullControl.ButtonPressed;
        var fullStyle = BoardStyle.Box(_fullControl.ButtonPressed ? BoardStyle.Attacking : BoardStyle.Panel, 4, BoardStyle.PanelBorder, 1);
        _fullControl.AddThemeStyleboxOverride("normal", fullStyle);
        _fullControl.AddThemeStyleboxOverride("pressed", fullStyle);
    }

    private static void StyleMarker(Button marker, bool active, Color color)
    {
        var box = BoardStyle.Box(active ? color : new Color("2a2b30"), 3);
        box.SetContentMarginAll(0);
        var hover = BoardStyle.Box(active ? color.Lightened(0.2f) : new Color("3a3b42"), 3);
        hover.SetContentMarginAll(0);
        marker.AddThemeStyleboxOverride("normal", box);
        marker.AddThemeStyleboxOverride("pressed", box);
        marker.AddThemeStyleboxOverride("hover", hover);
    }
}
