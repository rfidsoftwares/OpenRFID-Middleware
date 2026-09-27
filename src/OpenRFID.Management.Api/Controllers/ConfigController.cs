using Microsoft.AspNetCore.Mvc;
using OpenRFID.Core.Abstractions;
using OpenRFID.Core.Engine.Configuration;
using OpenRFID.Core.Engine.Orchestration;

namespace OpenRFID.Management.Api.Controllers;

[ApiController]
[Route("api/v1/config")]
[Produces("application/json")]
public class ConfigController : ControllerBase
{
    private readonly ConfigurationService _configService;
    private readonly MiddlewareOrchestrator _orchestrator;
    private readonly IReaderConnectionFactory _readerFactory;

    public ConfigController(ConfigurationService configService, MiddlewareOrchestrator orchestrator, IReaderConnectionFactory readerFactory)
    {
        _configService = configService;
        _orchestrator = orchestrator;
        _readerFactory = readerFactory;
    }

    /// <summary>
    /// Fetches the currently active middleware configuration.
    /// </summary>
    [HttpGet]
    public ActionResult<OpenRFIDConfig> GetConfig()
    {
        return Ok(_configService.Current);
    }

    /// <summary>
    /// Updates and saves the active middleware configuration.
    /// </summary>
    [HttpPost]
    public IActionResult UpdateConfig([FromBody] OpenRFIDConfig config)
    {
        try
        {
            _configService.SaveConfig(config);
            return Ok(new { message = "Configuration updated and applied successfully.", config });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { error = $"Failed to save configuration: {ex.Message}" });
        }
    }

    /// <summary>
    /// Adds or registers a new reader configuration.
    /// </summary>
    [HttpPost("readers")]
    public async Task<IActionResult> AddReader([FromBody] ReaderConfig readerConfig)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(readerConfig.ReaderId))
            {
                return BadRequest(new { error = "ReaderId cannot be empty." });
            }

            var currentConfig = _configService.Current;
            var readerList = new List<ReaderConfig>(currentConfig.Readers);
            
            // If reader already exists, replace it
            readerList.RemoveAll(r => r.ReaderId.Equals(readerConfig.ReaderId, StringComparison.OrdinalIgnoreCase));
            readerList.Add(readerConfig);

            var updated = currentConfig with { Readers = readerList };
            _configService.SaveConfig(updated);

            // Register connection with orchestrator
            try
            {
                var conn = await _readerFactory.CreateConnectionAsync(readerConfig);
                _orchestrator.RegisterReaderConnection(conn, readerConfig);
            }
            catch { }

            return Ok(new { message = $"Reader '{readerConfig.ReaderId}' added successfully.", reader = readerConfig });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { error = $"Failed to add reader: {ex.Message}" });
        }
    }

    /// <summary>
    /// Updates an existing reader configuration.
    /// </summary>
    [HttpPut("readers/{readerId}")]
    public async Task<IActionResult> UpdateReader(string readerId, [FromBody] ReaderConfig updatedReader)
    {
        try
        {
            var currentConfig = _configService.Current;
            var readerList = new List<ReaderConfig>(currentConfig.Readers);
            int idx = readerList.FindIndex(r => r.ReaderId.Equals(readerId, StringComparison.OrdinalIgnoreCase));
            if (idx == -1)
            {
                return NotFound(new { error = $"Reader '{readerId}' not found in active configuration." });
            }

            var oldReader = readerList[idx];
            bool endpointChanged = !string.Equals(oldReader.IpAddress, updatedReader.IpAddress, StringComparison.OrdinalIgnoreCase)
                || oldReader.Port != updatedReader.Port
                || !string.Equals(oldReader.ComPort, updatedReader.ComPort, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(oldReader.ProviderId, updatedReader.ProviderId, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(oldReader.ReaderId, updatedReader.ReaderId, StringComparison.OrdinalIgnoreCase);

            readerList[idx] = updatedReader;
            var updated = currentConfig with { Readers = readerList };
            _configService.SaveConfig(updated);

            if (endpointChanged)
            {
                await _orchestrator.RemoveReaderConnectionAsync(readerId);
                try
                {
                    var newConn = await _readerFactory.CreateConnectionAsync(updatedReader);
                    _orchestrator.RegisterReaderConnection(newConn, updatedReader);
                }
                catch { }
            }
            else
            {
                var conn = _orchestrator.GetReaderConnection(readerId);
                if (conn != null)
                {
                    await conn.ApplyConfigAsync(updatedReader);
                }
            }

            return Ok(new { message = $"Reader '{readerId}' updated successfully.", reader = updatedReader });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { error = $"Failed to update reader: {ex.Message}" });
        }
    }

    /// <summary>
    /// Deletes a reader configuration and disconnects the reader.
    /// </summary>
    [HttpDelete("readers/{readerId}")]
    public async Task<IActionResult> DeleteReader(string readerId)
    {
        try
        {
            var currentConfig = _configService.Current;
            var readerList = new List<ReaderConfig>(currentConfig.Readers);
            int removedCount = readerList.RemoveAll(r => r.ReaderId.Equals(readerId, StringComparison.OrdinalIgnoreCase));

            if (removedCount == 0)
            {
                return NotFound(new { error = $"Reader '{readerId}' not found." });
            }

            // Save updated config to disk
            var updated = currentConfig with { Readers = readerList };
            _configService.SaveConfig(updated);

            // Disconnect and remove from active orchestrator
            await _orchestrator.RemoveReaderConnectionAsync(readerId);

            return Ok(new { message = $"Reader '{readerId}' removed successfully." });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { error = $"Failed to delete reader: {ex.Message}" });
        }
    }

    /// <summary>
    /// Triggers a manual hot-reload of the configuration file from disk.
    /// </summary>
    [HttpPost("reload")]
    public IActionResult ReloadConfig()
    {
        try
        {
            var config = _configService.LoadOrCreateDefault();
            return Ok(new { message = "Configuration hot-reloaded successfully from disk.", config });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { error = $"Failed to reload configuration: {ex.Message}" });
        }
    }
}
