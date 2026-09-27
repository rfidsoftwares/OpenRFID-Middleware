using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using OpenRFID.Core.Abstractions;

namespace OpenRFID.Core.Dispatch.Cloud;

public sealed record CloudVerificationResult
{
    public required bool IsValid { get; init; }
    public string? CompanyName { get; init; }
    public string? CompanyAdminId { get; init; }
    public string? Message { get; init; }
    public int HttpStatusCode { get; init; }
}

public sealed record CloudGateScanResult
{
    public required bool IsSuccess { get; init; }
    public int ProcessedCount { get; init; }
    public int InboundCount { get; init; }
    public int OutboundCount { get; init; }
    public int BreachCount { get; init; }
    public string? Message { get; init; }
    public int HttpStatusCode { get; init; }
}

/// <summary>
/// HTTP client dedicated to communicating with the RFID Cloud platform (Firebase Cloud Functions /deviceApi).
/// </summary>
public sealed class GarmentCloudClient
{
    private readonly HttpClient _httpClient;

    public GarmentCloudClient(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
    }

    /// <summary>
    /// Verifies the given API key against the cloud /healthcheck endpoint.
    /// </summary>
    public async Task<CloudVerificationResult> VerifyApiKeyAsync(
        string baseEndpointUrl,
        string apiKey,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseEndpointUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);

        string url = $"{baseEndpointUrl.TrimEnd('/')}/healthcheck";
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url);
            request.Headers.TryAddWithoutValidation("x-api-key", apiKey.Trim());
            request.Content = new StringContent("{}", Encoding.UTF8, "application/json");

            using var response = await _httpClient.SendAsync(request, ct);
            string responseBody = await response.Content.ReadAsStringAsync(ct);

            if (response.IsSuccessStatusCode)
            {
                var json = JsonNode.Parse(responseBody);
                var data = json?["data"];
                string companyName = data?["companyName"]?.GetValue<string>() ?? "Garment Store";
                string companyAdminId = data?["companyAdminId"]?.GetValue<string>() ?? "";
                string message = json?["message"]?.GetValue<string>() ?? "API Key verified successfully.";

                return new CloudVerificationResult
                {
                    IsValid = true,
                    CompanyName = companyName,
                    CompanyAdminId = companyAdminId,
                    Message = message,
                    HttpStatusCode = (int)response.StatusCode
                };
            }

            string errMessage = $"HTTP {(int)response.StatusCode}";
            try
            {
                var errJson = JsonNode.Parse(responseBody);
                errMessage = errJson?["message"]?.GetValue<string>() ?? errMessage;
            }
            catch { }

            return new CloudVerificationResult
            {
                IsValid = false,
                Message = errMessage,
                HttpStatusCode = (int)response.StatusCode
            };
        }
        catch (Exception ex)
        {
            return new CloudVerificationResult
            {
                IsValid = false,
                Message = $"Connection failed: {ex.Message}",
                HttpStatusCode = 0
            };
        }
    }

    /// <summary>
    /// Issues a periodic heartbeat ping to the cloud to keep the reader's status marked as ONLINE.
    /// </summary>
    public async Task<bool> SendHeartbeatAsync(
        string baseEndpointUrl,
        string apiKey,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(baseEndpointUrl) || string.IsNullOrWhiteSpace(apiKey)) return false;

        string url = $"{baseEndpointUrl.TrimEnd('/')}/readerHeartbeat";
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url);
            request.Headers.TryAddWithoutValidation("x-api-key", apiKey.Trim());

            long timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            string body = $"{{\"timestamp\":{timestamp}}}";
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");

            using var response = await _httpClient.SendAsync(request, ct);
            return response.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Pulls all active products from the cloud to extract a set of active garment EPCs for the whitelist filter.
    /// </summary>
    public async Task<IReadOnlyList<string>> PullActiveEpcsAsync(
        string baseEndpointUrl,
        string apiKey,
        int limit = 500,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(baseEndpointUrl) || string.IsNullOrWhiteSpace(apiKey))
        {
            return Array.Empty<string>();
        }

        string url = $"{baseEndpointUrl.TrimEnd('/')}/pullProducts";
        var epcSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url);
            request.Headers.TryAddWithoutValidation("x-api-key", apiKey.Trim());
            string body = $"{{\"limit\":{limit}}}";
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");

            using var response = await _httpClient.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) return Array.Empty<string>();

            string responseBody = await response.Content.ReadAsStringAsync(ct);
            var json = JsonNode.Parse(responseBody);
            var productsNode = json?["data"]?["products"]?.AsArray();

            if (productsNode != null)
            {
                foreach (var prod in productsNode)
                {
                    if (prod == null) continue;

                    // Extract from tags array: string[]
                    var tagsArray = prod["tags"]?.AsArray();
                    if (tagsArray != null)
                    {
                        foreach (var tagItem in tagsArray)
                        {
                            string? epc = tagItem?.GetValue<string>();
                            if (!string.IsNullOrWhiteSpace(epc))
                            {
                                epcSet.Add(epc.Trim().ToUpperInvariant());
                            }
                        }
                    }

                    // Extract from epcIds map: Record<string, { status, ... }>
                    var epcIdsObj = prod["epcIds"]?.AsObject();
                    if (epcIdsObj != null)
                    {
                        foreach (var kvp in epcIdsObj)
                        {
                            if (!string.IsNullOrWhiteSpace(kvp.Key))
                            {
                                epcSet.Add(kvp.Key.Trim().ToUpperInvariant());
                            }
                        }
                    }
                }
            }
        }
        catch
        {
            // Return whatever was collected or empty on failure
        }

        return epcSet.ToList().AsReadOnly();
    }

    /// <summary>
    /// Dispatches a batch of tag reads to the /gateScan ingestion endpoint.
    /// </summary>
    public async Task<CloudGateScanResult> SendGateScanAsync(
        string baseEndpointUrl,
        string apiKey,
        string readerId,
        string? warehouseId,
        IReadOnlyList<TagReadEvent> tags,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseEndpointUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        ArgumentNullException.ThrowIfNull(tags);

        if (tags.Count == 0)
        {
            return new CloudGateScanResult
            {
                IsSuccess = true,
                ProcessedCount = 0,
                Message = "No tags to dispatch.",
                HttpStatusCode = 200
            };
        }

        string url = $"{baseEndpointUrl.TrimEnd('/')}/gateScan";
        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        // Build /gateScan JSON payload
        var tagsPayload = new JsonArray();
        foreach (var t in tags)
        {
            var tagObj = new JsonObject
            {
                ["epc"] = t.EPC,
                ["rssi"] = Math.Round(t.RSSI, 1),
                ["antenna"] = t.AntennaPort,
                ["timestamp"] = t.LastSeenTime.ToUnixTimeMilliseconds()
            };
            tagsPayload.Add(tagObj);
        }

        var rootObj = new JsonObject
        {
            ["readerId"] = readerId,
            ["timestamp"] = nowMs,
            ["tags"] = tagsPayload
        };

        if (!string.IsNullOrWhiteSpace(warehouseId))
        {
            rootObj["warehouseId"] = warehouseId;
        }

        string jsonBody = rootObj.ToJsonString();

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url);
            request.Headers.TryAddWithoutValidation("x-api-key", apiKey.Trim());
            request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");

            using var response = await _httpClient.SendAsync(request, ct);
            string responseBody = await response.Content.ReadAsStringAsync(ct);

            if (response.IsSuccessStatusCode)
            {
                var parsed = JsonNode.Parse(responseBody);
                var data = parsed?["data"];
                int processed = data?["processed"]?.GetValue<int>() ?? tags.Count;
                int inbound = data?["inbound"]?.GetValue<int>() ?? 0;
                int outbound = data?["outbound"]?.GetValue<int>() ?? 0;
                int breaches = data?["breaches"]?.GetValue<int>() ?? 0;
                string message = parsed?["message"]?.GetValue<string>() ?? "Gate scan ingested successfully.";

                return new CloudGateScanResult
                {
                    IsSuccess = true,
                    ProcessedCount = processed,
                    InboundCount = inbound,
                    OutboundCount = outbound,
                    BreachCount = breaches,
                    Message = message,
                    HttpStatusCode = (int)response.StatusCode
                };
            }

            string errMsg = $"HTTP {(int)response.StatusCode}";
            try
            {
                var errObj = JsonNode.Parse(responseBody);
                errMsg = errObj?["message"]?.GetValue<string>() ?? errMsg;
            }
            catch { }

            return new CloudGateScanResult
            {
                IsSuccess = false,
                ProcessedCount = 0,
                Message = errMsg,
                HttpStatusCode = (int)response.StatusCode
            };
        }
        catch (Exception ex)
        {
            return new CloudGateScanResult
            {
                IsSuccess = false,
                ProcessedCount = 0,
                Message = ex.Message,
                HttpStatusCode = 0
            };
        }
    }
}
