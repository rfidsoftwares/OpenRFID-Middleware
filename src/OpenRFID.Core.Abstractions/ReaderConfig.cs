namespace OpenRFID.Core.Abstractions;

/// <summary>
/// Configuration object for an RFID reader connection.
/// </summary>
public sealed record ReaderConfig
{
    public required string ReaderId { get; init; }
    public required string ProviderId { get; init; }
    public string? BrandName { get; init; }
    public string? IpAddress { get; init; }
    public int? Port { get; init; }
    public string? ComPort { get; init; }
    public int? BaudRate { get; init; }
    public ushort? AntennaMask { get; init; }
    public float? PowerDbm { get; init; }
    public string? FrequencyRegion { get; init; }
    public string? WorkMode { get; init; }
    public bool BuzzerEnabled { get; init; } = true;
    public int BuzzerDurationMs { get; init; } = 50;
    public int ReadIntervalMs { get; init; } = 100;
    public int HardwareDedupIntervalSec { get; init; } = 1;
    public int HealthCheckIntervalMs { get; init; } = 5000;
    public bool EnableTidScan { get; init; } = false;
    public string DistanceEstimationMethod { get; init; } = "RssiPathLoss"; // "RssiPathLoss", "MultiAntennaDifferential", "RfPhaseDifference", "SensorFusionRssiPhase", "None"
    public float RssiAtOneMeter { get; init; } = -50.0f;
    public float PathLossExponent { get; init; } = 2.5f;
    public string? CloudApiKey { get; init; } = null;
    public int CloudSyncFrequencyMs { get; init; } = 1000;
    public int CloudHeartbeatIntervalSec { get; init; } = 30;
    public string? CloudWarehouseId { get; init; } = null;
    public Dictionary<string, string> ExtraOptions { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

