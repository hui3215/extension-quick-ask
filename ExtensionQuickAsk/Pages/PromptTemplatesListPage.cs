using System;
using System.Collections.Generic;
using System.Linq;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Localization;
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
        Name = UiStrings.TmplListName;
        Title = UiStrings.TmplListTitle;
        Icon = IconCatalog.TemplateSlash;
        PlaceholderText = UiStrings.TmplListPlaceholder;
        ShowDetails = true;
    }

    public override void UpdateSearchText(string oldSearch, string newSearch) => RaiseItemsChanged();

    public override IListItem[] GetItems()
    {
        _services.TaskManager.MarkSessionDismissed();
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
                Section = UiStrings.TmplSectionActions,
                Title = UiStrings.TmplAddTitle,
                Subtitle = UiStrings.TmplAddSubtitle,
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
                        Name = UiStrings.TmplResetBuiltInCmd,
                        Icon = IconCatalog.Regenerate,
                        Result = CommandResult.ShowToast(new ToastArgs
                        {
                            Message = UiStrings.TmplResetBuiltInToast,
                            Result = CommandResult.KeepOpen(),
                        }),
                    })
                    {
                        Title = UiStrings.TmplResetBuiltInTitle,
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
                tags.Add(new Tag(UiStrings.TmplTagClipboard)
                {
                    Foreground = IconCatalog.StreamingColor,
                    Background = IconCatalog.StreamingBackground,
                });
            }

            var more = new List<IContextItem>
            {
                new CommandContextItem(addPage)
                {
                    Title = UiStrings.TmplAddTitle,
                    Icon = IconCatalog.NewSession,
                    RequestedShortcut = KeyboardShortcuts.NewQuickAsk,
                },
            };

            if (!captured.IsBuiltIn)
            {
                more.Add(new CommandContextItem(new AnonymousCommand(null)
                {
                    Name = UiStrings.TmplDeleteCmd,
                    Icon = IconCatalog.Delete,
                    Result = CommandResult.Confirm(new ConfirmationArgs
                    {
                        Title = UiStrings.TmplDeleteConfirmTitle(captured.Command, captured.Title),
                        Description = UiStrings.TmplDeleteConfirmDesc,
                        IsPrimaryCommandCritical = true,
                        PrimaryCommand = new AnonymousCommand(() =>
                        {
                            _services.Repository.DeletePromptTemplate(captured.Id);
                            _services.InvalidateQuickAskMetadataCache();
                            RaiseItemsChanged();
                        })
                        {
                            Name = UiStrings.ProvConfirmDelete,
                            Result = CommandResult.ShowToast(new ToastArgs
                            {
                                Message = UiStrings.TmplDeletedToast(captured.Command),
                                Result = CommandResult.KeepOpen(),
                            }),
                        },
                    }),
                })
                {
                    Title = UiStrings.TmplDeleteItemTitle,
                    Icon = IconCatalog.Delete,
                    IsCritical = true,
                    RequestedShortcut = KeyboardShortcuts.DeleteSession,
                });
            }

            var body = string.IsNullOrWhiteSpace(captured.SystemPrompt)
                ? UiStrings.TmplNoSystemPromptBody
                : $"**System Prompt**\n\n{captured.SystemPrompt}";

            items.Add(new ListItem(editPage)
            {
                Section = captured.IsBuiltIn ? UiStrings.TmplSectionBuiltIn : UiStrings.TmplSectionCustom,
                Title = $"{captured.Command}  {captured.Title}",
                Subtitle = string.IsNullOrWhiteSpace(captured.Subtitle) ? UiStrings.TmplEditFallbackSub : captured.Subtitle,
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
                            Key = UiStrings.TmplMetaConfig,
                            Data = new DetailsTags { Tags = [.. tags] },
                        },
                        new DetailsElement
                        {
                            Key = UiStrings.TmplMetaType,
                            Data = new DetailsLink { Text = captured.IsBuiltIn ? UiStrings.TmplTypeBuiltIn : UiStrings.TmplTypeCustom },
                        },
                    ],
                },
                MoreCommands = [.. more],
            });
        }

        return [.. items];
    }
}
