using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Rendering.CodeBlocks;
using ExtensionQuickAsk.Localization;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Settings;

internal sealed class GlobalSettingsManager : JsonSettingsManager
{
    private const string SettingsNamespace = "quickask";

    private readonly Lock _providerChoicesLock = new();
    private readonly ChoiceSetSetting _language;
    private readonly ChoiceSetSetting _defaultProvider;
    private readonly TextSetting _defaultSystemPrompt;
    private readonly TextSetting _temperature;
    private readonly TextSetting _timeoutSeconds;
    private readonly TextSetting _httpProxy;
    private readonly TextSetting _maxContextTurns;
    private readonly TextSetting _maxRenderedTurns;
    private readonly TextSetting _streamThrottleMs;
    private readonly ChoiceSetSetting _notificationMode;
    private readonly ToggleSetting _silentDesktopNotifications;
    private readonly ToggleSetting _hideAfterCopy;
    private readonly ToggleSetting _collapseReasoningWhenDone;
    private readonly ToggleSetting _autoScrollDuringStreaming;
    private readonly ChoiceSetSetting _mermaidRenderMode;
    private readonly ToggleSetting _allowRemoteImageLoading;
    private readonly ToggleSetting _enableLongTermMemory;
    private readonly TextSetting _memoryMaxInjectItems;
    private readonly TextSetting _memoryMaxInjectChars;
    private readonly ToggleSetting _enableTodoReminders;
    private readonly ToggleSetting _enableTodoToolsInChat;
    private readonly ToggleSetting _enableWebSearchToolsInChat;
    private readonly ChoiceSetSetting _webSearchEngine;
    private readonly TextSetting _webSearchMaxResults;
    private readonly ToggleSetting _showEstimatedCostInTokenStats;
    private readonly ToggleSetting _enableAdaptiveProseRendering;
    private readonly ToggleSetting _enableFluentCodeCard;
    private readonly ChoiceSetSetting _codeBlockStyle;
    private readonly ToggleSetting _showCodeLineNumbers;
    private readonly ToggleSetting _enableFluentReasoningPanel;
    private readonly ToggleSetting _enableCitationPills;
    private readonly ToggleSetting _enableNativeMermaidEngine;
    private readonly ToggleSetting _enableMermaidLenientMode;
    private readonly ToggleSetting _enableNativeMathRendering;
    private readonly ToggleSetting _showRenderDebugger;
    private IReadOnlyList<ProviderConfig>? _lastSyncedProviders;

    public GlobalSettingsManager()
    {
        FilePath = Path.Combine(Utilities.BaseSettingsPath("ExtensionQuickAsk"), "settings.json");

        var (persistedLanguage, persistedDefaultProvider, legacyNotificationsDisabled) = PeekPersistedSettings(FilePath);
        AppLocalization.SetPreference(persistedLanguage, notifyListeners: false);

        var initialProviderChoices = BuildBuiltInProviderChoices();
        if (!string.IsNullOrWhiteSpace(persistedDefaultProvider) &&
            !initialProviderChoices.Any(c => string.Equals(c.Value, persistedDefaultProvider, StringComparison.OrdinalIgnoreCase)))
        {
            initialProviderChoices.Add(new ChoiceSetSetting.Choice(
                FormatFallbackProviderLabel(persistedDefaultProvider),
                persistedDefaultProvider));
        }

        _language = new ChoiceSetSetting(
            Namespaced("language"),
            UiStrings.SettingLanguageLabel,
            UiStrings.SettingLanguageDesc,
            BuildLanguageChoices())
        {
            Value = AppLanguageMetadata.ToSettingValue(AppLanguageMetadata.ParsePreference(persistedLanguage)),
        };

        _defaultProvider = new ChoiceSetSetting(
            Namespaced("defaultProvider"),
            UiStrings.SettingDefaultProviderLabel,
            UiStrings.SettingDefaultProviderDesc,
            initialProviderChoices)
        {
            Value = !string.IsNullOrWhiteSpace(persistedDefaultProvider)
                ? persistedDefaultProvider
                : AiProviderMetadata.OpenAiId,
        };

        _defaultSystemPrompt = new TextSetting(
            Namespaced("defaultSystemPrompt"),
            UiStrings.SettingDefaultSystemPromptLabel,
            UiStrings.SettingDefaultSystemPromptDesc,
            GlobalChatSettings.GetDefaultSystemPrompt())
        {
            Multiline = true,
            Placeholder = UiStrings.SettingDefaultSystemPromptPlaceholder,
        };

        _temperature = new TextSetting(
            Namespaced("temperature"),
            UiStrings.SettingTemperatureLabel,
            UiStrings.SettingTemperatureDesc,
            "0.7")
        {
            Placeholder = "0.7",
        };

        _timeoutSeconds = new TextSetting(
            Namespaced("timeoutSeconds"),
            UiStrings.SettingTimeoutLabel,
            UiStrings.SettingTimeoutDesc,
            "120")
        {
            Placeholder = "120",
        };

        _httpProxy = new TextSetting(
            Namespaced("httpProxy"),
            UiStrings.SettingProxyLabel,
            UiStrings.SettingProxyDesc,
            string.Empty)
        {
            Placeholder = "http://127.0.0.1:7890",
        };

        _maxContextTurns = new TextSetting(
            Namespaced("maxContextTurns"),
            UiStrings.SettingMaxContextTurnsLabel,
            UiStrings.SettingMaxContextTurnsDesc,
            "10")
        {
            Placeholder = "10",
        };

        _maxRenderedTurns = new TextSetting(
            Namespaced("maxRenderedTurns"),
            UiStrings.SettingMaxRenderedTurnsLabel,
            UiStrings.SettingMaxRenderedTurnsDesc,
            "8")
        {
            Placeholder = "8",
        };

        _streamThrottleMs = new TextSetting(
            Namespaced("streamThrottleMs"),
            UiStrings.SettingStreamThrottleLabel,
            UiStrings.SettingStreamThrottleDesc,
            "100")
        {
            Placeholder = "100",
        };

        // Single source of truth for desktop notification policy (eliminates conflict with legacy boolean toggle)
        _notificationMode = new ChoiceSetSetting(
            Namespaced("notificationMode"),
            UiStrings.SettingNotifModeLabel,
            UiStrings.SettingNotifModeDesc,
            BuildNotificationModeChoices())
        {
            Value = "all",
        };

        _silentDesktopNotifications = new ToggleSetting(
            Namespaced("silentDesktopNotifications"),
            UiStrings.SettingSilentNotifLabel,
            UiStrings.SettingSilentNotifDesc,
            false);

        _hideAfterCopy = new ToggleSetting(
            Namespaced("hideAfterCopy"),
            UiStrings.SettingHideAfterCopyLabel,
            UiStrings.SettingHideAfterCopyDesc,
            true);

        _collapseReasoningWhenDone = new ToggleSetting(
            Namespaced("collapseReasoningWhenDone"),
            UiStrings.SettingCollapseReasoningLabel,
            UiStrings.SettingCollapseReasoningDesc,
            true);

        _autoScrollDuringStreaming = new ToggleSetting(
            Namespaced("autoScrollDuringStreaming"),
            UiStrings.SettingAutoScrollLabel,
            UiStrings.SettingAutoScrollDesc,
            true);

        _mermaidRenderMode = new ChoiceSetSetting(
            Namespaced("mermaidRenderMode"),
            UiStrings.SettingMermaidModeLabel,
            UiStrings.SettingMermaidModeDesc,
            BuildMermaidModeChoices())
        {
            Value = "localOnly",
        };

        _allowRemoteImageLoading = new ToggleSetting(
            Namespaced("allowRemoteImageLoading"),
            UiStrings.SettingRemoteImagesLabel,
            UiStrings.SettingRemoteImagesDesc,
            true);

        _enableLongTermMemory = new ToggleSetting(
            Namespaced("enableLongTermMemory"),
            UiStrings.SettingMemoryEnableLabel,
            UiStrings.SettingMemoryEnableDesc,
            true);

        _memoryMaxInjectItems = new TextSetting(
            Namespaced("memoryMaxInjectItems"),
            UiStrings.SettingMemoryMaxItemsLabel,
            UiStrings.SettingMemoryMaxItemsDesc,
            "8")
        {
            Placeholder = "8",
        };

        _memoryMaxInjectChars = new TextSetting(
            Namespaced("memoryMaxInjectChars"),
            UiStrings.SettingMemoryMaxCharsLabel,
            UiStrings.SettingMemoryMaxCharsDesc,
            "1200")
        {
            Placeholder = "1200",
        };

        _enableTodoReminders = new ToggleSetting(
            Namespaced("enableTodoReminders"),
            UiStrings.SettingTodoRemindersLabel,
            UiStrings.SettingTodoRemindersDesc,
            true);

        _enableTodoToolsInChat = new ToggleSetting(
            Namespaced("enableTodoToolsInChat"),
            UiStrings.SettingTodoToolsLabel,
            UiStrings.SettingTodoToolsDesc,
            true);

        _enableWebSearchToolsInChat = new ToggleSetting(
            Namespaced("enableWebSearchToolsInChat"),
            UiStrings.SettingWebSearchToolsLabel,
            UiStrings.SettingWebSearchToolsDesc,
            true);

        _webSearchEngine = new ChoiceSetSetting(
            Namespaced("webSearchEngine"),
            UiStrings.SettingWebSearchEngineLabel,
            UiStrings.SettingWebSearchEngineDesc,
            BuildWebSearchEngineChoices())
        {
            Value = WebSearchEngineIds.Auto,
        };

        _webSearchMaxResults = new TextSetting(
            Namespaced("webSearchMaxResults"),
            UiStrings.SettingWebSearchMaxResultsLabel,
            UiStrings.SettingWebSearchMaxResultsDesc,
            "5")
        {
            Placeholder = "5",
        };

        _showEstimatedCostInTokenStats = new ToggleSetting(
            Namespaced("showEstimatedCostInTokenStats"),
            UiStrings.SettingShowEstimatedCostLabel,
            UiStrings.SettingShowEstimatedCostDesc,
            true);

        // Rendering feature toggles (Spec 12.6 — promoted to default enabled in M8)
        _enableAdaptiveProseRendering = new ToggleSetting(
            Namespaced("render.adaptiveProse"),
            UiStrings.SettingRenderAdaptiveProseLabel,
            UiStrings.SettingRenderAdaptiveProseDesc,
            true);

        _enableFluentCodeCard = new ToggleSetting(
            Namespaced("render.fluentCodeCard"),
            UiStrings.SettingRenderFluentCodeCardLabel,
            UiStrings.SettingRenderFluentCodeCardDesc,
            true);

        _codeBlockStyle = new ChoiceSetSetting(
            Namespaced("render.codeBlockStyle"),
            UiStrings.SettingCodeBlockStyleLabel,
            UiStrings.SettingCodeBlockStyleDesc,
            BuildCodeBlockStyleChoices())
        {
            Value = "vitePressMac",
        };

        _showCodeLineNumbers = new ToggleSetting(
            Namespaced("render.showCodeLineNumbers"),
            UiStrings.SettingShowCodeLineNumbersLabel,
            UiStrings.SettingShowCodeLineNumbersDesc,
            true);

        _enableFluentReasoningPanel = new ToggleSetting(
            Namespaced("render.fluentReasoningPanel"),
            UiStrings.SettingRenderFluentReasoningLabel,
            UiStrings.SettingRenderFluentReasoningDesc,
            true);

        _enableCitationPills = new ToggleSetting(
            Namespaced("render.citationPills"),
            UiStrings.SettingRenderCitationPillsLabel,
            UiStrings.SettingRenderCitationPillsDesc,
            true);

        _enableNativeMermaidEngine = new ToggleSetting(
            Namespaced("render.nativeMermaidEngine"),
            UiStrings.SettingRenderNativeMermaidLabel,
            UiStrings.SettingRenderNativeMermaidDesc,
            true);

        _enableMermaidLenientMode = new ToggleSetting(
            Namespaced("render.mermaidLenientMode"),
            UiStrings.SettingRenderMermaidLenientLabel,
            UiStrings.SettingRenderMermaidLenientDesc,
            true);

        _enableNativeMathRendering = new ToggleSetting(
            Namespaced("render.nativeMathRendering"),
            UiStrings.SettingRenderNativeMathLabel,
            UiStrings.SettingRenderNativeMathDesc,
            true);

        // Developer Options (Spec 12.7)
        _showRenderDebugger = new ToggleSetting(
            Namespaced("dev.showRenderDebugger"),
            UiStrings.SettingDevShowRenderDebuggerLabel,
            UiStrings.SettingDevShowRenderDebuggerDesc,
            false);

        Settings.Add(_language);
        Settings.Add(_defaultProvider);
        Settings.Add(_defaultSystemPrompt);
        Settings.Add(_temperature);
        Settings.Add(_timeoutSeconds);
        Settings.Add(_httpProxy);
        Settings.Add(_maxContextTurns);
        Settings.Add(_maxRenderedTurns);
        Settings.Add(_streamThrottleMs);
        Settings.Add(_notificationMode);
        Settings.Add(_silentDesktopNotifications);
        Settings.Add(_hideAfterCopy);
        Settings.Add(_collapseReasoningWhenDone);
        Settings.Add(_autoScrollDuringStreaming);
        Settings.Add(_mermaidRenderMode);
        Settings.Add(_allowRemoteImageLoading);
        Settings.Add(_enableLongTermMemory);
        Settings.Add(_memoryMaxInjectItems);
        Settings.Add(_memoryMaxInjectChars);
        Settings.Add(_enableTodoReminders);
        Settings.Add(_enableTodoToolsInChat);
        Settings.Add(_enableWebSearchToolsInChat);
        Settings.Add(_webSearchEngine);
        Settings.Add(_webSearchMaxResults);
        Settings.Add(_showEstimatedCostInTokenStats);
        Settings.Add(_enableAdaptiveProseRendering);
        Settings.Add(_enableFluentCodeCard);
        Settings.Add(_codeBlockStyle);
        Settings.Add(_showCodeLineNumbers);
        Settings.Add(_enableFluentReasoningPanel);
        Settings.Add(_enableCitationPills);
        Settings.Add(_enableNativeMermaidEngine);
        Settings.Add(_enableMermaidLenientMode);
        Settings.Add(_enableNativeMathRendering);
        Settings.Add(_showRenderDebugger);

        LoadSettings();

        var langChangedAfterLoad = AppLocalization.SetPreference(_language.Value, notifyListeners: false);

        // Migrate legacy boolean disable flag into single-source three-state notification mode
        var migratedLegacyNotification = false;
        if (legacyNotificationsDisabled && !string.Equals(_notificationMode.Value, "muted", StringComparison.OrdinalIgnoreCase))
        {
            _notificationMode.Value = "muted";
            migratedLegacyNotification = true;
        }

        // Preserve any persisted custom default provider if LoadSettings left it empty
        if (string.IsNullOrWhiteSpace(_defaultProvider.Value) && !string.IsNullOrWhiteSpace(persistedDefaultProvider))
        {
            _defaultProvider.Value = persistedDefaultProvider;
        }

        // Keep unmodified built-in default system prompt aligned with active language
        var syncedDefaultPrompt = SyncUnmodifiedDefaultSystemPrompt();

        if (langChangedAfterLoad)
        {
            RefreshLocalizedMetadata();
        }

        if (migratedLegacyNotification || syncedDefaultPrompt)
        {
            SaveSettings();
        }

        Settings.SettingsChanged += (_, _) =>
        {
            var langChanged = AppLocalization.SetPreference(_language.Value, notifyListeners: false);
            if (langChanged)
            {
                RefreshLocalizedMetadata();
            }

            SaveSettings();

            if (langChanged)
            {
                var current = AppLocalization.CurrentLanguage;
                AppLocalization.NotifyLanguageChanged(current);
                LanguageChanged?.Invoke(current);
            }

            Changed?.Invoke();
        };
    }

    public event Action? Changed;

    public event Action<AppLanguage>? LanguageChanged;

    public void ReloadFromDisk(IReadOnlyList<ProviderConfig>? availableProviders = null)
    {
        ResetAllToDefaults();

        if (availableProviders is { Count: > 0 })
        {
            SyncAvailableProviders(availableProviders);
        }

        var (persistedLanguage, persistedDefaultProvider, legacyNotificationsDisabled) = PeekPersistedSettings(FilePath);
        if (!string.IsNullOrWhiteSpace(persistedDefaultProvider))
        {
            lock (_providerChoicesLock)
            {
                if (!_defaultProvider.Choices.Any(c => string.Equals(c.Value, persistedDefaultProvider, StringComparison.OrdinalIgnoreCase)))
                {
                    var updated = new List<ChoiceSetSetting.Choice>(_defaultProvider.Choices)
                    {
                        new(FormatFallbackProviderLabel(persistedDefaultProvider), persistedDefaultProvider),
                    };
                    _defaultProvider.Choices = updated;
                }
            }
        }

        if (File.Exists(FilePath))
        {
            LoadSettings();
        }

        if (legacyNotificationsDisabled && !string.Equals(_notificationMode.Value, "muted", StringComparison.OrdinalIgnoreCase))
        {
            _notificationMode.Value = "muted";
        }

        if (string.IsNullOrWhiteSpace(_defaultProvider.Value) && !string.IsNullOrWhiteSpace(persistedDefaultProvider))
        {
            _defaultProvider.Value = persistedDefaultProvider;
        }

        var langChanged = AppLocalization.SetPreference(_language.Value ?? persistedLanguage, notifyListeners: false);
        RefreshLocalizedMetadata();
        _ = SyncUnmodifiedDefaultSystemPrompt();

        if (availableProviders is { Count: > 0 })
        {
            SyncAvailableProviders(availableProviders);
        }

        if (langChanged)
        {
            var current = AppLocalization.CurrentLanguage;
            AppLocalization.NotifyLanguageChanged(current);
            LanguageChanged?.Invoke(current);
        }

        Changed?.Invoke();
    }

    private void ResetAllToDefaults()
    {
        _language.Value = AppLanguageMetadata.AutoValue;
        _defaultProvider.Value = AiProviderMetadata.OpenAiId;
        _defaultSystemPrompt.Value = GlobalChatSettings.GetDefaultSystemPrompt();
        _temperature.Value = "0.7";
        _timeoutSeconds.Value = "120";
        _httpProxy.Value = string.Empty;
        _maxContextTurns.Value = "10";
        _maxRenderedTurns.Value = "8";
        _streamThrottleMs.Value = "100";
        _notificationMode.Value = "all";
        _silentDesktopNotifications.Value = false;
        _hideAfterCopy.Value = true;
        _collapseReasoningWhenDone.Value = true;
        _autoScrollDuringStreaming.Value = true;
        _mermaidRenderMode.Value = "localOnly";
        _allowRemoteImageLoading.Value = true;
        _enableLongTermMemory.Value = true;
        _memoryMaxInjectItems.Value = "8";
        _memoryMaxInjectChars.Value = "1200";
        _enableTodoReminders.Value = true;
        _enableTodoToolsInChat.Value = true;
        _enableWebSearchToolsInChat.Value = true;
        _webSearchEngine.Value = WebSearchEngineIds.Auto;
        _webSearchMaxResults.Value = "5";
        _showEstimatedCostInTokenStats.Value = true;
        _enableAdaptiveProseRendering.Value = true;
        _enableFluentCodeCard.Value = true;
        _codeBlockStyle.Value = "vitePressMac";
        _showCodeLineNumbers.Value = true;
        _enableFluentReasoningPanel.Value = true;
        _enableCitationPills.Value = true;
        _enableNativeMermaidEngine.Value = true;
        _enableMermaidLenientMode.Value = true;
        _enableNativeMathRendering.Value = true;
        _showRenderDebugger.Value = false;
    }

    public void RefreshLocalizedMetadata()
    {
        _language.Label = UiStrings.SettingLanguageLabel;
        _language.Description = UiStrings.SettingLanguageDesc;
        UpdateChoiceListPreservingValue(_language, BuildLanguageChoices());

        _defaultProvider.Label = UiStrings.SettingDefaultProviderLabel;
        _defaultProvider.Description = UiStrings.SettingDefaultProviderDesc;

        _defaultSystemPrompt.Label = UiStrings.SettingDefaultSystemPromptLabel;
        _defaultSystemPrompt.Description = UiStrings.SettingDefaultSystemPromptDesc;
        _defaultSystemPrompt.Placeholder = UiStrings.SettingDefaultSystemPromptPlaceholder;
        SyncUnmodifiedDefaultSystemPrompt();

        _temperature.Label = UiStrings.SettingTemperatureLabel;
        _temperature.Description = UiStrings.SettingTemperatureDesc;

        _timeoutSeconds.Label = UiStrings.SettingTimeoutLabel;
        _timeoutSeconds.Description = UiStrings.SettingTimeoutDesc;

        _httpProxy.Label = UiStrings.SettingProxyLabel;
        _httpProxy.Description = UiStrings.SettingProxyDesc;

        _maxContextTurns.Label = UiStrings.SettingMaxContextTurnsLabel;
        _maxContextTurns.Description = UiStrings.SettingMaxContextTurnsDesc;

        _maxRenderedTurns.Label = UiStrings.SettingMaxRenderedTurnsLabel;
        _maxRenderedTurns.Description = UiStrings.SettingMaxRenderedTurnsDesc;

        _streamThrottleMs.Label = UiStrings.SettingStreamThrottleLabel;
        _streamThrottleMs.Description = UiStrings.SettingStreamThrottleDesc;

        _notificationMode.Label = UiStrings.SettingNotifModeLabel;
        _notificationMode.Description = UiStrings.SettingNotifModeDesc;
        UpdateChoiceListPreservingValue(_notificationMode, BuildNotificationModeChoices());

        _silentDesktopNotifications.Label = UiStrings.SettingSilentNotifLabel;
        _silentDesktopNotifications.Description = UiStrings.SettingSilentNotifDesc;

        _hideAfterCopy.Label = UiStrings.SettingHideAfterCopyLabel;
        _hideAfterCopy.Description = UiStrings.SettingHideAfterCopyDesc;

        _collapseReasoningWhenDone.Label = UiStrings.SettingCollapseReasoningLabel;
        _collapseReasoningWhenDone.Description = UiStrings.SettingCollapseReasoningDesc;

        _autoScrollDuringStreaming.Label = UiStrings.SettingAutoScrollLabel;
        _autoScrollDuringStreaming.Description = UiStrings.SettingAutoScrollDesc;

        _mermaidRenderMode.Label = UiStrings.SettingMermaidModeLabel;
        _mermaidRenderMode.Description = UiStrings.SettingMermaidModeDesc;
        UpdateChoiceListPreservingValue(_mermaidRenderMode, BuildMermaidModeChoices());

        _allowRemoteImageLoading.Label = UiStrings.SettingRemoteImagesLabel;
        _allowRemoteImageLoading.Description = UiStrings.SettingRemoteImagesDesc;

        _enableLongTermMemory.Label = UiStrings.SettingMemoryEnableLabel;
        _enableLongTermMemory.Description = UiStrings.SettingMemoryEnableDesc;

        _memoryMaxInjectItems.Label = UiStrings.SettingMemoryMaxItemsLabel;
        _memoryMaxInjectItems.Description = UiStrings.SettingMemoryMaxItemsDesc;

        _memoryMaxInjectChars.Label = UiStrings.SettingMemoryMaxCharsLabel;
        _memoryMaxInjectChars.Description = UiStrings.SettingMemoryMaxCharsDesc;

        _enableTodoReminders.Label = UiStrings.SettingTodoRemindersLabel;
        _enableTodoReminders.Description = UiStrings.SettingTodoRemindersDesc;

        _enableTodoToolsInChat.Label = UiStrings.SettingTodoToolsLabel;
        _enableTodoToolsInChat.Description = UiStrings.SettingTodoToolsDesc;

        _enableWebSearchToolsInChat.Label = UiStrings.SettingWebSearchToolsLabel;
        _enableWebSearchToolsInChat.Description = UiStrings.SettingWebSearchToolsDesc;

        _webSearchEngine.Label = UiStrings.SettingWebSearchEngineLabel;
        _webSearchEngine.Description = UiStrings.SettingWebSearchEngineDesc;
        UpdateChoiceListPreservingValue(_webSearchEngine, BuildWebSearchEngineChoices());

        _webSearchMaxResults.Label = UiStrings.SettingWebSearchMaxResultsLabel;
        _webSearchMaxResults.Description = UiStrings.SettingWebSearchMaxResultsDesc;

        _showEstimatedCostInTokenStats.Label = UiStrings.SettingShowEstimatedCostLabel;
        _showEstimatedCostInTokenStats.Description = UiStrings.SettingShowEstimatedCostDesc;

        _enableAdaptiveProseRendering.Label = UiStrings.SettingRenderAdaptiveProseLabel;
        _enableAdaptiveProseRendering.Description = UiStrings.SettingRenderAdaptiveProseDesc;

        _enableFluentCodeCard.Label = UiStrings.SettingRenderFluentCodeCardLabel;
        _enableFluentCodeCard.Description = UiStrings.SettingRenderFluentCodeCardDesc;

        _codeBlockStyle.Label = UiStrings.SettingCodeBlockStyleLabel;
        _codeBlockStyle.Description = UiStrings.SettingCodeBlockStyleDesc;
        UpdateChoiceListPreservingValue(_codeBlockStyle, BuildCodeBlockStyleChoices());

        _showCodeLineNumbers.Label = UiStrings.SettingShowCodeLineNumbersLabel;
        _showCodeLineNumbers.Description = UiStrings.SettingShowCodeLineNumbersDesc;

        _enableFluentReasoningPanel.Label = UiStrings.SettingRenderFluentReasoningLabel;
        _enableFluentReasoningPanel.Description = UiStrings.SettingRenderFluentReasoningDesc;

        _enableCitationPills.Label = UiStrings.SettingRenderCitationPillsLabel;
        _enableCitationPills.Description = UiStrings.SettingRenderCitationPillsDesc;

        _enableNativeMermaidEngine.Label = UiStrings.SettingRenderNativeMermaidLabel;
        _enableNativeMermaidEngine.Description = UiStrings.SettingRenderNativeMermaidDesc;

        _enableMermaidLenientMode.Label = UiStrings.SettingRenderMermaidLenientLabel;
        _enableMermaidLenientMode.Description = UiStrings.SettingRenderMermaidLenientDesc;

        _enableNativeMathRendering.Label = UiStrings.SettingRenderNativeMathLabel;
        _enableNativeMathRendering.Description = UiStrings.SettingRenderNativeMathDesc;

        _showRenderDebugger.Label = UiStrings.SettingDevShowRenderDebuggerLabel;
        _showRenderDebugger.Description = UiStrings.SettingDevShowRenderDebuggerDesc;

        IReadOnlyList<ProviderConfig>? cachedProviders;
        lock (_providerChoicesLock)
        {
            cachedProviders = _lastSyncedProviders;
        }

        if (cachedProviders is { Count: > 0 })
        {
            SyncAvailableProviders(cachedProviders);
        }
        else
        {
            lock (_providerChoicesLock)
            {
                var currentValue = _defaultProvider.Value?.Trim();
                var choices = BuildBuiltInProviderChoices();
                if (!string.IsNullOrWhiteSpace(currentValue) &&
                    !choices.Any(c => string.Equals(c.Value, currentValue, StringComparison.OrdinalIgnoreCase)))
                {
                    choices.Add(new ChoiceSetSetting.Choice(FormatFallbackProviderLabel(currentValue), currentValue));
                }

                UpdateChoiceListPreservingValue(_defaultProvider, choices);
            }
        }
    }

    public void SyncAvailableProviders(IReadOnlyList<ProviderConfig>? providers)
    {
        if (providers is null || providers.Count == 0)
        {
            return;
        }

        lock (_providerChoicesLock)
        {
            _lastSyncedProviders = providers;
            var currentValue = _defaultProvider.Value?.Trim();
            var nextChoices = new List<ChoiceSetSetting.Choice>(providers.Count + 1);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. Built-in providers first in stable canonical order
            foreach (var builtIn in AiProviderMetadata.AllProviders)
            {
                var id = builtIn.ToProviderId();
                var match = providers.FirstOrDefault(p => string.Equals(p.ProviderId, id, StringComparison.OrdinalIgnoreCase));
                var label = !string.IsNullOrWhiteSpace(match?.DisplayName)
                    ? CoreStrings.ResolveLocalizedProviderDisplayName(id, match.DisplayName.Trim())
                    : AiProviderMetadata.GetDefaultDisplayName(builtIn);
                if (seen.Add(id))
                {
                    nextChoices.Add(new ChoiceSetSetting.Choice(label, id));
                }
            }

            // 2. Enabled custom providers
            foreach (var custom in providers
                .Where(static p => p.IsCustom && p.Enabled && !string.IsNullOrWhiteSpace(p.ProviderId))
                .OrderBy(static p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(static p => p.ProviderId, StringComparer.OrdinalIgnoreCase))
            {
                var id = custom.ProviderId.Trim();
                if (!seen.Add(id))
                {
                    continue;
                }

                var label = string.IsNullOrWhiteSpace(custom.DisplayName)
                    ? FormatFallbackProviderLabel(id)
                    : UiStrings.ProviderCustomSuffix(custom.DisplayName.Trim());
                nextChoices.Add(new ChoiceSetSetting.Choice(label, id));
            }

            // 3. Always retain the currently selected provider ID so user selection is never overwritten
            if (!string.IsNullOrWhiteSpace(currentValue) && seen.Add(currentValue))
            {
                var disabledMatch = providers.FirstOrDefault(p => string.Equals(p.ProviderId, currentValue, StringComparison.OrdinalIgnoreCase));
                var label = !string.IsNullOrWhiteSpace(disabledMatch?.DisplayName)
                    ? UiStrings.ProviderSelectedSuffix(disabledMatch.DisplayName.Trim())
                    : FormatFallbackProviderLabel(currentValue);
                nextChoices.Add(new ChoiceSetSetting.Choice(label, currentValue));
            }

            if (!AreChoicesEqual(_defaultProvider.Choices, nextChoices))
            {
                _defaultProvider.Choices = nextChoices;
            }

            if (!string.IsNullOrWhiteSpace(currentValue) &&
                !string.Equals(_defaultProvider.Value, currentValue, StringComparison.Ordinal))
            {
                _defaultProvider.Value = currentValue;
            }
        }
    }

    public void SetDefaultProvider(string providerId, string? displayName = null)
    {
        var normalized = NormalizeProviderId(providerId);
        lock (_providerChoicesLock)
        {
            if (!_defaultProvider.Choices.Any(c => string.Equals(c.Value, normalized, StringComparison.OrdinalIgnoreCase)))
            {
                var updated = new List<ChoiceSetSetting.Choice>(_defaultProvider.Choices)
                {
                    new(
                        string.IsNullOrWhiteSpace(displayName)
                            ? FormatFallbackProviderLabel(normalized)
                            : UiStrings.ProviderCustomSuffix(displayName.Trim()),
                        normalized),
                };
                _defaultProvider.Choices = updated;
            }

            _defaultProvider.Value = normalized;
        }

        SaveSettings();
        Changed?.Invoke();
    }

    public void SetWebSearchEngine(string engineId)
    {
        _webSearchEngine.Value = WebSearchEngineMetadata.NormalizeEngineId(engineId);
        SaveSettings();
        Changed?.Invoke();
    }

    public void SetWebSearchMaxResults(int maxResults)
    {
        _webSearchMaxResults.Value = Math.Clamp(maxResults, 1, 10).ToString(CultureInfo.InvariantCulture);
        SaveSettings();
        Changed?.Invoke();
    }

    public void SetTodoToolsEnabled(bool enabled)
    {
        if (_enableTodoToolsInChat.Value == enabled)
        {
            return;
        }

        _enableTodoToolsInChat.Value = enabled;
        SaveSettings();
        Changed?.Invoke();
    }

    public void SetWebSearchToolsEnabled(bool enabled)
    {
        if (_enableWebSearchToolsInChat.Value == enabled)
        {
            return;
        }

        _enableWebSearchToolsInChat.Value = enabled;
        SaveSettings();
        Changed?.Invoke();
    }

    public GlobalChatSettings GetSnapshot()
    {
        var rawProvider = _defaultProvider.Value;
        var providerId = string.IsNullOrWhiteSpace(rawProvider)
            ? AiProviderMetadata.OpenAiId
            : NormalizeProviderId(rawProvider);

        var temperature = double.TryParse(_temperature.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedTemp)
            ? Math.Clamp(parsedTemp, 0.0, 2.0)
            : GlobalChatSettings.Default.Temperature;

        var timeout = int.TryParse(_timeoutSeconds.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedTimeout)
            ? Math.Clamp(parsedTimeout, 10, 600)
            : GlobalChatSettings.Default.TimeoutSeconds;

        var maxContextTurns = int.TryParse(_maxContextTurns.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedContext)
            ? Math.Clamp(parsedContext, 1, 100)
            : GlobalChatSettings.Default.MaxContextTurns;

        var maxRenderedTurns = int.TryParse(_maxRenderedTurns.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedRendered)
            ? Math.Clamp(parsedRendered, 1, 50)
            : GlobalChatSettings.Default.MaxRenderedTurns;

        var throttleMs = int.TryParse(_streamThrottleMs.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedThrottle)
            ? Math.Clamp(parsedThrottle, 50, 300)
            : GlobalChatSettings.Default.StreamThrottleMs;

        var notifMode = _notificationMode.Value switch
        {
            "errorsOnly" => DesktopNotificationMode.ErrorsOnly,
            "muted" => DesktopNotificationMode.Muted,
            _ => DesktopNotificationMode.All,
        };

        var mermaidMode = _mermaidRenderMode.Value switch
        {
            "off" => MermaidRenderMode.Off,
            "localWithOnlineFallback" => MermaidRenderMode.LocalWithOnlineFallback,
            "onlineOnly" => MermaidRenderMode.OnlineOnly,
            _ => MermaidRenderMode.LocalOnly,
        };

        var memoryMaxItems = int.TryParse(_memoryMaxInjectItems.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedMemItems)
            ? Math.Clamp(parsedMemItems, 1, 30)
            : GlobalChatSettings.Default.MemoryMaxInjectItems;

        var memoryMaxChars = int.TryParse(_memoryMaxInjectChars.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedMemChars)
            ? Math.Clamp(parsedMemChars, 200, 6000)
            : GlobalChatSettings.Default.MemoryMaxInjectChars;

        var webSearchMaxResults = int.TryParse(_webSearchMaxResults.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedWebMax)
            ? Math.Clamp(parsedWebMax, 1, 10)
            : GlobalChatSettings.Default.WebSearchMaxResults;

        var webSearchEngine = WebSearchEngineMetadata.NormalizeEngineId(_webSearchEngine.Value);

        var codeBlockStyle = _codeBlockStyle.Value switch
        {
            "fluent" => CodeBlockStyle.Fluent,
            "legacy" => CodeBlockStyle.Legacy,
            _ => CodeBlockStyle.VitePressMac,
        };

        return new GlobalChatSettings
        {
            Language = AppLanguageMetadata.ParsePreference(_language.Value),
            DefaultProviderId = providerId,
            DefaultSystemPrompt = _defaultSystemPrompt.Value ?? string.Empty,
            Temperature = temperature,
            TimeoutSeconds = timeout,
            HttpProxy = _httpProxy.Value?.Trim() ?? string.Empty,
            MaxContextTurns = maxContextTurns,
            MaxRenderedTurns = maxRenderedTurns,
            StreamThrottleMs = throttleMs,
            EnableDesktopNotifications = notifMode != DesktopNotificationMode.Muted,
            NotificationMode = notifMode,
            SilentDesktopNotifications = _silentDesktopNotifications.Value,
            HideAfterCopy = _hideAfterCopy.Value,
            CollapseReasoningWhenDone = _collapseReasoningWhenDone.Value,
            AutoScrollDuringStreaming = _autoScrollDuringStreaming.Value,
            MermaidRenderMode = mermaidMode,
            AllowRemoteImageLoading = _allowRemoteImageLoading.Value,
            EnableLongTermMemory = _enableLongTermMemory.Value,
            MemoryMaxInjectItems = memoryMaxItems,
            MemoryMaxInjectChars = memoryMaxChars,
            EnableTodoReminders = _enableTodoReminders.Value,
            EnableTodoToolsInChat = _enableTodoToolsInChat.Value,
            EnableWebSearchToolsInChat = _enableWebSearchToolsInChat.Value,
            WebSearchEngine = webSearchEngine,
            WebSearchMaxResults = webSearchMaxResults,
            ShowEstimatedCostInTokenStats = _showEstimatedCostInTokenStats.Value,
            EnableAdaptiveProseRendering = _enableAdaptiveProseRendering.Value,
            EnableFluentCodeCard = _enableFluentCodeCard.Value,
            CodeBlockStyle = codeBlockStyle,
            ShowCodeLineNumbers = _showCodeLineNumbers.Value,
            EnableFluentReasoningPanel = _enableFluentReasoningPanel.Value,
            EnableCitationPills = _enableCitationPills.Value,
            EnableNativeMermaidEngine = _enableNativeMermaidEngine.Value,
            EnableMermaidLenientMode = _enableMermaidLenientMode.Value,
            EnableNativeMathRendering = _enableNativeMathRendering.Value,
            ShowRenderDebugger = _showRenderDebugger.Value,
        };
    }

    private bool SyncUnmodifiedDefaultSystemPrompt()
    {
        if (!GlobalChatSettings.IsBuiltInDefaultSystemPrompt(_defaultSystemPrompt.Value))
        {
            return false;
        }

        var localizedDefault = GlobalChatSettings.GetDefaultSystemPrompt();
        if (string.Equals(_defaultSystemPrompt.Value, localizedDefault, StringComparison.Ordinal))
        {
            return false;
        }

        _defaultSystemPrompt.Value = localizedDefault;
        return true;
    }

    private static void UpdateChoiceListPreservingValue(
        ChoiceSetSetting setting,
        List<ChoiceSetSetting.Choice> nextChoices)
    {
        var currentValue = setting.Value;
        if (!AreChoicesEqual(setting.Choices, nextChoices))
        {
            setting.Choices = nextChoices;
        }

        if (!string.IsNullOrWhiteSpace(currentValue) &&
            !string.Equals(setting.Value, currentValue, StringComparison.Ordinal))
        {
            setting.Value = currentValue;
        }
    }

    private static List<ChoiceSetSetting.Choice> BuildLanguageChoices() =>
    [
        new ChoiceSetSetting.Choice(UiStrings.SettingLanguageAuto, AppLanguageMetadata.AutoValue),
        new ChoiceSetSetting.Choice(UiStrings.SettingLanguageZh, AppLanguageMetadata.ZhCnValue),
        new ChoiceSetSetting.Choice(UiStrings.SettingLanguageEn, AppLanguageMetadata.EnUsValue),
    ];

    private static List<ChoiceSetSetting.Choice> BuildNotificationModeChoices() =>
    [
        new ChoiceSetSetting.Choice(UiStrings.SettingNotifAll, "all"),
        new ChoiceSetSetting.Choice(UiStrings.SettingNotifErrorsOnly, "errorsOnly"),
        new ChoiceSetSetting.Choice(UiStrings.SettingNotifMuted, "muted"),
    ];

    private static List<ChoiceSetSetting.Choice> BuildMermaidModeChoices() =>
    [
        new ChoiceSetSetting.Choice(UiStrings.SettingMermaidLocalOnly, "localOnly"),
        new ChoiceSetSetting.Choice(UiStrings.SettingMermaidLocalFallback, "localWithOnlineFallback"),
        new ChoiceSetSetting.Choice(UiStrings.SettingMermaidOnlineOnly, "onlineOnly"),
        new ChoiceSetSetting.Choice(UiStrings.SettingMermaidOff, "off"),
    ];

    private static List<ChoiceSetSetting.Choice> BuildCodeBlockStyleChoices() =>
    [
        new ChoiceSetSetting.Choice(UiStrings.SettingCodeBlockStyleVitePress, "vitePressMac"),
        new ChoiceSetSetting.Choice(UiStrings.SettingCodeBlockStyleFluent, "fluent"),
        new ChoiceSetSetting.Choice(UiStrings.SettingCodeBlockStyleLegacy, "legacy"),
    ];

    private static List<ChoiceSetSetting.Choice> BuildWebSearchEngineChoices() =>
    [
        new ChoiceSetSetting.Choice(UiStrings.SettingWebSearchEngineChoice(WebSearchEngineIds.Auto), WebSearchEngineIds.Auto),
        new ChoiceSetSetting.Choice(UiStrings.SettingWebSearchEngineChoice(WebSearchEngineIds.Bing), WebSearchEngineIds.Bing),
        new ChoiceSetSetting.Choice(UiStrings.SettingWebSearchEngineChoice(WebSearchEngineIds.DuckDuckGo), WebSearchEngineIds.DuckDuckGo),
        new ChoiceSetSetting.Choice(UiStrings.SettingWebSearchEngineChoice(WebSearchEngineIds.Tavily), WebSearchEngineIds.Tavily),
        new ChoiceSetSetting.Choice(UiStrings.SettingWebSearchEngineChoice(WebSearchEngineIds.Brave), WebSearchEngineIds.Brave),
        new ChoiceSetSetting.Choice(UiStrings.SettingWebSearchEngineChoice(WebSearchEngineIds.Serper), WebSearchEngineIds.Serper),
        new ChoiceSetSetting.Choice(UiStrings.SettingWebSearchEngineChoice(WebSearchEngineIds.Bocha), WebSearchEngineIds.Bocha),
        new ChoiceSetSetting.Choice(UiStrings.SettingWebSearchEngineChoice(WebSearchEngineIds.SearXng), WebSearchEngineIds.SearXng),
    ];

    private static List<ChoiceSetSetting.Choice> BuildBuiltInProviderChoices()
    {
        var choices = new List<ChoiceSetSetting.Choice>(AiProviderMetadata.AllProviders.Count);
        foreach (var builtIn in AiProviderMetadata.AllProviders)
        {
            choices.Add(new ChoiceSetSetting.Choice(
                AiProviderMetadata.GetDefaultDisplayName(builtIn),
                builtIn.ToProviderId()));
        }

        return choices;
    }

    private static string NormalizeProviderId(string providerId)
    {
        var trimmed = providerId.Trim();
        return AiProviderMetadata.IsBuiltInProviderId(trimmed)
            ? trimmed.ToLowerInvariant()
            : trimmed;
    }

    private static string FormatFallbackProviderLabel(string providerId)
    {
        const string customPrefix = "custom.";
        if (providerId.StartsWith(customPrefix, StringComparison.OrdinalIgnoreCase) && providerId.Length > customPrefix.Length)
        {
            return UiStrings.ProviderCustomSuffix(providerId[customPrefix.Length..]);
        }

        return UiStrings.ProviderCustomSuffix(providerId);
    }

    private static bool AreChoicesEqual(
        List<ChoiceSetSetting.Choice>? current,
        List<ChoiceSetSetting.Choice> next)
    {
        if (current is null || current.Count != next.Count)
        {
            return false;
        }

        for (var i = 0; i < current.Count; i++)
        {
            if (!string.Equals(current[i].Title, next[i].Title, StringComparison.Ordinal) ||
                !string.Equals(current[i].Value, next[i].Value, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static (string? Language, string? DefaultProviderId, bool LegacyNotificationsDisabled) PeekPersistedSettings(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return (null, null, false);
        }

        try
        {
            using var fs = File.OpenRead(filePath);
            using var doc = JsonDocument.Parse(fs);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return (null, null, false);
            }

            var language = TryExtractStringSetting(root, Namespaced("language"));
            var defaultProvider = TryExtractStringSetting(root, Namespaced("defaultProvider"));
            var legacyBool = TryExtractBoolSetting(root, Namespaced("enableDesktopNotifications"));
            var notifMode = TryExtractStringSetting(root, Namespaced("notificationMode"));
            var legacyDisabled = legacyBool == false &&
                                 !string.Equals(notifMode, "muted", StringComparison.OrdinalIgnoreCase);

            return (
                string.IsNullOrWhiteSpace(language) ? null : language.Trim(),
                string.IsNullOrWhiteSpace(defaultProvider) ? null : NormalizeProviderId(defaultProvider),
                legacyDisabled);
        }
        catch
        {
            return (null, null, false);
        }
    }

    private static string? TryExtractStringSetting(JsonElement root, string key)
    {
        if (TryLocateSettingElement(root, key, out var el) && el.ValueKind == JsonValueKind.String)
        {
            return el.GetString();
        }

        return null;
    }

    private static bool? TryExtractBoolSetting(JsonElement root, string key)
    {
        if (TryLocateSettingElement(root, key, out var el))
        {
            if (el.ValueKind == JsonValueKind.True)
            {
                return true;
            }

            if (el.ValueKind == JsonValueKind.False)
            {
                return false;
            }
        }

        return null;
    }

    private static bool TryLocateSettingElement(JsonElement root, string key, out JsonElement value)
    {
        // Format 1: Toolkit JsonSettingsManager stores { "properties": { "<key>": { "value": ... } } }
        if (root.TryGetProperty("properties", out var props) &&
            props.ValueKind == JsonValueKind.Object &&
            props.TryGetProperty(key, out var propEntry))
        {
            if (propEntry.ValueKind == JsonValueKind.Object && propEntry.TryGetProperty("value", out value))
            {
                return true;
            }

            value = propEntry;
            return true;
        }

        // Format 2: Flat dictionary { "<key>": ... }
        if (root.TryGetProperty(key, out var flat))
        {
            if (flat.ValueKind == JsonValueKind.Object && flat.TryGetProperty("value", out value))
            {
                return true;
            }

            value = flat;
            return true;
        }

        value = default;
        return false;
    }

    private static string Namespaced(string key) => $"{SettingsNamespace}.{key}";
}
