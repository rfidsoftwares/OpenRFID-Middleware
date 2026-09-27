using Microsoft.AspNetCore.Mvc;
using OpenRFID.Core.Abstractions;
using OpenRFID.Core.Engine.Configuration;
using OpenRFID.Core.Engine.Orchestration;

namespace OpenRFID.Management.Api.Controllers;

public sealed record WriteTagRequest
{
    public string? TargetEpc { get; init; }
    public required string NewEpc { get; init; }
    public string AccessPassword { get; init; } = "00000000";
}

public sealed record BuzzerRequest
{
    public int DurationMs { get; init; } = 100;
    public int GpioIndex { get; init; } = 0;
}

public sealed record TidScanRequest
{
    public bool Enabled { get; init; } = false;
}

[ApiController]
[Route("api/v1/readers")]
[Produces("application/json")]
public class ReaderOperationsController : ControllerBase
{
    private readonly MiddlewareOrchestrator _orchestrator;
    private readonly ConfigurationService _configService;
    private readonly IReaderConnectionFactory _readerFactory;

    public ReaderOperationsController(MiddlewareOrchestrator orchestrator, ConfigurationService configService, IReaderConnectionFactory readerFactory)
    {
        _orchestrator = orchestrator;
        _configService = configService;
        _readerFactory = readerFactory;
    }

    /// <summary>
    /// Connects to a specific reader hardware unit.
    /// </summary>
    [HttpPost("{readerId}/connect")]
    public async Task<IActionResult> ConnectReader(string readerId)
    {
        var conn = _orchestrator.GetReaderConnection(readerId);
        if (conn == null)
        {
            var config = _configService.Current.Readers.FirstOrDefault(r => r.ReaderId == readerId);
            if (config != null)
            {
                conn = await _readerFactory.CreateConnectionAsync(config);
                _orchestrator.RegisterReaderConnection(conn, config);
            }
        }

        bool ok = await _orchestrator.ConnectReaderAsync(readerId);
        if (!ok)
        {
            return NotFound(new { error = $"Reader '{readerId}' not found in configuration or active instances." });
        }
        return Ok(new { message = $"Reader '{readerId}' connected successfully." });
    }

    /// <summary>
    /// Disconnects from a specific reader hardware unit.
    /// </summary>
    [HttpPost("{readerId}/disconnect")]
    public async Task<IActionResult> DisconnectReader(string readerId)
    {
        bool ok = await _orchestrator.DisconnectReaderAsync(readerId);
        if (!ok)
        {
            return NotFound(new { error = $"Reader '{readerId}' not found in active instances." });
        }
        return Ok(new { message = $"Reader '{readerId}' disconnected successfully." });
    }

    /// <summary>
    /// Disconnects and removes a reader hardware unit from middleware configuration and orchestration.
    /// </summary>
    [HttpDelete("{readerId}")]
    public async Task<IActionResult> DeleteReader(string readerId)
    {
        var currentConfig = _configService.Current;
        var readerList = new List<ReaderConfig>(currentConfig.Readers);
        int removedCount = readerList.RemoveAll(r => r.ReaderId.Equals(readerId, StringComparison.OrdinalIgnoreCase));

        if (removedCount == 0)
        {
            return NotFound(new { error = $"Reader '{readerId}' not found." });
        }

        _configService.SaveConfig(currentConfig with { Readers = readerList });
        await _orchestrator.RemoveReaderConnectionAsync(readerId);
        return Ok(new { message = $"Reader '{readerId}' removed successfully." });
    }

    /// <summary>
    /// Resets the reader hardware system.
    /// </summary>
    [HttpPost("{readerId}/reset")]
    public async Task<IActionResult> ResetReader(string readerId)
    {
        var ops = _orchestrator.GetHardwareOperations(readerId);
        if (ops != null)
        {
            await ops.StopInventoryAsync();
            await ops.TriggerBuzzerOrGpioAsync(0, 200);
        }
        return Ok(new { message = $"System reset command dispatched to reader '{readerId}'." });
    }

    /// <summary>
    /// Starts continuous tag scanning / inventory on a reader.
    /// </summary>
    [HttpPost("{readerId}/scan/start")]
    public async Task<IActionResult> StartScan(string readerId)
    {
        var ops = _orchestrator.GetHardwareOperations(readerId);
        if (ops == null)
        {
            return NotFound(new { error = $"Reader '{readerId}' is not connected or does not support hardware scanning." });
        }

        bool ok = await ops.StartInventoryAsync();
        return Ok(new { message = $"Continuous scan started on reader '{readerId}'.", isScanning = ops.IsScanning });
    }

    /// <summary>
    /// Pauses/stops continuous tag scanning / inventory on a reader.
    /// </summary>
    [HttpPost("{readerId}/scan/stop")]
    public async Task<IActionResult> StopScan(string readerId)
    {
        var ops = _orchestrator.GetHardwareOperations(readerId);
        if (ops == null)
        {
            return NotFound(new { error = $"Reader '{readerId}' is not connected or does not support hardware scanning." });
        }

        bool ok = await ops.StopInventoryAsync();
        return Ok(new { message = $"Continuous scan paused on reader '{readerId}'.", isScanning = ops.IsScanning });
    }


    /// <summary>
    /// Starts continuous scanning across all active connected readers.
    /// </summary>
    [HttpPost("scan/start-all")]
    public async Task<IActionResult> StartAllScanners()
    {
        await _orchestrator.StartAllScannersAsync();
        return Ok(new { message = "All reader scanners started." });
    }

    /// <summary>
    /// Pauses scanning across all active connected readers.
    /// </summary>
    [HttpPost("scan/stop-all")]
    public async Task<IActionResult> StopAllScanners()
    {
        await _orchestrator.StopAllScannersAsync();
        return Ok(new { message = "All reader scanners paused." });
    }

    /// <summary>
    /// Performs an instantaneous single-tag read in the reader's RF field.
    /// </summary>
    [HttpPost("{readerId}/scan/single")]
    public async Task<IActionResult> ReadSingleTag(string readerId, [FromQuery] int timeoutMs = 1500)
    {
        var ops = _orchestrator.GetHardwareOperations(readerId);
        if (ops == null)
        {
            return NotFound(new { error = $"Reader '{readerId}' is not connected or does not support single read." });
        }

        var tag = await ops.ReadSingleTagAsync(timeoutMs);
        if (tag == null)
        {
            return Ok(new { message = "No tag detected in RF field.", tag = (TagReadEvent?)null });
        }

        return Ok(new { message = "Tag read successfully.", tag });
    }

    /// <summary>
    /// Programs / writes a new EPC to an RFID tag in the RF field.
    /// </summary>
    [HttpPost("{readerId}/write")]
    public async Task<IActionResult> WriteTag(string readerId, [FromBody] WriteTagRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.NewEpc))
        {
            return BadRequest(new { error = "NewEpc cannot be empty." });
        }

        var ops = _orchestrator.GetHardwareOperations(readerId);
        if (ops == null)
        {
            return NotFound(new { error = $"Reader '{readerId}' is not connected or does not support tag writing." });
        }

        bool success = await ops.WriteTagEpcAsync(request.TargetEpc ?? "", request.NewEpc, request.AccessPassword);
        if (success)
        {
            return Ok(new { message = $"Successfully programmed tag with EPC '{request.NewEpc}'.", epc = request.NewEpc });
        }

        return StatusCode(500, new { error = "Failed to write tag in RF field. Ensure tag is within range and unlocked." });
    }

    /// <summary>
    /// Gets detailed live hardware settings from the reader (RF power, region, buzzer, etc.).
    /// </summary>
    [HttpGet("{readerId}/settings")]
    public async Task<IActionResult> GetHardwareSettings(string readerId)
    {
        var ops = _orchestrator.GetHardwareOperations(readerId);
        if (ops != null)
        {
            var liveSettings = await ops.GetHardwareSettingsAsync();
            return Ok(liveSettings);
        }

        // Fallback to configured settings in config if not active
        var config = _configService.Current.Readers.FirstOrDefault(r => r.ReaderId.Equals(readerId, StringComparison.OrdinalIgnoreCase));
        if (config == null)
        {
            return NotFound(new { error = $"Reader '{readerId}' not found." });
        }

        var fallbackSettings = new ReaderHardwareSettings
        {
            PowerDbm = config.PowerDbm ?? 30f,
            FrequencyRegion = config.FrequencyRegion ?? "US_902_928",
            WorkMode = config.WorkMode ?? "Command",
            BuzzerEnabled = config.BuzzerEnabled,
            BuzzerDurationMs = config.BuzzerDurationMs,
            ReadIntervalMs = config.ReadIntervalMs,
            HardwareDedupIntervalSec = config.HardwareDedupIntervalSec,
            AntennaMask = config.AntennaMask ?? 1,
            HardwareModel = config.BrandName ?? "RFID Reader",
            EnableTidScan = config.EnableTidScan,
            DistanceEstimationMethod = config.DistanceEstimationMethod ?? "RssiPathLoss",
            RssiAtOneMeter = config.RssiAtOneMeter,
            PathLossExponent = config.PathLossExponent
        };

        return Ok(fallbackSettings);
    }

    /// <summary>
    /// Applies updated hardware parameters (RF power, region, work mode, buzzer, TID scan) to the reader.
    /// </summary>
    [HttpPost("{readerId}/settings")]
    public async Task<IActionResult> ApplyHardwareSettings(string readerId, [FromBody] ReaderHardwareSettings settings)
    {
        // 1. Update persisted ReaderConfig
        var currentConfig = _configService.Current;
        var readerList = new List<ReaderConfig>(currentConfig.Readers);
        int idx = readerList.FindIndex(r => r.ReaderId.Equals(readerId, StringComparison.OrdinalIgnoreCase));
        if (idx != -1)
        {
            var r = readerList[idx];
            readerList[idx] = r with
            {
                PowerDbm = settings.PowerDbm ?? r.PowerDbm,
                FrequencyRegion = settings.FrequencyRegion ?? r.FrequencyRegion,
                WorkMode = settings.WorkMode ?? r.WorkMode,
                BuzzerEnabled = settings.BuzzerEnabled ?? r.BuzzerEnabled,
                BuzzerDurationMs = settings.BuzzerDurationMs ?? r.BuzzerDurationMs,
                ReadIntervalMs = settings.ReadIntervalMs ?? r.ReadIntervalMs,
                HardwareDedupIntervalSec = settings.HardwareDedupIntervalSec ?? r.HardwareDedupIntervalSec,
                AntennaMask = settings.AntennaMask ?? r.AntennaMask,
                EnableTidScan = settings.EnableTidScan ?? r.EnableTidScan,
                DistanceEstimationMethod = settings.DistanceEstimationMethod ?? r.DistanceEstimationMethod,
                RssiAtOneMeter = settings.RssiAtOneMeter ?? r.RssiAtOneMeter,
                PathLossExponent = settings.PathLossExponent ?? r.PathLossExponent
            };
            _configService.SaveConfig(currentConfig with { Readers = readerList });
        }

        // 2. Apply to live hardware
        var ops = _orchestrator.GetHardwareOperations(readerId);
        if (ops != null)
        {
            await ops.ApplyHardwareSettingsAsync(settings);
        }

        return Ok(new { message = $"Hardware settings updated for reader '{readerId}'.", settings });
    }

    /// <summary>
    /// Configures TID scan mode (Enable / Disable) for a reader. Default is OFF.
    /// </summary>
    [HttpPost("{readerId}/tid-scan")]
    public async Task<IActionResult> SetTidScan(string readerId, [FromBody] TidScanRequest request)
    {
        // 1. Update persisted ReaderConfig
        var currentConfig = _configService.Current;
        var readerList = new List<ReaderConfig>(currentConfig.Readers);
        int idx = readerList.FindIndex(r => r.ReaderId.Equals(readerId, StringComparison.OrdinalIgnoreCase));
        if (idx != -1)
        {
            var r = readerList[idx];
            readerList[idx] = r with { EnableTidScan = request.Enabled };
            _configService.SaveConfig(currentConfig with { Readers = readerList });
        }

        // 2. Apply to live hardware
        var ops = _orchestrator.GetHardwareOperations(readerId);
        if (ops != null)
        {
            await ops.SetTidScanAsync(request.Enabled);
        }

        return Ok(new
        {
            message = $"TID scan mode set to {(request.Enabled ? "ENABLED (ON)" : "DISABLED (OFF)")} for reader '{readerId}'.",
            readerId,
            enabled = request.Enabled
        });
    }

    /// <summary>
    /// Triggers reader hardware buzzer / beep pulse.
    /// </summary>
    [HttpPost("{readerId}/buzzer")]
    public async Task<IActionResult> TriggerBuzzer(string readerId, [FromBody] BuzzerRequest? request)
    {
        request ??= new BuzzerRequest();
        var ops = _orchestrator.GetHardwareOperations(readerId);
        if (ops == null)
        {
            return NotFound(new { error = $"Reader '{readerId}' is not connected or does not support buzzer control." });
        }

        bool ok = await ops.TriggerBuzzerOrGpioAsync(request.GpioIndex, request.DurationMs);
        return Ok(new { message = $"Buzzer pulse ({request.DurationMs}ms) sent to reader '{readerId}'." });
    }
}
