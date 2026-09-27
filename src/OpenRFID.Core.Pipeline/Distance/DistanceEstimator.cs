using System.Collections.Concurrent;
using System.Globalization;
using OpenRFID.Core.Abstractions;

namespace OpenRFID.Core.Pipeline.Distance;

public interface IDistanceEstimator
{
    TagReadEvent Estimate(TagReadEvent tag, ReaderConfig? config = null);
}

public sealed class DistanceEstimator : IDistanceEstimator
{
    private readonly ConcurrentDictionary<string, float> _smoothedDistances = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<int, float>> _antennaRssiHistory = new(StringComparer.OrdinalIgnoreCase);

    public TagReadEvent Estimate(TagReadEvent tag, ReaderConfig? config = null)
    {
        ArgumentNullException.ThrowIfNull(tag);

        string method = config?.DistanceEstimationMethod ?? "RssiPathLoss";
        if (string.Equals(method, "None", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(method, "Disabled", StringComparison.OrdinalIgnoreCase))
        {
            return tag;
        }

        float rssi0 = config?.RssiAtOneMeter ?? -50.0f;
        float n = config?.PathLossExponent ?? 2.5f;
        if (n <= 0.5f) n = 2.5f;

        string tagKey = $"{tag.ReaderId}:{tag.EPC}";

        // Update multi-antenna history
        var antMap = _antennaRssiHistory.GetOrAdd(tagKey, _ => new ConcurrentDictionary<int, float>());
        antMap[tag.AntennaPort] = tag.RSSI;

        float rawDistance;
        string effectiveMethod = method;

        switch (method.ToLowerInvariant())
        {
            case "multiantennadifferential":
            case "differential":
                rawDistance = CalculateMultiAntennaDistance(tag, antMap, rssi0, n, out string diffDesc);
                tag.ExtraMetadata["AntennaDifferential"] = diffDesc;
                effectiveMethod = "MultiAntennaDifferential";
                break;

            case "rfphasedifference":
            case "phase":
                if (TryCalculatePhaseDistance(tag, out float phaseDist))
                {
                    rawDistance = phaseDist;
                    effectiveMethod = "RfPhaseDifference";
                }
                else
                {
                    rawDistance = CalculateRssiPathLossDistance(tag.RSSI, rssi0, n);
                    effectiveMethod = "RssiPathLoss (Phase Fallback)";
                }
                break;

            case "sensorfusionrssiphase":
            case "fusion":
                float rssiDist = CalculateRssiPathLossDistance(tag.RSSI, rssi0, n);
                if (TryCalculatePhaseDistance(tag, out float fineDist))
                {
                    // Blend: 70% Phase fine ranging within RSSI envelope, 30% RSSI envelope
                    rawDistance = (fineDist * 0.7f) + (rssiDist * 0.3f);
                    effectiveMethod = "SensorFusion (RSSI+Phase)";
                }
                else
                {
                    rawDistance = rssiDist;
                    effectiveMethod = "RssiPathLoss (Fusion Fallback)";
                }
                break;

            case "rssipathloss":
            default:
                rawDistance = CalculateRssiPathLossDistance(tag.RSSI, rssi0, n);
                effectiveMethod = "RssiPathLoss";
                break;
        }

        // Apply Exponential Moving Average (EMA) to smooth multipath RF fluctuations
        // alpha = 0.35 gives responsive tracking while rejecting transient multipath spikes
        const float alpha = 0.35f;
        float smoothed = _smoothedDistances.AddOrUpdate(tagKey, rawDistance, (_, prev) => (alpha * rawDistance) + ((1f - alpha) * prev));
        smoothed = (float)Math.Round(Math.Clamp(smoothed, 0.05f, 30.0f), 2);

        string zone = CategorizeZone(smoothed);

        var updatedMetadata = new Dictionary<string, string>(tag.ExtraMetadata, StringComparer.OrdinalIgnoreCase)
        {
            ["EstimatedDistanceM"] = smoothed.ToString("F2", CultureInfo.InvariantCulture),
            ["DistanceZone"] = zone,
            ["DistanceMethod"] = effectiveMethod
        };

        return tag with
        {
            EstimatedDistanceM = smoothed,
            DistanceZone = zone,
            ExtraMetadata = updatedMetadata
        };
    }

    /// <summary>
    /// Log-Distance Path Loss Model:
    /// RSSI(d) = RSSI_0 - 10 * n * log10(d / d0)
    /// => d = 10 ^ ((RSSI_0 - RSSI) / (10 * n))
    /// </summary>
    public static float CalculateRssiPathLossDistance(float rssi, float rssi0 = -50.0f, float pathLossExponent = 2.5f)
    {
        if (float.IsNaN(rssi) || float.IsInfinity(rssi) || rssi >= 0)
        {
            rssi = -55.0f;
        }

        float exponent = (rssi0 - rssi) / (10.0f * pathLossExponent);
        double dist = Math.Pow(10.0, exponent);
        return (float)Math.Clamp(dist, 0.05, 30.0);
    }

    private static float CalculateMultiAntennaDistance(
        TagReadEvent tag, 
        ConcurrentDictionary<int, float> antMap, 
        float rssi0, 
        float n, 
        out string differentialDescription)
    {
        if (antMap.Count >= 2)
        {
            // Compute differential between primary antenna and strongest secondary
            var pairs = antMap.OrderByDescending(kv => kv.Value).Take(2).ToList();
            var primary = pairs[0];
            var secondary = pairs[1];
            float diff = primary.Value - secondary.Value;

            differentialDescription = $"Port {primary.Key} dominant (+{diff:F1} dBm vs Port {secondary.Key})";

            // Centroid distance combining multi-antenna signal energy
            float d1 = CalculateRssiPathLossDistance(primary.Value, rssi0, n);
            float d2 = CalculateRssiPathLossDistance(secondary.Value, rssi0, n);
            return (d1 * 0.65f) + (d2 * 0.35f);
        }

        differentialDescription = $"Single port active (Port {tag.AntennaPort})";
        return CalculateRssiPathLossDistance(tag.RSSI, rssi0, n);
    }

    private static bool TryCalculatePhaseDistance(TagReadEvent tag, out float distance)
    {
        distance = 0f;
        if (tag.ExtraMetadata.TryGetValue("Phase", out var phaseStr) &&
            float.TryParse(phaseStr, NumberStyles.Float, CultureInfo.InvariantCulture, out float phaseRad))
        {
            // Carrier phase distance modulo half-wavelength (lambda / 2 ~ 16.5cm at 915 MHz)
            const float lambdaHalf = 0.164f; // ~16.4 cm
            float phaseDist = (phaseRad / (2f * MathF.PI)) * lambdaHalf;
            if (phaseDist >= 0 && phaseDist <= 10.0f)
            {
                distance = phaseDist;
                return true;
            }
        }
        return false;
    }

    public static string CategorizeZone(float distanceMeters)
    {
        return distanceMeters switch
        {
            < 0.5f => "Immediate",
            >= 0.5f and < 1.5f => "Near",
            >= 1.5f and < 3.0f => "Mid",
            _ => "Far"
        };
    }
}
