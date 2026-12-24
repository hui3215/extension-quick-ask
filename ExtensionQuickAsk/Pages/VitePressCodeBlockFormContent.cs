using ExtensionQuickAsk.Core.Rendering.CodeBlocks;
using ExtensionQuickAsk.Core.Utilities;
using ExtensionQuickAsk.Localization;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

/// <summary>
/// Pure-native Adaptive Card 1.5 VitePress Mac code block hosting directly selectable WinUI
/// <c>RichTextBlock</c> code with Mac traffic lights, titled header badges, line numbers,
/// highlight/focus/diff/warning/error bands, and native <c>Action.ToggleVisibility</c> collapse.
/// </summary>
internal sealed partial class VitePressCodeBlockFormContent : FormContent
{
    private readonly AppServices _services;
    private readonly ParsedCodeBlockDocument _doc;

    public VitePressCodeBlockFormContent(
        AppServices services,
        string rawCode,
        string? fullFenceInfo,
        bool defaultShowLineNumbers = true,
        int collapseThresholdLines = VitePressCodeCardBuilder.DefaultCollapseThresholdLines)
    {
        _services = services;
        _doc = VitePressCodeParser.ParseCodeDocument(rawCode, fullFenceInfo);

        var payload = VitePressCodeCardBuilder.BuildSingle(
            _doc,
            new VitePressCodeCardOptions(
                IsDark: SystemThemeDetector.IsSystemDarkTheme(),
                DefaultShowLineNumbers: defaultShowLineNumbers,
                CollapseThresholdLines: collapseThresholdLines,
                AssetStore: services.VitePressAssets));

        IsCollapsible = payload.IsCollapsible;
        BandCount = payload.BandCount;
        TemplateJson = payload.TemplateJson;
        DataJson = payload.DataJson;
        PayloadJsonBytes = TemplateJson.Length + DataJson.Length;
    }

    public bool IsCollapsible { get; }

    public int BandCount { get; }

    public int PayloadJsonBytes { get; }

    public string LanguageLabel => _doc.LanguageLabel;

    public int LineCount => _doc.LineCount;

    public override ICommandResult SubmitForm(string inputs, string data) =>
        SessionCommandBuilder.CopyTextWithSettingsFeedback(
            _services,
            _doc.CleanCode,
            UiStrings.CodeBlockCopiedToast(_doc.LanguageLabel, _doc.LineCount));
}
