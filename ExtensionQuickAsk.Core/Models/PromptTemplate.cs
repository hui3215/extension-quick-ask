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
        return
        [
            new PromptTemplate
            {
                Id = "builtin.tr",
                Command = "/tr",
                Title = "中英互译与润色",
                Subtitle = "自然地道翻译，保留术语与原有 Markdown 结构",
                SystemPrompt = "你是一名专业技术与商务翻译专家。自动识别输入语言进行自然地道的中英互译，保留专业术语与原有 Markdown 结构，只输出高质量译文与必要注解。",
                IsBuiltIn = true,
                SortOrder = 10,
                UpdatedAtUtc = now,
            },
            new PromptTemplate
            {
                Id = "builtin.fix",
                Command = "/fix",
                Title = "排查报错与修复代码",
                Subtitle = "定位根因并给出最小化、可直接运行的修复代码",
                SystemPrompt = "你是一名资深全栈与系统排障工程师。请直接定位错误根因，给出简洁解释与可直接运行的修复代码，避免冗余客套。",
                IsBuiltIn = true,
                SortOrder = 20,
                UpdatedAtUtc = now,
            },
            new PromptTemplate
            {
                Id = "builtin.sum",
                Command = "/sum",
                Title = "结构化要点总结",
                Subtitle = "结论先行，分层要点提炼核心信息与行动项",
                SystemPrompt = "请用结论先行、清晰分层要点的方式提炼核心信息，必要时补充对比表格与下一步行动建议。",
                IsBuiltIn = true,
                SortOrder = 30,
                UpdatedAtUtc = now,
            },
            new PromptTemplate
            {
                Id = "builtin.code",
                Command = "/code",
                Title = "编写高质量代码",
                Subtitle = "提供可直接运行的精简实现与边界说明",
                SystemPrompt = "你是一名资深软件架构师。请提供准确、可直接运行的代码实现、关键边界条件说明与最佳实践，保持精炼。",
                IsBuiltIn = true,
                SortOrder = 40,
                UpdatedAtUtc = now,
            },
            new PromptTemplate
            {
                Id = "builtin.explain",
                Command = "/explain",
                Title = "清晰拆解原理",
                Subtitle = "由浅入深解释概念、机制与常见误区",
                SystemPrompt = "请由浅入深、结构清晰地解释核心原理与底层机制，结合简短示例说明常见误区。",
                IsBuiltIn = true,
                SortOrder = 50,
                UpdatedAtUtc = now,
            },
            new PromptTemplate
            {
                Id = "builtin.clip",
                Command = "/clip",
                Title = "结合剪贴板内容提问",
                Subtitle = "自动附加当前剪贴板文本或截图一起分析",
                SystemPrompt = string.Empty,
                AttachClipboard = true,
                IsBuiltIn = true,
                SortOrder = 60,
                UpdatedAtUtc = now,
            },
        ];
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
