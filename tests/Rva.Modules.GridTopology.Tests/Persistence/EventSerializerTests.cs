using System.Text.Json;
using Rva.Modules.GridTopology.Contracts.Events;
using Rva.Modules.GridTopology.Persistence.Outbox;
using Rva.SharedKernel.Identifiers;
using Rva.SharedKernel.IntegrationEvents;
using Rva.SharedKernel.ReferenceCodes;
using Rva.SharedKernel.Units;

namespace Rva.Modules.GridTopology.Tests.Persistence;

/// <summary>D19: an outbox event's type, id, and payload (camelCase, ids and units as plain numbers, codes as strings).</summary>
public class EventSerializerTests
{
    private static readonly Guid EventId = Guid.Parse("019b0000-0000-7000-8000-000000000042");

    private static AssetRegistered Registered(Kilowatts? exportLimit) => new(EventId, new AssetId(42), "HOME-1",
        [new TechnologyTypeCode("bess"), new TechnologyTypeCode("solar_pv")], new InterconnectionTypeCode("btm"),
        new Kilowatts(-7.6), new Kilowatts(7.6), new KilovoltAmperes(7.6), exportLimit, "planned", "not_enrolled");

    [Fact]
    public void An_event_is_typed_by_name_and_version_with_its_own_event_id()
    {
        var (eventId, eventType, _) = EventSerializer.Describe(Registered(null));

        Assert.Equal(EventId, eventId);
        Assert.Equal("AssetRegistered.v1", eventType);
    }

    [Fact]
    public void The_payload_is_camelCase_with_plain_numbers_and_strings()
    {
        using var json = JsonDocument.Parse(EventSerializer.Describe(Registered(null)).Payload);
        var root = json.RootElement;

        Assert.Equal(EventId, root.GetProperty("eventId").GetGuid());
        Assert.Equal(42, root.GetProperty("assetId").GetInt64());
        Assert.Equal("HOME-1", root.GetProperty("assetCode").GetString());
        Assert.Equal(new[] { "bess", "solar_pv" }, root.GetProperty("technologies").EnumerateArray().Select(t => t.GetString()));
        Assert.Equal("btm", root.GetProperty("interconnectionType").GetString());
        Assert.Equal(-7.6, root.GetProperty("ratedPMinKw").GetDouble());
        Assert.Equal(7.6, root.GetProperty("ratedPMaxKw").GetDouble());
        Assert.Equal(7.6, root.GetProperty("ratedKva").GetDouble());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("exportLimitKw").ValueKind);
        Assert.Equal("planned", root.GetProperty("lifecycleState").GetString());
        Assert.Equal("not_enrolled", root.GetProperty("participationState").GetString());
    }

    [Fact]
    public void A_payload_reads_back_as_the_same_event()
    {
        var original = Registered(new Kilowatts(5));

        var read = JsonSerializer.Deserialize<AssetRegistered>(EventSerializer.Describe(original).Payload, EventSerializer.Options)!;

        Assert.Equal(original with { Technologies = [] }, read with { Technologies = [] });
        Assert.Equal(original.Technologies, read.Technologies);
    }

    [Fact]
    public void Updated_and_decommissioned_events_get_their_own_types()
    {
        var r = Registered(null);
        Assert.Equal("AssetUpdated.v1", EventSerializer.Describe(new AssetUpdated(r.EventId, r.AssetId, r.AssetCode, r.Technologies,
            r.InterconnectionType, r.RatedPMinKw, r.RatedPMaxKw, r.RatedKva, r.ExportLimitKw, "installed", "not_enrolled")).EventType);
        Assert.Equal("AssetDecommissioned.v1", EventSerializer.Describe(new AssetDecommissioned(r.EventId, r.AssetId, r.AssetCode, r.Technologies,
            r.InterconnectionType, r.RatedPMinKw, r.RatedPMaxKw, r.RatedKva, r.ExportLimitKw, "decommissioned", "not_enrolled")).EventType);
    }

    [Fact]
    public void An_event_the_module_does_not_own_is_refused() =>
        Assert.Throws<InvalidOperationException>(() => EventSerializer.Describe(new OtherEvent()));

    private sealed record OtherEvent : IIntegrationEvent;
}
