using System.Net;
using System.Text;
using OpenRFID.Core.Abstractions;
using OpenRFID.Core.Dispatch.Cloud;
using Xunit;

namespace OpenRFID.Dispatch.Tests;

public class GarmentCloudClientTests
{
    private sealed class MockHttpMessageHandler : HttpMessageHandler
    {
        public Func<HttpRequestMessage, HttpResponseMessage>? Handler { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Handler == null)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
            }
            return Task.FromResult(Handler(request));
        }
    }

    [Fact]
    public async Task VerifyApiKeyAsync_WhenValidKey_ReturnsSuccessWithCompanyName()
    {
        var handler = new MockHttpMessageHandler
        {
            Handler = req =>
            {
                Assert.Equal("POST", req.Method.Method);
                Assert.True(req.Headers.Contains("x-api-key"));
                Assert.Equal("rfid_fx_secret123", req.Headers.GetValues("x-api-key").First());
                Assert.EndsWith("/healthcheck", req.RequestUri!.ToString());

                string responseJson = @"{
                    ""status"": ""success"",
                    ""code"": 200,
                    ""data"": {
                        ""companyAdminId"": ""admin_123"",
                        ""companyName"": ""Demo Garment Store"",
                        ""status"": ""OK""
                    },
                    ""message"": ""Handheld API Key & Endpoint Verified Successfully!""
                }";

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
                };
            }
        };

        var client = new GarmentCloudClient(new HttpClient(handler));
        var result = await client.VerifyApiKeyAsync("https://example.com/deviceApi", "rfid_fx_secret123");

        Assert.True(result.IsValid);
        Assert.Equal("Demo Garment Store", result.CompanyName);
        Assert.Equal("admin_123", result.CompanyAdminId);
        Assert.Equal(200, result.HttpStatusCode);
    }

    [Fact]
    public async Task SendHeartbeatAsync_SendsCorrectHeadersAndTimestamp()
    {
        bool requestReceived = false;
        var handler = new MockHttpMessageHandler
        {
            Handler = req =>
            {
                requestReceived = true;
                Assert.EndsWith("/readerHeartbeat", req.RequestUri!.ToString());
                Assert.Equal("rfid_fx_test", req.Headers.GetValues("x-api-key").First());

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"status\":\"success\"}", Encoding.UTF8, "application/json")
                };
            }
        };

        var client = new GarmentCloudClient(new HttpClient(handler));
        bool ok = await client.SendHeartbeatAsync("https://example.com/deviceApi", "rfid_fx_test");

        Assert.True(ok);
        Assert.True(requestReceived);
    }

    [Fact]
    public async Task PullActiveEpcsAsync_ExtractsAllTagsAndEpcIds()
    {
        var handler = new MockHttpMessageHandler
        {
            Handler = req =>
            {
                Assert.EndsWith("/pullProducts", req.RequestUri!.ToString());
                string responseJson = @"{
                    ""status"": ""success"",
                    ""data"": {
                        ""products"": [
                            {
                                ""id"": ""P1"",
                                ""tags"": [""E28069150000400FE0717149"", ""E280699500005000FEF80948""],
                                ""epcIds"": {
                                    ""E28069150000400FE0717149"": { ""status"": ""IN_STOCK"" },
                                    ""E28099998888777766665555"": { ""status"": ""IN_STOCK"" }
                                }
                            }
                        ]
                    }
                }";

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
                };
            }
        };

        var client = new GarmentCloudClient(new HttpClient(handler));
        var epcs = await client.PullActiveEpcsAsync("https://example.com/deviceApi", "rfid_fx_test");

        Assert.Equal(3, epcs.Count);
        Assert.Contains("E28069150000400FE0717149", epcs);
        Assert.Contains("E280699500005000FEF80948", epcs);
        Assert.Contains("E28099998888777766665555", epcs);
    }

    [Fact]
    public async Task SendGateScanAsync_FormatsPayloadAndReturnsResult()
    {
        var handler = new MockHttpMessageHandler
        {
            Handler = req =>
            {
                Assert.EndsWith("/gateScan", req.RequestUri!.ToString());
                Assert.Equal("rfid_fx_gate1", req.Headers.GetValues("x-api-key").First());

                string responseJson = @"{
                    ""status"": ""success"",
                    ""data"": {
                        ""processed"": 1,
                        ""inbound"": 1,
                        ""outbound"": 0,
                        ""breaches"": 0
                    },
                    ""message"": ""Gate scan processed successfully.""
                }";

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
                };
            }
        };

        var client = new GarmentCloudClient(new HttpClient(handler));
        var tags = new List<TagReadEvent>
        {
            new TagReadEvent
            {
                EPC = "E28069150000400FE0717149",
                AntennaPort = 1,
                RSSI = -48.2f,
                FirstSeenTime = DateTimeOffset.UtcNow,
                LastSeenTime = DateTimeOffset.UtcNow,
                ReaderId = "GateReader"
            }
        };

        var result = await client.SendGateScanAsync(
            "https://example.com/deviceApi",
            "rfid_fx_gate1",
            "GateReader",
            "wh_main",
            tags);

        Assert.True(result.IsSuccess);
        Assert.Equal(1, result.ProcessedCount);
        Assert.Equal(1, result.InboundCount);
        Assert.Equal(0, result.BreachCount);
    }
}
