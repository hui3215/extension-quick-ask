using ExtensionQuickAsk.Core.Localization;

namespace ExtensionQuickAsk.Core.Models;

public sealed class PromptTemplate
{
    public string Id { get; set; } = string.Empty;

    public string Command { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string Subtitle { get; set; } = string.Empty;

    public string SystemPrompt { get; set; } = string.Empty;

    public string? DefaultProviderId { get; set; }

    public string? DefaultModel { get; set; }

    public bool AttachClipboard { get; set; }

    public bool IsBuiltIn { get; set; }

    public int SortOrder { get; set; }

    public long UpdatedAtUtc { get; set; }

    public string NormalizedCommandWithSpace =>
        string.IsNullOrWhiteSpace(Command)
            ? string.Empty
            : (Command.Trim().StartsWith('/') ? Command.Trim() : "/" + Command.Trim()) + " ";

    public static IReadOnlyList<PromptTemplate> CreateBuiltInDefaults()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var list = new List<PromptTemplate>(CoreStrings.BuiltInTemplates.Count);
        foreach (var spec in CoreStrings.BuiltInTemplates)
        {
            list.Add(new PromptTemplate
            {
                Id = spec.Id,
                Command = spec.Command,
                Title = spec.Title,
                Subtitle = spec.Subtitle,
                SystemPrompt = spec.SystemPrompt,
                AttachClipboard = spec.AttachClipboard,
                IsBuiltIn = true,
                SortOrder = spec.SortOrder,
                UpdatedAtUtc = now,
            });
        }

        return list;
    }

    public static PromptTemplate ProjectLocalizedBuiltIn(PromptTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        if (!template.IsBuiltIn)
        {
            return template;
        }

        var spec = CoreStrings.FindBuiltInTemplateSpec(template.Id);
        if (spec is null)
        {
            return template;
        }

        if (MatchesBuiltIn(template.Title, spec.TitleZh, spec.TitleEn))
        {
            template.Title = spec.Title;
        }

        if (MatchesBuiltIn(template.Subtitle, spec.SubtitleZh, spec.SubtitleEn))
        {
            template.Subtitle = spec.Subtitle;
        }

        if (MatchesBuiltIn(template.SystemPrompt, spec.SystemPromptZh, spec.SystemPromptEn))
        {
            template.SystemPrompt = spec.SystemPrompt;
        }

        return template;
    }

    private static bool MatchesBuiltIn(string? actual, string zhDefault, string enDefault)
    {
        var trimmed = actual?.Trim() ?? string.Empty;
        return string.Equals(trimmed, zhDefault, StringComparison.Ordinal) ||
               string.Equals(trimmed, enDefault, StringComparison.Ordinal);
    }
}

public sealed class PersistedAttachmentMeta
{
    public string FileName { get; set; } = string.Empty;

    public string MimeType { get; set; } = "image/png";

    public bool IsImage { get; set; } = true;

    public string LocalFilePath { get; set; } = string.Empty;

    public long SizeBytes { get; set; }
}
