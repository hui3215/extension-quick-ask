using System.Globalization;
using System.Text;

namespace ExtensionQuickAsk.Core.Catalog;

public sealed class YamlParseException : Exception
{
    public YamlParseException(string message, int lineNumber = 0)
        : base(lineNumber > 0 ? $"YAML parse error at line {lineNumber}: {message}" : message)
    {
        LineNumber = lineNumber;
    }

    public int LineNumber { get; }
}

public abstract class YamlNode
{
    protected YamlNode(int lineNumber)
    {
        LineNumber = lineNumber;
    }

    public int LineNumber { get; }
}

public sealed class YamlScalarNode : YamlNode
{
    public YamlScalarNode(string? value, bool isQuoted, int lineNumber)
        : base(lineNumber)
    {
        Value = value;
        IsQuoted = isQuoted;
    }

    public string? Value { get; }

    public bool IsQuoted { get; }

    public bool IsNull =>
        !IsQuoted && (Value is null || Value.Length == 0 ||
                      string.Equals(Value, "null", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(Value, "~", StringComparison.Ordinal));
}

public sealed class YamlMappingNode : YamlNode
{
    public YamlMappingNode(int lineNumber)
        : base(lineNumber)
    {
    }

    public Dictionary<string, YamlNode> Entries { get; } = new(StringComparer.Ordinal);

    public bool TryGet(string key, out YamlNode? value) => Entries.TryGetValue(key, out value);
}

public sealed class YamlSequenceNode : YamlNode
{
    public YamlSequenceNode(int lineNumber)
        : base(lineNumber)
    {
    }

    public List<YamlNode> Items { get; } = [];
}

/// <summary>
/// Zero-dependency, reflection-free, AOT/Trim-safe YAML subset parser designed for QuickAsk model catalog files.
/// Supports block mappings, block sequences (including inline "- key: value"), flow sequences/mappings,
/// single/double quoted strings with escapes, comments, and scalar types.
/// </summary>
public static class CatalogYamlParser
{
    public const int MaxInputBytes = 512 * 1024;
    public const int MaxNestingDepth = 24;

    private readonly record struct SourceLine(int LineNumber, int Indent, string Content);

    public static YamlNode Parse(string yamlText)
    {
        ArgumentNullException.ThrowIfNull(yamlText);

        var byteCount = Encoding.UTF8.GetByteCount(yamlText);
        if (byteCount > MaxInputBytes)
        {
            throw new YamlParseException($"YAML content size ({byteCount} bytes) exceeds maximum allowed limit ({MaxInputBytes} bytes).");
        }

        var lines = PreprocessLines(yamlText);
        if (lines.Count == 0)
        {
            return new YamlMappingNode(1);
        }

        var index = 0;
        var root = ParseBlockNode(lines, ref index, lines[0].Indent, depth: 0);
        if (index < lines.Count)
        {
            throw new YamlParseException($"Unexpected trailing content: '{lines[index].Content}'.", lines[index].LineNumber);
        }

        return root;
    }

    private static List<SourceLine> PreprocessLines(string yamlText)
    {
        var text = yamlText.Length > 0 && yamlText[0] == '\uFEFF' ? yamlText[1..] : yamlText;
        var rawLines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var result = new List<SourceLine>(rawLines.Length);

        for (var i = 0; i < rawLines.Length; i++)
        {
            var lineNum = i + 1;
            var raw = rawLines[i];

            var indent = 0;
            while (indent < raw.Length && raw[indent] == ' ')
            {
                indent++;
            }

            if (indent < raw.Length && raw[indent] == '\t')
            {
                throw new YamlParseException("Tab indentation is not allowed in YAML.", lineNum);
            }

            if (indent >= raw.Length)
            {
                continue;
            }

            var stripped = StripInlineComment(raw[indent..]).TrimEnd();
            if (stripped.Length == 0)
            {
                continue;
            }

            if (indent == 0 && (string.Equals(stripped, "---", StringComparison.Ordinal) || string.Equals(stripped, "...", StringComparison.Ordinal)))
            {
                continue;
            }

            result.Add(new SourceLine(lineNum, indent, stripped));
        }

        return result;
    }

    private static YamlNode ParseBlockNode(List<SourceLine> lines, ref int index, int expectedIndent, int depth)
    {
        if (depth > MaxNestingDepth)
        {
            throw new YamlParseException($"Maximum nesting depth ({MaxNestingDepth}) exceeded.", lines[index].LineNumber);
        }

        var first = lines[index];
        if (IsSequenceItem(first.Content))
        {
            return ParseBlockSequence(lines, ref index, expectedIndent, depth);
        }

        if (first.Content[0] is '[' or '{')
        {
            index++;
            return ParseInlineValue(first.Content, first.LineNumber, depth);
        }

        if (TryFindMappingColon(first.Content, out _))
        {
            return ParseBlockMapping(lines, ref index, expectedIndent, depth);
        }

        index++;
        return ParseScalarToken(first.Content, first.LineNumber);
    }

    private static YamlSequenceNode ParseBlockSequence(List<SourceLine> lines, ref int index, int seqIndent, int depth)
    {
        var seq = new YamlSequenceNode(lines[index].LineNumber);

        while (index < lines.Count)
        {
            var line = lines[index];
            if (line.Indent < seqIndent)
            {
                break;
            }

            if (line.Indent > seqIndent)
            {
                throw new YamlParseException($"Unexpected indentation {line.Indent} (expected {seqIndent}) in sequence.", line.LineNumber);
            }

            if (!IsSequenceItem(line.Content))
            {
                break;
            }

            // Advance past '-'
            var afterDashRaw = line.Content.Length > 1 ? line.Content[1..] : string.Empty;
            var extraSpaces = 0;
            while (extraSpaces < afterDashRaw.Length && afterDashRaw[extraSpaces] == ' ')
            {
                extraSpaces++;
            }

            var afterDash = afterDashRaw[extraSpaces..];
            index++;

            if (afterDash.Length == 0)
            {
                if (index < lines.Count && lines[index].Indent > seqIndent)
                {
                    seq.Items.Add(ParseBlockNode(lines, ref index, lines[index].Indent, depth + 1));
                }
                else
                {
                    seq.Items.Add(new YamlScalarNode(null, isQuoted: false, line.LineNumber));
                }

                continue;
            }

            var itemIndent = seqIndent + 1 + extraSpaces;

            if (IsSequenceItem(afterDash))
            {
                // Inline nested sequence: "- - item"
                var synthetic = new SourceLine(line.LineNumber, itemIndent, afterDash);
                var subLines = new List<SourceLine> { synthetic };
                while (index < lines.Count && lines[index].Indent >= itemIndent)
                {
                    subLines.Add(lines[index]);
                    index++;
                }

                var subIdx = 0;
                seq.Items.Add(ParseBlockSequence(subLines, ref subIdx, itemIndent, depth + 1));
                continue;
            }

            if (afterDash[0] is not ('[' or '{') && TryFindMappingColon(afterDash, out var colonIdx))
            {
                // Inline mapping start: "- key: value" followed by sibling keys at itemIndent
                var map = new YamlMappingNode(line.LineNumber);
                ParseMappingEntryFromParts(afterDash, colonIdx, line.LineNumber, itemIndent, lines, ref index, map, depth + 1);
                ParseRemainingMappingEntries(lines, ref index, itemIndent, map, depth + 1);
                seq.Items.Add(map);
                continue;
            }

            seq.Items.Add(ParseInlineValue(afterDash, line.LineNumber, depth + 1));
        }

        return seq;
    }

    private static YamlMappingNode ParseBlockMapping(List<SourceLine> lines, ref int index, int mapIndent, int depth)
    {
        var map = new YamlMappingNode(lines[index].LineNumber);
        ParseRemainingMappingEntries(lines, ref index, mapIndent, map, depth);
        return map;
    }

    private static void ParseRemainingMappingEntries(
        List<SourceLine> lines,
        ref int index,
        int mapIndent,
        YamlMappingNode map,
        int depth)
    {
        while (index < lines.Count)
        {
            var line = lines[index];
            if (line.Indent < mapIndent)
            {
                break;
            }

            if (line.Indent > mapIndent)
            {
                throw new YamlParseException($"Unexpected indentation {line.Indent} (expected {mapIndent}) in mapping.", line.LineNumber);
            }

            if (IsSequenceItem(line.Content))
            {
                break;
            }

            if (!TryFindMappingColon(line.Content, out var colonIdx))
            {
                throw new YamlParseException($"Expected 'key: value' mapping entry, got '{line.Content}'.", line.LineNumber);
            }

            index++;
            ParseMappingEntryFromParts(line.Content, colonIdx, line.LineNumber, mapIndent, lines, ref index, map, depth);
        }
    }

    private static void ParseMappingEntryFromParts(
        string content,
        int colonIdx,
        int lineNumber,
        int keyIndent,
        List<SourceLine> lines,
        ref int index,
        YamlMappingNode map,
        int depth)
    {
        var rawKey = content[..colonIdx].Trim();
        var keyNode = ParseScalarToken(rawKey, lineNumber);
        var key = keyNode.Value ?? string.Empty;
        if (key.Length == 0)
        {
            throw new YamlParseException("Mapping key cannot be empty.", lineNumber);
        }

        var valuePart = colonIdx + 1 < content.Length ? content[(colonIdx + 1)..].Trim() : string.Empty;

        YamlNode valueNode;
        if (valuePart.Length > 0)
        {
            valueNode = ParseInlineValue(valuePart, lineNumber, depth + 1);
        }
        else if (index < lines.Count &&
                 (lines[index].Indent > keyIndent ||
                  (lines[index].Indent == keyIndent && IsSequenceItem(lines[index].Content))))
        {
            valueNode = ParseBlockNode(lines, ref index, lines[index].Indent, depth + 1);
        }
        else
        {
            valueNode = new YamlScalarNode(null, isQuoted: false, lineNumber);
        }

        map.Entries[key] = valueNode;
    }

    private static YamlNode ParseInlineValue(string text, int lineNumber, int depth)
    {
        if (depth > MaxNestingDepth)
        {
            throw new YamlParseException($"Maximum nesting depth ({MaxNestingDepth}) exceeded.", lineNumber);
        }

        var trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return new YamlScalarNode(null, isQuoted: false, lineNumber);
        }

        if (trimmed[0] == '[')
        {
            var pos = 0;
            var seq = ParseFlowSequence(trimmed, ref pos, lineNumber, depth);
            SkipWhitespace(trimmed, ref pos);
            if (pos != trimmed.Length)
            {
                throw new YamlParseException($"Unexpected trailing characters after flow sequence: '{trimmed[pos..]}'.", lineNumber);
            }

            return seq;
        }

        if (trimmed[0] == '{')
        {
            var pos = 0;
            var map = ParseFlowMapping(trimmed, ref pos, lineNumber, depth);
            SkipWhitespace(trimmed, ref pos);
            if (pos != trimmed.Length)
            {
                throw new YamlParseException($"Unexpected trailing characters after flow mapping: '{trimmed[pos..]}'.", lineNumber);
            }

            return map;
        }

        return ParseScalarToken(trimmed, lineNumber);
    }

    private static YamlSequenceNode ParseFlowSequence(string text, ref int pos, int lineNumber, int depth)
    {
        if (depth > MaxNestingDepth)
        {
            throw new YamlParseException($"Maximum nesting depth ({MaxNestingDepth}) exceeded.", lineNumber);
        }

        pos++; // skip '['
        var seq = new YamlSequenceNode(lineNumber);
        SkipWhitespace(text, ref pos);

        if (pos < text.Length && text[pos] == ']')
        {
            pos++;
            return seq;
        }

        while (pos < text.Length)
        {
            SkipWhitespace(text, ref pos);
            if (pos >= text.Length)
            {
                throw new YamlParseException("Unterminated flow sequence '['.", lineNumber);
            }

            if (text[pos] == ']')
            {
                pos++;
                return seq;
            }

            seq.Items.Add(ParseFlowValue(text, ref pos, lineNumber, depth + 1, stopAtColon: false));
            SkipWhitespace(text, ref pos);

            if (pos < text.Length && text[pos] == ',')
            {
                pos++;
                continue;
            }

            if (pos < text.Length && text[pos] == ']')
            {
                pos++;
                return seq;
            }

            throw new YamlParseException($"Expected ',' or ']' in flow sequence at position {pos}.", lineNumber);
        }

        throw new YamlParseException("Unterminated flow sequence '['.", lineNumber);
    }

    private static YamlMappingNode ParseFlowMapping(string text, ref int pos, int lineNumber, int depth)
    {
        if (depth > MaxNestingDepth)
        {
            throw new YamlParseException($"Maximum nesting depth ({MaxNestingDepth}) exceeded.", lineNumber);
        }

        pos++; // skip '{'
        var map = new YamlMappingNode(lineNumber);
        SkipWhitespace(text, ref pos);

        if (pos < text.Length && text[pos] == '}')
        {
            pos++;
            return map;
        }

        while (pos < text.Length)
        {
            SkipWhitespace(text, ref pos);
            if (pos >= text.Length)
            {
                throw new YamlParseException("Unterminated flow mapping '{'.", lineNumber);
            }

            if (text[pos] == '}')
            {
                pos++;
                return map;
            }

            var keyNode = ParseFlowValue(text, ref pos, lineNumber, depth + 1, stopAtColon: true);
            if (keyNode is not YamlScalarNode keyScalar || string.IsNullOrEmpty(keyScalar.Value))
            {
                throw new YamlParseException("Flow mapping key must be a non-empty scalar.", lineNumber);
            }

            SkipWhitespace(text, ref pos);
            if (pos >= text.Length || text[pos] != ':')
            {
                throw new YamlParseException($"Expected ':' after flow mapping key '{keyScalar.Value}'.", lineNumber);
            }

            pos++; // skip ':'
            SkipWhitespace(text, ref pos);
            var valNode = ParseFlowValue(text, ref pos, lineNumber, depth + 1, stopAtColon: false);
            map.Entries[keyScalar.Value] = valNode;

            SkipWhitespace(text, ref pos);
            if (pos < text.Length && text[pos] == ',')
            {
                pos++;
                continue;
            }

            if (pos < text.Length && text[pos] == '}')
            {
                pos++;
                return map;
            }

            throw new YamlParseException($"Expected ',' or '}}' in flow mapping at position {pos}.", lineNumber);
        }

        throw new YamlParseException("Unterminated flow mapping '{'.", lineNumber);
    }

    private static YamlNode ParseFlowValue(string text, ref int pos, int lineNumber, int depth, bool stopAtColon)
    {
        SkipWhitespace(text, ref pos);
        if (pos >= text.Length)
        {
            return new YamlScalarNode(null, isQuoted: false, lineNumber);
        }

        if (text[pos] == '[')
        {
            return ParseFlowSequence(text, ref pos, lineNumber, depth);
        }

        if (text[pos] == '{')
        {
            return ParseFlowMapping(text, ref pos, lineNumber, depth);
        }

        if (text[pos] == '"')
        {
            var str = ReadDoubleQuotedString(text, ref pos, lineNumber);
            return new YamlScalarNode(str, isQuoted: true, lineNumber);
        }

        if (text[pos] == '\'')
        {
            var str = ReadSingleQuotedString(text, ref pos, lineNumber);
            return new YamlScalarNode(str, isQuoted: true, lineNumber);
        }

        var start = pos;
        while (pos < text.Length)
        {
            var c = text[pos];
            if (c is ',' or ']' or '}')
            {
                break;
            }

            if (stopAtColon && c == ':')
            {
                break;
            }

            pos++;
        }

        var raw = text[start..pos].Trim();
        return new YamlScalarNode(raw, isQuoted: false, lineNumber);
    }

    private static YamlScalarNode ParseScalarToken(string raw, int lineNumber)
    {
        var trimmed = raw.Trim();
        if (trimmed.Length == 0)
        {
            return new YamlScalarNode(null, isQuoted: false, lineNumber);
        }

        if (trimmed[0] == '"')
        {
            var pos = 0;
            var val = ReadDoubleQuotedString(trimmed, ref pos, lineNumber);
            SkipWhitespace(trimmed, ref pos);
            if (pos != trimmed.Length)
            {
                throw new YamlParseException($"Unexpected characters after closing quote: '{trimmed[pos..]}'.", lineNumber);
            }

            return new YamlScalarNode(val, isQuoted: true, lineNumber);
        }

        if (trimmed[0] == '\'')
        {
            var pos = 0;
            var val = ReadSingleQuotedString(trimmed, ref pos, lineNumber);
            SkipWhitespace(trimmed, ref pos);
            if (pos != trimmed.Length)
            {
                throw new YamlParseException($"Unexpected characters after closing single quote: '{trimmed[pos..]}'.", lineNumber);
            }

            return new YamlScalarNode(val, isQuoted: true, lineNumber);
        }

        return new YamlScalarNode(trimmed, isQuoted: false, lineNumber);
    }

    private static string ReadDoubleQuotedString(string text, ref int pos, int lineNumber)
    {
        pos++; // skip opening '"'
        var sb = new StringBuilder();
        while (pos < text.Length)
        {
            var c = text[pos++];
            if (c == '"')
            {
                return sb.ToString();
            }

            if (c == '\\')
            {
                if (pos >= text.Length)
                {
                    throw new YamlParseException("Unterminated escape sequence in double-quoted string.", lineNumber);
                }

                var esc = text[pos++];
                switch (esc)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u':
                        if (pos + 4 > text.Length ||
                            !int.TryParse(text.AsSpan(pos, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var codePoint))
                        {
                            throw new YamlParseException("Invalid \\uXXXX escape in double-quoted string.", lineNumber);
                        }

                        sb.Append((char)codePoint);
                        pos += 4;
                        break;
                    default:
                        sb.Append(esc);
                        break;
                }
            }
            else
            {
                sb.Append(c);
            }
        }

        throw new YamlParseException("Unterminated double-quoted string.", lineNumber);
    }

    private static string ReadSingleQuotedString(string text, ref int pos, int lineNumber)
    {
        pos++; // skip opening '\''
        var sb = new StringBuilder();
        while (pos < text.Length)
        {
            var c = text[pos++];
            if (c == '\'')
            {
                if (pos < text.Length && text[pos] == '\'')
                {
                    sb.Append('\'');
                    pos++;
                    continue;
                }

                return sb.ToString();
            }

            sb.Append(c);
        }

        throw new YamlParseException("Unterminated single-quoted string.", lineNumber);
    }

    private static bool IsSequenceItem(string content) =>
        content.Length == 1
            ? content[0] == '-'
            : content.Length > 1 && content[0] == '-' && content[1] == ' ';

    private static bool TryFindMappingColon(string content, out int colonIndex)
    {
        var inSingle = false;
        var inDouble = false;
        var bracketDepth = 0;
        var braceDepth = 0;

        for (var i = 0; i < content.Length; i++)
        {
            var c = content[i];
            if (inDouble)
            {
                if (c == '\\' && i + 1 < content.Length)
                {
                    i++;
                }
                else if (c == '"')
                {
                    inDouble = false;
                }

                continue;
            }

            if (inSingle)
            {
                if (c == '\'' && i + 1 < content.Length && content[i + 1] == '\'')
                {
                    i++;
                }
                else if (c == '\'')
                {
                    inSingle = false;
                }

                continue;
            }

            switch (c)
            {
                case '"': inDouble = true; break;
                case '\'': inSingle = true; break;
                case '[': bracketDepth++; break;
                case ']': if (bracketDepth > 0) bracketDepth--; break;
                case '{': braceDepth++; break;
                case '}': if (braceDepth > 0) braceDepth--; break;
                case ':' when bracketDepth == 0 && braceDepth == 0:
                    if (i + 1 == content.Length || content[i + 1] == ' ')
                    {
                        colonIndex = i;
                        return true;
                    }

                    break;
            }
        }

        colonIndex = -1;
        return false;
    }

    private static string StripInlineComment(string line)
    {
        var inSingle = false;
        var inDouble = false;

        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (inDouble)
            {
                if (c == '\\' && i + 1 < line.Length)
                {
                    i++;
                }
                else if (c == '"')
                {
                    inDouble = false;
                }

                continue;
            }

            if (inSingle)
            {
                if (c == '\'' && i + 1 < line.Length && line[i + 1] == '\'')
                {
                    i++;
                }
                else if (c == '\'')
                {
                    inSingle = false;
                }

                continue;
            }

            if (c == '"')
            {
                inDouble = true;
            }
            else if (c == '\'')
            {
                inSingle = true;
            }
            else if (c == '#' && (i == 0 || char.IsWhiteSpace(line[i - 1])))
            {
                return line[..i];
            }
        }

        return line;
    }

    private static void SkipWhitespace(string text, ref int pos)
    {
        while (pos < text.Length && char.IsWhiteSpace(text[pos]))
        {
            pos++;
        }
    }
}
