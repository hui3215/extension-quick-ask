using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Localization;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace ExtensionQuickAsk.Services;

internal sealed record ClipboardSnapshot(
    bool HasImage,
    string? Text,
    int TextCharCount,
    ChatAttachment? ImageAttachment,
    IReadOnlyList<ChatAttachment>? AdditionalAttachments = null,
    IReadOnlyList<string>? StorageFileNames = null)
{
    public static ClipboardSnapshot Empty { get; } = new(false, null, 0, null);

    public bool HasAny => HasImage || TextCharCount > 0 || (StorageFileNames is { Count: > 0 });

    public IReadOnlyList<ChatAttachment> GetAllImageAttachments()
    {
        if (ImageAttachment is null && (AdditionalAttachments is null || AdditionalAttachments.Count == 0))
        {
            return [];
        }

        var list = new List<ChatAttachment>(1 + (AdditionalAttachments?.Count ?? 0));
        if (ImageAttachment is not null)
        {
            list.Add(ImageAttachment);
        }

        if (AdditionalAttachments is { Count: > 0 })
        {
            list.AddRange(AdditionalAttachments);
        }

        return list;
    }

    public string FormatSummary()
    {
        var imageCount = AdditionalAttachments is { Count: > 0 }
            ? (HasImage ? 1 : 0) + AdditionalAttachments.Count
            : (HasImage ? 1 : 0);

        if (StorageFileNames is { Count: > 0 })
        {
            var fileLabel = StorageFileNames.Count == 1
                ? StorageFileNames[0]
                : UiStrings.ClipboardFilesCount(StorageFileNames.Count);
            if (HasImage && TextCharCount > 0)
            {
                return UiStrings.ClipboardImagesAndTextWithFile(imageCount, TextCharCount, fileLabel);
            }

            if (HasImage)
            {
                return UiStrings.ClipboardImagesWithFile(imageCount, fileLabel);
            }

            if (TextCharCount > 0)
            {
                return UiStrings.ClipboardFileText(TextCharCount, fileLabel);
            }
        }

        if (HasImage && TextCharCount > 0)
        {
            return UiStrings.ClipboardImagesAndText(imageCount, TextCharCount);
        }

        if (HasImage)
        {
            return UiStrings.ClipboardImagesOnly(imageCount);
        }

        if (TextCharCount > 0)
        {
            return UiStrings.ClipboardTextOnly(TextCharCount);
        }

        return UiStrings.ClipboardEmpty;
    }

    public string FormatPreviewMarkdown(int maxTextChars = 260)
    {
        if (!HasAny)
        {
            return UiStrings.ClipboardEmptyMd;
        }

        var parts = string.Empty;
        if (HasImage)
        {
            var fileHint = StorageFileNames is { Count: > 0 }
                ? (AppLocalization.IsZh
                    ? $"（{string.Join("、", StorageFileNames)}）"
                    : $" ({string.Join(", ", StorageFileNames)})")
                : string.Empty;
            parts += UiStrings.ClipboardImageReadyMd(fileHint);
        }

        if (!string.IsNullOrWhiteSpace(Text))
        {
            var trimmed = Text.Trim();
            var snippet = trimmed.Length <= maxTextChars ? trimmed : trimmed[..maxTextChars] + "…";
            parts += UiStrings.ClipboardTextPreviewMd(TextCharCount, snippet);
        }

        return parts.Trim();
    }
}

internal static class ClipboardInspectionService
{
    private const long MetadataCacheTtlMs = 500;
    private const int MaxSafeEncodedImageBytes = 4_500_000;
    private const int MaxStorageItemsToInspect = 8;
    private const int MaxStorageImages = 4;
    private const int MaxStorageTextFiles = 4;
    private const uint MaxPngFallbackLongEdge = 2048;
    private const uint MaxJpegStartLongEdge = 2560;
    private const uint MinScaledDimension = 256;

    private static readonly Lock CacheLock = new();
    private static ClipboardSnapshot? _cachedMetadata;
    private static long _cachedMetadataAtMs;

    public static ClipboardSnapshot InspectCachedMetadata()
    {
        var now = Environment.TickCount64;
        lock (CacheLock)
        {
            if (_cachedMetadata is not null && now - _cachedMetadataAtMs <= MetadataCacheTtlMs)
            {
                return _cachedMetadata;
            }
        }

        var fresh = InspectInternal(loadImageBytes: false, timeoutMs: 350);
        lock (CacheLock)
        {
            _cachedMetadata = fresh;
            _cachedMetadataAtMs = Environment.TickCount64;
        }

        return fresh;
    }

    public static ClipboardSnapshot Inspect(bool loadImageBytes)
    {
        if (!loadImageBytes)
        {
            return InspectCachedMetadata();
        }

        var snap = InspectInternal(loadImageBytes: true, timeoutMs: 3000);
        lock (CacheLock)
        {
            _cachedMetadata = new ClipboardSnapshot(
                snap.HasImage,
                snap.Text,
                snap.TextCharCount,
                ImageAttachment: null,
                AdditionalAttachments: null,
                StorageFileNames: snap.StorageFileNames);
            _cachedMetadataAtMs = Environment.TickCount64;
        }

        return snap;
    }

    public static void InvalidateCache()
    {
        lock (CacheLock)
        {
            _cachedMetadata = null;
            _cachedMetadataAtMs = 0;
        }
    }

    private static ClipboardSnapshot InspectInternal(bool loadImageBytes, int timeoutMs)
    {
        ClipboardSnapshot? result = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = InspectOnStaThread(loadImageBytes);
            }
            catch
            {
                result = FallbackTextOnly();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        if (!thread.Join(TimeSpan.FromMilliseconds(timeoutMs)))
        {
            return _cachedMetadata ?? ClipboardSnapshot.Empty;
        }

        return result ?? ClipboardSnapshot.Empty;
    }

    private static ClipboardSnapshot InspectOnStaThread(bool loadImageBytes)
    {
        var view = Clipboard.GetContent();
        if (view is null)
        {
            return FallbackTextOnly();
        }

        var hasImage = view.Contains(StandardDataFormats.Bitmap);
        string? text = null;
        if (view.Contains(StandardDataFormats.Text))
        {
            try
            {
                text = view.GetTextAsync().AsTask().GetAwaiter().GetResult()?.Trim();
            }
            catch
            {
                text = null;
            }
        }

        ChatAttachment? imgAttachment = null;
        List<ChatAttachment>? additionalAttachments = null;
        List<string>? storageFileNames = null;

        if (hasImage && loadImageBytes)
        {
            try
            {
                var streamRef = view.GetBitmapAsync().AsTask().GetAwaiter().GetResult();
                if (streamRef is not null)
                {
                    using var rawStream = streamRef.OpenReadAsync().AsTask().GetAwaiter().GetResult();
                    var encoded = EncodeStreamToSafeImage(rawStream);
                    if (encoded is not null)
                    {
                        imgAttachment = new ChatAttachment(
                            FileName: $"clipboard_{DateTimeOffset.Now:HHmmss}{encoded.Value.Extension}",
                            MimeType: encoded.Value.MimeType,
                            IsImage: true,
                            Base64Data: Convert.ToBase64String(encoded.Value.Bytes),
                            SizeBytes: encoded.Value.Bytes.Length);
                    }
                }
            }
            catch
            {
                imgAttachment = null;
            }
        }

        if (view.Contains(StandardDataFormats.StorageItems))
        {
            try
            {
                var storageItems = view.GetStorageItemsAsync().AsTask().GetAwaiter().GetResult();
                if (storageItems is { Count: > 0 })
                {
                    InspectStorageItems(
                        storageItems,
                        loadImageBytes,
                        ref hasImage,
                        ref text,
                        ref imgAttachment,
                        ref additionalAttachments,
                        ref storageFileNames);
                }
            }
            catch
            {
                // Ignore transient Explorer clipboard access failures
            }
        }

        var textCount = string.IsNullOrEmpty(text) ? 0 : text.Length;
        return new ClipboardSnapshot(
            hasImage,
            text,
            textCount,
            imgAttachment,
            additionalAttachments,
            storageFileNames);
    }

    private static void InspectStorageItems(
        IReadOnlyList<IStorageItem> storageItems,
        bool loadImageBytes,
        ref bool hasImage,
        ref string? text,
        ref ChatAttachment? primaryImage,
        ref List<ChatAttachment>? additionalAttachments,
        ref List<string>? storageFileNames)
    {
        var inspected = 0;
        var loadedImages = primaryImage is not null ? 1 : 0;
        var loadedTextFiles = 0;
        var remainingTextChars = NativeFilePicker.MaxTextBytes;
        StringBuilder? textFilesBuilder = null;

        for (var i = 0; i < storageItems.Count && inspected < MaxStorageItemsToInspect; i++)
        {
            if (storageItems[i] is not StorageFile file || string.IsNullOrWhiteSpace(file.Path))
            {
                continue;
            }

            var path = file.Path;
            if (!File.Exists(path))
            {
                continue;
            }

            inspected++;
            var ext = Path.GetExtension(path);
            var fileName = Path.GetFileName(path);

            if (NativeFilePicker.IsSupportedImageExtension(ext))
            {
                long fileLength;
                try
                {
                    fileLength = new FileInfo(path).Length;
                }
                catch
                {
                    continue;
                }

                if (fileLength <= 0 || fileLength > NativeFilePicker.MaxImageBytes)
                {
                    continue;
                }

                hasImage = true;
                storageFileNames ??= [];
                storageFileNames.Add(fileName);

                if (!loadImageBytes || loadedImages >= MaxStorageImages)
                {
                    continue;
                }

                var loaded = LoadClipboardStorageImage(file, path, fileName, ext, fileLength);
                if (loaded is not null)
                {
                    if (primaryImage is null)
                    {
                        primaryImage = loaded;
                    }
                    else
                    {
                        additionalAttachments ??= [];
                        additionalAttachments.Add(loaded);
                    }

                    loadedImages++;
                }

                continue;
            }

            if (NativeFilePicker.IsCommonTextCodeExtension(ext))
            {
                storageFileNames ??= [];
                storageFileNames.Add(fileName);

                if (!string.IsNullOrEmpty(text) || loadedTextFiles >= MaxStorageTextFiles || remainingTextChars <= 0)
                {
                    continue;
                }

                var loadResult = NativeFilePicker.TryLoadAttachmentDetailed(path);
                if (loadResult.Attachment is not { IsImage: false } textAtt || string.IsNullOrEmpty(textAtt.TextContent))
                {
                    continue;
                }

                var content = textAtt.TextContent;
                if (content.Length > remainingTextChars)
                {
                    content = content[..remainingTextChars] + "\n\n" + UiStrings.ClipboardFilesTruncated;
                }

                textFilesBuilder ??= new StringBuilder(Math.Min(content.Length + 64, NativeFilePicker.MaxTextBytes));
                if (textFilesBuilder.Length > 0)
                {
                    textFilesBuilder.AppendLine().AppendLine();
                }

                textFilesBuilder.AppendLine(UiStrings.ClipboardFileHeader(fileName));
                textFilesBuilder.Append(content);
                remainingTextChars = Math.Max(0, remainingTextChars - content.Length);
                loadedTextFiles++;
            }
        }

        if (string.IsNullOrEmpty(text) && textFilesBuilder is { Length: > 0 })
        {
            text = textFilesBuilder.ToString().Trim();
        }
    }

    private static ChatAttachment? LoadClipboardStorageImage(
        StorageFile file,
        string path,
        string fileName,
        string ext,
        long fileLength)
    {
        // Re-encode BMP or oversized (>4.5MB) image files to stay below provider payload limits (e.g. Anthropic 5MB)
        var needsCompression = fileLength > MaxSafeEncodedImageBytes ||
                               string.Equals(ext, ".bmp", StringComparison.OrdinalIgnoreCase);

        if (needsCompression)
        {
            try
            {
                using var stream = file.OpenReadAsync().AsTask().GetAwaiter().GetResult();
                var encoded = EncodeStreamToSafeImage(stream);
                if (encoded is not null)
                {
                    var baseName = Path.GetFileNameWithoutExtension(fileName);
                    return new ChatAttachment(
                        FileName: $"{baseName}{encoded.Value.Extension}",
                        MimeType: encoded.Value.MimeType,
                        IsImage: true,
                        Base64Data: Convert.ToBase64String(encoded.Value.Bytes),
                        SizeBytes: encoded.Value.Bytes.Length);
                }
            }
            catch
            {
                // Fall back to direct load below if file is already within hard 8MB bound
            }
        }

        return NativeFilePicker.TryLoadAttachmentDetailed(path).Attachment;
    }

    private static (byte[] Bytes, string MimeType, string Extension)? EncodeStreamToSafeImage(IRandomAccessStream sourceStream)
    {
        var decoder = BitmapDecoder.CreateAsync(sourceStream).AsTask().GetAwaiter().GetResult();
        var origW = decoder.PixelWidth;
        var origH = decoder.PixelHeight;
        if (origW == 0 || origH == 0)
        {
            return null;
        }

        using var softwareBitmap = decoder.GetSoftwareBitmapAsync().AsTask().GetAwaiter().GetResult();

        // 1. Prefer crisp lossless PNG when it fits comfortably under the 4.5MB limit
        var pngBytes = EncodeSoftwareBitmap(softwareBitmap, BitmapEncoder.PngEncoderId, scaledWidth: 0, scaledHeight: 0);
        if (pngBytes.Length > 0 && pngBytes.Length <= MaxSafeEncodedImageBytes)
        {
            return (pngBytes, "image/png", ".png");
        }

        // 2. For HiDPI screenshots that slightly exceed 4.5MB, try proportionally downscaled PNG first to keep text sharp
        var maxDim = Math.Max(origW, origH);
        if (pngBytes.Length > MaxSafeEncodedImageBytes && maxDim > MinScaledDimension)
        {
            var ratioScale = Math.Clamp(
                Math.Sqrt((double)MaxSafeEncodedImageBytes / pngBytes.Length) * 0.85,
                0.35,
                0.85);
            var targetLongEdge = Math.Min(MaxPngFallbackLongEdge, Math.Max(MinScaledDimension, (uint)Math.Round(maxDim * ratioScale)));
            if (targetLongEdge < maxDim)
            {
                var (w, h) = ScaleKeepingAspect(origW, origH, targetLongEdge);
                var scaledPng = EncodeSoftwareBitmap(softwareBitmap, BitmapEncoder.PngEncoderId, w, h);
                if (scaledPng.Length > 0 && scaledPng.Length <= MaxSafeEncodedImageBytes)
                {
                    return (scaledPng, "image/png", ".png");
                }
            }
        }

        // 3. Fall back to JPEG compression with progressive proportional downscaling for dense HiDPI/4K captures
        using var jpegReadyBitmap = softwareBitmap.BitmapPixelFormat == BitmapPixelFormat.Bgra8 &&
                                    softwareBitmap.BitmapAlphaMode == BitmapAlphaMode.Ignore
            ? null
            : SoftwareBitmap.Convert(softwareBitmap, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore);
        var jpegSource = jpegReadyBitmap ?? softwareBitmap;

        var currentLongEdge = Math.Min(maxDim, MaxJpegStartLongEdge);
        byte[]? lastJpeg = null;

        for (var attempt = 0; attempt < 5; attempt++)
        {
            uint targetW = 0;
            uint targetH = 0;
            if (currentLongEdge < maxDim)
            {
                (targetW, targetH) = ScaleKeepingAspect(origW, origH, currentLongEdge);
            }

            var jpegBytes = EncodeSoftwareBitmap(jpegSource, BitmapEncoder.JpegEncoderId, targetW, targetH);
            if (jpegBytes.Length > 0)
            {
                lastJpeg = jpegBytes;
                if (jpegBytes.Length <= MaxSafeEncodedImageBytes)
                {
                    return (jpegBytes, "image/jpeg", ".jpg");
                }
            }

            if (currentLongEdge <= MinScaledDimension)
            {
                break;
            }

            currentLongEdge = Math.Max(MinScaledDimension, (uint)Math.Round(currentLongEdge * 0.72));
        }

        if (lastJpeg is { Length: > 0 and <= NativeFilePicker.MaxImageBytes })
        {
            return (lastJpeg, "image/jpeg", ".jpg");
        }

        return null;
    }

    private static byte[] EncodeSoftwareBitmap(
        SoftwareBitmap bitmap,
        Guid encoderId,
        uint scaledWidth,
        uint scaledHeight)
    {
        using var memStream = new InMemoryRandomAccessStream();
        var encoder = BitmapEncoder.CreateAsync(encoderId, memStream).AsTask().GetAwaiter().GetResult();
        encoder.SetSoftwareBitmap(bitmap);

        if (scaledWidth > 0 && scaledHeight > 0)
        {
            encoder.BitmapTransform.ScaledWidth = scaledWidth;
            encoder.BitmapTransform.ScaledHeight = scaledHeight;
            encoder.BitmapTransform.InterpolationMode = BitmapInterpolationMode.Fant;
        }

        encoder.FlushAsync().AsTask().GetAwaiter().GetResult();

        using var ms = new MemoryStream((int)Math.Min(memStream.Size, int.MaxValue));
        using var netStream = memStream.AsStreamForRead();
        netStream.Position = 0;
        netStream.CopyTo(ms);
        return ms.ToArray();
    }

    private static (uint Width, uint Height) ScaleKeepingAspect(uint origWidth, uint origHeight, uint targetLongEdge)
    {
        if (origWidth >= origHeight)
        {
            var scale = (double)targetLongEdge / origWidth;
            var h = Math.Max(1u, (uint)Math.Round(origHeight * scale));
            return (Math.Max(1u, targetLongEdge), h);
        }
        else
        {
            var scale = (double)targetLongEdge / origHeight;
            var w = Math.Max(1u, (uint)Math.Round(origWidth * scale));
            return (w, Math.Max(1u, targetLongEdge));
        }
    }

    private static ClipboardSnapshot FallbackTextOnly()
    {
        try
        {
            var text = ClipboardHelper.GetText()?.Trim();
            var len = string.IsNullOrEmpty(text) ? 0 : text.Length;
            return new ClipboardSnapshot(false, text, len, null);
        }
        catch
        {
            return ClipboardSnapshot.Empty;
        }
    }
}
