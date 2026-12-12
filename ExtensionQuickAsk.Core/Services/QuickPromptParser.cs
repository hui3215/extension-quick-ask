using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Services;

public sealed record QuickPromptTemplate(
    string Prefix,
    string Title,
    string Subtitle,
    string SystemPrompt,
    bool AttachClipboardByDefault = false);

public sealed record QuickProviderShortcut(
    string Token,
    string ProviderId,
    string DisplayLabel);

public sealed record ParsedQuickPrompt(
    string RawInput,
    string CleanPrompt,
    string? ProviderIdOverride,
    string? PresetKey,
    string? PresetTitle,
    string? SystemPromptOverride,
    bool ForceAttachClipboard,
    bool IsIncompleteTrigger);

public static class QuickPromptParser
{
    public static readonly IReadOnlyList<QuickPromptTemplate> Templates =
    [
        new(
            Prefix: "/tr ",
            Title: "中英互译与润色",
            Subtitle: "自然地道翻译，保留术语与原有 Markdown 结构",
            SystemPrompt: "你是一名专业技术与商务翻译专家。自动识别输入语言进行自然地道的中英互译，保留专业术语与原有 Markdown 结构，只输出高质量译文与必要注解。"),
        new(
            Prefix: "/fix ",
            Title: "排查报错与修复代码",
            Subtitle: "定位根因并给出最小化、可直接运行的修复代码",
            SystemPrompt: "你是一名资深全栈与系统排障工程师。请直接定位错误根因，给出简洁解释与可直接运行的修复代码，避免冗余客套。"),
        new(
            Prefix: "/sum ",
            Title: "结构化要点总结",
            Subtitle: "结论先行，分层要点提炼核心信息与行动项",
            SystemPrompt: "请用结论先行、清晰分层要点的方式提炼核心信息，必要时补充对比表格与下一步行动建议。"),
        new(
            Prefix: "/code ",
            Title: "编写高质量代码",
            Subtitle: "提供可直接运行的精简实现与边界说明",
            SystemPrompt: "你是一名资深软件架构师。请提供准确、可直接运行的代码实现、关键边界条件说明与最佳实践，保持精炼。"),
        new(
            Prefix: "/explain ",
            Title: "清晰拆解原理",
            Subtitle: "由浅入深解释概念、机制与常见误区",
            SystemPrompt: "请由浅入深、结构清晰地解释核心原理与底层机制，结合简短示例说明常见误区。"),
        new(
            Prefix: "/clip ",
            Title: "结合剪贴板内容提问",
            Subtitle: "自动附加当前剪贴板文本或截图一起分析",
            SystemPrompt: string.Empty,
            AttachClipboardByDefault: true),
    ];

    public static readonly IReadOnlyList<QuickProviderShortcut> ProviderShortcuts =
    [
        new("@openai ", AiProviderMetadata.OpenAiId, "OpenAI"),
        new("@gpt ", AiProviderMetadata.OpenAiId, "OpenAI"),
        new("@claude ", AiProviderMetadata.AnthropicId, "Claude"),
        new("@ds ", AiProviderMetadata.DeepSeekId, "DeepSeek"),
        new("@deepseek ", AiProviderMetadata.DeepSeekId, "DeepSeek"),
        new("@gemini ", AiProviderMetadata.GeminiId, "Gemini"),
        new("@glm ", AiProviderMetadata.ZhipuId, "智谱 GLM"),
    ];

    private static readonly Dictionary<string, QuickPromptTemplate> PrefixMap = BuildPrefixMap();

    private static readonly Dictionary<string, string> ProviderTokenMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["@openai"] = AiProviderMetadata.OpenAiId,
        ["@gpt"] = AiProviderMetadata.OpenAiId,
        ["@claude"] = AiProviderMetadata.AnthropicId,
        ["@anthropic"] = AiProviderMetadata.AnthropicId,
        ["@ds"] = AiProviderMetadata.DeepSeekId,
        ["@deepseek"] = AiProviderMetadata.DeepSeekId,
        ["@gemini"] = AiProviderMetadata.GeminiId,
        ["@glm"] = AiProviderMetadata.ZhipuId,
        ["@zhipu"] = AiProviderMetadata.ZhipuId,
    };

    private static readonly HashSet<string> PassThroughTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "ai",
        "ask",
        "?",
        "？",
    };

    public static ParsedQuickPrompt Parse(string? rawInput)
    {
        var raw = rawInput?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(raw))
        {
            return new ParsedQuickPrompt(raw, string.Empty, null, null, null, null, false, false);
        }

        // Single bare "?" or "？" with leading inline text like "?解释一下"
        var working = raw;
        if ((working.StartsWith('?') || working.StartsWith('？')) && working.Length > 1 && !char.IsWhiteSpace(working[1]))
        {
            working = working[1..].TrimStart();
        }

        string? providerId = null;
        QuickPromptTemplate? matchedTemplate = null;
        var attachClipboard = false;
        var consumedAnyDirective = false;

        // Parse up to 3 leading tokens in flexible order, e.g.: "ai @ds /fix ..." or "/tr @claude ..."
        for (var i = 0; i < 3; i++)
        {
            var token = ExtractLeadingToken(working, out var remainder);
            if (string.IsNullOrEmpty(token))
            {
                break;
            }

            if (PassThroughTokens.Contains(token))
            {
                consumedAnyDirective = true;
                working = remainder;
                continue;
            }

            if (providerId is null && ProviderTokenMap.TryGetValue(token, out var resolvedProvider))
            {
                providerId = resolvedProvider;
                consumedAnyDirective = true;
                working = remainder;
                continue;
            }

            if (matchedTemplate is null && PrefixMap.TryGetValue(token, out var tmpl))
            {
                matchedTemplate = tmpl;
                if (tmpl.AttachClipboardByDefault)
                {
                    attachClipboard = true;
                }

                consumedAnyDirective = true;
                working = remainder;
                continue;
            }

            break;
        }

        // Handle bare incomplete trigger like "/", "@", "@d", "/t"
        var isIncomplete = false;
        if (string.IsNullOrWhiteSpace(working))
        {
            if (consumedAnyDirective && !attachClipboard)
            {
                isIncomplete = true;
            }
        }
        else if (!working.Contains(' ', StringComparison.Ordinal) &&
                 (working.StartsWith('/') || working.StartsWith('@')))
        {
            var matchesPartial = Templates.Any(t => t.Prefix.TrimEnd().StartsWith(working, StringComparison.OrdinalIgnoreCase)) ||
                                 ProviderShortcuts.Any(p => p.Token.TrimEnd().StartsWith(working, StringComparison.OrdinalIgnoreCase));
            if (matchesPartial)
            {
                isIncomplete = true;
            }
        }

        var cleanPrompt = working.Trim();
        var presetKey = matchedTemplate?.Prefix.Trim();
        var sysPrompt = string.IsNullOrWhiteSpace(matchedTemplate?.SystemPrompt) ? null : matchedTemplate.SystemPrompt;

        return new ParsedQuickPrompt(
            RawInput: raw,
            CleanPrompt: cleanPrompt,
            ProviderIdOverride: providerId,
            PresetKey: presetKey,
            PresetTitle: matchedTemplate?.Title,
            SystemPromptOverride: sysPrompt,
            ForceAttachClipboard: attachClipboard,
            IsIncompleteTrigger: isIncomplete);
    }

    private static string ExtractLeadingToken(string text, out string remainder)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            remainder = string.Empty;
            return string.Empty;
        }

        var sepIdx = -1;
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsWhiteSpace(text[i]))
            {
                sepIdx = i;
                break;
            }
        }

        if (sepIdx < 0)
        {
            remainder = string.Empty;
            return text;
        }

        remainder = text[(sepIdx + 1)..].TrimStart();
        return text[..sepIdx];
    }

    private static Dictionary<string, QuickPromptTemplate> BuildPrefixMap()
    {
        var map = new Dictionary<string, QuickPromptTemplate>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in Templates)
        {
            var slashToken = t.Prefix.Trim();
            map[slashToken] = t;

            // Only allow bare (no-slash) shorthand for unambiguous tokens so natural English
            // prompts starting with "Explain ...", "Fix ...", or "Code ..." are never stripped.
            if (string.Equals(slashToken, "/tr", StringComparison.OrdinalIgnoreCase))
            {
                map["tr"] = t;
            }
            else if (string.Equals(slashToken, "/clip", StringComparison.OrdinalIgnoreCase))
            {
                map["clip"] = t;
            }
        }

        return map;
    }
}
