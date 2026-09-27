using Microsoft.AspNetCore.Mvc;
using OpenRFID.Core.Abstractions.Discovery;

namespace OpenRFID.Management.Api.Controllers;

public sealed record ProbeRequest
{
    public required string IpAddress { get; init; }
    public required int Port { get; init; }
    public int TimeoutMs { get; init; } = 500;
}

[ApiController]
[Route("api/v1/discovery")]
[Produces("application/json")]
public class DiscoveryController : ControllerBase
{
    private readonly IDiscoveryService _discoveryService;

    public DiscoveryController(IDiscoveryService discoveryService)
    {
        _discoveryService = discoveryService;
    }

    /// <summary>
    /// Enumerates all connected USB devices, Virtual COM ports, and USB HID RFID scanners.
    /// </summary>
    [HttpGet("usb")]
    [HttpGet("serial")]
    public async Task<IActionResult> GetUsbDevices(CancellationToken ct)
    {
        var devices = await _discoveryService.GetAvailableUsbDevicesAsync(ct);
        return Ok(new { count = devices.Count, devices, ports = devices });
    }

    /// <summary>
    /// Gets the detected local network IPv4 subnets for auto-populating LAN scan ranges.
    /// </summary>
    [HttpGet("subnets")]
    public IActionResult GetLocalSubnets()
    {
        var subnets = _discoveryService.GetLocalSubnets();
        return Ok(new { subnets });
    }

    /// <summary>
    /// Scans a LAN subnet for active RFID readers across standard listening ports.
    /// </summary>
    [HttpPost("lan-scan")]
    public async Task<IActionResult> ScanLan([FromBody] LanScanRequest? request, CancellationToken ct)
    {
        var result = await _discoveryService.ScanLanAsync(request, ct);
        return Ok(result);
    }

    /// <summary>
    /// Probes a specific IP and Port to test if an RFID reader is listening and identify its protocol.
    /// </summary>
    [HttpPost("probe")]
    public async Task<IActionResult> ProbeEndpoint([FromBody] ProbeRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.IpAddress) || request.Port <= 0 || request.Port > 65535)
        {
            return BadRequest(new { error = "Valid IP address and port number (1-65535) are required." });
        }

        var device = await _discoveryService.ProbeEndpointAsync(
            request.IpAddress.Trim(),
            request.Port,
            request.TimeoutMs,
            ct);

        if (device != null)
        {
            return Ok(new { isListening = true, device });
        }

        return Ok(new { isListening = false, message = $"No response from {request.IpAddress}:{request.Port} within {request.TimeoutMs}ms." });
    }
}
