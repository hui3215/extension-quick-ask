using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Localization;
using Windows.Win32;

namespace ExtensionQuickAsk.Services;

internal sealed record AttachmentLoadResult(
    ChatAttachment? Attachment,
    string? ErrorMessage = null,
    bool IsOversizedImage = false,
    bool IsBinaryRejected = false);

internal sealed record AttachmentPickResult(
    IReadOnlyList<ChatAttachment> Attachments,
    IReadOnlyList<string> Errors,
    int OversizedImageCount,
    int BinaryRejectedCount)
{
    public static AttachmentPickResult Empty { get; } = new([], [], 0, 0);

    public bool HasAnyOutcome => Attachments.Count > 0 || Errors.Count > 0;
}

internal static class NativeFilePicker
{
    public const int MaxImageBytes = 8 * 1024 * 1024;
    public const int MaxTextBytes = 120 * 1024;

    private const int BinaryInspectionBytes = 8192;
    private const int OfnAllowMultiSelect = 0x00000200;
    private const int OfnFileMustExist = 0x00001000;
    private const int OfnNoChangeDir = 0x00000008;
    private const int OfnExplorer = 0x00080000;

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp",
    };

    private static readonly HashSet<string> CommonTextCodeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".markdown", ".csv", ".tsv", ".json", ".jsonc", ".jsonl",
        ".xml", ".xaml", ".yaml", ".yml", ".toml", ".ini", ".cfg", ".conf", ".env",
        ".cs", ".fs", ".vb", ".csproj", ".fsproj", ".vbproj", ".sln", ".props", ".targets",
        ".py", ".pyi", ".js", ".mjs", ".cjs", ".jsx", ".ts", ".mts", ".cts", ".tsx",
        ".java", ".kt", ".kts", ".scala", ".go", ".rs", ".c", ".h", ".cpp", ".cc", ".cxx", ".hpp", ".hh",
        ".swift", ".rb", ".php", ".lua", ".r", ".dart", ".ex", ".exs", ".zig",
        ".sql", ".graphql", ".gql", ".proto", ".dockerfile",
        ".html", ".htm", ".css", ".scss", ".sass", ".less", ".svg",
        ".sh", ".bash", ".zsh", ".ps1", ".psm1", ".psd1", ".bat", ".cmd",
        ".log", ".diff", ".patch", ".gitignore", ".editorconfig",
    };

    private static readonly HashSet<string> KnownBinaryExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".sys", ".pdb", ".lib", ".obj", ".o", ".so", ".dylib", ".bin", ".dat",
        ".zip", ".7z", ".rar", ".tar", ".gz", ".bz2", ".xz", ".cab", ".msi", ".msix", ".appx", ".iso",
        ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".odt", ".ods", ".odp",
        ".mp3", ".wav", ".flac", ".aac", ".ogg", ".m4a", ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm",
        ".db", ".sqlite", ".sqlite3", ".mdb", ".accdb",
        ".class", ".jar", ".war", ".pyc", ".pyo", ".wasm",
        ".ttf", ".otf", ".woff", ".woff2", ".eot", ".ico", ".cur",
    };

    public static bool IsSupportedImageExtension(string? extension) =>
        !string.IsNullOrWhiteSpace(extension) && ImageExtensions.Contains(extension.Trim());

    public static bool IsCommonTextCodeExtension(string? extension) =>
        !string.IsNullOrWhiteSpace(extension) && CommonTextCodeExtensions.Contains(extension.Trim());

    public static IReadOnlyList<ChatAttachment> PickAttachments(bool imagesOnly) =>
        PickAttachmentsDetailed(imagesOnly).Attachments;

    public static AttachmentPickResult PickAttachmentsDetailed(bool imagesOnly)
    {
        var selectedPaths = ShowOpenDialog(imagesOnly);
        if (selectedPaths.Count == 0)
        {
            return AttachmentPickResult.Empty;
        }

        var attachments = new List<ChatAttachment>(selectedPaths.Count);
        var errors = new List<string>();
        var oversizedImageCount = 0;
        var binaryRejectedCount = 0;

        foreach (var path in selectedPaths)
        {
            var result = TryLoadAttachmentDetailed(path);
            if (result.Attachment is not null)
            {
                attachments.Add(result.Attachment);
            }
            else
            {
                if (result.IsOversizedImage)
                {
                    oversizedImageCount++;
                }

                if (result.IsBinaryRejected)
                {
                    binaryRejectedCount++;
                }

                if (!string.IsNullOrWhiteSpace(result.ErrorMessage))
                {
                    errors.Add(result.ErrorMessage);
                }
            }
        }

        return new AttachmentPickResult(attachments, errors, oversizedImageCount, binaryRejectedCount);
    }

    public static string? PickJsonFile(string? dialogTitle = null) =>
        PickSingleFile(
            string.IsNullOrWhiteSpace(dialogTitle) ? UiStrings.FilePickerDefaultJsonTitle : dialogTitle,
            UiStrings.FilePickerJsonFilter,
            initialDirectory: null);

    public static string? PickZipFile(string? dialogTitle = null, string? initialDirectory = null) =>
        PickSingleFile(
            string.IsNullOrWhiteSpace(dialogTitle) ? UiStrings.FilePickerDefaultZipTitle : dialogTitle,
            UiStrings.FilePickerZipFilter,
            initialDirectory);

    private static string? PickSingleFile(string effectiveTitle, string filter, string? initialDirectory)
    {
        var ownerHwnd = GetCurrentOwnerHwnd();
        var effectiveInitialDir = !string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory)
            ? initialDirectory
            : null;
        string? selectedPath = null;
        var thread = new Thread(() =>
        {
            const int bufferChars = 4096;
            var fileBuffer = Marshal.AllocHGlobal(bufferChars * 2);
            try
            {
                Marshal.WriteInt16(fileBuffer, 0);
                var ofn = new OpenFileName
                {
                    lStructSize = Marshal.SizeOf<OpenFileName>(),
                    hwndOwner = ownerHwnd,
                    lpstrFilter = filter,
                    nFilterIndex = 1,
                    lpstrFile = fileBuffer,
                    nMaxFile = bufferChars,
                    lpstrInitialDir = effectiveInitialDir,
                    lpstrTitle = effectiveTitle,
                    Flags = OfnExplorer | OfnFileMustExist | OfnNoChangeDir,
                };

                if (GetOpenFileNameW(ref ofn))
                {
                    var raw = Marshal.PtrToStringUni(fileBuffer);
                    if (!string.IsNullOrWhiteSpace(raw) && File.Exists(raw))
                    {
                        selectedPath = raw;
                    }
                }
            }
            catch
            {
                // Ignore dialog errors
            }
            finally
            {
                Marshal.FreeHGlobal(fileBuffer);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        thread.Join();
        return selectedPath;
    }

    public static ChatAttachment? TryLoadAttachment(string filePath) =>
        TryLoadAttachmentDetailed(filePath).Attachment;

    public static AttachmentLoadResult TryLoadAttachmentDetailed(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return new AttachmentLoadResult(null, UiStrings.FileNotFoundOrInaccessible);
        }

        try
        {
            var info = new FileInfo(filePath);
            var ext = info.Extension;

            if (ImageExtensions.Contains(ext))
            {
                if (info.Length <= 0)
                {
                    return new AttachmentLoadResult(null, UiStrings.FileImageEmpty(info.Name));
                }

                if (info.Length > MaxImageBytes)
                {
                    var sizeMb = info.Length / (1024.0 * 1024.0);
                    return new AttachmentLoadResult(
                        Attachment: null,
                        ErrorMessage: UiStrings.FileImageTooLargeMb(info.Name, sizeMb),
                        IsOversizedImage: true);
                }

                var imageBytes = ReadBoundedBytes(filePath, MaxImageBytes, out var exceededImageCap, out _);
                if (exceededImageCap)
                {
                    return new AttachmentLoadResult(
                        Attachment: null,
                        ErrorMessage: UiStrings.FileImageExceeds8Mb(info.Name),
                        IsOversizedImage: true);
                }

                if (imageBytes.Length == 0)
                {
                    return new AttachmentLoadResult(null, UiStrings.FileImageEmpty(info.Name));
                }

                var mime = ext.ToLowerInvariant() switch
                {
                    ".png" => "image/png",
                    ".webp" => "image/webp",
                    ".gif" => "image/gif",
                    ".bmp" => "image/bmp",
                    _ => "image/jpeg",
                };

                return new AttachmentLoadResult(new ChatAttachment(
                    FileName: info.Name,
                    MimeType: mime,
                    IsImage: true,
                    Base64Data: Convert.ToBase64String(imageBytes),
                    SizeBytes: imageBytes.Length));
            }

            if (KnownBinaryExtensions.Contains(ext))
            {
                return new AttachmentLoadResult(
                    Attachment: null,
                    ErrorMessage: UiStrings.FileBinaryFormatRejected(info.Name, ext),
                    IsBinaryRejected: true);
            }

            // Stream-read at most MaxTextBytes + 1 bytes instead of loading entire large files into memory
            var sampleBytes = ReadBoundedBytes(filePath, MaxTextBytes, out var truncated, out var totalFileLength);
            var effectiveLength = Math.Min(sampleBytes.Length, MaxTextBytes);

            var (encoding, bomLength, isWideUnicodeBom) = DetectBomEncoding(sampleBytes.AsSpan(0, effectiveLength));

            if (!isWideUnicodeBom && LooksLikeBinaryContent(sampleBytes.AsSpan(bomLength, effectiveLength - bomLength)))
            {
                return new AttachmentLoadResult(
                    Attachment: null,
                    ErrorMessage: UiStrings.FileBinaryContentRejected(info.Name),
                    IsBinaryRejected: true);
            }

            var decodeLength = effectiveLength - bomLength;
            if (truncated)
            {
                decodeLength = TrimIncompleteTrailingSequence(sampleBytes.AsSpan(bomLength, decodeLength), encoding);
            }

            var text = decodeLength > 0
                ? encoding.GetString(sampleBytes, bomLength, decodeLength)
                : string.Empty;

            if (truncated)
            {
                text += "\n\n" + UiStrings.FileTextTruncatedNotice;
            }

            var reportedSize = totalFileLength > int.MaxValue ? int.MaxValue : (int)Math.Max(0, totalFileLength);
            return new AttachmentLoadResult(new ChatAttachment(
                FileName: info.Name,
                MimeType: "text/plain",
                IsImage: false,
                TextContent: text,
                SizeBytes: reportedSize));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            var name = Path.GetFileName(filePath);
            return new AttachmentLoadResult(null, UiStrings.FileReadFailed(name, ex.Message));
        }
    }

    private static byte[] ReadBoundedBytes(string filePath, int maxBytes, out bool exceeded, out long totalFileLength)
    {
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        totalFileLength = fs.Length;
        var targetCap = maxBytes + 1;
        var initialAlloc = totalFileLength > 0 && totalFileLength < targetCap
            ? (int)totalFileLength
            : targetCap;
        var buffer = new byte[Math.Max(1, initialAlloc)];
        var totalRead = 0;

        while (totalRead < targetCap)
        {
            var remaining = Math.Min(buffer.Length - totalRead, targetCap - totalRead);
            if (remaining <= 0)
            {
                Array.Resize(ref buffer, targetCap);
                remaining = targetCap - totalRead;
            }

            var read = fs.Read(buffer, totalRead, remaining);
            if (read <= 0)
            {
                break;
            }

            totalRead += read;
        }

        exceeded = totalRead > maxBytes;
        var finalLen = Math.Min(totalRead, maxBytes);
        if (finalLen == 0)
        {
            return [];
        }

        if (buffer.Length == finalLen)
        {
            return buffer;
        }

        var trimmed = new byte[finalLen];
        Buffer.BlockCopy(buffer, 0, trimmed, 0, finalLen);
        return trimmed;
    }

    private static (Encoding Encoding, int BomLength, bool IsWideUnicodeBom) DetectBomEncoding(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
        {
            return (Encoding.UTF8, 3, false);
        }

        if (data.Length >= 4 && data[0] == 0xFF && data[1] == 0xFE && data[2] == 0x00 && data[3] == 0x00)
        {
            return (Encoding.UTF32, 4, true);
        }

        if (data.Length >= 4 && data[0] == 0x00 && data[1] == 0x00 && data[2] == 0xFE && data[3] == 0xFF)
        {
            return (new UTF32Encoding(bigEndian: true, byteOrderMark: true), 4, true);
        }

        if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE)
        {
            return (Encoding.Unicode, 2, true);
        }

        if (data.Length >= 2 && data[0] == 0xFE && data[1] == 0xFF)
        {
            return (Encoding.BigEndianUnicode, 2, true);
        }

        return (Encoding.UTF8, 0, false);
    }

    private static bool LooksLikeBinaryContent(ReadOnlySpan<byte> payload)
    {
        if (payload.IsEmpty)
        {
            return false;
        }

        var inspectLen = Math.Min(payload.Length, BinaryInspectionBytes);
        var suspiciousControlCount = 0;

        for (var i = 0; i < inspectLen; i++)
        {
            var b = payload[i];
            if (b == 0x00)
            {
                return true;
            }

            if ((b < 0x09) || (b > 0x0D && b < 0x20 && b != 0x1B) || b == 0x7F)
            {
                suspiciousControlCount++;
            }
        }

        return inspectLen >= 32 && (double)suspiciousControlCount / inspectLen > 0.10;
    }

    private static int TrimIncompleteTrailingSequence(ReadOnlySpan<byte> payload, Encoding encoding)
    {
        if (payload.IsEmpty)
        {
            return 0;
        }

        if (encoding is UnicodeEncoding)
        {
            return payload.Length & ~1;
        }

        if (encoding is UTF32Encoding)
        {
            return payload.Length & ~3;
        }

        if (encoding is UTF8Encoding)
        {
            // Backtrack past trailing UTF-8 continuation bytes (10xxxxxx) to check if the leading byte is complete
            var len = payload.Length;
            var check = Math.Min(len, 4);
            var startIdx = len - 1;
            var contCount = 0;
            while (startIdx >= len - check && (payload[startIdx] & 0xC0) == 0x80)
            {
                contCount++;
                startIdx--;
            }

            if (startIdx >= 0 && startIdx >= len - check)
            {
                var lead = payload[startIdx];
                var expectedTotal = (lead & 0x80) == 0 ? 1
                    : (lead & 0xE0) == 0xC0 ? 2
                    : (lead & 0xF0) == 0xE0 ? 3
                    : (lead & 0xF8) == 0xF0 ? 4
                    : 1;
                var actualTotal = contCount + 1;
                if (actualTotal < expectedTotal)
                {
                    return startIdx;
                }
            }
        }

        return payload.Length;
    }

    private static IntPtr GetCurrentOwnerHwnd()
    {
        try
        {
            var fg = PInvoke.GetForegroundWindow();
            unsafe
            {
                return fg.IsNull ? IntPtr.Zero : (IntPtr)fg.Value;
            }
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    private static List<string> ShowOpenDialog(bool imagesOnly)
    {
        var filter = imagesOnly
            ? UiStrings.FilePickerImagesFilter
            : UiStrings.FilePickerAllAttachmentsFilter;
        var title = imagesOnly ? UiStrings.FilePickerImagesTitle : UiStrings.FilePickerFilesTitle;
        var ownerHwnd = GetCurrentOwnerHwnd();
        var results = new List<string>();
        var thread = new Thread(() =>
        {
            const int bufferChars = 32768;
            var fileBuffer = Marshal.AllocHGlobal(bufferChars * 2);
            try
            {
                // Zero first two bytes so GetOpenFileNameW starts with empty file name
                Marshal.WriteInt16(fileBuffer, 0);

                var ofn = new OpenFileName
                {
                    lStructSize = Marshal.SizeOf<OpenFileName>(),
                    hwndOwner = ownerHwnd,
                    lpstrFilter = filter,
                    nFilterIndex = 1,
                    lpstrFile = fileBuffer,
                    nMaxFile = bufferChars,
                    lpstrTitle = title,
                    Flags = OfnExplorer | OfnFileMustExist | OfnNoChangeDir | OfnAllowMultiSelect,
                };

                if (GetOpenFileNameW(ref ofn))
                {
                    var raw = Marshal.PtrToStringUni(fileBuffer, bufferChars);
                    var parts = raw.Split('\0');
                    if (parts.Length >= 2 && !string.IsNullOrEmpty(parts[0]))
                    {
                        if (string.IsNullOrEmpty(parts[1]))
                        {
                            // Single file selected
                            results.Add(parts[0]);
                        }
                        else
                        {
                            // Multi-file: parts[0] is directory, parts[1..] are filenames until empty string
                            var dir = parts[0];
                            for (var i = 1; i < parts.Length && !string.IsNullOrEmpty(parts[i]); i++)
                            {
                                results.Add(Path.Combine(dir, parts[i]));
                            }
                        }
                    }
                }
            }
            catch
            {
                // Ignore dialog errors
            }
            finally
            {
                Marshal.FreeHGlobal(fileBuffer);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        thread.Join();
        return results;
    }

    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetOpenFileNameW(ref OpenFileName ofn);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OpenFileName
    {
        public int lStructSize;
        public IntPtr hwndOwner;
        public IntPtr hInstance;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string lpstrFilter;
        public IntPtr lpstrCustomFilter;
        public int nMaxCustFilter;
        public int nFilterIndex;
        public IntPtr lpstrFile;
        public int nMaxFile;
        public IntPtr lpstrFileTitle;
        public int nMaxFileTitle;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? lpstrInitialDir;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? lpstrTitle;
        public int Flags;
        public short nFileOffset;
        public short nFileExtension;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? lpstrDefExt;
        public IntPtr lCustData;
        public IntPtr lpfnHook;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? lpTemplateName;
        public IntPtr pvReserved;
        public int dwReserved;
        public int FlagsEx;
    }
}
