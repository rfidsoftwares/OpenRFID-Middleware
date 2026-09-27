using OpenRFID.Core.Abstractions;
using OpenRFID.Simulator.Profiles;

namespace OpenRFID.Simulator;

/// <summary>
/// Driver connection implementation for OpenRFID Hardware Simulator with full hardware operation support.
/// </summary>
public sealed class SimulatorReaderConnection : IReaderConnection, IReaderHardwareOperations
{
    private readonly ISimulatorProfile _profile;
    private CancellationTokenSource? _cts;
    private Task? _streamTask;
    private bool _isScanning = true;
    private ReaderHardwareSettings _hardwareSettings = new()
    {
        PowerDbm = 30f,
        FrequencyRegion = "US_902_928",
        WorkMode = "Command",
        BuzzerEnabled = true,
        BuzzerDurationMs = 50,
        ReadIntervalMs = 100,
        AntennaMask = 1,
        Address = 65535,
        HardwareModel = "Virtual UHF RFID Simulator (Gen2)",
        FirmwareVersion = "V2.10-SIM"
    };

    public string ReaderId { get; private set; }
    public ConnectionState State { get; private set; } = ConnectionState.Disconnected;
    public bool IsScanning => _isScanning;

    public event EventHandler<TagReadEventArgs>? TagRead;
    public event EventHandler<ReaderStatusEventArgs>? StatusChanged;

    public SimulatorReaderConnection(string readerId, ISimulatorProfile profile)
    {
        ReaderId = readerId ?? "Simulator-01";
        _profile = profile ?? throw new ArgumentNullException(nameof(profile));
    }

    public Task ConnectAsync(CancellationToken ct = default)
    {
        if (State == ConnectionState.Connected) return Task.CompletedTask;

        var prevState = State;
        State = ConnectionState.Connected;
        _isScanning = true;
        StatusChanged?.Invoke(this, new ReaderStatusEventArgs(ReaderId, prevState, ConnectionState.Connected, "Connected to virtual simulator."));

        _cts = new CancellationTokenSource();
        _streamTask = Task.Run(() => StreamLoopAsync(_cts.Token), ct);

        return Task.CompletedTask;
    }

    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        if (State == ConnectionState.Disconnected) return;

        var prevState = State;
        State = ConnectionState.Disconnected;
        _isScanning = false;

        if (_cts != null)
        {
            _cts.Cancel();
            if (_streamTask != null)
            {
                try
                {
                    await _streamTask;
                }
                catch (OperationCanceledException) { }
            }
            _cts.Dispose();
            _cts = null;
        }

        StatusChanged?.Invoke(this, new ReaderStatusEventArgs(ReaderId, prevState, ConnectionState.Disconnected, "Disconnected from virtual simulator."));
    }

    public Task ApplyConfigAsync(ReaderConfig config, CancellationToken ct = default)
    {
        ReaderId = config.ReaderId;
        _hardwareSettings = _hardwareSettings with
        {
            PowerDbm = config.PowerDbm ?? _hardwareSettings.PowerDbm,
            FrequencyRegion = config.FrequencyRegion ?? _hardwareSettings.FrequencyRegion,
            WorkMode = config.WorkMode ?? _hardwareSettings.WorkMode,
            BuzzerEnabled = config.BuzzerEnabled,
            BuzzerDurationMs = config.BuzzerDurationMs,
            ReadIntervalMs = config.ReadIntervalMs,
            AntennaMask = config.AntennaMask ?? _hardwareSettings.AntennaMask
        };
        return Task.CompletedTask;
    }

    public Task<bool> StartInventoryAsync(CancellationToken ct = default)
    {
        _isScanning = true;
        return Task.FromResult(true);
    }

    public Task<bool> StopInventoryAsync(CancellationToken ct = default)
    {
        _isScanning = false;
        return Task.FromResult(true);
    }

    public Task<TagReadEvent?> ReadSingleTagAsync(int timeoutMs = 1500, CancellationToken ct = default)
    {
        var tag = new TagReadEvent
        {
            EPC = $"E28011700000020B{Random.Shared.Next(1000, 9999):X4}",
            RSSI = -45.0f + (float)(Random.Shared.NextDouble() * 8 - 4),
            AntennaPort = 1,
            ReaderId = ReaderId,
            FirstSeenTime = DateTimeOffset.UtcNow,
            LastSeenTime = DateTimeOffset.UtcNow,
            Location = "Simulated Field",
            ExtraMetadata = new Dictionary<string, string> { ["Protocol"] = "EPC Class 1 Gen 2" }
        };

        TagRead?.Invoke(this, new TagReadEventArgs(tag));
        return Task.FromResult<TagReadEvent?>(tag);
    }

    public Task<bool> WriteTagEpcAsync(string targetEpc, string newEpc, string accessPassword = "00000000", CancellationToken ct = default)
    {
        var tag = new TagReadEvent
        {
            EPC = newEpc.Replace("-", "").ToUpperInvariant(),
            RSSI = -40.0f,
            AntennaPort = 1,
            ReaderId = ReaderId,
            FirstSeenTime = DateTimeOffset.UtcNow,
            LastSeenTime = DateTimeOffset.UtcNow,
            Location = "Simulated Station"
        };
        TagRead?.Invoke(this, new TagReadEventArgs(tag));
        return Task.FromResult(true);
    }

    public Task<ReaderHardwareSettings> GetHardwareSettingsAsync(CancellationToken ct = default)
    {
        return Task.FromResult(_hardwareSettings);
    }

    public Task<bool> ApplyHardwareSettingsAsync(ReaderHardwareSettings settings, CancellationToken ct = default)
    {
        _hardwareSettings = settings;
        return Task.FromResult(true);
    }

    public Task<bool> TriggerBuzzerOrGpioAsync(int gpioIndex = 0, int durationMs = 100, CancellationToken ct = default)
    {
        return Task.FromResult(true);
    }

    private async Task StreamLoopAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var tag in _profile.GenerateStreamAsync(ct))
            {
                if (State == ConnectionState.Connected && _isScanning)
                {
                    TagRead?.Invoke(this, new TagReadEventArgs(tag));
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on disconnect
        }
        catch (Exception ex)
        {
            var prevState = State;
            State = ConnectionState.Faulted;
            StatusChanged?.Invoke(this, new ReaderStatusEventArgs(ReaderId, prevState, ConnectionState.Faulted, ex.Message, ex));
        }
    }

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync();
    }
}
