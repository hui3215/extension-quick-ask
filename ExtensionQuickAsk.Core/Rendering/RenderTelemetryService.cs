using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace ExtensionQuickAsk.Core.Rendering;

public sealed record DiagramTypeTelemetrySnapshot(
    string DiagramType,
    long SuccessCount,
    long FailureCount,
    long LenientRepairCount,
    long OnlineFallbackCount,
    double AverageElapsedMs);

/// <summary>
/// Local-only in-memory rendering telemetry (no external upload) tracking native Mermaid
/// render success/failure counts, lenient repairs, online fallbacks, and average render latency
/// per diagram type for inspection in the Render Debugger (Spec §11.6 #36).
/// </summary>
public sealed class RenderTelemetryService
{
    private readonly ConcurrentDictionary<string, MutableStats> _byType = new(StringComparer.OrdinalIgnoreCase);

    public void RecordNativeRender(string diagramType, bool success, bool wasLenientRepaired, double elapsedMs)
    {
        var key = string.IsNullOrWhiteSpace(diagramType) ? "unknown" : diagramType;
        var bucket = _byType.GetOrAdd(key, static _ => new MutableStats());
        if (success)
        {
            Interlocked.Increment(ref bucket.SuccessCount);
        }
        else
        {
            Interlocked.Increment(ref bucket.FailureCount);
        }

        if (wasLenientRepaired)
        {
            Interlocked.Increment(ref bucket.LenientRepairCount);
        }

        var micros = (long)Math.Round(Math.Max(0, elapsedMs) * 1000.0);
        Interlocked.Add(ref bucket.TotalElapsedMicros, micros);
        Interlocked.Increment(ref bucket.TimedSamples);
    }

    public void RecordOnlineFallback(string diagramType)
    {
        var key = string.IsNullOrWhiteSpace(diagramType) ? "unknown" : diagramType;
        var bucket = _byType.GetOrAdd(key, static _ => new MutableStats());
        Interlocked.Increment(ref bucket.OnlineFallbackCount);
    }

    public IReadOnlyList<DiagramTypeTelemetrySnapshot> GetSnapshot()
    {
        return _byType
            .OrderBy(static kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(static kv =>
            {
                var s = kv.Value;
                var samples = Volatile.Read(ref s.TimedSamples);
                var avgMs = samples > 0 ? (Volatile.Read(ref s.TotalElapsedMicros) / 1000.0) / samples : 0.0;
                return new DiagramTypeTelemetrySnapshot(
                    kv.Key,
                    Volatile.Read(ref s.SuccessCount),
                    Volatile.Read(ref s.FailureCount),
                    Volatile.Read(ref s.LenientRepairCount),
                    Volatile.Read(ref s.OnlineFallbackCount),
                    Math.Round(avgMs, 2));
            })
            .ToList();
    }

    public string FormatMarkdownSummary()
    {
        var rows = GetSnapshot();
        if (rows.Count == 0)
        {
            return "_No native Mermaid render telemetry recorded in this session yet._";
        }

        var sb = new StringBuilder();
        sb.AppendLine("| Diagram Type | Success | Failed | Lenient Repaired | Online Fallback | Avg (ms) |");
        sb.AppendLine("| :--- | ---: | ---: | ---: | ---: | ---: |");
        foreach (var r in rows)
        {
            sb.AppendLine(
                CultureInfo.InvariantCulture,
                $"| `{r.DiagramType}` | {r.SuccessCount} | {r.FailureCount} | {r.LenientRepairCount} | {r.OnlineFallbackCount} | {r.AverageElapsedMs:0.##} |");
        }

        return sb.ToString();
    }

    public void Reset() => _byType.Clear();

    private sealed class MutableStats
    {
        public long SuccessCount;
        public long FailureCount;
        public long LenientRepairCount;
        public long OnlineFallbackCount;
        public long TotalElapsedMicros;
        public long TimedSamples;
    }
}
