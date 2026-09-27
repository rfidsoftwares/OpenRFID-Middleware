using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using OpenRFID.Core.Abstractions.Discovery;

namespace OpenRFID.Management.Tests;

public class DiscoveryIntegrationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public DiscoveryIntegrationTests(WebApplicationFactory<Program> factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task GetUsbDevices_Returns200OK_WithDevicesArray()
    {
        var response = await _client.GetAsync("/api/v1/discovery/usb");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var content = await response.Content.ReadAsStringAsync();
        Assert.Contains("devices", content);
        Assert.Contains("count", content);
    }

    [Fact]
    public async Task GetSerialPorts_Returns200OK_WithPortsArray()
    {
        var response = await _client.GetAsync("/api/v1/discovery/serial");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var content = await response.Content.ReadAsStringAsync();
        Assert.Contains("ports", content);
        Assert.Contains("count", content);
    }

    [Fact]
    public async Task GetSubnets_Returns200OK_WithDetectedSubnets()
    {
        var response = await _client.GetAsync("/api/v1/discovery/subnets");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var content = await response.Content.ReadAsStringAsync();
        Assert.Contains("subnets", content);
    }

    [Fact]
    public async Task PostLanScan_Returns200OK_WithScanResults()
    {
        var request = new LanScanRequest
        {
            Subnet = "127.0.0",
            StartIp = 1,
            EndIp = 1,
            TimeoutMs = 100,
            TargetPorts = new List<int> { 5084 }
        };

        var response = await _client.PostAsJsonAsync("/api/v1/discovery/lan-scan", request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<LanScanResult>();
        Assert.NotNull(result);
        Assert.Equal("127.0.0", result.ScannedSubnet);
        Assert.Equal(1, result.TotalProbed);
    }

    [Fact]
    public async Task PostProbe_ReturnsResult_ForGivenEndpoint()
    {
        var request = new
        {
            ipAddress = "127.0.0.1",
            port = 5084,
            timeoutMs = 100
        };

        var response = await _client.PostAsJsonAsync("/api/v1/discovery/probe", request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var content = await response.Content.ReadAsStringAsync();
        Assert.Contains("isListening", content);
    }
}
