using System.Runtime.CompilerServices;
using System.Text;

namespace ExtensionQuickAsk.Core.Utilities;

public readonly record struct SseEvent(string? EventType, string Data);

public static class SseStreamReader
{
    public static async IAsyncEnumerable<SseEvent> ReadEventsAsync(
        Stream stream,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 4096, leaveOpen: true);

        string? currentEvent = null;
        var dataBuilder = new StringBuilder();

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null)
            {
                if (dataBuilder.Length > 0)
                {
                    yield return new SseEvent(currentEvent, dataBuilder.ToString());
                }

                yield break;
            }

            if (line.Length == 0)
            {
                if (dataBuilder.Length > 0)
                {
                    yield return new SseEvent(currentEvent, dataBuilder.ToString());
                    dataBuilder.Clear();
                }

                currentEvent = null;
                continue;
            }

            if (line[0] == ':')
            {
                // SSE comment / heartbeat
                continue;
            }

            var colonIndex = line.IndexOf(':');
            string field;
            string value;
            if (colonIndex < 0)
            {
                field = line;
                value = string.Empty;
            }
            else
            {
                field = line[..colonIndex];
                value = line[(colonIndex + 1)..];
                if (value.Length > 0 && value[0] == ' ')
                {
                    value = value[1..];
                }
            }

            if (string.Equals(field, "event", StringComparison.Ordinal))
            {
                currentEvent = value;
            }
            else if (string.Equals(field, "data", StringComparison.Ordinal))
            {
                if (dataBuilder.Length > 0)
                {
                    dataBuilder.Append('\n');
                }

                dataBuilder.Append(value);
            }
        }
    }
}
