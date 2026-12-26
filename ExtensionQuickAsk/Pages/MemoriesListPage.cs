using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class MemoriesListPage : DynamicListPage, IDisposable
{
    public const string CommandId = "quickask.cmd.memories";

    private readonly AppServices _services;
    private MemoryListFilters _filters;
    private readonly Action? _onMemoriesMutated;
    private readonly bool _subscribed;
    private bool _disposed;

    public MemoriesListPage(AppServices services, Action? onMemoriesMutated = null, bool subscribeLiveEvents = false)
    {
        _services = services;
        _onMemoriesMutated = onMemoriesMutated;
        _subscribed = subscribeLiveEvents;
        Id = CommandId;
        Name = UiStrings.MemoriesPageName;
        Title = UiStrings.TopMemoriesTitle;
        Icon = IconCatalog.Memory;
        AccentColor = IconCatalog.MemoryAccent;
        PlaceholderText = UiStrings.MemoriesPlaceholder;
        ShowDetails = true;

        _filters = CreateFilters("all");
        Filters = _filters;

        if (_subscribed)
        {
            _services.TaskManager.MemoriesChanged += OnMemoriesChanged;
        }
    }

    internal void RefreshLocalizedChrome()
    {
        if (_disposed)
        {
            return;
        }

        Name = UiStrings.MemoriesPageName;
        Title = UiStrings.TopMemoriesTitle;
        PlaceholderText = UiStrings.MemoriesPlaceholder;
        _filters = CreateFilters(_filters.CurrentFilterId);
        Filters = _filters;
        RaiseItemsChanged();
    }

    private MemoryListFilters CreateFilters(string? currentFilterId)
    {
        var filters = new MemoryListFilters(currentFilterId);
        filters.PropChanged += (_, _) => RaiseItemsChanged();
        return filters;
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
                Name = UiStrings.MemoriesQuickSaveName,
                Icon = IconCatalog.NewSession,
                Result = CommandResult.ShowToast(new ToastArgs
                {
                    Message = UiStrings.FallbackSavedMemoryToast(UserMemory.DeriveShortTitle(capturedText, 18)),
                    Result = CommandResult.KeepOpen(),
                }),
            };

            items.Add(new ListItem(quickSaveCmd)
            {
                Section = UiStrings.MemoriesSectionQuickSave,
                Title = UiStrings.MemoriesQuickSaveTitle(IconCatalog.FormatShortTitle(capturedText, 30)),
                Subtitle = UiStrings.MemoriesQuickSaveSub,
                Icon = IconCatalog.NewSession,
                Tags =
                [
                    IconCatalog.CreateSemanticTag(UiStrings.MemoriesQuickTag, IconCatalog.MemoryAccent, IconCatalog.PinnedBackground),
                ],
                Details = new Details
                {
                    Title = UiStrings.MemoriesZeroFormTitle,
                    Body = UiStrings.MemoriesZeroFormBody(capturedText),
                    Size = ContentSize.Small,
                },
                MoreCommands =
                [
                    new CommandContextItem(newFormPage)
                    {
                        Title = UiStrings.MemoriesToFormAction,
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

        // Batch-load referenced source sessions in one SQL roundtrip to avoid N+1 queries.
        var sourceSessionIds = memories
            .Where(static m => !string.IsNullOrWhiteSpace(m.SourceSessionId))
            .Select(static m => m.SourceSessionId!)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var sourceSessions = sourceSessionIds.Count > 0
            ? _services.Repository.GetSessionsByIds(sourceSessionIds)
            : (IReadOnlyDictionary<string, ChatSession>)new Dictionary<string, ChatSession>(StringComparer.Ordinal);

        foreach (var mem in memories)
        {
            items.Add(BuildMemoryListItem(mem, newFormPage, sourceSessions));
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
            ? UiStrings.MemoriesEmptyBodyEnabled
            : UiStrings.MemoriesEmptyBodyDisabled;

        return new ListItem(newFormPage)
        {
            Section = UiStrings.MemoriesSectionStart,
            Title = UiStrings.MemoriesCreateFirstTitle,
            Subtitle = UiStrings.MemoriesCreateFirstSub,
            Icon = IconCatalog.NewSession,
            Details = new Details
            {
                Title = UiStrings.MemoriesLocalEngineTitle,
                Body = body,
                Size = ContentSize.Small,
            },
            MoreCommands = BuildBackupContextItems(),
        };
    }

    private ListItem BuildMemoryListItem(
        UserMemory memory,
        EditMemoryFormPage newFormPage,
        IReadOnlyDictionary<string, ChatSession> sourceSessions)
    {
        var captured = memory;
        var editPage = new EditMemoryFormPage(_services, captured, onSaved: NotifyChanged);

        var section = !captured.IsEnabled
            ? UiStrings.TagDisabled
            : captured.IsPinned
                ? UiStrings.MemoriesSectionPinned
                : UiStrings.MemoriesSectionEnabled;

        var catLabel = MemoryCategories.GetShortLabel(captured.Category);
        var tags = new List<ITag>(3);
        if (!captured.IsEnabled)
        {
            tags.Add(IconCatalog.CreateDisabledTag());
        }
        else if (captured.IsPinned)
        {
            tags.Add(IconCatalog.CreateSemanticTag(UiStrings.MemoriesAlwaysOnTag, IconCatalog.MemoryAccent, IconCatalog.PinnedBackground, IconCatalog.Pin));
        }

        tags.Add(CreateCategoryTag(captured.Category, catLabel));
        if (tags.Count < 3 && captured.UseCount > 0)
        {
            tags.Add(new Tag(UiStrings.MemoriesHitCount(captured.UseCount)));
        }

        var subParts = new List<string>(3)
        {
            MemoryCategories.GetDisplayName(captured.Category),
            IconCatalog.FormatShortTitle(captured.Content.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal), 38),
        };
        if (captured.UseCount > 0)
        {
            subParts.Add(UiStrings.MemoriesHitCount(captured.UseCount));
        }

        var togglePinCmd = new AnonymousCommand(() =>
        {
            _services.Repository.SetMemoryPinned(captured.Id, !captured.IsPinned);
            _services.TaskManager.NotifyMemoriesChanged();
            NotifyChanged();
        })
        {
            Name = captured.IsPinned ? UiStrings.MemoriesUnpinName : UiStrings.MemoriesPinName,
            Icon = captured.IsPinned ? IconCatalog.Unpin : IconCatalog.Pin,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = captured.IsPinned ? UiStrings.MemoriesUnpinnedToast : UiStrings.MemoriesPinnedToast,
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
            Name = captured.IsEnabled ? UiStrings.MemoriesDisableName : UiStrings.MemoriesEnableName,
            Icon = IconCatalog.ToggleEnabled,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = captured.IsEnabled ? UiStrings.MemoriesDisabledToast : UiStrings.MemoriesEnabledToast,
                Result = CommandResult.KeepOpen(),
            }),
        };

        var copyCmd = new AnonymousCommand(() =>
        {
            ClipboardHelper.SetText($"{captured.Title}\n{captured.Content}");
        })
        {
            Name = UiStrings.MemoriesCopyName,
            Icon = IconCatalog.Copy,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = UiStrings.MemoriesCopiedToast,
                Result = CommandResult.KeepOpen(),
            }),
        };

        var deleteCmd = new AnonymousCommand(null)
        {
            Name = UiStrings.MemoriesDeleteName,
            Icon = IconCatalog.Delete,
            Result = CommandResult.Confirm(new ConfirmationArgs
            {
                Title = UiStrings.MemoriesDeleteConfirmTitle(IconCatalog.FormatShortTitle(captured.Title, 20)),
                Description = UiStrings.MemoriesDeleteConfirmDesc,
                IsPrimaryCommandCritical = true,
                PrimaryCommand = new AnonymousCommand(() =>
                {
                    _services.Repository.DeleteMemory(captured.Id);
                    _services.TaskManager.NotifyMemoriesChanged();
                    NotifyChanged();
                })
                {
                    Name = UiStrings.CommonConfirmDelete,
                    Result = CommandResult.ShowToast(new ToastArgs
                    {
                        Message = UiStrings.MemoriesDeletedToast(IconCatalog.FormatShortTitle(captured.Title, 18)),
                        Result = CommandResult.KeepOpen(),
                    }),
                },
            }),
        };

        var more = new List<IContextItem>
        {
            new CommandContextItem(editPage)
            {
                Title = UiStrings.MemoriesEditAction,
                Icon = IconCatalog.Edit,
                RequestedShortcut = KeyboardShortcuts.EditItem,
            },
            new CommandContextItem(newFormPage)
            {
                Title = UiStrings.MemoriesNewFormAction,
                Icon = IconCatalog.NewSession,
                RequestedShortcut = KeyboardShortcuts.NewQuickAsk,
            },
            new CommandContextItem(togglePinCmd)
            {
                Title = captured.IsPinned ? UiStrings.MemoriesUnpinName : UiStrings.MemoriesPinTitle,
                Icon = captured.IsPinned ? IconCatalog.Unpin : IconCatalog.Pin,
                RequestedShortcut = KeyboardShortcuts.TogglePin,
            },
            new CommandContextItem(toggleEnableCmd)
            {
                Title = captured.IsEnabled ? UiStrings.MemoriesDisableName : UiStrings.MemoriesEnableName,
                Icon = IconCatalog.ToggleEnabled,
                RequestedShortcut = KeyboardShortcuts.ToggleEnable,
            },
            new CommandContextItem(copyCmd)
            {
                Title = UiStrings.MemoriesCopyTitle,
                Icon = IconCatalog.Copy,
                RequestedShortcut = KeyboardShortcuts.CopyFullReply,
            },
        };

        ChatSession? sourceSession = null;
        if (!string.IsNullOrWhiteSpace(captured.SourceSessionId) &&
            sourceSessions.TryGetValue(captured.SourceSessionId, out sourceSession))
        {
            more.Add(new CommandContextItem(_services.PageRegistry.GetLazyOrExisting(sourceSession.Id, sourceSession.Title, IconCatalog.Sessions))
            {
                Title = UiStrings.CommonOpenSourceSession(IconCatalog.FormatShortTitle(sourceSession.Title, 16)),
                Icon = IconCatalog.Sessions,
            });
        }

        more.Add(new Separator());
        more.AddRange(BuildBackupContextItems());
        more.Add(new Separator());
        more.Add(new CommandContextItem(deleteCmd)
        {
            Title = UiStrings.MemoriesDeleteTitle,
            Icon = IconCatalog.Delete,
            IsCritical = true,
            RequestedShortcut = KeyboardShortcuts.DeleteSession,
        });

        var metadata = new List<IDetailsElement>
        {
            new DetailsElement
            {
                Key = UiStrings.MemoriesStatusCategoryKey,
                Data = new DetailsTags { Tags = [.. tags] },
            },
            new DetailsElement
            {
                Key = UiStrings.MemoriesRecallHitsKey,
                Data = new DetailsLink
                {
                    Text = captured.UseCount > 0 && captured.LastUsedAtUtc.HasValue
                        ? UiStrings.MemoriesRecallHitsValue(captured.UseCount, MarkdownConversationFormatter.FormatRelativeTime(captured.LastUsedAtUtc.Value))
                        : UiStrings.MemoriesRecallNever,
                },
            },
        };

        if (!string.IsNullOrWhiteSpace(captured.Keywords))
        {
            metadata.Add(new DetailsElement
            {
                Key = UiStrings.MemoriesKeywordsKey,
                Data = new DetailsLink { Text = captured.Keywords },
            });
        }

        if (sourceSession is not null)
        {
            metadata.Add(new DetailsElement
            {
                Key = UiStrings.CommonSourceSessionKey,
                Data = new DetailsLink { Text = sourceSession.Title },
            });
        }

        metadata.Add(new DetailsElement
        {
            Key = UiStrings.CommonLastUpdated,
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
            Name = UiStrings.MemoriesExportName,
            Icon = IconCatalog.Export,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = UiStrings.MemoriesExportedToast(_services.ExportService.ExportDirectory),
                Result = CommandResult.KeepOpen(),
            }),
        };

        var importCmd = new AnonymousCommand(RunImportMemoriesJson)
        {
            Name = UiStrings.MemoriesImportName,
            Icon = IconCatalog.Import,
            Result = CommandResult.KeepOpen(),
        };

        return
        [
            new CommandContextItem(exportCmd)
            {
                Title = UiStrings.MemoriesExportTitle,
                Subtitle = UiStrings.CmdExportSaveToSub(_services.ExportService.ExportDirectory),
                Icon = IconCatalog.Export,
            },
            new CommandContextItem(importCmd)
            {
                Title = UiStrings.MemoriesImportTitle,
                Subtitle = UiStrings.MemoriesImportSub,
                Icon = IconCatalog.Import,
            },
        ];
    }

    private void RunImportMemoriesJson()
    {
        var filePath = NativeFilePicker.PickJsonFile(UiStrings.MemoriesImportDialogTitle);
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
                    Message = UiStrings.MemoriesImportNoneFound,
                    State = MessageState.Warning,
                }).Show();
                return;
            }

            var (added, skipped) = _services.Repository.ImportMemories(parsed);
            _services.TaskManager.NotifyMemoriesChanged();
            NotifyChanged();
            new ToastStatusMessage(new StatusMessage
            {
                Message = UiStrings.MemoriesImportDoneToast(added, skipped),
                State = MessageState.Success,
            }).Show();
        }
        catch (Exception ex)
        {
            new ToastStatusMessage(new StatusMessage
            {
                Message = UiStrings.MemoriesImportFailedToast(ex.Message),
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
        public MemoryListFilters(string? initialFilterId = null)
        {
            CurrentFilterId = string.IsNullOrWhiteSpace(initialFilterId) ? "all" : initialFilterId;
        }

        public override IFilterItem[] GetFilters() =>
        [
            new Filter { Id = "all", Name = UiStrings.MemoriesFilterAll, Icon = IconCatalog.Memory },
            new Filter { Id = "enabled", Name = UiStrings.MemoriesFilterEnabled, Icon = IconCatalog.CheckMark },
            new Filter { Id = "pinned", Name = UiStrings.MemoriesFilterPinned, Icon = IconCatalog.Pin },
            new Separator(UiStrings.MemoriesFilterByCategory),
            new Filter { Id = "cat:preference", Name = MemoryCategories.GetShortLabel(MemoryCategories.Preference), Icon = IconCatalog.CategoryTag },
            new Filter { Id = "cat:profile", Name = MemoryCategories.GetDisplayName(MemoryCategories.Profile), Icon = IconCatalog.CategoryTag },
            new Filter { Id = "cat:project", Name = MemoryCategories.GetDisplayName(MemoryCategories.Project), Icon = IconCatalog.CategoryTag },
            new Filter { Id = "cat:rule", Name = MemoryCategories.GetDisplayName(MemoryCategories.Rule), Icon = IconCatalog.CategoryTag },
            new Filter { Id = "cat:fact", Name = MemoryCategories.GetDisplayName(MemoryCategories.Fact), Icon = IconCatalog.CategoryTag },
            new Separator(UiStrings.MemoriesFilterOther),
            new Filter { Id = "disabled", Name = UiStrings.TagDisabled, Icon = IconCatalog.ToggleEnabled },
        ];
    }
}
