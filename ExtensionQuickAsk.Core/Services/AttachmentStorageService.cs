using System.Text.Json;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Serialization;

namespace ExtensionQuickAsk.Core.Services;

public sealed class AttachmentStorageService
{
    private readonly string _rootDirectory;

    public AttachmentStorageService(string? rootDirectory = null)
    {
        _rootDirectory = string.IsNullOrWhiteSpace(rootDirectory)
            ? Path.Combine(Path.GetTempPath(), "ExtensionQuickAsk_Attachments")
            : rootDirectory;
        Directory.CreateDirectory(_rootDirectory);
    }

    public string RootDirectory => _rootDirectory;

    public string? PersistImageAttachments(string sessionId, IReadOnlyList<ChatAttachment>? attachments)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || attachments is null || attachments.Count == 0)
        {
            return null;
        }

        var imageAttachments = attachments.Where(a => a.IsImage && !string.IsNullOrEmpty(a.Base64Data)).ToList();
        if (imageAttachments.Count == 0)
        {
            return null;
        }

        var sessionDir = Path.Combine(_rootDirectory, SanitizeSegment(sessionId));
        Directory.CreateDirectory(sessionDir);

        var persisted = new List<PersistedAttachmentMeta>(imageAttachments.Count);
        foreach (var att in imageAttachments)
        {
            try
            {
                var rawBytes = Convert.FromBase64String(att.Base64Data!);
                if (rawBytes.Length == 0)
                {
                    continue;
                }

                var ext = ResolveExtension(att.MimeType, att.FileName);
                var filePath = Path.Combine(sessionDir, $"{Guid.NewGuid():N}{ext}");
                File.WriteAllBytes(filePath, rawBytes);

                persisted.Add(new PersistedAttachmentMeta
                {
                    FileName = att.FileName,
                    MimeType = att.MimeType,
                    IsImage = true,
                    LocalFilePath = filePath,
                    SizeBytes = rawBytes.Length,
                });
            }
            catch
            {
                // Skip invalid base64 without breaking chat send
            }
        }

        return persisted.Count > 0
            ? JsonSerializer.Serialize(persisted, CoreJsonContext.Default.ListPersistedAttachmentMeta)
            : null;
    }

    public static IReadOnlyList<ChatAttachment> LoadImageAttachments(string? attachmentsJson)
    {
        if (string.IsNullOrWhiteSpace(attachmentsJson))
        {
            return [];
        }

        List<PersistedAttachmentMeta>? metas;
        try
        {
            metas = JsonSerializer.Deserialize(attachmentsJson, CoreJsonContext.Default.ListPersistedAttachmentMeta);
        }
        catch (JsonException)
        {
            return [];
        }

        if (metas is null || metas.Count == 0)
        {
            return [];
        }

        var list = new List<ChatAttachment>(metas.Count);
        foreach (var meta in metas)
        {
            if (!meta.IsImage || string.IsNullOrWhiteSpace(meta.LocalFilePath) || !File.Exists(meta.LocalFilePath))
            {
                continue;
            }

            try
            {
                var bytes = File.ReadAllBytes(meta.LocalFilePath);
                if (bytes.Length == 0)
                {
                    continue;
                }

                list.Add(new ChatAttachment(
                    FileName: meta.FileName,
                    MimeType: meta.MimeType,
                    IsImage: true,
                    Base64Data: Convert.ToBase64String(bytes),
                    SizeBytes: bytes.Length));
            }
            catch
            {
            }
        }

        return list;
    }

    public void DeleteSessionAttachments(string sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return;
        }

        var sessionDir = Path.Combine(_rootDirectory, SanitizeSegment(sessionId));
        TryDeleteDirectory(sessionDir);
    }

    public void DeleteAllAttachments()
    {
        if (!Directory.Exists(_rootDirectory))
        {
            return;
        }

        foreach (var subDir in Directory.GetDirectories(_rootDirectory))
        {
            TryDeleteDirectory(subDir);
        }
    }

    private static string SanitizeSegment(string id)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = id.Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        return new string(chars);
    }

    private static string ResolveExtension(string mimeType, string fileName)
    {
        var ext = Path.GetExtension(fileName);
        if (!string.IsNullOrWhiteSpace(ext) && ext.Length <= 6)
        {
            return ext.ToLowerInvariant();
        }

        return mimeType.ToLowerInvariant() switch
        {
            "image/jpeg" => ".jpg",
            "image/webp" => ".webp",
            "image/gif" => ".gif",
            _ => ".png",
        };
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
        }
    }
}
