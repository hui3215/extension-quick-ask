using System;
using System.Collections.Generic;
using System.Linq;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class PromptTemplatesListPage : DynamicListPage
{
    private readonly AppServices _services;

    public PromptTemplatesListPage(AppServices services)
    {
        _services = services;
        Id = "quickask.page.templates";
        Name = "快捷提示词模板库";
        Title = "快捷提示词模板库（Slash Commands）";
        Icon = IconCatalog.TemplateSlash;
        PlaceholderText = "搜索 /指令、标题或提示词内容 · Ctrl+N 新增自定义模板…";
        ShowDetails = true;
    }

    public override void UpdateSearchText(string oldSearch, string newSearch) => RaiseItemsChanged();

    public override IListItem[] GetItems()
    {
        var templates = _services.Repository.GetAllPromptTemplates();
        var query = SearchText?.Trim() ?? string.Empty;
        var filtered = string.IsNullOrWhiteSpace(query)
            ? templates
            : templates.Where(t =>
                t.Command.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                t.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                t.Subtitle.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                t.SystemPrompt.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

        var items = new List<IListItem>(filtered.Count + 2);
        var addPage = new EditPromptTemplateFormPage(_services, existingTemplate: null, onSaved: () => RaiseItemsChanged());

        if (string.IsNullOrWhiteSpace(query))
        {
            items.Add(new ListItem(addPage)
            {
                Section = "模板操作",
                Title = "新增自定义快捷模板",
                Subtitle = "创建专属 /pr、/sql、/commit 等斜杠指令并绑定常用模型",
                Icon = IconCatalog.NewSession,
                MoreCommands =
                [
                    new CommandContextItem(new AnonymousCommand(() =>
                    {
                        _services.Repository.ResetBuiltInPromptTemplates();
                        _services.InvalidateQuickAskMetadataCache();
                        RaiseItemsChanged();
                    })
                    {
                        Name = "恢复默认内置模板",
                        Icon = IconCatalog.Regenerate,
                        Result = CommandResult.ShowToast(new ToastArgs
                        {
                            Message = "已恢复 6 条内置快捷模板为默认设置",
                            Result = CommandResult.KeepOpen(),
                        }),
                    })
                    {
                        Title = "重置全部内置模板为默认",
                    },
                ],
            });
        }

        foreach (var tmpl in filtered)
        {
            var captured = tmpl;
            var editPage = new EditPromptTemplateFormPage(_services, captured, onSaved: () => RaiseItemsChanged());

            var tags = new List<ITag>(3)
            {
                new Tag(captured.Command)
                {
                    Foreground = IconCatalog.PinnedColor,
                    Background = IconCatalog.PinnedBackground,
                },
            };

            if (!string.IsNullOrWhiteSpace(captured.DefaultModel))
            {
                tags.Add(IconCatalog.CreateModelTag(captured.DefaultProviderId, captured.DefaultModel));
            }
            else if (captured.AttachClipboard)
            {
                tags.Add(new Tag("附剪贴板")
                {
                    Foreground = IconCatalog.StreamingColor,
                    Background = IconCatalog.StreamingBackground,
                });
            }

            var more = new List<IContextItem>
            {
                new CommandContextItem(addPage)
                {
                    Title = "新增自定义快捷模板",
                    Icon = IconCatalog.NewSession,
                    RequestedShortcut = KeyboardShortcuts.NewQuickAsk,
                },
            };

            if (!captured.IsBuiltIn)
            {
                more.Add(new CommandContextItem(new AnonymousCommand(null)
                {
                    Name = "删除自定义模板",
                    Icon = IconCatalog.Delete,
                    Result = CommandResult.Confirm(new ConfirmationArgs
                    {
                        Title = $"确认删除模板「{captured.Command} · {captured.Title}」？",
                        Description = "删除后将无法通过该斜杠指令触发此模板。",
                        IsPrimaryCommandCritical = true,
                        PrimaryCommand = new AnonymousCommand(() =>
                        {
                            _services.Repository.DeletePromptTemplate(captured.Id);
                            _services.InvalidateQuickAskMetadataCache();
                            RaiseItemsChanged();
                        })
                        {
                            Name = "确认删除",
                            Result = CommandResult.ShowToast(new ToastArgs
                            {
                                Message = $"已删除模板 {captured.Command}",
                                Result = CommandResult.KeepOpen(),
                            }),
                        },
                    }),
                })
                {
                    Title = "删除此自定义模板",
                    Icon = IconCatalog.Delete,
                    IsCritical = true,
                    RequestedShortcut = KeyboardShortcuts.DeleteSession,
                });
            }

            var body = string.IsNullOrWhiteSpace(captured.SystemPrompt)
                ? "*无额外 System Prompt（仅使用默认系统提示词）。*"
                : $"**System Prompt**\n\n{captured.SystemPrompt}";

            items.Add(new ListItem(editPage)
            {
                Section = captured.IsBuiltIn ? "内置模板" : "自定义模板",
                Title = $"{captured.Command}  {captured.Title}",
                Subtitle = string.IsNullOrWhiteSpace(captured.Subtitle) ? "按 Enter 编辑模板配置" : captured.Subtitle,
                Icon = captured.AttachClipboard ? IconCatalog.Clipboard : IconCatalog.TemplateSlash,
                Tags = [.. tags],
                Details = new Details
                {
                    Title = $"{captured.Command} · {captured.Title}",
                    Body = body,
                    Size = ContentSize.Medium,
                    Metadata =
                    [
                        new DetailsElement
                        {
                            Key = "指令配置",
                            Data = new DetailsTags { Tags = [.. tags] },
                        },
                        new DetailsElement
                        {
                            Key = "类型",
                            Data = new DetailsLink { Text = captured.IsBuiltIn ? "内置模板（可自由修改）" : "用户自定义模板" },
                        },
                    ],
                },
                MoreCommands = [.. more],
            });
        }

        return [.. items];
    }
}
