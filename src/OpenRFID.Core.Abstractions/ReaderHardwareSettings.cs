namespace OpenRFID.Core.Abstractions;

/// <summary>
/// Detailed hardware parameters for an RFID Reader (RF power, frequency area, buzzer, work mode, etc.)
/// </summary>
public sealed record ReaderHardwareSettings
{
    public float? PowerDbm { get; init; } = 30f;
    public string? FrequencyRegion { get; init; } = "US_902_928";
    public string? WorkMode { get; init; } = "Command";
    public string? OutputMode { get; init; } = "RS232";
    public bool? BuzzerEnabled { get; init; } = true;
    public int? BuzzerDurationMs { get; init; } = 50;
    public int? ReadIntervalMs { get; init; } = 100;
    public int? HardwareDedupIntervalSec { get; init; } = 1;
    public ushort? AntennaMask { get; init; } = 15;
    public string? DeviceId { get; init; }
    public ushort? Address { get; init; } = 65535;
    public string? FirmwareVersion { get; init; }
    public string? HardwareModel { get; init; }
    public bool? EnableTidScan { get; init; }
    public string? DistanceEstimationMethod { get; init; } = "RssiPathLoss";
    public float? RssiAtOneMeter { get; init; } = -50.0f;
    public float? PathLossExponent { get; init; } = 2.5f;
}
