using OpenRFID.Core.Abstractions;

namespace OpenRFID.Plugins.Identium;

/// <summary>
/// Provider for Identium standard readers and fixed readers.
/// Intelligently selects the native 4-port fixed reader engine when port 9090 is configured.
/// </summary>
public sealed class IdentiumReaderProvider : IReaderProvider
{
    public string ProviderId => "identium";
    public string BrandName => "Identium RFID Reader (Native/API)";
    public IReadOnlyList<string> SupportedProtocols => new[] { "Identium-API", "TCP-Raw", "Identium-4Port" };

    public Task<IReaderConnection> CreateConnectionAsync(ReaderConfig config, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);

        // If port is 9090, or model specifies 4-port, use the dedicated high-performance 4-port fixed engine
        if (config.Port == 9090 ||
            string.Equals(config.ProviderId, "identium4port", StringComparison.OrdinalIgnoreCase) ||
            (config.ExtraOptions.TryGetValue("Model", out var model) && model.Contains("4Port", StringComparison.OrdinalIgnoreCase)))
        {
            return Task.FromResult<IReaderConnection>(new Identium4PortReaderConnection(config));
        }

        return Task.FromResult<IReaderConnection>(new IdentiumReaderConnection(config));
    }
}

/// <summary>
/// Dedicated provider explicitly targeting Identium 4-Port Fixed Readers (TCP Port 9090).
/// </summary>
public sealed class Identium4PortReaderProvider : IReaderProvider
{
    public string ProviderId => "identium4port";
    public string BrandName => "Identium 4-Port Fixed RFID Reader (TCP Port 9090)";
    public IReadOnlyList<string> SupportedProtocols => new[] { "Identium-4Port-Fixed", "TCP-9090" };

    public Task<IReaderConnection> CreateConnectionAsync(ReaderConfig config, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        return Task.FromResult<IReaderConnection>(new Identium4PortReaderConnection(config));
    }
}
