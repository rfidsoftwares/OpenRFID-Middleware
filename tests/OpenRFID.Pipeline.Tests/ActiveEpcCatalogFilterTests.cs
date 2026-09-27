using OpenRFID.Core.Abstractions;
using OpenRFID.Core.Pipeline.Filters;
using Xunit;

namespace OpenRFID.Pipeline.Tests;

public class ActiveEpcCatalogFilterTests
{
    private static TagReadEvent CreateTag(string epc)
    {
        return new TagReadEvent
        {
            EPC = epc,
            AntennaPort = 1,
            RSSI = -55.0f,
            FirstSeenTime = DateTimeOffset.UtcNow,
            LastSeenTime = DateTimeOffset.UtcNow,
            ReaderId = "TestReader"
        };
    }

    [Fact]
    public void Evaluate_WhenDisabled_AlwaysPasses()
    {
        var filter = new ActiveEpcCatalogFilter(isEnabled: false);
        filter.UpdateCatalog(["E28011112222333344445555"]);

        var allowedTag = CreateTag("E28011112222333344445555");
        var unlistedTag = CreateTag("E28099998888777766665555");

        Assert.True(filter.Evaluate(allowedTag).IsPassed);
        Assert.True(filter.Evaluate(unlistedTag).IsPassed);
    }

    [Fact]
    public void Evaluate_WhenEnabled_PassesActiveTag_AndDropsUnregisteredTag()
    {
        var filter = new ActiveEpcCatalogFilter(isEnabled: true);
        filter.UpdateCatalog(["E28069150000400FE0717149", "E280699500005000FEF80948"]);

        var validTag = CreateTag("E28069150000400FE0717149");
        var rogueTag = CreateTag("E28000000000000000000001");

        var validResult = filter.Evaluate(validTag);
        var rogueResult = filter.Evaluate(rogueTag);

        Assert.True(validResult.IsPassed);
        Assert.False(rogueResult.IsPassed);
        Assert.Contains("not present in the active cloud catalog", rogueResult.DroppedReason);
    }

    [Fact]
    public void Evaluate_CaseInsensitiveAndWhitespaceTrimmed()
    {
        var filter = new ActiveEpcCatalogFilter(isEnabled: true);
        filter.UpdateCatalog(["e28069150000400fe0717149"]);

        var upperTag = CreateTag("E28069150000400FE0717149");
        var spacedTag = CreateTag("  E28069150000400FE0717149  ");

        Assert.True(filter.Evaluate(upperTag).IsPassed);
        Assert.True(filter.Evaluate(spacedTag).IsPassed);
    }

    [Fact]
    public void UpdateCatalog_DynamicallyReplacesCachedEpcs()
    {
        var filter = new ActiveEpcCatalogFilter(isEnabled: true);
        filter.UpdateCatalog(["EPC_BATCH_A_1", "EPC_BATCH_A_2"]);
        Assert.Equal(2, filter.ActiveEpcCount);

        Assert.True(filter.Evaluate(CreateTag("EPC_BATCH_A_1")).IsPassed);

        // Update to Batch B
        filter.UpdateCatalog(["EPC_BATCH_B_1"]);
        Assert.Equal(1, filter.ActiveEpcCount);

        Assert.False(filter.Evaluate(CreateTag("EPC_BATCH_A_1")).IsPassed);
        Assert.True(filter.Evaluate(CreateTag("EPC_BATCH_B_1")).IsPassed);
    }
}
