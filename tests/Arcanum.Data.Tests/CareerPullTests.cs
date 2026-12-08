// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;
using Arcanum.Data.Career;

namespace Arcanum.Data.Tests;

public partial class CareerTests
{
    private static readonly byte[] PullKey = CareerSave.DefaultKey;

    /// <summary>A longer career: the played journal and a few more days of dailies.</summary>
    private static List<CareerAction> LongJournal(int days)
    {
        var journal = PlayedJournal();
        for (int day = 1; day <= days; day++)
        {
            journal.Add(new StartDaily(T0.AddDays(day), "cash"));
            journal.Add(new FinishMatch(T0.AddDays(day).AddMinutes(20), day % 2 == 0));
        }
        return journal;
    }

    private static CareerSave SaveOf(IReadOnlyList<CareerAction> journal, CareerSeal? seal = null) =>
        new() { Content = Content, Journal = journal.ToList(), State = CareerRules.Replay(journal, World()), Seal = seal };

    private static CareerBundle BundleOf(CareerSave save, DateTime saved, params (string Path, string Text)[] files)
    {
        var bundle = new CareerBundle { SavedUtc = saved };
        bundle.Files[CareerBundle.SaveName] = save.Write(PullKey);
        foreach (var (path, text) in files) bundle.Files[path] = Encoding.UTF8.GetBytes(text);
        return bundle;
    }

    private static CareerPullRequest PullOf(CareerSave? save, params (string Path, string Text)[] files) =>
        new(save?.Journal.Count ?? 0, CareerPull.Marks(save?.Journal ?? new List<CareerAction>()),
            files.ToDictionary(f => f.Path, f => CareerPull.FileHash(Encoding.UTF8.GetBytes(f.Text))), save is null);

    [Fact]
    public void ADeviceBehindTheCloudGetsOnlyTheActionsItLacksAndPlaysThem()
    {
        var full = LongJournal(6);
        var seal = CareerSeals.Sign("player", 10, CareerSeals.Hash(full, 10), "t1", SealKey);
        var cloud = SaveOf(full, seal);
        var device = SaveOf(full.Take(8).ToList());

        var answer = CareerPull.Answer(BundleOf(cloud, T0.AddDays(7), ("decks/Burn.txt", "new")), PullOf(device, ("decks/Burn.txt", "old"), ("decks/Gone.txt", "x")), PullKey);
        Assert.Equal(CareerPullStatus.Behind, answer.Status);
        Assert.Equal(8, answer.From);
        Assert.Equal(full.Count - 8, answer.Actions!.Count);
        Assert.Null(answer.State);
        Assert.Equal("new", Encoding.UTF8.GetString(answer.Files!["decks/Burn.txt"]!));
        Assert.Null(answer.Files["decks/Gone.txt"]);
        Assert.Equal(2, answer.Files.Count);

        var merged = CareerPull.Merge(device, answer, World(), SealKeys)!;
        Assert.Equal(CareerSeals.Hash(full, full.Count), CareerSeals.Hash(merged.Journal, merged.Journal.Count));
        Assert.Equal(CareerPull.StateHash(cloud.State), CareerPull.StateHash(merged.State));
        Assert.Equal(cloud.State.Cash, merged.State.Cash);
        Assert.Equal(seal, merged.Seal);
    }

    [Fact]
    public void AStateThatDoesntComeOutTheSameAsksForTheCloudsState()
    {
        var full = LongJournal(4);
        var cloud = SaveOf(full);
        cloud.State.Cash += 7; // the other device's rules gave something else
        var device = SaveOf(full.Take(6).ToList());
        var bundle = BundleOf(cloud, T0.AddDays(5));

        Assert.Null(CareerPull.Merge(device, CareerPull.Answer(bundle, PullOf(device), PullKey), World()));
        var withState = CareerPull.Answer(bundle, PullOf(device) with { WithState = true }, PullKey);
        var merged = CareerPull.Merge(device, withState, World())!;
        Assert.Equal(cloud.State.Cash, merged.State.Cash);
        Assert.Equal(full.Count, merged.Journal.Count);
    }

    [Fact]
    public void CareersThatWentApartMeetAtAMarkAndTakeTheCloudsWithItsState()
    {
        var shared = LongJournal(3);
        var cloud = SaveOf(shared.Concat(new CareerAction[] { new StartDaily(T0.AddDays(10), "cash"), new FinishMatch(T0.AddDays(10).AddMinutes(9), true) }).ToList());
        var device = SaveOf(shared.Concat(new CareerAction[] { new StartDaily(T0.AddDays(9), "booster"), new FinishMatch(T0.AddDays(9).AddMinutes(9), false) }).ToList());
        var bundle = BundleOf(cloud, T0.AddDays(11));

        var answer = CareerPull.Answer(bundle, PullOf(device), PullKey);
        Assert.Equal(CareerPullStatus.Apart, answer.Status);
        Assert.True(answer.From <= shared.Count);
        Assert.Equal(cloud.Journal.Count, answer.Count);
        Assert.Null(CareerPull.Merge(device, answer, World())); // this device's state is past where they meet

        var merged = CareerPull.Merge(device, CareerPull.Answer(bundle, PullOf(device) with { WithState = true }, PullKey), World())!;
        Assert.Equal(CareerSeals.Hash(cloud.Journal, cloud.Journal.Count), CareerSeals.Hash(merged.Journal, merged.Journal.Count));
        Assert.Equal(CareerPull.StateHash(cloud.State), CareerPull.StateHash(merged.State));
    }

    [Fact]
    public void ADeviceAheadOrTheSameHasNothingToTake()
    {
        var full = LongJournal(3);
        var cloud = BundleOf(SaveOf(full.Take(7).ToList()), T0.AddDays(4), ("decks/A.txt", "a"));
        // Ahead between two of the device's marks: the service can't tell it from apart, the device can.
        var ahead = SaveOf(full);
        var answer = CareerPull.Answer(cloud, PullOf(ahead, ("decks/A.txt", "a")), PullKey);
        Assert.Equal(CareerPullStatus.Ahead, CareerPull.StatusFor(ahead.Journal, answer));
        var atMark = SaveOf(full.Take(8).ToList()); // 7 is one of its marks
        Assert.Equal(CareerPullStatus.Ahead, CareerPull.Answer(cloud, PullOf(atMark, ("decks/A.txt", "a")), PullKey).Status);
        Assert.Equal(CareerPullStatus.Same, CareerPull.Answer(cloud, PullOf(SaveOf(full.Take(7).ToList()), ("decks/A.txt", "a")), PullKey).Status);
        // The same journal with a deck changed elsewhere: the deck comes.
        var deck = CareerPull.Answer(cloud, PullOf(SaveOf(full.Take(7).ToList()), ("decks/A.txt", "b")), PullKey);
        Assert.Equal(CareerPullStatus.Behind, deck.Status);
        Assert.Empty(deck.Actions!);
        Assert.Equal("a", Encoding.UTF8.GetString(deck.Files!["decks/A.txt"]!));
    }

    [Fact]
    public void ADeviceWithoutACareerGetsTheWholeOneWithItsState()
    {
        var full = LongJournal(2);
        var cloud = SaveOf(full);
        var answer = CareerPull.Answer(BundleOf(cloud, T0.AddDays(3)), PullOf(null), PullKey);
        Assert.Equal(CareerPullStatus.Behind, answer.Status);
        Assert.NotNull(answer.State);
        var merged = CareerPull.Merge(new CareerSave(), answer, World())!;
        Assert.Equal(full.Count, merged.Journal.Count);
        Assert.Equal(CareerPull.StateHash(cloud.State), CareerPull.StateHash(merged.State));
    }

    [Fact]
    public void NoCloudCareerOrAnEndedOneIsSaid()
    {
        var device = SaveOf(PlayedJournal());
        Assert.Equal(CareerPullStatus.NoCareer, CareerPull.Answer(null, PullOf(device), PullKey).Status);
        Assert.Equal(CareerPullStatus.Ended, CareerPull.Answer(new CareerBundle { SavedUtc = T0 }, PullOf(device), PullKey).Status);
        // Another career altogether shares only the start: the player may take it.
        var other = SaveOf(new List<CareerAction> { new StartCareer(T0, 7, "starter") });
        var apart = CareerPull.Answer(BundleOf(other, T0), PullOf(device), PullKey);
        Assert.Equal(CareerPullStatus.Apart, apart.Status);
        Assert.Equal(0, apart.From);
    }

    [Fact]
    public void APullTravelsSignedThroughTheRelay()
    {
        var key = CareerRelay.NewKey();
        var device = SaveOf(PlayedJournal());
        var bytes = CareerRelay.Request(key, PullOf(device));
        Assert.Equal(key.Id, CareerRelay.KeyIdOf(bytes));
        Assert.Equal(CareerRelay.PullOp, CareerRelay.OpOf(bytes));
        Assert.Null(CareerRelay.Open(key.KeyBytes(), bytes)); // not a sync
        var request = CareerRelay.OpenPull(key.KeyBytes(), bytes)!;
        Assert.Equal(device.Journal.Count, request.Count);
        Assert.Null(CareerRelay.OpenPull(CareerRelay.NewKey().KeyBytes(), bytes));

        var answer = CareerPull.Answer(BundleOf(SaveOf(LongJournal(1)), T0.AddDays(2)), request, PullKey);
        var signed = CareerRelay.Answer(key.KeyBytes(), bytes, answer);
        var read = CareerRelay.ReadPullAnswer(key, bytes, signed)!;
        Assert.Equal(CareerPullStatus.Behind, read.Status);
        Assert.Equal(2, read.Actions!.Count);
        Assert.Null(CareerRelay.ReadPullAnswer(CareerRelay.NewKey(), bytes, signed));
    }
}
