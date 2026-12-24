using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Localization;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class CodeBlockFormContent : FormContent
{
    private readonly AppServices _services;
    private readonly string _rawCode;
    private readonly string _languageLabel;
    private readonly int _lineCount;

    public CodeBlockFormContent(
        AppServices services,
        string rawCode,
        string? language,
        int lineCount,
        FluentCodeCardOptions? options = null)
    {
        _services = services;
        _rawCode = rawCode;

        var payload = CodeBlockCardBuilder.Build(rawCode, language, lineCount, options);
        _languageLabel = payload.LanguageLabel;
        _lineCount = payload.LineCount;
        IsFluentDesign = payload.IsFluentDesign;
        IsCollapsible = payload.IsCollapsible;
        PayloadJsonBytes = payload.TemplateJson.Length + payload.DataJson.Length;

        TemplateJson = payload.TemplateJson;
        DataJson = payload.DataJson;
    }

    public bool IsFluentDesign { get; }

    public bool IsCollapsible { get; }

    public int PayloadJsonBytes { get; }

    public override ICommandResult SubmitForm(string inputs, string data) =>
        SessionCommandBuilder.CopyTextWithSettingsFeedback(
            _services,
            _rawCode,
            UiStrings.CodeBlockCopiedToast(_languageLabel, _lineCount));
}
