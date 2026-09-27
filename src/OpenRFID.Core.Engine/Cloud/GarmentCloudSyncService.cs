using System.Collections.Concurrent;
using System.Text.Json;
using OpenRFID.Core.Abstractions;
using OpenRFID.Core.Dispatch.Cloud;
using OpenRFID.Core.Engine.Configuration;
using OpenRFID.Core.Pipeline.Filters;
using OpenRFID.Core.Storage;

namespace OpenRFID.Core.Engine.Cloud;

public sealed record CloudReaderStatus
{
    public required string ReaderId { get; init; }
    public required bool HasApiKey { get; init; }
    public bool LastHeartbeatSuccess { get; init; }
    public DateTimeOffset? LastHeartbeatUtc { get; init; }
    public DateTimeOffset? LastDispatchUtc { get; init; }
    public long TotalDispatchedTags { get; init; }
    public string? LastError { get; init; }
}

public sealed record CloudSyncOverview
{
    public required bool Enabled { get; init; }
    public required string BaseEndpointUrl { get; init; }
    public required bool EnableActiveEpcFilter { get; init; }
    public required int ActiveEpcCount { get; init; }
    public DateTimeOffset? LastCatalogSyncUtc { get; init; }
    public required List<CloudReaderStatus> Readers { get; init; }
}

/// <summary>
/// Background orchestration service managing Cloud synchronization:
/// - Heartbeat worker pings /readerHeartbeat every 30s for readers configured with an API key.
/// - Active EPC Catalog worker pulls active inventory from /pullProducts to feed the ActiveEpcCatalogFilter.
/// - Per-reader batch queue dispatches tag reads to /gateScan according to each reader's CloudSyncFrequencyMs.
/// </summary>
public sealed class GarmentCloudSyncService : IAsyncDisposable
{
    private readonly ConfigurationService _configService;
    private readonly GarmentCloudClient _cloudClient;
    private readonly ActiveEpcCatalogFilter _activeEpcFilter;
    private readonly SqliteOfflineQueue? _offlineQueue;

    private readonly ConcurrentDictionary<string, CloudReaderStatus> _readerStatuses = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, ConcurrentQueue<TagReadEvent>> _readerTagQueues = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, System.Threading.Timer> _readerDispatchTimers = new(StringComparer.OrdinalIgnoreCase);

    private CancellationTokenSource? _cts;
    private Task? _heartbeatTask;
    private Task? _catalogSyncTask;
    private int _isDisposed;

    public event EventHandler<string>? LogOccurred;
    public event EventHandler<CloudGateScanResult>? GateScanDispatched;

    public ActiveEpcCatalogFilter ActiveEpcFilter => _activeEpcFilter;
    public GarmentCloudClient CloudClient => _cloudClient;

    public GarmentCloudSyncService(
        ConfigurationService configService,
        ActiveEpcCatalogFilter activeEpcFilter,
        GarmentCloudClient? cloudClient = null,
        SqliteOfflineQueue? offlineQueue = null)
    {
        _configService = configService;
        _activeEpcFilter = activeEpcFilter;
        _cloudClient = cloudClient ?? new GarmentCloudClient();
        _offlineQueue = offlineQueue;

        _configService.ConfigChanged += OnConfigChanged;
    }

    public void Start()
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();

        var config = _configService.Current;
        _activeEpcFilter.IsEnabled = config.Cloud.EnableActiveEpcFilter;

        InitializeReaderWorkers(config.Readers);

        _heartbeatTask = Task.Run(() => HeartbeatLoopAsync(_cts.Token));
        _catalogSyncTask = Task.Run(() => CatalogSyncLoopAsync(_cts.Token));

        Log("[CloudSync] Cloud Sync Service initialized and started.");
    }

    public CloudSyncOverview GetOverview()
    {
        var config = _configService.Current;
        return new CloudSyncOverview
        {
            Enabled = config.Cloud.Enabled,
            BaseEndpointUrl = config.Cloud.BaseEndpointUrl,
            EnableActiveEpcFilter = _activeEpcFilter.IsEnabled,
            ActiveEpcCount = _activeEpcFilter.ActiveEpcCount,
            LastCatalogSyncUtc = _activeEpcFilter.LastUpdatedUtc,
            Readers = _readerStatuses.Values.ToList()
        };
    }

    /// <summary>
    /// Enqueues a filtered tag event for cloud dispatch if the originating reader has a CloudApiKey configured.
    /// </summary>
    public void EnqueueTagForCloudDispatch(TagReadEvent tag)
    {
        if (string.IsNullOrWhiteSpace(tag.ReaderId)) return;

        var readerConfig = _configService.Current.Readers.FirstOrDefault(r =>
            r.ReaderId.Equals(tag.ReaderId, StringComparison.OrdinalIgnoreCase));

        if (readerConfig == null || string.IsNullOrWhiteSpace(readerConfig.CloudApiKey))
        {
            return; // Not configured for Cloud dispatch
        }

        var queue = _readerTagQueues.GetOrAdd(tag.ReaderId, _ => new ConcurrentQueue<TagReadEvent>());
        queue.Enqueue(tag);

        // If frequency is immediate (<= 100ms), flush immediately
        if (readerConfig.CloudSyncFrequencyMs <= 100)
        {
            _ = Task.Run(() => FlushReaderBatchAsync(readerConfig.ReaderId));
        }
    }

    /// <summary>
    /// Triggers an immediate catalog sync of active EPCs from the cloud.
    /// </summary>
    public async Task<int> SyncCatalogNowAsync(CancellationToken ct = default)
    {
        var config = _configService.Current;
        string? apiKey = config.Readers.FirstOrDefault(r => !string.IsNullOrWhiteSpace(r.CloudApiKey))?.CloudApiKey;

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            Log("[CloudSync] Cannot sync catalog: No reader has a Cloud API Key configured.");
            return 0;
        }

        Log($"[CloudSync] Requesting active product catalog from {config.Cloud.BaseEndpointUrl}...");
        var epcs = await _cloudClient.PullActiveEpcsAsync(config.Cloud.BaseEndpointUrl, apiKey, limit: 500, ct);

        if (epcs.Count > 0)
        {
            _activeEpcFilter.UpdateCatalog(epcs);
            Log($"[CloudSync] Active EPC catalog successfully synchronized: {epcs.Count} tags loaded into filter.");
            return epcs.Count;
        }
        else
        {
            Log("[CloudSync] Catalog sync completed: 0 active tags found or request failed.");
            return 0;
        }
    }

    private void InitializeReaderWorkers(IEnumerable<ReaderConfig> readers)
    {
        foreach (var r in readers)
        {
            bool hasKey = !string.IsNullOrWhiteSpace(r.CloudApiKey);
            _readerStatuses[r.ReaderId] = new CloudReaderStatus
            {
                ReaderId = r.ReaderId,
                HasApiKey = hasKey,
                LastHeartbeatSuccess = false,
                TotalDispatchedTags = 0
            };

            if (hasKey && r.CloudSyncFrequencyMs > 100)
            {
                int intervalMs = Math.Max(200, r.CloudSyncFrequencyMs);
                var timer = new System.Threading.Timer(
                    _ => _ = FlushReaderBatchAsync(r.ReaderId),
                    null,
                    intervalMs,
                    intervalMs);

                _readerDispatchTimers[r.ReaderId] = timer;
            }
        }
    }

    private async Task FlushReaderBatchAsync(string readerId)
    {
        if (!_readerTagQueues.TryGetValue(readerId, out var queue) || queue.IsEmpty)
        {
            return;
        }

        var readerConfig = _configService.Current.Readers.FirstOrDefault(r =>
            r.ReaderId.Equals(readerId, StringComparison.OrdinalIgnoreCase));

        if (readerConfig == null || string.IsNullOrWhiteSpace(readerConfig.CloudApiKey))
        {
            return;
        }

        var batch = new List<TagReadEvent>();
        while (queue.TryDequeue(out var tag))
        {
            batch.Add(tag);
            if (batch.Count >= 200) break; // Batch cap for HTTP transport
        }

        if (batch.Count == 0) return;

        var config = _configService.Current;
        string endpoint = config.Cloud.BaseEndpointUrl;
        string? warehouseId = readerConfig.CloudWarehouseId ?? config.Cloud.FallbackWarehouseId;

        try
        {
            var result = await _cloudClient.SendGateScanAsync(
                endpoint,
                readerConfig.CloudApiKey,
                readerId,
                warehouseId,
                batch);

            if (_readerStatuses.TryGetValue(readerId, out var status))
            {
                _readerStatuses[readerId] = status with
                {
                    LastDispatchUtc = DateTimeOffset.UtcNow,
                    TotalDispatchedTags = status.TotalDispatchedTags + (result.IsSuccess ? batch.Count : 0),
                    LastError = result.IsSuccess ? null : result.Message
                };
            }

            if (result.IsSuccess)
            {
                GateScanDispatched?.Invoke(this, result);
                Log($"[CloudSync] Dispatched {batch.Count} tags for '{readerId}' to /gateScan: {result.Message}");
            }
            else
            {
                Log($"[CloudSync] /gateScan error for '{readerId}': {result.Message}. Buffering batch ({batch.Count} tags) to offline queue.");
                await BufferBatchOfflineAsync(endpoint, readerConfig.CloudApiKey, readerId, warehouseId, batch);
            }
        }
        catch (Exception ex)
        {
            Log($"[CloudSync] Exception dispatching tags for '{readerId}': {ex.Message}. Buffering to offline queue.");
            await BufferBatchOfflineAsync(endpoint, readerConfig.CloudApiKey, readerId, warehouseId, batch);
        }
    }

    private async Task BufferBatchOfflineAsync(
        string baseEndpointUrl,
        string apiKey,
        string readerId,
        string? warehouseId,
        List<TagReadEvent> tags)
    {
        if (_offlineQueue == null) return;

        string targetUrl = $"{baseEndpointUrl.TrimEnd('/')}/gateScan";
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["x-api-key"] = apiKey
        };

        var tagsPayload = tags.Select(t => new
        {
            epc = t.EPC,
            rssi = Math.Round(t.RSSI, 1),
            antenna = t.AntennaPort,
            timestamp = t.LastSeenTime.ToUnixTimeMilliseconds()
        });

        var payloadObj = new
        {
            readerId,
            warehouseId,
            timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            tags = tagsPayload
        };

        string json = JsonSerializer.Serialize(payloadObj);

        try
        {
            await _offlineQueue.EnqueueAsync(
                Guid.NewGuid().ToString("D"),
                targetUrl,
                "POST",
                json,
                headers,
                tags.Count);
        }
        catch { }
    }

    private async Task HeartbeatLoopAsync(CancellationToken ct)
    {
        // Initial delay before first heartbeat
        await Task.Delay(2000, ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                var config = _configService.Current;
                string endpoint = config.Cloud.BaseEndpointUrl;

                foreach (var reader in config.Readers)
                {
                    if (string.IsNullOrWhiteSpace(reader.CloudApiKey)) continue;

                    bool ok = await _cloudClient.SendHeartbeatAsync(endpoint, reader.CloudApiKey, ct);

                    if (_readerStatuses.TryGetValue(reader.ReaderId, out var status))
                    {
                        _readerStatuses[reader.ReaderId] = status with
                        {
                            LastHeartbeatSuccess = ok,
                            LastHeartbeatUtc = DateTimeOffset.UtcNow,
                            LastError = ok ? null : "Heartbeat ping failed or rejected."
                        };
                    }
                }

                // Heartbeat every 30 seconds
                await Task.Delay(TimeSpan.FromSeconds(30), ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                Log($"[CloudSync] Heartbeat loop error: {ex.Message}");
                await Task.Delay(5000, ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    private async Task CatalogSyncLoopAsync(CancellationToken ct)
    {
        // Initial delay before first catalog sync
        await Task.Delay(3000, ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                var config = _configService.Current;
                if (config.Cloud.EnableActiveEpcFilter)
                {
                    await SyncCatalogNowAsync(ct);
                }

                int intervalMinutes = Math.Max(1, config.Cloud.CatalogSyncIntervalMinutes);
                await Task.Delay(TimeSpan.FromMinutes(intervalMinutes), ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                Log($"[CloudSync] Catalog sync loop error: {ex.Message}");
                await Task.Delay(TimeSpan.FromMinutes(1), ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    private void OnConfigChanged(object? sender, OpenRFIDConfig newConfig)
    {
        _activeEpcFilter.IsEnabled = newConfig.Cloud.EnableActiveEpcFilter;

        // Clean up old timers
        foreach (var timer in _readerDispatchTimers.Values)
        {
            timer.Dispose();
        }
        _readerDispatchTimers.Clear();

        InitializeReaderWorkers(newConfig.Readers);
    }

    private void Log(string message)
    {
        LogOccurred?.Invoke(this, $"[{DateTimeOffset.UtcNow:HH:mm:ss}] {message}");
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _isDisposed, 1) != 0) return;

        if (_cts != null)
        {
            _cts.Cancel();
            _cts.Dispose();
            _cts = null;
        }

        foreach (var timer in _readerDispatchTimers.Values)
        {
            timer.Dispose();
        }
        _readerDispatchTimers.Clear();

        await Task.CompletedTask;
    }
}
