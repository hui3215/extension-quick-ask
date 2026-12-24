using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Rendering;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Utilities;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

/// <summary>
/// Interactive M0 host capability probe page inside PowerToys Command Palette (Spec §8 M0).
/// Tests card surfaces, TextBlock vs RichTextBlock escaping, all 7 semantic colors, ToggleVisibility,
/// Container.selectAction, live in-place SubmitForm refresh, blockquote/table layouts, local file:// media,
/// and code line-number alignment / collapse.
/// </summary>
internal sealed partial class CmdPalCapabilityProbePage : ContentPage
{
    private readonly AppServices _services;
    private IContent[] _contentItems = [];
    private int _submitCounter;
    private ProbeInteractiveFormContent? _interactiveCard;

    public CmdPalCapabilityProbePage(AppServices services)
    {
        _services = services;
        Id = "quickask.debug.cmdpal-probes";
        Name = CoreStrings.ProbeHeaderTitle;
        Title = CoreStrings.ProbeHeaderTitle;
        Icon = IconCatalog.TestConnection;
        AccentColor = IconCatalog.WebSearchAccent;
    }

    public override IContent[] GetContent()
    {
        RebuildProbes();
        BuildCommands();
        return _contentItems;
    }

    private void RebuildProbes()
    {
        var localProbePngUri = EnsureProbePngFileUri();
        var probes = CmdPalCapabilityProbeBuilder.BuildAllProbes(_submitCounter, localProbePngUri);
        var items = new List<IContent>(probes.Count);

        foreach (var probe in probes)
        {
            if (string.Equals(probe.Id, "probe-4-interactive", StringComparison.Ordinal))
            {
                _interactiveCard = new ProbeInteractiveFormContent(probe, OnInteractiveProbeSubmitted);
                items.Add(_interactiveCard);
            }
            else
            {
                items.Add(new StaticProbeFormContent(probe));
            }
        }

        _contentItems = [.. items];
    }

    private void BuildCommands()
    {
        Commands =
        [
            new CommandContextItem(new AnonymousCommand(() =>
            {
                _submitCounter = 0;
                RebuildProbes();
                RaiseItemsChanged(_contentItems.Length);
            })
            {
                Name = UiStrings.RenderDebugCmdClearCacheRerender,
                Icon = IconCatalog.Regenerate,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = UiStrings.RenderDebugCmdClearCacheRerender,
                Icon = IconCatalog.Regenerate,
            },
        ];
    }

    private CommandResult OnInteractiveProbeSubmitted(string data)
    {
        _submitCounter++;
        var source = "button";
        if (!string.IsNullOrWhiteSpace(data))
        {
            try
            {
                using var doc = JsonDocument.Parse(data);
                if (doc.RootElement.TryGetProperty("source", out var srcProp) && srcProp.ValueKind == JsonValueKind.String)
                {
                    source = srcProp.GetString() ?? "button";
                }
            }
            catch (JsonException)
            {
            }
        }

        // Test Spec §11.1 #2: mutate TemplateJson & DataJson IN-PLACE on the existing FormContent instance
        if (_interactiveCard is not null)
        {
            var updated = CmdPalCapabilityProbeBuilder.BuildInteractiveRefreshProbe(_submitCounter);
            _interactiveCard.UpdateInPlace(updated);
        }

        return CommandResult.ShowToast(new ToastArgs
        {
            Message = UiStrings.RenderDebugProbeCounterToast(_submitCounter, source),
            Result = CommandResult.KeepOpen(),
        });
    }

    private string? EnsureProbePngFileUri()
    {
        try
        {
            var dir = Path.Combine(_services.RenderDebugExportDirectory, "_probe_cache");
            Directory.CreateDirectory(dir);
            var isDark = SystemThemeDetector.IsSystemDarkTheme();
            var filePath = Path.Combine(dir, isDark ? "probe_local_dark.png" : "probe_local_light.png");
            if (!File.Exists(filePath))
            {
                var pngBytes = ImagePlaceholderRenderer.RenderPng(
                    logicalWidth: 260,
                    logicalHeight: 96,
                    isDark: isDark,
                    isError: false,
                    altText: "Local Canvas PNG",
                    host: "M0 file:// PNG Probe",
                    dpiScale: 2.0f);
                File.WriteAllBytes(filePath, pngBytes);
            }

            return new Uri(filePath, UriKind.Absolute).AbsoluteUri;
        }
        catch
        {
            return null;
        }
    }

    private sealed partial class StaticProbeFormContent : FormContent
    {
        public StaticProbeFormContent(CapabilityProbeCard probe)
        {
            TemplateJson = probe.TemplateJson;
            DataJson = probe.DataJson;
        }

        public override ICommandResult SubmitForm(string inputs, string data) =>
            CommandResult.ShowToast(new ToastArgs
            {
                Message = UiStrings.RenderDebugProbeNoopToast,
                Result = CommandResult.KeepOpen(),
            });
    }

    private sealed partial class ProbeInteractiveFormContent : FormContent
    {
        private readonly Func<string, ICommandResult> _onSubmit;

        public ProbeInteractiveFormContent(CapabilityProbeCard probe, Func<string, ICommandResult> onSubmit)
        {
            _onSubmit = onSubmit;
            TemplateJson = probe.TemplateJson;
            DataJson = probe.DataJson;
        }

        public void UpdateInPlace(CapabilityProbeCard updated)
        {
            TemplateJson = updated.TemplateJson;
            DataJson = updated.DataJson;
        }

        public override ICommandResult SubmitForm(string inputs, string data) => _onSubmit(data);
    }
}
