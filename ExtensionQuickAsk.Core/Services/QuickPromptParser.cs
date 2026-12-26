using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Services;

public sealed record QuickPromptTemplate(
    string Prefix,
    string Title,
    string Subtitle,
    string SystemPrompt,
    bool AttachClipboardByDefault = false,
    string? DefaultProviderId = null,
    string? DefaultModel = null);

public sealed record QuickProviderShortcut(
    string Token,
    string ProviderId,
    string DisplayLabel);

public sealed record QuickModelShortcut(
    string Token,
    string ProviderId,
    string ModelId,
    string DisplayName,
    string ProviderDisplayLabel);

public enum QuickActionKind
{
    Chat = 0,
    Remember = 1,
    OpenMemories = 2,
    AddTodo = 3,
    OpenTodos = 4,
}

public sealed record ParsedQuickPrompt(
    string RawInput,
    string CleanPrompt,
    string? ProviderIdOverride,
    string? PresetKey,
    string? PresetTitle,
    string? SystemPromptOverride,
    bool ForceAttachClipboard,
    bool IsIncompleteTrigger,
    string? ModelIdOverride = null,
    QuickActionKind ActionKind = QuickActionKind.Chat,
    bool ForceWebSearch = false,
    bool HasExplicitDirective = false);

public static class QuickPromptParser
{
    public static IReadOnlyList<QuickPromptTemplate> Templates =>
        PromptTemplate.CreateBuiltInDefaults().Select(ToQuickTemplate).ToList();

    public static IReadOnlyList<QuickProviderShortcut> ProviderShortcuts =>
    [
        new("@openai ", AiProviderMetadata.OpenAiId, "OpenAI"),
        new("@gpt ", AiProviderMetadata.OpenAiId, "OpenAI"),
        new("@claude ", AiProviderMetadata.AnthropicId, "Claude"),
        new("@ds ", AiProviderMetadata.DeepSeekId, "DeepSeek"),
        new("@deepseek ", AiProviderMetadata.DeepSeekId, "DeepSeek"),
        new("@gemini ", AiProviderMetadata.GeminiId, "Gemini"),
        new("@glm ", AiProviderMetadata.ZhipuId, AiProviderMetadata.GetShortTagName(AiProviderMetadata.ZhipuId)),
    ];

    private static readonly HashSet<string> PassThroughTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "ai",
        "ask",
        "?",
        "？",
    };

    public static QuickPromptTemplate ToQuickTemplate(PromptTemplate t) => new(
        Prefix: t.NormalizedCommandWithSpace,
        Title: t.Title,
        Subtitle: t.Subtitle,
        SystemPrompt: t.SystemPrompt,
        AttachClipboardByDefault: t.AttachClipboard,
        DefaultProviderId: t.DefaultProviderId,
        DefaultModel: t.DefaultModel);

    public static IReadOnlyList<QuickProviderShortcut> BuildProviderShortcuts(IReadOnlyList<ProviderConfig>? providers)
    {
        var list = new List<QuickProviderShortcut>(ProviderShortcuts);
        if (providers is null || providers.Count == 0)
        {
            return list;
        }

        var seenTokens = new HashSet<string>(list.Select(x => x.Token.Trim()), StringComparer.OrdinalIgnoreCase);
        foreach (var cfg in providers)
        {
            if (!cfg.Enabled || string.IsNullOrWhiteSpace(cfg.Alias))
            {
                continue;
            }

            var token = "@" + cfg.Alias.Trim().TrimStart('@').ToLowerInvariant();
            if (seenTokens.Add(token))
            {
                list.Add(new QuickProviderShortcut(token + " ", cfg.ProviderId, cfg.DisplayName));
            }
        }

        return list;
    }

    public static IReadOnlyList<QuickModelShortcut> BuildModelShortcuts(IReadOnlyList<ProviderConfig>? providers)
    {
        if (providers is null || providers.Count == 0)
        {
            return [];
        }

        var list = new List<QuickModelShortcut>();
        var seenTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var cfg in providers)
        {
            if (!cfg.Enabled)
            {
                continue;
            }

            foreach (var model in cfg.GetResolvedEnabledModels())
            {
                var token = "@" + model.Id.Trim();
                if (seenTokens.Add(token))
                {
                    list.Add(new QuickModelShortcut(
                        Token: token + " ",
                        ProviderId: cfg.ProviderId,
                        ModelId: model.Id,
                        DisplayName: model.DisplayName.Value,
                        ProviderDisplayLabel: cfg.DisplayName));
                }
            }
        }

        return list;
    }

    public static ParsedQuickPrompt Parse(string? rawInput) =>
        Parse(rawInput, templates: null, providers: null);

    public static ParsedQuickPrompt Parse(
        string? rawInput,
        IReadOnlyList<PromptTemplate>? templates,
        IReadOnlyList<ProviderConfig>? providers)
    {
        var raw = rawInput?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(raw))
        {
            return new ParsedQuickPrompt(raw, string.Empty, null, null, null, null, false, false);
        }

        var effectiveTemplates = templates is { Count: > 0 }
            ? templates.Select(ToQuickTemplate).ToList()
            : Templates;
        var prefixMap = BuildPrefixMap(effectiveTemplates);

        var providerShortcuts = BuildProviderShortcuts(providers);
        var modelShortcuts = BuildModelShortcuts(providers);
        var providerTokenMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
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

        if (providers is not null)
        {
            foreach (var cfg in providers)
            {
                if (!cfg.Enabled || string.IsNullOrWhiteSpace(cfg.Alias))
                {
                    continue;
                }

                var aliasToken = "@" + cfg.Alias.Trim().TrimStart('@').ToLowerInvariant();
                providerTokenMap[aliasToken] = cfg.ProviderId;
            }
        }

        var modelTokenMap = new Dictionary<string, (string ProviderId, string ModelId)>(StringComparer.OrdinalIgnoreCase);
        foreach (var ms in modelShortcuts)
        {
            var key = ms.Token.Trim();
            if (!providerTokenMap.ContainsKey(key))
            {
                modelTokenMap.TryAdd(key, (ms.ProviderId, ms.ModelId));
            }
        }

        var working = raw;
        var consumedLeadingQuestionMark = false;
        if ((working.StartsWith('?') || working.StartsWith('？')) && working.Length > 1 && !char.IsWhiteSpace(working[1]))
        {
            working = working[1..].TrimStart();
            consumedLeadingQuestionMark = true;
        }

        // Fast-path built-in local slash actions: /mem, /remember, /todo
        var firstToken = ExtractLeadingToken(working, out var afterFirst);
        if (string.Equals(firstToken, "/mem", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(firstToken, "/remember", StringComparison.OrdinalIgnoreCase))
        {
            var memContent = afterFirst.Trim();
            return new ParsedQuickPrompt(
                RawInput: raw,
                CleanPrompt: memContent,
                ProviderIdOverride: null,
                PresetKey: firstToken.ToLowerInvariant(),
                PresetTitle: string.IsNullOrEmpty(memContent) ? CoreStrings.QuickPresetMemories : CoreStrings.QuickPresetRemember,
                SystemPromptOverride: null,
                ForceAttachClipboard: false,
                IsIncompleteTrigger: false,
                ModelIdOverride: null,
                ActionKind: string.IsNullOrEmpty(memContent) ? QuickActionKind.OpenMemories : QuickActionKind.Remember,
                HasExplicitDirective: true);
        }

        if (string.Equals(firstToken, "/todo", StringComparison.OrdinalIgnoreCase))
        {
            var todoContent = afterFirst.Trim();
            return new ParsedQuickPrompt(
                RawInput: raw,
                CleanPrompt: todoContent,
                ProviderIdOverride: null,
                PresetKey: "/todo",
                PresetTitle: string.IsNullOrEmpty(todoContent) ? CoreStrings.QuickPresetTodos : CoreStrings.QuickPresetAddTodo,
                SystemPromptOverride: null,
                ForceAttachClipboard: false,
                IsIncompleteTrigger: false,
                ModelIdOverride: null,
                ActionKind: string.IsNullOrEmpty(todoContent) ? QuickActionKind.OpenTodos : QuickActionKind.AddTodo,
                HasExplicitDirective: true);
        }

        string? providerId = null;
        string? explicitModelId = null;
        QuickPromptTemplate? matchedTemplate = null;
        var attachClipboard = false;
        var forceWebSearch = false;
        var consumedAnyDirective = false;

        for (var i = 0; i < 4; i++)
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

            if (!forceWebSearch &&
                (string.Equals(token, "/web", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(token, "/search", StringComparison.OrdinalIgnoreCase)))
            {
                forceWebSearch = true;
                consumedAnyDirective = true;
                working = remainder;
                continue;
            }

            if (providerId is null && providerTokenMap.TryGetValue(token, out var resolvedProvider))
            {
                providerId = resolvedProvider;
                consumedAnyDirective = true;
                working = remainder;
                continue;
            }

            if (explicitModelId is null && modelTokenMap.TryGetValue(token, out var resolvedModelEntry))
            {
                providerId ??= resolvedModelEntry.ProviderId;
                explicitModelId = resolvedModelEntry.ModelId;
                consumedAnyDirective = true;
                working = remainder;
                continue;
            }

            if (matchedTemplate is null && prefixMap.TryGetValue(token, out var tmpl))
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
            var matchesPartial = effectiveTemplates.Any(t => t.Prefix.TrimEnd().StartsWith(working, StringComparison.OrdinalIgnoreCase)) ||
                                 providerShortcuts.Any(p => p.Token.TrimEnd().StartsWith(working, StringComparison.OrdinalIgnoreCase)) ||
                                 modelShortcuts.Any(m => m.Token.TrimEnd().StartsWith(working, StringComparison.OrdinalIgnoreCase)) ||
                                 "/mem".StartsWith(working, StringComparison.OrdinalIgnoreCase) ||
                                 "/remember".StartsWith(working, StringComparison.OrdinalIgnoreCase) ||
                                 "/todo".StartsWith(working, StringComparison.OrdinalIgnoreCase) ||
                                 "/web".StartsWith(working, StringComparison.OrdinalIgnoreCase) ||
                                 "/search".StartsWith(working, StringComparison.OrdinalIgnoreCase);
            if (matchesPartial)
            {
                isIncomplete = true;
            }
        }

        var cleanPrompt = working.Trim();
        var presetKey = matchedTemplate?.Prefix.Trim() ?? (forceWebSearch ? "/web" : null);
        var presetTitle = matchedTemplate?.Title ?? (forceWebSearch ? CoreStrings.QuickPresetWebSearch : null);
        var sysPrompt = string.IsNullOrWhiteSpace(matchedTemplate?.SystemPrompt) ? null : matchedTemplate.SystemPrompt;

        // Explicit @provider / @model beats template's default provider/model
        var resolvedProviderId = providerId ?? (string.IsNullOrWhiteSpace(matchedTemplate?.DefaultProviderId) ? null : matchedTemplate.DefaultProviderId);
        var resolvedModelId = explicitModelId
            ?? (providerId is null && !string.IsNullOrWhiteSpace(matchedTemplate?.DefaultModel)
                ? matchedTemplate.DefaultModel
                : null);

        return new ParsedQuickPrompt(
            RawInput: raw,
            CleanPrompt: cleanPrompt,
            ProviderIdOverride: resolvedProviderId,
            PresetKey: presetKey,
            PresetTitle: presetTitle,
            SystemPromptOverride: sysPrompt,
            ForceAttachClipboard: attachClipboard,
            IsIncompleteTrigger: isIncomplete,
            ModelIdOverride: resolvedModelId,
            ForceWebSearch: forceWebSearch,
            HasExplicitDirective: consumedAnyDirective || consumedLeadingQuestionMark);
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

    private static Dictionary<string, QuickPromptTemplate> BuildPrefixMap(IReadOnlyList<QuickPromptTemplate> templates)
    {
        var map = new Dictionary<string, QuickPromptTemplate>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in templates)
        {
            var slashToken = t.Prefix.Trim();
            if (string.IsNullOrEmpty(slashToken))
            {
                continue;
            }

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
