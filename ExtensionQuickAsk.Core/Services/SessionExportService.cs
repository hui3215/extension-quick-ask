using System.Globalization;
using System.Text;
using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Services;

public sealed class SessionExportService
{
    private readonly string _exportDirectory;

    public SessionExportService(string? exportDirectory = null)
    {
        _exportDirectory = string.IsNullOrWhiteSpace(exportDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "QuickAskExports")
            : exportDirectory;
    }

    public string ExportDirectory => _exportDirectory;

    public string ExportToMarkdownFile(ChatSession session, IReadOnlyList<ChatMessage> allMessages)
    {
        Directory.CreateDirectory(_exportDirectory);
        var safeTitle = SanitizeFileName(session.Title);
        var stamp = DateTimeOffset.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        var filePath = Path.Combine(_exportDirectory, $"{safeTitle}_{stamp}.md");
        var markdown = MarkdownConversationFormatter.BuildExportMarkdown(session, allMessages);
        File.WriteAllText(filePath, markdown, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        return filePath;
    }

    public string ExportTokenUsageMarkdown(TokenUsageReport report, bool showCost)
    {
        ArgumentNullException.ThrowIfNull(report);
        Directory.CreateDirectory(_exportDirectory);
        var stamp = DateTimeOffset.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        var filePath = Path.Combine(_exportDirectory, $"TokenUsage_{stamp}.md");
        var markdown = TokenUsageReportFormatter.BuildMarkdownReport(report, showCost);
        File.WriteAllText(filePath, markdown, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        return filePath;
    }

    public string ExportTokenUsageDashboardMarkdown(
        TokenUsageDashboardData dashboard,
        TokenUsageReport report,
        bool showCost)
    {
        ArgumentNullException.ThrowIfNull(dashboard);
        ArgumentNullException.ThrowIfNull(report);
        Directory.CreateDirectory(_exportDirectory);
        var stamp = DateTimeOffset.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        var filePath = Path.Combine(_exportDirectory, $"TokenUsage_{stamp}.md");
        var markdown = TokenUsageReportFormatter.BuildDashboardMarkdownReport(dashboard, report, showCost);
        File.WriteAllText(filePath, markdown, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        return filePath;
    }

    public string ExportTokenUsageCsv(IReadOnlyList<TokenUsageRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);
        Directory.CreateDirectory(_exportDirectory);
        var stamp = DateTimeOffset.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        var filePath = Path.Combine(_exportDirectory, $"TokenUsage_{stamp}.csv");
        var csv = TokenUsageReportFormatter.BuildCsvExport(records);
        File.WriteAllText(filePath, csv, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        return filePath;
    }

    public string ExportMemoriesBackupJson(IReadOnlyList<UserMemory> memories)
    {
        ArgumentNullException.ThrowIfNull(memories);
        Directory.CreateDirectory(_exportDirectory);
        var stamp = DateTimeOffset.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        var filePath = Path.Combine(_exportDirectory, $"Memories_{stamp}.json");
        var json = MemoryRetrievalService.SerializeBackupJson(memories);
        File.WriteAllText(filePath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return filePath;
    }

    private static string SanitizeFileName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "AiChatSession";
        }

        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw.Trim())
        {
            sb.Append(Array.IndexOf(invalid, ch) >= 0 ? '_' : ch);
        }

        var result = sb.ToString().Trim('_', '.', ' ');
        if (result.Length > 48)
        {
            result = result[..48];
        }

        return string.IsNullOrWhiteSpace(result) ? "AiChatSession" : result;
    }
}
