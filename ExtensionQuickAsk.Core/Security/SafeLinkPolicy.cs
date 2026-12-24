using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using ExtensionQuickAsk.Core.Localization;

namespace ExtensionQuickAsk.Core.Security;

public enum SafeLinkDecision
{
    Allowed = 0,
    Rewritten = 1,
    Blocked = 2,
}

public sealed record SafeLinkValidationResult(
    SafeLinkDecision Decision,
    string? NormalizedUrl,
    string OriginalUrl,
    string? BlockReason = null)
{
    public bool IsAllowed => Decision is SafeLinkDecision.Allowed or SafeLinkDecision.Rewritten;
}

public sealed record SafeLinkDiagnostic(
    string OriginalUrl,
    SafeLinkDecision Decision,
    string? NormalizedUrl,
    string? Reason);

public sealed record MarkdownLinkSanitizationResult(
    string SanitizedMarkdown,
    IReadOnlyList<SafeLinkDiagnostic> Diagnostics)
{
    public int BlockedCount => Diagnostics.Count(static d => d.Decision == SafeLinkDecision.Blocked);

    public int RewrittenCount => Diagnostics.Count(static d => d.Decision == SafeLinkDecision.Rewritten);
}

/// <summary>
/// Enforces the mandatory link whitelist across all rendering paths (Spec 12.2):
/// only <c>http</c>, <c>https</c>, and clean <c>mailto</c> (query parameters stripped) are clickable.
/// All other schemes, relative links, malformed/control/oversized URLs, and encoded or homoglyph
/// scheme bypasses are downgraded to non-clickable plain text.
/// </summary>
public static partial class SafeLinkPolicy
{
    public const int MaxUrlLength = 2048;

    public static SafeLinkValidationResult ValidateLink(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return new SafeLinkValidationResult(
                SafeLinkDecision.Blocked,
                null,
                rawUrl ?? string.Empty,
                CoreStrings.LinkBlockedMalformedReason);
        }

        var trimmed = rawUrl.Trim();
        if (trimmed.Length > MaxUrlLength)
        {
            return new SafeLinkValidationResult(
                SafeLinkDecision.Blocked,
                null,
                trimmed,
                CoreStrings.LinkBlockedTooLongReason(MaxUrlLength));
        }

        // Reject control characters, whitespace inside URL, zero-width / BiDi override characters
        if (ContainsDisallowedCharacters(trimmed))
        {
            return new SafeLinkValidationResult(
                SafeLinkDecision.Blocked,
                null,
                trimmed,
                CoreStrings.LinkBlockedMalformedReason);
        }

        // Reject protocol-relative URLs (//evil.com) and relative paths (/path, ./path, ../path, #anchor)
        if (trimmed.StartsWith("//", StringComparison.Ordinal) ||
            trimmed.StartsWith('/') ||
            trimmed.StartsWith('\\') ||
            trimmed.StartsWith("./", StringComparison.Ordinal) ||
            trimmed.StartsWith("../", StringComparison.Ordinal) ||
            trimmed.StartsWith('#'))
        {
            return new SafeLinkValidationResult(
                SafeLinkDecision.Blocked,
                null,
                trimmed,
                CoreStrings.LinkBlockedRelativeReason);
        }

        // Check for HTML entity or percent-encoded scheme obfuscation before parsing (e.g. java%73cript:, &#106;avascript:)
        var decodedForSchemeCheck = DecodeForSchemeInspection(trimmed);
        if (ContainsDisallowedCharacters(decodedForSchemeCheck))
        {
            return new SafeLinkValidationResult(
                SafeLinkDecision.Blocked,
                null,
                trimmed,
                CoreStrings.LinkBlockedMalformedReason);
        }

        // Handle bare www.example.com autolinks -> https://www.example.com
        if (trimmed.StartsWith("www.", StringComparison.OrdinalIgnoreCase) &&
            !HasColonBeforeSlashOrEnd(decodedForSchemeCheck))
        {
            var candidate = "https://" + trimmed;
            if (candidate.Length <= MaxUrlLength &&
                Uri.TryCreate(candidate, UriKind.Absolute, out var wwwUri) &&
                string.Equals(wwwUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(wwwUri.Host) &&
                wwwUri.Host.Contains('.', StringComparison.Ordinal))
            {
                return new SafeLinkValidationResult(SafeLinkDecision.Rewritten, wwwUri.AbsoluteUri, trimmed);
            }

            return new SafeLinkValidationResult(
                SafeLinkDecision.Blocked,
                null,
                trimmed,
                CoreStrings.LinkBlockedMalformedReason);
        }

        // Inspect scheme token before first ':'
        var colonIdx = decodedForSchemeCheck.IndexOf(':');
        if (colonIdx <= 0)
        {
            return new SafeLinkValidationResult(
                SafeLinkDecision.Blocked,
                null,
                trimmed,
                CoreStrings.LinkBlockedRelativeReason);
        }

        var rawScheme = decodedForSchemeCheck[..colonIdx];
        // Strict ASCII scheme check catches Unicode homoglyphs (e.g. Cyrillic 'а' or fullwidth chars)
        for (var i = 0; i < rawScheme.Length; i++)
        {
            var c = rawScheme[i];
            var valid = i == 0
                ? char.IsAsciiLetter(c)
                : (char.IsAsciiLetterOrDigit(c) || c is '+' or '-' or '.');
            if (!valid)
            {
                return new SafeLinkValidationResult(
                    SafeLinkDecision.Blocked,
                    null,
                    trimmed,
                    CoreStrings.LinkBlockedMalformedReason);
            }
        }

        // Also ensure original raw URL had no percent-encoded or entity-encoded scheme prefix
        var origColonIdx = trimmed.IndexOf(':');
        if (origColonIdx != colonIdx || !string.Equals(trimmed[..origColonIdx], rawScheme, StringComparison.Ordinal))
        {
            return new SafeLinkValidationResult(
                SafeLinkDecision.Blocked,
                null,
                trimmed,
                CoreStrings.LinkBlockedSchemeReason(rawScheme.ToLowerInvariant()));
        }

        var schemeLower = rawScheme.ToLowerInvariant();
        if (schemeLower is "http" or "https")
        {
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var httpUri) ||
                (!string.Equals(httpUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
                 !string.Equals(httpUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) ||
                string.IsNullOrWhiteSpace(httpUri.Host))
            {
                return new SafeLinkValidationResult(
                    SafeLinkDecision.Blocked,
                    null,
                    trimmed,
                    CoreStrings.LinkBlockedMalformedReason);
            }

            return new SafeLinkValidationResult(SafeLinkDecision.Allowed, httpUri.AbsoluteUri, trimmed);
        }

        if (schemeLower == "mailto")
        {
            return ValidateAndCleanMailto(trimmed);
        }

        return new SafeLinkValidationResult(
            SafeLinkDecision.Blocked,
            null,
            trimmed,
            CoreStrings.LinkBlockedSchemeReason(schemeLower));
    }

    /// <summary>
    /// Sanitizes all Markdown links outside fenced code blocks and inline code spans while preserving
    /// image syntax (<c>![alt](...)</c>) untouched so local cached PNG images continue to render.
    /// </summary>
    public static MarkdownLinkSanitizationResult SanitizeMarkdownLinks(string? markdown)
    {
        if (string.IsNullOrEmpty(markdown))
        {
            return new MarkdownLinkSanitizationResult(string.Empty, []);
        }

        var diagnostics = new List<SafeLinkDiagnostic>();
        var normalized = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var lines = normalized.Split('\n');
        var result = new StringBuilder(normalized.Length + 32);

        var inFence = false;
        var fenceChar = '\0';
        var fenceLen = 0;

        for (var lineIdx = 0; lineIdx < lines.Length; lineIdx++)
        {
            if (lineIdx > 0)
            {
                result.Append('\n');
            }

            var line = lines[lineIdx];
            if (TryUpdateFenceState(line, ref inFence, ref fenceChar, ref fenceLen))
            {
                result.Append(line);
                continue;
            }

            if (inFence)
            {
                result.Append(line);
                continue;
            }

            // Check reference link definitions: [label]: url "optional title"
            if (TrySanitizeReferenceDefinition(line, diagnostics, out var sanitizedRefLine))
            {
                result.Append(sanitizedRefLine);
                continue;
            }

            result.Append(SanitizeInlineLine(line, diagnostics));
        }

        return new MarkdownLinkSanitizationResult(result.ToString(), diagnostics);
    }

    private static SafeLinkValidationResult ValidateAndCleanMailto(string rawMailto)
    {
        // Strip everything after '?' or '#' per Spec 12.2 (keep recipient only)
        var afterScheme = rawMailto["mailto:".Length..];
        var queryOrFragIdx = afterScheme.IndexOfAny(['?', '#']);
        var hasQueryOrFrag = queryOrFragIdx >= 0;
        var recipient = hasQueryOrFrag ? afterScheme[..queryOrFragIdx] : afterScheme;

        if (string.IsNullOrWhiteSpace(recipient) ||
            recipient.Length > 320 ||
            !MailtoRecipientRegex().IsMatch(recipient))
        {
            return new SafeLinkValidationResult(
                SafeLinkDecision.Blocked,
                null,
                rawMailto,
                CoreStrings.LinkBlockedMalformedReason);
        }

        var clean = $"mailto:{recipient}";
        return hasQueryOrFrag
            ? new SafeLinkValidationResult(SafeLinkDecision.Rewritten, clean, rawMailto, "mailto_query_stripped")
            : new SafeLinkValidationResult(SafeLinkDecision.Allowed, clean, rawMailto);
    }

    private static bool TrySanitizeReferenceDefinition(
        string line,
        List<SafeLinkDiagnostic> diagnostics,
        out string sanitizedLine)
    {
        sanitizedLine = line;
        var match = ReferenceLinkDefRegex().Match(line);
        if (!match.Success)
        {
            return false;
        }

        var indent = match.Groups[1].Value;
        var label = match.Groups[2].Value;
        var rawTarget = match.Groups[3].Value;
        var unwrapped = rawTarget.Length >= 2 && rawTarget[0] == '<' && rawTarget[^1] == '>'
            ? rawTarget[1..^1]
            : rawTarget;
        var trailing = match.Groups[4].Value;

        var validation = ValidateLink(unwrapped);
        if (validation.Decision == SafeLinkDecision.Allowed)
        {
            return true;
        }

        diagnostics.Add(new SafeLinkDiagnostic(unwrapped, validation.Decision, validation.NormalizedUrl, validation.BlockReason));

        if (validation.Decision == SafeLinkDecision.Rewritten && validation.NormalizedUrl is not null)
        {
            sanitizedLine = $"{indent}[{label}]: {validation.NormalizedUrl}{trailing}";
            return true;
        }

        // Blocked reference definition: neutralize into non-link plain text
        sanitizedLine = $"{indent}{label}: {FormatNonClickableUrl(unwrapped)}";
        return true;
    }

    private static string SanitizeInlineLine(string line, List<SafeLinkDiagnostic> diagnostics)
    {
        if (!line.Contains('[', StringComparison.Ordinal) &&
            !line.Contains('<', StringComparison.Ordinal) &&
            !line.Contains(':', StringComparison.Ordinal))
        {
            return line;
        }

        var sb = new StringBuilder(line.Length + 16);
        var i = 0;
        var len = line.Length;

        while (i < len)
        {
            // 1. Preserve inline code spans verbatim (exact backtick run length)
            if (line[i] == '`')
            {
                var tickStart = i;
                while (i < len && line[i] == '`')
                {
                    i++;
                }

                var tickLen = i - tickStart;
                var closeIdx = FindClosingBackticks(line, i, tickLen);
                if (closeIdx >= 0)
                {
                    var end = closeIdx + tickLen;
                    sb.Append(line, tickStart, end - tickStart);
                    i = end;
                }
                else
                {
                    sb.Append(line, tickStart, tickLen);
                }

                continue;
            }

            // 2. Preserve Markdown image syntax ![alt](dest) untouched
            if (line[i] == '!' && i + 1 < len && line[i + 1] == '[' &&
                TryParseBracketLink(line, i + 1, out _, out _, out _, out var imgEnd))
            {
                sb.Append(line, i, imgEnd - i);
                i = imgEnd;
                continue;
            }

            // 3. Handle Markdown inline link [text](dest "title")
            if (line[i] == '[' &&
                TryParseBracketLink(line, i, out var linkText, out var rawDest, out var titlePart, out var linkEnd))
            {
                var validation = ValidateLink(rawDest);
                if (validation.Decision == SafeLinkDecision.Allowed)
                {
                    sb.Append(line, i, linkEnd - i);
                }
                else if (validation.Decision == SafeLinkDecision.Rewritten && validation.NormalizedUrl is not null)
                {
                    diagnostics.Add(new SafeLinkDiagnostic(rawDest, validation.Decision, validation.NormalizedUrl, validation.BlockReason));
                    sb.Append('[').Append(linkText).Append("](").Append(validation.NormalizedUrl);
                    if (!string.IsNullOrEmpty(titlePart))
                    {
                        sb.Append(' ').Append(titlePart);
                    }

                    sb.Append(')');
                }
                else
                {
                    diagnostics.Add(new SafeLinkDiagnostic(rawDest, SafeLinkDecision.Blocked, null, validation.BlockReason));
                    sb.Append(linkText).Append(" (").Append(FormatNonClickableUrl(rawDest)).Append(')');
                }

                i = linkEnd;
                continue;
            }

            // 4. Handle angle-bracket autolink <scheme:...>
            if (line[i] == '<')
            {
                var close = line.IndexOf('>', i + 1);
                if (close > i + 1)
                {
                    var inner = line[(i + 1)..close];
                    if (LooksLikeAngleAutolink(inner))
                    {
                        var validation = ValidateLink(inner);
                        if (validation.Decision == SafeLinkDecision.Allowed)
                        {
                            sb.Append(line, i, close - i + 1);
                        }
                        else if (validation.Decision == SafeLinkDecision.Rewritten && validation.NormalizedUrl is not null)
                        {
                            diagnostics.Add(new SafeLinkDiagnostic(inner, validation.Decision, validation.NormalizedUrl, validation.BlockReason));
                            sb.Append('<').Append(validation.NormalizedUrl).Append('>');
                        }
                        else
                        {
                            diagnostics.Add(new SafeLinkDiagnostic(inner, SafeLinkDecision.Blocked, null, validation.BlockReason));
                            sb.Append(FormatNonClickableUrl(inner));
                        }

                        i = close + 1;
                        continue;
                    }
                }
            }

            // 5. Neutralize bare dangerous scheme tokens in prose (e.g. file:///C:/cmd.exe, javascript:alert(1))
            if (IsWordBoundaryBefore(line, i))
            {
                var bareMatch = BareDangerousSchemeRegex().Match(line, i);
                if (bareMatch.Success && bareMatch.Index == i)
                {
                    var rawBare = bareMatch.Value;
                    var validation = ValidateLink(rawBare);
                    if (!validation.IsAllowed)
                    {
                        diagnostics.Add(new SafeLinkDiagnostic(rawBare, SafeLinkDecision.Blocked, null, validation.BlockReason));
                        sb.Append(FormatNonClickableUrl(rawBare));
                        i += rawBare.Length;
                        continue;
                    }
                }
            }

            sb.Append(line[i]);
            i++;
        }

        return sb.ToString();
    }

    private static bool TryParseBracketLink(
        string line,
        int openBracketIndex,
        out string linkText,
        out string destination,
        out string titlePart,
        out int endIndex)
    {
        linkText = string.Empty;
        destination = string.Empty;
        titlePart = string.Empty;
        endIndex = openBracketIndex;

        var len = line.Length;
        var depth = 0;
        var closeBracket = -1;
        for (var j = openBracketIndex; j < len; j++)
        {
            if (line[j] == '\\' && j + 1 < len)
            {
                j++;
                continue;
            }

            if (line[j] == '[')
            {
                depth++;
            }
            else if (line[j] == ']')
            {
                depth--;
                if (depth == 0)
                {
                    closeBracket = j;
                    break;
                }
            }
        }

        if (closeBracket < 0 || closeBracket + 1 >= len || line[closeBracket + 1] != '(')
        {
            return false;
        }

        var pos = closeBracket + 2;
        while (pos < len && (line[pos] == ' ' || line[pos] == '\t'))
        {
            pos++;
        }

        if (pos >= len)
        {
            return false;
        }

        string rawDest;
        if (line[pos] == '<')
        {
            var angleEnd = line.IndexOf('>', pos + 1);
            if (angleEnd < 0)
            {
                return false;
            }

            rawDest = line[(pos + 1)..angleEnd];
            pos = angleEnd + 1;
        }
        else
        {
            var destStart = pos;
            var parenDepth = 0;
            while (pos < len)
            {
                var c = line[pos];
                if (c == '\\' && pos + 1 < len)
                {
                    pos += 2;
                    continue;
                }

                if (c == '(')
                {
                    parenDepth++;
                }
                else if (c == ')')
                {
                    if (parenDepth == 0)
                    {
                        break;
                    }

                    parenDepth--;
                }
                else if (c is ' ' or '\t' && parenDepth == 0)
                {
                    break;
                }

                pos++;
            }

            rawDest = line[destStart..pos];
        }

        while (pos < len && (line[pos] == ' ' || line[pos] == '\t'))
        {
            pos++;
        }

        var titleStart = pos;
        if (pos < len && line[pos] is '"' or '\'')
        {
            var quote = line[pos++];
            while (pos < len)
            {
                if (line[pos] == '\\' && pos + 1 < len)
                {
                    pos += 2;
                    continue;
                }

                if (line[pos] == quote)
                {
                    pos++;
                    break;
                }

                pos++;
            }

            titlePart = line[titleStart..pos];
            while (pos < len && (line[pos] == ' ' || line[pos] == '\t'))
            {
                pos++;
            }
        }

        if (pos >= len || line[pos] != ')')
        {
            return false;
        }

        linkText = line[(openBracketIndex + 1)..closeBracket];
        destination = rawDest;
        endIndex = pos + 1;
        return true;
    }

    private static bool LooksLikeAngleAutolink(string inner)
    {
        if (string.IsNullOrWhiteSpace(inner) || inner.Contains('<', StringComparison.Ordinal))
        {
            return false;
        }

        // Skip obvious HTML tags like <br/>, <kbd>, </sub>, <details>, <span style="...">
        if (inner.StartsWith('/') || !inner.Contains(':', StringComparison.Ordinal))
        {
            return false;
        }

        // If whitespace appears before ':', it's an HTML attribute tag like <a href="..."> or <span style="color:red">
        var colonIdx = inner.IndexOf(':');
        var spaceIdx = inner.IndexOfAny([' ', '\t']);
        return spaceIdx < 0 || colonIdx < spaceIdx;
    }

    private static string FormatNonClickableUrl(string rawUrl)
    {
        // Wrapping in inline code guarantees neither CmdPal's MarkdownTextBlock nor Markdig autolink
        // can re-linkify the blocked target; double backticks handle URLs containing a literal backtick.
        var clean = rawUrl.Replace('\r', ' ').Replace('\n', ' ');
        return clean.Contains('`', StringComparison.Ordinal)
            ? $"`` {clean} ``"
            : $"`{clean}`";
    }

    private static bool ContainsDisallowedCharacters(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsControl(c) || char.IsWhiteSpace(c))
            {
                return true;
            }

            // Zero-width, BOM, and BiDi override characters
            if (c is '\u200B' or '\u200C' or '\u200D' or '\uFEFF' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069'))
            {
                return true;
            }
        }

        return false;
    }

    private static string DecodeForSchemeInspection(string raw)
    {
        var htmlDecoded = raw.Contains('&', StringComparison.Ordinal) ? WebUtility.HtmlDecode(raw) : raw;
        if (!htmlDecoded.Contains('%', StringComparison.Ordinal))
        {
            return htmlDecoded;
        }

        try
        {
            return Uri.UnescapeDataString(htmlDecoded);
        }
        catch (UriFormatException)
        {
            return htmlDecoded;
        }
    }

    private static bool HasColonBeforeSlashOrEnd(string text)
    {
        var colon = text.IndexOf(':');
        if (colon < 0)
        {
            return false;
        }

        var slash = text.IndexOf('/');
        return slash < 0 || colon < slash;
    }

    private static bool IsWordBoundaryBefore(string line, int index)
    {
        if (index == 0)
        {
            return true;
        }

        var prev = line[index - 1];
        return !char.IsLetterOrDigit(prev) && prev is not '_' and not '-' and not '/';
    }

    private static int FindClosingBackticks(string line, int start, int tickLen)
    {
        var i = start;
        var len = line.Length;
        while (i < len)
        {
            if (line[i] == '`')
            {
                var runStart = i;
                while (i < len && line[i] == '`')
                {
                    i++;
                }

                if (i - runStart == tickLen)
                {
                    return runStart;
                }
            }
            else
            {
                i++;
            }
        }

        return -1;
    }

    private static bool TryUpdateFenceState(string line, ref bool inFence, ref char fenceChar, ref int fenceLen)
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

        if (!inFence)
        {
            // Backtick info strings cannot contain backticks
            if (ch == '`' && line[(idx + count)..].Contains('`', StringComparison.Ordinal))
            {
                return false;
            }

            inFence = true;
            fenceChar = ch;
            fenceLen = count;
            return true;
        }

        if (ch == fenceChar && count >= fenceLen && string.IsNullOrWhiteSpace(line[(idx + count)..]))
        {
            inFence = false;
            fenceChar = '\0';
            fenceLen = 0;
            return true;
        }

        return false;
    }

    [GeneratedRegex(@"^([ \t]{0,3})\[([^\]]+)\]:[ \t]+(\S+)(.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex ReferenceLinkDefRegex();

    [GeneratedRegex(@"^[A-Za-z0-9.!#$%&'*+/=?^_`{|}~-]+@[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?)+$", RegexOptions.CultureInvariant)]
    private static partial Regex MailtoRecipientRegex();

    [GeneratedRegex(@"(?:javascript|vbscript|data|file|ms-settings|shell):[^\s\)\]>""']+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BareDangerousSchemeRegex();
}
