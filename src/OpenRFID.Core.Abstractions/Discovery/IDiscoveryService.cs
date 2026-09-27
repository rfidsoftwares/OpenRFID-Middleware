namespace OpenRFID.Core.Abstractions.Discovery;

public sealed record DiscoveredUsbDevice
{
    public required string DeviceName { get; init; } // e.g. "Microchip AD-IW0A USB RFID Reader"
    public required string ConnectionType { get; init; } // "USB HID Scanner" or "Virtual COM Port"
    public string? PortOrPath { get; init; } // "COM3" or "HID\VID_04D8&PID_033F"
    public string? HardwareId { get; init; } // "VID_04D8&PID_033F"
    public string? Manufacturer { get; init; } // "Microchip Technology Inc."
    public bool IsAvailable { get; init; } = true;
    public string SuggestedProvider { get; init; } = "Identium"; // "Serial", "Identium", "Sockets"
    public IReadOnlyList<int>? SupportedBaudRates { get; init; }
}

public sealed record DiscoveredNetworkDevice
{
    public required string IpAddress { get; init; }
    public required int Port { get; init; }
    public required string SuggestedProvider { get; init; } // "Identium", "LLRP", "Sockets", "Zebra", "Impinj"
    public required string ProtocolName { get; init; }
    public long ResponseTimeMs { get; init; }
    public string? HostName { get; init; }
}

public sealed record LanScanRequest
{
    public string? Subnet { get; init; } // e.g., "192.168.1" or "192.168.0" (empty for auto-detected local subnets)
    public int StartIp { get; init; } = 1;
    public int EndIp { get; init; } = 254;
    public int TimeoutMs { get; init; } = 300;
    public List<int>? TargetPorts { get; init; }
}

public sealed record LanScanResult
{
    public required string ScannedSubnet { get; init; }
    public required int TotalProbed { get; init; }
    public required List<DiscoveredNetworkDevice> Devices { get; init; }
    public required long DurationMs { get; init; }
}

public interface IDiscoveryService
{
    /// <summary>
    /// Enumerates all connected USB devices (both Virtual COM ports and Direct USB HID/PnP RFID Readers).
    /// </summary>
    Task<IReadOnlyList<DiscoveredUsbDevice>> GetAvailableUsbDevicesAsync(CancellationToken ct = default);

    /// <summary>
    /// Scans a local network subnet for active RFID readers across standard listening ports.
    /// </summary>
    Task<LanScanResult> ScanLanAsync(LanScanRequest? request = null, CancellationToken ct = default);

    /// <summary>
    /// Probes a specific IP and port to detect if an active RFID reader is listening.
    /// </summary>
    Task<DiscoveredNetworkDevice?> ProbeEndpointAsync(string ipAddress, int port, int timeoutMs = 500, CancellationToken ct = default);

    /// <summary>
    /// Gets the detected local network IPv4 subnets for the host machine.
    /// </summary>
    IReadOnlyList<string> GetLocalSubnets();
}
