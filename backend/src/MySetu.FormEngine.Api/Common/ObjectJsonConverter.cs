using System.Text.Json;
using System.Text.Json.Serialization;

namespace MySetu.FormEngine.Api.Common;

/// <summary>
/// Reads JSON into plain CLR values instead of <see cref="JsonElement"/>.
///
/// WHY THIS EXISTS — worth reading before deleting it.
///
/// An answer set arrives as <c>Dictionary&lt;string, object?&gt;</c>, because a
/// form's shape is configuration and cannot be a typed class. System.Text.Json's
/// default for a property typed <c>object</c> is to hand back a
/// <see cref="JsonElement"/> — a parser handle, not a value.
///
/// Everything downstream is written against plain CLR types, and deliberately so:
/// <c>FormEvaluator</c>, <c>FormulaEvaluator</c> and <c>RuleEvaluator</c> live in
/// Domain and Application, which carry no package dependencies at all, so they
/// cannot know what a JsonElement is. Their type switches fall through to the
/// default branch, which is "not a number" and "not a string".
///
/// The failure that causes is silent, which is the dangerous part. Nothing throws.
/// Every formula reads its inputs as zero and returns zero; every rule compares
/// against an empty string and does not fire. A risk score of 20 posts back as 0
/// and the form looks like it is working.
///
/// Registering this converter once, on the API's serializer options, fixes it for
/// every endpoint that takes answers — the evaluate endpoint and, from Phase 7,
/// every save and submit. The alternative was teaching three dependency-free
/// evaluators about a JSON library, which is the wrong direction for the
/// dependency to point.
///
/// What it produces: null, bool, string, decimal (whole numbers stay whole),
/// <c>List&lt;object?&gt;</c> and <c>Dictionary&lt;string, object?&gt;</c>. Those are
/// exactly the shapes the evaluators already understand.
/// </summary>
public sealed class ObjectJsonConverter : JsonConverter<object>
{
    public override object? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => ReadValue(ref reader);

    private static object? ReadValue(ref Utf8JsonReader reader)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Null:
                return null;

            case JsonTokenType.True:
                return true;

            case JsonTokenType.False:
                return false;

            case JsonTokenType.String:
                return reader.GetString();

            case JsonTokenType.Number:
                // decimal, never double. The engine totals money and tonnes, and
                // 0.1 + 0.2 must come to 0.3 on a form somebody signs. A number too
                // large for decimal falls back to double rather than throwing —
                // the validator will refuse it a moment later with a message that
                // names the field.
                return reader.TryGetDecimal(out decimal number) ? number : reader.GetDouble();

            case JsonTokenType.StartArray:
            {
                List<object?> items = [];

                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    items.Add(ReadValue(ref reader));
                }

                return items;
            }

            case JsonTokenType.StartObject:
            {
                Dictionary<string, object?> map = new(StringComparer.Ordinal);

                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    string key = reader.GetString()!;
                    reader.Read();
                    map[key] = ReadValue(ref reader);
                }

                return map;
            }

            default:
                throw new JsonException($"Unexpected token {reader.TokenType} in an answer value.");
        }
    }

    /// <summary>
    /// Writing is left to the default handling for the value's real type. Doing it
    /// here instead would mean re-implementing serialisation for every shape, and
    /// getting one of them subtly wrong.
    /// </summary>
    public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
        => JsonSerializer.Serialize(writer, value, value.GetType(), options);
}
