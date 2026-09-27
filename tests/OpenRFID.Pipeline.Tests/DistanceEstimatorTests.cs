using System.Globalization;
using OpenRFID.Core.Abstractions;
using OpenRFID.Core.Pipeline.Distance;
using Xunit;

namespace OpenRFID.Pipeline.Tests;

public class DistanceEstimatorTests
{
    private readonly DistanceEstimator _estimator = new();

    private TagReadEvent CreateSampleTag(string epc = "E28011700000020B00000001", float rssi = -50.0f, int ant = 1)
    {
        return new TagReadEvent
        {
            EPC = epc,
            RSSI = rssi,
            AntennaPort = ant,
            ReadCount = 1,
            ReaderId = "Reader-Test-01",
            FirstSeenTime = DateTimeOffset.UtcNow,
            LastSeenTime = DateTimeOffset.UtcNow,
            ExtraMetadata = new Dictionary<string, string>()
        };
    }

    [Fact]
    public void Estimate_DefaultRssiPathLoss_AtReferenceRssi_CalculatesOneMeter()
    {
        // Arrange: RSSI = -50 dBm, RSSI_0 = -50 dBm, n = 2.5
        var tag = CreateSampleTag(rssi: -50.0f);
        var config = new ReaderConfig
        {
            ReaderId = "Reader-Test-01",
            ProviderId = "Identium",
            DistanceEstimationMethod = "RssiPathLoss",
            RssiAtOneMeter = -50.0f,
            PathLossExponent = 2.5f
        };

        // Act
        var result = _estimator.Estimate(tag, config);

        // Assert
        Assert.NotNull(result.EstimatedDistanceM);
        Assert.Equal(1.0f, result.EstimatedDistanceM.Value, 0.05f);
        Assert.Equal("Near", result.DistanceZone);
        Assert.Equal("RssiPathLoss", result.ExtraMetadata["DistanceMethod"]);
    }

    [Fact]
    public void Estimate_StrongSignal_ClassifiesAsImmediateZone()
    {
        // Arrange: RSSI = -30 dBm (very close to antenna)
        var tag = CreateSampleTag(epc: "TAG-IMMEDIATE", rssi: -30.0f);
        var config = new ReaderConfig
        {
            ReaderId = "Reader-Test-01",
            ProviderId = "Identium",
            DistanceEstimationMethod = "RssiPathLoss",
            RssiAtOneMeter = -50.0f,
            PathLossExponent = 2.5f
        };

        // Act
        var result = _estimator.Estimate(tag, config);

        // Assert
        Assert.NotNull(result.EstimatedDistanceM);
        Assert.True(result.EstimatedDistanceM.Value < 0.5f, $"Expected distance < 0.5m, got {result.EstimatedDistanceM.Value}");
        Assert.Equal("Immediate", result.DistanceZone);
    }

    [Fact]
    public void Estimate_WeakSignal_ClassifiesAsFarZone()
    {
        // Arrange: RSSI = -75 dBm (far from antenna)
        var tag = CreateSampleTag(epc: "TAG-FAR", rssi: -75.0f);
        var config = new ReaderConfig
        {
            ReaderId = "Reader-Test-01",
            ProviderId = "Identium",
            DistanceEstimationMethod = "RssiPathLoss",
            RssiAtOneMeter = -50.0f,
            PathLossExponent = 2.5f
        };

        // Act
        var result = _estimator.Estimate(tag, config);

        // Assert
        Assert.NotNull(result.EstimatedDistanceM);
        Assert.True(result.EstimatedDistanceM.Value > 4.0f, $"Expected distance > 4.0m, got {result.EstimatedDistanceM.Value}");
        Assert.Equal("Far", result.DistanceZone);
    }

    [Fact]
    public void Estimate_DisabledOrNone_LeavesDistanceNull()
    {
        var tag = CreateSampleTag(epc: "TAG-DISABLED", rssi: -50.0f);
        var config = new ReaderConfig
        {
            ReaderId = "Reader-Test-01",
            ProviderId = "Identium",
            DistanceEstimationMethod = "None"
        };

        var result = _estimator.Estimate(tag, config);

        Assert.Null(result.EstimatedDistanceM);
        Assert.Null(result.DistanceZone);
    }

    [Fact]
    public void Estimate_MultiAntennaDifferential_TracksStrongestAntenna()
    {
        // First read on Port 1 @ -60 dBm
        var tag1 = CreateSampleTag(epc: "TAG-MULTI-ANT", rssi: -60.0f, ant: 1);
        var config = new ReaderConfig
        {
            ReaderId = "Reader-Test-01",
            ProviderId = "Identium",
            DistanceEstimationMethod = "MultiAntennaDifferential",
            RssiAtOneMeter = -50.0f,
            PathLossExponent = 2.5f
        };
        _estimator.Estimate(tag1, config);

        // Second read on Port 2 @ -45 dBm (closer to Ant 2)
        var tag2 = CreateSampleTag(epc: "TAG-MULTI-ANT", rssi: -45.0f, ant: 2);
        var result2 = _estimator.Estimate(tag2, config);

        Assert.NotNull(result2.EstimatedDistanceM);
        Assert.Contains("AntennaDifferential", result2.ExtraMetadata.Keys);
        Assert.Contains("Port 2", result2.ExtraMetadata["AntennaDifferential"]);
    }

    [Fact]
    public void Estimate_RfPhaseDifference_WithoutPhase_FallsBackGracefullyToRssi()
    {
        var tag = CreateSampleTag(epc: "TAG-PHASE-FALLBACK", rssi: -50.0f);
        var config = new ReaderConfig
        {
            ReaderId = "Reader-Test-01",
            ProviderId = "Identium",
            DistanceEstimationMethod = "RfPhaseDifference",
            RssiAtOneMeter = -50.0f,
            PathLossExponent = 2.5f
        };

        var result = _estimator.Estimate(tag, config);

        Assert.NotNull(result.EstimatedDistanceM);
        Assert.Contains("Phase Fallback", result.ExtraMetadata["DistanceMethod"]);
    }
}
