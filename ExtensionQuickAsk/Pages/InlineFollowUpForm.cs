using System;
using System.Text.Json.Nodes;
using System.Threading;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Rendering;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Utilities;
using ExtensionQuickAsk.Localization;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

/// <summary>
/// Auto-expanding capsule follow-up composer rendered at the bottom of active chat pages:
/// single-line capsule for short prompts, auto-growing multiline input for longer prompts,
/// with bottom-aligned interactive "思考 / Think" toggle and circular ↑ send button.
/// </summary>
internal sealed partial class InlineFollowUpForm : FormContent
{
    private readonly AppServices _services;
    private readonly Func<string?> _sessionIdAccessor;
    private readonly Action<string, bool> _onSubmitPrompt;
    private readonly Lock _stateLock = new();

    private string _draftPrompt = string.Empty;
    private string _lastStateSignature = string.Empty;

    public InlineFollowUpForm(
        AppServices services,
        Func<string?> sessionIdAccessor,
        Action<string, bool> onSubmitPrompt)
    {
        _services = services;
        _sessionIdAccessor = sessionIdAccessor;
        _onSubmitPrompt = onSubmitPrompt;

        SyncSessionState(forceRebuild: true);
    }

    /// <summary>
    /// Refreshes the Adaptive Card template/data in-place ONLY when the session's model,
    /// thinking state, system theme, or UI language changes, avoiding any cursor/draft disruption
    /// during streaming text updates.
    /// </summary>
    public void SyncSessionState(bool forceRebuild = false)
    {
        string? activeSessionId;
        lock (_stateLock)
        {
            var isDark = SystemThemeDetector.IsSystemDarkTheme();
            var isZh = AppLocalization.IsZh;
            var (sessionId, providerId, model, thinking) = ResolveCurrentThinkingState();
            activeSessionId = sessionId;
            var signature = $"{sessionId}|{providerId}|{model}|{thinking.Mode}|{isDark}|{isZh}";

            if (!forceRebuild && string.Equals(_lastStateSignature, signature, StringComparison.Ordinal))
            {
                return;
            }

            _lastStateSignature = signature;
            ApplyCardPayloadLocked(isDark, isZh, thinking.Mode, _draftPrompt);
        }

        if (!string.IsNullOrWhiteSpace(activeSessionId) &&
            string.Equals(_services.TaskManager.CurrentlyViewingSessionId, activeSessionId, StringComparison.Ordinal))
        {
            _services.EnterToSendService.RegisterActiveComposer(activeSessionId, TrySubmitFromEnterKey);
        }
    }

    public void ActivateEnterToSend()
    {
        var sessionId = _sessionIdAccessor();
        if (!string.IsNullOrWhiteSpace(sessionId))
        {
            _services.EnterToSendService.RegisterActiveComposer(sessionId, TrySubmitFromEnterKey);
        }
    }

    public bool TrySubmitFromEnterKey(string prompt, bool inputClearedViaUia)
    {
        var sessionId = _sessionIdAccessor();
        var trimmed = prompt?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(sessionId) || string.IsNullOrWhiteSpace(trimmed))
        {
            return false;
        }

        lock (_stateLock)
        {
            _draftPrompt = string.Empty;
        }

        // Already running on background MTA worker thread (never inside a WinUI routed event).
        // Only swap/reset the Adaptive Card instance if UIA ValuePattern failed to clear the TextBox.
        _onSubmitPrompt(trimmed, !inputClearedViaUia);
        return true;
    }

    public override ICommandResult SubmitForm(string inputs, string data)
    {
        var sessionId = _sessionIdAccessor();
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return CommandResult.KeepOpen();
        }

        var rawPrompt = ExtractPromptInput(inputs);
        var action = ExtractActionName(data);

        if (string.Equals(action, InlineFollowUpCardBuilder.ActionToggleThinking, StringComparison.Ordinal))
        {
            return HandleToggleThinking(sessionId, rawPrompt);
        }

        var trimmedPrompt = rawPrompt.Trim();
        if (string.IsNullOrWhiteSpace(trimmedPrompt))
        {
            return CommandResult.ShowToast(new ToastArgs
            {
                Message = UiStrings.InlineFollowUpEmptyToast,
                Result = CommandResult.KeepOpen(),
            });
        }

        lock (_stateLock)
        {
            _draftPrompt = string.Empty;
        }

        // Pause Enter-to-Send UIA polling immediately and defer the page's single RaiseItemsChanged
        // until after SubmitForm returns CommandResult.KeepOpen(), avoiding WinUI pointer/layout reentrancy.
        _services.EnterToSendService.NotifyPromptSubmitted(sessionId);
        _ = System.Threading.Tasks.Task.Run(async () =>
        {
            await System.Threading.Tasks.Task.Delay(30).ConfigureAwait(false);
            _onSubmitPrompt(trimmedPrompt, true);
        });
        return CommandResult.KeepOpen();
    }

    private CommandResult HandleToggleThinking(string sessionId, string rawPrompt)
    {
        bool isAlwaysOn = false;
        bool shouldPersistToggle = false;
        bool nextUseReasoning = false;

        lock (_stateLock)
        {
            _draftPrompt = rawPrompt;
            var isDark = SystemThemeDetector.IsSystemDarkTheme();
            var isZh = AppLocalization.IsZh;
            var (_, providerId, model, resolution) = ResolveCurrentThinkingState();

            if (!resolution.SupportsReasoning)
            {
                return CommandResult.KeepOpen();
            }

            if (!resolution.CanToggleOff)
            {
                isAlwaysOn = true;
                _lastStateSignature = $"{sessionId}|{providerId}|{model}|{resolution.Mode}|{isDark}|{isZh}";
                ApplyCardPayloadLocked(isDark, isZh, resolution.Mode, _draftPrompt);
            }
            else
            {
                shouldPersistToggle = true;
                nextUseReasoning = !resolution.IsEnabled;
                var nextMode = nextUseReasoning ? SessionThinkingMode.On : SessionThinkingMode.Off;
                // Pre-update signature so the SessionUpdated callback from SetSessionUseReasoning
                // does not needlessly rebuild or clear the user's preserved draft.
                _lastStateSignature = $"{sessionId}|{providerId}|{model}|{nextMode}|{isDark}|{isZh}";
                ApplyCardPayloadLocked(isDark, isZh, nextMode, _draftPrompt);
            }
        }

        if (isAlwaysOn)
        {
            return CommandResult.ShowToast(new ToastArgs
            {
                Message = UiStrings.InlineFollowUpThinkingAlwaysOnToast,
                Result = CommandResult.KeepOpen(),
            });
        }

        if (shouldPersistToggle)
        {
            _services.TaskManager.SetSessionUseReasoning(sessionId, nextUseReasoning);
        }

        return CommandResult.KeepOpen();
    }

    private (string SessionId, string ProviderId, string Model, SessionThinkingResolution Resolution) ResolveCurrentThinkingState()
    {
        var sessionId = _sessionIdAccessor();
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return (string.Empty, string.Empty, string.Empty, new SessionThinkingResolution(
                SessionThinkingMode.Unsupported,
                SupportsReasoning: false,
                CanToggleOff: false,
                IsEnabled: false,
                EffectiveReasoningEffort: null,
                IsExplicitOverride: false));
        }

        var session = _services.Repository.GetSession(sessionId);
        if (session is null)
        {
            return (sessionId, string.Empty, string.Empty, new SessionThinkingResolution(
                SessionThinkingMode.Unsupported,
                SupportsReasoning: false,
                CanToggleOff: false,
                IsEnabled: false,
                EffectiveReasoningEffort: null,
                IsExplicitOverride: false));
        }

        var global = _services.SettingsManager.GetSnapshot();
        var providerCfg = _services.Repository.GetProviderConfig(session.ProviderId);
        var resolvedModel = _services.ModelCatalog.ResolveModel(providerCfg, session.Model, global);
        var resolution = ContextWindowBuilder.ResolveSessionThinking(session, resolvedModel);
        return (session.Id, session.ProviderId, session.Model, resolution);
    }

    private void ApplyCardPayloadLocked(bool isDark, bool isZh, SessionThinkingMode mode, string draftText)
    {
        var payload = InlineFollowUpCardBuilder.Build(new InlineFollowUpCardOptions(
            IsDark: isDark,
            IsZh: isZh,
            ThinkingMode: mode,
            DraftText: draftText,
            Placeholder: UiStrings.InlineFollowUpPlaceholder,
            AssetStore: _services.FollowUpComposerAssets));

        TemplateJson = payload.TemplateJson;
        DataJson = payload.DataJson;
    }

    private static string ExtractPromptInput(string? inputs)
    {
        if (string.IsNullOrWhiteSpace(inputs))
        {
            return string.Empty;
        }

        try
        {
            var obj = JsonNode.Parse(inputs)?.AsObject();
            return obj?["prompt"]?.ToString() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string ExtractActionName(string? data)
    {
        if (string.IsNullOrWhiteSpace(data))
        {
            return InlineFollowUpCardBuilder.ActionSend;
        }

        try
        {
            var obj = JsonNode.Parse(data)?.AsObject();
            var parsed = obj?["action"]?.ToString();
            return string.IsNullOrWhiteSpace(parsed) ? InlineFollowUpCardBuilder.ActionSend : parsed;
        }
        catch
        {
            return InlineFollowUpCardBuilder.ActionSend;
        }
    }
}
