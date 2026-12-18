using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ExtensionQuickAsk.Core.Catalog;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Storage;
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

internal sealed partial class QuickAskFallbackItem : FallbackCommandItem
{
    private readonly AppServices _services;

    public QuickAskFallbackItem(AppServices services)
        : base("向 AI 快速提问", "com.quickask.aichat.fallback.ask")
    {
        _services = services;
        Title = string.Empty;
        Subtitle = "输入任意问题一键发起 AI 对话";
        Icon = IconCatalog.QuickAsk;
    }

    public void InvalidateCache() => _services.InvalidateQuickAskMetadataCache();

    public override void UpdateQuery(string query)
    {
        var trimmed = query?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            Title = string.Empty;
            Subtitle = string.Empty;
            Command = new NoOpCommand();
            MoreCommands = [];
            return;
        }

        // Zero synchronous SQLite reads on the hot typing path: served from short-TTL memory cache
        var snapshot = _services.FallbackMetadataCache.GetSnapshot();
        var parsed = QuickPromptParser.Parse(trimmed, snapshot.Templates, snapshot.EnabledProviders);

        if (parsed.ActionKind == QuickActionKind.OpenMemories)
        {
            var counts = snapshot.MemoryCounts;
            Title = "打开 AI 长期记忆库 · Memory";
            Subtitle = $"共 {counts.Total} 条记忆 · {counts.Enabled} 条已启用 · {counts.Pinned} 条常驻";
            Icon = IconCatalog.Memory;
            Command = new MemoriesListPage(_services);
            MoreCommands = [];
            return;
        }

        if (parsed.ActionKind == QuickActionKind.Remember)
        {
            var memContent = parsed.CleanPrompt;
            var memTitle = UserMemory.DeriveShortTitle(memContent);
            Title = $"记入长期记忆：{IconCatalog.FormatShortTitle(memContent, 30)}";
            Subtitle = "Enter 零延迟本地落库（不耗 Token） · Ctrl+L 编辑分类与常驻置顶";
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
                Name = "记入长期记忆",
                Icon = IconCatalog.Memory,
                Result = CommandResult.ShowToast(new ToastArgs
                {
                    Message = $"已记入长期记忆「{IconCatalog.FormatShortTitle(memTitle, 18)}」",
                    Result = CommandResult.Dismiss(),
                }),
            };
            MoreCommands =
            [
                new CommandContextItem(new EditMemoryFormPage(_services, existingMemory: null, initialDraftContent: memContent))
                {
                    Title = "在表单中完善分类、关键词与置顶",
                    Icon = IconCatalog.Edit,
                    RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
                },
                new CommandContextItem(new MemoriesListPage(_services))
                {
                    Title = "打开 AI 长期记忆库",
                    Icon = IconCatalog.Memory,
                },
            ];
            return;
        }

        if (parsed.ActionKind == QuickActionKind.OpenTodos)
        {
            var counts = snapshot.TodoCounts;
            Title = "打开 AI 待办清单 · Todo";
            Subtitle = $"待完成 {counts.OpenCount} · 今日到期 {counts.DueTodayCount} · 逾期 {counts.OverdueCount}";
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

            Title = $"新建待办：{IconCatalog.FormatShortTitle(parsedTodo.Title, 30)}";
            Subtitle = $"{string.Join(" · ", previewParts)} · Enter 立即入库 · Ctrl+L 完整表单";
            Icon = IconCatalog.TodoList;
            Command = new AnonymousCommand(() =>
            {
                _services.Repository.SaveTodo(parsedTodo.ToTodoItem());
                _services.TaskManager.NotifyTodosChanged();
            })
            {
                Name = "新建待办",
                Icon = IconCatalog.TodoList,
                Result = CommandResult.ShowToast(new ToastArgs
                {
                    Message = $"已新建待办「{IconCatalog.FormatShortTitle(parsedTodo.Title, 18)}」",
                    Result = CommandResult.Dismiss(),
                }),
            };
            MoreCommands =
            [
                new CommandContextItem(new EditTodoFormPage(_services, existingTodo: null, initialDraft: parsedTodo))
                {
                    Title = "在表单中完善备注与提醒时间",
                    Icon = IconCatalog.Edit,
                    RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
                },
                new CommandContextItem(new TodoListPage(_services))
                {
                    Title = "打开 AI 待办清单",
                    Icon = IconCatalog.TodoList,
                },
            ];
            return;
        }

        var actualPrompt = string.IsNullOrWhiteSpace(parsed.CleanPrompt) && !parsed.ForceAttachClipboard
            ? trimmed
            : parsed.CleanPrompt;

        var global = _services.SettingsManager.GetSnapshot();
        var providerId = parsed.ProviderIdOverride ?? global.DefaultProviderId;
        var cfg = _services.FallbackMetadataCache.ResolveProviderConfig(snapshot, providerId);
        var model = !string.IsNullOrWhiteSpace(parsed.ModelIdOverride) ? parsed.ModelIdOverride : cfg.DefaultModel;
        var providerShort = cfg.GetShortDisplayTag();

        var titlePrefix = !string.IsNullOrWhiteSpace(parsed.PresetTitle)
            ? $"[{parsed.PresetTitle}] "
            : parsed.ForceAttachClipboard
                ? "[剪贴板] "
                : string.Empty;
        var displayPrompt = string.IsNullOrWhiteSpace(actualPrompt) ? "分析当前剪贴板内容" : actualPrompt;

        var webHint = parsed.ForceWebSearch
            ? $" · 联网：{WebSearchEngineMetadata.GetShortName(global.WebSearchEngine)}"
            : string.Empty;
        Title = $"向 AI 提问：{titlePrefix}{IconCatalog.FormatShortTitle(displayPrompt, 30)}";
        Subtitle = $"{providerShort} · {model}{webHint} · Enter 立即回答 · Ctrl+Enter 附带剪贴板";
        Icon = parsed.ForceWebSearch ? IconCatalog.WebSearch : IconCatalog.GetModelIcon(cfg, model);

        // CreateForDeferredPrompt subscribes to ZERO events until actually opened (GetContent),
        // eliminating per-keystroke event leaks and registering into PageRegistry upon launch.
        Command = ChatSessionPage.CreateForDeferredPrompt(
            _services,
            new DeferredPromptRequest(
                Prompt: actualPrompt,
                ProviderId: cfg.ProviderId,
                Model: model,
                SystemPrompt: parsed.SystemPromptOverride,
                AttachClipboard: parsed.ForceAttachClipboard,
                ForceWebSearch: parsed.ForceWebSearch));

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
                Title = "结合剪贴板内容提问",
                Subtitle = "自动附带当前剪贴板文本或截图一起发送",
                Icon = IconCatalog.Clipboard,
                RequestedShortcut = KeyboardShortcuts.SecondaryAction,
            });
        }

        more.Add(new CommandContextItem(new SwitchModelPage(_services, sessionId: null))
        {
            Title = "快速切换默认 AI 模型",
            Icon = IconCatalog.SwitchModel,
            RequestedShortcut = KeyboardShortcuts.SwitchModel,
        });

        MoreCommands = [.. more];
    }
}
