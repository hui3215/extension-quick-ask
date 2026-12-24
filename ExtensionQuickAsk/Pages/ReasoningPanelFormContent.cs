using System;
using System.Text.Json;
using ExtensionQuickAsk.Core.Rendering;
using ExtensionQuickAsk.Localization;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

/// <summary>
/// Stateful Fluent Expander Adaptive Card for model reasoning traces (Spec §12.3).
/// Mutates <c>TemplateJson</c>/<c>DataJson</c> in-place when toggled and notifies the host page
/// so expand/collapse state survives full page refreshes.
/// </summary>
internal sealed partial class ReasoningPanelFormContent : FormContent
{
    private readonly AppServices _services;
    private readonly long _messageId;
    private readonly string _rawReasoning;
    private readonly double _elapsedSeconds;
    private readonly Action<long, bool>? _onExpandedChanged;
    private readonly string? _bulbIconUrl;
    private readonly string? _chevronDownUrl;
    private readonly string? _chevronUpUrl;
    private bool _isExpanded;

    public ReasoningPanelFormContent(
        AppServices services,
        long messageId,
        string rawReasoning,
        double elapsedSeconds,
        bool isExpanded,
        Action<long, bool>? onExpandedChanged = null,
        string? bulbIconUrl = null,
        string? chevronDownUrl = null,
        string? chevronUpUrl = null)
    {
        _services = services;
        _messageId = messageId;
        _rawReasoning = rawReasoning;
        _elapsedSeconds = elapsedSeconds;
        _isExpanded = isExpanded;
        _onExpandedChanged = onExpandedChanged;
        _bulbIconUrl = bulbIconUrl;
        _chevronDownUrl = chevronDownUrl;
        _chevronUpUrl = chevronUpUrl;

        RebuildPayload();
    }

    public long MessageId => _messageId;

    public bool IsExpanded => _isExpanded;

    public int PayloadJsonBytes { get; private set; }

    public void SetExpanded(bool expanded)
    {
        if (_isExpanded == expanded)
        {
            return;
        }

        _isExpanded = expanded;
        RebuildPayload();
    }

    public override ICommandResult SubmitForm(string inputs, string data)
    {
        var action = "toggle_reasoning";
        if (!string.IsNullOrWhiteSpace(data))
        {
            try
            {
                using var doc = JsonDocument.Parse(data);
                if (doc.RootElement.TryGetProperty("action", out var prop) && prop.ValueKind == JsonValueKind.String)
                {
                    action = prop.GetString() ?? action;
                }
            }
            catch (JsonException)
            {
            }
        }

        if (string.Equals(action, "copy_reasoning", StringComparison.Ordinal))
        {
            return SessionCommandBuilder.CopyTextWithSettingsFeedback(
                _services,
                _rawReasoning,
                UiStrings.CommonCopyContent);
        }

        _isExpanded = !_isExpanded;
        RebuildPayload();
        _onExpandedChanged?.Invoke(_messageId, _isExpanded);
        return CommandResult.KeepOpen();
    }

    private void RebuildPayload()
    {
        var payload = FluentReasoningCardBuilder.Build(
            _rawReasoning,
            new FluentReasoningCardOptions(
                IsExpanded: _isExpanded,
                IsStreaming: false,
                ElapsedSeconds: _elapsedSeconds,
                BulbIconUrl: _bulbIconUrl,
                ChevronIconUrl: _isExpanded ? _chevronUpUrl : _chevronDownUrl));

        TemplateJson = payload.TemplateJson;
        DataJson = payload.DataJson;
        PayloadJsonBytes = TemplateJson.Length + DataJson.Length;
    }
}
