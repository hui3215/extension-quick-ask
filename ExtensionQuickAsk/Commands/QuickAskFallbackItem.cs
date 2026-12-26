using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ExtensionQuickAsk.Core.Catalog;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Storage;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Pages;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Commands;

internal sealed record QuickAskHotpathSnapshot(
    IReadOnlyList<PromptTemplate> Templates,
    IReadOnlyList<ProviderConfig> EnabledProviders,
    IReadOnlyDictionary<string, ProviderConfig> ProvidersById,
    MemorySummaryCounts MemoryCounts,
    TodoSummaryCounts TodoCounts,
    long LoadedAtTickMs);

/// <summary>
/// Thread-safe, short-TTL stale-while-revalidate memory cache for <see cref="QuickAskFallbackItem"/>
/// hot-path queries. Guarantees zero synchronous SQLite reads during Command Palette typing while
/// supporting active invalidation on write operations.
/// </summary>
internal sealed partial class QuickAskHotpathCache : IDisposable
{
    public const long DefaultCacheTtlMs = 8_000;

    private readonly IChatRepository _repository;
    private readonly IModelCatalogService _modelCatalog;
    private readonly Action<IReadOnlyList<ProviderConfig>>? _onProvidersRefreshed;
    private readonly long _cacheTtlMs;
    private QuickAskHotpathSnapshot _snapshot;
    private int _invalidated;
    private int _refreshInFlight;
    private int _disposed;

    public QuickAskHotpathCache(
        IChatRepository repository,
        IModelCatalogService modelCatalog,
        Action<IReadOnlyList<ProviderConfig>>? onProvidersRefreshed = null,
        long cacheTtlMs = DefaultCacheTtlMs)
    {
        _repository = repository;
        _modelCatalog = modelCatalog;
        _onProvidersRefreshed = onProvidersRefreshed;
        _cacheTtlMs = Math.Max(1_000, cacheTtlMs);
        _snapshot = CreateBuiltInFallbackSnapshot(modelCatalog);
    }

    public event Action? Invalidated;

    public void WarmUpSync()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        try
        {
            RefreshCore();
        }
        catch
        {
            // Keep built-in fallback snapshot if DB warmup fails transiently
        }
    }

    public QuickAskHotpathSnapshot GetSnapshot()
    {
        var current = Volatile.Read(ref _snapshot);
        var now = Environment.TickCount64;
        if (Volatile.Read(ref _invalidated) != 0 ||
            current.LoadedAtTickMs == 0 ||
            now - current.LoadedAtTickMs >= _cacheTtlMs)
        {
            TriggerBackgroundRefresh();
        }

        return current;
    }

    public ProviderConfig ResolveProviderConfig(QuickAskHotpathSnapshot snapshot, string? providerId)
    {
        var key = providerId?.Trim();
        if (!string.IsNullOrWhiteSpace(key) && snapshot.ProvidersById.TryGetValue(key, out var found))
        {
            return found;
        }

        return AiProviderMetadata.CreateDefaultConfig(AiProviderMetadata.ParseProviderId(key), _modelCatalog);
    }

    public void Invalidate(bool refreshInBackground = true)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        Volatile.Write(ref _invalidated, 1);
        Invalidated?.Invoke();
        if (refreshInBackground)
        {
            TriggerBackgroundRefresh();
        }
    }

    public void Dispose()
    {
        Volatile.Write(ref _disposed, 1);
    }

    private void TriggerBackgroundRefresh()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _refreshInFlight, 1, 0) != 0)
        {
            return;
        }

        _ = Task.Run(RefreshWorker);
    }

    private void RefreshWorker()
    {
        try
        {
            while (Volatile.Read(ref _disposed) == 0)
            {
                Interlocked.Exchange(ref _invalidated, 0);
                RefreshCore();
                if (Volatile.Read(ref _invalidated) == 0)
                {
                    break;
                }
            }
        }
        catch
        {
            // Swallow transient/disposal SQLite errors on background refresh
        }
        finally
        {
            Interlocked.Exchange(ref _refreshInFlight, 0);
            if (Volatile.Read(ref _invalidated) != 0 && Volatile.Read(ref _disposed) == 0)
            {
                TriggerBackgroundRefresh();
            }
        }
    }

    private void RefreshCore()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        var templates = _repository.GetAllPromptTemplates();
        var allProviders = _repository.GetAllProviderConfigs();
        var memoryCounts = _repository.GetMemorySummaryCounts();
        var todoCounts = _repository.GetTodoSummaryCounts();

        var enabledProviders = new List<ProviderConfig>(allProviders.Count);
        var byId = new Dictionary<string, ProviderConfig>(allProviders.Count, StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < allProviders.Count; i++)
        {
            var cfg = allProviders[i];
            if (!string.IsNullOrWhiteSpace(cfg.ProviderId))
            {
                byId[cfg.ProviderId.Trim()] = cfg;
            }

            if (cfg.Enabled)
            {
                enabledProviders.Add(cfg);
            }
        }

        var fresh = new QuickAskHotpathSnapshot(
            Templates: templates,
            EnabledProviders: enabledProviders,
            ProvidersById: byId,
            MemoryCounts: memoryCounts,
            TodoCounts: todoCounts,
            LoadedAtTickMs: Environment.TickCount64);

        Volatile.Write(ref _snapshot, fresh);
        _onProvidersRefreshed?.Invoke(allProviders);
    }

    private static QuickAskHotpathSnapshot CreateBuiltInFallbackSnapshot(IModelCatalogService modelCatalog)
    {
        var templates = PromptTemplate.CreateBuiltInDefaults();
        var providers = AiProviderMetadata.AllProviders
            .Select(p => AiProviderMetadata.CreateDefaultConfig(p, modelCatalog))
            .ToList();
        var byId = providers.ToDictionary(p => p.ProviderId, StringComparer.OrdinalIgnoreCase);
        return new QuickAskHotpathSnapshot(
            Templates: templates,
            EnabledProviders: providers,
            ProvidersById: byId,
            MemoryCounts: new MemorySummaryCounts(0, 0, 0),
            TodoCounts: new TodoSummaryCounts(0, 0, 0, 0),
            LoadedAtTickMs: 0);
    }
}

internal sealed partial class QuickAskFallbackItem : FallbackCommandItem, IDisposable
{
    public const string FallbackId = "com.quickask.aichat.fallback.ask";

    private readonly AppServices _services;
    private string _lastQuery = string.Empty;
    private bool _disposed;

    public QuickAskFallbackItem(AppServices services)
        : base(new NoOpCommand { Id = FallbackId }, UiStrings.FallbackDisplayTitle, FallbackId)
    {
        _services = services;
        Title = string.Empty;
        Subtitle = UiStrings.FallbackDefaultSubtitle;
        Icon = IconCatalog.QuickAsk;
        AppLocalization.LanguageChanged += OnLanguageChanged;
        _services.SettingsManager.Changed += OnSettingsChanged;
    }

    public override string DisplayTitle => UiStrings.FallbackDisplayTitle;

    public void InvalidateCache() => _services.InvalidateQuickAskMetadataCache();

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        AppLocalization.LanguageChanged -= OnLanguageChanged;
        _services.SettingsManager.Changed -= OnSettingsChanged;
    }

    private void OnSettingsChanged()
    {
        if (_disposed || string.IsNullOrWhiteSpace(_lastQuery))
        {
            return;
        }

        UpdateQuery(_lastQuery);
    }

    private void OnLanguageChanged(AppLanguage _)
    {
        if (_disposed)
        {
            return;
        }

        OnPropertyChanged(nameof(DisplayTitle));
        if (string.IsNullOrWhiteSpace(_lastQuery))
        {
            Subtitle = UiStrings.FallbackDefaultSubtitle;
        }
        else
        {
            UpdateQuery(_lastQuery);
        }
    }

    public override void UpdateQuery(string query)
    {
        _lastQuery = query ?? string.Empty;
        var trimmed = _lastQuery.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            Title = string.Empty;
            Subtitle = string.Empty;
            Command = new NoOpCommand { Id = FallbackId };
            MoreCommands = [];
            return;
        }

        // Zero synchronous SQLite reads on the hot typing path: served from short-TTL memory cache
        var snapshot = _services.FallbackMetadataCache.GetSnapshot();
        var global = _services.SettingsManager.GetSnapshot();
        var parsed = QuickPromptParser.Parse(trimmed, snapshot.Templates, snapshot.EnabledProviders);

        if (parsed.ActionKind == QuickActionKind.OpenMemories)
        {
            var counts = snapshot.MemoryCounts;
            Title = FallbackPresentationFormatter.FormatActionTitle(
                trimmed,
                QuickActionKind.OpenMemories,
                string.Empty,
                global.FallbackRankingMode);
            Subtitle = UiStrings.TopMemoriesCounts(counts.Total, counts.Enabled, counts.Pinned);
            Icon = IconCatalog.Memory;
            Command = new MemoriesListPage(_services);
            MoreCommands = [];
            return;
        }

        if (parsed.ActionKind == QuickActionKind.Remember)
        {
            var memContent = parsed.CleanPrompt;
            var memTitle = UserMemory.DeriveShortTitle(memContent);
            Title = FallbackPresentationFormatter.FormatActionTitle(
                trimmed,
                QuickActionKind.Remember,
                IconCatalog.FormatShortTitle(memContent, 30),
                global.FallbackRankingMode);
            Subtitle = UiStrings.FallbackSaveMemorySubtitle;
            Icon = IconCatalog.Memory;
            Command = new AnonymousCommand(() =>
            {
                _services.Repository.SaveMemory(new UserMemory
                {
                    Title = memTitle,
                    Content = memContent,
                    Category = MemoryCategories.Fact,
                    IsEnabled = true,
                    IsPinned = false,
                });
                _services.TaskManager.NotifyMemoriesChanged();
            })
            {
                Id = FallbackId,
                Name = UiStrings.FallbackSaveMemoryName,
                Icon = IconCatalog.Memory,
                Result = CommandResult.ShowToast(new ToastArgs
                {
                    Message = UiStrings.FallbackSavedMemoryToast(IconCatalog.FormatShortTitle(memTitle, 18)),
                    Result = CommandResult.Dismiss(),
                }),
            };
            MoreCommands =
            [
                new CommandContextItem(new EditMemoryFormPage(_services, existingMemory: null, initialDraftContent: memContent))
                {
                    Title = UiStrings.FallbackEditMemoryForm,
                    Icon = IconCatalog.Edit,
                    RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
                },
                new CommandContextItem(new MemoriesListPage(_services))
                {
                    Title = UiStrings.FallbackOpenMemoriesShort,
                    Icon = IconCatalog.Memory,
                },
            ];
            return;
        }

        if (parsed.ActionKind == QuickActionKind.OpenTodos)
        {
            var counts = snapshot.TodoCounts;
            Title = FallbackPresentationFormatter.FormatActionTitle(
                trimmed,
                QuickActionKind.OpenTodos,
                string.Empty,
                global.FallbackRankingMode);
            Subtitle = UiStrings.TopTodosCounts(counts.OpenCount, counts.DueTodayCount, counts.OverdueCount);
            Icon = IconCatalog.TodoList;
            Command = new TodoListPage(_services);
            MoreCommands = [];
            return;
        }

        if (parsed.ActionKind == QuickActionKind.AddTodo)
        {
            var parsedTodo = TodoQuickInputParser.Parse(parsed.CleanPrompt);
            var previewParts = new List<string>(3) { TodoMetadata.GetPriorityDisplayName(parsedTodo.Priority) };
            if (!string.IsNullOrWhiteSpace(parsedTodo.Category))
            {
                previewParts.Add($"#{parsedTodo.Category}");
            }

            if (!string.IsNullOrWhiteSpace(parsedTodo.DueDisplayLabel))
            {
                previewParts.Add(parsedTodo.DueDisplayLabel);
            }

            Title = FallbackPresentationFormatter.FormatActionTitle(
                trimmed,
                QuickActionKind.AddTodo,
                IconCatalog.FormatShortTitle(parsedTodo.Title, 30),
                global.FallbackRankingMode);
            Subtitle = UiStrings.FallbackNewTodoSubtitle(string.Join(" · ", previewParts));
            Icon = IconCatalog.TodoList;
            Command = new AnonymousCommand(() =>
            {
                _services.Repository.SaveTodo(parsedTodo.ToTodoItem());
                _services.TaskManager.NotifyTodosChanged();
            })
            {
                Id = FallbackId,
                Name = UiStrings.FallbackNewTodoName,
                Icon = IconCatalog.TodoList,
                Result = CommandResult.ShowToast(new ToastArgs
                {
                    Message = UiStrings.FallbackCreatedTodoToast(IconCatalog.FormatShortTitle(parsedTodo.Title, 18)),
                    Result = CommandResult.Dismiss(),
                }),
            };
            MoreCommands =
            [
                new CommandContextItem(new EditTodoFormPage(_services, existingTodo: null, initialDraft: parsedTodo))
                {
                    Title = UiStrings.FallbackEditTodoForm,
                    Icon = IconCatalog.Edit,
                    RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
                },
                new CommandContextItem(new TodoListPage(_services))
                {
                    Title = UiStrings.FallbackOpenTodosShort,
                    Icon = IconCatalog.TodoList,
                },
            ];
            return;
        }

        var actualPrompt = string.IsNullOrWhiteSpace(parsed.CleanPrompt) && !parsed.ForceAttachClipboard
            ? trimmed
            : parsed.CleanPrompt;

        var providerId = parsed.ProviderIdOverride ?? global.DefaultProviderId;
        var cfg = _services.FallbackMetadataCache.ResolveProviderConfig(snapshot, providerId);
        var model = !string.IsNullOrWhiteSpace(parsed.ModelIdOverride) ? parsed.ModelIdOverride : cfg.DefaultModel;
        var providerShort = cfg.GetShortDisplayTag();

        var webHint = parsed.ForceWebSearch
            ? UiStrings.FallbackWebHint(WebSearchEngineMetadata.GetShortName(global.WebSearchEngine))
            : string.Empty;

        var presentation = FallbackPresentationFormatter.FormatChat(
            rawQuery: trimmed,
            parsed: parsed,
            providerShort: providerShort,
            model: model,
            webHint: webHint,
            rankingMode: global.FallbackRankingMode,
            nonAiBehavior: global.NonAiFallbackBehavior);

        if (presentation.ShouldHide)
        {
            Title = string.Empty;
            Subtitle = string.Empty;
            Command = new NoOpCommand { Id = FallbackId };
            MoreCommands = [];
            return;
        }

        Title = presentation.Title;
        Subtitle = presentation.Subtitle;
        Icon = parsed.ForceWebSearch ? IconCatalog.WebSearch : IconCatalog.GetModelIcon(cfg, model);

        // CreateForDeferredPrompt subscribes to ZERO events until actually opened (GetContent),
        // eliminating per-keystroke event leaks and registering into PageRegistry upon launch.
        // Passing FallbackId keeps Command.Id invariant on older hosts that don't query IFallbackCommandItem2.
        Command = ChatSessionPage.CreateForDeferredPrompt(
            _services,
            new DeferredPromptRequest(
                Prompt: actualPrompt,
                ProviderId: cfg.ProviderId,
                Model: model,
                SystemPrompt: parsed.SystemPromptOverride,
                AttachClipboard: parsed.ForceAttachClipboard,
                ForceWebSearch: parsed.ForceWebSearch),
            initialId: FallbackId);

        var more = new List<IContextItem>();
        if (!parsed.ForceAttachClipboard)
        {
            var clipPage = ChatSessionPage.CreateForDeferredPrompt(
                _services,
                new DeferredPromptRequest(
                    Prompt: actualPrompt,
                    ProviderId: cfg.ProviderId,
                    Model: model,
                    SystemPrompt: parsed.SystemPromptOverride,
                    AttachClipboard: true,
                    ForceWebSearch: parsed.ForceWebSearch));

            more.Add(new CommandContextItem(clipPage)
            {
                Title = UiStrings.FallbackAskWithClipboardTitle,
                Subtitle = UiStrings.FallbackAskWithClipboardSubtitle,
                Icon = IconCatalog.Clipboard,
                RequestedShortcut = KeyboardShortcuts.SecondaryAction,
            });
        }

        more.Add(new CommandContextItem(new SwitchModelPage(_services, sessionId: null))
        {
            Title = UiStrings.TopSwitchDefaultModelTitle,
            Icon = IconCatalog.SwitchModel,
            RequestedShortcut = KeyboardShortcuts.SwitchModel,
        });

        MoreCommands = [.. more];
    }
}
