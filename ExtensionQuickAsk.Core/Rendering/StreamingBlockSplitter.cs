using System.Security.Cryptography;
using System.Text;

namespace ExtensionQuickAsk.Core.Rendering;

public sealed record StreamingSplitResult(
    string FrozenPrefixMarkdown,
    string ActiveTailMarkdown,
    int ClosedBlockCount);

/// <summary>
/// O(n) incremental top-level Markdown block boundary splitter for streaming responses
/// (Spec §3.3 &amp; §11.2 #9). Separates already-closed blocks (eligible for compiled Adaptive Card
/// freezing and object-pool reuse) from the actively growing tail block rendered via lightweight
/// <c>MarkdownContent</c>.
/// </summary>
public static class StreamingBlockSplitter
{
    public static StreamingSplitResult SplitClosedPrefixAndActiveTail(string? markdown)
    {
        if (string.IsNullOrEmpty(markdown))
        {
            return new StreamingSplitResult(string.Empty, string.Empty, 0);
        }

        var normalized = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var len = normalized.Length;
        var inFence = false;
        var fenceChar = '\0';
        var fenceLen = 0;
        var inDisplayMath = false;

        var lastSafeCut = 0;
        var closedBlocks = 0;
        var pos = 0;
        var sawNonBlankInCurrentBlock = false;

        while (pos < len)
        {
            var nl = normalized.IndexOf('\n', pos);
            var lineEnd = nl >= 0 ? nl : len;
            var nextPos = nl >= 0 ? nl + 1 : len;
            var line = normalized.AsSpan(pos, lineEnd - pos);

            if (TryUpdateFence(line, ref inFence, ref fenceChar, ref fenceLen))
            {
                sawNonBlankInCurrentBlock = true;
                if (!inFence && nl >= 0)
                {
                    // Closed code fence ends a top-level block immediately
                    lastSafeCut = nextPos;
                    closedBlocks++;
                    sawNonBlankInCurrentBlock = false;
                }

                pos = nextPos;
                continue;
            }

            if (inFence)
            {
                pos = nextPos;
                continue;
            }

            var trimmed = line.Trim();
            if (trimmed.SequenceEqual("$$"))
            {
                inDisplayMath = !inDisplayMath;
                sawNonBlankInCurrentBlock = true;
                if (!inDisplayMath && nl >= 0)
                {
                    lastSafeCut = nextPos;
                    closedBlocks++;
                    sawNonBlankInCurrentBlock = false;
                }

                pos = nextPos;
                continue;
            }

            if (inDisplayMath)
            {
                pos = nextPos;
                continue;
            }

            if (trimmed.IsEmpty)
            {
                // Blank line outside fences/math closes the preceding paragraph/list/table/quote block
                // ONLY if there is further non-empty content following it, or it is a complete newline break.
                if (sawNonBlankInCurrentBlock && nl >= 0 && HasNonWhitespaceAfter(normalized, nextPos))
                {
                    lastSafeCut = nextPos;
                    closedBlocks++;
                    sawNonBlankInCurrentBlock = false;
                }
            }
            else
            {
                sawNonBlankInCurrentBlock = true;
            }

            pos = nextPos;
        }

        if (lastSafeCut <= 0)
        {
            return new StreamingSplitResult(string.Empty, normalized, 0);
        }

        return new StreamingSplitResult(
            normalized[..lastSafeCut].TrimEnd('\n'),
            normalized[lastSafeCut..],
            closedBlocks);
    }

    public static string ComputeBlockHash(string content, string scopeKey)
    {
        var input = $"{scopeKey}\0{content}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(hash)[..20];
    }

    private static bool HasNonWhitespaceAfter(string text, int start)
    {
        for (var i = start; i < text.Length; i++)
        {
            if (!char.IsWhiteSpace(text[i]))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryUpdateFence(ReadOnlySpan<char> line, ref bool inFence, ref char fenceChar, ref int fenceLen)
    {
        var idx = 0;
        var spaces = 0;
        while (idx < line.Length && line[idx] == ' ' && spaces < 3)
        {
            idx++;
            spaces++;
        }

        if (idx >= line.Length)
        {
            return false;
        }

        var ch = line[idx];
        if (ch is not '`' and not '~')
        {
            return false;
        }

        var count = 0;
        while (idx + count < line.Length && line[idx + count] == ch)
        {
            count++;
        }

        if (count < 3)
        {
            return false;
        }

        var tail = line[(idx + count)..];
        if (!inFence)
        {
            if (ch == '`' && tail.IndexOf('`') >= 0)
            {
                return false;
            }

            inFence = true;
            fenceChar = ch;
            fenceLen = count;
            return true;
        }

        if (ch == fenceChar && count >= fenceLen && tail.Trim().IsEmpty)
        {
            inFence = false;
            fenceChar = '\0';
            fenceLen = 0;
            return true;
        }

        return false;
    }
}
