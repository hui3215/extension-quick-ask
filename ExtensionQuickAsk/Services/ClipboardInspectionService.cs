using System;
using System.Collections.Generic;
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
    public bool HasAny => HasImage || TextCharCount > 0;

    public string FormatSummary()
    {
        if (HasImage && TextCharCount > 0)
        {
            return $"已检测到 1 张图片 与 {TextCharCount} 字符";
        }

        if (HasImage)
        {
            return "已检测到 1 张剪贴板图片";
        }

        if (TextCharCount > 0)
        {
            return $"已检测到 {TextCharCount} 字符文本";
        }

        return "当前剪贴板为空";
    }
}

internal static class ClipboardInspectionService
{
    public static ClipboardSnapshot Inspect(bool loadImageBytes)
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
        thread.Join(TimeSpan.FromSeconds(3));

        return result ?? FallbackTextOnly();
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
            return new ClipboardSnapshot(false, null, 0, null);
        }
    }
}
