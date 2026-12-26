using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExtensionQuickAsk.Core.Rendering;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

/// <summary>
/// Developer Render Debugger list page (Spec 12.7).
/// Hosts M0 CmdPal capability probes, live clipboard rendering, shared built-in RenderCorpus fixtures,
/// user custom .md samples, and local batch export.
/// </summary>
internal sealed partial class RenderDebuggerPage : DynamicListPage
{
    private readonly AppServices _services;
    private readonly CmdPalCapabilityProbePage _probesPage;
    private readonly RenderDebugSamplePage _clipboardPage;
    private RenderDebugFilters _filters;

    public RenderDebuggerPage(AppServices services)
    {
        _services = services;
        _probesPage = new CmdPalCapabilityProbePage(services);
        _clipboardPage = RenderDebugSamplePage.CreateForClipboard(services);

        Id = "quickask.page.render-debugger";
        Name = UiStrings.TopRenderDebuggerTitle;
        Title = UiStrings.RenderDebuggerPageTitle;
        Icon = IconCatalog.Tools;
        AccentColor = IconCatalog.WebSearchAccent;
        PlaceholderText = UiStrings.RenderDebuggerPlaceholder;
        ShowDetails = false;

        _filters = new RenderDebugFilters();
        _filters.PropChanged += (_, _) => RaiseItemsChanged();
        Filters = _filters;
    }

    internal void RefreshLocalizedChrome()
    {
        Name = UiStrings.TopRenderDebuggerTitle;
        Title = UiStrings.RenderDebuggerPageTitle;
        PlaceholderText = UiStrings.RenderDebuggerPlaceholder;
        var current = _filters.CurrentFilterId;
        _filters = new RenderDebugFilters(current);
        _filters.PropChanged += (_, _) => RaiseItemsChanged();
        Filters = _filters;
        RaiseItemsChanged();
    }

    public override void UpdateSearchText(string oldSearch, string newSearch) => RaiseItemsChanged();

    public override IListItem[] GetItems()
    {
        _services.TaskManager.MarkSessionDismissed();
        var query = SearchText?.Trim() ?? string.Empty;
        var filter = _filters.CurrentFilterId ?? "all";
        var items = new List<IListItem>(20);

        if (filter is "all" or "probes")
        {
            TryAddIfMatches(
                items,
                new ListItem(_probesPage)
                {
                    Title = UiStrings.RenderDebugProbesItemTitle,
                    Subtitle = UiStrings.RenderDebugProbesItemSubtitle,
                    Icon = IconCatalog.TestConnection,
                    Tags = [new Tag("M0")],
                },
                query);

            TryAddIfMatches(
                items,
                new ListItem(_clipboardPage)
                {
                    Title = UiStrings.RenderDebugClipboardItemTitle,
                    Subtitle = UiStrings.RenderDebugClipboardItemSubtitle,
                    Icon = IconCatalog.Clipboard,
                },
                query);

            TryAddIfMatches(
                items,
                new ListItem(new AnonymousCommand(OpenCustomSamplesFolder)
                {
                    Name = UiStrings.RenderDebugOpenCustomFolderTitle,
                    Icon = IconCatalog.AttachFile,
                    Result = CommandResult.KeepOpen(),
                })
                {
                    Title = UiStrings.RenderDebugOpenCustomFolderTitle,
                    Subtitle = UiStrings.RenderDebugOpenCustomFolderSubtitle(_services.RenderCorpusCustomDirectory),
                    Icon = IconCatalog.AttachFile,
                },
                query);

            TryAddIfMatches(
                items,
                new ListItem(new BatchExportCommand(_services))
                {
                    Title = UiStrings.RenderDebugBatchExportTitle,
                    Subtitle = UiStrings.RenderDebugBatchExportSubtitle,
                    Icon = IconCatalog.Export,
                },
                query);
        }

        var builtIn = RenderCorpusRepository.LoadBuiltInSamples();
        foreach (var sample in builtIn)
        {
            if (!MatchesCategoryFilter(sample, filter))
            {
                continue;
            }

            var samplePage = new RenderDebugSamplePage(_services, sample);
            TryAddIfMatches(
                items,
                new ListItem(samplePage)
                {
                    Title = sample.Title,
                    Subtitle = sample.Description,
                    Icon = IconCatalog.CodeBlock,
                    Tags = [new Tag(sample.Category)],
                },
                query);
        }

        if (filter is "all" or "custom")
        {
            var customSamples = RenderCorpusRepository.LoadCustomSamples(_services.RenderCorpusCustomDirectory);
            foreach (var custom in customSamples)
            {
                var samplePage = new RenderDebugSamplePage(_services, custom);
                TryAddIfMatches(
                    items,
                    new ListItem(samplePage)
                    {
                        Title = custom.Title,
                        Subtitle = custom.Description,
                        Icon = IconCatalog.AttachFile,
                        Tags = [new Tag(custom.Category)],
                    },
                    query);
            }
        }

        return [.. items];
    }

    private void OpenCustomSamplesFolder()
    {
        try
        {
            Directory.CreateDirectory(_services.RenderCorpusCustomDirectory);
            _ = ImageActionService.OpenDirectory(_services.RenderCorpusCustomDirectory);
        }
        catch
        {
        }
    }

    private static bool MatchesCategoryFilter(RenderCorpusSample sample, string filter) => filter switch
    {
        "all" => true,
        "markdown" => sample.Id.StartsWith("01-", StringComparison.Ordinal) ||
                      sample.Id.StartsWith("02-", StringComparison.Ordinal) ||
                      sample.Id.StartsWith("03-", StringComparison.Ordinal) ||
                      sample.Id.StartsWith("04-", StringComparison.Ordinal) ||
                      sample.Id.StartsWith("10-", StringComparison.Ordinal) ||
                      sample.Id.StartsWith("11-", StringComparison.Ordinal),
        "math_sec" => sample.Id.StartsWith("05-", StringComparison.Ordinal) ||
                      sample.Id.StartsWith("06-", StringComparison.Ordinal),
        "mermaid" => sample.Id.StartsWith("07-", StringComparison.Ordinal) ||
                     sample.Id.StartsWith("08-", StringComparison.Ordinal) ||
                     sample.Id.StartsWith("09-", StringComparison.Ordinal),
        "custom" => sample.IsCustom,
        _ => false,
    };

    private static void TryAddIfMatches(List<IListItem> target, ListItem item, string query)
    {
        if (string.IsNullOrWhiteSpace(query) ||
            item.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            item.Subtitle.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            target.Add(item);
        }
    }

    private sealed partial class BatchExportCommand : InvokableCommand
    {
        private readonly AppServices _services;

        public BatchExportCommand(AppServices services)
        {
            _services = services;
            Name = UiStrings.RenderDebugBatchExportTitle;
            Icon = IconCatalog.Export;
        }

        public override ICommandResult Invoke()
        {
            try
            {
                var samples = RenderCorpusRepository.LoadBuiltInSamples()
                    .Concat(RenderCorpusRepository.LoadCustomSamples(_services.RenderCorpusCustomDirectory))
                    .ToList();
                var result = RenderDebugExporter.ExportSamples(samples, _services.RenderDebugExportDirectory);
                _ = ImageActionService.OpenDirectory(result.OutputDirectory);
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = UiStrings.RenderDebugExportSuccessToast(result.SampleCount, result.FilesWritten),
                    Result = CommandResult.KeepOpen(),
                });
            }
            catch (Exception ex)
            {
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = UiStrings.RenderDebugExportFailedToast(ex.Message),
                    Result = CommandResult.KeepOpen(),
                });
            }
        }
    }

    private sealed partial class RenderDebugFilters : Filters
    {
        public RenderDebugFilters(string? initialFilter = null)
        {
            CurrentFilterId = string.IsNullOrWhiteSpace(initialFilter) ? "all" : initialFilter;
        }

        public override IFilterItem[] GetFilters() =>
        [
            new Filter { Id = "all", Name = UiStrings.RenderDebugFilterAll },
            new Filter { Id = "probes", Name = UiStrings.RenderDebugFilterProbes },
            new Filter { Id = "markdown", Name = UiStrings.RenderDebugFilterMarkdown },
            new Filter { Id = "math_sec", Name = UiStrings.RenderDebugFilterMathSecurity },
            new Filter { Id = "mermaid", Name = UiStrings.RenderDebugFilterMermaid },
            new Filter { Id = "custom", Name = UiStrings.RenderDebugFilterCustom },
        ];
    }
}
