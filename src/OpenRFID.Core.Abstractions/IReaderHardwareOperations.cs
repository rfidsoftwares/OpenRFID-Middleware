namespace OpenRFID.Core.Abstractions;

/// <summary>
/// Direct hardware-level operations supported by RFID readers (continuous inventory, single read, write EPC/TID, RF configuration).
/// </summary>
public interface IReaderHardwareOperations
{
    /// <summary>
    /// Indicates whether the reader is currently executing active continuous scanning/inventory.
    /// </summary>
    bool IsScanning { get; }

    /// <summary>
    /// Starts active continuous scanning / inventory of tags.
    /// </summary>
    Task<bool> StartInventoryAsync(CancellationToken ct = default);

    /// <summary>
    /// Stops continuous scanning / inventory.
    /// </summary>
    Task<bool> StopInventoryAsync(CancellationToken ct = default);

    /// <summary>
    /// Performs an instantaneous single-shot tag read in the RF field.
    /// </summary>
    Task<TagReadEvent?> ReadSingleTagAsync(int timeoutMs = 1500, CancellationToken ct = default);

    /// <summary>
    /// Writes a new EPC to a tag currently detected in the RF field.
    /// </summary>
    Task<bool> WriteTagEpcAsync(string targetEpc, string newEpc, string accessPassword = "00000000", CancellationToken ct = default);

    /// <summary>
    /// Retrieves live hardware settings from the reader (RF power, region, buzzer, etc.).
    /// </summary>
    Task<ReaderHardwareSettings> GetHardwareSettingsAsync(CancellationToken ct = default);

    /// <summary>
    /// Applies updated hardware parameters to the reader.
    /// </summary>
    Task<bool> ApplyHardwareSettingsAsync(ReaderHardwareSettings settings, CancellationToken ct = default);

    /// <summary>
    /// Triggers the reader's hardware buzzer or GPIO output line.
    /// </summary>
    Task<bool> TriggerBuzzerOrGpioAsync(int gpioIndex = 0, int durationMs = 100, CancellationToken ct = default);

    /// <summary>
    /// Enables or disables TID memory bank scanning alongside EPC inventory (default: false / OFF).
    /// </summary>
    Task<bool> SetTidScanAsync(bool enable, CancellationToken ct = default) => Task.FromResult(false);
}
