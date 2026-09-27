using OpenRFID.Core.Abstractions;
using OpenRFID.Plugins.Identium;
using OpenRFID.Plugins.Impinj;
using OpenRFID.Plugins.LLRP;
using OpenRFID.Plugins.MQTT;
using OpenRFID.Plugins.Serial;
using OpenRFID.Plugins.Sockets;
using OpenRFID.Plugins.Zebra;
using OpenRFID.Simulator;
using OpenRFID.Simulator.Profiles;

namespace OpenRFID.Management.Api.Services;

/// <summary>
/// Universal Reader Connection Factory that automatically resolves, selects, and configures the appropriate
/// hardware connection driver based on provider ID, port numbers, hardware model, or connection type.
/// </summary>
public sealed class ReaderConnectionFactory : IReaderConnectionFactory
{
    private readonly Dictionary<string, IReaderProvider> _providers = new(StringComparer.OrdinalIgnoreCase);

    public ReaderConnectionFactory()
    {
        RegisterProvider(new IdentiumReaderProvider());
        RegisterProvider(new Identium4PortReaderProvider());
        RegisterProvider(new SocketsReaderProvider());
        RegisterProvider(new SerialReaderProvider());
        RegisterProvider(new LlrpReaderProvider());
        RegisterProvider(new ZebraReaderProvider());
        RegisterProvider(new ImpinjReaderProvider());
        RegisterProvider(new MqttReaderProvider());
    }

    public void RegisterProvider(IReaderProvider provider)
    {
        _providers[provider.ProviderId] = provider;
        foreach (var proto in provider.SupportedProtocols)
        {
            _providers[proto] = provider;
        }
    }

    public Task<IReaderConnection> CreateConnectionAsync(ReaderConfig config, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);

        // 1. Virtual Simulator Check
        if (string.Equals(config.ProviderId, "Simulator", StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult<IReaderConnection>(
                new SimulatorReaderConnection(config.ReaderId, new StaticInventoryProfile(readerId: config.ReaderId)));
        }

        // 2. Identium 4-Port Fixed Reader Intelligent Routing:
        // Automatically detected if:
        // - Port is 9090 (native port for Identium 4-port fixed readers)
        // - ProviderId is "identium4port", "identium-4port", or "identium-fixed"
        // - Model contains "4port" or "fixed"
        if (config.Port == 9090 ||
            string.Equals(config.ProviderId, "identium4port", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(config.ProviderId, "identium-4port", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(config.ProviderId, "identium-fixed", StringComparison.OrdinalIgnoreCase) ||
            (config.ExtraOptions.TryGetValue("Model", out var model) && model.Contains("4Port", StringComparison.OrdinalIgnoreCase)))
        {
            return Task.FromResult<IReaderConnection>(new Identium4PortReaderConnection(config));
        }

        // 3. Provider ID match from registry
        if (!string.IsNullOrWhiteSpace(config.ProviderId) && _providers.TryGetValue(config.ProviderId, out var matchedProvider))
        {
            return matchedProvider.CreateConnectionAsync(config, ct);
        }

        // 4. Intelligent fallback based on endpoint characteristics
        // Port 5084 -> Standard LLRP
        if (config.Port == 5084)
        {
            return _providers["llrp"].CreateConnectionAsync(config, ct);
        }

        // Serial / COM port configured
        if (!string.IsNullOrWhiteSpace(config.ComPort))
        {
            if (string.Equals(config.ProviderId, "identium", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult<IReaderConnection>(new IdentiumReaderConnection(config));
            }
            return _providers["serial"].CreateConnectionAsync(config, ct);
        }

        // Identium Handheld / Desktop USB or Port 6000 RCP reader
        if (string.Equals(config.ProviderId, "identium", StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult<IReaderConnection>(new IdentiumReaderConnection(config));
        }

        // Raw TCP socket scanner / reader
        if (!string.IsNullOrWhiteSpace(config.IpAddress) && config.Port.HasValue)
        {
            return _providers["tcp-socket"].CreateConnectionAsync(config, ct);
        }

        // Ultimate default to IdentiumReaderConnection
        return Task.FromResult<IReaderConnection>(new IdentiumReaderConnection(config));
    }
}
