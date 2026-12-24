using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using ExtensionQuickAsk.Core.Rendering.CodeBlocks;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Utilities;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

/// <summary>
/// Stateful pure-native Adaptive Card 1.5 VitePress Mac Code Group (<c>::: code-group</c>)
/// with live in-place tab switching, directly selectable native <c>RichTextBlock</c> code tabs,
/// clean code Copy, native <c>Action.ToggleVisibility</c> collapse, and native <c>Image</c> rendering
/// for <c>md:img</c> tabs.
/// </summary>
internal sealed partial class VitePressCodeGroupFormContent : FormContent
{
    private readonly AppServices _services;
    private readonly IReadOnlyList<CodeGroupTabItem> _tabs;
    private readonly bool _defaultShowLineNumbers;
    private readonly int _collapseThresholdLines;
    private int _activeTabIndex;
    private string? _activeEmbeddedImagePath;

    public VitePressCodeGroupFormContent(
        AppServices services,
        IReadOnlyList<CodeGroupTabItem> tabs,
        bool defaultShowLineNumbers = true,
        int collapseThresholdLines = VitePressCodeCardBuilder.DefaultCollapseThresholdLines)
    {
        _services = services;
        _tabs = tabs;
        _defaultShowLineNumbers = defaultShowLineNumbers;
        _collapseThresholdLines = collapseThresholdLines;

        RebuildPayload();
    }

    public int ActiveTabIndex => _activeTabIndex;

    public int TabCount => _tabs.Count;

    public int PayloadJsonBytes { get; private set; }

    public override ICommandResult SubmitForm(string inputs, string data)
    {
        var (action, tabArg) = ParseSubmitPayload(data);
        return action switch
        {
            "select_tab" => SelectTabInPlace(tabArg),
            "open_image" => OpenActiveImage(),
            "copy" => CopyActiveTabCode(),
            _ => CommandResult.KeepOpen(),
        };
    }

    private CommandResult SelectTabInPlace(int requestedTab)
    {
        if (_tabs.Count == 0)
        {
            return CommandResult.KeepOpen();
        }

        var nextIndex = Math.Clamp(requestedTab, 0, _tabs.Count - 1);
        if (nextIndex == _activeTabIndex)
        {
            return CommandResult.KeepOpen();
        }

        _activeTabIndex = nextIndex;
        RebuildPayload();
        return CommandResult.KeepOpen();
    }

    private ICommandResult CopyActiveTabCode()
    {
        if (_tabs.Count == 0)
        {
            return CommandResult.KeepOpen();
        }

        var active = _tabs[Math.Clamp(_activeTabIndex, 0, _tabs.Count - 1)];
        if (active.CodeBlock is null)
        {
            return CommandResult.KeepOpen();
        }

        return SessionCommandBuilder.CopyTextWithSettingsFeedback(
            _services,
            active.CodeBlock.CleanCode,
            UiStrings.CodeBlockCopiedToast(active.CodeBlock.LanguageLabel, active.CodeBlock.LineCount));
    }

    private ICommandResult OpenActiveImage()
    {
        if (!string.IsNullOrWhiteSpace(_activeEmbeddedImagePath) && File.Exists(_activeEmbeddedImagePath))
        {
            return ImageActionService.OpenLocalImage(_activeEmbeddedImagePath);
        }

        return CommandResult.KeepOpen();
    }

    private void RebuildPayload()
    {
        if (_tabs.Count == 0)
        {
            TemplateJson = "{}";
            DataJson = "{}";
            PayloadJsonBytes = 4;
            return;
        }

        var clampedIdx = Math.Clamp(_activeTabIndex, 0, _tabs.Count - 1);
        var activeTab = _tabs[clampedIdx];
        _activeEmbeddedImagePath = activeTab.IsImageTab ? ResolveEmbeddedImageLocalPath(activeTab) : null;
        var resolvedImageFileUri = !string.IsNullOrWhiteSpace(_activeEmbeddedImagePath) && File.Exists(_activeEmbeddedImagePath)
            ? new Uri(_activeEmbeddedImagePath, UriKind.Absolute).AbsoluteUri
            : null;

        var payload = VitePressCodeCardBuilder.BuildCodeGroup(
            _tabs,
            clampedIdx,
            new VitePressCodeCardOptions(
                IsDark: SystemThemeDetector.IsSystemDarkTheme(),
                DefaultShowLineNumbers: _defaultShowLineNumbers,
                CollapseThresholdLines: _collapseThresholdLines,
                AssetStore: _services.VitePressAssets),
            resolvedImageFileUri: resolvedImageFileUri);

        TemplateJson = payload.TemplateJson;
        DataJson = payload.DataJson;
        PayloadJsonBytes = TemplateJson.Length + DataJson.Length;
    }

    private string? ResolveEmbeddedImageLocalPath(CodeGroupTabItem tab)
    {
        if (!tab.IsImageTab || string.IsNullOrWhiteSpace(tab.ImageUrl))
        {
            return null;
        }

        var url = tab.ImageUrl.Trim();
        if (url.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
        {
            var saved = _services.DataUriImageCache.MaterializeDataUri(url);
            return !string.IsNullOrWhiteSpace(saved) && File.Exists(saved) ? saved : null;
        }

        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            if (uri.IsFile && File.Exists(uri.LocalPath))
            {
                return uri.LocalPath;
            }

            if (uri.Scheme is "http" or "https")
            {
                var resolution = _services.RemoteImageCache.ResolveOrQueue(
                    new RemoteImageRequest(url, tab.ImageAltText ?? tab.TabTitle, WidthHint: null, HeightHint: null, IsCompactContext: false));
                if (resolution.State == RemoteImageLoadState.Ready &&
                    !string.IsNullOrWhiteSpace(resolution.LocalFilePath) &&
                    File.Exists(resolution.LocalFilePath))
                {
                    return resolution.LocalFilePath;
                }

                if (!string.IsNullOrWhiteSpace(resolution.PlaceholderFilePath) &&
                    File.Exists(resolution.PlaceholderFilePath))
                {
                    return resolution.PlaceholderFilePath;
                }
            }
        }
        else if (File.Exists(url))
        {
            return Path.GetFullPath(url);
        }

        return null;
    }

    private static (string Action, int TabIndex) ParseSubmitPayload(string? data)
    {
        if (string.IsNullOrWhiteSpace(data))
        {
            return ("copy", 0);
        }

        try
        {
            using var doc = JsonDocument.Parse(data);
            var root = doc.RootElement;
            var action = root.TryGetProperty("action", out var actProp) && actProp.ValueKind == JsonValueKind.String
                ? actProp.GetString() ?? "copy"
                : "copy";

            var tabIndex = 0;
            if (root.TryGetProperty("tab", out var tabProp))
            {
                if (tabProp.ValueKind == JsonValueKind.Number && tabProp.TryGetInt32(out var num))
                {
                    tabIndex = num;
                }
                else if (tabProp.ValueKind == JsonValueKind.String &&
                         int.TryParse(tabProp.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                {
                    tabIndex = parsed;
                }
            }

            return (action, tabIndex);
        }
        catch (JsonException)
        {
            return ("copy", 0);
        }
    }
}
