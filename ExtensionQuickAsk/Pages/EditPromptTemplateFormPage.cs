using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class EditPromptTemplateFormPage : ContentPage
{
    private readonly AppServices _services;
    private readonly PromptTemplate? _existingTemplate;
    private readonly Action? _onSaved;

    public EditPromptTemplateFormPage(AppServices services, PromptTemplate? existingTemplate, Action? onSaved = null)
    {
        _services = services;
        _existingTemplate = existingTemplate;
        _onSaved = onSaved;

        var isNew = existingTemplate is null;
        Id = isNew ? $"quickask.template.new.{Guid.NewGuid():N}" : $"quickask.template.edit.{existingTemplate!.Id}";
        Name = isNew ? UiStrings.EditTmplNewName : UiStrings.EditTmplEditName(existingTemplate!.Command);
        Title = isNew ? UiStrings.EditTmplNewTitle : UiStrings.EditTmplEditTitle(existingTemplate!.Command);
        Icon = isNew ? IconCatalog.NewSession : IconCatalog.Edit;
    }

    public override IContent[] GetContent()
    {
        _services.TaskManager.MarkSessionDismissed();
        return [new EditPromptTemplateForm(_services, _existingTemplate, _onSaved)];
    }

    private sealed partial class EditPromptTemplateForm : FormContent
    {
        private readonly AppServices _services;
        private readonly PromptTemplate? _existing;
        private readonly Action? _onSaved;

        public EditPromptTemplateForm(AppServices services, PromptTemplate? existing, Action? onSaved)
        {
            _services = services;
            _existing = existing;
            _onSaved = onSaved;

            var modelChoices = new List<string>
            {
                $$"""{ "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditTmplFollowDefaultModel)}}", "value": "" }""",
            };

            var defaultBinding = string.Empty;
            if (!string.IsNullOrWhiteSpace(existing?.DefaultProviderId) && !string.IsNullOrWhiteSpace(existing?.DefaultModel))
            {
                defaultBinding = $"{existing.DefaultProviderId}||{existing.DefaultModel}";
            }

            var globalSnap = services.SettingsManager.GetSnapshot();
            foreach (var cfg in services.Repository.GetAllProviderConfigs().Where(c => c.Enabled))
            {
                foreach (var m in cfg.GetResolvedEnabledModels(services.ModelCatalog, globalSnap).Take(8))
                {
                    var val = $"{cfg.ProviderId}||{m.Id}";
                    var label = $"{cfg.GetShortDisplayTag()} · {m.DisplayName.Value}";
                    modelChoices.Add($$"""{ "title": "{{AdaptiveCardHelpers.EscapeJsonString(label)}}", "value": "{{AdaptiveCardHelpers.EscapeJsonString(val)}}" }""");
                }
            }

            TemplateJson = $$"""
                {
                    "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
                    "type": "AdaptiveCard",
                    "version": "1.6",
                    "body": [
                        {
                            "type": "Input.Text",
                            "id": "command",
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditTmplCmdLabel)}}",
                            "placeholder": "/commit",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(existing?.Command ?? string.Empty)}}",
                            "isRequired": true,
                            "errorMessage": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditTmplCmdRequired)}}"
                        },
                        {
                            "type": "Input.Text",
                            "id": "title",
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditTmplTitleLabel)}}",
                            "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditTmplTitlePlaceholder)}}",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(existing?.Title ?? string.Empty)}}",
                            "isRequired": true,
                            "errorMessage": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditTmplTitleRequired)}}"
                        },
                        {
                            "type": "Input.Text",
                            "id": "subtitle",
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditTmplSubtitleLabel)}}",
                            "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditTmplSubtitlePlaceholder)}}",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(existing?.Subtitle ?? string.Empty)}}"
                        },
                        {
                            "type": "Input.Text",
                            "id": "systemPrompt",
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditTmplPromptLabel)}}",
                            "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditTmplPromptPlaceholder)}}",
                            "isMultiline": true,
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(existing?.SystemPrompt ?? string.Empty)}}"
                        },
                        {
                            "type": "Input.ChoiceSet",
                            "id": "modelBinding",
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditTmplModelLabel)}}",
                            "style": "compact",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(defaultBinding)}}",
                            "choices": [
                                {{string.Join(",\n", modelChoices)}}
                            ]
                        },
                        {
                            "type": "Input.Toggle",
                            "id": "attachClipboard",
                            "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditTmplAttachClipToggle)}}",
                            "valueOn": "true",
                            "valueOff": "false",
                            "value": "{{(existing?.AttachClipboard == true ? "true" : "false")}}"
                        }
                    ],
                    "actions": [
                        {
                            "type": "Action.Submit",
                            "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditTmplSaveBtn)}}",
                            "style": "positive"
                        }
                    ]
                }
                """;
        }

        public override ICommandResult SubmitForm(string inputs, string data)
        {
            var obj = JsonNode.Parse(inputs)?.AsObject();
            var rawCmd = obj?["command"]?.ToString()?.Trim() ?? string.Empty;
            var title = obj?["title"]?.ToString()?.Trim() ?? string.Empty;
            var subtitle = obj?["subtitle"]?.ToString()?.Trim() ?? string.Empty;
            var sysPrompt = obj?["systemPrompt"]?.ToString()?.Trim() ?? string.Empty;
            var binding = obj?["modelBinding"]?.ToString()?.Trim() ?? string.Empty;
            var attachClip = string.Equals(obj?["attachClipboard"]?.ToString(), "true", StringComparison.OrdinalIgnoreCase);

            if (string.IsNullOrWhiteSpace(rawCmd) || string.IsNullOrWhiteSpace(title))
            {
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = UiStrings.EditTmplEmptyFieldsToast,
                    Result = CommandResult.KeepOpen(),
                });
            }

            if (rawCmd.Contains(' ', StringComparison.Ordinal))
            {
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = UiStrings.EditTmplNoSpacesToast,
                    Result = CommandResult.KeepOpen(),
                });
            }

            string? providerId = null;
            string? model = null;
            if (!string.IsNullOrWhiteSpace(binding))
            {
                var parts = binding.Split("||", StringSplitOptions.None);
                if (parts.Length == 2)
                {
                    providerId = parts[0];
                    model = parts[1];
                }
            }

            var template = new PromptTemplate
            {
                Id = _existing?.Id ?? $"custom.{Guid.NewGuid():N}",
                Command = rawCmd.StartsWith('/') ? rawCmd.ToLowerInvariant() : "/" + rawCmd.ToLowerInvariant(),
                Title = title,
                Subtitle = subtitle,
                SystemPrompt = sysPrompt,
                DefaultProviderId = providerId,
                DefaultModel = model,
                AttachClipboard = attachClip,
                IsBuiltIn = _existing?.IsBuiltIn ?? false,
                SortOrder = _existing?.SortOrder ?? 100,
            };

            try
            {
                _services.Repository.SavePromptTemplate(template);
                _services.InvalidateQuickAskMetadataCache();
            }
            catch (Exception ex)
            {
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = UiStrings.EditTmplSaveFailedToast(ex.Message),
                    Result = CommandResult.KeepOpen(),
                });
            }

            _onSaved?.Invoke();
            return CommandResult.ShowToast(new ToastArgs
            {
                Message = UiStrings.EditTmplSavedToast(template.Command, template.Title),
                Result = CommandResult.GoBack(),
            });
        }
    }
}
