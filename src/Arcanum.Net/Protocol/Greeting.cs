// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Net.Protocol;

/// <summary>What a host requires of a player's <see cref="Hello"/>.</summary>
public static class Greeting
{
    /// <summary>Why a player who greets so can't play with this host, or null.</summary>
    public static string? Refusal(Hello hello, string game, string version, string content) =>
        hello.Protocol != WireFormat.ProtocolVersion ? "This game uses a different version of the network protocol." :
        hello.Version != version ? $"Different game version (host: {version}, yours: {hello.Version})." :
        hello.Game != game ? "The host is playing a different game." :
        hello.Content != content ? "Different card content than the host: update your cards." :
        null;
}
