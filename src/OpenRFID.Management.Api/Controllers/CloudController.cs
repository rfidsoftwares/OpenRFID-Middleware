using Microsoft.AspNetCore.Mvc;
using OpenRFID.Core.Dispatch.Cloud;
using OpenRFID.Core.Engine.Cloud;
using OpenRFID.Core.Engine.Configuration;
using OpenRFID.Core.Engine.Orchestration;

namespace OpenRFID.Management.Api.Controllers;

public sealed record TestApiKeyRequest
{
    public required string ApiKey { get; init; }
    public string? EndpointUrl { get; init; }
}

[ApiController]
[Route("api/v1/cloud")]
[Produces("application/json")]
public class CloudController : ControllerBase
{
    private readonly ConfigurationService _configService;
    private readonly MiddlewareOrchestrator _orchestrator;

    public CloudController(ConfigurationService configService, MiddlewareOrchestrator orchestrator)
    {
        _configService = configService;
        _orchestrator = orchestrator;
    }

    /// <summary>
    /// Gets current cloud integration status, active EPC catalog count, and reader heartbeat statuses.
    /// </summary>
    [HttpGet("status")]
    public ActionResult<CloudSyncOverview> GetStatus()
    {
        if (_orchestrator.CloudSync == null)
        {
            var config = _configService.Current;
            return Ok(new CloudSyncOverview
            {
                Enabled = config.Cloud.Enabled,
                BaseEndpointUrl = config.Cloud.BaseEndpointUrl,
                EnableActiveEpcFilter = config.Cloud.EnableActiveEpcFilter,
                ActiveEpcCount = 0,
                LastCatalogSyncUtc = null,
                Readers = new List<CloudReaderStatus>()
            });
        }

        return Ok(_orchestrator.CloudSync.GetOverview());
    }

    /// <summary>
    /// Verifies a reader's Cloud API Key against the cloud /healthcheck endpoint.
    /// </summary>
    [HttpPost("test-key")]
    public async Task<IActionResult> TestApiKey([FromBody] TestApiKeyRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.ApiKey))
        {
            return BadRequest(new { error = "ApiKey cannot be empty." });
        }

        string endpoint = !string.IsNullOrWhiteSpace(request.EndpointUrl)
            ? request.EndpointUrl.Trim()
            : _configService.Current.Cloud.BaseEndpointUrl;

        var client = _orchestrator.CloudSync?.CloudClient ?? new GarmentCloudClient();
        var result = await client.VerifyApiKeyAsync(endpoint, request.ApiKey.Trim(), ct);

        if (result.IsValid)
        {
            return Ok(new
            {
                isValid = true,
                companyName = result.CompanyName,
                companyAdminId = result.CompanyAdminId,
                message = result.Message
            });
        }

        return Ok(new
        {
            isValid = false,
            message = result.Message
        });
    }

    /// <summary>
    /// Triggers an immediate active EPC catalog synchronization from the cloud.
    /// </summary>
    [HttpPost("sync-catalog")]
    public async Task<IActionResult> SyncCatalog(CancellationToken ct)
    {
        if (_orchestrator.CloudSync == null)
        {
            return BadRequest(new { error = "Cloud sync service is not currently running." });
        }

        try
        {
            int count = await _orchestrator.CloudSync.SyncCatalogNowAsync(ct);
            return Ok(new
            {
                message = $"Successfully synchronized {count} active product EPC tags from the cloud.",
                activeEpcCount = count,
                timestamp = DateTimeOffset.UtcNow
            });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { error = $"Failed to sync catalog: {ex.Message}" });
        }
    }

    /// <summary>
    /// Updates the global cloud integration settings.
    /// </summary>
    [HttpPut("config")]
    public IActionResult UpdateCloudConfig([FromBody] CloudIntegrationConfig cloudConfig)
    {
        try
        {
            var current = _configService.Current;
            var updated = current with { Cloud = cloudConfig };
            _configService.SaveConfig(updated);

            return Ok(new
            {
                message = "Cloud configuration updated successfully.",
                cloud = cloudConfig
            });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { error = $"Failed to save cloud configuration: {ex.Message}" });
        }
    }
}
