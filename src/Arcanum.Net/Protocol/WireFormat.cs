// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Arcanum.Net.Protocol;

/// <summary>
/// JSON encoding of <see cref="NetMessage"/>s. What the game being played says inside them is written and read by the
/// game (<see cref="Games.Online.IGameCodec"/>).
/// </summary>
public static class WireFormat
{
    /// <summary>Bumped whenever messages change in a way older versions can't read.</summary>
    public const int ProtocolVersion = 2;

    private static readonly JsonSerializerOptions Options = new()
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { SkipComputed } },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string Write(NetMessage message) => JsonSerializer.Serialize(message, Options);

    /// <exception cref="JsonException">Malformed message.</exception>
    public static NetMessage Read(string json) =>
        JsonSerializer.Deserialize<NetMessage>(json, Options) ?? throw new JsonException("Empty message.");

    /// <summary>Leaves out properties computed from others (no setter), and delegates, which can't be sent.</summary>
    private static void SkipComputed(JsonTypeInfo info)
    {
        if (info.Kind != JsonTypeInfoKind.Object) return;
        for (int i = info.Properties.Count - 1; i >= 0; i--)
        {
            var p = info.Properties[i];
            bool ctorParam = info.Type.GetConstructors().Any(c =>
                c.GetParameters().Any(a => string.Equals(a.Name, p.Name, StringComparison.OrdinalIgnoreCase)));
            if ((p.Set is null && !ctorParam) || typeof(Delegate).IsAssignableFrom(p.PropertyType)) info.Properties.RemoveAt(i);
            else p.IsRequired = false; // nulls aren't written, so a "required" null value arrives missing
        }
    }
}
