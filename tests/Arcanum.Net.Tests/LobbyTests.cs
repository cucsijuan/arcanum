// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Bots;
using Arcanum.Engine;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Net.Client;
using Arcanum.Net.Host;
using Arcanum.Net.Lobby;
using Arcanum.Net.Protocol;
using Arcanum.Net.Transport;

using Arcanum.Games.Classic;
using Arcanum.Games.Classic.Online;
using Arcanum.Games.Online;
using Arcanum.Net.Classic;

namespace Arcanum.Net.Tests;

public class LobbyTests
{
    private static readonly Dictionary<string, CardDefinition> Cards = NetTable.RedGreen().DistinctBy(c => c.Name).ToDictionary(c => c.Name);

    /// <summary>"count name" lines; an unknown card makes the deck unplayable.</summary>
    private static (List<CardDefinition> Deck, string? Problem) Read(string list)
    {
        var deck = new List<CardDefinition>();
        foreach (var line in list.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split(' ', 2);
            if (!Cards.TryGetValue(parts[1], out var card)) return (deck, $"Unknown card: {parts[1]}");
            deck.AddRange(Enumerable.Repeat(card, int.Parse(parts[0])));
        }
        return (deck, deck.Count < 40 ? "Fewer than 40 cards." : null);
    }

    private static string? Check(string list) => Read(list).Problem;

    private static GameHost Start(LobbyHost lobby, FakeClock clock, GameConfig? config = null) =>
        lobby.Start(new HostOptions { Clock = clock.Func }, ClassicGame.Instance, (seats, lists) => new ClassicSetup(config ?? new GameConfig { Seed = 5 },
            seats.Select(s => s with { ComputerLevel = BotLevel.Expert }).ToList(), lists.Select(l => new ClassicDeck(Read(l).Deck)).ToList()));

    private static string List(IReadOnlyList<CardDefinition> deck) =>
        string.Join("\n", deck.GroupBy(c => c.Name).Select(g => $"{g.Count()} {g.Key}"));

    private static ClientIdentity Identity(string name, string token = "") => NetTable.Identity(name, token, "1", "c");

    [Fact]
    public void ADeckChangedJustAsTheGameStartsDoesntCostThePlayerTheirSeat()
    {
        var clock = new FakeClock();
        var lobby = new LobbyHost(new LobbySettings("Casual", false, 2, "1", "c"), Check, clock.Func);
        var listener = new InMemoryListener();
        lobby.AddListener(listener);
        var host = new LobbyClient(listener.Connect(), Identity("Host", lobby.HostToken), clock.Func);
        var guest = new LobbyClient(listener.Connect(), Identity("Guest"), clock.Func);
        host.SubmitDeck("Red-green", List(NetTable.RedGreen()));
        guest.SubmitDeck("Red-green", List(NetTable.RedGreen()));
        void Step()
        {
            clock.Advance(TimeSpan.FromMilliseconds(50));
            lobby.Poll();
            host.Poll();
            guest.Poll();
        }
        for (int i = 0; i < 5; i++) Step();
        Assert.Null(lobby.StartProblem);

        var game = Start(lobby, clock);
        guest.SubmitDeck("Red-green", List(NetTable.RedGreen())); // sent before the guest learns the game started
        for (int i = 0; i < 3; i++) Step();
        var client = guest.JoinGame(ClassicGame.Instance.Online.Join());
        for (int i = 0; i < 10; i++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(50));
            game.Poll();
            client.Poll();
        }
        Assert.True(client.IsWelcomed);
        Assert.True(client.IsConnected);
    }

    [Fact]
    public void TheHostSendsItsGameModeAndPlaysWithIt()
    {
        var mode = Arcanum.Data.GameModes.GameModeScript.Parse("""
            mode { id = "long-life", name = "Long Life", game = { startingLife = 33 } }
            function on_start(game) game.announce("welcome") end
            """);
        var clock = new FakeClock();
        var lobby = new LobbyHost(new LobbySettings(mode.Name, false, 2, "1", "c"), Check, clock.Func, mode);
        var listener = new InMemoryListener();
        lobby.AddListener(listener);
        var host = new LobbyClient(listener.Connect(), Identity("Host", lobby.HostToken), clock.Func);
        var guest = new LobbyClient(listener.Connect(), Identity("Guest"), clock.Func);
        host.SubmitDeck("Red-green", List(NetTable.RedGreen()));
        guest.SubmitDeck("Red-green", List(NetTable.RedGreen()));
        for (int i = 0; i < 5; i++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(50));
            lobby.Poll();
            host.Poll();
            guest.Poll();
        }
        Assert.Equal(mode.Source, guest.Mode);
        Assert.Equal(mode.Hash, Arcanum.Data.GameModes.GameModeScript.Parse(guest.Mode!).Hash);

        var game = Start(lobby, clock, mode.ApplyTo(new GameConfig { Seed = 5 }));
        Assert.Equal(33, game.ClassicGame().Config.StartingLife);
        Assert.NotNull(game.ClassicGame().Config.Mode);
    }

    [Fact]
    public void PlayersJoinChooseDecksAndPlayWithTheComputer()
    {
        var clock = new FakeClock();
        var lobby = new LobbyHost(new LobbySettings("Casual", false, 3, "1", "c"), Check, clock.Func);
        var listener = new InMemoryListener();
        lobby.AddListener(listener);

        var host = new LobbyClient(listener.Connect(), Identity("Host", lobby.HostToken), clock.Func);
        host.SubmitDeck("Red-green", List(NetTable.RedGreen())); // right behind the greeting
        var guest = new LobbyClient(listener.Connect(), Identity("Guest"), clock.Func);
        void Step()
        {
            clock.Advance(TimeSpan.FromMilliseconds(50));
            lobby.Poll();
            host.Poll();
            guest.Poll();
        }
        for (int i = 0; i < 5; i++) Step();
        Assert.Equal(0, host.Seat);
        Assert.Equal(1, guest.Seat);
        Assert.NotEmpty(guest.Identity.Token);
        Assert.Contains("Guest hasn't chosen a deck", lobby.StartProblem);

        // A third player finds the game full once the computer takes the last seat.
        lobby.SetComputer(2, "Computer", "Red-green", List(NetTable.RedGreen()));
        var late = new LobbyClient(listener.Connect(), Identity("Late"), clock.Func);
        for (int i = 0; i < 3; i++) { Step(); late.Poll(); }
        Assert.Equal("The game is full.", late.RejectedReason);

        guest.SubmitDeck("Broken", "40 Mystery Card");
        for (int i = 0; i < 3; i++) Step();
        Assert.Contains("Unknown card", lobby.StartProblem);
        Assert.Contains("Unknown card", guest.State!.Seats[1].Problem);

        guest.SubmitDeck("Red-green", List(NetTable.RedGreen()));
        for (int i = 0; i < 3; i++) Step();
        Assert.Null(lobby.StartProblem);

        var game = Start(lobby, clock);
        for (int i = 0; i < 3; i++) Step();
        Assert.True(host.Started && guest.Started);

        var clients = new[] { host.JoinGame(ClassicGame.Instance.Online.Join()), guest.JoinGame(ClassicGame.Instance.Online.Join()) };
        for (int seat = 0; seat < 2; seat++)
        {
            var client = clients[seat];
            var bot = new BotController(new PlayerId(seat)) { AlwaysKeep = true };
            bot.UseCardRules(id => client.Classic().View?.FindCard(id) is { IsHidden: false, Name: { } n } ? Cards.GetValueOrDefault(n) : null);
            client.Classic().Controller = bot;
        }
        for (int i = 0; i < 200_000 && !game.ClassicGame().State.IsGameOver; i++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(50));
            lobby.Poll();
            foreach (var c in clients) c.Poll();
        }
        Assert.True(game.ClassicGame().State.IsGameOver);
        Assert.Equal(SeatState.Computer, game.StateOf(2));
        Assert.Equal(new[] { "Host", "Guest", "Computer" }, clients[1].Players);
    }

    [Fact]
    public void AGuestWhoDropsInTheLobbyCanTakeTheirSeatBack()
    {
        var clock = new FakeClock();
        var lobby = new LobbyHost(new LobbySettings("Casual", false, 2, "1", "c"), Check, clock.Func);
        var listener = new InMemoryListener();
        lobby.AddListener(listener);
        var guest = new LobbyClient(listener.Connect(), Identity("Guest"), clock.Func);
        for (int i = 0; i < 3; i++) { lobby.Poll(); guest.Poll(); }
        guest.SubmitDeck("Red-green", List(NetTable.RedGreen()));
        var token = guest.Identity.Token;
        for (int i = 0; i < 3; i++) { lobby.Poll(); guest.Poll(); }
        guest.Close();
        lobby.Poll();
        Assert.False(lobby.State.Seats[1].Connected);

        var back = new LobbyClient(listener.Connect(), Identity("Guest", token), clock.Func);
        for (int i = 0; i < 3; i++) { lobby.Poll(); back.Poll(); }
        Assert.Equal(1, back.Seat);
        Assert.True(lobby.State.Seats[1].Connected);
        Assert.Equal("Red-green", lobby.State.Seats[1].Deck); // the deck stays with the seat
    }
}
