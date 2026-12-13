using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Services;

internal static class NativeFilePicker
{
    private const int MaxImageBytes = 8 * 1024 * 1024;
    private const int MaxTextBytes = 120 * 1024;
    private const int OfnAllowMultiSelect = 0x00000200;
    private const int OfnFileMustExist = 0x00001000;
    private const int OfnNoChangeDir = 0x00000008;
    private const int OfnExplorer = 0x00080000;

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp",
    };

    public static IReadOnlyList<ChatAttachment> PickAttachments(bool imagesOnly)
    {
        var selectedPaths = ShowOpenDialog(imagesOnly);
        if (selectedPaths.Count == 0)
        {
            return [];
        }

        var attachments = new List<ChatAttachment>(selectedPaths.Count);
        foreach (var path in selectedPaths)
        {
            var att = TryLoadAttachment(path);
            if (att is not null)
            {
                attachments.Add(att);
            }
        }

        return attachments;
    }

    public static string? PickJsonFile(string dialogTitle = "选择要导入的 JSON 备份文件")
    {
        string? selectedPath = null;
        var thread = new Thread(() =>
        {
            const int bufferChars = 4096;
            var fileBuffer = Marshal.AllocHGlobal(bufferChars * 2);
            try
            {
                Marshal.WriteInt16(fileBuffer, 0);
                const string filter = "JSON 备份文件 (*.json)\0*.json\0所有文件 (*.*)\0*.*\0\0";
                var ofn = new OpenFileName
                {
                    lStructSize = Marshal.SizeOf<OpenFileName>(),
                    hwndOwner = IntPtr.Zero,
                    lpstrFilter = filter,
                    nFilterIndex = 1,
                    lpstrFile = fileBuffer,
                    nMaxFile = bufferChars,
                    lpstrTitle = dialogTitle,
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

    public static ChatAttachment? TryLoadAttachment(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return null;
        }

        var info = new FileInfo(filePath);
        var ext = info.Extension;

        if (ImageExtensions.Contains(ext))
        {
            if (info.Length > MaxImageBytes)
            {
                return null;
            }

            var bytes = File.ReadAllBytes(filePath);
            var mime = ext.ToLowerInvariant() switch
            {
                ".png" => "image/png",
                ".webp" => "image/webp",
                ".gif" => "image/gif",
                ".bmp" => "image/bmp",
                _ => "image/jpeg",
            };

            return new ChatAttachment(
                FileName: info.Name,
                MimeType: mime,
                IsImage: true,
                Base64Data: Convert.ToBase64String(bytes),
                SizeBytes: bytes.Length);
        }

        // Load text/code/csv/markdown/json/log files safely with truncation guard
        var rawBytes = File.ReadAllBytes(filePath);
        var truncated = rawBytes.Length > MaxTextBytes;
        var text = Encoding.UTF8.GetString(rawBytes, 0, Math.Min(rawBytes.Length, MaxTextBytes));
        if (truncated)
        {
            text += "\n\n...（文件较大，已自动截断至前 120 KB）";
        }

        return new ChatAttachment(
            FileName: info.Name,
            MimeType: "text/plain",
            IsImage: false,
            TextContent: text,
            SizeBytes: rawBytes.Length);
    }

    private static List<string> ShowOpenDialog(bool imagesOnly)
    {
        var results = new List<string>();
        var thread = new Thread(() =>
        {
            const int bufferChars = 32768;
            var fileBuffer = Marshal.AllocHGlobal(bufferChars * 2);
            try
            {
                // Zero first two bytes so GetOpenFileNameW starts with empty file name
                Marshal.WriteInt16(fileBuffer, 0);

                var filter = imagesOnly
                    ? "图片文件 (*.png;*.jpg;*.jpeg;*.webp;*.gif;*.bmp)\0*.png;*.jpg;*.jpeg;*.webp;*.gif;*.bmp\0所有文件 (*.*)\0*.*\0\0"
                    : "支持的文件与图片\0*.png;*.jpg;*.jpeg;*.webp;*.gif;*.txt;*.md;*.csv;*.json;*.xml;*.yaml;*.yml;*.cs;*.py;*.js;*.ts;*.java;*.go;*.rs;*.sql;*.log;*.html;*.css\0图片文件\0*.png;*.jpg;*.jpeg;*.webp;*.gif;*.bmp\0所有文件 (*.*)\0*.*\0\0";

                var ofn = new OpenFileName
                {
                    lStructSize = Marshal.SizeOf<OpenFileName>(),
                    hwndOwner = IntPtr.Zero,
                    lpstrFilter = filter,
                    nFilterIndex = 1,
                    lpstrFile = fileBuffer,
                    nMaxFile = bufferChars,
                    lpstrTitle = imagesOnly ? "选择要发送给 AI 的图片" : "选择要附加给 AI 的文件或图片",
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
