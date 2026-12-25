using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Rendering;
using ExtensionQuickAsk.Core.Security;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Storage;
using ExtensionQuickAsk.Core.Utilities;
using Microsoft.Data.Sqlite;
using Xunit;

namespace ExtensionQuickAsk.Tests;

[Collection("DiagnosticLoggerGlobal")]
public sealed class LogExportAndBackupRestoreTests
{
    private static readonly Regex CjkRegex = new(@"[\u4e00-\u9fff]", RegexOptions.Compiled);

    [Fact]
    public void DiagnosticLogger_RotatesFilesRedactsSecretsAndBuffersTail()
    {
        var tempDir = CreateTempDir();
        try
        {
            DiagnosticLogger.ResetConfigurationForTests();
            DiagnosticLogger.ConfigureLogDirectory(tempDir, maxLogBytes: 4 * 1024);

            const string leakedKey = "sk-proj-SuperSecretKey1234567890abcdef";
            for (var i = 0; i < 80; i++)
            {
                DiagnosticLogger.LogInfo("TestCategory", $"Iteration {i} authorization=Bearer {leakedKey} api_key={leakedKey}");
            }

            var files = DiagnosticLogger.GetAllLogFilePaths(includeLegacyDirectory: false);
            Assert.True(files.Count >= 2, $"Expected rotated log files, found {files.Count}");

            foreach (var file in files)
            {
                var content = File.ReadAllText(file, Encoding.UTF8);
                Assert.DoesNotContain(leakedKey, content, StringComparison.Ordinal);
                Assert.Contains(SecretRedactor.RedactedPlaceholder, content, StringComparison.Ordinal);
            }

            var tail = DiagnosticLogger.GetBufferedEntriesSnapshot();
            Assert.NotEmpty(tail);
            Assert.All(tail, line => Assert.DoesNotContain(leakedKey, line, StringComparison.Ordinal));
        }
        finally
        {
            DiagnosticLogger.ResetConfigurationForTests();
            CleanupTempDir(tempDir);
        }
    }

    [Fact]
    public void LogExportService_ExportsCompleteBundleWithStrictPrivacyRedaction()
    {
        var root = CreateTempDir();
        try
        {
            var logDir = Path.Combine(root, "Logs");
            var exportDir = Path.Combine(root, "Exports");
            var attachmentsDir = Path.Combine(root, "Attachments");
            var settingsPath = Path.Combine(root, "settings.json");
            var dbPath = Path.Combine(root, "quickask.db");

            DiagnosticLogger.ResetConfigurationForTests();
            DiagnosticLogger.ConfigureLogDirectory(logDir);

            const string providerPlainKey = "sk-ant-api03-VerySecretProviderKey9999999";
            const string searchPlainKey = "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";
            const string privateUserPrompt = "CONFIDENTIAL_SALARY_NUMBER_987654321";
            const string privateMemoryText = "PRIVATE_PASSPORT_ID_ABCDE12345";
            const string privateTodoText = "SECRET_MEDICAL_APPOINTMENT_XYZ";
            const string customSystemPrompt = "PRIVATE_CUSTOM_PROMPT_INSTRUCTIONS_777";
            const string proxyPassword = "ProxyUserSecretPass42";

            File.WriteAllText(
                settingsPath,
                $$"""
                {
                  "properties": {
                    "quickask.language": { "value": "en-US" },
                    "quickask.httpProxy": { "value": "http://alice:{{proxyPassword}}@127.0.0.1:7890" },
                    "quickask.defaultSystemPrompt": { "value": "{{customSystemPrompt}}" }
                  }
                }
                """,
                Encoding.UTF8);

            var protector = new FakeSecretProtector("MACHINE_A");
            using var repo = new SqliteChatRepository(dbPath);
            repo.Initialize();

            var openai = repo.GetProviderConfig(AiProviderMetadata.OpenAiId);
            openai.EncryptedApiKey = protector.Protect(providerPlainKey);
            openai.ApiKeyHint = protector.CreateDisplayHint(providerPlainKey);
            openai.CustomHeaders["X-Custom-Auth"] = "Bearer secret-header-token-value";
            repo.SaveProviderConfig(openai);

            var tavily = repo.GetWebSearchEngineConfig(WebSearchEngineIds.Tavily);
            tavily.EncryptedApiKey = protector.Protect(searchPlainKey);
            tavily.ApiKeyHint = protector.CreateDisplayHint(searchPlainKey);
            repo.SaveWebSearchEngineConfig(tavily);

            var session = repo.CreateSession(new ChatSession
            {
                Title = "Private Chat Title",
                ProviderId = AiProviderMetadata.OpenAiId,
                Model = "gpt-4.1",
                Status = SessionRunStatus.Error,
                LastError = $"HTTP 401 invalid key {providerPlainKey}",
            });
            repo.AddMessage(new ChatMessage
            {
                SessionId = session.Id,
                TurnIndex = 1,
                Role = ChatMessageRole.User,
                Content = privateUserPrompt,
                Status = MessageStatus.Complete,
            });
            repo.SaveMemory(new UserMemory
            {
                Title = "Private Memory",
                Content = privateMemoryText,
            });
            repo.SaveTodo(new TodoItem
            {
                Title = privateTodoText,
            });

            DiagnosticLogger.LogWarning("Provider", $"Auth failed with {providerPlainKey}");

            var telemetry = new RenderTelemetryService();
            telemetry.RecordNativeRender("flowchart", success: true, wasLenientRepaired: false, elapsedMs: 12.5);

            var exportService = new ExtensionLogExportService(
                baseStorageDirectory: root,
                settingsFilePath: settingsPath,
                attachmentsDirectory: attachmentsDir,
                exportDirectory: exportDir,
                repository: repo,
                renderTelemetry: telemetry,
                appVersion: "0.4.1.0",
                isPackaged: true,
                logFilesProvider: () => DiagnosticLogger.GetAllLogFilePaths(includeLegacyDirectory: false));

            var result = exportService.ExportAllLogs();

            Assert.True(File.Exists(result.ZipFilePath));
            Assert.True(result.LogFileCount >= 1);
            Assert.True(result.DiagnosticFileCount >= 6);

            using var zip = ZipFile.OpenRead(result.ZipFilePath);
            var entryNames = zip.Entries.Select(e => e.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Assert.Contains("README.txt", entryNames);
            Assert.Contains("environment.json", entryNames);
            Assert.Contains("settings-redacted.json", entryNames);
            Assert.Contains("providers-redacted.json", entryNames);
            Assert.Contains("render-telemetry.md", entryNames);
            Assert.Contains("recent-errors-redacted.json", entryNames);
            Assert.Contains(entryNames, n => n.StartsWith("logs/", StringComparison.OrdinalIgnoreCase));

            // Strict privacy audit across EVERY file inside the exported zip
            foreach (var entry in zip.Entries)
            {
                using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
                var text = reader.ReadToEnd();
                Assert.DoesNotContain(providerPlainKey, text, StringComparison.Ordinal);
                Assert.DoesNotContain(searchPlainKey, text, StringComparison.Ordinal);
                Assert.DoesNotContain("ENC[MACHINE_A]", text, StringComparison.Ordinal);
                Assert.DoesNotContain("secret-header-token-value", text, StringComparison.Ordinal);
                Assert.DoesNotContain(privateUserPrompt, text, StringComparison.Ordinal);
                Assert.DoesNotContain(privateMemoryText, text, StringComparison.Ordinal);
                Assert.DoesNotContain(privateTodoText, text, StringComparison.Ordinal);
                Assert.DoesNotContain(customSystemPrompt, text, StringComparison.Ordinal);
                Assert.DoesNotContain(proxyPassword, text, StringComparison.Ordinal);
            }
        }
        finally
        {
            DiagnosticLogger.ResetConfigurationForTests();
            SqliteConnection.ClearAllPools();
            CleanupTempDir(root);
        }
    }

    [Fact]
    public void BackupSecretVault_EncryptDecryptRoundTripsAndRejectsWrongPassphraseOrTampering()
    {
        var payload = new BackupSecretsPayload
        {
            ProviderKeys = new Dictionary<string, string> { ["openai"] = "sk-test-openai-12345" },
            WebSearchKeys = new Dictionary<string, string> { ["tavily"] = "tvly-test-67890" },
        };

        var envelope = BackupSecretVault.Encrypt(payload, "StrongPass#2026!");
        Assert.Equal(BackupSecretsEnvelope.CurrentAlgorithm, envelope.Algorithm);
        Assert.NotEmpty(envelope.SaltBase64);
        Assert.NotEmpty(envelope.NonceBase64);
        Assert.NotEmpty(envelope.CiphertextBase64);
        Assert.NotEmpty(envelope.TagBase64);

        var decrypted = BackupSecretVault.Decrypt(envelope, "StrongPass#2026!");
        Assert.Equal("sk-test-openai-12345", decrypted.ProviderKeys["openai"]);
        Assert.Equal("tvly-test-67890", decrypted.WebSearchKeys["tavily"]);

        Assert.Throws<BackupPassphraseException>(() => BackupSecretVault.Decrypt(envelope, "WrongPassword"));
        Assert.Throws<BackupPassphraseException>(() => BackupSecretVault.Decrypt(envelope, string.Empty));

        // Flip one byte in ciphertext to verify GCM authentication tag fails
        var rawCipher = Convert.FromBase64String(envelope.CiphertextBase64);
        rawCipher[0] ^= 0xFF;
        envelope.CiphertextBase64 = Convert.ToBase64String(rawCipher);
        Assert.Throws<BackupPassphraseException>(() => BackupSecretVault.Decrypt(envelope, "StrongPass#2026!"));
    }

    [Fact]
    public void BackupAndRestore_PassphraseMode_MigratesSecretsAndRemapsAttachmentsAcrossMachines()
    {
        var machineA = CreateTempDir();
        var machineB = CreateTempDir();
        var exportDir = CreateTempDir();
        try
        {
            // Machine A setup
            var settingsA = Path.Combine(machineA, "settings.json");
            var dbPathA = Path.Combine(machineA, "quickask.db");
            var attachDirA = Path.Combine(machineA, "Attachments");
            var corpusDirA = Path.Combine(machineA, "RenderCorpusCustom");
            Directory.CreateDirectory(corpusDirA);

            const string expectedSettingsJson = """{"properties":{"quickask.language":{"value":"en-US"},"quickask.temperature":{"value":"0.3"}}}""";
            File.WriteAllText(settingsA, expectedSettingsJson, Encoding.UTF8);
            File.WriteAllText(Path.Combine(corpusDirA, "custom-sample.md"), "# Custom Render Sample", Encoding.UTF8);

            var protectorA = new FakeSecretProtector("PC_A");
            using var repoA = new SqliteChatRepository(dbPathA);
            repoA.Initialize();

            var openaiA = repoA.GetProviderConfig(AiProviderMetadata.OpenAiId);
            openaiA.EncryptedApiKey = protectorA.Protect("sk-machine-a-openai-secret");
            openaiA.ApiKeyHint = protectorA.CreateDisplayHint("sk-machine-a-openai-secret");
            repoA.SaveProviderConfig(openaiA);

            var tavilyA = repoA.GetWebSearchEngineConfig(WebSearchEngineIds.Tavily);
            tavilyA.EncryptedApiKey = protectorA.Protect("tvly-machine-a-secret");
            tavilyA.ApiKeyHint = protectorA.CreateDisplayHint("tvly-machine-a-secret");
            repoA.SaveWebSearchEngineConfig(tavilyA);

            var attachStoreA = new AttachmentStorageService(attachDirA);
            var sessionA = repoA.CreateSession(new ChatSession
            {
                Title = "Migration Test Session",
                ProviderId = AiProviderMetadata.OpenAiId,
                Model = "gpt-4.1",
            });

            var samplePngBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4 };
            var attachJsonA = attachStoreA.PersistImageAttachments(
                sessionA.Id,
                [new ChatAttachment("demo.png", "image/png", true, Convert.ToBase64String(samplePngBytes), SizeBytes: samplePngBytes.Length)]);
            repoA.AddMessage(new ChatMessage
            {
                SessionId = sessionA.Id,
                TurnIndex = 1,
                Role = ChatMessageRole.User,
                Content = "Look at this image",
                AttachmentsJson = attachJsonA,
                Status = MessageStatus.Complete,
            });
            repoA.SaveMemory(new UserMemory { Title = "Pref", Content = "Always use C# 13" });
            repoA.SaveTodo(new TodoItem { Title = "Verify backup restore" });

            var backupServiceA = new ExtensionBackupService(
                machineA,
                settingsA,
                attachDirA,
                corpusDirA,
                exportDir,
                repoA,
                protectorA,
                "0.4.1.0");

            var created = backupServiceA.CreateBackup(new BackupOptions(
                IncludeApiKeys: true,
                Passphrase: "CrossPcPassword!123"));

            Assert.True(File.Exists(created.ZipFilePath));
            Assert.Equal(BackupSecretModes.AesGcmPassphrase, created.SecretMode);
            Assert.Equal(2, created.ExportedSecretCount);
            Assert.Equal(1, created.Counts.Sessions);
            Assert.Equal(1, created.Counts.AttachmentFiles);
            Assert.Equal(1, created.Counts.CustomCorpusFiles);

            // Machine B setup (completely different paths & different DPAPI protector)
            var settingsB = Path.Combine(machineB, "settings.json");
            var dbPathB = Path.Combine(machineB, "quickask.db");
            var attachDirB = Path.Combine(machineB, "Attachments");
            var corpusDirB = Path.Combine(machineB, "RenderCorpusCustom");
            File.WriteAllText(settingsB, """{"properties":{"quickask.language":{"value":"zh-CN"}}}""", Encoding.UTF8);

            var protectorB = new FakeSecretProtector("PC_B");
            using var repoB = new SqliteChatRepository(dbPathB);
            repoB.Initialize();
            repoB.CreateSession(new ChatSession { Title = "Old B Session", ProviderId = "openai", Model = "gpt-4.1" });

            var backupServiceB = new ExtensionBackupService(
                machineB,
                settingsB,
                attachDirB,
                corpusDirB,
                exportDir,
                repoB,
                protectorB,
                "0.4.1.0");

            var inspection = ExtensionBackupService.InspectBackup(created.ZipFilePath);
            Assert.True(inspection.IsValid);
            Assert.True(inspection.RequiresPassphrase);
            Assert.Equal(1, inspection.Manifest!.Counts.Sessions);

            // Wrong passphrase must fail WITHOUT mutating Machine B data
            Assert.Throws<BackupPassphraseException>(() => backupServiceB.RestoreBackup(created.ZipFilePath, "WrongPass"));
            Assert.Contains(repoB.QuerySessions(), s => s.Title == "Old B Session");

            // Correct passphrase migrates everything cleanly
            var restored = backupServiceB.RestoreBackup(created.ZipFilePath, "CrossPcPassword!123");
            Assert.Equal(2, restored.RestoredSecretCount);
            Assert.Equal(1, restored.RemappedAttachmentCount);
            Assert.Empty(restored.UnreadableSecretProviders);
            Assert.Empty(restored.UnreadableSecretSearchEngines);

            // Verify settings.json, corpus, DB rows, re-encrypted secrets, and remapped attachments
            Assert.Equal(expectedSettingsJson, File.ReadAllText(settingsB, Encoding.UTF8));
            Assert.True(File.Exists(Path.Combine(corpusDirB, "custom-sample.md")));

            var sessionsB = repoB.QuerySessions();
            var restoredSession = Assert.Single(sessionsB);
            Assert.Equal("Migration Test Session", restoredSession.Title);

            var restoredOpenAi = repoB.GetProviderConfig(AiProviderMetadata.OpenAiId);
            Assert.Equal("sk-machine-a-openai-secret", protectorB.Unprotect(restoredOpenAi.EncryptedApiKey!));
            Assert.StartsWith("ENC[PC_B]:", restoredOpenAi.EncryptedApiKey!, StringComparison.Ordinal);

            var restoredTavily = repoB.GetWebSearchEngineConfig(WebSearchEngineIds.Tavily);
            Assert.Equal("tvly-machine-a-secret", protectorB.Unprotect(restoredTavily.EncryptedApiKey!));

            var restoredMsgs = repoB.GetAllMessagesForExport(restoredSession.Id);
            var userMsg = Assert.Single(restoredMsgs);
            using (var attDoc = JsonDocument.Parse(userMsg.AttachmentsJson!))
            {
                var remappedPath = attDoc.RootElement[0].GetProperty("localFilePath").GetString();
                Assert.NotNull(remappedPath);
                Assert.StartsWith(attachDirB, remappedPath!, StringComparison.OrdinalIgnoreCase);
                Assert.True(File.Exists(remappedPath));
            }

            var loadedAttachments = AttachmentStorageService.LoadImageAttachments(userMsg.AttachmentsJson);
            var loadedImg = Assert.Single(loadedAttachments);
            Assert.Equal(Convert.ToBase64String(samplePngBytes), loadedImg.Base64Data);

            Assert.Single(repoB.QueryMemories());
            Assert.Single(repoB.QueryTodos());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            CleanupTempDir(machineA);
            CleanupTempDir(machineB);
            CleanupTempDir(exportDir);
        }
    }

    [Fact]
    public void BackupAndRestore_DpapiSameUserMode_DetectsAndClearsUnreadableCrossMachineKeys()
    {
        var machineA = CreateTempDir();
        var machineB = CreateTempDir();
        var exportDir = CreateTempDir();
        try
        {
            var protectorA = new FakeSecretProtector("PC_A");
            var protectorB = new FakeSecretProtector("PC_B");

            using var repoA = new SqliteChatRepository(Path.Combine(machineA, "quickask.db"));
            repoA.Initialize();
            var openai = repoA.GetProviderConfig(AiProviderMetadata.OpenAiId);
            openai.EncryptedApiKey = protectorA.Protect("sk-only-pc-a");
            openai.ApiKeyHint = protectorA.CreateDisplayHint("sk-only-pc-a");
            repoA.SaveProviderConfig(openai);

            var serviceA = new ExtensionBackupService(
                machineA,
                Path.Combine(machineA, "settings.json"),
                Path.Combine(machineA, "Attachments"),
                Path.Combine(machineA, "RenderCorpusCustom"),
                exportDir,
                repoA,
                protectorA,
                "0.4.1.0");

            var backup = serviceA.CreateBackup(new BackupOptions(IncludeApiKeys: true, Passphrase: null));
            Assert.Equal(BackupSecretModes.DpapiSameUser, backup.SecretMode);

            // Restore on Machine B (different DPAPI user/machine) -> key cleared + warning reported
            using var repoB = new SqliteChatRepository(Path.Combine(machineB, "quickask.db"));
            repoB.Initialize();
            var serviceB = new ExtensionBackupService(
                machineB,
                Path.Combine(machineB, "settings.json"),
                Path.Combine(machineB, "Attachments"),
                Path.Combine(machineB, "RenderCorpusCustom"),
                exportDir,
                repoB,
                protectorB,
                "0.4.1.0");

            var restoreB = serviceB.RestoreBackup(backup.ZipFilePath);
            Assert.Equal(0, restoreB.RestoredSecretCount);
            Assert.NotEmpty(restoreB.UnreadableSecretProviders);
            Assert.False(repoB.GetProviderConfig(AiProviderMetadata.OpenAiId).HasApiKey);

            // Restore back on Machine A -> same DPAPI protector succeeds seamlessly
            var restoreA = serviceA.RestoreBackup(backup.ZipFilePath);
            Assert.Equal(1, restoreA.RestoredSecretCount);
            Assert.Empty(restoreA.UnreadableSecretProviders);
            Assert.Equal("sk-only-pc-a", protectorA.Unprotect(repoA.GetProviderConfig(AiProviderMetadata.OpenAiId).EncryptedApiKey!));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            CleanupTempDir(machineA);
            CleanupTempDir(machineB);
            CleanupTempDir(exportDir);
        }
    }

    [Fact]
    public void BackupAndRestore_NoneMode_StripsAllApiKeys()
    {
        var dir = CreateTempDir();
        var exportDir = CreateTempDir();
        try
        {
            var protector = new FakeSecretProtector("PC_A");
            using var repo = new SqliteChatRepository(Path.Combine(dir, "quickask.db"));
            repo.Initialize();
            var openai = repo.GetProviderConfig(AiProviderMetadata.OpenAiId);
            openai.EncryptedApiKey = protector.Protect("sk-should-not-be-backed-up");
            openai.ApiKeyHint = "sk-••••up";
            repo.SaveProviderConfig(openai);

            var service = new ExtensionBackupService(
                dir,
                Path.Combine(dir, "settings.json"),
                Path.Combine(dir, "Attachments"),
                Path.Combine(dir, "RenderCorpusCustom"),
                exportDir,
                repo,
                protector,
                "0.4.1.0");

            var created = service.CreateBackup(new BackupOptions(IncludeApiKeys: false));
            Assert.Equal(BackupSecretModes.None, created.SecretMode);
            Assert.Equal(0, created.ExportedSecretCount);

            var restored = service.RestoreBackup(created.ZipFilePath);
            Assert.Equal(0, restored.RestoredSecretCount);
            Assert.False(repo.GetProviderConfig(AiProviderMetadata.OpenAiId).HasApiKey);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            CleanupTempDir(dir);
            CleanupTempDir(exportDir);
        }
    }

    [Fact]
    public void RestoreBackup_RejectsZipSlipAndTamperedChecksumsWithoutMutatingLiveData()
    {
        var dir = CreateTempDir();
        var exportDir = CreateTempDir();
        try
        {
            var settingsPath = Path.Combine(dir, "settings.json");
            File.WriteAllText(settingsPath, """{"properties":{"quickask.temperature":{"value":"0.7"}}}""", Encoding.UTF8);

            var protector = new FakeSecretProtector("PC_A");
            using var repo = new SqliteChatRepository(Path.Combine(dir, "quickask.db"));
            repo.Initialize();
            repo.CreateSession(new ChatSession { Title = "Precious Original Session", ProviderId = "openai", Model = "gpt-4.1" });

            var service = new ExtensionBackupService(
                dir,
                settingsPath,
                Path.Combine(dir, "Attachments"),
                Path.Combine(dir, "RenderCorpusCustom"),
                exportDir,
                repo,
                protector,
                "0.4.1.0");

            // 1. Zip-Slip archive rejected at inspect & restore time
            var zipSlipPath = Path.Combine(exportDir, "malicious.zip");
            using (var fs = new FileStream(zipSlipPath, FileMode.Create))
            using (var archive = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                var evil = archive.CreateEntry("../../evil.txt");
                using var sw = new StreamWriter(evil.Open());
                sw.Write("pwned");
            }

            var badInspect = ExtensionBackupService.InspectBackup(zipSlipPath);
            Assert.False(badInspect.IsValid);
            Assert.Throws<InvalidDataException>(() => service.RestoreBackup(zipSlipPath));

            // 2. Tampered file inside valid backup triggers SHA-256 mismatch and leaves live data untouched
            var goodBackup = service.CreateBackup(new BackupOptions(IncludeApiKeys: false));
            var tamperedPath = Path.Combine(exportDir, "tampered.zip");
            File.Copy(goodBackup.ZipFilePath, tamperedPath, overwrite: true);
            using (var fs = new FileStream(tamperedPath, FileMode.Open, FileAccess.ReadWrite))
            using (var archive = new ZipArchive(fs, ZipArchiveMode.Update))
            {
                var settingsEntry = archive.GetEntry("settings.json")!;
                settingsEntry.Delete();
                var replaced = archive.CreateEntry("settings.json");
                using var sw = new StreamWriter(replaced.Open(), Encoding.UTF8);
                sw.Write("""{"tampered":true}""");
            }

            Assert.Throws<InvalidDataException>(() => service.RestoreBackup(tamperedPath));

            // Original live session & settings remain completely intact
            Assert.Single(repo.QuerySessions());
            Assert.Equal("Precious Original Session", repo.QuerySessions()[0].Title);
            Assert.Contains("0.7", File.ReadAllText(settingsPath, Encoding.UTF8), StringComparison.Ordinal);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            CleanupTempDir(dir);
            CleanupTempDir(exportDir);
        }
    }

    [Fact]
    public void CoreStrings_BackupAndLogMessages_HaveZeroCjkInEnglish()
    {
        using (AppLocalization.BeginScope(AppLanguage.EnUs))
        {
            string[] enStrings =
            [
                CoreStrings.BackupFileNotFound,
                CoreStrings.BackupNotValidZip,
                CoreStrings.BackupMissingManifest,
                CoreStrings.BackupInvalidManifest,
                CoreStrings.BackupUnsupportedSchemaVersion(99),
                CoreStrings.BackupUnsafeArchivePath("../bad"),
                CoreStrings.BackupArchiveTooLarge,
                CoreStrings.BackupMissingDatabase,
                CoreStrings.BackupMissingSecretsFile,
                CoreStrings.BackupChecksumMismatch("settings.json"),
                CoreStrings.BackupDatabaseIntegrityFailed,
                CoreStrings.BackupPassphraseRequired,
                CoreStrings.BackupPassphraseIncorrect,
                CoreStrings.BackupUnsupportedCryptoAlgorithm("AES-128"),
                CoreStrings.BackupInvalidCryptoParams,
                CoreStrings.BackupCorruptedSecretPayload,
                CoreStrings.LogExportReadmeContent,
            ];

            foreach (var s in enStrings)
            {
                Assert.False(CjkRegex.IsMatch(s), $"Unexpected CJK in en-US string: {s}");
            }
        }
    }

    private static string CreateTempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), $"quickask_maint_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static void CleanupTempDir(string path)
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

    private sealed class FakeSecretProtector(string machineTag) : ISecretProtector
    {
        private readonly string _prefix = $"ENC[{machineTag}]:";

        public string Protect(string plaintext) =>
            string.IsNullOrWhiteSpace(plaintext) ? string.Empty : _prefix + plaintext.Trim();

        public string Unprotect(string ciphertext) =>
            !string.IsNullOrWhiteSpace(ciphertext) && ciphertext.StartsWith(_prefix, StringComparison.Ordinal)
                ? ciphertext[_prefix.Length..]
                : string.Empty;

        public string CreateDisplayHint(string plaintext) =>
            string.IsNullOrWhiteSpace(plaintext) || plaintext.Length < 6
                ? "••••"
                : $"{plaintext[..3]}••••{plaintext[^3..]}";
    }
}

[CollectionDefinition("DiagnosticLoggerGlobal", DisableParallelization = true)]
public sealed class DiagnosticLoggerGlobalDefinition
{
}
