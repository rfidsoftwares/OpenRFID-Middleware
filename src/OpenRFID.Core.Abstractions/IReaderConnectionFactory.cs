namespace OpenRFID.Core.Abstractions;

/// <summary>
/// Factory interface for instantiating concrete RFID reader connections based on configuration, provider ID, port, or protocol.
/// </summary>
public interface IReaderConnectionFactory
{
    Task<IReaderConnection> CreateConnectionAsync(ReaderConfig config, CancellationToken ct = default);
}
