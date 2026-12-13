using System;
using System.Collections.Generic;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Pages;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Commands;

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

        var templates = _services.Repository.GetAllPromptTemplates();
        var providers = _services.Repository.GetAllProviderConfigs();
        var parsed = QuickPromptParser.Parse(trimmed, templates, providers);

        if (parsed.ActionKind == QuickActionKind.OpenMemories)
        {
            var counts = _services.Repository.GetMemorySummaryCounts();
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
            var counts = _services.Repository.GetTodoSummaryCounts();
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
        var cfg = _services.Repository.GetProviderConfig(providerId);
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
        Icon = parsed.ForceWebSearch ? IconCatalog.WebSearch : IconCatalog.GetProviderIcon(cfg.ProviderId);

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
