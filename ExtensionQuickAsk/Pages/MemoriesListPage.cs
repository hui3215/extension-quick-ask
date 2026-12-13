using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class MemoriesListPage : DynamicListPage, IDisposable
{
    public const string CommandId = "quickask.cmd.memories";

    private readonly AppServices _services;
    private readonly MemoryListFilters _filters;
    private readonly Action? _onMemoriesMutated;
    private readonly bool _subscribed;
    private bool _disposed;

    public MemoriesListPage(AppServices services, Action? onMemoriesMutated = null, bool subscribeLiveEvents = false)
    {
        _services = services;
        _onMemoriesMutated = onMemoriesMutated;
        _subscribed = subscribeLiveEvents;
        Id = CommandId;
        Name = "AI 长期记忆库";
        Title = "AI 长期记忆库 · Memory";
        Icon = IconCatalog.Memory;
        AccentColor = IconCatalog.MemoryAccent;
        PlaceholderText = "输入检索或回车速记新记忆 · Ctrl+N 表单新建 · Ctrl+P 常驻置顶 · Ctrl+D 启停";
        ShowDetails = true;

        _filters = new MemoryListFilters();
        _filters.PropChanged += (_, _) => RaiseItemsChanged();
        Filters = _filters;

        if (_subscribed)
        {
            _services.TaskManager.MemoriesChanged += OnMemoriesChanged;
        }
    }

    public override void UpdateSearchText(string oldSearch, string newSearch) => RaiseItemsChanged();

    public override IListItem[] GetItems()
    {
        _services.TaskManager.MarkSessionDismissed();

        var query = SearchText?.Trim() ?? string.Empty;
        var memories = _services.Repository.QueryMemories(query, _filters.CurrentFilterId, limit: 200);
        var items = new List<IListItem>(memories.Count + 2);
        var newFormPage = new EditMemoryFormPage(_services, existingMemory: null, initialDraftContent: query, onSaved: NotifyChanged);

        // Zero-form quick capture: when typing text without an exact title/content match, first row saves immediately on Enter
        var hasExactMatch = !string.IsNullOrWhiteSpace(query) &&
                            memories.Any(m =>
                                string.Equals(m.Title, query, StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(m.Content, query, StringComparison.OrdinalIgnoreCase));

        if (!string.IsNullOrWhiteSpace(query) && !hasExactMatch)
        {
            var capturedText = query;
            var quickSaveCmd = new AnonymousCommand(() =>
            {
                var mem = new UserMemory
                {
                    Title = UserMemory.DeriveShortTitle(capturedText),
                    Content = capturedText,
                    Category = MemoryCategories.Fact,
                    IsEnabled = true,
                    IsPinned = false,
                };
                _services.Repository.SaveMemory(mem);
                SetSearchNoUpdate(string.Empty);
                _services.TaskManager.NotifyMemoriesChanged();
                NotifyChanged();
            })
            {
                Name = "快速记为新记忆",
                Icon = IconCatalog.NewSession,
                Result = CommandResult.ShowToast(new ToastArgs
                {
                    Message = $"已记入长期记忆「{UserMemory.DeriveShortTitle(capturedText, 18)}」",
                    Result = CommandResult.KeepOpen(),
                }),
            };

            items.Add(new ListItem(quickSaveCmd)
            {
                Section = "快速记入",
                Title = $"快速记为新记忆：{IconCatalog.FormatShortTitle(capturedText, 30)}",
                Subtitle = "Enter 零延迟入库并清空继续录入 · Ctrl+L 转入完整表单配置分类与置顶",
                Icon = IconCatalog.NewSession,
                Tags =
                [
                    IconCatalog.CreateSemanticTag("速记", IconCatalog.MemoryAccent, IconCatalog.PinnedBackground),
                ],
                Details = new Details
                {
                    Title = "零表单快速记忆",
                    Body = $"**拟保存正文**\n\n{capturedText}\n\n按 `Enter` 立即本地入库（零 Token 消耗）；按 `Ctrl+L` 带入草稿至表单设置分类、关键词与常驻置顶。",
                    Size = ContentSize.Small,
                },
                MoreCommands =
                [
                    new CommandContextItem(newFormPage)
                    {
                        Title = "转入完整表单编辑分类与置顶",
                        Icon = IconCatalog.Edit,
                        RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
                    },
                ],
            });
        }

        if (memories.Count == 0 && items.Count == 0)
        {
            items.Add(BuildEmptyGuidanceItem(newFormPage));
            return [.. items];
        }

        foreach (var mem in memories)
        {
            items.Add(BuildMemoryListItem(mem, newFormPage));
        }

        return [.. items];
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_subscribed)
        {
            _services.TaskManager.MemoriesChanged -= OnMemoriesChanged;
        }
    }

    private ListItem BuildEmptyGuidanceItem(EditMemoryFormPage newFormPage)
    {
        var global = _services.SettingsManager.GetSnapshot();
        var body = global.EnableLongTermMemory
            ? "直接在上方搜索框输入任意偏好、项目栈或长期约束并按 `Enter` 即可零延迟入库；也可按 `Enter` 打开完整表单或导入 JSON 备份。"
            : "> **[提示]** 全局长期记忆当前已在扩展设置中关闭。您仍可整理记忆库，启用后将自动参与会话上下文召回。";

        return new ListItem(newFormPage)
        {
            Section = "开始使用",
            Title = "新建第一条长期记忆",
            Subtitle = "也可直接在上方输入框打字回车速记，或在提问页使用 /mem <内容>",
            Icon = IconCatalog.NewSession,
            Details = new Details
            {
                Title = "AI 长期记忆库（纯本地 SQLite + FTS5）",
                Body = body,
                Size = ContentSize.Small,
            },
            MoreCommands = BuildBackupContextItems(),
        };
    }

    private ListItem BuildMemoryListItem(UserMemory memory, EditMemoryFormPage newFormPage)
    {
        var captured = memory;
        var editPage = new EditMemoryFormPage(_services, captured, onSaved: NotifyChanged);

        var section = !captured.IsEnabled
            ? "已停用"
            : captured.IsPinned
                ? "常驻必注入（置顶）"
                : "按需召回（已启用）";

        var catLabel = MemoryCategories.GetShortLabel(captured.Category);
        var tags = new List<ITag>(3);
        if (!captured.IsEnabled)
        {
            tags.Add(IconCatalog.CreateDisabledTag());
        }
        else if (captured.IsPinned)
        {
            tags.Add(IconCatalog.CreateSemanticTag("常驻", IconCatalog.MemoryAccent, IconCatalog.PinnedBackground, IconCatalog.Pin));
        }

        tags.Add(CreateCategoryTag(captured.Category, catLabel));
        if (tags.Count < 3 && captured.UseCount > 0)
        {
            tags.Add(new Tag($"命中 {captured.UseCount} 次"));
        }

        var subParts = new List<string>(3)
        {
            MemoryCategories.GetDisplayName(captured.Category),
            IconCatalog.FormatShortTitle(captured.Content.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal), 38),
        };
        if (captured.UseCount > 0)
        {
            subParts.Add($"命中 {captured.UseCount} 次");
        }

        var togglePinCmd = new AnonymousCommand(() =>
        {
            _services.Repository.SetMemoryPinned(captured.Id, !captured.IsPinned);
            _services.TaskManager.NotifyMemoriesChanged();
            NotifyChanged();
        })
        {
            Name = captured.IsPinned ? "取消常驻置顶" : "设为常驻必注入",
            Icon = captured.IsPinned ? IconCatalog.Unpin : IconCatalog.Pin,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = captured.IsPinned ? "已取消常驻置顶（转为按需召回）" : "已设为常驻置顶（每次对话优先注入）",
                Result = CommandResult.KeepOpen(),
            }),
        };

        var toggleEnableCmd = new AnonymousCommand(() =>
        {
            _services.Repository.SetMemoryEnabled(captured.Id, !captured.IsEnabled);
            _services.TaskManager.NotifyMemoriesChanged();
            NotifyChanged();
        })
        {
            Name = captured.IsEnabled ? "停用此记忆" : "启用此记忆",
            Icon = IconCatalog.ToggleEnabled,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = captured.IsEnabled ? "已停用此条记忆" : "已启用此条记忆",
                Result = CommandResult.KeepOpen(),
            }),
        };

        var copyCmd = new AnonymousCommand(() =>
        {
            ClipboardHelper.SetText($"{captured.Title}\n{captured.Content}");
        })
        {
            Name = "复制记忆内容",
            Icon = IconCatalog.Copy,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = "已复制记忆内容到剪贴板",
                Result = CommandResult.KeepOpen(),
            }),
        };

        var deleteCmd = new AnonymousCommand(null)
        {
            Name = "删除此记忆",
            Icon = IconCatalog.Delete,
            Result = CommandResult.Confirm(new ConfirmationArgs
            {
                Title = $"确认删除长期记忆「{IconCatalog.FormatShortTitle(captured.Title, 20)}」？",
                Description = "删除后将不再参与未来会话的上下文召回，此操作不可撤销。",
                IsPrimaryCommandCritical = true,
                PrimaryCommand = new AnonymousCommand(() =>
                {
                    _services.Repository.DeleteMemory(captured.Id);
                    _services.TaskManager.NotifyMemoriesChanged();
                    NotifyChanged();
                })
                {
                    Name = "确认删除",
                    Result = CommandResult.ShowToast(new ToastArgs
                    {
                        Message = $"已删除记忆「{IconCatalog.FormatShortTitle(captured.Title, 18)}」",
                        Result = CommandResult.KeepOpen(),
                    }),
                },
            }),
        };

        var more = new List<IContextItem>
        {
            new CommandContextItem(editPage)
            {
                Title = "编辑记忆详情",
                Icon = IconCatalog.Edit,
                RequestedShortcut = KeyboardShortcuts.EditItem,
            },
            new CommandContextItem(newFormPage)
            {
                Title = "新建长期记忆（表单）",
                Icon = IconCatalog.NewSession,
                RequestedShortcut = KeyboardShortcuts.NewQuickAsk,
            },
            new CommandContextItem(togglePinCmd)
            {
                Title = captured.IsPinned ? "取消常驻置顶" : "设为常驻置顶（必注入）",
                Icon = captured.IsPinned ? IconCatalog.Unpin : IconCatalog.Pin,
                RequestedShortcut = KeyboardShortcuts.TogglePin,
            },
            new CommandContextItem(toggleEnableCmd)
            {
                Title = captured.IsEnabled ? "停用此记忆" : "启用此记忆",
                Icon = IconCatalog.ToggleEnabled,
                RequestedShortcut = KeyboardShortcuts.ToggleEnable,
            },
            new CommandContextItem(copyCmd)
            {
                Title = "复制记忆正文",
                Icon = IconCatalog.Copy,
                RequestedShortcut = KeyboardShortcuts.CopyFullReply,
            },
        };

        ChatSession? sourceSession = null;
        if (!string.IsNullOrWhiteSpace(captured.SourceSessionId))
        {
            sourceSession = _services.Repository.GetSession(captured.SourceSessionId);
            if (sourceSession is not null)
            {
                more.Add(new CommandContextItem(_services.PageRegistry.GetOrCreate(sourceSession.Id))
                {
                    Title = $"打开来源会话：{IconCatalog.FormatShortTitle(sourceSession.Title, 16)}",
                    Icon = IconCatalog.Sessions,
                });
            }
        }

        more.Add(new Separator());
        more.AddRange(BuildBackupContextItems());
        more.Add(new Separator());
        more.Add(new CommandContextItem(deleteCmd)
        {
            Title = "彻底删除此记忆",
            Icon = IconCatalog.Delete,
            IsCritical = true,
            RequestedShortcut = KeyboardShortcuts.DeleteSession,
        });

        var metadata = new List<IDetailsElement>
        {
            new DetailsElement
            {
                Key = "状态与分类",
                Data = new DetailsTags { Tags = [.. tags] },
            },
            new DetailsElement
            {
                Key = "召回命中",
                Data = new DetailsLink
                {
                    Text = captured.UseCount > 0 && captured.LastUsedAtUtc.HasValue
                        ? $"已命中 {captured.UseCount} 次 · 最近 {MarkdownConversationFormatter.FormatRelativeTime(captured.LastUsedAtUtc.Value)}"
                        : "尚未被对话召回",
                },
            },
        };

        if (!string.IsNullOrWhiteSpace(captured.Keywords))
        {
            metadata.Add(new DetailsElement
            {
                Key = "检索关键词",
                Data = new DetailsLink { Text = captured.Keywords },
            });
        }

        if (sourceSession is not null)
        {
            metadata.Add(new DetailsElement
            {
                Key = "来源会话",
                Data = new DetailsLink { Text = sourceSession.Title },
            });
        }

        metadata.Add(new DetailsElement
        {
            Key = "最近更新",
            Data = new DetailsLink { Text = MarkdownConversationFormatter.FormatAbsoluteTime(captured.UpdatedAtUtc) },
        });

        return new ListItem(editPage)
        {
            Section = section,
            Title = IconCatalog.FormatShortTitle(captured.Title, 28),
            Subtitle = string.Join(" · ", subParts),
            Icon = captured.IsPinned ? IconCatalog.Pin : IconCatalog.Memory,
            Tags = [.. tags],
            Details = new Details
            {
                Title = captured.Title,
                Body = captured.Content,
                Size = ContentSize.Medium,
                Metadata = [.. metadata],
            },
            MoreCommands = [.. more],
        };
    }

    private IContextItem[] BuildBackupContextItems()
    {
        var exportCmd = new AnonymousCommand(() =>
        {
            var all = _services.Repository.QueryMemories(limit: 500);
            var path = _services.ExportService.ExportMemoriesBackupJson(all);
            ClipboardHelper.SetText(path);
        })
        {
            Name = "导出记忆库 JSON 备份",
            Icon = IconCatalog.Export,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = $"已导出记忆库 JSON 备份至 {_services.ExportService.ExportDirectory}（路径已复制）",
                Result = CommandResult.KeepOpen(),
            }),
        };

        var importCmd = new AnonymousCommand(RunImportMemoriesJson)
        {
            Name = "从 JSON 备份导入记忆",
            Icon = IconCatalog.Import,
            Result = CommandResult.KeepOpen(),
        };

        return
        [
            new CommandContextItem(exportCmd)
            {
                Title = "导出记忆库为 JSON 备份",
                Subtitle = $"保存至 {_services.ExportService.ExportDirectory}",
                Icon = IconCatalog.Export,
            },
            new CommandContextItem(importCmd)
            {
                Title = "从 JSON 备份导入记忆（自动去重）",
                Subtitle = "选择本地 Memories_*.json 文件合并导入",
                Icon = IconCatalog.Import,
            },
        ];
    }

    private void RunImportMemoriesJson()
    {
        var filePath = NativeFilePicker.PickJsonFile("选择长期记忆 JSON 备份文件");
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return;
        }

        try
        {
            var json = File.ReadAllText(filePath, Encoding.UTF8);
            var parsed = MemoryRetrievalService.ParseBackupJson(json);
            if (parsed.Count == 0)
            {
                new ToastStatusMessage(new StatusMessage
                {
                    Message = "未在所选 JSON 文件中解析到有效记忆条目",
                    State = MessageState.Warning,
                }).Show();
                return;
            }

            var (added, skipped) = _services.Repository.ImportMemories(parsed);
            _services.TaskManager.NotifyMemoriesChanged();
            NotifyChanged();
            new ToastStatusMessage(new StatusMessage
            {
                Message = $"导入完成：新增 {added} 条记忆，跳过重复 {skipped} 条",
                State = MessageState.Success,
            }).Show();
        }
        catch (Exception ex)
        {
            new ToastStatusMessage(new StatusMessage
            {
                Message = $"导入记忆失败：{ex.Message}",
                State = MessageState.Error,
            }).Show();
        }
    }

    private void NotifyChanged()
    {
        RaiseItemsChanged();
        _onMemoriesMutated?.Invoke();
    }

    private void OnMemoriesChanged()
    {
        if (!_disposed)
        {
            RaiseItemsChanged();
        }
    }

    private static Tag CreateCategoryTag(string category, string label) => MemoryCategories.Normalize(category) switch
    {
        MemoryCategories.Preference => IconCatalog.CreateSemanticTag(label, IconCatalog.StreamingColor, IconCatalog.StreamingBackground),
        MemoryCategories.Project => IconCatalog.CreateSemanticTag(label, IconCatalog.UnreadColor, IconCatalog.UnreadBackground),
        MemoryCategories.Rule => IconCatalog.CreateSemanticTag(label, IconCatalog.PausedColor, IconCatalog.PausedBackground),
        MemoryCategories.Profile => IconCatalog.CreateSemanticTag(label, IconCatalog.MemoryAccent, IconCatalog.PinnedBackground),
        _ => new Tag(label),
    };

    private sealed partial class MemoryListFilters : Filters
    {
        public MemoryListFilters()
        {
            CurrentFilterId = "all";
        }

        public override IFilterItem[] GetFilters() =>
        [
            new Filter { Id = "all", Name = "全部记忆", Icon = IconCatalog.Memory },
            new Filter { Id = "enabled", Name = "已启用", Icon = IconCatalog.CheckMark },
            new Filter { Id = "pinned", Name = "常驻置顶", Icon = IconCatalog.Pin },
            new Separator("按分类筛选"),
            new Filter { Id = "cat:preference", Name = "偏好", Icon = IconCatalog.CategoryTag },
            new Filter { Id = "cat:profile", Name = "个人背景", Icon = IconCatalog.CategoryTag },
            new Filter { Id = "cat:project", Name = "项目与技术栈", Icon = IconCatalog.CategoryTag },
            new Filter { Id = "cat:rule", Name = "长期约束", Icon = IconCatalog.CategoryTag },
            new Filter { Id = "cat:fact", Name = "事实笔记", Icon = IconCatalog.CategoryTag },
            new Separator("其他状态"),
            new Filter { Id = "disabled", Name = "已停用", Icon = IconCatalog.ToggleEnabled },
        ];
    }
}
