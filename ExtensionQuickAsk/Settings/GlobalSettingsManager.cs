using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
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

    private static readonly JsonSerializerOptions IndentedJsonOptions = new()
    {
        WriteIndented = true,
    };

    private readonly Lock _providerChoicesLock = new();
    private readonly Lock _hiddenSettingsLock = new();

    // 1. General & Interaction (4)
    private readonly ChoiceSetSetting _language;
    private readonly ChoiceSetSetting _fallbackRankingMode;
    private readonly ToggleSetting _hideAfterCopy;
    private readonly ChoiceSetSetting _notificationMode;

    // 2. Chat & Network (6)
    private readonly ChoiceSetSetting _defaultProvider;
    private readonly TextSetting _defaultSystemPrompt;
    private readonly TextSetting _temperature;
    private readonly TextSetting _timeoutSeconds;
    private readonly TextSetting _maxContextTurns;
    private readonly TextSetting _httpProxy;

    // 3. Experience, Appearance & Privacy (7)
    private readonly ToggleSetting _collapseReasoningWhenDone;
    private readonly ChoiceSetSetting _codeBlockStyle;
    private readonly ToggleSetting _showCodeLineNumbers;
    private readonly ToggleSetting _enableLongTermMemory;
    private readonly ToggleSetting _enableTodoReminders;
    private readonly ToggleSetting _allowRemoteImageLoading;
    private readonly ChoiceSetSetting _mermaidRenderMode;

    // Managed exclusively in dedicated in-extension pages (ToolsListPage / WebSearchConfigListPage),
    // persisted in the same settings.json without cluttering the main Command Palette Settings form.
    private bool _enableTodoToolsInChat = GlobalChatSettings.Default.EnableTodoToolsInChat;
    private bool _enableWebSearchToolsInChat = GlobalChatSettings.Default.EnableWebSearchToolsInChat;
    private string _webSearchEngine = GlobalChatSettings.Default.WebSearchEngine;
    private int _webSearchMaxResults = GlobalChatSettings.Default.WebSearchMaxResults;

    private IReadOnlyList<ProviderConfig>? _lastSyncedProviders;

    public GlobalSettingsManager()
    {
        FilePath = Path.Combine(Utilities.BaseSettingsPath("ExtensionQuickAsk"), "settings.json");

        var peek = PeekPersistedSettings(FilePath);
        AppLocalization.SetPreference(peek.Language, notifyListeners: false);

        var initialProviderChoices = BuildBuiltInProviderChoices();
        if (!string.IsNullOrWhiteSpace(peek.DefaultProviderId) &&
            !initialProviderChoices.Any(c => string.Equals(c.Value, peek.DefaultProviderId, StringComparison.OrdinalIgnoreCase)))
        {
            initialProviderChoices.Add(new ChoiceSetSetting.Choice(
                FormatFallbackProviderLabel(peek.DefaultProviderId),
                peek.DefaultProviderId));
        }

        // --- 1. General & Interaction ---
        _language = new ChoiceSetSetting(
            Namespaced("language"),
            UiStrings.SettingLanguageLabel,
            UiStrings.SettingLanguageDesc,
            BuildLanguageChoices())
        {
            Value = AppLanguageMetadata.ToSettingValue(AppLanguageMetadata.ParsePreference(peek.Language)),
        };

        _fallbackRankingMode = new ChoiceSetSetting(
            Namespaced("fallbackRankingMode"),
            UiStrings.SettingFallbackRankingModeLabel,
            UiStrings.SettingFallbackRankingModeDesc,
            BuildFallbackRankingModeChoices())
        {
            Value = "smart",
        };

        _hideAfterCopy = new ToggleSetting(
            Namespaced("hideAfterCopy"),
            UiStrings.SettingHideAfterCopyLabel,
            UiStrings.SettingHideAfterCopyDesc,
            true);

        _notificationMode = new ChoiceSetSetting(
            Namespaced("notificationMode"),
            UiStrings.SettingNotifModeLabel,
            UiStrings.SettingNotifModeDesc,
            BuildNotificationModeChoices())
        {
            Value = "all",
        };

        // --- 2. Chat & Network ---
        _defaultProvider = new ChoiceSetSetting(
            Namespaced("defaultProvider"),
            UiStrings.SettingDefaultProviderLabel,
            UiStrings.SettingDefaultProviderDesc,
            initialProviderChoices)
        {
            Value = !string.IsNullOrWhiteSpace(peek.DefaultProviderId)
                ? peek.DefaultProviderId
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

        _maxContextTurns = new TextSetting(
            Namespaced("maxContextTurns"),
            UiStrings.SettingMaxContextTurnsLabel,
            UiStrings.SettingMaxContextTurnsDesc,
            "10")
        {
            Placeholder = "10",
        };

        _httpProxy = new TextSetting(
            Namespaced("httpProxy"),
            UiStrings.SettingProxyLabel,
            UiStrings.SettingProxyDesc,
            string.Empty)
        {
            Placeholder = "http://127.0.0.1:7890",
        };

        // --- 3. Experience, Appearance & Privacy ---
        _collapseReasoningWhenDone = new ToggleSetting(
            Namespaced("collapseReasoningWhenDone"),
            UiStrings.SettingCollapseReasoningLabel,
            UiStrings.SettingCollapseReasoningDesc,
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

        _enableLongTermMemory = new ToggleSetting(
            Namespaced("enableLongTermMemory"),
            UiStrings.SettingMemoryEnableLabel,
            UiStrings.SettingMemoryEnableDesc,
            true);

        _enableTodoReminders = new ToggleSetting(
            Namespaced("enableTodoReminders"),
            UiStrings.SettingTodoRemindersLabel,
            UiStrings.SettingTodoRemindersDesc,
            true);

        _allowRemoteImageLoading = new ToggleSetting(
            Namespaced("allowRemoteImageLoading"),
            UiStrings.SettingRemoteImagesLabel,
            UiStrings.SettingRemoteImagesDesc,
            true);

        _mermaidRenderMode = new ChoiceSetSetting(
            Namespaced("mermaidRenderMode"),
            UiStrings.SettingMermaidModeLabel,
            UiStrings.SettingMermaidModeDesc,
            BuildMermaidModeChoices())
        {
            Value = "localOnly",
        };

        // Ordered cleanly for the Command Palette Settings page
        Settings.Add(_language);
        Settings.Add(_fallbackRankingMode);
        Settings.Add(_hideAfterCopy);
        Settings.Add(_notificationMode);

        Settings.Add(_defaultProvider);
        Settings.Add(_defaultSystemPrompt);
        Settings.Add(_temperature);
        Settings.Add(_timeoutSeconds);
        Settings.Add(_maxContextTurns);
        Settings.Add(_httpProxy);

        Settings.Add(_collapseReasoningWhenDone);
        Settings.Add(_codeBlockStyle);
        Settings.Add(_showCodeLineNumbers);
        Settings.Add(_enableLongTermMemory);
        Settings.Add(_enableTodoReminders);
        Settings.Add(_allowRemoteImageLoading);
        Settings.Add(_mermaidRenderMode);

        LoadSettings();

        var langChangedAfterLoad = AppLocalization.SetPreference(_language.Value, notifyListeners: false);
        var migrated = ApplyLegacyMigrations(peek);

        // Preserve any persisted custom default provider if LoadSettings left it empty
        if (string.IsNullOrWhiteSpace(_defaultProvider.Value) && !string.IsNullOrWhiteSpace(peek.DefaultProviderId))
        {
            _defaultProvider.Value = peek.DefaultProviderId;
        }

        // Keep unmodified built-in default system prompt aligned with active language
        var syncedDefaultPrompt = SyncUnmodifiedDefaultSystemPrompt();

        if (langChangedAfterLoad)
        {
            RefreshLocalizedMetadata();
        }

        if (migrated || syncedDefaultPrompt)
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

    public override void LoadSettings()
    {
        base.LoadSettings();
        LoadHiddenSettingsFromFile();
    }

    public override void SaveSettings()
    {
        base.SaveSettings();
        PersistHiddenSettingsToFile();
    }

    public void ReloadFromDisk(IReadOnlyList<ProviderConfig>? availableProviders = null)
    {
        ResetAllToDefaults();

        if (availableProviders is { Count: > 0 })
        {
            SyncAvailableProviders(availableProviders);
        }

        var peek = PeekPersistedSettings(FilePath);
        if (!string.IsNullOrWhiteSpace(peek.DefaultProviderId))
        {
            lock (_providerChoicesLock)
            {
                if (!_defaultProvider.Choices.Any(c => string.Equals(c.Value, peek.DefaultProviderId, StringComparison.OrdinalIgnoreCase)))
                {
                    var updated = new List<ChoiceSetSetting.Choice>(_defaultProvider.Choices)
                    {
                        new(FormatFallbackProviderLabel(peek.DefaultProviderId), peek.DefaultProviderId),
                    };
                    _defaultProvider.Choices = updated;
                }
            }
        }

        if (File.Exists(FilePath))
        {
            LoadSettings();
        }

        _ = ApplyLegacyMigrations(peek);

        if (string.IsNullOrWhiteSpace(_defaultProvider.Value) && !string.IsNullOrWhiteSpace(peek.DefaultProviderId))
        {
            _defaultProvider.Value = peek.DefaultProviderId;
        }

        var langChanged = AppLocalization.SetPreference(_language.Value ?? peek.Language, notifyListeners: false);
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
        _fallbackRankingMode.Value = "smart";
        _hideAfterCopy.Value = true;
        _notificationMode.Value = "all";

        _defaultProvider.Value = AiProviderMetadata.OpenAiId;
        _defaultSystemPrompt.Value = GlobalChatSettings.GetDefaultSystemPrompt();
        _temperature.Value = "0.7";
        _timeoutSeconds.Value = "120";
        _maxContextTurns.Value = "10";
        _httpProxy.Value = string.Empty;

        _collapseReasoningWhenDone.Value = true;
        _codeBlockStyle.Value = "vitePressMac";
        _showCodeLineNumbers.Value = true;
        _enableLongTermMemory.Value = true;
        _enableTodoReminders.Value = true;
        _allowRemoteImageLoading.Value = true;
        _mermaidRenderMode.Value = "localOnly";

        lock (_hiddenSettingsLock)
        {
            _enableTodoToolsInChat = GlobalChatSettings.Default.EnableTodoToolsInChat;
            _enableWebSearchToolsInChat = GlobalChatSettings.Default.EnableWebSearchToolsInChat;
            _webSearchEngine = GlobalChatSettings.Default.WebSearchEngine;
            _webSearchMaxResults = GlobalChatSettings.Default.WebSearchMaxResults;
        }
    }

    public void RefreshLocalizedMetadata()
    {
        _language.Label = UiStrings.SettingLanguageLabel;
        _language.Description = UiStrings.SettingLanguageDesc;
        UpdateChoiceListPreservingValue(_language, BuildLanguageChoices());

        _fallbackRankingMode.Label = UiStrings.SettingFallbackRankingModeLabel;
        _fallbackRankingMode.Description = UiStrings.SettingFallbackRankingModeDesc;
        UpdateChoiceListPreservingValue(_fallbackRankingMode, BuildFallbackRankingModeChoices());

        _hideAfterCopy.Label = UiStrings.SettingHideAfterCopyLabel;
        _hideAfterCopy.Description = UiStrings.SettingHideAfterCopyDesc;

        _notificationMode.Label = UiStrings.SettingNotifModeLabel;
        _notificationMode.Description = UiStrings.SettingNotifModeDesc;
        UpdateChoiceListPreservingValue(_notificationMode, BuildNotificationModeChoices());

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

        _maxContextTurns.Label = UiStrings.SettingMaxContextTurnsLabel;
        _maxContextTurns.Description = UiStrings.SettingMaxContextTurnsDesc;

        _httpProxy.Label = UiStrings.SettingProxyLabel;
        _httpProxy.Description = UiStrings.SettingProxyDesc;

        _collapseReasoningWhenDone.Label = UiStrings.SettingCollapseReasoningLabel;
        _collapseReasoningWhenDone.Description = UiStrings.SettingCollapseReasoningDesc;

        _codeBlockStyle.Label = UiStrings.SettingCodeBlockStyleLabel;
        _codeBlockStyle.Description = UiStrings.SettingCodeBlockStyleDesc;
        UpdateChoiceListPreservingValue(_codeBlockStyle, BuildCodeBlockStyleChoices());

        _showCodeLineNumbers.Label = UiStrings.SettingShowCodeLineNumbersLabel;
        _showCodeLineNumbers.Description = UiStrings.SettingShowCodeLineNumbersDesc;

        _enableLongTermMemory.Label = UiStrings.SettingMemoryEnableLabel;
        _enableLongTermMemory.Description = UiStrings.SettingMemoryEnableDesc;

        _enableTodoReminders.Label = UiStrings.SettingTodoRemindersLabel;
        _enableTodoReminders.Description = UiStrings.SettingTodoRemindersDesc;

        _allowRemoteImageLoading.Label = UiStrings.SettingRemoteImagesLabel;
        _allowRemoteImageLoading.Description = UiStrings.SettingRemoteImagesDesc;

        _mermaidRenderMode.Label = UiStrings.SettingMermaidModeLabel;
        _mermaidRenderMode.Description = UiStrings.SettingMermaidModeDesc;
        UpdateChoiceListPreservingValue(_mermaidRenderMode, BuildMermaidModeChoices());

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
        var normalized = WebSearchEngineMetadata.NormalizeEngineId(engineId);
        lock (_hiddenSettingsLock)
        {
            _webSearchEngine = normalized;
        }

        SaveSettings();
        Changed?.Invoke();
    }

    public void SetWebSearchMaxResults(int maxResults)
    {
        var clamped = Math.Clamp(maxResults, 1, 10);
        lock (_hiddenSettingsLock)
        {
            _webSearchMaxResults = clamped;
        }

        SaveSettings();
        Changed?.Invoke();
    }

    public void SetTodoToolsEnabled(bool enabled)
    {
        lock (_hiddenSettingsLock)
        {
            if (_enableTodoToolsInChat == enabled)
            {
                return;
            }

            _enableTodoToolsInChat = enabled;
        }

        SaveSettings();
        Changed?.Invoke();
    }

    public void SetWebSearchToolsEnabled(bool enabled)
    {
        lock (_hiddenSettingsLock)
        {
            if (_enableWebSearchToolsInChat == enabled)
            {
                return;
            }

            _enableWebSearchToolsInChat = enabled;
        }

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

        var (notifMode, silentNotifications) = _notificationMode.Value switch
        {
            "allSilent" => (DesktopNotificationMode.All, true),
            "errorsOnly" => (DesktopNotificationMode.ErrorsOnly, false),
            "muted" => (DesktopNotificationMode.Muted, false),
            _ => (DesktopNotificationMode.All, false),
        };

        var mermaidMode = _mermaidRenderMode.Value switch
        {
            "off" => MermaidRenderMode.Off,
            "localWithOnlineFallback" => MermaidRenderMode.LocalWithOnlineFallback,
            "onlineOnly" => MermaidRenderMode.OnlineOnly,
            _ => MermaidRenderMode.LocalOnly,
        };

        var codeBlockStyle = _codeBlockStyle.Value switch
        {
            "fluent" => CodeBlockStyle.Fluent,
            _ => CodeBlockStyle.VitePressMac,
        };

        var (fallbackRankingMode, nonAiFallbackBehavior) = _fallbackRankingMode.Value switch
        {
            "smartHide" => (FallbackRankingMode.Smart, NonAiFallbackBehavior.Hide),
            "alwaysTop" => (FallbackRankingMode.AlwaysPrioritize, NonAiFallbackBehavior.DemoteToBottom),
            "classic" => (FallbackRankingMode.Classic, NonAiFallbackBehavior.DemoteToBottom),
            _ => (FallbackRankingMode.Smart, NonAiFallbackBehavior.DemoteToBottom),
        };

        bool enableTodoTools;
        bool enableWebSearchTools;
        string webSearchEngine;
        int webSearchMaxResults;
        lock (_hiddenSettingsLock)
        {
            enableTodoTools = _enableTodoToolsInChat;
            enableWebSearchTools = _enableWebSearchToolsInChat;
            webSearchEngine = _webSearchEngine;
            webSearchMaxResults = _webSearchMaxResults;
        }

        return new GlobalChatSettings
        {
            Language = AppLanguageMetadata.ParsePreference(_language.Value),
            DefaultProviderId = providerId,
            DefaultSystemPrompt = _defaultSystemPrompt.Value ?? string.Empty,
            Temperature = temperature,
            TimeoutSeconds = timeout,
            HttpProxy = _httpProxy.Value?.Trim() ?? string.Empty,
            MaxContextTurns = maxContextTurns,
            MaxRenderedTurns = GlobalChatSettings.Default.MaxRenderedTurns,
            StreamThrottleMs = GlobalChatSettings.Default.StreamThrottleMs,
            EnableDesktopNotifications = notifMode != DesktopNotificationMode.Muted,
            NotificationMode = notifMode,
            SilentDesktopNotifications = silentNotifications,
            HideAfterCopy = _hideAfterCopy.Value,
            CollapseReasoningWhenDone = _collapseReasoningWhenDone.Value,
            MermaidRenderMode = mermaidMode,
            AllowRemoteImageLoading = _allowRemoteImageLoading.Value,
            EnableLongTermMemory = _enableLongTermMemory.Value,
            MemoryMaxInjectItems = GlobalChatSettings.Default.MemoryMaxInjectItems,
            MemoryMaxInjectChars = GlobalChatSettings.Default.MemoryMaxInjectChars,
            EnableTodoReminders = _enableTodoReminders.Value,
            EnableTodoToolsInChat = enableTodoTools,
            EnableWebSearchToolsInChat = enableWebSearchTools,
            WebSearchEngine = webSearchEngine,
            WebSearchMaxResults = webSearchMaxResults,
            ShowEstimatedCostInTokenStats = GlobalChatSettings.Default.ShowEstimatedCostInTokenStats,
            FallbackRankingMode = fallbackRankingMode,
            NonAiFallbackBehavior = nonAiFallbackBehavior,
            EnableAdaptiveProseRendering = true,
            EnableFluentCodeCard = true,
            CodeBlockStyle = codeBlockStyle,
            ShowCodeLineNumbers = _showCodeLineNumbers.Value,
            EnableFluentReasoningPanel = true,
            EnableCitationPills = true,
            EnableNativeMermaidEngine = true,
            EnableMermaidLenientMode = true,
            EnableNativeMathRendering = true,
            ShowRenderDebugger = false,
        };
    }

    private bool ApplyLegacyMigrations(PersistedSettingsPeek peek)
    {
        var migrated = false;

        // Legacy boolean disable flag -> unified notificationMode
        if (peek.LegacyNotificationsDisabled &&
            !string.Equals(_notificationMode.Value, "muted", StringComparison.OrdinalIgnoreCase))
        {
            _notificationMode.Value = "muted";
            migrated = true;
        }
        else if (peek.LegacySilentNotifications &&
                 string.Equals(_notificationMode.Value, "all", StringComparison.OrdinalIgnoreCase))
        {
            _notificationMode.Value = "allSilent";
            migrated = true;
        }

        // Legacy separate nonAiFallbackBehavior="hide" -> unified fallbackRankingMode="smartHide"
        if (peek.LegacyHideNonAiFallback &&
            string.Equals(_fallbackRankingMode.Value, "smart", StringComparison.OrdinalIgnoreCase))
        {
            _fallbackRankingMode.Value = "smartHide";
            migrated = true;
        }

        // Retired "legacy" code block style choice -> default VitePress Mac
        if (string.Equals(_codeBlockStyle.Value, "legacy", StringComparison.OrdinalIgnoreCase))
        {
            _codeBlockStyle.Value = "vitePressMac";
            migrated = true;
        }

        return migrated;
    }

    private void LoadHiddenSettingsFromFile()
    {
        if (string.IsNullOrWhiteSpace(FilePath) || !File.Exists(FilePath))
        {
            return;
        }

        try
        {
            using var fs = File.OpenRead(FilePath);
            using var doc = JsonDocument.Parse(fs);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            var todoTools = TryExtractBoolSetting(root, Namespaced("enableTodoToolsInChat"));
            var webTools = TryExtractBoolSetting(root, Namespaced("enableWebSearchToolsInChat"));
            var webEngine = TryExtractStringSetting(root, Namespaced("webSearchEngine"));
            var webMaxRaw = TryExtractStringSetting(root, Namespaced("webSearchMaxResults"));
            var webMax = int.TryParse(webMaxRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedWebMax)
                ? Math.Clamp(parsedWebMax, 1, 10)
                : (int?)null;

            lock (_hiddenSettingsLock)
            {
                if (todoTools.HasValue)
                {
                    _enableTodoToolsInChat = todoTools.Value;
                }

                if (webTools.HasValue)
                {
                    _enableWebSearchToolsInChat = webTools.Value;
                }

                if (!string.IsNullOrWhiteSpace(webEngine))
                {
                    _webSearchEngine = WebSearchEngineMetadata.NormalizeEngineId(webEngine);
                }

                if (webMax.HasValue)
                {
                    _webSearchMaxResults = webMax.Value;
                }
            }
        }
        catch
        {
            // Keep defaults if settings.json is momentarily unreadable
        }
    }

    private void PersistHiddenSettingsToFile()
    {
        if (string.IsNullOrWhiteSpace(FilePath))
        {
            return;
        }

        bool enableTodoTools;
        bool enableWebSearchTools;
        string webSearchEngine;
        int webSearchMaxResults;
        lock (_hiddenSettingsLock)
        {
            enableTodoTools = _enableTodoToolsInChat;
            enableWebSearchTools = _enableWebSearchToolsInChat;
            webSearchEngine = _webSearchEngine;
            webSearchMaxResults = _webSearchMaxResults;
        }

        try
        {
            var raw = File.Exists(FilePath) ? File.ReadAllText(FilePath) : "{}";
            var root = JsonNode.Parse(raw) as JsonObject ?? [];

            root[Namespaced("enableTodoToolsInChat")] = enableTodoTools ? "true" : "false";
            root[Namespaced("enableWebSearchToolsInChat")] = enableWebSearchTools ? "true" : "false";
            root[Namespaced("webSearchEngine")] = webSearchEngine;
            root[Namespaced("webSearchMaxResults")] = webSearchMaxResults.ToString(CultureInfo.InvariantCulture);

            // Clear superseded legacy flags so future loads don't re-trigger old migrations
            root.Remove(Namespaced("silentDesktopNotifications"));
            root.Remove(Namespaced("nonAiFallbackBehavior"));

            File.WriteAllText(FilePath, root.ToJsonString(IndentedJsonOptions));
        }
        catch
        {
            // Non-fatal if disk write fails transiently
        }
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

    private static List<ChoiceSetSetting.Choice> BuildFallbackRankingModeChoices() =>
    [
        new ChoiceSetSetting.Choice(UiStrings.SettingFallbackRankingSmart, "smart"),
        new ChoiceSetSetting.Choice(UiStrings.SettingFallbackRankingSmartHide, "smartHide"),
        new ChoiceSetSetting.Choice(UiStrings.SettingFallbackRankingAlwaysTop, "alwaysTop"),
        new ChoiceSetSetting.Choice(UiStrings.SettingFallbackRankingClassic, "classic"),
    ];

    private static List<ChoiceSetSetting.Choice> BuildNotificationModeChoices() =>
    [
        new ChoiceSetSetting.Choice(UiStrings.SettingNotifAll, "all"),
        new ChoiceSetSetting.Choice(UiStrings.SettingNotifAllSilent, "allSilent"),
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

    private readonly record struct PersistedSettingsPeek(
        string? Language,
        string? DefaultProviderId,
        bool LegacyNotificationsDisabled,
        bool LegacySilentNotifications,
        bool LegacyHideNonAiFallback);

    private static PersistedSettingsPeek PeekPersistedSettings(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return default;
        }

        try
        {
            using var fs = File.OpenRead(filePath);
            using var doc = JsonDocument.Parse(fs);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return default;
            }

            var language = TryExtractStringSetting(root, Namespaced("language"));
            var defaultProvider = TryExtractStringSetting(root, Namespaced("defaultProvider"));
            var legacyBool = TryExtractBoolSetting(root, Namespaced("enableDesktopNotifications"));
            var notifMode = TryExtractStringSetting(root, Namespaced("notificationMode"));
            var legacyDisabled = legacyBool == false &&
                                 !string.Equals(notifMode, "muted", StringComparison.OrdinalIgnoreCase);
            var legacySilent = TryExtractBoolSetting(root, Namespaced("silentDesktopNotifications")) == true;
            var legacyNonAiBehavior = TryExtractStringSetting(root, Namespaced("nonAiFallbackBehavior"));
            var legacyHideNonAi = string.Equals(legacyNonAiBehavior, "hide", StringComparison.OrdinalIgnoreCase);

            return new PersistedSettingsPeek(
                Language: string.IsNullOrWhiteSpace(language) ? null : language.Trim(),
                DefaultProviderId: string.IsNullOrWhiteSpace(defaultProvider) ? null : NormalizeProviderId(defaultProvider),
                LegacyNotificationsDisabled: legacyDisabled,
                LegacySilentNotifications: legacySilent,
                LegacyHideNonAiFallback: legacyHideNonAi);
        }
        catch
        {
            return default;
        }
    }

    private static string? TryExtractStringSetting(JsonElement root, string key)
    {
        if (TryLocateSettingElement(root, key, out var el))
        {
            return el.ValueKind switch
            {
                JsonValueKind.String => el.GetString(),
                JsonValueKind.Number => el.GetRawText(),
                _ => null,
            };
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

            if (el.ValueKind == JsonValueKind.String)
            {
                var text = el.GetString();
                if (string.Equals(text, "true", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                if (string.Equals(text, "false", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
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
