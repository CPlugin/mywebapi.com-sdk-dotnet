using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CPlugin.SaaSWebApi.Client;

// * The v2 hubs send enum values by name; servers released before that sent numbers. These converters read
//   both, case-insensitively, so the SDK works on either side of the server change. A value it does not know
//   never throws (that would end the stream): a number is kept as it came, a name it cannot map becomes -1
//   (UnknownValue), and a null becomes 0.

internal static class HubEnum
{
    /// <summary>What an unrecognised name is read as.</summary>
    internal const int UnknownValue = -1;

    internal static int Read(ref Utf8JsonReader reader)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Number:
                return reader.TryGetInt32(out var n) ? n : UnknownValue;
            case JsonTokenType.String:
                return UnknownValue; // * resolved by the generic caller, which knows the enum
            default:
                return 0;
        }
    }
}

/// <summary>Reads an enum from its number or its name (any case). Unknown values are kept, not rejected.</summary>
internal sealed class TolerantEnumConverter<TEnum> : JsonConverter<TEnum> where TEnum : struct, Enum
{
    public override TEnum Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        (TEnum)Enum.ToObject(typeof(TEnum), TolerantInt32Converter<TEnum>.ReadValue(ref reader));

    public override void Write(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}

/// <summary>Reads an <see cref="int"/> field that carries an enum: the number as sent, or the name mapped
/// to its number (any case). The field keeps its type; the enum only names the values.</summary>
internal sealed class TolerantInt32Converter<TEnum> : JsonConverter<int> where TEnum : struct, Enum
{
    internal static int ReadValue(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.String) return HubEnum.Read(ref reader);

        var text = reader.GetString();
        if (Enum.TryParse<TEnum>(text, ignoreCase: true, out var parsed) && Enum.IsDefined(typeof(TEnum), parsed))
            return Convert.ToInt32(parsed);
        return int.TryParse(text, out var n) ? n : HubEnum.UnknownValue;
    }

    public override int Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        ReadValue(ref reader);

    public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value);
}
