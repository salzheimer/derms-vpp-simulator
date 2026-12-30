using Rva.Modules.GridTopology.Contracts.Events;
using Rva.Modules.GridTopology.Persistence.Outbox;
using Rva.SharedKernel.Identifiers;
using Rva.SharedKernel.IntegrationEvents;
using Rva.SharedKernel.ReferenceCodes;
using Rva.SharedKernel.Units;

namespace Rva.Modules.GridTopology.Tests.Persistence;

/// <summary>
/// F-03 (plan p1-s01f): every event type and version the module writes reads back from its outbox form (versioned type
/// and JSON payload) as the same record, with its <c>EventId</c>, so the relay hands consumers exactly what was written.
/// </summary>
public class EventRoundTripTests
{
    private static readonly Guid EventId = Guid.Parse("019b0000-0000-7000-8000-0000000000f3");

    public static TheoryData<string> EventTypes => new() { "AssetRegistered.v1", "AssetUpdated.v1", "AssetDecommissioned.v1" };

    [Theory]
    [MemberData(nameof(EventTypes))]
    public void F03_each_event_type_and_version_reads_back_with_its_fields_and_event_id(string eventType)
    {
        foreach (var original in new[] { Event(eventType, exportLimit: null), Event(eventType, exportLimit: new Kilowatts(4.2)) })
        {
            var (eventId, writtenType, payload) = EventSerializer.Describe(original);
            Assert.Equal(eventType, writtenType);

            var read = EventSerializer.Deserialize(writtenType, payload);

            Assert.IsType(original.GetType(), read);
            Assert.Equal(eventId, EventIdOf(read));
            AssertSameEvent(original, read);
        }
    }

    [Fact]
    public void F03_negative_power_fractional_ratings_and_several_technologies_survive_the_round_trip()
    {
        var original = new AssetUpdated(EventId, new AssetId(9_007_199_254_740_993), "V2G-ÆØ-1",
            [new TechnologyTypeCode("bess"), new TechnologyTypeCode("ev_charger"), new TechnologyTypeCode("solar_pv")],
            new InterconnectionTypeCode("ftm"), new Kilowatts(-11.5), new Kilowatts(0.125), new KilovoltAmperes(12.75), new Kilowatts(0),
            "commissioned", "suspended");

        var (_, eventType, payload) = EventSerializer.Describe(original);
        var read = Assert.IsType<AssetUpdated>(EventSerializer.Deserialize(eventType, payload));

        AssertSameEvent(original, read);
    }

    private static IIntegrationEvent Event(string eventType, Kilowatts? exportLimit)
    {
        TechnologyTypeCode[] technologies = [new("bess"), new("solar_pv")];
        var interconnection = new InterconnectionTypeCode("btm");
        return eventType switch
        {
            "AssetRegistered.v1" => new AssetRegistered(EventId, new AssetId(42), "HOME-1", technologies, interconnection,
                new Kilowatts(-7.6), new Kilowatts(7.6), new KilovoltAmperes(7.6), exportLimit, "planned", "not_enrolled"),
            "AssetUpdated.v1" => new AssetUpdated(EventId, new AssetId(42), "HOME-1", technologies, interconnection,
                new Kilowatts(-7.6), new Kilowatts(7.6), new KilovoltAmperes(7.6), exportLimit, "commissioned", "active"),
            "AssetDecommissioned.v1" => new AssetDecommissioned(EventId, new AssetId(42), "HOME-1", technologies, interconnection,
                new Kilowatts(-7.6), new Kilowatts(7.6), new KilovoltAmperes(7.6), exportLimit, "decommissioned", "opted_out"),
            _ => throw new ArgumentOutOfRangeException(nameof(eventType), eventType, null),
        };
    }

    private static Guid EventIdOf(IIntegrationEvent e) => e switch
    {
        AssetRegistered r => r.EventId,
        AssetUpdated u => u.EventId,
        AssetDecommissioned d => d.EventId,
        _ => throw new InvalidOperationException($"Not a GridTopology event: {e.GetType().Name}"),
    };

    /// <summary>Records compare their list by reference, so the technologies are compared as a sequence.</summary>
    private static void AssertSameEvent(IIntegrationEvent expected, IIntegrationEvent actual)
    {
        switch (expected, actual)
        {
            case (AssetRegistered e, AssetRegistered a):
                Assert.Equal(e with { Technologies = [] }, a with { Technologies = [] });
                Assert.Equal(e.Technologies, a.Technologies);
                break;
            case (AssetUpdated e, AssetUpdated a):
                Assert.Equal(e with { Technologies = [] }, a with { Technologies = [] });
                Assert.Equal(e.Technologies, a.Technologies);
                break;
            case (AssetDecommissioned e, AssetDecommissioned a):
                Assert.Equal(e with { Technologies = [] }, a with { Technologies = [] });
                Assert.Equal(e.Technologies, a.Technologies);
                break;
            default:
                Assert.Fail($"Expected {expected.GetType().Name}, read {actual.GetType().Name}.");
                break;
        }
    }
}
