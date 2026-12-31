using System.Text.Json;
using System.Text.Json.Serialization;
using Rva.Modules.GridTopology.Contracts.Events;
using Rva.SharedKernel.Identifiers;
using Rva.SharedKernel.IntegrationEvents;
using Rva.SharedKernel.ReferenceCodes;
using Rva.SharedKernel.Units;

namespace Rva.Modules.GridTopology.Persistence.Outbox;

/// <summary>
/// The outbox form of the module's integration events (D19): the event type <c>&lt;Name&gt;.v1</c>, its
/// <c>EventId</c>, and the record as JSON with camelCase members, ids and units as plain numbers, codes as strings, and
/// a null as JSON null. Only the events listed here can be written; any other is a programming error.
/// </summary>
internal static class EventSerializer
{
    /// <summary>The version every event type has today; a breaking change adds <c>v2</c> beside it (D19).</summary>
    public const string Version = "v1";

    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Converters =
        {
            new NumberConverter<AssetId, long>(id => id.Value, value => new AssetId(value)),
            new NumberConverter<Kilowatts, double>(kw => kw.Value, value => new Kilowatts(value)),
            new NumberConverter<KilovoltAmperes, double>(kva => kva.Value, value => new KilovoltAmperes(value)),
            new NumberConverter<KilowattHours, double>(kwh => kwh.Value, value => new KilowattHours(value)),
            new CodeConverter<TechnologyTypeCode>(code => code.Value, value => new TechnologyTypeCode(value)),
            new CodeConverter<InterconnectionTypeCode>(code => code.Value, value => new InterconnectionTypeCode(value)),
        },
    };

    /// <summary>The outbox row for <paramref name="integrationEvent"/>: its event id, versioned type, and JSON payload.</summary>
    public static (Guid EventId, string EventType, string Payload) Describe(IIntegrationEvent integrationEvent)
    {
        var eventId = integrationEvent switch
        {
            AssetRegistered e => e.EventId,
            AssetUpdated e => e.EventId,
            AssetDecommissioned e => e.EventId,
            _ => throw new InvalidOperationException(
                $"{integrationEvent.GetType().Name} is not a GridTopology outbox event."),
        };
        var type = integrationEvent.GetType();
        return (eventId, $"{type.Name}.{Version}", JsonSerializer.Serialize(integrationEvent, type, Options));
    }

    /// <summary>
    /// The event an outbox row holds, read by its versioned type (<c>AssetRegistered.v1</c>, <c>AssetUpdated.v1</c>,
    /// <c>AssetDecommissioned.v1</c>) as the record <see cref="Describe"/> wrote. Throws when the type is not one this
    /// version knows (a row from a newer version) or the payload does not read as that type; the relay counts either as
    /// a failed attempt (F-10, F-11).
    /// </summary>
    public static IIntegrationEvent Deserialize(string eventType, string payload)
    {
        if (!Types.TryGetValue(eventType, out var type))
            throw new NotSupportedException($"Outbox event type '{eventType}' is not one this version reads.");

        return JsonSerializer.Deserialize(payload, type, ReadOptions) as IIntegrationEvent
            ?? throw new JsonException($"The payload of a '{eventType}' outbox row is null.");
    }

    /// <summary>
    /// <see cref="Options"/>, stricter on reading: every member of the record must be present, and a member that is not
    /// nullable must not be null, so a row that lacks a field fails as unreadable rather than reaching a consumer.
    /// </summary>
    private static readonly JsonSerializerOptions ReadOptions = new(Options)
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
    };

    /// <summary>The record type of each versioned event type the relay reads; D19 adds a <c>v2</c> entry beside its <c>v1</c>.</summary>
    private static readonly Dictionary<string, Type> Types = new[] { typeof(AssetRegistered), typeof(AssetUpdated), typeof(AssetDecommissioned) }
        .ToDictionary(type => $"{type.Name}.{Version}", StringComparer.Ordinal);

    /// <summary>A shared-kernel id or unit written as its plain number.</summary>
    private sealed class NumberConverter<T, TNumber>(Func<T, TNumber> toNumber, Func<TNumber, T> fromNumber) : JsonConverter<T>
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            fromNumber(JsonSerializer.Deserialize<TNumber>(ref reader, options)!);

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, toNumber(value), options);
    }

    /// <summary>A reference code written as its string.</summary>
    private sealed class CodeConverter<T>(Func<T, string> toText, Func<string, T> fromText) : JsonConverter<T>
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            fromText(reader.GetString() ?? throw new JsonException("A code cannot be null."));

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            writer.WriteStringValue(toText(value));
    }
}
