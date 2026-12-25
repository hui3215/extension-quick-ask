using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Security;
using ExtensionQuickAsk.Core.Serialization;
using ExtensionQuickAsk.Core.Storage;
using ExtensionQuickAsk.Core.Utilities;
using Microsoft.Data.Sqlite;

namespace ExtensionQuickAsk.Core.Services;

/// <summary>
/// Provides consistent full-state backup, manifest verification/preview, and atomic rollback-safe restore
/// for settings.json, SQLite database (via Online Backup API), image attachments (with cross-machine path
/// remapping), and custom render corpus samples.
/// </summary>
public sealed class ExtensionBackupService
{
    private const string ManifestEntryPath = "manifest.json";
    private const string DatabaseEntryPath = "database/quickask.db";
    private const string SettingsEntryPath = "settings.json";
    private const string SecretsEntryPath = "secrets.enc.json";
    private const string AttachmentsPrefix = "attachments/";
    private const string CustomCorpusPrefix = "render-corpus-custom/";

    private const int MaxArchiveEntries = 10_000;
    private const long MaxArchiveUncompressedBytes = 512L * 1024 * 1024;
    private const long MaxManifestBytes = 8L * 1024 * 1024;

    private static readonly string[] RequiredDatabaseTables =
    [
        "ProviderConfigs",
        "Sessions",
        "Messages",
        "PromptTemplates",
        "UserMemories",
        "TodoItems",
        "TokenUsageRecords",
        "WebSearchEngineConfigs",
        "AiToolConfigs",
    ];

    private readonly string _baseStorageDirectory;
    private readonly string _settingsFilePath;
    private readonly string _attachmentsDirectory;
    private readonly string _customCorpusDirectory;
    private readonly string _defaultExportDirectory;
    private readonly SqliteChatRepository _repository;
    private readonly ISecretProtector _secretProtector;
    private readonly string _appVersion;

    public ExtensionBackupService(
        string baseStorageDirectory,
        string settingsFilePath,
        string attachmentsDirectory,
        string customCorpusDirectory,
        string defaultExportDirectory,
        SqliteChatRepository repository,
        ISecretProtector secretProtector,
        string appVersion)
    {
        _baseStorageDirectory = Path.GetFullPath(baseStorageDirectory ?? throw new ArgumentNullException(nameof(baseStorageDirectory)));
        _settingsFilePath = Path.GetFullPath(settingsFilePath ?? throw new ArgumentNullException(nameof(settingsFilePath)));
        _attachmentsDirectory = Path.GetFullPath(attachmentsDirectory ?? throw new ArgumentNullException(nameof(attachmentsDirectory)));
        _customCorpusDirectory = Path.GetFullPath(customCorpusDirectory ?? throw new ArgumentNullException(nameof(customCorpusDirectory)));
        _defaultExportDirectory = string.IsNullOrWhiteSpace(defaultExportDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "QuickAskExports")
            : Path.GetFullPath(defaultExportDirectory);
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _secretProtector = secretProtector ?? throw new ArgumentNullException(nameof(secretProtector));
        _appVersion = string.IsNullOrWhiteSpace(appVersion) ? "unknown" : appVersion.Trim();
    }

    public string DefaultExportDirectory => _defaultExportDirectory;

    public BackupCreateResult CreateBackup(BackupOptions? options = null)
    {
        options ??= new BackupOptions();
        var targetDir = string.IsNullOrWhiteSpace(options.OutputDirectory)
            ? _defaultExportDirectory
            : Path.GetFullPath(options.OutputDirectory.Trim());
        Directory.CreateDirectory(targetDir);

        var stamp = DateTimeOffset.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        var finalZipPath = ResolveUniqueZipPath(targetDir, $"QuickAsk_Backup_{stamp}.zip");
        var tempZipPath = finalZipPath + $".{Guid.NewGuid():N}.tmp";
        var stagingDir = Path.Combine(Path.GetTempPath(), $"quickask_backup_stage_{Guid.NewGuid():N}");

        Directory.CreateDirectory(stagingDir);
        DiagnosticLogger.LogInfo(
            "Backup",
            $"Starting backup includeKeys={options.IncludeApiKeys} hasPassphrase={!string.IsNullOrEmpty(options.Passphrase)}");

        try
        {
            var stagedDbPath = Path.Combine(stagingDir, "quickask.db");
            _repository.CreateConsistentBackupTo(stagedDbPath);

            string secretMode;
            int exportedSecretCount;
            string? stagedSecretsPath = null;
            BackupEntityCounts counts;

            var stagedConnStr = new SqliteConnectionStringBuilder
            {
                DataSource = stagedDbPath,
                Mode = SqliteOpenMode.ReadWrite,
                Pooling = false,
            }.ToString();

            using (var stagedConn = new SqliteConnection(stagedConnStr))
            {
                stagedConn.Open();
                counts = SqliteChatRepository.ReadEntityCounts(stagedConn);

                if (!options.IncludeApiKeys)
                {
                    secretMode = BackupSecretModes.None;
                    exportedSecretCount = 0;
                    ClearAllDatabaseSecrets(stagedConn);
                }
                else if (!string.IsNullOrEmpty(options.Passphrase))
                {
                    secretMode = BackupSecretModes.AesGcmPassphrase;
                    var secretsPayload = ExtractDecryptedSecrets(stagedConn, _secretProtector);
                    exportedSecretCount = secretsPayload.ProviderKeys.Count + secretsPayload.WebSearchKeys.Count;
                    var envelope = BackupSecretVault.Encrypt(secretsPayload, options.Passphrase);
                    stagedSecretsPath = Path.Combine(stagingDir, "secrets.enc.json");
                    File.WriteAllText(
                        stagedSecretsPath,
                        JsonSerializer.Serialize(envelope, MaintenanceJsonContext.Default.BackupSecretsEnvelope),
                        new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                    ClearAllDatabaseSecrets(stagedConn);
                }
                else
                {
                    secretMode = BackupSecretModes.DpapiSameUser;
                    exportedSecretCount = CountStoredDatabaseSecrets(stagedConn);
                }
            }

            var manifestFiles = new List<BackupFileEntry>();
            var attachmentCount = 0;
            var corpusCount = 0;

            using (var zipStream = new FileStream(tempZipPath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Create, leaveOpen: false))
            {
                // 1. Database snapshot
                manifestFiles.Add(AddFileToArchive(archive, stagedDbPath, DatabaseEntryPath));

                // 2. Settings JSON (if present)
                if (File.Exists(_settingsFilePath))
                {
                    manifestFiles.Add(AddFileToArchive(archive, _settingsFilePath, SettingsEntryPath));
                }

                // 3. Encrypted portable secrets envelope (if passphrase mode)
                if (stagedSecretsPath is not null && File.Exists(stagedSecretsPath))
                {
                    manifestFiles.Add(AddFileToArchive(archive, stagedSecretsPath, SecretsEntryPath));
                }

                // 4. Attachments directory
                if (Directory.Exists(_attachmentsDirectory))
                {
                    foreach (var file in Directory.EnumerateFiles(_attachmentsDirectory, "*", SearchOption.AllDirectories)
                        .OrderBy(static p => p, StringComparer.OrdinalIgnoreCase))
                    {
                        var rel = Path.GetRelativePath(_attachmentsDirectory, file).Replace('\\', '/');
                        if (!IsSafeRelativeArchivePath(rel))
                        {
                            continue;
                        }

                        manifestFiles.Add(AddFileToArchive(archive, file, AttachmentsPrefix + rel));
                        attachmentCount++;
                    }
                }

                // 5. Custom render corpus samples
                if (Directory.Exists(_customCorpusDirectory))
                {
                    foreach (var file in Directory.EnumerateFiles(_customCorpusDirectory, "*", SearchOption.AllDirectories)
                        .OrderBy(static p => p, StringComparer.OrdinalIgnoreCase))
                    {
                        var rel = Path.GetRelativePath(_customCorpusDirectory, file).Replace('\\', '/');
                        if (!IsSafeRelativeArchivePath(rel))
                        {
                            continue;
                        }

                        manifestFiles.Add(AddFileToArchive(archive, file, CustomCorpusPrefix + rel));
                        corpusCount++;
                    }
                }

                counts.AttachmentFiles = attachmentCount;
                counts.CustomCorpusFiles = corpusCount;

                var manifest = new BackupManifest
                {
                    SchemaVersion = BackupManifest.CurrentSchemaVersion,
                    FormatId = BackupManifest.CurrentFormatId,
                    CreatedAtUtc = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                    AppVersion = _appVersion,
                    SecretMode = secretMode,
                    Counts = counts,
                    Files = manifestFiles,
                };

                var manifestJson = JsonSerializer.Serialize(manifest, MaintenanceJsonContext.Default.BackupManifest);
                var manifestEntry = archive.CreateEntry(ManifestEntryPath, CompressionLevel.Optimal);
                using var mStream = manifestEntry.Open();
                using var writer = new StreamWriter(mStream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                writer.Write(manifestJson);
            }

            File.Move(tempZipPath, finalZipPath, overwrite: true);
            var zipLength = new FileInfo(finalZipPath).Length;
            DiagnosticLogger.LogInfo(
                "Backup",
                $"Backup completed file={Path.GetFileName(finalZipPath)} size={zipLength} mode={secretMode} sessions={counts.Sessions} attachments={counts.AttachmentFiles}");

            return new BackupCreateResult(finalZipPath, zipLength, secretMode, counts, exportedSecretCount);
        }
        catch (Exception ex)
        {
            TryDeleteFile(tempZipPath);
            DiagnosticLogger.LogError("Backup", "Backup creation failed", ex);
            throw;
        }
        finally
        {
            TryDeleteDirectory(stagingDir);
        }
    }

    public static BackupInspectResult InspectBackup(string zipPath)
    {
        if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
        {
            return new BackupInspectResult(false, CoreStrings.BackupFileNotFound, zipPath ?? string.Empty, 0, null);
        }

        var fullPath = Path.GetFullPath(zipPath);
        var fileSize = new FileInfo(fullPath).Length;

        try
        {
            using var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var archive = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: false);

            if (archive.Entries.Count > MaxArchiveEntries)
            {
                return new BackupInspectResult(false, CoreStrings.BackupArchiveTooLarge, fullPath, fileSize, null);
            }

            foreach (var entry in archive.Entries)
            {
                if (!IsSafeRelativeArchivePath(entry.FullName))
                {
                    return new BackupInspectResult(false, CoreStrings.BackupUnsafeArchivePath(entry.FullName), fullPath, fileSize, null);
                }
            }

            var manifestEntry = FindEntry(archive, ManifestEntryPath);
            if (manifestEntry is null)
            {
                return new BackupInspectResult(false, CoreStrings.BackupMissingManifest, fullPath, fileSize, null);
            }

            var manifestBytes = ReadBoundedEntryBytes(manifestEntry, MaxManifestBytes);
            var manifest = JsonSerializer.Deserialize(manifestBytes, MaintenanceJsonContext.Default.BackupManifest);
            if (manifest is null || !string.Equals(manifest.FormatId, BackupManifest.CurrentFormatId, StringComparison.Ordinal))
            {
                return new BackupInspectResult(false, CoreStrings.BackupInvalidManifest, fullPath, fileSize, null);
            }

            if (manifest.SchemaVersion > BackupManifest.CurrentSchemaVersion)
            {
                return new BackupInspectResult(false, CoreStrings.BackupUnsupportedSchemaVersion(manifest.SchemaVersion), fullPath, fileSize, manifest);
            }

            if (FindEntry(archive, DatabaseEntryPath) is null)
            {
                return new BackupInspectResult(false, CoreStrings.BackupMissingDatabase, fullPath, fileSize, manifest);
            }

            if (string.Equals(manifest.SecretMode, BackupSecretModes.AesGcmPassphrase, StringComparison.OrdinalIgnoreCase) &&
                FindEntry(archive, SecretsEntryPath) is null)
            {
                return new BackupInspectResult(false, CoreStrings.BackupMissingSecretsFile, fullPath, fileSize, manifest);
            }

            return new BackupInspectResult(true, null, fullPath, fileSize, manifest);
        }
        catch (InvalidDataException)
        {
            return new BackupInspectResult(false, CoreStrings.BackupNotValidZip, fullPath, fileSize, null);
        }
        catch (JsonException)
        {
            return new BackupInspectResult(false, CoreStrings.BackupInvalidManifest, fullPath, fileSize, null);
        }
        catch (Exception ex)
        {
            return new BackupInspectResult(false, SecretRedactor.Redact(ex.Message), fullPath, fileSize, null);
        }
    }

    public BackupRestoreResult RestoreBackup(string zipPath, string? passphrase = null)
    {
        var inspection = InspectBackup(zipPath);
        if (!inspection.IsValid || inspection.Manifest is null)
        {
            throw new InvalidDataException(inspection.ErrorMessage ?? CoreStrings.BackupInvalidManifest);
        }

        var manifest = inspection.Manifest;
        var stagingDir = Path.Combine(Path.GetTempPath(), $"quickask_restore_stage_{Guid.NewGuid():N}");
        var rollbackDir = Path.Combine(_baseStorageDirectory, $".restore-rollback-{Guid.NewGuid():N}");
        Directory.CreateDirectory(stagingDir);

        DiagnosticLogger.LogInfo(
            "Restore",
            $"Starting restore file={Path.GetFileName(inspection.ZipFilePath)} secretMode={manifest.SecretMode}");

        try
        {
            // 1. Safely extract all entries with zip-slip & byte-budget protection
            ExtractArchiveSafely(inspection.ZipFilePath, stagingDir);

            // 2. Verify SHA-256 checksums for every file listed in manifest
            VerifyManifestChecksums(manifest, stagingDir);

            // 3. If passphrase-encrypted secrets exist, decrypt BEFORE touching any live data
            BackupSecretsPayload? decryptedSecrets = null;
            if (string.Equals(manifest.SecretMode, BackupSecretModes.AesGcmPassphrase, StringComparison.OrdinalIgnoreCase))
            {
                var secretsPath = ResolveSafePathUnderRoot(stagingDir, SecretsEntryPath);
                if (!File.Exists(secretsPath))
                {
                    throw new InvalidDataException(CoreStrings.BackupMissingSecretsFile);
                }

                var envelope = JsonSerializer.Deserialize(
                    File.ReadAllBytes(secretsPath),
                    MaintenanceJsonContext.Default.BackupSecretsEnvelope)
                    ?? throw new InvalidDataException(CoreStrings.BackupCorruptedSecretPayload);
                decryptedSecrets = BackupSecretVault.Decrypt(envelope, passphrase ?? string.Empty);
            }

            // 4. Verify staged SQLite database integrity and required schema tables
            var stagedDbPath = ResolveSafePathUnderRoot(stagingDir, DatabaseEntryPath);
            if (!File.Exists(stagedDbPath))
            {
                throw new InvalidDataException(CoreStrings.BackupMissingDatabase);
            }

            ValidateStagedDatabase(stagedDbPath);

            // 5. Capture automatic local rollback snapshot before mutating any live state
            var rollbackDbPath = CreateRollbackSnapshot(rollbackDir);

            var stagedSettingsPath = ResolveSafePathUnderRoot(stagingDir, SettingsEntryPath);
            var stagedAttachmentsDir = ResolveSafePathUnderRoot(stagingDir, AttachmentsPrefix.TrimEnd('/'));
            var stagedCorpusDir = ResolveSafePathUnderRoot(stagingDir, CustomCorpusPrefix.TrimEnd('/'));

            var restoredSecretCount = 0;
            var remappedAttachmentCount = 0;
            var unreadableProviders = new List<string>();
            var unreadableEngines = new List<string>();

            try
            {
                // 6. Replace Attachments & RenderCorpusCustom directories
                ReplaceDirectoryContents(stagedAttachmentsDir, _attachmentsDirectory);
                ReplaceDirectoryContents(stagedCorpusDir, _customCorpusDirectory);

                // 7. Atomically restore SQLite database + apply secret & attachment transforms
                _repository.RestoreFromDatabaseFile(stagedDbPath, liveConn =>
                {
                    remappedAttachmentCount = RemapAttachmentPaths(liveConn, _attachmentsDirectory);

                    if (string.Equals(manifest.SecretMode, BackupSecretModes.AesGcmPassphrase, StringComparison.OrdinalIgnoreCase))
                    {
                        restoredSecretCount = ApplyDecryptedSecrets(liveConn, decryptedSecrets!, _secretProtector);
                    }
                    else if (string.Equals(manifest.SecretMode, BackupSecretModes.DpapiSameUser, StringComparison.OrdinalIgnoreCase))
                    {
                        restoredSecretCount = ValidateSameUserDpapiSecrets(
                            liveConn,
                            _secretProtector,
                            unreadableProviders,
                            unreadableEngines);
                    }
                    else
                    {
                        ClearAllDatabaseSecrets(liveConn);
                        restoredSecretCount = 0;
                    }
                });

                // 8. Atomically replace settings.json if present in backup
                if (File.Exists(stagedSettingsPath))
                {
                    ReplaceFileAtomically(stagedSettingsPath, _settingsFilePath);
                }
            }
            catch (Exception applyEx)
            {
                DiagnosticLogger.LogError("Restore", "Apply phase failed; rolling back to pre-restore snapshot", applyEx);
                TryRollbackLiveState(rollbackDir, rollbackDbPath);
                throw;
            }

            DiagnosticLogger.LogInfo(
                "Restore",
                $"Restore completed sessions={manifest.Counts.Sessions} restoredSecrets={restoredSecretCount} remappedAttachments={remappedAttachmentCount} unreadableProviders={unreadableProviders.Count} unreadableEngines={unreadableEngines.Count}");

            return new BackupRestoreResult(
                manifest,
                restoredSecretCount,
                remappedAttachmentCount,
                unreadableProviders,
                unreadableEngines);
        }
        finally
        {
            TryDeleteDirectory(stagingDir);
            TryDeleteDirectory(rollbackDir);
        }
    }

    private string CreateRollbackSnapshot(string rollbackDir)
    {
        Directory.CreateDirectory(rollbackDir);
        var rollbackDbPath = Path.Combine(rollbackDir, "quickask.db");
        _repository.CreateConsistentBackupTo(rollbackDbPath);

        if (File.Exists(_settingsFilePath))
        {
            File.Copy(_settingsFilePath, Path.Combine(rollbackDir, "settings.json"), overwrite: true);
        }

        if (Directory.Exists(_attachmentsDirectory))
        {
            CopyDirectoryRecursive(_attachmentsDirectory, Path.Combine(rollbackDir, "attachments"));
        }

        if (Directory.Exists(_customCorpusDirectory))
        {
            CopyDirectoryRecursive(_customCorpusDirectory, Path.Combine(rollbackDir, "render-corpus-custom"));
        }

        return rollbackDbPath;
    }

    private void TryRollbackLiveState(string rollbackDir, string rollbackDbPath)
    {
        try
        {
            var rollbackAttachments = Path.Combine(rollbackDir, "attachments");
            ReplaceDirectoryContents(rollbackAttachments, _attachmentsDirectory);

            var rollbackCorpus = Path.Combine(rollbackDir, "render-corpus-custom");
            ReplaceDirectoryContents(rollbackCorpus, _customCorpusDirectory);

            if (File.Exists(rollbackDbPath))
            {
                _repository.RestoreFromDatabaseFile(rollbackDbPath);
            }

            var rollbackSettings = Path.Combine(rollbackDir, "settings.json");
            if (File.Exists(rollbackSettings))
            {
                ReplaceFileAtomically(rollbackSettings, _settingsFilePath);
            }

            DiagnosticLogger.LogInfo("Restore", "Rollback to pre-restore snapshot succeeded.");
        }
        catch (Exception rbEx)
        {
            DiagnosticLogger.LogError("Restore", "Rollback to pre-restore snapshot failed", rbEx);
        }
    }

    private static void ValidateStagedDatabase(string stagedDbPath)
    {
        var connStr = new SqliteConnectionStringBuilder
        {
            DataSource = stagedDbPath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString();

        try
        {
            using var conn = new SqliteConnection(connStr);
            conn.Open();

            using (var checkCmd = conn.CreateCommand())
            {
                checkCmd.CommandText = "PRAGMA integrity_check;";
                var result = Convert.ToString(checkCmd.ExecuteScalar(), CultureInfo.InvariantCulture);
                if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(CoreStrings.BackupDatabaseIntegrityFailed);
                }
            }

            var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var tblCmd = conn.CreateCommand())
            {
                tblCmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table';";
                using var reader = tblCmd.ExecuteReader();
                while (reader.Read())
                {
                    tables.Add(reader.GetString(0));
                }
            }

            foreach (var required in RequiredDatabaseTables)
            {
                if (!tables.Contains(required))
                {
                    throw new InvalidDataException(CoreStrings.BackupDatabaseIntegrityFailed);
                }
            }
        }
        catch (SqliteException ex)
        {
            throw new InvalidDataException(CoreStrings.BackupDatabaseIntegrityFailed, ex);
        }
    }

    private static void ExtractArchiveSafely(string zipPath, string destinationRoot)
    {
        long totalExtractedBytes = 0;
        var buffer = new byte[81920];

        using var fs = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var archive = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: false);

        if (archive.Entries.Count > MaxArchiveEntries)
        {
            throw new InvalidDataException(CoreStrings.BackupArchiveTooLarge);
        }

        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.FullName) || entry.FullName.EndsWith('/'))
            {
                continue;
            }

            var targetPath = ResolveSafePathUnderRoot(destinationRoot, entry.FullName);
            var parentDir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrWhiteSpace(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }

            using var entryStream = entry.Open();
            using var outStream = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None);
            int read;
            while ((read = entryStream.Read(buffer, 0, buffer.Length)) > 0)
            {
                totalExtractedBytes += read;
                if (totalExtractedBytes > MaxArchiveUncompressedBytes)
                {
                    throw new InvalidDataException(CoreStrings.BackupArchiveTooLarge);
                }

                outStream.Write(buffer, 0, read);
            }
        }
    }

    private static void VerifyManifestChecksums(BackupManifest manifest, string stagingDir)
    {
        if (manifest.Files is null || manifest.Files.Count == 0)
        {
            throw new InvalidDataException(CoreStrings.BackupInvalidManifest);
        }

        foreach (var entry in manifest.Files)
        {
            var fullPath = ResolveSafePathUnderRoot(stagingDir, entry.RelativePath);
            if (!File.Exists(fullPath))
            {
                throw new InvalidDataException(CoreStrings.BackupChecksumMismatch(entry.RelativePath));
            }

            var actualHash = ComputeFileSha256Hex(fullPath);
            if (!string.Equals(actualHash, entry.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(CoreStrings.BackupChecksumMismatch(entry.RelativePath));
            }
        }
    }

    private static int RemapAttachmentPaths(SqliteConnection conn, string targetAttachmentsDir)
    {
        var updates = new List<(long Id, string UpdatedJson)>();
        var remappedCount = 0;

        using (var query = conn.CreateCommand())
        {
            query.CommandText = "SELECT Id, SessionId, AttachmentsJson FROM Messages WHERE AttachmentsJson IS NOT NULL AND AttachmentsJson != '';";
            using var reader = query.ExecuteReader();
            while (reader.Read())
            {
                var msgId = reader.GetInt64(0);
                var sessionId = reader.GetString(1);
                var rawJson = reader.GetString(2);

                List<PersistedAttachmentMeta>? metas;
                try
                {
                    metas = JsonSerializer.Deserialize(rawJson, CoreJsonContext.Default.ListPersistedAttachmentMeta);
                }
                catch (JsonException)
                {
                    continue;
                }

                if (metas is null || metas.Count == 0)
                {
                    continue;
                }

                var changed = false;
                var safeSessionSeg = SanitizePathSegment(sessionId);

                foreach (var meta in metas)
                {
                    if (string.IsNullOrWhiteSpace(meta.LocalFilePath))
                    {
                        continue;
                    }

                    var normalizedOld = meta.LocalFilePath.Replace('\\', '/');
                    var fileName = Path.GetFileName(normalizedOld);
                    if (string.IsNullOrWhiteSpace(fileName))
                    {
                        continue;
                    }

                    var candidateBySession = Path.Combine(targetAttachmentsDir, safeSessionSeg, fileName);
                    string? resolvedPath = null;

                    if (File.Exists(candidateBySession))
                    {
                        resolvedPath = candidateBySession;
                    }
                    else
                    {
                        var oldDir = Path.GetDirectoryName(normalizedOld);
                        var parentSeg = string.IsNullOrWhiteSpace(oldDir) ? null : Path.GetFileName(oldDir);
                        if (!string.IsNullOrWhiteSpace(parentSeg))
                        {
                            var candidateByParent = Path.Combine(targetAttachmentsDir, SanitizePathSegment(parentSeg), fileName);
                            if (File.Exists(candidateByParent))
                            {
                                resolvedPath = candidateByParent;
                            }
                        }

                        resolvedPath ??= candidateBySession;
                    }

                    if (!string.Equals(meta.LocalFilePath, resolvedPath, StringComparison.OrdinalIgnoreCase))
                    {
                        meta.LocalFilePath = resolvedPath;
                        changed = true;
                        remappedCount++;
                    }
                }

                if (changed)
                {
                    updates.Add((msgId, JsonSerializer.Serialize(metas, CoreJsonContext.Default.ListPersistedAttachmentMeta)));
                }
            }
        }

        if (updates.Count > 0)
        {
            using var tx = conn.BeginTransaction();
            foreach (var (id, json) in updates)
            {
                using var upd = conn.CreateCommand();
                upd.Transaction = tx;
                upd.CommandText = "UPDATE Messages SET AttachmentsJson = $json WHERE Id = $id;";
                upd.Parameters.AddWithValue("$json", json);
                upd.Parameters.AddWithValue("$id", id);
                upd.ExecuteNonQuery();
            }

            tx.Commit();
        }

        return remappedCount;
    }

    private static BackupSecretsPayload ExtractDecryptedSecrets(SqliteConnection conn, ISecretProtector protector)
    {
        var payload = new BackupSecretsPayload();

        using (var provCmd = conn.CreateCommand())
        {
            provCmd.CommandText = "SELECT ProviderId, EncryptedApiKey FROM ProviderConfigs WHERE EncryptedApiKey IS NOT NULL AND EncryptedApiKey != '';";
            using var reader = provCmd.ExecuteReader();
            while (reader.Read())
            {
                var id = reader.GetString(0);
                var enc = reader.GetString(1);
                var plain = protector.Unprotect(enc);
                if (!string.IsNullOrWhiteSpace(plain))
                {
                    payload.ProviderKeys[id] = plain;
                }
            }
        }

        using (var webCmd = conn.CreateCommand())
        {
            webCmd.CommandText = "SELECT EngineId, EncryptedApiKey FROM WebSearchEngineConfigs WHERE EncryptedApiKey IS NOT NULL AND EncryptedApiKey != '';";
            using var reader = webCmd.ExecuteReader();
            while (reader.Read())
            {
                var id = reader.GetString(0);
                var enc = reader.GetString(1);
                var plain = protector.Unprotect(enc);
                if (!string.IsNullOrWhiteSpace(plain))
                {
                    payload.WebSearchKeys[id] = plain;
                }
            }
        }

        return payload;
    }

    private static int ApplyDecryptedSecrets(SqliteConnection conn, BackupSecretsPayload secrets, ISecretProtector protector)
    {
        ClearAllDatabaseSecrets(conn);
        var count = 0;

        using var tx = conn.BeginTransaction();

        foreach (var (providerId, plaintext) in secrets.ProviderKeys)
        {
            if (string.IsNullOrWhiteSpace(providerId) || string.IsNullOrWhiteSpace(plaintext))
            {
                continue;
            }

            var enc = protector.Protect(plaintext);
            var hint = protector.CreateDisplayHint(plaintext);
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE ProviderConfigs SET EncryptedApiKey = $enc, ApiKeyHint = $hint WHERE ProviderId = $id;";
            cmd.Parameters.AddWithValue("$enc", enc);
            cmd.Parameters.AddWithValue("$hint", hint);
            cmd.Parameters.AddWithValue("$id", providerId);
            if (cmd.ExecuteNonQuery() > 0)
            {
                count++;
            }
        }

        foreach (var (engineId, plaintext) in secrets.WebSearchKeys)
        {
            if (string.IsNullOrWhiteSpace(engineId) || string.IsNullOrWhiteSpace(plaintext))
            {
                continue;
            }

            var enc = protector.Protect(plaintext);
            var hint = protector.CreateDisplayHint(plaintext);
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE WebSearchEngineConfigs SET EncryptedApiKey = $enc, ApiKeyHint = $hint WHERE EngineId = $id;";
            cmd.Parameters.AddWithValue("$enc", enc);
            cmd.Parameters.AddWithValue("$hint", hint);
            cmd.Parameters.AddWithValue("$id", engineId);
            if (cmd.ExecuteNonQuery() > 0)
            {
                count++;
            }
        }

        tx.Commit();
        return count;
    }

    private static int ValidateSameUserDpapiSecrets(
        SqliteConnection conn,
        ISecretProtector protector,
        List<string> unreadableProviders,
        List<string> unreadableEngines)
    {
        var validCount = 0;
        var invalidProviderIds = new List<string>();
        var invalidEngineIds = new List<string>();

        using (var provCmd = conn.CreateCommand())
        {
            provCmd.CommandText = "SELECT ProviderId, DisplayName, EncryptedApiKey FROM ProviderConfigs WHERE EncryptedApiKey IS NOT NULL AND EncryptedApiKey != '';";
            using var reader = provCmd.ExecuteReader();
            while (reader.Read())
            {
                var id = reader.GetString(0);
                var displayName = reader.GetString(1);
                var enc = reader.GetString(2);
                var plain = protector.Unprotect(enc);
                if (string.IsNullOrWhiteSpace(plain))
                {
                    invalidProviderIds.Add(id);
                    unreadableProviders.Add(string.IsNullOrWhiteSpace(displayName) ? id : displayName);
                }
                else
                {
                    validCount++;
                }
            }
        }

        using (var webCmd = conn.CreateCommand())
        {
            webCmd.CommandText = "SELECT EngineId, EncryptedApiKey FROM WebSearchEngineConfigs WHERE EncryptedApiKey IS NOT NULL AND EncryptedApiKey != '';";
            using var reader = webCmd.ExecuteReader();
            while (reader.Read())
            {
                var id = reader.GetString(0);
                var enc = reader.GetString(1);
                var plain = protector.Unprotect(enc);
                if (string.IsNullOrWhiteSpace(plain))
                {
                    invalidEngineIds.Add(id);
                    unreadableEngines.Add(WebSearchEngineMetadata.GetShortName(id));
                }
                else
                {
                    validCount++;
                }
            }
        }

        if (invalidProviderIds.Count > 0 || invalidEngineIds.Count > 0)
        {
            using var tx = conn.BeginTransaction();
            foreach (var pid in invalidProviderIds)
            {
                using var clearCmd = conn.CreateCommand();
                clearCmd.Transaction = tx;
                clearCmd.CommandText = "UPDATE ProviderConfigs SET EncryptedApiKey = NULL, ApiKeyHint = NULL WHERE ProviderId = $id;";
                clearCmd.Parameters.AddWithValue("$id", pid);
                clearCmd.ExecuteNonQuery();
            }

            foreach (var eid in invalidEngineIds)
            {
                using var clearCmd = conn.CreateCommand();
                clearCmd.Transaction = tx;
                clearCmd.CommandText = "UPDATE WebSearchEngineConfigs SET EncryptedApiKey = NULL, ApiKeyHint = NULL WHERE EngineId = $id;";
                clearCmd.Parameters.AddWithValue("$id", eid);
                clearCmd.ExecuteNonQuery();
            }

            tx.Commit();
        }

        return validCount;
    }

    private static void ClearAllDatabaseSecrets(SqliteConnection conn)
    {
        using var tx = conn.BeginTransaction();
        using (var cmd1 = conn.CreateCommand())
        {
            cmd1.Transaction = tx;
            cmd1.CommandText = "UPDATE ProviderConfigs SET EncryptedApiKey = NULL, ApiKeyHint = NULL;";
            cmd1.ExecuteNonQuery();
        }

        using (var cmd2 = conn.CreateCommand())
        {
            cmd2.Transaction = tx;
            cmd2.CommandText = "UPDATE WebSearchEngineConfigs SET EncryptedApiKey = NULL, ApiKeyHint = NULL;";
            cmd2.ExecuteNonQuery();
        }

        tx.Commit();
    }

    private static int CountStoredDatabaseSecrets(SqliteConnection conn)
    {
        var total = 0;
        using (var cmd1 = conn.CreateCommand())
        {
            cmd1.CommandText = "SELECT COUNT(*) FROM ProviderConfigs WHERE EncryptedApiKey IS NOT NULL AND EncryptedApiKey != '';";
            total += Convert.ToInt32(cmd1.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        using (var cmd2 = conn.CreateCommand())
        {
            cmd2.CommandText = "SELECT COUNT(*) FROM WebSearchEngineConfigs WHERE EncryptedApiKey IS NOT NULL AND EncryptedApiKey != '';";
            total += Convert.ToInt32(cmd2.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        return total;
    }

    private static BackupFileEntry AddFileToArchive(ZipArchive archive, string sourcePath, string entryRelativePath)
    {
        var hashHex = ComputeFileSha256Hex(sourcePath);
        var fileInfo = new FileInfo(sourcePath);
        var entry = archive.CreateEntry(entryRelativePath, CompressionLevel.Optimal);
        using var src = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var dst = entry.Open();
        src.CopyTo(dst);

        return new BackupFileEntry
        {
            RelativePath = entryRelativePath,
            SizeBytes = fileInfo.Length,
            Sha256 = hashHex,
        };
    }

    private static string ComputeFileSha256Hex(string filePath)
    {
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var hash = SHA256.HashData(fs);
        return Convert.ToHexStringLower(hash);
    }

    private static ZipArchiveEntry? FindEntry(ZipArchive archive, string entryPath) =>
        archive.Entries.FirstOrDefault(e => string.Equals(e.FullName.Replace('\\', '/'), entryPath, StringComparison.OrdinalIgnoreCase));

    private static byte[] ReadBoundedEntryBytes(ZipArchiveEntry entry, long maxBytes)
    {
        using var stream = entry.Open();
        using var ms = new MemoryStream();
        var buffer = new byte[16384];
        long total = 0;
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += read;
            if (total > maxBytes)
            {
                throw new InvalidDataException(CoreStrings.BackupArchiveTooLarge);
            }

            ms.Write(buffer, 0, read);
        }

        return ms.ToArray();
    }

    private static bool IsSafeRelativeArchivePath(string? entryPath)
    {
        if (string.IsNullOrWhiteSpace(entryPath))
        {
            return false;
        }

        var normalized = entryPath.Replace('\\', '/');
        if (normalized.StartsWith('/') || normalized.Contains(':', StringComparison.Ordinal))
        {
            return false;
        }

        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (var seg in segments)
        {
            if (seg == "." || seg == "..")
            {
                return false;
            }
        }

        return true;
    }

    private static string ResolveSafePathUnderRoot(string rootDirectory, string relativeArchivePath)
    {
        if (!IsSafeRelativeArchivePath(relativeArchivePath))
        {
            throw new InvalidDataException(CoreStrings.BackupUnsafeArchivePath(relativeArchivePath));
        }

        var fullRoot = Path.GetFullPath(rootDirectory);
        var rootWithSep = fullRoot.EndsWith(Path.DirectorySeparatorChar)
            ? fullRoot
            : fullRoot + Path.DirectorySeparatorChar;
        var combined = Path.GetFullPath(Path.Combine(fullRoot, relativeArchivePath.Replace('/', Path.DirectorySeparatorChar)));

        if (!combined.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(CoreStrings.BackupUnsafeArchivePath(relativeArchivePath));
        }

        return combined;
    }

    private static void ReplaceDirectoryContents(string sourceDir, string targetDir)
    {
        Directory.CreateDirectory(targetDir);

        foreach (var existingFile in Directory.EnumerateFiles(targetDir))
        {
            File.Delete(existingFile);
        }

        foreach (var existingSubDir in Directory.EnumerateDirectories(targetDir))
        {
            Directory.Delete(existingSubDir, recursive: true);
        }

        if (Directory.Exists(sourceDir))
        {
            CopyDirectoryRecursive(sourceDir, targetDir);
        }
    }

    private static void CopyDirectoryRecursive(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(sourceDir, file);
            var dst = Path.Combine(destDir, rel);
            var parent = Path.GetDirectoryName(dst);
            if (!string.IsNullOrWhiteSpace(parent))
            {
                Directory.CreateDirectory(parent);
            }

            File.Copy(file, dst, overwrite: true);
        }
    }

    private static void ReplaceFileAtomically(string sourceFile, string destinationFile)
    {
        var dir = Path.GetDirectoryName(destinationFile);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tempDst = destinationFile + $".{Guid.NewGuid():N}.tmp";
        try
        {
            File.Copy(sourceFile, tempDst, overwrite: true);
            File.Move(tempDst, destinationFile, overwrite: true);
        }
        finally
        {
            TryDeleteFile(tempDst);
        }
    }

    private static string SanitizePathSegment(string id)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = id.Select(c => Array.IndexOf(invalid, c) >= 0 ? '_' : c).ToArray();
        return new string(chars);
    }

    private static string ResolveUniqueZipPath(string directory, string fileName)
    {
        var candidate = Path.Combine(directory, fileName);
        if (!File.Exists(candidate))
        {
            return candidate;
        }

        var stem = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        for (var i = 2; i < 1000; i++)
        {
            var next = Path.Combine(directory, string.Create(CultureInfo.InvariantCulture, $"{stem}_{i}{ext}"));
            if (!File.Exists(next))
            {
                return next;
            }
        }

        return Path.Combine(directory, $"{stem}_{Guid.NewGuid():N}{ext}");
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
        }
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
