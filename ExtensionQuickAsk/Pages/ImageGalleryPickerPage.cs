using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class ImageGalleryPickerPage : DynamicListPage
{
    private readonly AppServices _services;
    private readonly IReadOnlyList<ExtractedMarkdownImage> _images;

    public ImageGalleryPickerPage(
        AppServices services,
        IReadOnlyList<ExtractedMarkdownImage> images,
        string contextTitle)
    {
        _services = services;
        _images = images;

        Id = $"quickask.imagepicker.{Guid.NewGuid():N}";
        Name = UiStrings.ImagePickerName;
        Title = UiStrings.ImagePickerTitle(IconCatalog.FormatShortTitle(contextTitle, 16), _images.Count);
        Icon = IconCatalog.AttachImage;
        PlaceholderText = UiStrings.ImagePickerPlaceholder;
        ShowDetails = true;
        AccentColor = IconCatalog.StreamingColor;

        EmptyContent = new CommandItem(new AnonymousCommand(null)
        {
            Name = UiStrings.CommonBack,
            Result = CommandResult.GoBack(),
        })
        {
            Title = UiStrings.ImagePickerEmptyTitle,
            Subtitle = UiStrings.CodePickerEmptySub,
            Icon = IconCatalog.AttachImage,
        };
    }

    public override void UpdateSearchText(string oldSearch, string newSearch) => RaiseItemsChanged();

    public override IListItem[] GetItems()
    {
        _services.TaskManager.MarkSessionDismissed();
        var query = SearchText?.Trim() ?? string.Empty;
        var filtered = string.IsNullOrWhiteSpace(query)
            ? _images
            : _images.Where(img => MatchesQuery(img, query)).ToList();

        var items = new List<IListItem>(filtered.Count);
        foreach (var img in filtered)
        {
            items.Add(BuildImageListItem(img));
        }

        return [.. items];
    }

    private static bool MatchesQuery(ExtractedMarkdownImage img, string query) =>
        img.AltText.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        ImageActionCardBuilder.BuildDisplayTitle(img).Contains(query, StringComparison.OrdinalIgnoreCase) ||
        ImageActionCardBuilder.FormatSourceKindLabel(img.SourceKind).Contains(query, StringComparison.OrdinalIgnoreCase) ||
        (img.CleanRemoteUrl?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
        (img.LocalFilePath?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false);

    private ListItem BuildImageListItem(ExtractedMarkdownImage image)
    {
        var displayTitle = ImageActionCardBuilder.BuildDisplayTitle(image);
        var kindLabel = ImageActionCardBuilder.FormatSourceKindLabel(image.SourceKind);
        var isLocalBacked = !string.IsNullOrWhiteSpace(image.LocalFilePath);
        var localExists = isLocalBacked && File.Exists(image.LocalFilePath);
        var fileSizeText = localExists ? FormatFileSize(image.LocalFilePath!) : null;
        var extText = ResolveFormatBadge(image);

        var kindTag = CreateKindTag(image.SourceKind, kindLabel);
        var tags = new List<ITag>(4) { kindTag };
        if (image.LoadState == RemoteImageLoadState.Loading)
        {
            tags.Add(new Tag(UiStrings.ImagePickerLoadingTag)
            {
                Foreground = IconCatalog.StreamingColor,
                Background = IconCatalog.StreamingBackground,
            });
        }
        else if (image.LoadState == RemoteImageLoadState.Failed)
        {
            tags.Add(new Tag(UiStrings.ImagePickerFailedTag)
            {
                Foreground = IconCatalog.ErrorColor,
                Background = IconCatalog.ErrorBackground,
            });
        }

        if (!string.IsNullOrWhiteSpace(extText))
        {
            tags.Add(new Tag(extText));
        }

        if (!string.IsNullOrWhiteSpace(fileSizeText))
        {
            tags.Add(new Tag(fileSizeText));
        }

        ICommand primaryCmd = isLocalBacked
            ? new OpenLocalImageCommand(image.LocalFilePath!, displayTitle)
            : new OpenRemoteImageCommand(image.CleanRemoteUrl ?? image.OriginalSource, displayTitle);

        var moreCommands = BuildMoreCommands(image, isLocalBacked, localExists);
        var subtitle = BuildSubtitle(image, kindLabel, fileSizeText, localExists);
        var details = BuildDetails(image, displayTitle, tags, fileSizeText, isLocalBacked, localExists);

        return new ListItem(primaryCmd)
        {
            Section = UiStrings.ImagePickerSection(_images.Count),
            Title = $"#{image.Index} · {displayTitle}",
            Subtitle = subtitle,
            Icon = IconCatalog.AttachImage,
            Tags = [.. tags],
            Details = details,
            MoreCommands = moreCommands,
        };
    }

    private IContextItem[] BuildMoreCommands(ExtractedMarkdownImage image, bool isLocalBacked, bool localExists)
    {
        var list = new List<IContextItem>();

        if (isLocalBacked)
        {
            list.Add(new CommandContextItem(new CopyLocalImageCommand(_services, image.LocalFilePath!))
            {
                Title = UiStrings.ImagePickerCopyToClipboard,
                Subtitle = UiStrings.ImagePickerCopyToClipboardSub,
                Icon = IconCatalog.Copy,
                RequestedShortcut = KeyboardShortcuts.SecondaryAction,
            });

            list.Add(new CommandContextItem(new CopyImageSourceCommand(_services, image, isLocal: string.IsNullOrWhiteSpace(image.CleanRemoteUrl)))
            {
                Title = !string.IsNullOrWhiteSpace(image.CleanRemoteUrl) ? UiStrings.ImagePickerCopyRemoteUrl : UiStrings.ImagePickerCopyLocalPath,
                Icon = IconCatalog.Clipboard,
                RequestedShortcut = KeyboardShortcuts.CopyFullReply,
            });

            if (!string.IsNullOrWhiteSpace(image.CleanRemoteUrl))
            {
                list.Add(new CommandContextItem(new OpenRemoteImageCommand(image.CleanRemoteUrl, UiStrings.ImagePickerOpenInBrowserShort))
                {
                    Title = UiStrings.ImagePickerOpenInBrowser,
                    Subtitle = image.CleanRemoteUrl,
                    Icon = IconCatalog.WebSearch,
                });
            }

            if (localExists)
            {
                list.Add(new CommandContextItem(new RevealImageCommand(image.LocalFilePath!))
                {
                    Title = UiStrings.ImagePickerRevealInExplorer,
                    Subtitle = image.LocalFilePath!,
                    Icon = IconCatalog.AttachFile,
                });
            }

            var targetDir = ResolveTargetFolder(image);
            if (!string.IsNullOrWhiteSpace(targetDir))
            {
                var dirTitle = image.SourceKind switch
                {
                    MarkdownImageSourceKind.MermaidDiagram => UiStrings.ImagePickerOpenMermaidCache,
                    MarkdownImageSourceKind.DataUriCached => UiStrings.ImagePickerOpenImageCache,
                    MarkdownImageSourceKind.RemoteCached => UiStrings.ImagePickerOpenRemoteCache,
                    _ => UiStrings.ImagePickerOpenContainingDir,
                };
                list.Add(new CommandContextItem(new OpenDirectoryCommand(targetDir, dirTitle))
                {
                    Title = dirTitle,
                    Subtitle = targetDir,
                    Icon = IconCatalog.Export,
                });
            }
        }
        else
        {
            if (image.LoadState == RemoteImageLoadState.Failed && !string.IsNullOrWhiteSpace(image.CleanRemoteUrl))
            {
                list.Add(new CommandContextItem(new RetryRemoteImageCommand(_services, image.CleanRemoteUrl))
                {
                    Title = UiStrings.ImagePickerRetryImage,
                    Subtitle = image.LoadError ?? UiStrings.ImagePickerRetrySub,
                    Icon = IconCatalog.Regenerate,
                });
            }

            list.Add(new CommandContextItem(new CopyImageSourceCommand(_services, image, isLocal: false))
            {
                Title = UiStrings.ImagePickerCopyRemoteUrl,
                Subtitle = image.CleanRemoteUrl ?? image.OriginalSource,
                Icon = IconCatalog.Copy,
                RequestedShortcut = KeyboardShortcuts.SecondaryAction,
            });

            if (!string.IsNullOrWhiteSpace(image.LinkHref) &&
                Uri.TryCreate(image.LinkHref, UriKind.Absolute, out var linkUri) &&
                (linkUri.Scheme == Uri.UriSchemeHttp || linkUri.Scheme == Uri.UriSchemeHttps))
            {
                list.Add(new CommandContextItem(new OpenRemoteImageCommand(linkUri.AbsoluteUri, UiStrings.ImagePickerOpenLinkedPageShort))
                {
                    Title = UiStrings.ImagePickerOpenLinkedUrl,
                    Subtitle = linkUri.AbsoluteUri,
                    Icon = IconCatalog.WebSearch,
                });
            }

            list.Add(new CommandContextItem(new OpenDirectoryCommand(_services.DataUriImageCache.CacheDirectory, UiStrings.ImagePickerOpenLocalCacheDir))
            {
                Title = UiStrings.ImagePickerOpenLocalCacheDir,
                Subtitle = _services.DataUriImageCache.CacheDirectory,
                Icon = IconCatalog.Export,
            });
        }

        return [.. list];
    }

    private string? ResolveTargetFolder(ExtractedMarkdownImage image) => image.SourceKind switch
    {
        MarkdownImageSourceKind.MermaidDiagram => _services.MermaidRenderer.CacheDirectory,
        MarkdownImageSourceKind.DataUriCached => _services.DataUriImageCache.CacheDirectory,
        MarkdownImageSourceKind.RemoteCached => _services.RemoteImageCache.CacheDirectory,
        _ => !string.IsNullOrWhiteSpace(image.LocalFilePath) ? Path.GetDirectoryName(image.LocalFilePath) : null,
    };

    private static Details BuildDetails(
        ExtractedMarkdownImage image,
        string displayTitle,
        List<ITag> tags,
        string? fileSizeText,
        bool isLocalBacked,
        bool localExists)
    {
        var safeAlt = (string.IsNullOrWhiteSpace(image.AltText) ? displayTitle : image.AltText)
            .Replace("[", "\\[", StringComparison.Ordinal)
            .Replace("]", "\\]", StringComparison.Ordinal);

        var body = isLocalBacked && !localExists
            ? UiStrings.ImagePickerMissingLocalMd(image.LocalFilePath!)
            : $"![{safeAlt}]({image.NormalizedMarkdownUri})";

        var metadata = new List<IDetailsElement>
        {
            new DetailsElement
            {
                Key = UiStrings.ImagePickerInfoKey,
                Data = new DetailsTags { Tags = [.. tags] },
            },
        };

        var sourceDisplay = isLocalBacked
            ? image.LocalFilePath!
            : (image.CleanRemoteUrl ?? image.OriginalSource);
        if (!string.IsNullOrWhiteSpace(sourceDisplay))
        {
            var shortened = sourceDisplay.Length <= 120 ? sourceDisplay : sourceDisplay[..119] + "…";
            metadata.Add(new DetailsElement
            {
                Key = isLocalBacked ? UiStrings.ImagePickerLocalPathKey : UiStrings.ImagePickerUrlKey,
                Data = new DetailsLink { Text = shortened },
            });
        }

        if (isLocalBacked && !string.IsNullOrWhiteSpace(image.CleanRemoteUrl))
        {
            var remoteShort = image.CleanRemoteUrl.Length <= 120
                ? image.CleanRemoteUrl
                : image.CleanRemoteUrl[..119] + "…";
            metadata.Add(new DetailsElement
            {
                Key = UiStrings.ImagePickerOriginUrlKey,
                Data = new DetailsLink { Text = remoteShort },
            });
        }

        if (!string.IsNullOrWhiteSpace(fileSizeText))
        {
            metadata.Add(new DetailsElement
            {
                Key = UiStrings.ImagePickerFileSizeKey,
                Data = new DetailsLink { Text = fileSizeText },
            });
        }

        if (!string.IsNullOrWhiteSpace(image.LinkHref))
        {
            var hrefShort = image.LinkHref.Length <= 100 ? image.LinkHref : image.LinkHref[..99] + "…";
            metadata.Add(new DetailsElement
            {
                Key = UiStrings.ImagePickerLinkHrefKey,
                Data = new DetailsLink { Text = hrefShort },
            });
        }

        return new Details
        {
            Title = UiStrings.ImagePickerDetailsTitle(image.Index, displayTitle),
            Body = body,
            Size = ContentSize.Large,
            Metadata = [.. metadata],
        };
    }

    private static string BuildSubtitle(
        ExtractedMarkdownImage image,
        string kindLabel,
        string? fileSizeText,
        bool localExists)
    {
        if (!string.IsNullOrWhiteSpace(image.LocalFilePath))
        {
            var status = localExists ? (fileSizeText ?? UiStrings.ImagePickerLocalAvailable) : UiStrings.ImagePickerFileMissing;
            var fileName = Path.GetFileName(image.LocalFilePath);
            return $"{kindLabel} · {fileName} · {status}";
        }

        if (!string.IsNullOrWhiteSpace(image.CleanRemoteUrl))
        {
            var statusPrefix = image.LoadState switch
            {
                RemoteImageLoadState.Loading => UiStrings.ImagePickerLoadingPrefix,
                RemoteImageLoadState.Failed => string.IsNullOrWhiteSpace(image.LoadError) ? UiStrings.ImagePickerFailedPrefix : $"{image.LoadError} · ",
                _ => string.Empty,
            };
            var shortened = image.CleanRemoteUrl.Length <= 60
                ? image.CleanRemoteUrl
                : image.CleanRemoteUrl[..59] + "…";
            return $"{kindLabel} · {statusPrefix}{shortened}";
        }

        return kindLabel;
    }

    private static Tag CreateKindTag(MarkdownImageSourceKind kind, string label) => kind switch
    {
        MarkdownImageSourceKind.RemoteHttp => new Tag(label)
        {
            Foreground = IconCatalog.StreamingColor,
            Background = IconCatalog.StreamingBackground,
        },
        MarkdownImageSourceKind.RemoteCached => new Tag(label)
        {
            Foreground = IconCatalog.UnreadColor,
            Background = IconCatalog.UnreadBackground,
        },
        MarkdownImageSourceKind.LocalFile => new Tag(label)
        {
            Foreground = IconCatalog.UnreadColor,
            Background = IconCatalog.UnreadBackground,
        },
        MarkdownImageSourceKind.DataUriCached => new Tag(label)
        {
            Foreground = IconCatalog.PinnedColor,
            Background = IconCatalog.PinnedBackground,
        },
        MarkdownImageSourceKind.MermaidDiagram => new Tag(label)
        {
            Foreground = IconCatalog.WebSearchAccent,
            Background = IconCatalog.StreamingBackground,
        },
        _ => new Tag(label),
    };

    private static string? ResolveFormatBadge(ExtractedMarkdownImage image)
    {
        string? ext = null;
        if (!string.IsNullOrWhiteSpace(image.LocalFilePath))
        {
            ext = Path.GetExtension(image.LocalFilePath);
        }
        else if (!string.IsNullOrWhiteSpace(image.CleanRemoteUrl) &&
                 Uri.TryCreate(image.CleanRemoteUrl, UriKind.Absolute, out var uri))
        {
            ext = Path.GetExtension(uri.AbsolutePath);
        }

        if (string.IsNullOrWhiteSpace(ext) || ext.Length > 6)
        {
            return null;
        }

        return ext.TrimStart('.').ToUpperInvariant();
    }

    private static string? FormatFileSize(string filePath)
    {
        try
        {
            var len = new FileInfo(filePath).Length;
            if (len < 1024)
            {
                return string.Create(CultureInfo.InvariantCulture, $"{len} B");
            }

            if (len < 1024 * 1024)
            {
                return string.Create(CultureInfo.InvariantCulture, $"{Math.Max(1, (int)Math.Round(len / 1024.0))} KB");
            }

            return string.Create(CultureInfo.InvariantCulture, $"{len / (1024.0 * 1024.0):F1} MB");
        }
        catch (IOException)
        {
            return null;
        }
    }

    private sealed partial class OpenLocalImageCommand : InvokableCommand
    {
        private readonly string _localPath;

        public OpenLocalImageCommand(string localPath, string displayTitle)
        {
            _localPath = localPath;
            Name = UiStrings.ImagePickerOpenViewerCmd(displayTitle);
            Icon = IconCatalog.AttachImage;
        }

        public override ICommandResult Invoke() => ImageActionService.OpenLocalImage(_localPath);
    }

    private sealed partial class OpenRemoteImageCommand : InvokableCommand
    {
        private readonly string _url;

        public OpenRemoteImageCommand(string url, string displayTitle)
        {
            _url = url;
            Name = UiStrings.ImagePickerOpenBrowserCmd(displayTitle);
            Icon = IconCatalog.WebSearch;
        }

        public override ICommandResult Invoke() => ImageActionService.OpenRemoteUrl(_url);
    }

    private sealed partial class CopyLocalImageCommand : InvokableCommand
    {
        private readonly AppServices _services;
        private readonly string _localPath;

        public CopyLocalImageCommand(AppServices services, string localPath)
        {
            _services = services;
            _localPath = localPath;
            Name = UiStrings.ImagePickerCopyToClipboard;
            Icon = IconCatalog.Copy;
        }

        public override ICommandResult Invoke() => ImageActionService.CopyLocalImageToClipboard(_services, _localPath);
    }

    private sealed partial class CopyImageSourceCommand : InvokableCommand
    {
        private readonly AppServices _services;
        private readonly ExtractedMarkdownImage _image;
        private readonly bool _preferRemoteUrl;

        public CopyImageSourceCommand(AppServices services, ExtractedMarkdownImage image, bool isLocal)
        {
            _services = services;
            _image = image;
            _preferRemoteUrl = !isLocal;
            Name = isLocal ? UiStrings.ImagePickerCopyLocalCmd : UiStrings.ImagePickerCopyUrlCmd;
            Icon = IconCatalog.Copy;
        }

        public override ICommandResult Invoke() => ImageActionService.CopyImageSource(_services, _image, _preferRemoteUrl);
    }

    private sealed partial class RetryRemoteImageCommand : InvokableCommand
    {
        private readonly AppServices _services;
        private readonly string _url;

        public RetryRemoteImageCommand(AppServices services, string url)
        {
            _services = services;
            _url = url;
            Name = UiStrings.ImagePickerRetryImage;
            Icon = IconCatalog.Regenerate;
        }

        public override ICommandResult Invoke() => ImageActionService.RetryRemoteImage(_services, _url);
    }

    private sealed partial class RevealImageCommand : InvokableCommand
    {
        private readonly string _localPath;

        public RevealImageCommand(string localPath)
        {
            _localPath = localPath;
            Name = UiStrings.ImagePickerRevealInExplorer;
            Icon = IconCatalog.AttachFile;
        }

        public override ICommandResult Invoke() => ImageActionService.RevealInExplorer(_localPath);
    }

    private sealed partial class OpenDirectoryCommand : InvokableCommand
    {
        private readonly string _directoryPath;

        public OpenDirectoryCommand(string directoryPath, string name)
        {
            _directoryPath = directoryPath;
            Name = name;
            Icon = IconCatalog.Export;
        }

        public override ICommandResult Invoke() => ImageActionService.OpenDirectory(_directoryPath);
    }
}
