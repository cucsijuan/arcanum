// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Diagnostics;
using System.Reflection;
using Arcanum.Engine;
using Arcanum.Engine.Players;

namespace Arcanum.Data.Tests;

/// <summary>
/// Measures one game: how long the rules take from one player's answer to the next question, and how long each answer takes.
/// ARCANUM_MATCHUP_SLOW=&lt;ms&gt;:&lt;file&gt; writes a line for each one longer than that (processor time of the thread isn't
/// known across awaits: run it on a quiet machine).
/// </summary>
internal sealed class SlowDecisions(int milliseconds, string file, string name)
{
    private static readonly object Gate = new();
    private long _since;
    public Func<Game?> Game { get; set; } = () => null;

    public static SlowDecisions? FromEnvironment(string name) =>
        Environment.GetEnvironmentVariable("ARCANUM_MATCHUP_SLOW")?.Split(':', 2) is [var ms, var path] ? new SlowDecisions(int.Parse(ms), path, name) : null;

    public IPlayerController Watch(IPlayerController inner)
    {
        var proxy = DispatchProxy.Create<IPlayerController, Proxy>();
        ((Proxy)(object)proxy).Set(inner, this);
        return proxy;
    }

    private void Note(string what, TimeSpan took)
    {
        if (took.TotalMilliseconds < milliseconds) return;
        var state = Game()?.State;
        lock (Gate)
            File.AppendAllText(file, $"{took.TotalMilliseconds:0} ms {what} | {name} T{state?.TurnNumber} {state?.Step} P{state?.PriorityPlayer?.Value} | "
                + $"permanents {string.Join('/', state?.Players.Select(p => state.PermanentsControlledBy(p.Id).Count()) ?? Array.Empty<int>())} stack {state?.Stack.Count} hand {string.Join(", ", state is null || state.PriorityPlayer is not { } who ? Array.Empty<string>() : state.GetPlayer(who).Hand.Select(c => state.GetCard(c).Name))}\n");
    }

    public class Proxy : DispatchProxy
    {
        private IPlayerController _inner = null!;
        private SlowDecisions _watch = null!;

        internal void Set(IPlayerController inner, SlowDecisions watch) => (_inner, _watch) = (inner, watch);

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (_watch._since != 0) _watch.Note($"rules before {method!.Name}", Stopwatch.GetElapsedTime(_watch._since));
            long start = Stopwatch.GetTimestamp();
            var answer = method!.Invoke(_inner, args); // the bot answers at once: its task is already complete
            _watch.Note($"answer to {method.Name}", Stopwatch.GetElapsedTime(start));
            _watch._since = Stopwatch.GetTimestamp();
            return answer;
        }
    }
}
