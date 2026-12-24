using System.Collections.Generic;
using System.Text.Json;
using ExtensionQuickAsk.Core.Rendering;
using ExtensionQuickAsk.Localization;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

/// <summary>
/// Renders a compiled ChatGPT-layout Adaptive Card prose segment and handles Copy submissions
/// for any fenced code blocks nested inside lists or blockquotes (Spec §11.1 #6).
/// </summary>
internal sealed partial class AdaptiveProseFormContent : FormContent
{
    private readonly AppServices _services;
    private readonly IReadOnlyDictionary<string, string>? _nestedCodeBlocks;

    public AdaptiveProseFormContent(AppServices services, CompiledMarkdownSegment segment)
    {
        _services = services;
        _nestedCodeBlocks = segment.NestedCodeBlocks;
        ElementCount = segment.ElementCount;
        TemplateJson = segment.TemplateJson ?? "{}";
        DataJson = segment.DataJson ?? "{}";
        PayloadJsonBytes = TemplateJson.Length + DataJson.Length;
    }

    public int ElementCount { get; }

    public int PayloadJsonBytes { get; }

    public override ICommandResult SubmitForm(string inputs, string data)
    {
        if (_nestedCodeBlocks is null || _nestedCodeBlocks.Count == 0 || string.IsNullOrWhiteSpace(data))
        {
            return CommandResult.KeepOpen();
        }

        try
        {
            using var doc = JsonDocument.Parse(data);
            if (doc.RootElement.TryGetProperty("action", out var actionProp) &&
                string.Equals(actionProp.GetString(), "copy_nested", System.StringComparison.Ordinal) &&
                doc.RootElement.TryGetProperty("block", out var blockProp))
            {
                var blockId = blockProp.GetString();
                if (!string.IsNullOrEmpty(blockId) && _nestedCodeBlocks.TryGetValue(blockId, out var rawCode))
                {
                    var lines = string.IsNullOrEmpty(rawCode) ? 0 : rawCode.Split('\n').Length;
                    return SessionCommandBuilder.CopyTextWithSettingsFeedback(
                        _services,
                        rawCode,
                        UiStrings.CodeBlockCopiedToast("Code", lines));
                }
            }
        }
        catch (JsonException)
        {
        }

        return CommandResult.KeepOpen();
    }
}
