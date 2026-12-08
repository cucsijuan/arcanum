// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Data.Mesh;
using Arcanum.UI.Board;
using Godot;

namespace Arcanum.UI.Menu;

/// <summary>Settings: the career checked over a mesh radio (experimental, see <see cref="MeshRelay"/>).</summary>
public partial class SettingsScreen
{
    private const string MeshHelp = "Experimental. Where there is no internet, your career's new actions can still be checked by the career " +
        "service: they go over a mesh radio plugged into this device to a bridge node at home that has the internet, and the answer " +
        "comes back the same way. A check takes a few packets; on European frequencies the radio may wait a while between them.";

    private CancellationTokenSource? _meshWork;

    private void AddMeshRadio(VBoxContainer box)
    {
        box.AddChild(SettingsKit.Section("Mesh radio (experimental)"));
        box.AddChild(Switch("Check the career by radio", S.MeshRadio, on =>
            {
                S.MeshRadio = on;
                if (on && !MeshRelay.HasKey) _ = GetRelayKey();
            },
            MeshHelp + " Turning it on while online gets this device a relay key from the career service, which it needs to sign the checks."));

        if (MeshRelay.UsesConsoleUsb)
        {
            var links = new[] { ("usb", "USB cable"), ("bluetooth", "Bluetooth (testing)") };
            box.AddChild(Row("Radio", SettingsKit.Choice(links.Select(l => l.Item2).ToList(), Math.Max(0, Array.FindIndex(links, l => l.Item1 == S.MeshRadioLink)),
                    i => { S.MeshRadioLink = links[i].Item1; Settings.Save(); }),
                "USB cable: plug the radio into a USB port of the dock, or into the console's USB-C port with an OTG adapter; radios with a " +
                "native USB port or a CP210x or CH340 USB serial chip work. Bluetooth (still being tested): the console finds the radio " +
                "nearby by its service; set the radio's Bluetooth to pair without a PIN, since the console can't pair with one."));
        }
        else
        {
            var address = MenuKit.TextField(S.MeshRadioAddress, "/dev/ttyACM0, COM3 or 192.168.1.50");
            address.TextChanged += text =>
            {
                S.MeshRadioAddress = text.Trim();
                Settings.Save();
            };
            box.AddChild(Row("Radio", address, "Where the radio is: its serial device when it is plugged into this computer (/dev/ttyACM0 or " +
                "/dev/ttyUSB0, COM3 on Windows), or its network address when it is on Wi-Fi (port 4403 unless another is given)."));
        }

        box.AddChild(Row("Bridge node", BridgeNode(), "The node at home that passes checks on to the career service (it runs the " +
            "game's mesh bridge). Look for nodes with the radio plugged in, then pick it from the nodes the radio has heard."));

        var keyState = BoardStyle.MakeLabel("", 16);
        keyState.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        keyState.VerticalAlignment = VerticalAlignment.Center;
        var keyButton = BoardStyle.MakeButton("Get it", 15, compact: true);
        _keyState = keyState;
        _keyButton = keyButton;
        keyButton.Pressed += () => _ = GetRelayKey();
        box.AddChild(Row("Relay key", Pair(keyState, keyButton), "The key this device signs its checks with, so the career service knows they " +
            "are yours. It comes from the career service while this device is online and signed in with Discord, and is dropped when you sign out."));
        ShowKey(null);

        var sendState = BoardStyle.MakeLabel("", 15);
        sendState.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        sendState.VerticalAlignment = VerticalAlignment.Center;
        sendState.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        var send = BoardStyle.MakeButton("Send", 15, compact: true);
        send.Pressed += async () =>
        {
            if (_meshWork is not null) return;
            using var work = _meshWork = new CancellationTokenSource();
            send.Disabled = true;
            var progress = new Progress<string>(text => { if (IsInstanceValid(sendState)) sendState.Text = text; });
            try
            {
                var career = App.Instance.Career;
                if (!career.HasCareer) sendState.Text = "There is no career on this device.";
                else if (await career.UncheckedAsync() == 0) sendState.Text = "Nothing to send: the career service checked every action.";
                else
                {
                    await career.CheckByRadioAsync(progress, work.Token);
                    if (IsInstanceValid(sendState)) sendState.Text = career.CheckStatus;
                }
            }
            catch (OperationCanceledException) { }
            finally
            {
                _meshWork = null;
                if (IsInstanceValid(send)) send.Disabled = false;
            }
        };
        box.AddChild(Row("Check now", Pair(sendState, send), "Sends the career's actions the career service hasn't checked to the bridge " +
            "node, and waits for the answer (it can take minutes). The status shows how far it got."));

        var pullState = BoardStyle.MakeLabel("", 15);
        pullState.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        pullState.VerticalAlignment = VerticalAlignment.Center;
        pullState.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        var pull = BoardStyle.MakeButton("Bring", 15, compact: true);
        pull.Pressed += async () =>
        {
            if (_meshWork is not null) return;
            using var work = _meshWork = new CancellationTokenSource();
            pull.Disabled = true;
            var progress = new Progress<string>(text => { if (IsInstanceValid(pullState)) pullState.Text = text; });
            try
            {
                var text = await App.Instance.Career.PullByRadioAsync(AskTakeTheirs, progress, work.Token);
                if (IsInstanceValid(pullState)) pullState.Text = text;
            }
            catch (OperationCanceledException) { }
            finally
            {
                _meshWork = null;
                if (IsInstanceValid(pull)) pull.Disabled = false;
            }
        };
        box.AddChild(Row("Latest career", Pair(pullState, pull), "Asks the bridge node for the career as another device left it in the " +
            "cloud, and brings only what this device lacks (it can take minutes). This device's files are kept in a backup first."));
    }

    /// <summary>Asks whether to take the cloud's career when this device's and the cloud's went apart.</summary>
    private Task<bool> AskTakeTheirs(int from, int mine, int theirs)
    {
        var answer = new TaskCompletionSource<bool>();
        MenuKit.Modal(this, "The careers went apart",
            $"This device's career and the cloud's are the same up to action {from}, then each went on: this one has {mine - from} more " +
            $"action{(mine - from == 1 ? "" : "s")}, the cloud's {theirs - from}. Take the cloud's? This device's is kept in a backup zip.", null,
            ("Keep this one", () => answer.TrySetResult(false)), ("Take the cloud's", () => answer.TrySetResult(true)));
        return answer.Task;
    }

    private Label? _keyState;
    private Button? _keyButton;

    private void ShowKey(string? problem)
    {
        if (!IsInstanceValid(_keyState)) return;
        _keyState!.Text = problem ?? (MeshRelay.HasKey ? "Ready" : "Needs the internet once");
        _keyButton!.Visible = !MeshRelay.HasKey;
    }

    private async Task GetRelayKey()
    {
        if (IsInstanceValid(_keyState)) _keyState!.Text = "Asking the career service…";
        ShowKey(await MeshRelay.EnsureKeyAsync());
    }

    /// <summary>The chosen bridge node, and a button that asks the radio for the nodes it knows and shows them to choose from.</summary>
    private Control BridgeNode()
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(SettingsKit.ControlWidth, 0) };
        row.AddThemeConstantOverride("separation", 10);
        var holder = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        holder.AddThemeConstantOverride("separation", 10);
        var note = BoardStyle.MakeLabel("", 16);
        note.VerticalAlignment = VerticalAlignment.Center;
        note.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        note.ClipText = true;
        void ShowChosen(string? message = null)
        {
            if (!IsInstanceValid(holder)) return;
            foreach (var child in holder.GetChildren()) if (child != note) child.QueueFree();
            if (message is null && MeshNode.TryParse(S.MeshRadioNode, out uint num))
            {
                holder.AddChild(NodeChip(num, S.MeshRadioNodeShort, 30));
                holder.MoveChild(holder.GetChild(holder.GetChildCount() - 1), 0);
                note.Text = S.MeshRadioNodeName.Length > 0 ? S.MeshRadioNodeName : S.MeshRadioNode;
            }
            else note.Text = message ?? "None chosen";
        }
        holder.AddChild(note);
        ShowChosen();
        var look = BoardStyle.MakeButton("Look for nodes", 15, compact: true);
        look.Pressed += async () =>
        {
            if (_meshWork is not null) return;
            using var work = _meshWork = new CancellationTokenSource(TimeSpan.FromSeconds(40));
            look.Disabled = true;
            ShowChosen("Asking the radio…");
            try
            {
                var nodes = await MeshRelay.NodesAsync(work.Token);
                if (!IsInstanceValid(holder)) return;
                if (nodes.Count == 0)
                {
                    ShowChosen("The radio has heard no node yet");
                    return;
                }
                ShowChosen();
                ShowNodePicker(nodes, picked =>
                {
                    S.MeshRadioNode = MeshNode.IdOf(picked.Num);
                    S.MeshRadioNodeName = picked.LongName.Length > 0 ? picked.LongName : MeshNode.IdOf(picked.Num);
                    S.MeshRadioNodeShort = picked.ShortName;
                    Settings.Save();
                    ShowChosen();
                });
            }
            catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or System.Net.Sockets.SocketException
                or ArgumentException or InvalidDataException or EntryPointNotFoundException or DllNotFoundException)
            {
                ShowChosen(e is OperationCanceledException ? "The radio didn't answer" : e.Message);
            }
            finally
            {
                _meshWork = null;
                if (IsInstanceValid(look)) look.Disabled = false;
            }
        };
        row.AddChild(holder);
        row.AddChild(look);
        return row;
    }

    /// <summary>
    /// A window listing the nodes the radio has heard, the ones heard last first: each with its short name in a circle of
    /// its own color, its name, its id and when it was last heard. Choosing one closes the window.
    /// </summary>
    private void ShowNodePicker(IReadOnlyList<MeshNode> nodes, Action<MeshNode> picked)
    {
        var list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 4);
        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            CustomMinimumSize = new Vector2(560, Math.Min(nodes.Count * 66, 396)),
            FollowFocus = true,
        };
        scroll.AddChild(list);
        Control? overlay = null;
        Button? first = null, chosen = null;
        foreach (var node in nodes)
        {
            var button = new Button { CustomMinimumSize = new Vector2(0, 62), SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.All };
            var line = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            line.SetAnchorsPreset(LayoutPreset.FullRect);
            line.OffsetLeft = 12;
            line.OffsetRight = -12;
            line.AddThemeConstantOverride("separation", 14);
            var chip = NodeChip(node.Num, node.ShortName, 44);
            line.AddChild(chip);
            var words = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = MouseFilterEnum.Ignore };
            words.AddThemeConstantOverride("separation", 0);
            var name = BoardStyle.MakeLabel(node.LongName.Length > 0 ? node.LongName : MeshNode.IdOf(node.Num), 18);
            name.ClipText = true;
            name.MouseFilter = MouseFilterEnum.Ignore;
            words.AddChild(name);
            var detail = BoardStyle.MakeLabel($"{MeshNode.IdOf(node.Num)} · {Heard(node.LastHeard)}", 14, UiArt.Gold with { A = 0.6f });
            detail.MouseFilter = MouseFilterEnum.Ignore;
            words.AddChild(detail);
            line.AddChild(words);
            button.AddChild(line);
            bool isChosen = MeshNode.IdOf(node.Num) == S.MeshRadioNode;
            RoundStyle.StyleButton(button, isChosen ? RoundKind.Chosen : RoundKind.Flat);
            RoundStyle.ListRow(button, isChosen, name);
            button.Pressed += () =>
            {
                overlay?.QueueFree();
                picked(node);
            };
            list.AddChild(button);
            first ??= button;
            if (isChosen) chosen = button;
        }
        overlay = MenuKit.Modal(this, "Choose the bridge node", "The nodes your radio has heard, the ones heard last first.", scroll, ("Cancel", () => { }));
        PadFocus.OfferModal(list, chosen ?? first);
    }

    /// <summary>When a node was last heard, for the player.</summary>
    private static string Heard(DateTime? at)
    {
        if (at is not { } when) return "not heard yet";
        var ago = DateTime.UtcNow - when;
        return ago.TotalMinutes < 1 ? "heard just now"
            : ago.TotalHours < 1 ? $"heard {(int)ago.TotalMinutes} min ago"
            : ago.TotalDays < 1 ? $"heard {(int)ago.TotalHours} h ago"
            : $"heard {(int)ago.TotalDays} d ago";
    }

    /// <summary>
    /// A node's short name in a circle of its own color: the low 24 bits of its number as red, green and blue, with dark or
    /// light text, whichever reads on it.
    /// </summary>
    private static Control NodeChip(uint num, string shortName, int size)
    {
        var color = new Color((num >> 16 & 0xFF) / 255f, (num >> 8 & 0xFF) / 255f, (num & 0xFF) / 255f);
        float luminance = 0.299f * color.R + 0.587f * color.G + 0.114f * color.B;
        var chip = new PanelContainer { CustomMinimumSize = new Vector2(size, size), SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore };
        chip.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = color,
            CornerRadiusTopLeft = size / 2, CornerRadiusTopRight = size / 2, CornerRadiusBottomLeft = size / 2, CornerRadiusBottomRight = size / 2,
            AntiAliasing = true,
        });
        var text = shortName.Length > 0 ? shortName : $"{num & 0xFFFF:x4}";
        var label = BoardStyle.MakeLabel(text, Math.Max(11, size * 3 / 10 + (text.Length <= 2 ? 4 : 0)), luminance > 0.55f ? Colors.Black : Colors.White, bold: true);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.VerticalAlignment = VerticalAlignment.Center;
        label.MouseFilter = MouseFilterEnum.Ignore;
        chip.AddChild(label);
        return chip;
    }

    private static Control Pair(Control state, Control button)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(SettingsKit.ControlWidth, 0) };
        row.AddThemeConstantOverride("separation", 12);
        row.AddChild(state);
        row.AddChild(button);
        return row;
    }
}
