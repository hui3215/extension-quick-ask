using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class WebSearchConfigListPage : ListPage
{
    private readonly AppServices _services;

    public WebSearchConfigListPage(AppServices services)
    {
        _services = services;
        Id = "quickask.page.websearch";
        Name = UiStrings.WebSearchListName;
        Title = UiStrings.WebSearchListTitle;
        Icon = IconCatalog.WebSearch;
        AccentColor = IconCatalog.WebSearchAccent;
        PlaceholderText = UiStrings.WebSearchListPlaceholder;
        ShowDetails = true;
    }

    public override IListItem[] GetItems()
    {
        _services.TaskManager.MarkSessionDismissed();
        var global = _services.SettingsManager.GetSnapshot();
        var activeEngineId = WebSearchEngineMetadata.NormalizeEngineId(global.WebSearchEngine);
        var configs = _services.Repository.GetAllWebSearchEngineConfigs();
        var cfgMap = new Dictionary<string, WebSearchEngineConfig>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in configs)
        {
            cfgMap[c.EngineId] = c;
        }

        var items = new List<IListItem>(WebSearchEngineMetadata.AllEngines.Count + 2);

        foreach (var desc in WebSearchEngineMetadata.AllEngines)
        {
            var cfg = cfgMap.TryGetValue(desc.EngineId, out var found)
                ? found
                : WebSearchEngineMetadata.CreateDefaultConfig(desc.EngineId);
            var isDefault = string.Equals(desc.EngineId, activeEngineId, StringComparison.OrdinalIgnoreCase);

            var tags = new List<ITag>(3);
            if (isDefault)
            {
                tags.Add(IconCatalog.CreateDefaultTag());
            }

            if (desc.IsFreeZeroKey)
            {
                tags.Add(IconCatalog.CreateSemanticTag(UiStrings.WebSearchTagZeroKey, IconCatalog.WebSearchAccent, IconCatalog.StreamingBackground));
            }
            else if (desc.RequiresApiKey)
            {
                if (cfg.HasApiKey)
                {
                    tags.Add(IconCatalog.CreateSemanticTag(UiStrings.WebSearchTagKeyConfigured, IconCatalog.UnreadColor, IconCatalog.UnreadBackground));
                }
                else
                {
                    tags.Add(new Tag(UiStrings.ProvTagMissingKey)
                    {
                        Foreground = IconCatalog.PausedColor,
                        Background = IconCatalog.PausedBackground,
                    });
                }
            }
            else if (desc.RequiresBaseUrl)
            {
                var hasUrl = !string.IsNullOrWhiteSpace(cfg.BaseUrl) && Uri.TryCreate(cfg.BaseUrl.Trim(), UriKind.Absolute, out _);
                tags.Add(hasUrl
                    ? IconCatalog.CreateSemanticTag(UiStrings.WebSearchTagSelfHosted, IconCatalog.PinnedColor, IconCatalog.PinnedBackground)
                    : new Tag(UiStrings.WebSearchTagNeedsUrl)
                    {
                        Foreground = IconCatalog.PausedColor,
                        Background = IconCatalog.PausedBackground,
                    });
            }

            var effectiveEndpoint = !string.IsNullOrWhiteSpace(cfg.BaseUrl) ? cfg.BaseUrl : desc.DefaultBaseUrl;
            var keyStatus = desc.IsFreeZeroKey
                ? UiStrings.WebSearchKeyZeroKeyDesc
                : cfg.HasApiKey
                    ? UiStrings.ProvFormKeySavedDpapi(cfg.ApiKeyHint ?? "••••")
                    : desc.RequiresApiKey
                        ? UiStrings.WebSearchKeyMissingDesc
                        : UiStrings.WebSearchKeyOptionalDesc;

            var body = new StringBuilder();
            body.Append(desc.Description).Append("\n\n");
            if (!string.IsNullOrWhiteSpace(effectiveEndpoint))
            {
                body.Append(UiStrings.WebSearchDetailEndpointPrefix).Append(effectiveEndpoint).Append("`\n");
            }

            body.Append(UiStrings.WebSearchDetailKeyPrefix).Append(keyStatus).Append('\n');
            body.Append(UiStrings.WebSearchDetailSwitchPrefix).Append(global.EnableWebSearchToolsInChat
                ? UiStrings.WebSearchGlobalOnDesc(global.WebSearchMaxResults)
                : UiStrings.WebSearchGlobalOffDesc);

            var capturedId = desc.EngineId;
            var capturedShort = desc.ShortName;
            var formPage = new WebSearchConfigFormPage(_services, capturedId, () => RaiseItemsChanged());

            var moreCommands = new List<IContextItem>
            {
                new CommandContextItem(new AnonymousCommand(() =>
                {
                    _services.SettingsManager.SetWebSearchEngine(capturedId);
                    RaiseItemsChanged();
                })
                {
                    Name = UiStrings.WebSearchSetDefaultCmd,
                    Icon = IconCatalog.CheckMark,
                    Result = CommandResult.ShowToast(new ToastArgs
                    {
                        Message = UiStrings.WebSearchSetDefaultToast(capturedShort),
                        Result = CommandResult.KeepOpen(),
                    }),
                })
                {
                    Title = UiStrings.WebSearchSetDefaultCmd,
                    Subtitle = UiStrings.WebSearchSetDefaultSub(capturedShort),
                },
                new CommandContextItem(new AnonymousCommand(() => RunQuickSearchTest(capturedId))
                {
                    Name = UiStrings.WebSearchTestCmd,
                    Icon = IconCatalog.TestConnection,
                    Result = CommandResult.KeepOpen(),
                })
                {
                    Title = UiStrings.WebSearchTestCmd,
                    Subtitle = UiStrings.WebSearchTestSub,
                    RequestedShortcut = KeyboardShortcuts.TestConnection,
                },
                new CommandContextItem(_services.SettingsManager.Settings.SettingsPage)
                {
                    Title = UiStrings.ProvOpenGlobalSettingsTitle,
                    Subtitle = UiStrings.WebSearchSettingsSub,
                    Icon = IconCatalog.Settings,
                },
            };

            var engineIcon = IconCatalog.GetWebSearchEngineIcon(desc.EngineId);
            items.Add(new ListItem(formPage)
            {
                Section = desc.IsFreeZeroKey ? UiStrings.WebSearchSectionFree : UiStrings.WebSearchSectionPro,
                Title = desc.DisplayName,
                Subtitle = desc.Subtitle,
                Icon = engineIcon,
                Tags = [.. tags],
                Details = new Details
                {
                    Title = desc.DisplayName,
                    HeroImage = engineIcon,
                    Body = body.ToString(),
                    Size = ContentSize.Medium,
                    Metadata =
                    [
                        new DetailsElement
                        {
                            Key = UiStrings.WebSearchMetaStatus,
                            Data = new DetailsTags { Tags = [.. tags] },
                        },
                    ],
                },
                MoreCommands = [.. moreCommands],
            });
        }

        items.Add(new ListItem(_services.SettingsManager.Settings.SettingsPage)
        {
            Section = UiStrings.WebSearchSectionGlobal,
            Title = UiStrings.WebSearchOpenSettingsRowTitle,
            Subtitle = global.EnableWebSearchToolsInChat
                ? UiStrings.WebSearchGlobalOnRowSub(global.WebSearchMaxResults)
                : UiStrings.WebSearchGlobalOffRowSub,
            Icon = IconCatalog.Settings,
        });

        return [.. items];
    }

    private void RunQuickSearchTest(string engineId)
    {
        var desc = WebSearchEngineMetadata.GetDescriptor(engineId);
        var statusMsg = new StatusMessage
        {
            Message = UiStrings.WebSearchTestingStatus(desc.ShortName),
            State = MessageState.Info,
            Progress = new ProgressState { IsIndeterminate = true },
        };
        ExtensionHost.ShowStatus(statusMsg, StatusContext.Page);

        _ = Task.Run(async () =>
        {
            try
            {
                var cfg = _services.Repository.GetWebSearchEngineConfig(engineId);
                var apiKey = !string.IsNullOrWhiteSpace(cfg.EncryptedApiKey)
                    ? _services.SecretProtector.Unprotect(cfg.EncryptedApiKey)
                    : string.Empty;
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                var result = await _services.WebSearchService.TestEngineAsync(
                    cfg,
                    apiKey,
                    _services.SettingsManager.GetSnapshot(),
                    _services.Repository,
                    cts.Token).ConfigureAwait(false);
                ExtensionHost.HideStatus(statusMsg);

                new ToastStatusMessage(new StatusMessage
                {
                    Message = result.Message,
                    State = result.Success ? MessageState.Success : MessageState.Error,
                }).Show();
            }
            catch (Exception ex)
            {
                ExtensionHost.HideStatus(statusMsg);
                new ToastStatusMessage(new StatusMessage
                {
                    Message = UiStrings.WebSearchTestExceptionToast(ex.Message),
                    State = MessageState.Error,
                }).Show();
            }
        });
    }
}
