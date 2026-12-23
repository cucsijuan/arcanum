// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;
using Godot;

namespace Arcanum.UI;

/// <summary>
/// ARCANUM_PAD_KEYS="w12 r r d a b" (testing): presses the controller's buttons in that order (l, r, u, d the arrows,
/// a confirm, b back, x the left face button, y the top one, L / R the shoulders, + / - the plus and minus buttons; w&lt;seconds&gt; waits; c&lt;x&gt;,&lt;y&gt; clicks the mouse there, h&lt;x&gt;,&lt;y&gt; moves it
/// there, m&lt;x&gt;,&lt;y&gt;,&lt;seconds&gt; slides it there, k&lt;Key&gt; presses that keyboard key, e.g. kT), with what has
/// the focus printed after each, then quits. The waiting starts once the cards are loaded (or there are none, or a
/// question about content modules is up at start). With ARCANUM_SHOTS a picture is left after each press
/// (pad_01_r.png…).
/// </summary>
public partial class PadScript : Node
{
    /// <summary>The device of the presses made here (not a real controller, so ARCANUM_NO_PAD lets them through).</summary>
    public const int Scripted = -1;

    private readonly string[] _steps;

    private PadScript(string[] steps) => _steps = steps;

    /// <summary>The presses asked for by ARCANUM_PAD_KEYS, if any.</summary>
    public static PadScript? FromEnvironment() =>
        OS.GetEnvironment("ARCANUM_PAD_KEYS").Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } steps
            ? new PadScript(steps) { ProcessMode = ProcessModeEnum.Always } : null;

    public override async void _Ready()
    {
        var app = Arcanum.Client.App.Instance;
        while (app.Cards is null && !app.ContentReady.IsCompleted && !app.AskingAtStart) await Wait(0.2);
        var folder = OS.GetEnvironment("ARCANUM_SHOTS").Split(',')[0];
        int taken = 0;
        foreach (var step in _steps)
        {
            if (step[0] == 'w')
            {
                await Wait(double.Parse(step[1..], CultureInfo.InvariantCulture));
                continue;
            }
            if (step[0] == 'm' && step[1..].Split(',') is [var mx, var my, var seconds])
            {
                await Slide(new Vector2(float.Parse(mx, CultureInfo.InvariantCulture), float.Parse(my, CultureInfo.InvariantCulture)),
                    double.Parse(seconds, CultureInfo.InvariantCulture));
                continue;
            }
            if (step[0] is 'c' or 'h' && step[1..].Split(',') is [var cx, var cy])
            {
                var at = new Vector2(float.Parse(cx, CultureInfo.InvariantCulture), float.Parse(cy, CultureInfo.InvariantCulture));
                if (step[0] == 'c') await Click(at);
                else await Hover(at);
            }
            else if (step[0] == 'k' && Enum.TryParse<Key>(step[1..], out var key))
            {
                foreach (bool pressed in new[] { true, false })
                {
                    Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed });
                    await Wait(0.1);
                }
                await Wait(0.5);
            }
            else await Press(step);
            var owner = GetViewport().GuiGetFocusOwner();
            GD.Print($"PAD KEYS: {step} -> {owner?.GetType().Name} {(owner as Button)?.Text ?? (owner as Board.CardNode)?.Face?.Name} {owner?.GetGlobalRect()}");
            if (folder.Length == 0) continue;
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(folder, $"pad_{++taken:D2}_{step}.png"));
        }
        GetTree().Quit();
    }

    private async Task Press(string step)
    {
        var button = step switch
        {
            "l" => JoyButton.DpadLeft, "r" => JoyButton.DpadRight, "u" => JoyButton.DpadUp, "d" => JoyButton.DpadDown,
            "a" => Mapped("ui_accept"), "b" => Mapped("ui_cancel"), "x" => PadFocus.AltButton,
            "y" => JoyButton.Y, "L" => JoyButton.LeftShoulder, "R" => JoyButton.RightShoulder, "+" => JoyButton.Start, "-" => JoyButton.Back,
            _ => throw new ArgumentException($"ARCANUM_PAD_KEYS: {step}?"),
        };
        Input.ParseInputEvent(new InputEventJoypadButton { ButtonIndex = button, Pressed = true, Device = Scripted });
        await Wait(0.1);
        Input.ParseInputEvent(new InputEventJoypadButton { ButtonIndex = button, Pressed = false, Device = Scripted });
        await Wait(0.6);
    }

    private Vector2 _pointer;

    private void Point(Vector2 at)
    {
        _pointer = at;
        GetViewport().WarpMouse(at);
        Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at, Relative = new Vector2(1, 1) });
    }

    private async Task Hover(Vector2 at)
    {
        Point(at);
        await Wait(0.6);
    }

    /// <summary>Moves the pointer there little by little (recordings).</summary>
    private async Task Slide(Vector2 to, double seconds)
    {
        var from = _pointer;
        for (double passed = 0; passed < seconds; passed += GetProcessDeltaTime())
        {
            Point(from.Lerp(to, (float)(passed / seconds)));
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        Point(to);
    }

    private async Task Click(Vector2 at)
    {
        await Hover(at);
        foreach (bool pressed in new[] { true, false })
        {
            Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = pressed, Position = at, GlobalPosition = at });
            await Wait(0.1);
        }
        await Wait(0.6);
    }

    private static JoyButton Mapped(string action) =>
        InputMap.ActionGetEvents(action).OfType<InputEventJoypadButton>().First().ButtonIndex;

    private async Task Wait(double seconds) => await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);
}
