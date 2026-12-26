using System.Globalization;
using System.Net;
using System.Text;
using ExtensionQuickAsk.Core.Localization;

namespace ExtensionQuickAsk.Core.Services;

public enum MarkdownImageSourceKind
{
    RemoteHttp = 0,
    LocalFile = 1,
    DataUriCached = 2,
    DataUriInline = 3,
    MermaidDiagram = 4,
    RemoteCached = 5,
}

public sealed record MarkdownImageOptions(
    int DefaultMaxWidth = 680,
    int DefaultMaxHeight = 0)
{
    public static MarkdownImageOptions Default { get; } = new();
}

public sealed record ExtractedMarkdownImage(
    int Index,
    string AltText,
    string OriginalSource,
    string NormalizedMarkdownUri,
    string? LocalFilePath,
    string? CleanRemoteUrl,
    MarkdownImageSourceKind SourceKind,
    int TurnIndex = 0,
    string? LinkHref = null,
    int? WidthHint = null,
    int? HeightHint = null,
    RemoteImageLoadState LoadState = RemoteImageLoadState.NotRequested,
    string? LoadError = null);

/// <summary>
/// Normalizes and extracts Markdown &amp; HTML images for PowerToys Command Palette's
/// <c>MarkdownContent</c> while preserving fenced code blocks, inline code spans, and
/// incomplete streaming fragments verbatim.
/// </summary>
public static class MarkdownImageProcessor
{
    public static string ImageOutputSystemHint => CoreStrings.ImageOutputSystemHint;

    private static readonly string[] ImageIntentSubstrings =
    [
        "图片", "照片", "配图", "插图", "示例图", "看图", "贴图", "图链",
        "画图", "画一张", "画个", "生成图", "示意图", "架构图", "流程图", "图表",
        "表情包", "头像", "海报", "壁纸", "二维码",
        "data:image", "<img", "![",
    ];

    private static readonly HashSet<string> ImageIntentEnglishWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "image", "images", "photo", "photos", "picture", "pictures",
        "diagram", "diagrams", "illustration", "illustrations",
        "flowchart", "infographic", "screenshot", "screenshots",
        "svg", "png", "jpg", "jpeg", "webp", "gif",
        "logo", "banner", "poster", "wallpaper", "qrcode",
    };

    /// <summary>
    /// Determines whether <see cref="ImageOutputSystemHint"/> should be injected into the system prompt
    /// for a turn, avoiding unnecessary prompt token overhead on plain text or coding queries.
    /// </summary>
    public static bool ShouldInjectImageOutputHint(string? latestUserPrompt, bool hasActiveWebTools)
    {
        if (hasActiveWebTools)
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(latestUserPrompt))
        {
            return false;
        }

        foreach (var keyword in ImageIntentSubstrings)
        {
            if (latestUserPrompt.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        var span = latestUserPrompt.AsSpan();
        var wordStart = -1;
        for (var i = 0; i <= span.Length; i++)
        {
            var isAsciiLetter = i < span.Length && char.IsAsciiLetter(span[i]);
            if (isAsciiLetter)
            {
                if (wordStart < 0)
                {
                    wordStart = i;
                }
            }
            else if (wordStart >= 0)
            {
                var word = latestUserPrompt.Substring(wordStart, i - wordStart);
                if (ImageIntentEnglishWords.Contains(word))
                {
                    return true;
                }

                wordStart = -1;
            }
        }

        return false;
    }

    private const int MinExplicitDimensionPx = 16;
    private const int SmallIconActionBarThresholdPx = 80;
    private const int MaxPictureLookaheadChars = 4096;

    private static readonly HashSet<string> SafeImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp", ".ico", ".svg", ".tif", ".tiff", ".avif",
    };

    private static readonly HashSet<string> BadgeHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "img.shields.io",
        "shields.io",
        "badgen.net",
        "flat.badgen.net",
        "codecov.io",
        "badge.fury.io",
        "coveralls.io",
        "api.travis-ci.org",
        "travis-ci.org",
        "github.com",
    };

    public static string NormalizeForCmdPal(
        string? markdown,
        MarkdownImageOptions? options = null,
        Func<string, string?>? dataUriToLocalFile = null,
        Func<RemoteImageRequest, RemoteImageResolution>? remoteImageResolver = null)
    {
        if (string.IsNullOrEmpty(markdown))
        {
            return markdown ?? string.Empty;
        }

        if (!MayContainImages(markdown))
        {
            return markdown;
        }

        var opts = options ?? MarkdownImageOptions.Default;
        var (normalized, _) = ProcessMarkdown(
            markdown,
            opts,
            dataUriToLocalFile,
            remoteImageResolver,
            localPathMetadataLookup: null,
            collectImages: false,
            turnIndex: 0,
            streamingTextPlaceholdersOnly: false);
        return normalized;
    }

    /// <summary>
    /// Pre-warms remote image downloads and Data-URI cache during active streaming while emitting
    /// zero-<c>InlineUIContainer</c> inline status text in place of complete images (preventing
    /// WinUI 3 <c>MarkdownTextBlock</c> <c>LayoutCycleException 0x802B0014</c> from repeated
    /// async <c>Image</c> teardown during streaming mutations). Incomplete streaming fragments
    /// remain untouched verbatim.
    /// </summary>
    public static string ReplaceImagesWithStreamingStatus(
        string? markdown,
        MarkdownImageOptions? options = null,
        Func<string, string?>? dataUriToLocalFile = null,
        Func<RemoteImageRequest, RemoteImageResolution>? remoteImageResolver = null)
    {
        if (string.IsNullOrEmpty(markdown))
        {
            return markdown ?? string.Empty;
        }

        if (!MayContainImages(markdown))
        {
            return markdown;
        }

        var opts = options ?? MarkdownImageOptions.Default;
        var (normalized, _) = ProcessMarkdown(
            markdown,
            opts,
            dataUriToLocalFile,
            remoteImageResolver,
            localPathMetadataLookup: null,
            collectImages: false,
            turnIndex: 0,
            streamingTextPlaceholdersOnly: true);
        return normalized;
    }

    public static IReadOnlyList<ExtractedMarkdownImage> ExtractAllImages(
        string? markdown,
        MarkdownImageOptions? options = null,
        Func<string, string?>? dataUriToLocalFile = null,
        int turnIndex = 0,
        Func<string, RemoteImagePathMetadata?>? localPathMetadataLookup = null)
    {
        if (string.IsNullOrWhiteSpace(markdown) || !MayContainImages(markdown))
        {
            return [];
        }

        var opts = options ?? MarkdownImageOptions.Default;
        var (_, images) = ProcessMarkdown(
            markdown,
            opts,
            dataUriToLocalFile,
            remoteImageResolver: null,
            localPathMetadataLookup: localPathMetadataLookup,
            collectImages: true,
            turnIndex);
        return images;
    }

    public static bool IsSafeImageFileExtension(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var ext = Path.GetExtension(path.Trim());
        return !string.IsNullOrEmpty(ext) && SafeImageExtensions.Contains(ext);
    }

    public static bool IsMermaidLoadingPlaceholderPath(string? localPath)
    {
        if (string.IsNullOrWhiteSpace(localPath))
        {
            return false;
        }

        var fileName = Path.GetFileName(localPath.Trim());
        return fileName.StartsWith("ph_mermaid_load_", StringComparison.OrdinalIgnoreCase);
    }

    public static string StripCmdPalHints(string? rawUri)
    {
        if (string.IsNullOrWhiteSpace(rawUri))
        {
            return string.Empty;
        }

        var uri = rawUri.Trim();
        if (uri.Length >= 2 && uri[0] == '<' && uri[^1] == '>')
        {
            uri = uri[1..^1].Trim();
        }

        var hashIndex = uri.IndexOf('#');
        var fragment = hashIndex >= 0 ? uri[hashIndex..] : string.Empty;
        var withoutFragment = hashIndex >= 0 ? uri[..hashIndex] : uri;

        var queryIndex = withoutFragment.IndexOf('?');
        if (queryIndex < 0)
        {
            return uri;
        }

        var basePart = withoutFragment[..queryIndex];
        var queryPart = withoutFragment[(queryIndex + 1)..];
        if (string.IsNullOrEmpty(queryPart))
        {
            return basePart + fragment;
        }

        var kept = new List<string>();
        foreach (var pair in queryPart.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eqIdx = pair.IndexOf('=');
            var key = eqIdx >= 0 ? pair[..eqIdx] : pair;
            if (key.StartsWith("--x-cmdpal-", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            kept.Add(pair);
        }

        if (kept.Count == 0)
        {
            return basePart + fragment;
        }

        return $"{basePart}?{string.Join('&', kept)}{fragment}";
    }

    public static bool TryParseStandaloneImageLine(
        string line,
        out ExtractedMarkdownImage? image,
        MarkdownImageOptions? options = null,
        Func<string, string?>? dataUriToLocalFile = null,
        Func<string, RemoteImagePathMetadata?>? localPathMetadataLookup = null)
    {
        image = null;
        if (string.IsNullOrWhiteSpace(line))
        {
            return false;
        }

        var trimmed = line.Trim();

        // Never split blockquotes, headings, tables, or list items into separate cards
        if (trimmed[0] is '>' or '#' or '|' or '-' or '*' or '+')
        {
            return false;
        }

        var opts = options ?? MarkdownImageOptions.Default;

        // Case 1: [![alt](imgSrc)](linkHref)
        if (trimmed.StartsWith("[![", StringComparison.Ordinal))
        {
            if (!TryParseInlineMarkdownImage(trimmed, 1, out var alt, out var src, out _, out var imgEnd))
            {
                return false;
            }

            if (imgEnd >= trimmed.Length || trimmed[imgEnd] != ']')
            {
                return false;
            }

            if (!TryParseParenthesizedDestination(trimmed, imgEnd + 1, out var linkHref, out _, out var linkEnd))
            {
                return false;
            }

            if (linkEnd != trimmed.Length)
            {
                return false;
            }

            return TryBuildStandaloneCandidate(alt, src, linkHref, opts, dataUriToLocalFile, localPathMetadataLookup, out image);
        }

        // Case 2: ![alt](imgSrc)
        if (trimmed.StartsWith("![", StringComparison.Ordinal))
        {
            if (!TryParseInlineMarkdownImage(trimmed, 0, out var alt, out var src, out _, out var imgEnd))
            {
                return false;
            }

            if (imgEnd != trimmed.Length)
            {
                return false;
            }

            return TryBuildStandaloneCandidate(alt, src, linkHref: null, opts, dataUriToLocalFile, localPathMetadataLookup, out image);
        }

        return false;
    }

    private static bool TryBuildStandaloneCandidate(
        string alt,
        string src,
        string? linkHref,
        MarkdownImageOptions opts,
        Func<string, string?>? dataUriToLocalFile,
        Func<string, RemoteImagePathMetadata?>? localPathMetadataLookup,
        out ExtractedMarkdownImage? image)
    {
        image = null;
        if (!TryNormalizeImageSource(
                src,
                alt,
                opts,
                widthHint: null,
                heightHint: null,
                isCompactContext: false,
                dataUriToLocalFile,
                remoteImageResolver: null,
                localPathMetadataLookup,
                out var resolved))
        {
            return false;
        }

        if (resolved.SourceKind == MarkdownImageSourceKind.DataUriInline ||
            IsMermaidLoadingPlaceholderPath(resolved.LocalFilePath))
        {
            return false;
        }

        // Exclude tiny explicit icon widths/heights from getting full-width action bars
        var parsedWidth = TryReadCmdPalIntParam(resolved.NormalizedUri, "--x-cmdpal-width")
                          ?? TryReadCmdPalIntParam(resolved.NormalizedUri, "--x-cmdpal-maxwidth");
        var parsedHeight = TryReadCmdPalIntParam(resolved.NormalizedUri, "--x-cmdpal-height")
                           ?? TryReadCmdPalIntParam(resolved.NormalizedUri, "--x-cmdpal-maxheight");
        if ((parsedWidth.HasValue && parsedWidth.Value < SmallIconActionBarThresholdPx) ||
            (parsedHeight.HasValue && parsedHeight.Value < SmallIconActionBarThresholdPx))
        {
            return false;
        }

        // Exclude common README badge endpoints from getting noisy action bars
        if (resolved.SourceKind == MarkdownImageSourceKind.RemoteHttp &&
            !string.IsNullOrWhiteSpace(resolved.CleanRemoteUrl) &&
            IsLikelyBadgeUrl(resolved.CleanRemoteUrl))
        {
            return false;
        }

        image = new ExtractedMarkdownImage(
            Index: 1,
            AltText: alt.Trim(),
            OriginalSource: src,
            NormalizedMarkdownUri: resolved.NormalizedUri,
            LocalFilePath: resolved.LocalFilePath,
            CleanRemoteUrl: resolved.CleanRemoteUrl,
            SourceKind: resolved.SourceKind,
            TurnIndex: 0,
            LinkHref: linkHref,
            WidthHint: parsedWidth,
            HeightHint: parsedHeight,
            LoadState: resolved.LoadState,
            LoadError: resolved.LoadError);
        return true;
    }

    private static bool IsLikelyBadgeUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase))
        {
            return uri.AbsolutePath.Contains("/badge.svg", StringComparison.OrdinalIgnoreCase);
        }

        return BadgeHosts.Contains(uri.Host);
    }

    private static (string Output, List<ExtractedMarkdownImage> Images) ProcessMarkdown(
        string markdown,
        MarkdownImageOptions opts,
        Func<string, string?>? dataUriToLocalFile,
        Func<RemoteImageRequest, RemoteImageResolution>? remoteImageResolver,
        Func<string, RemoteImagePathMetadata?>? localPathMetadataLookup,
        bool collectImages,
        int turnIndex,
        bool streamingTextPlaceholdersOnly = false)
    {
        var normalized = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var referenceDefs = CollectLinkReferenceDefinitions(normalized);
        var images = collectImages ? new List<ExtractedMarkdownImage>() : [];
        var sb = new StringBuilder(normalized.Length + 64);

        var len = normalized.Length;
        var i = 0;
        var atLineStart = true;

        while (i < len)
        {
            // 1. Protect fenced code blocks verbatim
            if (atLineStart && TryConsumeFencedCodeBlock(normalized, i, out var fenceEnd))
            {
                sb.Append(normalized, i, fenceEnd - i);
                i = fenceEnd;
                atLineStart = true;
                continue;
            }

            var ch = normalized[i];

            // 2. Preserve backslash escapes outside code
            if (ch == '\\' && i + 1 < len)
            {
                sb.Append(ch);
                sb.Append(normalized[i + 1]);
                atLineStart = normalized[i + 1] == '\n';
                i += 2;
                continue;
            }

            // 3. Protect inline code spans verbatim
            if (ch == '`')
            {
                var end = ConsumeInlineCodeSpan(normalized, i);
                sb.Append(normalized, i, end - i);
                atLineStart = end > i && normalized[end - 1] == '\n';
                i = end;
                continue;
            }

            // 4. Markdown inline or reference-style images: ![alt](src) / ![alt][ref]
            if (ch == '!' && i + 1 < len && normalized[i + 1] == '[')
            {
                if (TryParseInlineMarkdownImage(normalized, i, out var alt, out var src, out var title, out var nextPos))
                {
                    var isCompact = IsCompactLineContext(normalized, i, nextPos);
                    if (TryNormalizeImageSource(
                            src,
                            alt,
                            opts,
                            widthHint: null,
                            heightHint: null,
                            isCompact,
                            dataUriToLocalFile,
                            remoteImageResolver,
                            localPathMetadataLookup,
                            out var resolved))
                    {
                        var linkHref = TryPeekSurroundingLinkHref(normalized, i, nextPos);
                        sb.Append(streamingTextPlaceholdersOnly
                            ? FormatStreamingImageStatus(alt, resolved)
                            : (resolved.BlockedFallbackText ?? FormatMarkdownImage(alt, resolved.NormalizedUri, title)));
                        if (collectImages &&
                            !string.IsNullOrEmpty(resolved.NormalizedUri) &&
                            !IsMermaidLoadingPlaceholderPath(resolved.LocalFilePath))
                        {
                            images.Add(new ExtractedMarkdownImage(
                                Index: images.Count + 1,
                                AltText: alt.Trim(),
                                OriginalSource: src,
                                NormalizedMarkdownUri: resolved.NormalizedUri,
                                LocalFilePath: resolved.LocalFilePath,
                                CleanRemoteUrl: resolved.CleanRemoteUrl,
                                SourceKind: resolved.SourceKind,
                                TurnIndex: turnIndex,
                                LinkHref: linkHref,
                                WidthHint: resolved.WidthHint,
                                HeightHint: resolved.HeightHint,
                                LoadState: resolved.LoadState,
                                LoadError: resolved.LoadError));
                        }

                        atLineStart = false;
                        i = nextPos;
                        continue;
                    }
                }
                else if (referenceDefs.Count > 0 &&
                         TryParseReferenceMarkdownImage(normalized, i, referenceDefs, out var refAlt, out var refDef, out var refEnd))
                {
                    var isCompact = IsCompactLineContext(normalized, i, refEnd);
                    if (TryNormalizeImageSource(
                            refDef.Destination,
                            refAlt,
                            opts,
                            widthHint: null,
                            heightHint: null,
                            isCompact,
                            dataUriToLocalFile,
                            remoteImageResolver,
                            localPathMetadataLookup,
                            out var resolved))
                    {
                        var linkHref = TryPeekSurroundingLinkHref(normalized, i, refEnd);
                        sb.Append(streamingTextPlaceholdersOnly
                            ? FormatStreamingImageStatus(refAlt, resolved)
                            : (resolved.BlockedFallbackText ?? FormatMarkdownImage(refAlt, resolved.NormalizedUri, refDef.Title)));
                        if (collectImages &&
                            !string.IsNullOrEmpty(resolved.NormalizedUri) &&
                            !IsMermaidLoadingPlaceholderPath(resolved.LocalFilePath))
                        {
                            images.Add(new ExtractedMarkdownImage(
                                Index: images.Count + 1,
                                AltText: refAlt.Trim(),
                                OriginalSource: refDef.Destination,
                                NormalizedMarkdownUri: resolved.NormalizedUri,
                                LocalFilePath: resolved.LocalFilePath,
                                CleanRemoteUrl: resolved.CleanRemoteUrl,
                                SourceKind: resolved.SourceKind,
                                TurnIndex: turnIndex,
                                LinkHref: linkHref,
                                WidthHint: resolved.WidthHint,
                                HeightHint: resolved.HeightHint,
                                LoadState: resolved.LoadState,
                                LoadError: resolved.LoadError));
                        }

                        atLineStart = false;
                        i = refEnd;
                        continue;
                    }
                }
            }

            // 5. HTML <picture>...</picture> or <img ...> tags
            if (ch == '<')
            {
                if (TryParseHtmlPictureWithImg(normalized, i, out var picTag, out var picEnd))
                {
                    var isCompact = IsCompactLineContext(normalized, i, picEnd);
                    if (TryNormalizeImageSource(
                            picTag.Src,
                            picTag.Alt,
                            opts,
                            picTag.WidthHint,
                            picTag.HeightHint,
                            isCompact,
                            dataUriToLocalFile,
                            remoteImageResolver,
                            localPathMetadataLookup,
                            out var resolved))
                    {
                        sb.Append(streamingTextPlaceholdersOnly
                            ? FormatStreamingImageStatus(picTag.Alt, resolved)
                            : (resolved.BlockedFallbackText ?? FormatMarkdownImage(picTag.Alt, resolved.NormalizedUri, picTag.Title)));
                        if (collectImages &&
                            !string.IsNullOrEmpty(resolved.NormalizedUri) &&
                            !IsMermaidLoadingPlaceholderPath(resolved.LocalFilePath))
                        {
                            images.Add(new ExtractedMarkdownImage(
                                Index: images.Count + 1,
                                AltText: picTag.Alt.Trim(),
                                OriginalSource: picTag.Src,
                                NormalizedMarkdownUri: resolved.NormalizedUri,
                                LocalFilePath: resolved.LocalFilePath,
                                CleanRemoteUrl: resolved.CleanRemoteUrl,
                                SourceKind: resolved.SourceKind,
                                TurnIndex: turnIndex,
                                LinkHref: null,
                                WidthHint: resolved.WidthHint,
                                HeightHint: resolved.HeightHint,
                                LoadState: resolved.LoadState,
                                LoadError: resolved.LoadError));
                        }

                        atLineStart = false;
                        i = picEnd;
                        continue;
                    }
                }
                else if (TryParseHtmlImgTag(normalized, i, out var imgTag, out var tagEnd))
                {
                    var isCompact = IsCompactLineContext(normalized, i, tagEnd);
                    if (TryNormalizeImageSource(
                            imgTag.Src,
                            imgTag.Alt,
                            opts,
                            imgTag.WidthHint,
                            imgTag.HeightHint,
                            isCompact,
                            dataUriToLocalFile,
                            remoteImageResolver,
                            localPathMetadataLookup,
                            out var resolved))
                    {
                        sb.Append(streamingTextPlaceholdersOnly
                            ? FormatStreamingImageStatus(imgTag.Alt, resolved)
                            : (resolved.BlockedFallbackText ?? FormatMarkdownImage(imgTag.Alt, resolved.NormalizedUri, imgTag.Title)));
                        if (collectImages &&
                            !string.IsNullOrEmpty(resolved.NormalizedUri) &&
                            !IsMermaidLoadingPlaceholderPath(resolved.LocalFilePath))
                        {
                            images.Add(new ExtractedMarkdownImage(
                                Index: images.Count + 1,
                                AltText: imgTag.Alt.Trim(),
                                OriginalSource: imgTag.Src,
                                NormalizedMarkdownUri: resolved.NormalizedUri,
                                LocalFilePath: resolved.LocalFilePath,
                                CleanRemoteUrl: resolved.CleanRemoteUrl,
                                SourceKind: resolved.SourceKind,
                                TurnIndex: turnIndex,
                                LinkHref: null,
                                WidthHint: resolved.WidthHint,
                                HeightHint: resolved.HeightHint,
                                LoadState: resolved.LoadState,
                                LoadError: resolved.LoadError));
                        }

                        atLineStart = false;
                        i = tagEnd;
                        continue;
                    }
                }
            }

            sb.Append(ch);
            atLineStart = ch == '\n';
            i++;
        }

        return (sb.ToString(), images);
    }

    private static bool IsCompactLineContext(string text, int startIndex, int endIndex)
    {
        var lineStart = startIndex > 0 ? text.LastIndexOf('\n', startIndex - 1) + 1 : 0;
        var nextNl = text.IndexOf('\n', endIndex);
        var lineEnd = nextNl >= 0 ? nextNl : text.Length;

        var before = text.AsSpan(lineStart, startIndex - lineStart).Trim();
        var after = text.AsSpan(endIndex, lineEnd - endIndex).Trim();

        // Markdown table row or blockquote/list prefix
        if (!before.IsEmpty && (before[0] == '|' || before.IndexOf('|') >= 0))
        {
            return true;
        }

        if (!after.IsEmpty && after.IndexOf('|') >= 0)
        {
            return true;
        }

        // Allow linked standalone image [![alt](img)](href) to stay non-compact
        if (before.Length == 1 && before[0] == '[' && after.StartsWith("](", StringComparison.Ordinal) && after[^1] == ')')
        {
            return false;
        }

        return !before.IsEmpty || !after.IsEmpty;
    }

    private static bool MayContainImages(string text) =>
        text.Contains("![", StringComparison.Ordinal) ||
        text.Contains("<img", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("<picture", StringComparison.OrdinalIgnoreCase);

    private static bool TryConsumeFencedCodeBlock(string text, int lineStart, out int endPos)
    {
        endPos = lineStart;
        var len = text.Length;
        var nlIdx = text.IndexOf('\n', lineStart);
        var lineEnd = nlIdx >= 0 ? nlIdx : len;
        var nextLine = nlIdx >= 0 ? nlIdx + 1 : len;

        var scan = lineStart;
        var spaces = 0;
        while (scan < lineEnd && text[scan] == ' ' && spaces < 4)
        {
            scan++;
            spaces++;
        }

        if (spaces > 3 || scan >= lineEnd || text[scan] is not ('`' or '~'))
        {
            return false;
        }

        var fenceChar = text[scan];
        var fenceLen = 0;
        while (scan + fenceLen < lineEnd && text[scan + fenceLen] == fenceChar)
        {
            fenceLen++;
        }

        if (fenceLen < 3)
        {
            return false;
        }

        if (fenceChar == '`' && text.AsSpan(scan + fenceLen, lineEnd - (scan + fenceLen)).IndexOf('`') >= 0)
        {
            return false;
        }

        var pos = nextLine;
        while (pos < len)
        {
            var closeNl = text.IndexOf('\n', pos);
            var closeEnd = closeNl >= 0 ? closeNl : len;
            var afterClose = closeNl >= 0 ? closeNl + 1 : len;

            var cScan = pos;
            var cSpaces = 0;
            while (cScan < closeEnd && text[cScan] == ' ' && cSpaces < 4)
            {
                cScan++;
                cSpaces++;
            }

            if (cSpaces <= 3 && cScan < closeEnd && text[cScan] == fenceChar)
            {
                var cCount = 0;
                while (cScan + cCount < closeEnd && text[cScan + cCount] == fenceChar)
                {
                    cCount++;
                }

                if (cCount >= fenceLen && text.AsSpan(cScan + cCount, closeEnd - (cScan + cCount)).IsWhiteSpace())
                {
                    endPos = afterClose;
                    return true;
                }
            }

            pos = afterClose;
        }

        // Unclosed fenced block extends to EOF
        endPos = len;
        return true;
    }

    private static int ConsumeInlineCodeSpan(string text, int start)
    {
        var len = text.Length;
        var ticks = 0;
        while (start + ticks < len && text[start + ticks] == '`')
        {
            ticks++;
        }

        var pos = start + ticks;
        while (pos < len)
        {
            if (text[pos] == '`')
            {
                var closeTicks = 0;
                while (pos + closeTicks < len && text[pos + closeTicks] == '`')
                {
                    closeTicks++;
                }

                if (closeTicks == ticks)
                {
                    return pos + closeTicks;
                }

                pos += closeTicks;
                continue;
            }

            // Do not cross blank lines when searching for an unclosed inline code span
            if (text[pos] == '\n' && pos + 1 < len && text[pos + 1] == '\n')
            {
                break;
            }

            pos++;
        }

        return start + ticks;
    }

    private static Dictionary<string, ReferenceLinkDef> CollectLinkReferenceDefinitions(string text)
    {
        var defs = new Dictionary<string, ReferenceLinkDef>(StringComparer.OrdinalIgnoreCase);
        if (!text.Contains("]:", StringComparison.Ordinal))
        {
            return defs;
        }

        var len = text.Length;
        var pos = 0;
        while (pos < len)
        {
            if (TryConsumeFencedCodeBlock(text, pos, out var fenceEnd))
            {
                pos = fenceEnd;
                continue;
            }

            var nlIdx = text.IndexOf('\n', pos);
            var lineEnd = nlIdx >= 0 ? nlIdx : len;
            var nextPos = nlIdx >= 0 ? nlIdx + 1 : len;

            var line = text.AsSpan(pos, lineEnd - pos);
            TryAddReferenceDefinition(line, defs);
            pos = nextPos;
        }

        return defs;
    }

    private static void TryAddReferenceDefinition(ReadOnlySpan<char> line, Dictionary<string, ReferenceLinkDef> defs)
    {
        var scan = 0;
        var spaces = 0;
        while (scan < line.Length && line[scan] == ' ' && spaces < 4)
        {
            scan++;
            spaces++;
        }

        if (spaces > 3 || scan >= line.Length || line[scan] != '[')
        {
            return;
        }

        var closeBracket = -1;
        for (var i = scan + 1; i < line.Length; i++)
        {
            if (line[i] == '\\' && i + 1 < line.Length)
            {
                i++;
                continue;
            }

            if (line[i] == ']')
            {
                closeBracket = i;
                break;
            }
        }

        if (closeBracket <= scan + 1 || closeBracket + 1 >= line.Length || line[closeBracket + 1] != ':')
        {
            return;
        }

        var label = NormalizeReferenceLabel(line[(scan + 1)..closeBracket]);
        if (string.IsNullOrEmpty(label) || defs.ContainsKey(label))
        {
            return;
        }

        var rest = line[(closeBracket + 2)..].Trim();
        if (rest.IsEmpty)
        {
            return;
        }

        string dest;
        ReadOnlySpan<char> trailing;
        if (rest[0] == '<')
        {
            var closeAngle = rest.IndexOf('>');
            if (closeAngle <= 1)
            {
                return;
            }

            dest = rest[1..closeAngle].ToString().Trim();
            trailing = rest[(closeAngle + 1)..].Trim();
        }
        else
        {
            var ws = 0;
            while (ws < rest.Length && !char.IsWhiteSpace(rest[ws]))
            {
                ws++;
            }

            dest = rest[..ws].ToString();
            trailing = rest[ws..].Trim();
        }

        if (string.IsNullOrWhiteSpace(dest))
        {
            return;
        }

        string? title = null;
        if (trailing.Length >= 2)
        {
            var first = trailing[0];
            var last = trailing[^1];
            if ((first == '"' && last == '"') || (first == '\'' && last == '\'') || (first == '(' && last == ')'))
            {
                title = trailing[1..^1].ToString();
            }
        }

        defs[label] = new ReferenceLinkDef(dest, title);
    }

    private static bool TryParseInlineMarkdownImage(
        string text,
        int bangIndex,
        out string alt,
        out string destination,
        out string? title,
        out int endIndex)
    {
        alt = string.Empty;
        destination = string.Empty;
        title = null;
        endIndex = bangIndex;

        if (!TryParseBracketContent(text, bangIndex + 1, out alt, out var afterBracket))
        {
            return false;
        }

        if (!TryParseParenthesizedDestination(text, afterBracket, out destination, out title, out endIndex))
        {
            return false;
        }

        return !string.IsNullOrWhiteSpace(destination);
    }

    private static bool TryParseReferenceMarkdownImage(
        string text,
        int bangIndex,
        Dictionary<string, ReferenceLinkDef> defs,
        out string alt,
        out ReferenceLinkDef def,
        out int endIndex)
    {
        alt = string.Empty;
        def = default;
        endIndex = bangIndex;

        if (!TryParseBracketContent(text, bangIndex + 1, out alt, out var afterAlt))
        {
            return false;
        }

        // Full or collapsed reference: ![alt][label] or ![alt][]
        if (afterAlt < text.Length && text[afterAlt] == '[')
        {
            if (!TryParseBracketContent(text, afterAlt, out var rawLabel, out var afterRef))
            {
                return false;
            }

            var lookupKey = NormalizeReferenceLabel(string.IsNullOrWhiteSpace(rawLabel) ? alt.AsSpan() : rawLabel.AsSpan());
            if (!string.IsNullOrEmpty(lookupKey) && defs.TryGetValue(lookupKey, out def))
            {
                endIndex = afterRef;
                return true;
            }

            return false;
        }

        // Shortcut reference: ![label] (not followed by '(' or '[')
        if (afterAlt < text.Length && text[afterAlt] == '(')
        {
            return false;
        }

        var shortcutKey = NormalizeReferenceLabel(alt.AsSpan());
        if (!string.IsNullOrEmpty(shortcutKey) && defs.TryGetValue(shortcutKey, out def))
        {
            endIndex = afterAlt;
            return true;
        }

        return false;
    }

    private static bool TryParseBracketContent(string text, int openBracketIndex, out string content, out int afterCloseIndex)
    {
        content = string.Empty;
        afterCloseIndex = openBracketIndex;
        if (openBracketIndex >= text.Length || text[openBracketIndex] != '[')
        {
            return false;
        }

        var depth = 0;
        var pos = openBracketIndex;
        while (pos < text.Length)
        {
            var ch = text[pos];
            if (ch == '\\' && pos + 1 < text.Length)
            {
                pos += 2;
                continue;
            }

            if (ch == '[')
            {
                depth++;
            }
            else if (ch == ']')
            {
                depth--;
                if (depth == 0)
                {
                    content = text[(openBracketIndex + 1)..pos];
                    afterCloseIndex = pos + 1;
                    return true;
                }
            }
            else if (ch == '\n' && pos + 1 < text.Length && text[pos + 1] == '\n')
            {
                return false;
            }

            pos++;
        }

        return false;
    }

    private static bool TryParseParenthesizedDestination(
        string text,
        int openParenIndex,
        out string destination,
        out string? title,
        out int afterCloseIndex)
    {
        destination = string.Empty;
        title = null;
        afterCloseIndex = openParenIndex;

        if (openParenIndex >= text.Length || text[openParenIndex] != '(')
        {
            return false;
        }

        var len = text.Length;
        var pos = openParenIndex + 1;
        while (pos < len && char.IsWhiteSpace(text[pos]) && text[pos] != '\n')
        {
            pos++;
        }

        if (pos >= len)
        {
            return false;
        }

        if (text[pos] == '<')
        {
            var closeAngle = -1;
            for (var k = pos + 1; k < len; k++)
            {
                if (text[k] == '\n')
                {
                    return false;
                }

                if (text[k] == '\\' && k + 1 < len)
                {
                    k++;
                    continue;
                }

                if (text[k] == '>')
                {
                    closeAngle = k;
                    break;
                }
            }

            if (closeAngle <= pos + 1)
            {
                return false;
            }

            destination = text[(pos + 1)..closeAngle].Trim();
            pos = closeAngle + 1;
        }
        else
        {
            var start = pos;
            var parenDepth = 0;
            while (pos < len)
            {
                var ch = text[pos];
                if (ch == '\n')
                {
                    return false;
                }

                if (ch == '\\' && pos + 1 < len && text[pos + 1] is '(' or ')')
                {
                    pos += 2;
                    continue;
                }

                if (ch == '(')
                {
                    parenDepth++;
                }
                else if (ch == ')')
                {
                    if (parenDepth == 0)
                    {
                        break;
                    }

                    parenDepth--;
                }
                else if (char.IsWhiteSpace(ch))
                {
                    // Allow spaces inside unquoted Windows paths like C:\Users\My Docs\a.png
                    // unless followed by an optional quoted Markdown title ("..." or '...')
                    var lookAhead = pos;
                    while (lookAhead < len && (text[lookAhead] == ' ' || text[lookAhead] == '\t'))
                    {
                        lookAhead++;
                    }

                    if (lookAhead >= len || text[lookAhead] is '"' or '\'' or ')' || !LooksLikeLocalWindowsPath(text.AsSpan(start, pos - start)))
                    {
                        break;
                    }
                }

                pos++;
            }

            destination = text[start..pos].Trim()
                .Replace("\\(", "(", StringComparison.Ordinal)
                .Replace("\\)", ")", StringComparison.Ordinal);
        }

        while (pos < len && (text[pos] == ' ' || text[pos] == '\t'))
        {
            pos++;
        }

        if (pos < len && text[pos] is '"' or '\'')
        {
            var quote = text[pos];
            var titleStart = pos + 1;
            pos++;
            while (pos < len && text[pos] != quote)
            {
                if (text[pos] == '\n')
                {
                    return false;
                }

                if (text[pos] == '\\' && pos + 1 < len)
                {
                    pos += 2;
                    continue;
                }

                pos++;
            }

            if (pos >= len || text[pos] != quote)
            {
                return false;
            }

            title = text[titleStart..pos];
            pos++;
            while (pos < len && (text[pos] == ' ' || text[pos] == '\t'))
            {
                pos++;
            }
        }

        if (pos >= len || text[pos] != ')')
        {
            return false;
        }

        afterCloseIndex = pos + 1;
        return !string.IsNullOrWhiteSpace(destination);
    }

    private static string? TryPeekSurroundingLinkHref(string text, int imageStart, int imageEnd)
    {
        if (imageStart <= 0 || text[imageStart - 1] != '[')
        {
            return null;
        }

        if (imageEnd >= text.Length || text[imageEnd] != ']')
        {
            return null;
        }

        return TryParseParenthesizedDestination(text, imageEnd + 1, out var href, out _, out _)
            ? href
            : null;
    }

    private static bool TryParseHtmlPictureWithImg(string text, int startIndex, out ParsedHtmlImg imgTag, out int endIndex)
    {
        imgTag = default;
        endIndex = startIndex;

        if (!MatchesTagPrefix(text, startIndex, "picture"))
        {
            return false;
        }

        var openEnd = text.IndexOf('>', startIndex);
        var searchLimit = Math.Min(text.Length, startIndex + MaxPictureLookaheadChars);
        if (openEnd < 0 || openEnd + 1 >= searchLimit)
        {
            return false;
        }

        var closeIndex = text.IndexOf("</picture>", openEnd + 1, searchLimit - (openEnd + 1), StringComparison.OrdinalIgnoreCase);
        if (closeIndex < 0)
        {
            return false;
        }

        var innerStart = openEnd + 1;
        var pos = innerStart;
        while (pos < closeIndex)
        {
            var lt = text.IndexOf('<', pos, closeIndex - pos);
            if (lt < 0)
            {
                break;
            }

            if (TryParseHtmlImgTag(text, lt, out imgTag, out var imgEnd) && imgEnd <= closeIndex)
            {
                endIndex = closeIndex + "</picture>".Length;
                return true;
            }

            pos = lt + 1;
        }

        return false;
    }

    private static bool TryParseHtmlImgTag(string text, int startIndex, out ParsedHtmlImg imgTag, out int endIndex)
    {
        imgTag = default;
        endIndex = startIndex;

        if (!MatchesTagPrefix(text, startIndex, "img"))
        {
            return false;
        }

        var len = text.Length;
        var pos = startIndex + 4; // after "<img"
        char inQuote = '\0';
        var tagClose = -1;

        while (pos < len)
        {
            var ch = text[pos];
            if (inQuote != '\0')
            {
                if (ch == inQuote)
                {
                    inQuote = '\0';
                }
            }
            else if (ch is '"' or '\'')
            {
                inQuote = ch;
            }
            else if (ch == '>')
            {
                tagClose = pos;
                break;
            }
            else if (ch == '\n' && pos + 1 < len && text[pos + 1] == '\n')
            {
                // Unclosed tag crossing paragraph break (likely streaming partial)
                return false;
            }

            pos++;
        }

        if (tagClose < 0)
        {
            return false;
        }

        var attrSpan = text.AsSpan(startIndex + 4, tagClose - (startIndex + 4));
        if (attrSpan.EndsWith('/'))
        {
            attrSpan = attrSpan[..^1];
        }

        string? src = null;
        string? alt = null;
        string? title = null;
        int? widthHint = null;
        int? heightHint = null;

        var idx = 0;
        while (idx < attrSpan.Length)
        {
            while (idx < attrSpan.Length && (char.IsWhiteSpace(attrSpan[idx]) || attrSpan[idx] == '/'))
            {
                idx++;
            }

            if (idx >= attrSpan.Length)
            {
                break;
            }

            var nameStart = idx;
            while (idx < attrSpan.Length && !char.IsWhiteSpace(attrSpan[idx]) && attrSpan[idx] != '=' && attrSpan[idx] != '/')
            {
                idx++;
            }

            var attrName = attrSpan[nameStart..idx];
            while (idx < attrSpan.Length && char.IsWhiteSpace(attrSpan[idx]))
            {
                idx++;
            }

            if (idx >= attrSpan.Length || attrSpan[idx] != '=')
            {
                continue;
            }

            idx++; // skip '='
            while (idx < attrSpan.Length && char.IsWhiteSpace(attrSpan[idx]))
            {
                idx++;
            }

            if (idx >= attrSpan.Length)
            {
                break;
            }

            string rawVal;
            if (attrSpan[idx] is '"' or '\'')
            {
                var q = attrSpan[idx++];
                var valStart = idx;
                while (idx < attrSpan.Length && attrSpan[idx] != q)
                {
                    idx++;
                }

                rawVal = attrSpan[valStart..idx].ToString();
                if (idx < attrSpan.Length && attrSpan[idx] == q)
                {
                    idx++;
                }
            }
            else
            {
                var valStart = idx;
                while (idx < attrSpan.Length && !char.IsWhiteSpace(attrSpan[idx]) && attrSpan[idx] != '/')
                {
                    idx++;
                }

                rawVal = attrSpan[valStart..idx].ToString();
            }

            var decodedVal = WebUtility.HtmlDecode(rawVal).Trim();
            if (attrName.Equals("src", StringComparison.OrdinalIgnoreCase))
            {
                src = decodedVal;
            }
            else if (attrName.Equals("alt", StringComparison.OrdinalIgnoreCase))
            {
                alt = decodedVal;
            }
            else if (attrName.Equals("title", StringComparison.OrdinalIgnoreCase))
            {
                title = decodedVal;
            }
            else if (attrName.Equals("width", StringComparison.OrdinalIgnoreCase))
            {
                widthHint = ParseHtmlPixelDimension(decodedVal);
            }
            else if (attrName.Equals("height", StringComparison.OrdinalIgnoreCase))
            {
                heightHint = ParseHtmlPixelDimension(decodedVal);
            }
        }

        if (string.IsNullOrWhiteSpace(src))
        {
            return false;
        }

        var effectiveAlt = !string.IsNullOrWhiteSpace(alt)
            ? alt
            : (!string.IsNullOrWhiteSpace(title) ? title : CoreStrings.ImageDefaultAlt);

        imgTag = new ParsedHtmlImg(src, effectiveAlt, title, widthHint, heightHint);
        endIndex = tagClose + 1;
        return true;
    }

    private static bool MatchesTagPrefix(string text, int startIndex, string tagName)
    {
        var prefixLen = 1 + tagName.Length;
        if (startIndex + prefixLen > text.Length || text[startIndex] != '<')
        {
            return false;
        }

        if (!text.AsSpan(startIndex + 1, tagName.Length).Equals(tagName.AsSpan(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (startIndex + prefixLen == text.Length)
        {
            return false;
        }

        var nextChar = text[startIndex + prefixLen];
        return char.IsWhiteSpace(nextChar) || nextChar is '>' or '/';
    }

    private static int? ParseHtmlPixelDimension(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        if (trimmed.EndsWith('%'))
        {
            return null;
        }

        if (trimmed.EndsWith("px", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^2].Trim();
        }

        if (double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && parsed > 0)
        {
            return (int)Math.Round(parsed);
        }

        return null;
    }

    private static bool TryNormalizeImageSource(
        string rawSource,
        string altText,
        MarkdownImageOptions opts,
        int? widthHint,
        int? heightHint,
        bool isCompactContext,
        Func<string, string?>? dataUriToLocalFile,
        Func<RemoteImageRequest, RemoteImageResolution>? remoteImageResolver,
        Func<string, RemoteImagePathMetadata?>? localPathMetadataLookup,
        out ResolvedImageSource resolved)
    {
        resolved = default;
        if (string.IsNullOrWhiteSpace(rawSource))
        {
            return false;
        }

        var src = rawSource.Trim();
        if (src.Length >= 2 && src[0] == '<' && src[^1] == '>')
        {
            src = src[1..^1].Trim();
        }

        // 1. data:image/... URI
        if (src.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            if (!src.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (dataUriToLocalFile is not null)
            {
                var cachedPath = dataUriToLocalFile(src);
                if (!string.IsNullOrWhiteSpace(cachedPath) && TryPathToMarkdownFileUri(cachedPath, out var fileUri))
                {
                    var withHints = AppendCmdPalHints(fileUri, opts, widthHint, heightHint);
                    resolved = new ResolvedImageSource(
                        NormalizedUri: withHints,
                        LocalFilePath: cachedPath,
                        CleanRemoteUrl: null,
                        SourceKind: MarkdownImageSourceKind.DataUriCached,
                        WidthHint: ResolveEffectiveMaxWidth(opts, widthHint),
                        HeightHint: ResolveEffectiveMaxHeight(opts, heightHint),
                        LoadState: RemoteImageLoadState.NotRequested,
                        LoadError: null);
                    return true;
                }
            }

            // Never append ?--x-cmdpal-* directly to raw Base64 data URI (corrupts payload)
            resolved = new ResolvedImageSource(
                NormalizedUri: src,
                LocalFilePath: null,
                CleanRemoteUrl: null,
                SourceKind: MarkdownImageSourceKind.DataUriInline,
                WidthHint: widthHint,
                HeightHint: heightHint,
                LoadState: RemoteImageLoadState.NotRequested,
                LoadError: null);
            return true;
        }

        // 2. Remote http:// or https:// URL (optional async preload + Fluent 2 placeholder, or direct pass-through)
        if (src.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            src.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            var sanitized = src.Replace(" ", "%20", StringComparison.Ordinal);
            if (!Uri.TryCreate(sanitized, UriKind.Absolute, out var remoteUri) ||
                (remoteUri.Scheme != Uri.UriSchemeHttp && remoteUri.Scheme != Uri.UriSchemeHttps))
            {
                return false;
            }

            var cleanUrl = StripCmdPalHints(sanitized);
            var isTinyOrBadge = IsLikelyBadgeUrl(cleanUrl) ||
                                (widthHint.HasValue && widthHint.Value < SmallIconActionBarThresholdPx) ||
                                (heightHint.HasValue && heightHint.Value < SmallIconActionBarThresholdPx);

            if (remoteImageResolver is not null)
            {
                var resolution = remoteImageResolver(new RemoteImageRequest(
                    CleanUrl: cleanUrl,
                    AltText: altText,
                    WidthHint: widthHint,
                    HeightHint: heightHint,
                    IsCompactContext: isCompactContext,
                    IsTinyOrBadge: isTinyOrBadge));

                if (resolution.State == RemoteImageLoadState.Ready &&
                    !string.IsNullOrWhiteSpace(resolution.LocalFilePath) &&
                    TryPathToMarkdownFileUri(resolution.LocalFilePath, out var cachedFileUri))
                {
                    var cachedWithHints = EscapeMarkdownDestination(AppendCmdPalHints(cachedFileUri, opts, widthHint, heightHint));
                    resolved = new ResolvedImageSource(
                        NormalizedUri: cachedWithHints,
                        LocalFilePath: resolution.LocalFilePath,
                        CleanRemoteUrl: cleanUrl,
                        SourceKind: MarkdownImageSourceKind.RemoteCached,
                        WidthHint: ResolveEffectiveMaxWidth(opts, widthHint),
                        HeightHint: ResolveEffectiveMaxHeight(opts, heightHint),
                        LoadState: RemoteImageLoadState.Ready,
                        LoadError: null);
                    return true;
                }

                if (resolution.State is RemoteImageLoadState.Loading or RemoteImageLoadState.Failed &&
                    !string.IsNullOrWhiteSpace(resolution.PlaceholderFilePath) &&
                    TryPathToMarkdownFileUri(resolution.PlaceholderFilePath, out var placeholderUri))
                {
                    var placeholderMaxWidth = resolution.PlaceholderLogicalWidth > 0
                        ? Math.Min(resolution.PlaceholderLogicalWidth, opts.DefaultMaxWidth > 0 ? opts.DefaultMaxWidth : resolution.PlaceholderLogicalWidth)
                        : opts.DefaultMaxWidth;
                    string phWithHints;
                    if (resolution.State == RemoteImageLoadState.Loading &&
                        resolution.PlaceholderLogicalWidth > 0 &&
                        resolution.PlaceholderLogicalHeight > 0)
                    {
                        // Use exact fixed dimensions with fit=none for animated spinner placeholders so
                        // WinUI 3 reserves stable layout bounds immediately without SizeChanged resize loops.
                        phWithHints = EscapeMarkdownDestination(AppendFixedSizeCmdPalHints(
                            placeholderUri,
                            placeholderMaxWidth,
                            resolution.PlaceholderLogicalHeight));
                    }
                    else
                    {
                        // Constrain maxwidth to the placeholder's logical width so 2x HiDPI PNG renders at exact DIP size
                        var phOpts = new MarkdownImageOptions(DefaultMaxWidth: placeholderMaxWidth, DefaultMaxHeight: 0);
                        phWithHints = EscapeMarkdownDestination(AppendCmdPalHints(placeholderUri, phOpts, widthHint: null, heightHint: null));
                    }

                    resolved = new ResolvedImageSource(
                        NormalizedUri: phWithHints,
                        LocalFilePath: null,
                        CleanRemoteUrl: cleanUrl,
                        SourceKind: MarkdownImageSourceKind.RemoteHttp,
                        WidthHint: placeholderMaxWidth,
                        HeightHint: resolution.PlaceholderLogicalHeight > 0 ? resolution.PlaceholderLogicalHeight : null,
                        LoadState: resolution.State,
                        LoadError: resolution.ErrorMessage);
                    return true;
                }

                // Never fall back to emitting raw http(s):// image Markdown when the resolver handled
                // or blocked the URL (e.g. privacy disabled, SSRF blocked, or placeholder disk failure).
                if (resolution.State != RemoteImageLoadState.NotRequested)
                {
                    resolved = new ResolvedImageSource(
                        NormalizedUri: string.Empty,
                        LocalFilePath: null,
                        CleanRemoteUrl: cleanUrl,
                        SourceKind: MarkdownImageSourceKind.RemoteHttp,
                        WidthHint: null,
                        HeightHint: null,
                        LoadState: resolution.State,
                        LoadError: resolution.ErrorMessage,
                        BlockedFallbackText: FormatSafeImageFallbackText(altText, resolution.State, resolution.ErrorMessage));
                    return true;
                }
            }

            var withHints = FormatRemoteMarkdownDestination(AppendCmdPalHints(sanitized, opts, widthHint, heightHint));
            resolved = new ResolvedImageSource(
                NormalizedUri: withHints,
                LocalFilePath: null,
                CleanRemoteUrl: cleanUrl,
                SourceKind: MarkdownImageSourceKind.RemoteHttp,
                WidthHint: ResolveEffectiveMaxWidth(opts, widthHint),
                HeightHint: ResolveEffectiveMaxHeight(opts, heightHint),
                LoadState: RemoteImageLoadState.NotRequested,
                LoadError: null);
            return true;
        }

        // 3. Existing file:// URI
        if (src.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            var cleanFileUriText = StripCmdPalHints(src);
            var baseWithoutQuery = SplitQueryAndFragment(cleanFileUriText).BasePart;
            if (!Uri.TryCreate(baseWithoutQuery, UriKind.Absolute, out var fileUri) || !fileUri.IsFile)
            {
                return false;
            }

            var localPath = fileUri.LocalPath;
            var withHints = EscapeMarkdownDestination(AppendCmdPalHints(src, opts, widthHint, heightHint));

            var remoteMeta = localPathMetadataLookup?.Invoke(localPath);
            if (remoteMeta is not null)
            {
                if (remoteMeta.State == RemoteImageLoadState.Ready)
                {
                    resolved = new ResolvedImageSource(
                        NormalizedUri: withHints,
                        LocalFilePath: remoteMeta.CachedImagePath ?? localPath,
                        CleanRemoteUrl: remoteMeta.CleanRemoteUrl,
                        SourceKind: MarkdownImageSourceKind.RemoteCached,
                        WidthHint: ResolveEffectiveMaxWidth(opts, widthHint),
                        HeightHint: ResolveEffectiveMaxHeight(opts, heightHint),
                        LoadState: RemoteImageLoadState.Ready,
                        LoadError: null);
                    return true;
                }

                if (remoteMeta.State is RemoteImageLoadState.Loading or RemoteImageLoadState.Failed)
                {
                    resolved = new ResolvedImageSource(
                        NormalizedUri: withHints,
                        LocalFilePath: null,
                        CleanRemoteUrl: remoteMeta.CleanRemoteUrl,
                        SourceKind: MarkdownImageSourceKind.RemoteHttp,
                        WidthHint: ResolveEffectiveMaxWidth(opts, widthHint),
                        HeightHint: ResolveEffectiveMaxHeight(opts, heightHint),
                        LoadState: remoteMeta.State,
                        LoadError: remoteMeta.ErrorMessage);
                    return true;
                }
            }

            var kind = ResolveLocalImageKind(localPath, altText);
            resolved = new ResolvedImageSource(
                NormalizedUri: withHints,
                LocalFilePath: localPath,
                CleanRemoteUrl: null,
                SourceKind: kind,
                WidthHint: ResolveEffectiveMaxWidth(opts, widthHint),
                HeightHint: ResolveEffectiveMaxHeight(opts, heightHint),
                LoadState: kind == MarkdownImageSourceKind.RemoteCached ? RemoteImageLoadState.Ready : RemoteImageLoadState.NotRequested,
                LoadError: null);
            return true;
        }

        // 4. Local Windows drive path (C:\... or D:/...) or UNC path (\\server\share\...)
        if (LooksLikeLocalWindowsPath(src.AsSpan()))
        {
            var (pathPart, queryPart, fragmentPart) = SplitQueryAndFragment(src);
            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(pathPart);
            }
            catch (ArgumentException)
            {
                return false;
            }
            catch (NotSupportedException)
            {
                return false;
            }
            catch (PathTooLongException)
            {
                return false;
            }

            if (!TryPathToMarkdownFileUri(fullPath, out var fileUri))
            {
                return false;
            }

            var recombined = fileUri + queryPart + fragmentPart;
            var withHints = EscapeMarkdownDestination(AppendCmdPalHints(recombined, opts, widthHint, heightHint));
            var kind = ResolveLocalImageKind(fullPath, altText);
            resolved = new ResolvedImageSource(
                NormalizedUri: withHints,
                LocalFilePath: fullPath,
                CleanRemoteUrl: null,
                SourceKind: kind,
                WidthHint: ResolveEffectiveMaxWidth(opts, widthHint),
                HeightHint: ResolveEffectiveMaxHeight(opts, heightHint),
                LoadState: RemoteImageLoadState.NotRequested,
                LoadError: null);
            return true;
        }

        return false;
    }

    private static MarkdownImageSourceKind ResolveLocalImageKind(string localPath, string altText)
    {
        if (CoreStrings.IsMermaidAlt(altText) ||
            localPath.Contains("MermaidCache", StringComparison.OrdinalIgnoreCase))
        {
            return MarkdownImageSourceKind.MermaidDiagram;
        }

        var fileName = Path.GetFileName(localPath);
        if (fileName.StartsWith("data_", StringComparison.OrdinalIgnoreCase) &&
            localPath.Contains("ImageCache", StringComparison.OrdinalIgnoreCase))
        {
            return MarkdownImageSourceKind.DataUriCached;
        }

        if (fileName.StartsWith("rem_", StringComparison.OrdinalIgnoreCase) &&
            localPath.Contains("ImageCache", StringComparison.OrdinalIgnoreCase))
        {
            return MarkdownImageSourceKind.RemoteCached;
        }

        return MarkdownImageSourceKind.LocalFile;
    }

    private static bool LooksLikeLocalWindowsPath(ReadOnlySpan<char> value)
    {
        if (value.Length >= 3 &&
            char.IsAsciiLetter(value[0]) &&
            value[1] == ':' &&
            (value[2] == '\\' || value[2] == '/'))
        {
            return true;
        }

        if (value.Length >= 5 && value[0] == '\\' && value[1] == '\\' && value[2] != '\\')
        {
            var slashIdx = value[2..].IndexOf('\\');
            return slashIdx > 0 && slashIdx + 3 < value.Length;
        }

        return false;
    }

    private static bool TryPathToMarkdownFileUri(string fullPath, out string fileUri)
    {
        if (Uri.TryCreate(fullPath, UriKind.Absolute, out var uri) && uri.IsFile)
        {
            fileUri = uri.AbsoluteUri;
            return true;
        }

        fileUri = string.Empty;
        return false;
    }

    private static string AppendFixedSizeCmdPalHints(string uri, int width, int height)
    {
        if (uri.Contains("--x-cmdpal-fit=", StringComparison.OrdinalIgnoreCase))
        {
            return uri;
        }

        var (basePart, queryPart, fragmentPart) = SplitQueryAndFragment(uri);
        var joinedHints = string.Create(
            CultureInfo.InvariantCulture,
            $"--x-cmdpal-fit=none&--x-cmdpal-width={width}&--x-cmdpal-height={height}");
        if (string.IsNullOrEmpty(queryPart))
        {
            return $"{basePart}?{joinedHints}{fragmentPart}";
        }

        var separator = queryPart.EndsWith('?') || queryPart.EndsWith('&') ? string.Empty : "&";
        return $"{basePart}{queryPart}{separator}{joinedHints}{fragmentPart}";
    }

    private static string FormatStreamingImageStatus(string altText, ResolvedImageSource resolved)
    {
        if (!string.IsNullOrWhiteSpace(resolved.BlockedFallbackText))
        {
            return resolved.BlockedFallbackText!;
        }

        return resolved.LoadState switch
        {
            RemoteImageLoadState.Loading => CoreStrings.StreamingImageLoading(altText),
            RemoteImageLoadState.Failed => CoreStrings.StreamingImageFailed(altText, resolved.LoadError),
            _ => CoreStrings.StreamingImageReady(altText),
        };
    }

    private static string AppendCmdPalHints(
        string uri,
        MarkdownImageOptions opts,
        int? widthHint,
        int? heightHint)
    {
        if (uri.Contains("--x-cmdpal-fit=", StringComparison.OrdinalIgnoreCase))
        {
            return uri;
        }

        var (basePart, queryPart, fragmentPart) = SplitQueryAndFragment(uri);
        var hintParts = new List<string>(3) { "--x-cmdpal-fit=fit" };

        var maxWidth = ResolveEffectiveMaxWidth(opts, widthHint);
        if (maxWidth > 0)
        {
            hintParts.Add(string.Create(CultureInfo.InvariantCulture, $"--x-cmdpal-maxwidth={maxWidth}"));
        }

        var maxHeight = ResolveEffectiveMaxHeight(opts, heightHint);
        if (maxHeight > 0)
        {
            hintParts.Add(string.Create(CultureInfo.InvariantCulture, $"--x-cmdpal-maxheight={maxHeight}"));
        }

        var joinedHints = string.Join('&', hintParts);
        if (string.IsNullOrEmpty(queryPart))
        {
            return $"{basePart}?{joinedHints}{fragmentPart}";
        }

        var separator = queryPart.EndsWith('?') || queryPart.EndsWith('&') ? string.Empty : "&";
        return $"{basePart}{queryPart}{separator}{joinedHints}{fragmentPart}";
    }

    private static int ResolveEffectiveMaxWidth(MarkdownImageOptions opts, int? widthHint)
    {
        var cap = Math.Max(MinExplicitDimensionPx, opts.DefaultMaxWidth);
        if (widthHint.HasValue && widthHint.Value > 0)
        {
            return Math.Clamp(widthHint.Value, MinExplicitDimensionPx, cap);
        }

        return opts.DefaultMaxWidth > 0 ? opts.DefaultMaxWidth : 0;
    }

    private static int ResolveEffectiveMaxHeight(MarkdownImageOptions opts, int? heightHint)
    {
        if (heightHint.HasValue && heightHint.Value > 0)
        {
            var cap = opts.DefaultMaxHeight > 0 ? opts.DefaultMaxHeight : 1200;
            return Math.Clamp(heightHint.Value, MinExplicitDimensionPx, cap);
        }

        return opts.DefaultMaxHeight > 0 ? opts.DefaultMaxHeight : 0;
    }

    private static (string BasePart, string QueryPart, string FragmentPart) SplitQueryAndFragment(string uri)
    {
        var hashIndex = uri.IndexOf('#');
        var fragment = hashIndex >= 0 ? uri[hashIndex..] : string.Empty;
        var beforeFragment = hashIndex >= 0 ? uri[..hashIndex] : uri;

        var queryIndex = beforeFragment.IndexOf('?');
        if (queryIndex < 0)
        {
            return (beforeFragment, string.Empty, fragment);
        }

        return (beforeFragment[..queryIndex], beforeFragment[queryIndex..], fragment);
    }

    private static string EscapeMarkdownDestination(string destination) =>
        destination
            .Replace(" ", "%20", StringComparison.Ordinal)
            .Replace("(", "%28", StringComparison.Ordinal)
            .Replace(")", "%29", StringComparison.Ordinal);

    private static string FormatRemoteMarkdownDestination(string destination)
    {
        var noSpaces = destination.Replace(" ", "%20", StringComparison.Ordinal);
        if (HasBalancedParentheses(noSpaces))
        {
            return noSpaces;
        }

        // Preserve exact remote path characters without percent-encoding '(' or ')'
        return $"<{noSpaces.Replace("<", "%3C", StringComparison.Ordinal).Replace(">", "%3E", StringComparison.Ordinal)}>";
    }

    private static bool HasBalancedParentheses(string text)
    {
        var depth = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch == '(')
            {
                depth++;
            }
            else if (ch == ')')
            {
                if (depth == 0)
                {
                    return false;
                }

                depth--;
            }
        }

        return depth == 0;
    }

    private static string FormatMarkdownImage(string alt, string normalizedUri, string? title)
    {
        var safeAlt = alt
            .Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Replace("\\[", "[", StringComparison.Ordinal)
            .Replace("\\]", "]", StringComparison.Ordinal)
            .Replace("[", "\\[", StringComparison.Ordinal)
            .Replace("]", "\\]", StringComparison.Ordinal);

        if (string.IsNullOrWhiteSpace(title))
        {
            return $"![{safeAlt}]({normalizedUri})";
        }

        var safeTitle = title
            .Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);
        return $"![{safeAlt}]({normalizedUri} \"{safeTitle}\")";
    }

    private static string NormalizeReferenceLabel(ReadOnlySpan<char> raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.IsEmpty)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(trimmed.Length);
        var prevSpace = false;
        for (var i = 0; i < trimmed.Length; i++)
        {
            var ch = trimmed[i];
            if (char.IsWhiteSpace(ch))
            {
                if (!prevSpace)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }
            }
            else
            {
                sb.Append(char.ToLowerInvariant(ch));
                prevSpace = false;
            }
        }

        return sb.ToString();
    }

    private static int? TryReadCmdPalIntParam(string uri, string paramName)
    {
        var trimmed = uri.Trim();
        if (trimmed.Length >= 2 && trimmed[0] == '<' && trimmed[^1] == '>')
        {
            trimmed = trimmed[1..^1].Trim();
        }

        var (_, queryPart, _) = SplitQueryAndFragment(trimmed);
        if (string.IsNullOrEmpty(queryPart) || queryPart.Length < 2)
        {
            return null;
        }

        foreach (var pair in queryPart[1..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }

            if (pair.AsSpan(0, eq).Equals(paramName.AsSpan(), StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(pair.AsSpan(eq + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var val))
            {
                return val;
            }
        }

        return null;
    }

    private readonly record struct ReferenceLinkDef(string Destination, string? Title);

    private readonly record struct ParsedHtmlImg(
        string Src,
        string Alt,
        string? Title,
        int? WidthHint,
        int? HeightHint);

    private static string FormatSafeImageFallbackText(string? altText, RemoteImageLoadState state, string? errorMessage)
    {
        var label = CoreStrings.ImageBlockedFallbackLabel(state == RemoteImageLoadState.Loading);
        var safeAlt = altText?.Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Replace("[", string.Empty, StringComparison.Ordinal)
            .Replace("]", string.Empty, StringComparison.Ordinal)
            .Trim();
        if (CoreStrings.IsGenericImageAlt(safeAlt))
        {
            return string.IsNullOrWhiteSpace(errorMessage) ? $"[{label}]" : CoreStrings.ImageBlockedFallbackWithAlt(label, errorMessage);
        }

        return CoreStrings.ImageBlockedFallbackWithAlt(label, safeAlt!);
    }

    private readonly record struct ResolvedImageSource(
        string NormalizedUri,
        string? LocalFilePath,
        string? CleanRemoteUrl,
        MarkdownImageSourceKind SourceKind,
        int? WidthHint,
        int? HeightHint,
        RemoteImageLoadState LoadState,
        string? LoadError,
        string? BlockedFallbackText = null);
}
