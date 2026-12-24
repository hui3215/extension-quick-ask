using ExtensionQuickAsk.Core.Rendering;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class CitationSourcesFormContent : FormContent
{
    public CitationSourcesFormContent(AdaptiveCitationSourcesCardPayload payload)
    {
        TemplateJson = payload.TemplateJson;
        DataJson = payload.DataJson;
        SourceCount = payload.SourceCount;
        PayloadJsonBytes = TemplateJson.Length + DataJson.Length;
    }

    public int SourceCount { get; }

    public int PayloadJsonBytes { get; }

    public override ICommandResult SubmitForm(string inputs, string data) => CommandResult.KeepOpen();
}
