// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Games.Online;
using Arcanum.Net.Client;
using Arcanum.Net.Protocol;
using Arcanum.Net.Transport;

namespace Arcanum.Net.Lobby;

/// <summary>
/// A player in a host's lobby: takes a seat, sends their deck and waits for the host to start. When the game starts,
/// <see cref="JoinGame"/> continues on the same connection as a <see cref="GameClient"/>.
/// </summary>
public sealed class LobbyClient
{
    private readonly IConnection _connection;
    private readonly Peer _peer;
    private readonly Func<DateTime> _clock;
    private bool _wasOpen = true;

    public LobbyClient(IConnection connection, ClientIdentity identity, Func<DateTime>? clock = null)
    {
        _connection = connection;
        _clock = clock ?? (() => DateTime.UtcNow);
        _peer = new Peer(connection, _clock);
        Identity = identity;
        _peer.Send(identity.Greeting);
    }

    /// <summary>Who this player is; the token is the seat's once joined.</summary>
    public ClientIdentity Identity { get; private set; }

    public int Seat { get; private set; } = -1;

    /// <summary>The script of the host's game mode (a plugin), once joined; null for none.</summary>
    public string? Mode { get; private set; }
    public LobbyState? State { get; private set; }
    public string? RejectedReason { get; private set; }
    public bool Started { get; private set; }

    /// <summary>What started is a limited event (see <see cref="JoinEvent"/>), not a single game.</summary>
    public bool IsEvent { get; private set; }
    public bool IsConnected => _peer.IsOpen;

    public event Action? Changed;
    public event Action<string>? Rejected;
    public event Action? GameStarting;
    public event Action? Disconnected;

    public void SubmitDeck(string name, string list) => _peer.Send(new SubmitDeck(name, list));

    public void Poll()
    {
        if (Started) return;
        var messages = _peer.Receive();
        for (int i = 0; i < messages.Count; i++)
        {
            var message = messages[i];
            switch (message)
            {
                case Joined j:
                    Seat = j.Seat;
                    Mode = j.Mode;
                    Identity = Identity with { Token = j.Token };
                    Changed?.Invoke();
                    break;
                case LobbyState s:
                    State = s;
                    Changed?.Invoke();
                    break;
                case Protocol.Rejected r:
                    RejectedReason = r.Reason;
                    Rejected?.Invoke(r.Reason);
                    break;
                case Protocol.GameStarting starting:
                    Started = true;
                    IsEvent = starting.Event;
                    _peer.Hold(messages.Skip(i + 1)); // the rest belongs to the game or event
                    GameStarting?.Invoke();
                    return;
            }
        }
        if (_wasOpen && !_peer.IsOpen)
        {
            _wasOpen = false;
            Disconnected?.Invoke();
        }
    }

    /// <summary>After <see cref="GameStarting"/>: the game client for this seat, on the same connection.</summary>
    /// <param name="match">The game's side of the connection (<see cref="IOnlineGame.Join"/>).</param>
    public GameClient JoinGame(IRemoteMatch match) => new(_connection, Identity, match, _clock, _peer.TakeHeld());

    /// <summary>After <see cref="GameStarting"/> of an event: the event client, on the same connection.</summary>
    public Events.EventClient JoinEvent() => new(_connection, Identity, greet: false, _clock, _peer.TakeHeld());

    public void Close() => _peer.Close();
}
