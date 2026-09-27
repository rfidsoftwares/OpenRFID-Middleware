using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using OpenRFID.Core.Abstractions;
using OpenRFID.Core.Engine.Configuration;
using Xunit;

namespace OpenRFID.Management.Tests;

public class ReaderManagementAndOperationsTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public ReaderManagementAndOperationsTests(WebApplicationFactory<Program> factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task ReaderCrud_AddUpdateDelete_WorksCorrectly()
    {
        string readerId = $"TestReader-{Guid.NewGuid():N}";

        // 1. Add Reader
        var newReader = new ReaderConfig
        {
            ReaderId = readerId,
            ProviderId = "Simulator",
            BrandName = "Test Unit 1",
            IpAddress = "127.0.0.1",
            Port = 9001,
            PowerDbm = 28f,
            FrequencyRegion = "US_902_928"
        };

        var addRes = await _client.PostAsJsonAsync("/api/v1/config/readers", newReader);
        Assert.Equal(HttpStatusCode.OK, addRes.StatusCode);

        // Verify it exists in config
        var configRes = await _client.GetAsync("/api/v1/config");
        var config = await configRes.Content.ReadFromJsonAsync<OpenRFIDConfig>();
        Assert.NotNull(config);
        Assert.Contains(config.Readers, r => r.ReaderId == readerId);

        // 2. Update Reader
        var updatedReader = newReader with
        {
            BrandName = "Updated Unit Name",
            PowerDbm = 30f,
            FrequencyRegion = "EUR_ETSI_868"
        };

        var putRes = await _client.PutAsJsonAsync($"/api/v1/config/readers/{readerId}", updatedReader);
        Assert.Equal(HttpStatusCode.OK, putRes.StatusCode);

        // Verify update in config
        configRes = await _client.GetAsync("/api/v1/config");
        config = await configRes.Content.ReadFromJsonAsync<OpenRFIDConfig>();
        var found = config!.Readers.FirstOrDefault(r => r.ReaderId == readerId);
        Assert.NotNull(found);
        Assert.Equal("Updated Unit Name", found.BrandName);
        Assert.Equal(30f, found.PowerDbm);
        Assert.Equal("EUR_ETSI_868", found.FrequencyRegion);

        // 3. Delete Reader
        var delRes = await _client.DeleteAsync($"/api/v1/config/readers/{readerId}");
        Assert.Equal(HttpStatusCode.OK, delRes.StatusCode);

        // Verify removal from config
        configRes = await _client.GetAsync("/api/v1/config");
        config = await configRes.Content.ReadFromJsonAsync<OpenRFIDConfig>();
        Assert.DoesNotContain(config!.Readers, r => r.ReaderId == readerId);
    }

    [Fact]
    public async Task ReaderHardwareSettings_GetAndSet_UpdatesParameters()
    {
        string readerId = $"HwReader-{Guid.NewGuid():N}";
        var newReader = new ReaderConfig
        {
            ReaderId = readerId,
            ProviderId = "Identium",
            BrandName = "Identium IW4A USB",
            ComPort = "COM3",
            PowerDbm = 20f,
            FrequencyRegion = "US_902_928"
        };
        await _client.PostAsJsonAsync("/api/v1/config/readers", newReader);

        // Query settings
        var settingsRes = await _client.GetAsync($"/api/v1/readers/{readerId}/settings");
        Assert.Equal(HttpStatusCode.OK, settingsRes.StatusCode);
        var settings = await settingsRes.Content.ReadFromJsonAsync<ReaderHardwareSettings>();
        Assert.NotNull(settings);

        // Apply updated settings
        var newSettings = settings with
        {
            PowerDbm = 30f,
            FrequencyRegion = "EUR_ETSI_868",
            WorkMode = "Auto",
            BuzzerEnabled = true,
            ReadIntervalMs = 200
        };

        var postRes = await _client.PostAsJsonAsync($"/api/v1/readers/{readerId}/settings", newSettings);
        Assert.Equal(HttpStatusCode.OK, postRes.StatusCode);

        // Clean up
        await _client.DeleteAsync($"/api/v1/config/readers/{readerId}");
    }

    [Fact]
    public async Task ScanControls_StartAllAndStopAll_Return200OK()
    {
        var startRes = await _client.PostAsync("/api/v1/readers/scan/start-all", null);
        Assert.Equal(HttpStatusCode.OK, startRes.StatusCode);

        var stopRes = await _client.PostAsync("/api/v1/readers/scan/stop-all", null);
        Assert.Equal(HttpStatusCode.OK, stopRes.StatusCode);
    }
}
