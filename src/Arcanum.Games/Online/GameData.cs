// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Arcanum.Games.Online;

/// <summary>
/// Something of a game's own (a view, an event, a question, an answer) as JSON the game writes and reads
/// (<see cref="IGameCodec"/>). The platform carries and stores it without looking inside; within a message it is plain
/// JSON, not text.
/// </summary>
[JsonConverter(typeof(Converter))]
public readonly record struct GameData(string Json)
{
    public override string ToString() => Json;

    private sealed class Converter : JsonConverter<GameData>
    {
        public override GameData Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using var document = JsonDocument.ParseValue(ref reader);
            return new GameData(document.RootElement.GetRawText());
        }

        public override void Write(Utf8JsonWriter writer, GameData value, JsonSerializerOptions options) =>
            writer.WriteRawValue(value.Json ?? "null", skipInputValidation: true);
    }
}

/// <summary>Writes and reads a game's own data.</summary>
public interface IGameCodec
{
    GameData Write<T>(T value);

    /// <exception cref="JsonException">Not a <typeparamref name="T"/>, or it names a card this player was never given.</exception>
    T? Read<T>(GameData data);
}

/// <summary>One answer given during a match, with the game's real card ids, in order: replaying them rebuilds the match exactly.</summary>
public sealed record RecordedAnswer(int Seat, GameData Value);
