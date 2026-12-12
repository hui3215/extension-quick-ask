using System;
using System.IO;
using System.Threading;
using ExtensionQuickAsk.Core.Models;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace ExtensionQuickAsk.Services;

internal sealed record ClipboardSnapshot(
    bool HasImage,
    string? Text,
    int TextCharCount,
    ChatAttachment? ImageAttachment)
{
    public static ClipboardSnapshot Empty { get; } = new(false, null, 0, null);

    public bool HasAny => HasImage || TextCharCount > 0;

    public string FormatSummary()
    {
        if (HasImage && TextCharCount > 0)
        {
            return $"1 张图片 + {TextCharCount} 字文本";
        }

        if (HasImage)
        {
            return "1 张剪贴板图片";
        }

        if (TextCharCount > 0)
        {
            return $"{TextCharCount} 字文本";
        }

        return "当前剪贴板为空";
    }

    public string FormatPreviewMarkdown(int maxTextChars = 260)
    {
        if (!HasAny)
        {
            return "*当前剪贴板为空。*";
        }

        var parts = string.Empty;
        if (HasImage)
        {
            parts += "> **剪贴板图片**：已就绪，提交时自动编码为 PNG 附带给视觉模型。\n\n";
        }

        if (!string.IsNullOrWhiteSpace(Text))
        {
            var trimmed = Text.Trim();
            var snippet = trimmed.Length <= maxTextChars ? trimmed : trimmed[..maxTextChars] + "…";
            parts += $"**剪贴板文本**（{TextCharCount} 字符）：\n\n```\n{snippet}\n```";
        }

        return parts.Trim();
    }
}

internal static class ClipboardInspectionService
{
    private const long MetadataCacheTtlMs = 500;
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
            _cachedMetadata = new ClipboardSnapshot(snap.HasImage, snap.Text, snap.TextCharCount, null);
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
        if (hasImage && loadImageBytes)
        {
            try
            {
                var streamRef = view.GetBitmapAsync().AsTask().GetAwaiter().GetResult();
                if (streamRef is not null)
                {
                    using var rawStream = streamRef.OpenReadAsync().AsTask().GetAwaiter().GetResult();
                    var pngBytes = EncodeStreamToPngBytes(rawStream);
                    if (pngBytes is { Length: > 0 })
                    {
                        imgAttachment = new ChatAttachment(
                            FileName: $"clipboard_{DateTimeOffset.Now:HHmmss}.png",
                            MimeType: "image/png",
                            IsImage: true,
                            Base64Data: Convert.ToBase64String(pngBytes),
                            SizeBytes: pngBytes.Length);
                    }
                }
            }
            catch
            {
                imgAttachment = null;
            }
        }

        var textCount = string.IsNullOrEmpty(text) ? 0 : text.Length;
        return new ClipboardSnapshot(hasImage, text, textCount, imgAttachment);
    }

    private static byte[]? EncodeStreamToPngBytes(IRandomAccessStream sourceStream)
    {
        var decoder = BitmapDecoder.CreateAsync(sourceStream).AsTask().GetAwaiter().GetResult();
        using var softwareBitmap = decoder.GetSoftwareBitmapAsync().AsTask().GetAwaiter().GetResult();
        using var memStream = new InMemoryRandomAccessStream();
        var encoder = BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, memStream).AsTask().GetAwaiter().GetResult();
        encoder.SetSoftwareBitmap(softwareBitmap);
        encoder.FlushAsync().AsTask().GetAwaiter().GetResult();

        using var ms = new MemoryStream();
        using var netStream = memStream.AsStreamForRead();
        netStream.Position = 0;
        netStream.CopyTo(ms);
        return ms.ToArray();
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
