// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Data.Mesh;
using Arcanum.UI.Board;
using Godot;

namespace Arcanum.UI.Menu;

/// <summary>Extras: the career checked and brought over a mesh radio (experimental, see <see cref="MeshRelay"/>).</summary>
public partial class Extras
{
    private static string MeshHelp => Loc.T("Experimental. Where there is no internet, your career can still reach the career service: it " +
        "goes over a mesh radio plugged into this device to a bridge node at home that has the internet, and the answer comes back " +
        "the same way. It takes a few packets; on European frequencies the radio may wait a while between them.");

    private static SettingsData S => Settings.Current;

    private CancellationTokenSource? _meshWork;
    private Label? _meshState;

    /// <summary>The mesh radio's card: the switch, where the radio is, the bridge node, the relay key and what to send.</summary>
    private Control MeshRadioCard()
    {
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 12);
        box.AddChild(MenuKit.SectionTitle(Loc.T("Mesh radio (experimental)")));
        box.AddChild(MenuKit.Hint(MeshHelp));

        box.AddChild(Line(Loc.T("Use the radio"), SettingsKit.OnOff(S.MeshRadio, on =>
        {
            S.MeshRadio = on;
            Settings.Save();
            if (on && !MeshRelay.HasKey) _ = GetRelayKey();
        })));

        if (MeshRelay.UsesConsoleUsb)
        {
            // Two halves the controller reaches, as the switch above.
            box.AddChild(Line(Loc.T("Radio"), SettingsKit.OnOff(S.MeshRadioLink != "bluetooth", usb =>
            {
                S.MeshRadioLink = usb ? "usb" : "bluetooth";
                Settings.Save();
            }, Loc.T("USB cable"), Loc.T("Bluetooth (testing)"))));
            box.AddChild(MenuKit.Hint(Loc.T("USB cable: plug the radio into a USB port of the dock, or into the console's USB-C port with an OTG " +
                "adapter; radios with a native USB port or a CP210x or CH340 USB serial chip work. Bluetooth (still being tested): set the " +
                "radio's Bluetooth to pair without a PIN, since the console can't pair with one.")));
        }
        else
        {
            var address = MenuKit.TextField(S.MeshRadioAddress, "/dev/ttyACM0, COM3 or 192.168.1.50");
            address.CustomMinimumSize = new Vector2(SettingsKit.ControlWidth, 0);
            address.TextChanged += text =>
            {
                S.MeshRadioAddress = text.Trim();
                Settings.Save();
            };
            box.AddChild(Line(Loc.T("Radio"), address));
            box.AddChild(MenuKit.Hint(Loc.T("Its serial device when it is plugged into this computer (/dev/ttyACM0 or /dev/ttyUSB0, COM3 on " +
                "Windows), or its network address when it is on Wi-Fi (port 4403 unless another is given).")));
        }

        box.AddChild(Line(Loc.T("Bridge node"), BridgeNode()));

        var keyState = BoardStyle.MakeLabel("", 16);
        keyState.VerticalAlignment = VerticalAlignment.Center;
        keyState.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var keyButton = MeshButton(Loc.T("Get it"));
        _keyState = keyState;
        _keyButton = keyButton;
        keyButton.Pressed += () => _ = GetRelayKey();
        var key = new HBoxContainer { CustomMinimumSize = new Vector2(SettingsKit.ControlWidth, 0) };
        key.AddThemeConstantOverride("separation", 12);
        key.AddChild(keyState);
        key.AddChild(keyButton);
        box.AddChild(Line(Loc.T("Relay key"), key));
        ShowKey(null);

        // What to do over the radio; how it goes shows under the buttons, as long as it needs to be.
        var send = MeshButton(Loc.T("Send unchecked actions"));
        var pull = MeshButton(Loc.T("Bring the latest career"));
        var state = BoardStyle.MakeLabel(Loc.T("Send: the career service checks the actions it hasn't seen. Bring: what this device lacks of the " +
            "career as another device left it in the cloud (this device's files are kept in a backup first). Each can take minutes."), 18);
        state.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        state.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _meshState = state;
        send.Pressed += () => RunMesh(send, async (progress, cancel) =>
        {
            var career = App.Instance.Career;
            if (!career.HasCareer) return Loc.T("There is no career on this device.");
            if (Channel.IsDevelopmentBuild) return CareerService.CopyStatus;
            if (await career.UncheckedAsync() == 0) return Loc.T("Nothing to send: the career service checked every action.");
            await career.CheckByRadioAsync(progress, cancel);
            return career.CheckStatus;
        });
        pull.Pressed += () => RunMesh(pull, (progress, cancel) => App.Instance.Career.PullByRadioAsync(AskTakeTheirs, progress, cancel));
        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 12);
        buttons.AddChild(send);
        buttons.AddChild(pull);
        box.AddChild(buttons);
        box.AddChild(state);
        return MenuKit.Card(box);
    }

    /// <summary>Runs one thing over the radio at a time, its progress and answer in the status under the buttons.</summary>
    private async void RunMesh(Button button, Func<IProgress<string>, CancellationToken, Task<string>> work)
    {
        if (_meshWork is not null) return;
        using var cancel = _meshWork = new CancellationTokenSource();
        button.Disabled = true;
        var progress = new Progress<string>(text => { if (IsInstanceValid(_meshState)) _meshState!.Text = text; });
        try
        {
            var text = await work(progress, cancel.Token);
            if (IsInstanceValid(_meshState)) _meshState!.Text = text;
        }
        catch (OperationCanceledException) { }
        finally
        {
            _meshWork = null;
            if (IsInstanceValid(button)) button.Disabled = false;
        }
    }

    private static Button MeshButton(string text)
    {
        var button = BoardStyle.MakeButton(text, 16);
        button.CustomMinimumSize = new Vector2(Math.Max(160, text.Length * 11 + 40), 44);
        button.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        return button;
    }

    /// <summary>A setting's name and its control on one line.</summary>
    private static Control Line(string name, Control control)
    {
        var line = new HBoxContainer();
        line.AddThemeConstantOverride("separation", 16);
        var label = BoardStyle.MakeLabel(name, 17);
        label.CustomMinimumSize = new Vector2(180, 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        line.AddChild(label);
        control.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        control.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        line.AddChild(control);
        return line;
    }

    /// <summary>Asks whether to take the cloud's career when this device's and the cloud's went apart.</summary>
    private Task<bool> AskTakeTheirs(int from, int mine, int theirs)
    {
        var answer = new TaskCompletionSource<bool>();
        MenuKit.Modal(this, Loc.T("The careers went apart"),
            Loc.T($"This device's career and the cloud's went apart. New actions here: {mine - from}. In the cloud: {theirs - from}. Take the cloud's? This device's is kept in a backup zip."), null,
            (Loc.T("Keep this one"), () => answer.TrySetResult(false)), (Loc.T("Take the cloud's"), () => answer.TrySetResult(true)));
        return answer.Task;
    }

    private Label? _keyState;
    private Button? _keyButton;

    private void ShowKey(string? problem)
    {
        if (!IsInstanceValid(_keyState)) return;
        _keyState!.Text = problem ?? (MeshRelay.HasKey ? Loc.T("Ready") : Loc.T("Needs the internet once"));
        _keyButton!.Visible = !MeshRelay.HasKey;
    }

    private async Task GetRelayKey()
    {
        if (IsInstanceValid(_keyState)) _keyState!.Text = Loc.T("Asking the career service…");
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
            else note.Text = message ?? Loc.T("None chosen");
        }
        holder.AddChild(note);
        ShowChosen();
        var look = MeshButton(Loc.T("Look for nodes"));
        look.Pressed += async () =>
        {
            if (_meshWork is not null) return;
            using var work = _meshWork = new CancellationTokenSource(TimeSpan.FromSeconds(40));
            look.Disabled = true;
            ShowChosen(Loc.T("Asking the radio…"));
            try
            {
                var nodes = await MeshRelay.NodesAsync(work.Token);
                if (!IsInstanceValid(holder)) return;
                if (nodes.Count == 0)
                {
                    ShowChosen(Loc.T("The radio has heard no node yet"));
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
                ShowChosen(e is OperationCanceledException ? Loc.T("The radio didn't answer") : Loc.Said(e.Message));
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
        overlay = MenuKit.Modal(this, Loc.T("Choose the bridge node"), Loc.T("The nodes your radio has heard, the ones heard last first."), scroll, (Loc.T("Cancel"), () => { }));
        PadFocus.OfferModal(list, chosen ?? first);
    }

    /// <summary>When a node was last heard, for the player.</summary>
    private static string Heard(DateTime? at)
    {
        if (at is not { } when) return Loc.T("not heard yet");
        var ago = DateTime.UtcNow - when;
        return ago.TotalMinutes < 1 ? Loc.T("heard just now")
            : ago.TotalHours < 1 ? Loc.T($"heard {(int)ago.TotalMinutes} min ago")
            : ago.TotalDays < 1 ? Loc.T($"heard {(int)ago.TotalHours} h ago")
            : Loc.T($"heard {(int)ago.TotalDays} d ago");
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
}
