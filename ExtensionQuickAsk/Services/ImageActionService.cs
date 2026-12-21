using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Pages;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace ExtensionQuickAsk.Services;

internal static partial class ImageActionService
{
    private const uint CfDib = 8;
    private const uint CfHdrop = 15;
    private const uint GmemMoveable = 0x0002;
    private const uint GmemZeroInit = 0x0040;
    private const long MaxDibPixels = 64_000_000;

    private static readonly HashSet<string> RasterClipboardExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif", ".tif", ".tiff",
    };

    public static ICommandResult OpenImage(ExtractedMarkdownImage image)
    {
        if (!string.IsNullOrWhiteSpace(image.LocalFilePath))
        {
            return OpenLocalImage(image.LocalFilePath);
        }

        if (!string.IsNullOrWhiteSpace(image.CleanRemoteUrl))
        {
            return OpenRemoteUrl(image.CleanRemoteUrl);
        }

        return ShowErrorToast(UiStrings.ImgNoOpenableSource);
    }

    public static ICommandResult OpenLocalImage(string? localPath)
    {
        if (string.IsNullOrWhiteSpace(localPath))
        {
            return ShowErrorToast(UiStrings.ImgPathEmpty);
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(localPath);
        }
        catch (Exception)
        {
            return ShowErrorToast(UiStrings.ImgPathInvalid);
        }

        if (!File.Exists(fullPath))
        {
            return ShowErrorToast(UiStrings.ImgFileMissing);
        }

        if (!MarkdownImageProcessor.IsSafeImageFileExtension(fullPath))
        {
            return ShowErrorToast(UiStrings.ImgUnsafeExt);
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = fullPath,
                UseShellExecute = true,
            });
            return CommandResult.KeepOpen();
        }
        catch (Exception ex)
        {
            return ShowErrorToast(UiStrings.ImgOpenFailed(ex.Message));
        }
    }

    public static ICommandResult OpenRemoteUrl(string? rawUrl)
    {
        var clean = MarkdownImageProcessor.StripCmdPalHints(rawUrl);
        if (string.IsNullOrWhiteSpace(clean) ||
            !Uri.TryCreate(clean, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return ShowErrorToast(UiStrings.ImgHttpUrlOnly);
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = uri.AbsoluteUri,
                UseShellExecute = true,
            });
            return CommandResult.KeepOpen();
        }
        catch (Exception ex)
        {
            return ShowErrorToast(UiStrings.ImgOpenBrowserFailed(ex.Message));
        }
    }

    public static ICommandResult RevealInExplorer(string? localPath)
    {
        if (string.IsNullOrWhiteSpace(localPath))
        {
            return ShowErrorToast(UiStrings.ImgNoRevealFile);
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(localPath);
        }
        catch (Exception)
        {
            return ShowErrorToast(UiStrings.ImgPathInvalid);
        }

        if (!File.Exists(fullPath) || fullPath.Contains('"', StringComparison.Ordinal))
        {
            return ShowErrorToast(UiStrings.ImgLocalMissing);
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{fullPath}\"",
                UseShellExecute = false,
            });
            return CommandResult.KeepOpen();
        }
        catch (Exception ex)
        {
            return ShowErrorToast(UiStrings.ImgOpenExplorerFailed(ex.Message));
        }
    }

    public static ICommandResult OpenDirectory(string? directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
        {
            return ShowErrorToast(UiStrings.ImgCacheDirEmpty);
        }

        try
        {
            var fullDir = Path.GetFullPath(directoryPath);
            Directory.CreateDirectory(fullDir);
            var psi = new ProcessStartInfo
            {
                FileName = "explorer.exe",
                UseShellExecute = false,
            };
            psi.ArgumentList.Add(fullDir);
            Process.Start(psi);
            return CommandResult.KeepOpen();
        }
        catch (Exception ex)
        {
            return ShowErrorToast(UiStrings.ImgOpenDirFailed(ex.Message));
        }
    }

    public static ICommandResult CopyImageSource(AppServices services, ExtractedMarkdownImage image, bool preferRemoteUrl = false)
    {
        var copyRemote = preferRemoteUrl && !string.IsNullOrWhiteSpace(image.CleanRemoteUrl);
        var value = copyRemote
            ? image.CleanRemoteUrl
            : (!string.IsNullOrWhiteSpace(image.LocalFilePath)
                ? image.LocalFilePath
                : (!string.IsNullOrWhiteSpace(image.CleanRemoteUrl)
                    ? image.CleanRemoteUrl
                    : MarkdownImageProcessor.StripCmdPalHints(image.OriginalSource)));

        if (string.IsNullOrWhiteSpace(value))
        {
            return ShowErrorToast(UiStrings.ImgNoCopyableSource);
        }

        var label = copyRemote || string.IsNullOrWhiteSpace(image.LocalFilePath)
            ? UiStrings.ImgCopiedUrl
            : UiStrings.ImgCopiedLocalPath;
        return SessionCommandBuilder.CopyTextWithSettingsFeedback(services, value, label);
    }

    public static ICommandResult RetryRemoteImage(AppServices services, string? cleanRemoteUrl)
    {
        if (string.IsNullOrWhiteSpace(cleanRemoteUrl))
        {
            return ShowErrorToast(UiStrings.ImgRetryMissingUrl);
        }

        if (!services.SettingsManager.GetSnapshot().AllowRemoteImageLoading)
        {
            return ShowErrorToast(UiStrings.ImgRetryDisabledInSettings);
        }

        if (!services.RemoteImageCache.Retry(cleanRemoteUrl))
        {
            return ShowErrorToast(UiStrings.ImgRetryBlocked);
        }

        return CommandResult.ShowToast(new ToastArgs
        {
            Message = UiStrings.ImgReloadingToast,
            Result = CommandResult.KeepOpen(),
        });
    }

    public static ICommandResult CopyLocalImageToClipboard(AppServices services, string? localPath)
    {
        if (string.IsNullOrWhiteSpace(localPath))
        {
            return ShowErrorToast(UiStrings.ImgBitmapLocalOnly);
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(localPath);
        }
        catch (Exception)
        {
            return ShowErrorToast(UiStrings.ImgPathInvalid);
        }

        if (!File.Exists(fullPath))
        {
            return ShowErrorToast(UiStrings.ImgFileMissing);
        }

        if (!MarkdownImageProcessor.IsSafeImageFileExtension(fullPath))
        {
            return ShowErrorToast(UiStrings.ImgUnsupportedCopyType);
        }

        var (ok, copiedBitmap, error) = TrySetImageClipboardOnSta(fullPath);
        if (!ok)
        {
            return ShowErrorToast(string.IsNullOrWhiteSpace(error) ? UiStrings.ImgCopyClipboardFailed : UiStrings.ImgCopyClipboardFailedWithReason(error));
        }

        var fileName = Path.GetFileName(fullPath);
        var successMessage = copiedBitmap
            ? UiStrings.ImgCopiedBitmapToast(fileName)
            : UiStrings.ImgCopiedFileToast(fileName);

        var hideAfterCopy = services.SettingsManager.GetSnapshot().HideAfterCopy;
        if (hideAfterCopy)
        {
            new ToastStatusMessage(new StatusMessage
            {
                Message = successMessage,
                State = MessageState.Success,
            }).Show();
            return CommandResult.Hide();
        }

        return CommandResult.ShowToast(new ToastArgs
        {
            Message = successMessage,
            Result = CommandResult.KeepOpen(),
        });
    }

    private static (bool Ok, bool CopiedBitmap, string? Error) TrySetImageClipboardOnSta(string fullPath)
    {
        var ok = false;
        var copiedBitmap = false;
        string? error = null;

        var thread = new Thread(() =>
        {
            try
            {
                byte[]? pngBytes = null;
                byte[]? dibBytes = null;

                var ext = Path.GetExtension(fullPath);
                if (RasterClipboardExtensions.Contains(ext))
                {
                    (pngBytes, dibBytes) = TryBuildRasterClipboardPayloads(fullPath, ext);
                }

                var hdropBytes = BuildDropFilesPayload(fullPath);

                var opened = false;
                for (var attempt = 0; attempt < 5; attempt++)
                {
                    if (OpenClipboard(0))
                    {
                        opened = true;
                        break;
                    }

                    Thread.Sleep(25);
                }

                if (!opened)
                {
                    error = UiStrings.ImgClipboardBusy;
                    return;
                }

                try
                {
                    if (!EmptyClipboard())
                    {
                        error = UiStrings.ImgClipboardClearFailed;
                        return;
                    }

                    var anyWritten = false;
                    if (pngBytes is { Length: > 0 })
                    {
                        var pngFormat = RegisterClipboardFormatW("PNG");
                        if (pngFormat != 0 && TryWriteClipboardMemory(pngFormat, pngBytes))
                        {
                            anyWritten = true;
                            copiedBitmap = true;
                        }
                    }

                    if (dibBytes is { Length: > 0 } && TryWriteClipboardMemory(CfDib, dibBytes))
                    {
                        anyWritten = true;
                        copiedBitmap = true;
                    }

                    if (TryWriteClipboardMemory(CfHdrop, hdropBytes))
                    {
                        anyWritten = true;
                    }

                    ok = anyWritten;
                    if (!ok)
                    {
                        error = UiStrings.ImgClipboardWriteFailed;
                    }
                }
                finally
                {
                    CloseClipboard();
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(5)))
        {
            return (false, false, UiStrings.ImgClipboardTimeout);
        }

        return (ok, copiedBitmap, error);
    }

    private static (byte[]? PngBytes, byte[]? DibBytes) TryBuildRasterClipboardPayloads(string fullPath, string ext)
    {
        try
        {
            byte[]? pngBytes = string.Equals(ext, ".png", StringComparison.OrdinalIgnoreCase)
                ? File.ReadAllBytes(fullPath)
                : null;

            using var fileStream = File.OpenRead(fullPath);
            using var randomAccess = fileStream.AsRandomAccessStream();
            var decoder = BitmapDecoder.CreateAsync(randomAccess).AsTask().GetAwaiter().GetResult();

            if (pngBytes is null)
            {
                using var softwareBitmap = decoder.GetSoftwareBitmapAsync(
                    BitmapPixelFormat.Bgra8,
                    BitmapAlphaMode.Premultiplied,
                    new BitmapTransform(),
                    ExifOrientationMode.RespectExifOrientation,
                    ColorManagementMode.DoNotColorManage).AsTask().GetAwaiter().GetResult();
                using var memStream = new InMemoryRandomAccessStream();
                var encoder = BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, memStream).AsTask().GetAwaiter().GetResult();
                encoder.SetSoftwareBitmap(softwareBitmap);
                encoder.FlushAsync().AsTask().GetAwaiter().GetResult();

                using var ms = new MemoryStream();
                using var readStream = memStream.AsStreamForRead();
                readStream.Position = 0;
                readStream.CopyTo(ms);
                pngBytes = ms.ToArray();
            }

            byte[]? dibBytes = null;
            var width = decoder.OrientedPixelWidth;
            var height = decoder.OrientedPixelHeight;
            if (width > 0 && height > 0 && (long)width * height <= MaxDibPixels)
            {
                var pixelData = decoder.GetPixelDataAsync(
                    BitmapPixelFormat.Bgra8,
                    BitmapAlphaMode.Straight,
                    new BitmapTransform(),
                    ExifOrientationMode.RespectExifOrientation,
                    ColorManagementMode.DoNotColorManage).AsTask().GetAwaiter().GetResult();
                var bgra = pixelData.DetachPixelData();
                dibBytes = BuildDibFromBgra(bgra, (int)width, (int)height);
            }

            return (pngBytes, dibBytes);
        }
        catch (Exception)
        {
            return (null, null);
        }
    }

    private static byte[] BuildDibFromBgra(byte[] bgra, int width, int height)
    {
        const int headerSize = 40;
        var stride = width * 4;
        var imageSize = stride * height;
        var dib = new byte[headerSize + imageSize];
        var span = dib.AsSpan();

        // BITMAPINFOHEADER (bottom-up 32-bit BI_RGB)
        BinaryPrimitives.WriteInt32LittleEndian(span[0..4], headerSize);
        BinaryPrimitives.WriteInt32LittleEndian(span[4..8], width);
        BinaryPrimitives.WriteInt32LittleEndian(span[8..12], height);
        BinaryPrimitives.WriteInt16LittleEndian(span[12..14], 1);
        BinaryPrimitives.WriteInt16LittleEndian(span[14..16], 32);
        BinaryPrimitives.WriteInt32LittleEndian(span[16..20], 0);
        BinaryPrimitives.WriteInt32LittleEndian(span[20..24], imageSize);

        for (var y = 0; y < height; y++)
        {
            var srcRow = y * stride;
            var dstRow = headerSize + ((height - 1 - y) * stride);
            for (var x = 0; x < stride; x += 4)
            {
                var b = bgra[srcRow + x];
                var g = bgra[srcRow + x + 1];
                var r = bgra[srcRow + x + 2];
                var a = bgra[srcRow + x + 3];

                if (a == 255)
                {
                    dib[dstRow + x] = b;
                    dib[dstRow + x + 1] = g;
                    dib[dstRow + x + 2] = r;
                    dib[dstRow + x + 3] = 255;
                }
                else
                {
                    var inv = 255 - a;
                    dib[dstRow + x] = (byte)(((b * a) + (255 * inv)) / 255);
                    dib[dstRow + x + 1] = (byte)(((g * a) + (255 * inv)) / 255);
                    dib[dstRow + x + 2] = (byte)(((r * a) + (255 * inv)) / 255);
                    dib[dstRow + x + 3] = 255;
                }
            }
        }

        return dib;
    }

    private static byte[] BuildDropFilesPayload(string fullPath)
    {
        const int headerSize = 20;
        var pathBytes = Encoding.Unicode.GetBytes(fullPath + "\0\0");
        var payload = new byte[headerSize + pathBytes.Length];
        var header = payload.AsSpan(0, headerSize);

        // DROPFILES { pFiles = 20, pt = (0, 0), fNC = 0, fWide = 1 }
        BinaryPrimitives.WriteInt32LittleEndian(header[0..4], headerSize);
        BinaryPrimitives.WriteInt32LittleEndian(header[16..20], 1);
        System.Buffer.BlockCopy(pathBytes, 0, payload, headerSize, pathBytes.Length);
        return payload;
    }

    private static bool TryWriteClipboardMemory(uint format, byte[] data)
    {
        var hGlobal = GlobalAlloc(GmemMoveable | GmemZeroInit, (nuint)data.Length);
        if (hGlobal == 0)
        {
            return false;
        }

        var locked = GlobalLock(hGlobal);
        if (locked == 0)
        {
            GlobalFree(hGlobal);
            return false;
        }

        try
        {
            Marshal.Copy(data, 0, locked, data.Length);
        }
        finally
        {
            GlobalUnlock(hGlobal);
        }

        if (SetClipboardData(format, hGlobal) == 0)
        {
            GlobalFree(hGlobal);
            return false;
        }

        // Ownership transferred to the Windows clipboard upon success
        return true;
    }

    private static CommandResult ShowErrorToast(string message) =>
        CommandResult.ShowToast(new ToastArgs
        {
            Message = message,
            Result = CommandResult.KeepOpen(),
        });

    [LibraryImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenClipboard(nint hWndNewOwner);

    [LibraryImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseClipboard();

    [LibraryImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EmptyClipboard();

    [LibraryImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint SetClipboardData(uint uFormat, nint hMem);

    [LibraryImport("user32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint RegisterClipboardFormatW(string lpszFormat);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint GlobalAlloc(uint uFlags, nuint dwBytes);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint GlobalLock(nint hMem);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalUnlock(nint hMem);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint GlobalFree(nint hMem);
}
