using ExtensionQuickAsk.Core.Rendering;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

/// <summary>
/// Lightweight Adaptive Card header displaying the AI model's brand logo, model name,
/// and optional latency/token metrics above streaming turns, reasoning panels, or code-first replies.
/// </summary>
internal sealed partial class AssistantHeaderFormContent : FormContent
{
    public AssistantHeaderFormContent(AssistantHeaderInfo header)
    {
        var seg = AdaptiveMarkdownCompiler.BuildStandaloneAssistantHeaderCard(header);
        TemplateJson = seg.TemplateJson ?? "{}";
        DataJson = seg.DataJson ?? "{}";
        PayloadJsonBytes = TemplateJson.Length + DataJson.Length;
    }

    public int PayloadJsonBytes { get; }

    public override ICommandResult SubmitForm(string inputs, string data) => CommandResult.KeepOpen();
}
