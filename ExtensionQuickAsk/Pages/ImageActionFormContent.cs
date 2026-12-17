using System.Text.Json.Nodes;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class ImageActionFormContent : FormContent
{
    private readonly AppServices _services;
    private readonly ExtractedMarkdownImage _image;

    public ImageActionFormContent(AppServices services, ExtractedMarkdownImage image)
    {
        _services = services;
        _image = image;

        var payload = ImageActionCardBuilder.Build(image);
        TemplateJson = payload.TemplateJson;
        DataJson = payload.DataJson;
    }

    public override ICommandResult SubmitForm(string inputs, string data)
    {
        string? action = null;
        if (!string.IsNullOrWhiteSpace(data))
        {
            try
            {
                action = JsonNode.Parse(data)?.AsObject()?["action"]?.ToString();
            }
            catch
            {
                action = null;
            }
        }

        return action switch
        {
            "open" => ImageActionService.OpenLocalImage(_image.LocalFilePath),
            "copyImage" => ImageActionService.CopyLocalImageToClipboard(_services, _image.LocalFilePath),
            "reveal" => ImageActionService.RevealInExplorer(_image.LocalFilePath),
            "openUrl" => ImageActionService.OpenRemoteUrl(_image.CleanRemoteUrl ?? _image.OriginalSource),
            "copyUrl" => ImageActionService.CopyImageSource(_services, _image, preferRemoteUrl: true),
            "retry" => ImageActionService.RetryRemoteImage(_services, _image.CleanRemoteUrl ?? _image.OriginalSource),
            _ => CommandResult.KeepOpen(),
        };
    }
}
