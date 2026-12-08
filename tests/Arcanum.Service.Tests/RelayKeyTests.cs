// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.CareerService;
using Arcanum.Data.Career;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Arcanum.Service.Tests;

/// <summary>The relay keys the career service gives devices that check their career through a relay.</summary>
public class RelayKeyTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "arcanum-relay-" + Guid.NewGuid().ToString("N"));

    private CareerStore Store() => new(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Career:DataDir"] = _folder }).Build());

    [Fact]
    public void AKeyNamesItsPlayerAndSignsTheirRequests()
    {
        var store = Store();
        using var db = store.Open();
        var key = store.NewRelayKey(db, "player-1");
        var (player, secret) = store.RelayKeyOf(db, key.Id)!.Value;
        Assert.Equal("player-1", player);
        var request = CareerRelay.Request(key, new CareerSyncRequest("c 1.0.0", "1.0.0", 0, "h", Array.Empty<CareerAction>()));
        Assert.Equal(key.Id, CareerRelay.KeyIdOf(request));
        Assert.NotNull(CareerRelay.Open(secret, request));
        Assert.Null(store.RelayKeyOf(db, CareerRelay.NewKey().Id));
    }

    [Fact]
    public void APlayerKeepsOnlyTheirNewestKeys()
    {
        var store = Store();
        using var db = store.Open();
        var keys = Enumerable.Range(0, CareerStore.RelayKeysPerPlayer + 2).Select(_ => { var k = store.NewRelayKey(db, "p"); Thread.Sleep(2); return k; }).ToList();
        var other = store.NewRelayKey(db, "q");
        Assert.Null(store.RelayKeyOf(db, keys[0].Id));
        Assert.Null(store.RelayKeyOf(db, keys[1].Id));
        Assert.All(keys.Skip(2), k => Assert.NotNull(store.RelayKeyOf(db, k.Id)));
        Assert.NotNull(store.RelayKeyOf(db, other.Id));
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }
}
