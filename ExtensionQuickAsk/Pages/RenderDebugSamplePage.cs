using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Rendering;
using ExtensionQuickAsk.Core.Rendering.Mermaid;
using ExtensionQuickAsk.Core.Security;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Utilities;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

/// <summary>
/// Renders a corpus sample (built-in, custom file, or live clipboard) through the exact production
/// rendering pipeline with Compare Mode (New vs Legacy) and a live Diagnostics Card (Spec 12.7).
/// </summary>
internal sealed partial class RenderDebugSamplePage : ContentPage
{
    private readonly AppServices _services;
    private readonly RenderCorpusSample? _fixedSample;
    private readonly bool _isClipboardSource;
    private IContent[] _contentItems = [];
    private bool _compareMode;
    private bool _showLineNumbers = true;
    private RichBuildDiagnostics? _lastDiagnostics;
    private string _lastDiagnosticsText = string.Empty;

    public RenderDebugSamplePage(AppServices services, RenderCorpusSample sample)
    {
        _services = services;
        _fixedSample = sample;
        _isClipboardSource = false;

        Id = $"quickask.debug.sample.{sample.Id}";
        Name = sample.Title;
        Title = sample.Title;
        Icon = IconCatalog.CodeBlock;
        AccentColor = IconCatalog.WebSearchAccent;
    }

    private RenderDebugSamplePage(AppServices services)
    {
        _services = services;
        _fixedSample = null;
        _isClipboardSource = true;

        Id = "quickask.debug.clipboard";
        Name = UiStrings.RenderDebugClipboardItemTitle;
        Title = UiStrings.RenderDebugClipboardItemTitle;
        Icon = IconCatalog.Clipboard;
        AccentColor = IconCatalog.WebSearchAccent;
    }

    public static RenderDebugSamplePage CreateForClipboard(AppServices services) => new(services);

    public override IContent[] GetContent()
    {
        RebuildView();
        return _contentItems;
    }

    private void RebuildView()
    {
        var markdown = LoadSourceMarkdown();
        if (string.IsNullOrWhiteSpace(markdown))
        {
            _lastDiagnostics = null;
            _lastDiagnosticsText = string.Empty;
            _contentItems = [new MarkdownContent(UiStrings.RenderDebugClipboardEmptyMd)];
            BuildCommands();
            return;
        }

        // Preview using AllEnabled flags so developers can test new rendering even while global flags remain off
        var newFlags = RenderFeatureFlags.AllEnabled with { ShowCodeLineNumbers = _showLineNumbers };
        var fluentCodeOpts = new FluentCodeCardOptions(
            UseFluentDesign: true,
            ContainerStyle: "emphasis",
            CollapseThresholdLines: 24,
            ShowLineNumbers: _showLineNumbers,
            CopyIconUrl: _services.GetFluentIconUri("copy"));

        var demoCitations = BuildDemoCitationsIfApplicable();
        var (resolvedMarkdown, mermaidRenderLogs) = PreRenderMermaidBlocksForDebugger(markdown, newFlags);

        var (newItems, newDiag) = RichContentBuilder.BuildWithDiagnostics(
            _services,
            resolvedMarkdown,
            includeImageActionBars: true,
            flagsOverride: newFlags,
            codeCardOptionsOverride: fluentCodeOpts,
            collectPayloads: true,
            citationSources: demoCitations);

        _lastDiagnostics = newDiag;
        _lastDiagnosticsText = FormatDiagnosticsSummary(newDiag, mermaidRenderLogs, _services.RenderTelemetry);

        var combined = new List<IContent>(newItems.Count + 10);
        if (_compareMode)
        {
            combined.Add(new MarkdownContent(UiStrings.RenderDebugSectionCompareNew));
            AppendDemoInteractiveCardsIfApplicable(combined, demoCitations);
            combined.AddRange(newItems);
            AppendDemoCitationFooterIfApplicable(combined, demoCitations);
            combined.Add(new MarkdownContent(UiStrings.RenderDebugSectionCompareLegacy));

            var (legacyItems, _) = RichContentBuilder.BuildWithDiagnostics(
                _services,
                markdown,
                includeImageActionBars: true,
                flagsOverride: RenderFeatureFlags.Legacy,
                codeCardOptionsOverride: FluentCodeCardOptions.Legacy,
                collectPayloads: false);
            combined.AddRange(legacyItems);
        }
        else
        {
            AppendDemoInteractiveCardsIfApplicable(combined, demoCitations);
            combined.AddRange(newItems);
            AppendDemoCitationFooterIfApplicable(combined, demoCitations);
        }

        combined.Add(BuildDiagnosticCard(_lastDiagnosticsText));
        _contentItems = [.. combined];
        BuildCommands();
    }

    private string LoadSourceMarkdown()
    {
        if (_isClipboardSource)
        {
            ClipboardInspectionService.InvalidateCache();
            var snap = ClipboardInspectionService.Inspect(loadImageBytes: false);
            return snap.Text ?? string.Empty;
        }

        if (_fixedSample is null)
        {
            return string.Empty;
        }

        if (_fixedSample.IsCustom && !string.IsNullOrWhiteSpace(_fixedSample.SourceFilePath) && File.Exists(_fixedSample.SourceFilePath))
        {
            try
            {
                return File.ReadAllText(_fixedSample.SourceFilePath, Encoding.UTF8);
            }
            catch
            {
                return _fixedSample.Markdown;
            }
        }

        return _fixedSample.Markdown;
    }

    private void BuildCommands()
    {
        var cmds = new List<IContextItem>
        {
            new CommandContextItem(new AnonymousCommand(() =>
            {
                _compareMode = !_compareMode;
                RebuildView();
                RaiseItemsChanged(_contentItems.Length);
            })
            {
                Name = UiStrings.RenderDebugCmdToggleCompare(_compareMode),
                Icon = IconCatalog.SplitContext,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = UiStrings.RenderDebugCmdToggleCompare(_compareMode),
                Icon = IconCatalog.SplitContext,
            },
            new CommandContextItem(new AnonymousCommand(() =>
            {
                _showLineNumbers = !_showLineNumbers;
                RebuildView();
                RaiseItemsChanged(_contentItems.Length);
            })
            {
                Name = UiStrings.RenderDebugCmdToggleLineNumbers(_showLineNumbers),
                Icon = IconCatalog.CodeBlock,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = UiStrings.RenderDebugCmdToggleLineNumbers(_showLineNumbers),
                Icon = IconCatalog.CodeBlock,
            },
            new CommandContextItem(new AnonymousCommand(() => CopyCardJson())
            {
                Name = UiStrings.RenderDebugCmdCopyCardJson,
                Icon = IconCatalog.Copy,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = UiStrings.RenderDebugCmdCopyCardJson,
                Icon = IconCatalog.Copy,
            },
            new CommandContextItem(new AnonymousCommand(() => CopyDiagnostics())
            {
                Name = UiStrings.RenderDebugCmdCopyDiagnostics,
                Icon = IconCatalog.Clipboard,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = UiStrings.RenderDebugCmdCopyDiagnostics,
                Icon = IconCatalog.Clipboard,
            },
            new CommandContextItem(new AnonymousCommand(() =>
            {
                _services.MermaidRenderer.ClearCache();
                _services.MathRenderer.ClearCache();
                RebuildView();
                RaiseItemsChanged(_contentItems.Length);
            })
            {
                Name = _isClipboardSource ? UiStrings.RenderDebugCmdRefreshClipboard : UiStrings.RenderDebugCmdClearCacheRerender,
                Icon = IconCatalog.Regenerate,
                Result = CommandResult.ShowToast(new ToastArgs
                {
                    Message = UiStrings.RenderDebugCachesClearedToast,
                    Result = CommandResult.KeepOpen(),
                }),
            })
            {
                Title = _isClipboardSource ? UiStrings.RenderDebugCmdRefreshClipboard : UiStrings.RenderDebugCmdClearCacheRerender,
                Icon = IconCatalog.Regenerate,
            },
        };

        Commands = [.. cmds];
    }

    private void CopyCardJson()
    {
        if (_lastDiagnostics is null || _lastDiagnostics.AdaptiveCardJsonPayloads.Count == 0)
        {
            return;
        }

        var joined = string.Join("\n\n", _lastDiagnostics.AdaptiveCardJsonPayloads);
        ClipboardHelper.SetText(joined);
    }

    private void CopyDiagnostics()
    {
        if (!string.IsNullOrEmpty(_lastDiagnosticsText))
        {
            ClipboardHelper.SetText(_lastDiagnosticsText);
        }
    }

    private static string FormatDiagnosticsSummary(
        RichBuildDiagnostics d,
        List<string> mermaidRenderLogs,
        RenderTelemetryService telemetry)
    {
        var sb = new StringBuilder(1024);
        sb.AppendLine(string.Create(
            CultureInfo.InvariantCulture,
            $"Timing: normalize={d.NormalizeMs:F2}ms | linkSanitize={d.SanitizeMs:F2}ms | build={d.SegmentAndBuildMs:F2}ms"));
        sb.AppendLine(string.Create(
            CultureInfo.InvariantCulture,
            $"Content: total={d.TotalContentCount} (ProseAC={d.AdaptiveProseCardCount}/{d.AdaptiveElementCount} el, Fallback={d.FallbackBlockCount}, Markdown={d.MarkdownSegmentCount}, CodeCard={d.CodeCardCount}, ImageBar={d.ImageActionBarCount}) | AC JSON={d.TotalAdaptiveCardJsonBytes:N0} B"));

        var n = d.NormalizationStats;
        sb.AppendLine(string.Create(
            CultureInfo.InvariantCulture,
            $"Normalizer: mathDelims={n.MathDelimitersConverted}, inlineMath={n.InlineMathConverted}, html={n.HtmlTagsDowngraded}, listIndent={n.ListLinesNormalized}, softBreaks={n.SoftBreaksJoined}"));

        var blockedLinks = 0;
        var rewrittenLinks = 0;
        foreach (var l in d.LinkDiagnostics)
        {
            if (l.Decision == SafeLinkDecision.Blocked)
            {
                blockedLinks++;
            }
            else if (l.Decision == SafeLinkDecision.Rewritten)
            {
                rewrittenLinks++;
            }
        }

        sb.AppendLine(string.Create(
            CultureInfo.InvariantCulture,
            $"SafeLinkPolicy: blocked={blockedLinks}, rewritten={rewrittenLinks}"));
        foreach (var l in d.LinkDiagnostics)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"  - [{l.Decision}] {l.OriginalUrl}{(l.Reason is not null ? $" ({l.Reason})" : string.Empty)}");
        }

        if (d.MermaidConfigDiagnostics.Count > 0)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"MermaidConfigWhitelist: blocks={d.MermaidConfigDiagnostics.Count}");
            foreach (var mb in d.MermaidConfigDiagnostics)
            {
                var c = mb.Config;
                sb.AppendLine(CultureInfo.InvariantCulture, $"  - Block #{mb.BlockIndex}: layout={c.Layout}, look={c.Look}, themeVars={c.ThemeVariables.Count}, diagramOpts={c.DiagramOptions.Count}, ignored={c.IgnoredEntries.Count}");
                foreach (var ign in c.IgnoredEntries)
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"      ignored: {ign.Path} ({ign.Reason})");
                }
            }
        }

        if (mermaidRenderLogs.Count > 0)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"NativeMermaidEngine ({NativeMermaidEngine.EngineVersion}): blocks={mermaidRenderLogs.Count}");
            foreach (var entry in mermaidRenderLogs)
            {
                sb.AppendLine(entry);
            }
        }

        var stats = telemetry.GetSnapshot();
        if (stats.Count > 0)
        {
            sb.AppendLine("Session Telemetry:");
            foreach (var s in stats)
            {
                sb.AppendLine(
                    CultureInfo.InvariantCulture,
                    $"  - {s.DiagramType}: ok={s.SuccessCount}, fail={s.FailureCount}, lenient={s.LenientRepairCount}, onlineFallback={s.OnlineFallbackCount}, avg={s.AverageElapsedMs:F1}ms");
            }
        }

        return sb.ToString().TrimEnd();
    }

    private (string Markdown, List<string> RenderLogs) PreRenderMermaidBlocksForDebugger(string markdown, RenderFeatureFlags flags)
    {
        var logs = new List<string>();
        if (!flags.EnableNativeMermaidEngine || !markdown.Contains("```mermaid", StringComparison.OrdinalIgnoreCase))
        {
            return (markdown, logs);
        }

        var isDark = SystemThemeDetector.IsSystemDarkTheme();
        var cacheDir = Path.Combine(_services.RenderDebugExportDirectory, "_mermaid_preview_cache");
        Directory.CreateDirectory(cacheDir);

        var sb = new StringBuilder(markdown.Length + 256);
        var lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var i = 0;
        var blockIndex = 0;

        while (i < lines.Length)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.StartsWith("```mermaid", StringComparison.OrdinalIgnoreCase))
            {
                var startLine = i;
                i++;
                var codeSb = new StringBuilder();
                while (i < lines.Length && !lines[i].Trim().StartsWith("```", StringComparison.Ordinal))
                {
                    if (codeSb.Length > 0)
                    {
                        codeSb.Append('\n');
                    }

                    codeSb.Append(lines[i]);
                    i++;
                }

                if (i < lines.Length)
                {
                    i++; // skip closing fence
                }

                blockIndex++;
                var src = codeSb.ToString();
                var res = _services.NativeMermaidEngine.Render(src, isDark, enableLenientMode: flags.EnableMermaidLenientMode, dpiScale: 2.0f);
                var pngBytes = res.Success ? res.PngBytes : res.ErrorCardPngBytes;
                if (pngBytes is { Length: > 100 })
                {
                    var fileName = string.Create(CultureInfo.InvariantCulture, $"dbg_{(_fixedSample?.Id ?? "clip")}_{blockIndex}_{(isDark ? "d" : "l")}.png");
                    var fullPath = Path.Combine(cacheDir, fileName);
                    File.WriteAllBytes(fullPath, pngBytes);
                    var uri = new Uri(fullPath, UriKind.Absolute).AbsoluteUri;
                    sb.AppendLine(CultureInfo.InvariantCulture, $"![{res.AccessibleAltText}]({uri}?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=680)");
                    if (res.WasLenientRepaired && res.RepairResult is not null)
                    {
                        sb.AppendLine(CultureInfo.InvariantCulture, $"> _{res.RepairResult.FormatNotice()}_");
                    }

                    sb.AppendLine();
                }
                else
                {
                    // Keep original block if unable to generate image
                    for (var k = startLine; k < i; k++)
                    {
                        sb.AppendLine(lines[k]);
                    }
                }

                var cfgSuffix = res.Config.IgnoredEntries.Count > 0
                    ? $" | configIgnored={res.Config.IgnoredEntries.Count}"
                    : string.Empty;
                var repairSuffix = res.WasLenientRepaired && res.RepairResult is not null
                    ? $" | REPAIRED ({res.RepairResult.Edits.Count} edits: {string.Join(", ", res.RepairResult.Edits.Select(static e => e.RuleId).Distinct())})"
                    : string.Empty;
                var errSuffix = !res.Success && res.ErrorMessage is not null ? $" | ERROR: {res.ErrorMessage}" : string.Empty;
                logs.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"  - Block #{blockIndex}: type={res.DiagramType}, family={res.Family}, ok={res.Success}, {res.ElapsedMs:F1}ms{cfgSuffix}{repairSuffix}{errSuffix}"));
                continue;
            }

            sb.AppendLine(lines[i]);
            i++;
        }

        return (sb.ToString(), logs);
    }

    private static DiagnosticFormContent BuildDiagnosticCard(string diagnosticsBody)
    {
        var templateBuffer = new ArrayBufferWriter<byte>(1024);
        var dataBuffer = new ArrayBufferWriter<byte>(Math.Max(256, diagnosticsBody.Length + 128));

        using (var tw = new Utf8JsonWriter(templateBuffer, FluentCardBuilder.RelaxedWriterOptions))
        {
            FluentCardBuilder.WriteCardStart(tw);
            FluentCardBuilder.WriteFluentContainerStart(tw, style: "emphasis", roundedCorners: true, showBorder: true, spacing: "large");

            tw.WriteStartObject();
            tw.WriteString("type", "RichTextBlock");
            tw.WriteStartArray("inlines");
            tw.WriteStartObject();
            tw.WriteString("type", "TextRun");
            tw.WriteString("text", "${title}");
            tw.WriteString("size", "small");
            tw.WriteString("weight", "bolder");
            tw.WriteString("color", "accent");
            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();

            tw.WriteStartObject();
            tw.WriteString("type", "RichTextBlock");
            tw.WriteBoolean("separator", true);
            tw.WriteString("spacing", "small");
            tw.WriteStartArray("inlines");
            tw.WriteStartObject();
            tw.WriteString("type", "TextRun");
            tw.WriteString("text", "${body}");
            tw.WriteString("fontType", "monospace");
            tw.WriteString("size", "small");
            tw.WriteBoolean("isSubtle", true);
            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();

            FluentCardBuilder.WriteFluentContainerEnd(tw);
            FluentCardBuilder.WriteCardEnd(tw);
        }

        using (var dw = new Utf8JsonWriter(dataBuffer, FluentCardBuilder.RelaxedWriterOptions))
        {
            dw.WriteStartObject();
            dw.WriteString("title", UiStrings.RenderDebugDiagCardTitle);
            dw.WriteString("body", diagnosticsBody);
            dw.WriteEndObject();
        }

        return new DiagnosticFormContent(
            Encoding.UTF8.GetString(templateBuffer.WrittenSpan),
            Encoding.UTF8.GetString(dataBuffer.WrittenSpan));
    }

    private IReadOnlyList<CitationSource>? BuildDemoCitationsIfApplicable()
    {
        if (_fixedSample is null || !string.Equals(_fixedSample.Id, "10-reasoning-and-citations", StringComparison.Ordinal))
        {
            return null;
        }

        return
        [
            new CitationSource(1, "PowerToys Command Palette Overview", "https://learn.microsoft.com/windows/powertoys/command-palette/overview", "learn.microsoft.com"),
            new CitationSource(2, "Adaptive Cards Schema Explorer 1.5", "https://adaptivecards.io/explorer/", "adaptivecards.io"),
            new CitationSource(3, "Fluent 2 Design System", "https://fluent2.microsoft.design/", "fluent2.microsoft.design"),
            new CitationSource(4, "Markdig GitHub Repository", "https://github.com/xoofx/markdig", "github.com"),
            new CitationSource(5, "Mermaid Official Documentation", "https://mermaid.js.org/", "mermaid.js.org"),
        ];
    }

    private void AppendDemoInteractiveCardsIfApplicable(List<IContent> target, IReadOnlyList<CitationSource>? demoCitations)
    {
        if (demoCitations is null)
        {
            return;
        }

        const string sampleReasoning = "1. Check PowerToys Command Palette Adaptive Card 1.5 host support.\n2. Confirm RichTextBlock keeps user text literal (no double Markdown parsing).\n3. Validate Fluent 2 semantic colors in Light and Dark themes.\n4. Enforce http/https/mailto whitelist on all outbound actions.";
        target.Add(new ReasoningPanelFormContent(
            _services,
            messageId: -10,
            rawReasoning: sampleReasoning,
            elapsedSeconds: 12.0,
            isExpanded: false,
            bulbIconUrl: _services.GetFluentIconUri("bulb"),
            chevronDownUrl: _services.GetFluentIconUri("chevron_down"),
            chevronUpUrl: _services.GetFluentIconUri("chevron_up")));
    }

    private void AppendDemoCitationFooterIfApplicable(List<IContent> target, IReadOnlyList<CitationSource>? demoCitations)
    {
        if (demoCitations is null || demoCitations.Count == 0)
        {
            return;
        }

        var global = _services.SettingsManager.GetSnapshot();
        var payload = CitationSourcesCardBuilder.Build(
            demoCitations,
            allowRemoteFavicons: global.AllowRemoteImageLoading,
            fallbackGlobeIconUrl: _services.GetFluentIconUri("globe"));
        if (payload is not null)
        {
            target.Add(new CitationSourcesFormContent(payload));
        }
    }

    private sealed partial class DiagnosticFormContent : FormContent
    {
        public DiagnosticFormContent(string templateJson, string dataJson)
        {
            TemplateJson = templateJson;
            DataJson = dataJson;
        }

        public override ICommandResult SubmitForm(string inputs, string data) => CommandResult.KeepOpen();
    }
}
