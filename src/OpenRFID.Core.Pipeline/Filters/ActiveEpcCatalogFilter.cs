using System.Collections.Concurrent;
using OpenRFID.Core.Abstractions;

namespace OpenRFID.Core.Pipeline.Filters;

/// <summary>
/// Filters tag reads against an in-memory whitelist of active product EPCs synchronized from the Cloud platform.
/// </summary>
public sealed class ActiveEpcCatalogFilter : ITagFilter
{
    private readonly ConcurrentDictionary<string, byte> _activeEpcs = new(StringComparer.OrdinalIgnoreCase);

    public string Name => "ActiveEpcCatalogFilter";

    /// <summary>
    /// Gets or sets whether this filter actively drops tags not present in the catalog.
    /// When disabled, all tags pass through unaffected.
    /// </summary>
    public bool IsEnabled { get; set; }

    /// <summary>
    /// Gets the number of active EPCs currently in the local cache.
    /// </summary>
    public int ActiveEpcCount => _activeEpcs.Count;

    /// <summary>
    /// Timestamp of the last catalog update.
    /// </summary>
    public DateTimeOffset? LastUpdatedUtc { get; private set; }

    public ActiveEpcCatalogFilter(bool isEnabled = false)
    {
        IsEnabled = isEnabled;
    }

    /// <summary>
    /// Updates the active EPC whitelist from a new collection of EPC strings.
    /// </summary>
    public void UpdateCatalog(IEnumerable<string> epcs)
    {
        ArgumentNullException.ThrowIfNull(epcs);

        _activeEpcs.Clear();
        foreach (var epc in epcs)
        {
            if (!string.IsNullOrWhiteSpace(epc))
            {
                _activeEpcs.TryAdd(epc.Trim().ToUpperInvariant(), 0);
            }
        }

        LastUpdatedUtc = DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// Evaluates if the tag is approved in the active EPC catalog.
    /// </summary>
    public FilterResult Evaluate(TagReadEvent tag, DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(tag);

        if (!IsEnabled)
        {
            return FilterResult.Pass();
        }

        if (_activeEpcs.IsEmpty)
        {
            // If the whitelist filter is enabled but no catalog has been downloaded yet,
            // allow tags through with a warning or pass to avoid total disruption.
            return FilterResult.Pass();
        }

        string cleanEpc = (tag.EPC ?? "").Trim().ToUpperInvariant();
        if (_activeEpcs.ContainsKey(cleanEpc))
        {
            return FilterResult.Pass();
        }

        return FilterResult.Drop($"Tag '{tag.EPC}' is not present in the active cloud catalog.");
    }
}
