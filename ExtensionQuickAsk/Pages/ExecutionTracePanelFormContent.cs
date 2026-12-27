using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Rendering;
using ExtensionQuickAsk.Core.Utilities;
using ExtensionQuickAsk.Localization;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

/// <summary>
/// Per-message interactive expand/collapse UI state for <see cref="ExecutionTracePanelFormContent"/>.
/// Preserved across live streaming ticks, streaming-to-finalized transitions, and page refreshes.
/// </summary>
internal sealed class ExecutionTraceUiState
{
    public bool? IsCardExpandedOverride { get; set; }

    public HashSet<string> ExpandedRowIds { get; } = new(StringComparer.Ordinal);

    public string BuildSignature()
    {
        var cardFlag = IsCardExpandedOverride.HasValue ? (IsCardExpandedOverride.Value ? "1" : "0") : "a";
        if (ExpandedRowIds.Count == 0)
        {
            return cardFlag;
        }

        return $"{cardFlag}:{string.Join(',', ExpandedRowIds.OrderBy(static s => s, StringComparer.Ordinal))}";
    }
}

/// <summary>
/// Stateful Adaptive Card 1.5 panel displaying an AI turn's unified Thinking &amp; Tool Execution
/// Timeline. Supports smooth live node entrance/completion animations, zero-flicker in-place
/// updates, and interactive expand/collapse of the card and individual step drawers.
/// </summary>
internal sealed partial class ExecutionTracePanelFormContent : FormContent
{
    private readonly AppServices _services;
    private readonly long _messageId;
    private readonly Action<long, ExecutionTraceUiState>? _onUiStateChanged;
    private readonly ExecutionTraceUiState _uiState;
    private readonly Dictionary<string, ExecutionTraceStatus> _seenRowStatuses = new(StringComparer.Ordinal);

    private IReadOnlyList<ExecutionTraceNode> _nodes;
    private IReadOnlyList<ExecutionTraceDisplayRow> _lastRows = [];
    private AssistantHeaderInfo? _leadingHeader;
    private readonly CompiledMarkdownSegment? _trailingProse;
    private bool _isRunning;
    private bool _wasRunning;
    private MessageStatus _messageStatus;
    private long _totalElapsedMs;
    private bool _defaultExpanded;
    private string _lastRenderSignature = string.Empty;

    public ExecutionTracePanelFormContent(
        AppServices services,
        long messageId,
        IReadOnlyList<ExecutionTraceNode> nodes,
        bool isRunning,
        MessageStatus messageStatus,
        long totalElapsedMs,
        bool defaultExpanded,
        ExecutionTraceUiState? uiState = null,
        Action<long, ExecutionTraceUiState>? onUiStateChanged = null,
        AssistantHeaderInfo? leadingHeader = null,
        CompiledMarkdownSegment? trailingProse = null)
    {
        _services = services;
        _messageId = messageId;
        _nodes = nodes ?? [];
        _leadingHeader = leadingHeader;
        _trailingProse = trailingProse;
        _isRunning = isRunning;
        _wasRunning = isRunning;
        _messageStatus = messageStatus;
        _totalElapsedMs = totalElapsedMs;
        _defaultExpanded = defaultExpanded;
        _uiState = uiState ?? new ExecutionTraceUiState();
        _onUiStateChanged = onUiStateChanged;

        // Static historical panels start settled (no entrance replay on history load);
        // brand-new live panels animate their initial node smoothly on mount.
        if (!isRunning)
        {
            SeedSeenRowStatuses(_nodes);
        }

        RebuildPayload(force: true, allowEntranceAnimations: isRunning);
    }

    public long MessageId => _messageId;

    public bool IsCardExpanded => _uiState.IsCardExpandedOverride ?? _defaultExpanded;

    public int PayloadJsonBytes { get; private set; }

    public (string TemplateJson, string DataJson)? PrepareUpdate(
        IReadOnlyList<ExecutionTraceNode> nodes,
        bool isRunning,
        MessageStatus messageStatus,
        long totalElapsedMs,
        bool defaultExpanded,
        bool forceRebuild = false,
        AssistantHeaderInfo? leadingHeader = null)
    {
        _nodes = nodes ?? [];
        if (leadingHeader is not null)
        {
            _leadingHeader = leadingHeader;
        }

        _isRunning = isRunning;
        _messageStatus = messageStatus;
        _totalElapsedMs = totalElapsedMs;
        _defaultExpanded = defaultExpanded;
        return BuildNextPayloadIfChanged(force: forceRebuild, allowEntranceAnimations: true);
    }

    public void ApplyPreparedPayload((string TemplateJson, string DataJson)? prepared)
    {
        if (prepared is null)
        {
            return;
        }

        var (templateJson, dataJson) = prepared.Value;
        var dataChanged = !string.Equals(DataJson, dataJson, StringComparison.Ordinal);
        var templateChanged = !string.Equals(TemplateJson, templateJson, StringComparison.Ordinal);

        if (dataChanged && templateChanged)
        {
            // Order DataJson vs TemplateJson so intermediate COM frames never reference missing ${vN} keys
            if (dataJson.Length >= (DataJson?.Length ?? 0))
            {
                DataJson = dataJson;
                TemplateJson = templateJson;
            }
            else
            {
                TemplateJson = templateJson;
                DataJson = dataJson;
            }
        }
        else if (dataChanged)
        {
            DataJson = dataJson;
        }
        else if (templateChanged)
        {
            TemplateJson = templateJson;
        }

        PayloadJsonBytes = (TemplateJson?.Length ?? 0) + (DataJson?.Length ?? 0);
    }

    public void SetDefaultExpanded(bool defaultExpanded)
    {
        if (_defaultExpanded == defaultExpanded)
        {
            return;
        }

        _defaultExpanded = defaultExpanded;
        RebuildPayload(force: false, allowEntranceAnimations: false);
    }

    public override ICommandResult SubmitForm(string inputs, string data)
    {
        var action = ExecutionTraceCardBuilder.ActionToggleCard;
        string? rowId = null;
        string? nestedBlockId = null;

        if (!string.IsNullOrWhiteSpace(data))
        {
            try
            {
                using var doc = JsonDocument.Parse(data);
                if (doc.RootElement.TryGetProperty("action", out var actionProp) && actionProp.ValueKind == JsonValueKind.String)
                {
                    action = actionProp.GetString() ?? action;
                }

                if (doc.RootElement.TryGetProperty("rowId", out var rowProp) && rowProp.ValueKind == JsonValueKind.String)
                {
                    rowId = rowProp.GetString();
                }

                if (doc.RootElement.TryGetProperty("block", out var blockProp) && blockProp.ValueKind == JsonValueKind.String)
                {
                    nestedBlockId = blockProp.GetString();
                }
            }
            catch (JsonException)
            {
            }
        }

        if (string.Equals(action, "copy_nested", StringComparison.Ordinal) &&
            !string.IsNullOrEmpty(nestedBlockId) &&
            _trailingProse?.NestedCodeBlocks is { Count: > 0 } nestedBlocks &&
            nestedBlocks.TryGetValue(nestedBlockId, out var rawCode))
        {
            var lines = string.IsNullOrEmpty(rawCode) ? 0 : rawCode.Split('\n').Length;
            return SessionCommandBuilder.CopyTextWithSettingsFeedback(
                _services,
                rawCode,
                UiStrings.CodeBlockCopiedToast("Code", lines));
        }

        if (string.Equals(action, ExecutionTraceCardBuilder.ActionCopyThinking, StringComparison.Ordinal))
        {
            var rawThinking = ResolveThinkingTextForCopy(rowId);
            if (!string.IsNullOrWhiteSpace(rawThinking))
            {
                return SessionCommandBuilder.CopyTextWithSettingsFeedback(
                    _services,
                    rawThinking,
                    UiStrings.CommonCopyContent);
            }

            return CommandResult.KeepOpen();
        }

        if (string.Equals(action, ExecutionTraceCardBuilder.ActionToggleRow, StringComparison.Ordinal) &&
            !string.IsNullOrWhiteSpace(rowId))
        {
            if (!_uiState.ExpandedRowIds.Remove(rowId))
            {
                _uiState.ExpandedRowIds.Add(rowId);
            }

            // Never replay entrance animations on manual expand/collapse clicks
            RebuildPayload(force: true, allowEntranceAnimations: false);
            _onUiStateChanged?.Invoke(_messageId, _uiState);
            return CommandResult.KeepOpen();
        }

        // Default: toggle whole timeline card
        _uiState.IsCardExpandedOverride = !IsCardExpanded;
        RebuildPayload(force: true, allowEntranceAnimations: false);
        _onUiStateChanged?.Invoke(_messageId, _uiState);
        return CommandResult.KeepOpen();
    }

    private string ResolveThinkingTextForCopy(string? rowId)
    {
        if (!string.IsNullOrWhiteSpace(rowId))
        {
            var matched = _lastRows.FirstOrDefault(r => string.Equals(r.RowId, rowId, StringComparison.Ordinal));
            if (matched?.PrimaryNode.DetailText is { Length: > 0 } singleText)
            {
                return singleText;
            }
        }

        return string.Join(
            "\n\n",
            _nodes
                .Where(static n => n.Kind == ExecutionTraceNodeKind.Thinking && !string.IsNullOrWhiteSpace(n.DetailText))
                .Select(static n => n.DetailText!.Trim()));
    }

    private bool RebuildPayload(bool force, bool allowEntranceAnimations)
    {
        var next = BuildNextPayloadIfChanged(force, allowEntranceAnimations);
        if (next is null)
        {
            return false;
        }

        ApplyPreparedPayload(next);
        return true;
    }

    private (string TemplateJson, string DataJson)? BuildNextPayloadIfChanged(bool force, bool allowEntranceAnimations)
    {
        var isDark = SystemThemeDetector.IsSystemDarkTheme();
        var isExpanded = IsCardExpanded;
        var sig = BuildRenderSignature(isDark, isExpanded);
        if (!force && string.Equals(_lastRenderSignature, sig, StringComparison.Ordinal))
        {
            return null;
        }

        HashSet<string>? enteringRowIds = null;
        HashSet<string>? justCompletedRowIds = null;
        var animateHeaderCompletion = false;

        var previewRows = ExecutionTraceHelper.BuildDisplayRows(_nodes);
        if (allowEntranceAnimations)
        {
            for (var i = 0; i < previewRows.Count; i++)
            {
                var row = previewRows[i];
                if (!_seenRowStatuses.TryGetValue(row.RowId, out var prevStatus))
                {
                    enteringRowIds ??= new HashSet<string>(StringComparer.Ordinal);
                    enteringRowIds.Add(row.RowId);
                }
                else if (prevStatus == ExecutionTraceStatus.Running && row.Status != ExecutionTraceStatus.Running)
                {
                    justCompletedRowIds ??= new HashSet<string>(StringComparer.Ordinal);
                    justCompletedRowIds.Add(row.RowId);
                }
            }

            animateHeaderCompletion = _wasRunning && !_isRunning;
        }

        var payload = ExecutionTraceCardBuilder.Build(
            _nodes,
            new ExecutionTraceCardOptions(
                IsDark: isDark,
                IsCardExpanded: isExpanded,
                IsRunning: _isRunning,
                MessageStatus: _messageStatus,
                TotalElapsedMs: _totalElapsedMs,
                ExpandedRowIds: _uiState.ExpandedRowIds,
                AssetStore: _services.ExecutionTraceAssets,
                EnteringRowIds: enteringRowIds,
                JustCompletedRowIds: justCompletedRowIds,
                AnimateHeaderCompletion: animateHeaderCompletion,
                LeadingHeader: _leadingHeader,
                TrailingProse: _trailingProse));

        UpdateSeenRowStatuses(payload.Rows);
        _wasRunning = _isRunning;
        _lastRows = payload.Rows;
        _lastRenderSignature = sig;
        return (payload.TemplateJson, payload.DataJson);
    }

    private void SeedSeenRowStatuses(IReadOnlyList<ExecutionTraceNode> nodes)
    {
        var rows = ExecutionTraceHelper.BuildDisplayRows(nodes);
        UpdateSeenRowStatuses(rows);
    }

    private void UpdateSeenRowStatuses(IReadOnlyList<ExecutionTraceDisplayRow> rows)
    {
        for (var i = 0; i < rows.Count; i++)
        {
            _seenRowStatuses[rows[i].RowId] = rows[i].Status;
        }
    }

    private string BuildRenderSignature(bool isDark, bool isExpanded)
    {
        // While running, omit ticking elapsed buckets so wall-clock timer ticks never trigger card rebuilds.
        var elapsedBucket = !_isRunning && _totalElapsedMs > 0 ? (_totalElapsedMs / 100) : 0;
        var expandedRowSig = _uiState.ExpandedRowIds.Count == 0
            ? string.Empty
            : string.Join(',', _uiState.ExpandedRowIds.OrderBy(static s => s, StringComparer.Ordinal));
        var sb = new System.Text.StringBuilder(160);
        sb.Append(isDark ? 'd' : 'l')
          .Append('|').Append(isExpanded ? '1' : '0')
          .Append('|').Append(_isRunning ? '1' : '0')
          .Append('|').Append((int)_messageStatus)
          .Append('|').Append(elapsedBucket)
          .Append('|').Append(_leadingHeader?.ModelLabel ?? string.Empty)
          .Append('|').Append(_leadingHeader?.BrandIconUri ?? string.Empty)
          .Append('|').Append(_leadingHeader?.MetricsText ?? string.Empty)
          .Append('|').Append(_trailingProse?.TemplateJson?.Length ?? 0)
          .Append('|').Append(_trailingProse?.DataJson?.Length ?? 0)
          .Append('|').Append(expandedRowSig);

        for (var i = 0; i < _nodes.Count; i++)
        {
            var n = _nodes[i];
            var nodeElapsed = n.Status == ExecutionTraceStatus.Running ? 0 : (n.ElapsedMs / 100);
            var isRowExpanded = _uiState.ExpandedRowIds.Contains(n.Id);
            sb.Append(';').Append(n.Id)
              .Append(':').Append((int)n.Kind)
              .Append(':').Append((int)n.Status)
              .Append(':').Append(nodeElapsed)
              .Append(':').Append(n.ResultCount)
              .Append(':').Append(n.EngineId ?? string.Empty)
              .Append(':').Append(n.EngineName ?? string.Empty)
              .Append(':').Append(n.Summary ?? string.Empty);
            if (isRowExpanded)
            {
                sb.Append(':').Append(n.DetailText?.Length ?? 0);
            }
        }

        return sb.ToString();
    }
}
