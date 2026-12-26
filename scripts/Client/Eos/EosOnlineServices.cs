// SPDX-License-Identifier: AGPL-3.0-or-later
#if ARCANUM_EOS
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Arcanum.Net.Services;
using Arcanum.Net.Transport;
using Epic.OnlineServices;
using Epic.OnlineServices.Connect;
using Epic.OnlineServices.Lobby;
using Epic.OnlineServices.Logging;
using Epic.OnlineServices.P2P;
using Epic.OnlineServices.Platform;
using Epic.OnlineServices.PlayerDataStorage;

namespace Arcanum.Client.Eos;

/// <summary>
/// Internet lobbies and connections through Epic Online Services: players sign in with an external account (Discord or
/// Google, any of them linked to one player; a device account only behind a developer switch),
/// hosted lobbies are listed in the service's lobby directory, and players reach the host with peer-to-peer connections that
/// fall back to the service's relays when a direct path isn't possible. Every SDK call runs on one thread of its own.
/// </summary>
internal sealed class EosOnlineServices : IOnlineServices, IPacketLink, ICloudStorage, IIdentityTokens, IAccountLinks
{
    private const string SocketName = "ArcanumGame";
    private const string BucketPrefix = "arcanum:";

    // Lobby attributes.
    private const string AttrId = "ARCANUM_ID", AttrHost = "HOST", AttrFormat = "FORMAT", AttrCommander = "COMMANDER",
        AttrSeats = "SEATS", AttrOpen = "OPEN", AttrVersion = "VERSION", AttrContent = "CONTENT", AttrCode = "CODE",
        AttrListed = "LISTED", AttrEvent = "EVENT";

    private readonly EosKeys _keys;
    private readonly Func<CancellationToken, Task<(SignInProvider Provider, string Token)?>> _credential;
    private readonly string _productVersion;
    private readonly ConcurrentQueue<Action> _work = new();
    private readonly ConcurrentQueue<(string Peer, byte[] Packet)> _outgoing = new();
    private readonly ConcurrentQueue<(string Peer, byte[] Packet)> _incoming = new();
    private readonly ConcurrentQueue<string> _lost = new();
    private readonly Thread _thread;
    private readonly PacketRelay _relay;
    private volatile bool _stop;
    private volatile string? _failure;
    private volatile ProductUserId? _user;
    private Task<OnlineIdentity>? _signIn;
    private bool _deviceReplaced;
    private ulong _expiryNotice;

    // EOS thread only.
    private PlatformInterface? _platform;
    private readonly Dictionary<string, string> _eosLobbies = new(); // our lobby id → the service's
    private readonly Dictionary<string, ProductUserId> _peers = new();
    private readonly SocketId _socket = new() { SocketName = SocketName };
    private byte[] _buffer = new byte[P2PInterface.MAX_PACKET_SIZE];

    /// <summary>Diagnostics from the SDK and this service.</summary>
    public event Action<string>? Log;

    /// <param name="credential">The player's sign-in (provider and token), or null when they haven't signed in.</param>
    public EosOnlineServices(EosKeys keys, string productVersion, Func<CancellationToken, Task<(SignInProvider Provider, string Token)?>> credential)
    {
        _keys = keys;
        _credential = credential;
        _productVersion = productVersion;
        _relay = new PacketRelay(this);
        Lobbies = new Directory(this);
        Network = new Relay(this);
        _thread = new Thread(Run) { IsBackground = true, Name = "Online services" };
        _thread.Start();
    }

    public string Name => "Internet";
    public bool IsAvailable => _user is not null;
    public ILobbyDirectory Lobbies { get; }
    public IRelayNetwork Network { get; }

    /// <summary>Why the service can't be used, once that's known.</summary>
    public string? Failure => _failure;

    public Task<OnlineIdentity> SignInAsync(string displayName, CancellationToken cancel = default)
    {
        lock (_work)
        {
            if (_signIn is { IsFaulted: false, IsCanceled: false }) return _signIn;
            return _signIn = SignIn(displayName, cancel);
        }
    }

    private static bool DeviceAccount => Account.UsesDeviceAccount;

    private async Task<OnlineIdentity> SignIn(string displayName, CancellationToken cancel)
    {
        if (DeviceAccount) return await OnEos<OnlineIdentity>(done => CreateDeviceId(displayName, done));
        var credential = await _credential(cancel)
            ?? throw new InvalidOperationException("Sign in (Settings, Account) to play on the internet.");
        return await OnEos<OnlineIdentity>(done => Login(displayName, CredentialType(credential.Provider), credential.Token, done));
    }

    public void Dispose()
    {
        _stop = true;
        _thread.Join(TimeSpan.FromSeconds(3));
    }

    // ------------------------------------------------------------------ the SDK's thread

    private Task<T> OnEos<T>(Action<TaskCompletionSource<T>> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _work.Enqueue(() =>
        {
            if (_platform is null) done.TrySetException(new InvalidOperationException(_failure ?? "Online services aren't running."));
            else
            {
                try { work(done); }
                catch (Exception e) { done.TrySetException(e); }
            }
        });
        return done.Task;
    }

    private void Run()
    {
        try { Start(); }
        catch (Exception e) { _failure = $"Online services couldn't start: {e.Message}"; }
        while (!_stop)
        {
            while (_work.TryDequeue(out var work)) work();
            if (_platform is not null)
            {
                _platform.Tick();
                if (_user is not null) PumpPackets();
            }
            Thread.Sleep(_outgoing.IsEmpty ? 8 : 1);
        }
        Stop();
    }

    private static int _resolverSet;

    /// <summary>
    /// The SDK's native library sits next to its assembly (copied by the build and the export); under Godot the runtime doesn't
    /// look there by itself.
    /// </summary>
    private static void FindNativeLibrary()
    {
        if (Interlocked.Exchange(ref _resolverSet, 1) == 1) return;
        NativeLibrary.SetDllImportResolver(typeof(Common).Assembly, (name, assembly, path) =>
        {
            if (!name.Contains("EOSSDK")) return IntPtr.Zero;
            var places = new[] { Path.GetDirectoryName(assembly.Location), AppContext.BaseDirectory, Path.GetDirectoryName(Environment.ProcessPath) };
            foreach (var place in places.Where(p => !string.IsNullOrEmpty(p)))
            {
                var file = Path.Combine(place!, name);
                if (File.Exists(file) && NativeLibrary.TryLoad(file, out var handle)) return handle;
            }
            return IntPtr.Zero;
        });
    }

    private void Start()
    {
        FindNativeLibrary();
        // ARCANUM_EOS_LOG=1 shows the SDK's detailed log.
        LoggingInterface.SetLogLevel(LogCategory.AllCategories, Environment.GetEnvironmentVariable("ARCANUM_EOS_LOG") == "1" ? LogLevel.Verbose : LogLevel.Warning);
        LoggingInterface.SetCallback((ref LogMessage message) => Log?.Invoke($"EOS {message.Category}: {message.Message}"));
        var init = new InitializeOptions { ProductName = "Arcanum", ProductVersion = _productVersion };
        var result = PlatformInterface.Initialize(ref init);
        if (result != Result.Success && result != Result.AlreadyConfigured) throw new InvalidOperationException(result.ToString());
        var options = new Options
        {
            ProductId = _keys.ProductId,
            SandboxId = _keys.SandboxId,
            DeploymentId = _keys.DeploymentId,
            ClientCredentials = new ClientCredentials { ClientId = _keys.ClientId, ClientSecret = _keys.ClientSecret },
            IsServer = false,
            CacheDirectory = Path.Combine(Path.GetTempPath(), "arcanum-eos"),
            Flags = PlatformFlags.DisableOverlay,
        };
        if (_keys.EncryptionKey.Length == 64) options.EncryptionKey = _keys.EncryptionKey;
        System.IO.Directory.CreateDirectory(options.CacheDirectory);
        _platform = PlatformInterface.Create(ref options) ?? throw new InvalidOperationException("the platform couldn't be created (check the product keys)");
    }

    private void Stop()
    {
        if (_platform is null) return;
        foreach (var lobby in _eosLobbies.Values)
        {
            var destroy = new DestroyLobbyOptions { LocalUserId = _user, LobbyId = lobby };
            _platform.GetLobbyInterface().DestroyLobby(ref destroy, null, (ref DestroyLobbyCallbackInfo _) => { });
        }
        for (int i = 0; i < 20 && _eosLobbies.Count > 0; i++) { _platform.Tick(); Thread.Sleep(10); }
        _platform.Release();
        _platform = null;
        PlatformInterface.Shutdown();
    }

    // ------------------------------------------------------------------ sign-in

    private void CreateDeviceId(string displayName, TaskCompletionSource<OnlineIdentity> done)
    {
        var connect = _platform!.GetConnectInterface();
        var create = new CreateDeviceIdOptions { DeviceModel = Environment.MachineName };
        if (Environment.GetEnvironmentVariable("ARCANUM_EOS_NEW_DEVICE") == "1" && !_deviceReplaced)
        {
            // Testing several players on one computer: a new device account (players already signed in stay signed in).
            _deviceReplaced = true;
            var delete = new DeleteDeviceIdOptions();
            connect.DeleteDeviceId(ref delete, null, (ref DeleteDeviceIdCallbackInfo _) => CreateDeviceId(displayName, done));
            return;
        }
        connect.CreateDeviceId(ref create, null, (ref CreateDeviceIdCallbackInfo info) =>
        {
            if (info.ResultCode is Result.Success or Result.DuplicateNotAllowed) Login(displayName, ExternalCredentialType.DeviceidAccessToken, null, done);
            else Fail(done, "creating the device account", info.ResultCode);
        });
    }

    private static ExternalCredentialType CredentialType(SignInProvider provider) => provider switch
    {
        SignInProvider.Google => ExternalCredentialType.GoogleIdToken,
        _ => ExternalCredentialType.DiscordAccessToken,
    };

    private static SignInProvider? ProviderOf(ExternalAccountType type) => type switch
    {
        ExternalAccountType.Discord => SignInProvider.Discord,
        ExternalAccountType.Google => SignInProvider.Google,
        _ => null,
    };

    // ------------------------------------------------------------------ linked accounts

    public async Task<IReadOnlyList<SignInProvider>> LinkedAsync(string displayName, CancellationToken cancel = default)
    {
        await SignInAsync(displayName, cancel);
        return await OnEos<IReadOnlyList<SignInProvider>>(done =>
        {
            var connect = _platform!.GetConnectInterface();
            var user = _user!;
            var query = new QueryProductUserIdMappingsOptions { LocalUserId = user, ProductUserIds = new[] { user } };
            connect.QueryProductUserIdMappings(ref query, null, (ref QueryProductUserIdMappingsCallbackInfo info) =>
            {
                if (info.ResultCode != Result.Success) { Fail(done, "reading the linked accounts", info.ResultCode); return; }
                var count = new GetProductUserExternalAccountCountOptions { TargetUserId = user };
                var linked = new List<SignInProvider>();
                for (uint i = 0, n = connect.GetProductUserExternalAccountCount(ref count); i < n; i++)
                {
                    var copy = new CopyProductUserExternalAccountByIndexOptions { TargetUserId = user, ExternalAccountInfoIndex = i };
                    if (connect.CopyProductUserExternalAccountByIndex(ref copy, out var account) == Result.Success
                        && account is { } found && ProviderOf(found.AccountIdType) is { } provider && !linked.Contains(provider))
                        linked.Add(provider);
                }
                done.TrySetResult(linked.OrderBy(p => Array.IndexOf(Account.Providers, p)).ToList());
            });
        });
    }

    public Task<LinkOutcome> LinkAsync(SignInProvider provider, string token) => OnEos<LinkOutcome>(done =>
    {
        var connect = _platform!.GetConnectInterface();
        if (_user is not { } user) { done.TrySetException(new InvalidOperationException("sign in before linking another account.")); return; }
        var login = LoginFor(CredentialType(provider), token, Settings.PlayerName);
        connect.Login(ref login, null, (ref LoginCallbackInfo info) =>
        {
            if (info.ResultCode == Result.InvalidUser)
            {
                // No player has this account yet: it joins this one.
                var link = new LinkAccountOptions { LocalUserId = user, ContinuanceToken = info.ContinuanceToken };
                connect.LinkAccount(ref link, null, (ref LinkAccountCallbackInfo linked) =>
                {
                    if (linked.ResultCode == Result.Success) done.TrySetResult(LinkOutcome.Linked);
                    else Fail(done, "linking the account", linked.ResultCode);
                });
            }
            else if (info.ResultCode == Result.Success)
            {
                if (info.LocalUserId?.ToString() == user.ToString()) { done.TrySetResult(LinkOutcome.AlreadyLinked); return; }
                // Another player owns that account: sign that one out again, this player stays.
                var logout = new LogoutOptions { LocalUserId = info.LocalUserId };
                connect.Logout(ref logout, null, (ref LogoutCallbackInfo _) => done.TrySetResult(LinkOutcome.OtherProfile));
            }
            else Fail(done, "signing in to link the account", info.ResultCode);
        });
    });

    public async Task UnlinkAsync(SignInProvider provider, string token, Action forget)
    {
        await OnEos<bool>(done =>
        {
            var connect = _platform!.GetConnectInterface();
            if (_user is not { } user) { done.TrySetException(new InvalidOperationException("sign in before unlinking an account.")); return; }
            var login = LoginFor(CredentialType(provider), token, Settings.PlayerName);
            connect.Login(ref login, null, (ref LoginCallbackInfo info) =>
            {
                if (info.ResultCode != Result.Success) { Fail(done, "signing in to unlink the account", info.ResultCode); return; }
                if (info.LocalUserId?.ToString() != user.ToString())
                {
                    var logout = new LogoutOptions { LocalUserId = info.LocalUserId };
                    connect.Logout(ref logout, null, (ref LogoutCallbackInfo _) =>
                        done.TrySetException(new InvalidOperationException("that account belongs to another player.")));
                    return;
                }
                // The session now rests on that account: unlinking it signs the player out, until the next sign-in below.
                var unlink = new UnlinkAccountOptions { LocalUserId = user };
                connect.UnlinkAccount(ref unlink, null, (ref UnlinkAccountCallbackInfo unlinked) =>
                {
                    if (unlinked.ResultCode == Result.Success) done.TrySetResult(true);
                    else Fail(done, "unlinking the account", unlinked.ResultCode);
                });
            });
        });
        forget();
        if (!await SignInAgainAsync()) throw new InvalidOperationException("the account was unlinked, but signing in again with another one failed.");
    }

    public Task<bool> HasPlayerAsync(SignInProvider provider, string token) => OnEos<bool>(done =>
    {
        var connect = _platform!.GetConnectInterface();
        var login = LoginFor(CredentialType(provider), token, Settings.PlayerName);
        connect.Login(ref login, null, (ref LoginCallbackInfo info) =>
        {
            if (info.ResultCode == Result.InvalidUser) done.TrySetResult(false);
            else if (info.ResultCode != Result.Success) Fail(done, "signing in", info.ResultCode);
            else if (_user is not null && info.LocalUserId?.ToString() == _user.ToString()) done.TrySetResult(true);
            else
            {
                // Only a question: the player signs in for real later, with the account they choose.
                var logout = new LogoutOptions { LocalUserId = info.LocalUserId };
                connect.Logout(ref logout, null, (ref LogoutCallbackInfo _) => done.TrySetResult(true));
            }
        });
    });

    /// <summary>
    /// The sign-in's options. The services want the player's display name with Google ID tokens and device accounts (the
    /// token carries none), and refuse it with every other provider (Discord: InvalidParameters).
    /// </summary>
    private static LoginOptions LoginFor(ExternalCredentialType type, string? token, string displayName)
    {
        string name = displayName.Length > 32 ? displayName[..32] : displayName.Length == 0 ? "Player" : displayName;
        return new LoginOptions
        {
            Credentials = new Epic.OnlineServices.Connect.Credentials { Type = type, Token = token },
            UserLoginInfo = type is ExternalCredentialType.DeviceidAccessToken or ExternalCredentialType.GoogleIdToken
                ? new UserLoginInfo { DisplayName = name } : null,
        };
    }

    // ------------------------------------------------------------------ signing in

    private void Login(string displayName, ExternalCredentialType type, string? token, TaskCompletionSource<OnlineIdentity> done)
    {
        var connect = _platform!.GetConnectInterface();
        string name = displayName.Length > 32 ? displayName[..32] : displayName.Length == 0 ? "Player" : displayName;
        var login = LoginFor(type, token, name);
        connect.Login(ref login, null, (ref LoginCallbackInfo info) =>
        {
            if (info.ResultCode == Result.Success) SignedIn(info.LocalUserId, name, done);
            else if (info.ResultCode == Result.InvalidUser)
            {
                var create = new CreateUserOptions { ContinuanceToken = info.ContinuanceToken };
                connect.CreateUser(ref create, null, (ref CreateUserCallbackInfo created) =>
                {
                    if (created.ResultCode == Result.Success) SignedIn(created.LocalUserId, name, done);
                    else Fail(done, "creating the player", created.ResultCode);
                });
            }
            else Fail(done, "signing in", info.ResultCode);
        });
    }

    private void SignedIn(ProductUserId user, string name, TaskCompletionSource<OnlineIdentity> done)
    {
        if (_user is not null)
        {
            done.TrySetResult(new OnlineIdentity(user.ToString(), name)); // signed in again before the sign-in expired
            return;
        }
        WatchExpiry(name);
        var p2p = _platform!.GetP2PInterface();
        var requests = new AddNotifyPeerConnectionRequestOptions { LocalUserId = user, SocketId = _socket };
        p2p.AddNotifyPeerConnectionRequest(ref requests, null, (ref OnIncomingConnectionRequestInfo info) =>
        {
            if (info.SocketId?.SocketName != SocketName) return;
            var accept = new AcceptConnectionOptions { LocalUserId = info.LocalUserId, RemoteUserId = info.RemoteUserId, SocketId = _socket };
            p2p.AcceptConnection(ref accept);
        });
        var closed = new AddNotifyPeerConnectionClosedOptions { LocalUserId = user, SocketId = _socket };
        p2p.AddNotifyPeerConnectionClosed(ref closed, null, (ref OnRemoteConnectionClosedInfo info) =>
        {
            if (info.RemoteUserId?.ToString() is { } peer) _lost.Enqueue(peer);
        });
        _user = user;
        done.TrySetResult(new OnlineIdentity(user.ToString(), name));
    }

    /// <summary>Before the sign-in expires (the online services' sign-in lasts an hour), sign in again (with a new provider token).</summary>
    private void WatchExpiry(string name)
    {
        if (_expiryNotice != 0) return;
        var connect = _platform!.GetConnectInterface();
        var notify = new AddNotifyAuthExpirationOptions();
        _signedInName = name;
        _expiryNotice = connect.AddNotifyAuthExpiration(ref notify, null, (ref AuthExpirationCallbackInfo info) => { _ = SignInAgainAsync(); });
    }

    private string _signedInName = "Player";

    private Task<bool>? _renewal;

    /// <summary>
    /// Signs in again with the same account; false when that isn't possible without the player. One renewal runs at a
    /// time; a failed attempt (the services' hiccups) is tried again a few times over a few minutes, the later ones with a
    /// fresh provider token, since the sign-in lasts an hour and the notice comes some minutes before it ends.
    /// </summary>
    private Task<bool> SignInAgainAsync()
    {
        lock (_work)
        {
            if (_renewal is { IsCompleted: false } running) return running;
            return _renewal = RenewAsync();
        }
    }

    private static readonly int[] RenewalDelays = { 0, 5, 15, 30, 60, 120 };

    private async Task<bool> RenewAsync()
    {
        for (int attempt = 0; attempt < RenewalDelays.Length; attempt++)
        {
            if (RenewalDelays[attempt] > 0) await Task.Delay(TimeSpan.FromSeconds(RenewalDelays[attempt]));
            try
            {
                var again = new TaskCompletionSource<OnlineIdentity>(TaskCreationOptions.RunContinuationsAsynchronously);
                if (DeviceAccount) _work.Enqueue(() => Login(_signedInName, ExternalCredentialType.DeviceidAccessToken, null, again));
                else
                {
                    if (attempt > 0) Account.ForgetAccessToken();
                    if (await _credential(CancellationToken.None) is not { } credential)
                    {
                        Log?.Invoke("Online services: the sign-in is gone; signing in again needs the player.");
                        return false;
                    }
                    _work.Enqueue(() => Login(_signedInName, CredentialType(credential.Provider), credential.Token, again));
                }
                await again.Task;
                if (attempt > 0) Log?.Invoke($"Online services: sign-in renewed (attempt {attempt + 1}).");
                FlushHeld();
                return true;
            }
            catch (Exception e)
            {
                Log?.Invoke($"Online services couldn't renew the sign-in (attempt {attempt + 1} of {RenewalDelays.Length}): {e.Message}");
            }
        }
        // Out of tries: the packets waiting for the sign-in can't go; their peers are lost.
        while (_held.TryDequeue(out var item)) _lost.Enqueue(item.Peer);
        return false;
    }

    /// <summary>Packets that couldn't go because the sign-in had expired: sent again once it is renewed.</summary>
    private readonly ConcurrentQueue<(string Peer, byte[] Packet)> _held = new();

    private void FlushHeld()
    {
        while (_held.TryDequeue(out var item)) _outgoing.Enqueue(item);
    }

    /// <summary>
    /// Runs a cloud-file operation; if the sign-in has expired meanwhile (the expiry notice can be missed, e.g. while the
    /// computer sleeps), signs in again and tries once more.
    /// </summary>
    private async Task<T> WithSignIn<T>(Func<Task<T>> operation)
    {
        try { return await operation(); }
        catch (EosFailure e) when (e.Result is Result.InvalidAuth or Result.AuthExpired or Result.InvalidUser)
        {
            if (!await SignInAgainAsync()) throw;
            return await operation();
        }
    }

    private sealed class EosFailure(string message, Result result) : InvalidOperationException(message)
    {
        public Result Result { get; } = result;
    }

    // ------------------------------------------------------------------ the player's ID token

    /// <summary>The signed-in player's EOS Connect ID token, which the career service checks to know who is asking.</summary>
    public Task<string?> IdTokenAsync(CancellationToken cancel = default) => WithSignIn(() => OnEos<string?>(done =>
    {
        if (_user is null) { done.TrySetResult(null); return; }
        var options = new CopyIdTokenOptions { LocalUserId = _user };
        var result = _platform!.GetConnectInterface().CopyIdToken(ref options, out var token);
        done.TrySetResult(result == Result.Success && token is { } t ? t.JsonWebToken.ToString() : null);
    }));

    // ------------------------------------------------------------------ the player's files

    public bool IsReady => _user is not null && _keys.EncryptionKey.Length == 64;

    private const uint Chunk = 64 * 1024;

    public Task<byte[]?> ReadAsync(string name, CancellationToken cancel = default) => WithSignIn(() => ReadOnceAsync(name, cancel));

    public Task WriteAsync(string name, byte[] data, CancellationToken cancel = default) => WithSignIn(() => WriteOnceAsync(name, data, cancel));

    private Task<byte[]?> ReadOnceAsync(string name, CancellationToken cancel) => OnEos<byte[]?>(done =>
    {
        if (!IsReady) { done.TrySetException(new InvalidOperationException("Cloud saves aren't available.")); return; }
        var data = new MemoryStream();
        var read = new ReadFileOptions
        {
            LocalUserId = _user, Filename = name, ReadChunkLengthBytes = Chunk,
            ReadFileDataCallback = (ref ReadFileDataCallbackInfo chunk) =>
            {
                if (chunk.DataChunk.Array is { } array) data.Write(array, chunk.DataChunk.Offset, chunk.DataChunk.Count);
                return cancel.IsCancellationRequested ? ReadResult.CancelRequest : ReadResult.ContinueReading;
            },
        };
        PlayerDataStorageFileTransferRequest? request = null;
        request = _platform!.GetPlayerDataStorageInterface().ReadFile(ref read, null, (ref ReadFileCallbackInfo info) =>
        {
            if (info.ResultCode == Result.Success) done.TrySetResult(data.ToArray());
            else if (info.ResultCode == Result.NotFound) done.TrySetResult(null);
            else Fail(done, $"reading '{name}'", info.ResultCode);
            request?.Release();
        });
    });

    private Task<bool> WriteOnceAsync(string name, byte[] data, CancellationToken cancel) => OnEos<bool>(done =>
    {
        if (!IsReady) { done.TrySetException(new InvalidOperationException("Cloud saves aren't available.")); return; }
        int sent = 0;
        var write = new WriteFileOptions
        {
            LocalUserId = _user, Filename = name, ChunkLengthBytes = Chunk,
            WriteFileDataCallback = (ref WriteFileDataCallbackInfo chunk, out ArraySegment<byte> buffer) =>
            {
                int count = Math.Min((int)chunk.DataBufferLengthBytes, data.Length - sent);
                buffer = new ArraySegment<byte>(data, sent, count);
                sent += count;
                if (cancel.IsCancellationRequested) return WriteResult.CancelRequest;
                return sent >= data.Length ? WriteResult.CompleteRequest : WriteResult.ContinueWriting;
            },
        };
        PlayerDataStorageFileTransferRequest? request = null;
        request = _platform!.GetPlayerDataStorageInterface().WriteFile(ref write, null, (ref WriteFileCallbackInfo info) =>
        {
            if (info.ResultCode == Result.Success) done.TrySetResult(true);
            else Fail(done, $"saving '{name}'", info.ResultCode);
            request?.Release();
        });
    });

    private static void Fail<T>(TaskCompletionSource<T> done, string what, Result result) =>
        done.TrySetException(new EosFailure($"Online services failed {what}: {result}.", result));

    // ------------------------------------------------------------------ packets

    int IPacketLink.MaxPacketSize => P2PInterface.MAX_PACKET_SIZE;

    void IPacketLink.Send(string peer, byte[] packet) => _outgoing.Enqueue((peer, packet));

    bool IPacketLink.TryReceive([NotNullWhen(true)] out string? peer, [NotNullWhen(true)] out byte[]? packet)
    {
        if (_incoming.TryDequeue(out var item))
        {
            (peer, packet) = item;
            return true;
        }
        peer = null;
        packet = null;
        return false;
    }

    bool IPacketLink.TryTakeClosedPeer([NotNullWhen(true)] out string? peer) => _lost.TryDequeue(out peer);

    private ProductUserId Peer(string id)
    {
        if (!_peers.TryGetValue(id, out var user)) _peers[id] = user = ProductUserId.FromString(id);
        return user;
    }

    private void PumpPackets()
    {
        var p2p = _platform!.GetP2PInterface();
        while (_outgoing.TryDequeue(out var item))
        {
            var send = new SendPacketOptions
            {
                LocalUserId = _user,
                RemoteUserId = Peer(item.Peer),
                SocketId = _socket,
                Channel = 0,
                Data = new ArraySegment<byte>(item.Packet),
                AllowDelayedDelivery = true,
                Reliability = PacketReliability.ReliableOrdered,
            };
            var result = p2p.SendPacket(ref send);
            if (result is Result.InvalidAuth or Result.AuthExpired)
            {
                // The sign-in ran out: keep the packet, sign in again, then send it (the peer isn't lost for this).
                _held.Enqueue(item);
                _ = SignInAgainAsync();
                continue;
            }
            if (result != Result.Success)
            {
                Log?.Invoke($"Sending to {item.Peer} failed: {result}");
                _lost.Enqueue(item.Peer);
            }
        }
        var sizeOptions = new GetNextReceivedPacketSizeOptions { LocalUserId = _user };
        while (p2p.GetNextReceivedPacketSize(ref sizeOptions, out uint size) == Result.Success)
        {
            if (size > _buffer.Length) _buffer = new byte[size];
            var receive = new ReceivePacketOptions { LocalUserId = _user, MaxDataSizeBytes = (uint)_buffer.Length };
            var from = new ProductUserId();
            var socket = new SocketId();
            if (p2p.ReceivePacket(ref receive, ref from, ref socket, out _, new ArraySegment<byte>(_buffer), out uint written) != Result.Success) break;
            if (socket.SocketName != SocketName) continue;
            _incoming.Enqueue((from.ToString(), _buffer.AsSpan(0, (int)written).ToArray()));
        }
    }

    // ------------------------------------------------------------------ lobbies

    private static string Bucket(string version) => BucketPrefix + version;

    private static void AddAttributes(LobbyModification modification, LobbyListing listing)
    {
        void Add(string key, AttributeDataValue value)
        {
            var add = new LobbyModificationAddAttributeOptions
            {
                Attribute = new AttributeData { Key = key, Value = value },
                Visibility = LobbyAttributeVisibility.Public,
            };
            modification.AddAttribute(ref add);
        }
        Add(AttrId, listing.LobbyId);
        Add(AttrHost, listing.HostName);
        Add(AttrFormat, listing.Format);
        Add(AttrCommander, (long?)(listing.Commander ? 1 : 0));
        Add(AttrSeats, (long?)listing.Seats);
        Add(AttrOpen, (long?)listing.OpenSeats);
        Add(AttrVersion, listing.Version);
        Add(AttrContent, listing.Content);
        Add(AttrCode, listing.InviteCode);
        Add(AttrListed, (long?)(listing.Listed ? 1 : 0));
        Add(AttrEvent, listing.Event ?? "");
    }

    private void SetAttributes(string eosLobby, LobbyListing listing, Action<Result> done)
    {
        var lobbies = _platform!.GetLobbyInterface();
        var modify = new UpdateLobbyModificationOptions { LocalUserId = _user, LobbyId = eosLobby };
        var result = lobbies.UpdateLobbyModification(ref modify, out var modification);
        if (result != Result.Success || modification is null)
        {
            done(result);
            return;
        }
        AddAttributes(modification, listing);
        var update = new UpdateLobbyOptions { LobbyModificationHandle = modification };
        lobbies.UpdateLobby(ref update, null, (ref UpdateLobbyCallbackInfo info) => done(info.ResultCode));
        modification.Release();
    }

    private static string? Text(LobbyDetails details, string key)
    {
        var options = new LobbyDetailsCopyAttributeByKeyOptions { AttrKey = key };
        return details.CopyAttributeByKey(ref options, out var attribute) == Result.Success ? attribute?.Data?.Value.AsUtf8?.ToString() : null;
    }

    private static long Number(LobbyDetails details, string key)
    {
        var options = new LobbyDetailsCopyAttributeByKeyOptions { AttrKey = key };
        return details.CopyAttributeByKey(ref options, out var attribute) == Result.Success ? attribute?.Data?.Value.AsInt64 ?? 0 : 0;
    }

    private static LobbyListing? ListingOf(LobbyDetails details)
    {
        var info = new LobbyDetailsCopyInfoOptions();
        if (details.CopyInfo(ref info, out var lobby) != Result.Success || lobby is not { } l) return null;
        if (Text(details, AttrId) is not { Length: > 0 } id) return null;
        string? ev = Text(details, AttrEvent);
        return new LobbyListing(id, Text(details, AttrHost) ?? "Host", Text(details, AttrFormat) ?? "", Number(details, AttrCommander) != 0,
            (int)Number(details, AttrSeats), (int)Number(details, AttrOpen), Text(details, AttrVersion) ?? "", Text(details, AttrContent) ?? "",
            Text(details, AttrCode) ?? "", Number(details, AttrListed) != 0, ev is { Length: > 0 } ? ev : null)
        {
            Address = l.LobbyOwnerUserId?.ToString(),
        };
    }

    private void Search(Action<LobbySearch> parameters, TaskCompletionSource<IReadOnlyList<LobbyListing>> done)
    {
        var lobbies = _platform!.GetLobbyInterface();
        var create = new CreateLobbySearchOptions { MaxResults = 100 };
        var result = lobbies.CreateLobbySearch(ref create, out var search);
        if (result != Result.Success || search is null)
        {
            Fail(done, "searching lobbies", result);
            return;
        }
        parameters(search);
        var find = new LobbySearchFindOptions { LocalUserId = _user };
        search.Find(ref find, null, (ref LobbySearchFindCallbackInfo info) =>
        {
            var found = new List<LobbyListing>();
            if (info.ResultCode == Result.Success)
            {
                var count = new LobbySearchGetSearchResultCountOptions();
                for (uint i = 0, n = search.GetSearchResultCount(ref count); i < n; i++)
                {
                    var copy = new LobbySearchCopySearchResultByIndexOptions { LobbyIndex = i };
                    if (search.CopySearchResultByIndex(ref copy, out var details) != Result.Success || details is null) continue;
                    if (ListingOf(details) is { } listing) found.Add(listing);
                    details.Release();
                }
            }
            search.Release();
            if (info.ResultCode is Result.Success or Result.NotFound) done.TrySetResult(found);
            else Fail(done, "searching lobbies", info.ResultCode);
        });
    }

    private static void Where(LobbySearch search, string key, AttributeDataValue value, ComparisonOp op = ComparisonOp.Equal)
    {
        var parameter = new LobbySearchSetParameterOptions { Parameter = new AttributeData { Key = key, Value = value }, ComparisonOp = op };
        search.SetParameter(ref parameter);
    }

    private sealed class Directory(EosOnlineServices eos) : ILobbyDirectory
    {
        public Task<LobbyListing> PublishAsync(LobbyListing listing, CancellationToken cancel = default)
        {
            listing = listing with { Address = eos._user?.ToString(), Port = 0 };
            return eos.OnEos<LobbyListing>(done =>
            {
                var create = new CreateLobbyOptions
                {
                    LocalUserId = eos._user,
                    MaxLobbyMembers = (uint)Math.Clamp(listing.Seats, 1, LobbyInterface.MAX_LOBBY_MEMBERS),
                    PermissionLevel = LobbyPermissionLevel.Publicadvertised,
                    PresenceEnabled = false,
                    AllowInvites = false,
                    BucketId = Bucket(listing.Version),
                    DisableHostMigration = true,
                    EnableRTCRoom = false,
                    EnableJoinById = false,
                };
                eos._platform!.GetLobbyInterface().CreateLobby(ref create, null, (ref CreateLobbyCallbackInfo info) =>
                {
                    if (info.ResultCode != Result.Success)
                    {
                        Fail(done, "creating the lobby", info.ResultCode);
                        return;
                    }
                    string eosLobby = info.LobbyId;
                    eos._eosLobbies[listing.LobbyId] = eosLobby;
                    eos.SetAttributes(eosLobby, listing, result =>
                    {
                        if (result == Result.Success) done.TrySetResult(listing);
                        else Fail(done, "listing the lobby", result);
                    });
                });
            });
        }

        public Task UpdateAsync(LobbyListing listing, CancellationToken cancel = default) =>
            eos.OnEos<bool>(done =>
            {
                if (!eos._eosLobbies.TryGetValue(listing.LobbyId, out var eosLobby)) done.TrySetResult(false);
                else eos.SetAttributes(eosLobby, listing with { Address = eos._user?.ToString() }, result => done.TrySetResult(result == Result.Success));
            });

        public Task RemoveAsync(string lobbyId, CancellationToken cancel = default) =>
            eos.OnEos<bool>(done =>
            {
                if (!eos._eosLobbies.Remove(lobbyId, out var eosLobby))
                {
                    done.TrySetResult(false);
                    return;
                }
                var destroy = new DestroyLobbyOptions { LocalUserId = eos._user, LobbyId = eosLobby };
                eos._platform!.GetLobbyInterface().DestroyLobby(ref destroy, null, (ref DestroyLobbyCallbackInfo info) => done.TrySetResult(info.ResultCode == Result.Success));
            });

        public Task<IReadOnlyList<LobbyListing>> SearchAsync(LobbyQuery query, CancellationToken cancel = default) =>
            eos.OnEos<IReadOnlyList<LobbyListing>>(done => eos.Search(search =>
            {
                Where(search, LobbyInterface.SEARCH_BUCKET_ID, Bucket(query.Version));
                Where(search, AttrContent, query.Content);
                Where(search, AttrListed, (long?)1);
                if (query.OnlyWithOpenSeats) Where(search, AttrOpen, (long?)0, ComparisonOp.Greaterthan);
            }, done));

        public async Task<LobbyListing?> FindByCodeAsync(string inviteCode, CancellationToken cancel = default)
        {
            if (!InviteCode.TryParse(inviteCode, out var code)) return null;
            var found = await eos.OnEos<IReadOnlyList<LobbyListing>>(done => eos.Search(search => Where(search, AttrCode, code), done));
            return found.FirstOrDefault();
        }
    }

    private sealed class Relay(EosOnlineServices eos) : IRelayNetwork
    {
        public IConnectionListener Listen(string lobbyId) => eos._relay.Listen();

        public async Task<IConnection> ConnectAsync(LobbyListing lobby, CancellationToken cancel = default)
        {
            if (lobby.Address is not { Length: > 0 } host) throw new InvalidOperationException("That lobby has no host to reach.");
            return await eos._relay.ConnectAsync(host, TimeSpan.FromSeconds(20), cancel);
        }
    }
}
#endif
