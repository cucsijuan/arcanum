// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Arcanum.Data.Career;
using Arcanum.Data.Mesh;
using Godot;
using FileAccess = Godot.FileAccess;

namespace Arcanum.Client;

/// <summary>
/// Checking the career without the internet (experimental): the actions the career service hasn't checked go over a
/// mesh radio (on the console's USB host, or a computer's serial port or network) to a bridge node that has the internet,
/// which passes them to the service and its answer back (server/Arcanum.MeshBridge). The request is signed with a relay
/// key the service gave this device while it was online (<see cref="CareerRelay"/>); the key is kept in
/// user://relay-key.json and dropped when the player signs out.
/// </summary>
public static class MeshRelay
{
    private const string KeyPath = "user://relay-key.json";

    /// <summary>How long the bridge has to answer once the whole request reached it: its answer crosses the mesh too.</summary>
    private static readonly TimeSpan ReplyTimeout = TimeSpan.FromMinutes(15);

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static RelayKey? _key;
    private static bool _keyLoaded;
    private static readonly SemaphoreSlim Using = new(1, 1);

    private static SettingsData S => Settings.Current;

    /// <summary>The radio is reached through the console's own USB host or Bluetooth (no address to give).</summary>
    public static bool UsesConsoleUsb => OS.GetName() == "Switch";

    /// <summary>This device has a relay key (it got one while online).</summary>
    public static bool HasKey => Key is not null;

    private static RelayKey? Key
    {
        get
        {
            if (_keyLoaded) return _key;
            _keyLoaded = true;
            if (!FileAccess.FileExists(KeyPath)) return null;
            try { _key = JsonSerializer.Deserialize<RelayKey>(FileAccess.GetFileAsString(KeyPath), Web); }
            catch (JsonException e) { GD.PushWarning($"Relay key file unreadable: {e.Message}"); }
            return _key;
        }
    }

    /// <summary>
    /// Gets a relay key from the career service when this device has none (it needs the internet and a sign-in).
    /// Null when it has one now; otherwise why not.
    /// </summary>
    public static async Task<string?> EnsureKeyAsync()
    {
        if (HasKey) return null;
        if (!Account.SignedIn) return Loc.T("Sign in first (Settings, Account).");
        if (await App.Instance.Online.IdTokenAsync() is not { } token) return Loc.T("The career service can't be reached: a relay key needs the internet once.");
        using var http = new System.Net.Http.HttpClient { BaseAddress = Account.ServiceUrl, Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        try
        {
            using var reply = await Task.Run(() => http.PostAsync("career/relay-key", null));
            if (!reply.IsSuccessStatusCode) return Loc.T($"The career service didn't give a relay key ({(int)reply.StatusCode}).");
            var key = await reply.Content.ReadFromJsonAsync<RelayKey>(Web) ?? throw new InvalidDataException(Loc.T("The career service's answer is empty."));
            key.IdBytes();
            key.KeyBytes();
            WriteKey(key);
            GD.Print("Mesh radio: relay key received.");
            return null;
        }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException or JsonException or InvalidDataException or FormatException)
        {
            return Loc.T($"No relay key: {Loc.Said(e.GetBaseException().Message)}");
        }
    }

    /// <summary>Forgets the relay key (the player signed out: it belongs to their account).</summary>
    public static void ForgetKey()
    {
        _key = null;
        _keyLoaded = true;
        string file = ProjectSettings.GlobalizePath(KeyPath);
        if (File.Exists(file)) File.Delete(file);
    }

    private static void WriteKey(RelayKey key)
    {
        string file = ProjectSettings.GlobalizePath(KeyPath);
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = System.IO.FileAccess.Write };
        if (!OperatingSystem.IsWindows() && !UsesConsoleUsb) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (var stream = new FileStream(file, options)) JsonSerializer.Serialize(stream, key, Web);
        _key = key;
        _keyLoaded = true;
    }

    /// <summary>Opens the radio and reads what it knows (this node and the nodes it heard).</summary>
    public static async Task<MeshRadio> ConnectAsync(CancellationToken cancel)
    {
        Stream link = !UsesConsoleUsb ? await MeshLinks.OpenAsync(S.MeshRadioAddress, cancel)
            : S.MeshRadioLink == "bluetooth" ? await Task.Run(ConsoleBleRadio.Open, cancel)
            : await Task.Run(ConsoleUsbSerial.Open, cancel);
        var radio = new MeshRadio(link);
        try
        {
            await radio.ConnectAsync(cancel);
            return radio;
        }
        catch
        {
            await radio.DisposeAsync();
            throw;
        }
    }

    /// <summary>The nodes the radio knows, to pick the bridge from.</summary>
    public static async Task<IReadOnlyList<MeshNode>> NodesAsync(CancellationToken cancel = default)
    {
        await Using.WaitAsync(cancel);
        try
        {
            await using var radio = await ConnectAsync(cancel);
            return radio.Nodes;
        }
        finally { Using.Release(); }
    }

    /// <summary>
    /// Sends a career sync to the bridge node and waits for the career service's answer (null, and why, when there is none).
    /// <paramref name="progress"/> hears how far it got.
    /// </summary>
    public static Task<(CareerSyncResponse? Response, string? Failure)> SyncAsync(CareerSyncRequest request, IProgress<string>? progress, CancellationToken cancel) =>
        AskAsync(key => CareerRelay.Request(key, request), CareerRelay.ReadAnswer, Loc.T("Not checked over the radio"), Loc.T("too many actions for one message. Check the career online."),
            progress, cancel);

    /// <summary>
    /// Asks the bridge node for what this device's career lacks of the cloud's (<see cref="CareerPull"/>) and waits for the
    /// career service's answer (null, and why, when there is none).
    /// </summary>
    public static Task<(CareerPullResponse? Response, string? Failure)> PullAsync(CareerPullRequest request, IProgress<string>? progress, CancellationToken cancel) =>
        AskAsync(key => CareerRelay.Request(key, request), CareerRelay.ReadPullAnswer, Loc.T("Not brought over the radio"), Loc.T("the request is too large for one message."),
            progress, cancel);

    private static async Task<(T? Response, string? Failure)> AskAsync<T>(Func<RelayKey, byte[]> make, Func<RelayKey, byte[], byte[], T?> read, string failed,
        string tooLarge, IProgress<string>? progress, CancellationToken cancel) where T : class
    {
        if (Key is not { } key) return (null, Loc.T($"{failed}: this device has no relay key yet (it gets one while online)."));
        if (!MeshNode.TryParse(S.MeshRadioNode, out uint bridge)) return (null, Loc.T($"{failed}: choose the bridge node first."));
        if (!await Using.WaitAsync(0, cancel)) return (null, Loc.T("The radio is busy."));
        try
        {
            var body = await Task.Run(() => make(key), cancel);
            if (body.Length > MeshMessenger.MaxMessage) return (null, $"{failed}: {tooLarge}");
            progress?.Report(Loc.T("Connecting to the radio…"));
            await using var radio = await ConnectAsync(cancel);
            using var messenger = new MeshMessenger(radio);
            var parts = new Progress<(int Sent, int Parts)>(p => progress?.Report(p.Sent < p.Parts
                ? Loc.T($"Sending over the radio: part {p.Sent + 1} of {p.Parts}…")
                : Loc.T("Sent. Waiting for the career service's answer over the radio…")));
            var replyParts = new Progress<(int Got, int Parts)>(p => progress?.Report(Loc.T($"Receiving the answer over the radio: part {p.Got} of {p.Parts}…")));
            var (kind, answer) = await messenger.RequestAsync(bridge, body, ReplyTimeout, parts, cancel, replyParts);
            if (kind == MeshMessageKind.Error) return (null, $"{failed}: {Encoding.UTF8.GetString(answer)}");
            var response = await Task.Run(() => read(key, body, answer), cancel);
            return response is null ? (null, Loc.T($"{failed}: the answer wasn't signed by the career service.")) : (response, null);
        }
        catch (Exception e) when (e is IOException or TimeoutException or MeshSendException or System.Net.Sockets.SocketException or InvalidDataException or JsonException
            or ArgumentException or InvalidOperationException or EntryPointNotFoundException or DllNotFoundException)
        {
            return (null, $"{failed}: {Loc.Said(e.Message)}");
        }
        finally { Using.Release(); }
    }
}
