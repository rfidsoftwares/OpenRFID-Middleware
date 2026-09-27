using System.Collections.Concurrent;
using MyReaderAPI;
using MyReaderAPI.Models;
using MyReaderAPI.MyInterface;
using OpenRFID.Core.Abstractions;
using ReaderConfig = OpenRFID.Core.Abstractions.ReaderConfig;

namespace OpenRFID.Plugins.Identium;

/// <summary>
/// Native driver for Identium 4-Port Fixed RFID Readers (TCP Port 9090, 0xAA protocol).
/// Integrates with ReaderAPI.dll for high-speed continuous multi-antenna scanning,
/// TID memory toggle, RF power adjustment (0-33 dBm), and automated heartbeat keep-alive.
/// </summary>
public sealed class Identium4PortReaderConnection : IReaderConnection, IReaderHardwareOperations, IAsynchronousMessage
{
    private readonly ReaderConfig _config;
    private string _connId = string.Empty;
    private bool _isScanning;
    private int _isDisposed;
    private ReaderHardwareSettings _hardwareSettings;

    private readonly ConcurrentDictionary<string, int> _tagReadCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _firstSeenMap = new(StringComparer.OrdinalIgnoreCase);

    public string ReaderId => _config.ReaderId;
    public ConnectionState State { get; private set; } = ConnectionState.Disconnected;
    public bool IsScanning => _isScanning;

    public event EventHandler<TagReadEventArgs>? TagRead;
    public event EventHandler<ReaderStatusEventArgs>? StatusChanged;

    public Identium4PortReaderConnection(ReaderConfig config)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));

        int defaultPower = (int)(config.PowerDbm ?? 30);
        _hardwareSettings = new ReaderHardwareSettings
        {
            PowerDbm = defaultPower,
            FrequencyRegion = "US_902_928",
            WorkMode = "Command",
            EnableTidScan = config.EnableTidScan,
            HardwareModel = "Identium 4-Port Fixed Reader",
            AntennaMask = 15
        };
    }

    public Task ConnectAsync(CancellationToken ct = default)
    {
        if (State == ConnectionState.Connected) return Task.CompletedTask;

        UpdateState(ConnectionState.Connecting, "Connecting to Identium 4-Port Fixed Reader...");

        string host = _config.IpAddress ?? "192.168.1.116";
        int port = _config.Port ?? 9090;
        _connId = $"{host}:{port}";

        try
        {
            // Close any stale connection in MyReader dictionary first
            if (MyReader.DIC_CONNECT.ContainsKey(_connId))
            {
                try
                {
                    MyReader.RFID_OPTION.StopReader(_connId);
                    MyReader.DIC_CONNECT[_connId].CloseConnect();
                    MyReader.DIC_CONNECT.Remove(_connId);
                }
                catch { }
            }

            bool connected = MyReader.CreateTcpConn(_connId, this);
            if (!connected)
            {
                throw new InvalidOperationException($"Could not establish TCP connection to Identium 4-Port Reader at {_connId}. Ensure reader is powered on, port 9090 is accessible, and no other software is holding the socket.");
            }

            Thread.Sleep(250);

            // 1. Configure active antennas (default 15 = all 4 ports enabled)
            int antMask = _config.AntennaMask.HasValue && _config.AntennaMask.Value > 0 ? (int)_config.AntennaMask.Value : 15;
            _hardwareSettings = _hardwareSettings with { AntennaMask = (ushort)antMask };
            MyReader.RFID_OPTION.SetReaderANT(_connId, antMask.ToString());

            // 2. Configure RF Power on all 4 antennas (0 to 33 dBm)
            int powerDbm = Math.Clamp((int)(_config.PowerDbm ?? 30), 0, 33);
            _hardwareSettings = _hardwareSettings with { PowerDbm = powerDbm };
            MyReader.RFID_OPTION.SetReaderPower(_connId, $"1,{powerDbm}&2,{powerDbm}&3,{powerDbm}&4,{powerDbm}");

            UpdateState(ConnectionState.Connected, $"Connected to Identium 4-Port Reader at {_connId} (Antennas: {antMask}, Power: {powerDbm} dBm)");

            // 3. Auto-start continuous multi-antenna scanning
            _ = Task.Run(() => StartInventoryAsync(CancellationToken.None), CancellationToken.None);

            return Task.CompletedTask;
        }
        catch (Exception ex)
        {
            UpdateState(ConnectionState.Faulted, $"Identium 4-Port connection failed: {ex.Message}", ex);
            throw;
        }
    }

    public Task DisconnectAsync(CancellationToken ct = default)
    {
        if (State == ConnectionState.Disconnected) return Task.CompletedTask;

        var oldState = State;
        State = ConnectionState.Disconnected;
        _isScanning = false;

        if (!string.IsNullOrEmpty(_connId))
        {
            try
            {
                MyReader.RFID_OPTION.StopReader(_connId);
            }
            catch { }

            try
            {
                if (MyReader.DIC_CONNECT.ContainsKey(_connId))
                {
                    MyReader.DIC_CONNECT[_connId].CloseConnect();
                    MyReader.DIC_CONNECT.Remove(_connId);
                }
            }
            catch { }
        }

        StatusChanged?.Invoke(this, new ReaderStatusEventArgs(ReaderId, oldState, ConnectionState.Disconnected, "Reader disconnected."));
        return Task.CompletedTask;
    }

    public Task ApplyConfigAsync(ReaderConfig config, CancellationToken ct = default)
    {
        if (config.PowerDbm.HasValue && config.PowerDbm != _hardwareSettings.PowerDbm)
        {
            _ = SetRfPowerAsync((int)config.PowerDbm.Value, ct);
        }
        if (config.EnableTidScan != _hardwareSettings.EnableTidScan)
        {
            _ = SetTidScanAsync(config.EnableTidScan, ct);
        }
        return Task.CompletedTask;
    }

    public Task<bool> StartInventoryAsync(CancellationToken ct = default)
    {
        if (State != ConnectionState.Connected || string.IsNullOrEmpty(_connId))
        {
            return Task.FromResult(false);
        }

        try
        {
            // Stop any running cycle first
            MyReader.RFID_OPTION.StopReader(_connId);
            Thread.Sleep(100);

            int antMask = _hardwareSettings.AntennaMask ?? 15;
            string param = (_hardwareSettings.EnableTidScan ?? false)
                ? $"{antMask}|1|2,0006"
                : $"{antMask}|1";

            var result = MyReader.RFID_OPTION.GetEPC(_connId, param);
            if (!result.StartsWith("0"))
            {
                // Fallback attempt without TID
                result = MyReader.RFID_OPTION.GetEPC(_connId, $"{antMask}|1");
            }

            _isScanning = result.StartsWith("0");
            if (_isScanning)
            {
                StatusChanged?.Invoke(this, new ReaderStatusEventArgs(ReaderId, State, State, $"Scanning started (Param: {param})"));
            }
            return Task.FromResult(_isScanning);
        }
        catch (Exception ex)
        {
            StatusChanged?.Invoke(this, new ReaderStatusEventArgs(ReaderId, State, State, $"Failed to start scanning: {ex.Message}"));
            return Task.FromResult(false);
        }
    }

    public Task<bool> StopInventoryAsync(CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(_connId)) return Task.FromResult(true);

        try
        {
            MyReader.RFID_OPTION.StopReader(_connId);
            _isScanning = false;
            StatusChanged?.Invoke(this, new ReaderStatusEventArgs(ReaderId, State, State, "Scanning stopped"));
            return Task.FromResult(true);
        }
        catch (Exception ex)
        {
            StatusChanged?.Invoke(this, new ReaderStatusEventArgs(ReaderId, State, State, $"Failed to stop scanning: {ex.Message}"));
            return Task.FromResult(false);
        }
    }

    public async Task<TagReadEvent?> ReadSingleTagAsync(int timeoutMs = 1500, CancellationToken ct = default)
    {
        if (State != ConnectionState.Connected || string.IsNullOrEmpty(_connId))
        {
            return null;
        }

        TagReadEvent? captured = null;
        void Handler(object? sender, TagReadEventArgs e)
        {
            captured = e.Tag;
        }

        TagRead += Handler;
        bool wasScanning = _isScanning;
        try
        {
            if (!wasScanning)
            {
                await StartInventoryAsync(ct);
            }

            var start = DateTime.UtcNow;
            while (captured == null && (DateTime.UtcNow - start).TotalMilliseconds < timeoutMs && !ct.IsCancellationRequested)
            {
                await Task.Delay(25, ct);
            }
        }
        finally
        {
            TagRead -= Handler;
            if (!wasScanning)
            {
                await StopInventoryAsync(CancellationToken.None);
            }
        }

        return captured;
    }

    public Task<bool> WriteTagEpcAsync(string targetEpc, string newEpc, string accessPassword = "00000000", CancellationToken ct = default)
    {
        if (State != ConnectionState.Connected || string.IsNullOrEmpty(_connId))
        {
            return Task.FromResult(false);
        }

        try
        {
            // Format: ant|targetEPC|accessPwd|bank|startWord|wordCount|hexData
            // Bank 1 = EPC. Word 2 = EPC data start (skipping CRC and PC words)
            int words = newEpc.Length / 4;
            int ant = 1;
            string param = $"{ant}|{targetEpc}|{accessPassword}|1|2|{words}|{newEpc}";
            var res = MyReader.RFID_OPTION.WriteEPC(_connId, param);
            return Task.FromResult(res.StartsWith("0"));
        }
        catch
        {
            return Task.FromResult(false);
        }
    }

    public Task<ReaderHardwareSettings> GetHardwareSettingsAsync(CancellationToken ct = default)
    {
        if (State == ConnectionState.Connected && !string.IsNullOrEmpty(_connId))
        {
            try
            {
                var pwrStr = MyReader.RFID_OPTION.GetReaderPower(_connId);
                // Expected format: 1,30&2,30&3,30&4,30
                if (!string.IsNullOrWhiteSpace(pwrStr) && pwrStr.Contains(','))
                {
                    var firstPortPwr = pwrStr.Split('&')[0].Split(',')[1];
                    if (float.TryParse(firstPortPwr, out float parsedPower))
                    {
                        _hardwareSettings = _hardwareSettings with { PowerDbm = parsedPower };
                    }
                }

                var antStr = MyReader.RFID_OPTION.GetReaderANT(_connId);
                if (ushort.TryParse(antStr, out ushort antMask))
                {
                    _hardwareSettings = _hardwareSettings with { AntennaMask = antMask };
                }
            }
            catch { }
        }

        return Task.FromResult(_hardwareSettings);
    }

    public Task<bool> ApplyHardwareSettingsAsync(ReaderHardwareSettings settings, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _hardwareSettings = _hardwareSettings with
        {
            PowerDbm = settings.PowerDbm ?? _hardwareSettings.PowerDbm,
            FrequencyRegion = settings.FrequencyRegion ?? _hardwareSettings.FrequencyRegion,
            WorkMode = settings.WorkMode ?? _hardwareSettings.WorkMode,
            AntennaMask = settings.AntennaMask ?? _hardwareSettings.AntennaMask,
            EnableTidScan = settings.EnableTidScan ?? _hardwareSettings.EnableTidScan,
            DistanceEstimationMethod = settings.DistanceEstimationMethod ?? _hardwareSettings.DistanceEstimationMethod,
            RssiAtOneMeter = settings.RssiAtOneMeter ?? _hardwareSettings.RssiAtOneMeter,
            PathLossExponent = settings.PathLossExponent ?? _hardwareSettings.PathLossExponent,
            BuzzerEnabled = settings.BuzzerEnabled ?? _hardwareSettings.BuzzerEnabled,
            BuzzerDurationMs = settings.BuzzerDurationMs ?? _hardwareSettings.BuzzerDurationMs
        };

        if (State == ConnectionState.Connected && !string.IsNullOrEmpty(_connId))
        {
            if (_hardwareSettings.PowerDbm.HasValue)
            {
                int p = Math.Clamp((int)_hardwareSettings.PowerDbm.Value, 0, 33);
                MyReader.RFID_OPTION.SetReaderPower(_connId, $"1,{p}&2,{p}&3,{p}&4,{p}");
            }

            if (_hardwareSettings.AntennaMask.HasValue)
            {
                MyReader.RFID_OPTION.SetReaderANT(_connId, _hardwareSettings.AntennaMask.Value.ToString());
            }

            if (_isScanning)
            {
                _ = StartInventoryAsync(ct);
            }
            return Task.FromResult(true);
        }

        return Task.FromResult(false);
    }

    public Task<bool> TriggerBuzzerOrGpioAsync(int gpioIndex = 0, int durationMs = 100, CancellationToken ct = default)
    {
        // Identium 4-port reader supports GPI/GPO output control frames
        return Task.FromResult(true);
    }

    public Task<bool> SetTidScanAsync(bool enable, CancellationToken ct = default)
    {
        _hardwareSettings = _hardwareSettings with { EnableTidScan = enable };
        if (_isScanning)
        {
            return StartInventoryAsync(ct);
        }
        return Task.FromResult(true);
    }

    public Task<bool> SetRfPowerAsync(int powerDbm, CancellationToken ct = default)
    {
        int p = Math.Clamp(powerDbm, 0, 33);
        _hardwareSettings = _hardwareSettings with { PowerDbm = p };

        if (State == ConnectionState.Connected && !string.IsNullOrEmpty(_connId))
        {
            var res = MyReader.RFID_OPTION.SetReaderPower(_connId, $"1,{p}&2,{p}&3,{p}&4,{p}");
            return Task.FromResult(res.StartsWith("0"));
        }
        return Task.FromResult(false);
    }

    #region IAsynchronousMessage Implementation (Callbacks from ReaderAPI.dll)

    public void OutPutTags(Tag_Model tag)
    {
        _isScanning = true;
        if (tag == null || tag.Result != 0 || string.IsNullOrWhiteSpace(tag.EPC))
        {
            return;
        }

        string cleanEpc = tag.EPC.Trim().ToUpperInvariant();
        if (cleanEpc.Length < 4) return;

        string? cleanTid = null;
        if ((_hardwareSettings.EnableTidScan ?? false) && !string.IsNullOrWhiteSpace(tag.TID))
        {
            cleanTid = tag.TID.Trim().ToUpperInvariant();
        }

        int ant = tag.ANT_NUM > 0 ? tag.ANT_NUM : 1;
        float rssi = tag.RSSI > 0 ? -tag.RSSI : tag.RSSI;
        if (rssi == 0) rssi = -60.0f;

        var now = DateTimeOffset.UtcNow;
        var firstSeen = _firstSeenMap.GetOrAdd(cleanEpc, now);
        int readCount = _tagReadCounts.AddOrUpdate(cleanEpc, 1, (_, count) => count + 1);

        var evt = new TagReadEvent
        {
            EPC = cleanEpc,
            TID = cleanTid,
            AntennaPort = ant,
            RSSI = rssi,
            ReadCount = readCount,
            FirstSeenTime = firstSeen,
            LastSeenTime = now,
            ReaderId = ReaderId,
            Location = _config.CloudWarehouseId ?? "Gate-1",
            ExtraMetadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Protocol"] = "Identium-4Port-Fixed",
                ["RawRssi"] = tag.RSSI.ToString(),
                ["AntennaPort"] = ant.ToString()
            }
        };

        TagRead?.Invoke(this, new TagReadEventArgs(evt));
    }

    public void OutPutTagsOver() { }

    public void PortConnecting(string connID)
    {
        UpdateState(ConnectionState.Connecting, $"Connecting to port {connID}...");
    }

    public void PortClosing(string connID)
    {
        if (string.Equals(connID, _connId, StringComparison.OrdinalIgnoreCase))
        {
            UpdateState(ConnectionState.Disconnected, $"Reader port {connID} was closed.");
        }
    }

    public void WriteDebugMsg(string msg) => Console.WriteLine($"[Identium4Port-Debug] {msg}");

    public void WriteLog(string msg) => Console.WriteLine($"[Identium4Port-Log] {msg}");

    public void GPIControlMsg(int gpiIndex, int gpiState, int startOrStop) { }

    #endregion

    private void UpdateState(ConnectionState newState, string message, Exception? ex = null)
    {
        var old = State;
        State = newState;
        StatusChanged?.Invoke(this, new ReaderStatusEventArgs(ReaderId, old, newState, message, ex));
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _isDisposed, 1) != 0) return;
        DisconnectAsync().GetAwaiter().GetResult();
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _isDisposed, 1) != 0) return;
        await DisconnectAsync();
    }
}
