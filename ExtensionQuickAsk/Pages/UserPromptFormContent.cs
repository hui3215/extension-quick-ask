using ExtensionQuickAsk.Core.Rendering;
using ExtensionQuickAsk.Core.Utilities;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

/// <summary>
/// Compact document-stream Adaptive Card bar displaying a user turn prompt with its inline
/// <c>[#N]</c> turn badge inside a single rounded bordered container.
/// </summary>
internal sealed partial class UserPromptFormContent : FormContent
{
    public UserPromptFormContent(
        AppServices services,
        int turnIndex,
        string promptText)
    {
        var isDark = SystemThemeDetector.IsSystemDarkTheme();
        var payload = CompactTurnCardBuilder.BuildUserPromptCard(
            turnIndex,
            promptText,
            isDark,
            services.ExecutionTraceAssets);
        TemplateJson = payload.TemplateJson;
        DataJson = payload.DataJson;
        PayloadJsonBytes = TemplateJson.Length + DataJson.Length;
    }

    public int PayloadJsonBytes { get; }

    public override ICommandResult SubmitForm(string inputs, string data) => CommandResult.KeepOpen();
}
