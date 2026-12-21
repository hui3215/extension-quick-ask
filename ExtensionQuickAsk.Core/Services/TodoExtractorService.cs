using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Serialization;

namespace ExtensionQuickAsk.Core.Services;

public static partial class TodoExtractorService
{
    public static IReadOnlyList<TodoItem> ExtractChecklistFromMarkdown(
        string? markdown,
        string? sourceSessionId = null,
        long? sourceMessageId = null)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return [];
        }

        var results = new List<TodoItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        foreach (var rawLine in markdown.Split('\n'))
        {
            var match = UncheckedChecklistRegex().Match(rawLine);
            if (!match.Success)
            {
                continue;
            }

            var rawText = match.Groups["text"].Value.Trim();
            if (string.IsNullOrWhiteSpace(rawText))
            {
                continue;
            }

            var cleaned = StripSimpleMarkdown(rawText);
            if (string.IsNullOrWhiteSpace(cleaned))
            {
                continue;
            }

            var parsed = TodoQuickInputParser.Parse(cleaned);
            var title = parsed.Title.Length <= 120 ? parsed.Title : parsed.Title[..119] + "…";
            if (!seen.Add(title))
            {
                continue;
            }

            results.Add(new TodoItem
            {
                Id = Guid.NewGuid().ToString("N"),
                Title = title,
                Notes = string.Empty,
                Status = TodoStatus.Pending,
                Priority = parsed.Priority,
                Category = parsed.Category,
                DueAtUtc = parsed.DueAtUtc,
                RemindAtUtc = parsed.RemindAtUtc,
                SourceSessionId = sourceSessionId,
                SourceMessageId = sourceMessageId,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
            });
        }

        return results;
    }

    public static IReadOnlyList<TodoItem> ParseExtractedTodosJson(
        string? rawModelOutput,
        string? sourceSessionId = null,
        long? sourceMessageId = null)
    {
        if (string.IsNullOrWhiteSpace(rawModelOutput))
        {
            return [];
        }

        var jsonSlice = MemoryRetrievalService.ExtractJsonArraySlice(rawModelOutput);
        if (string.IsNullOrWhiteSpace(jsonSlice))
        {
            return [];
        }

        List<ExtractedTodoDto>? dtos;
        try
        {
            dtos = JsonSerializer.Deserialize(jsonSlice, CoreJsonContext.Default.ListExtractedTodoDto);
        }
        catch (JsonException)
        {
            return [];
        }

        if (dtos is null || dtos.Count == 0)
        {
            return [];
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var results = new List<TodoItem>(dtos.Count);
        foreach (var dto in dtos)
        {
            var title = dto.Title?.Trim();
            if (string.IsNullOrWhiteSpace(title))
            {
                continue;
            }

            long? dueUtc = null;
            if (!string.IsNullOrWhiteSpace(dto.Due) &&
                TodoQuickInputParser.TryParseFormDateTime(dto.Due, defaultEndOfDay: true, nowLocal: null, out var parsedDue))
            {
                dueUtc = parsedDue;
            }

            results.Add(new TodoItem
            {
                Id = Guid.NewGuid().ToString("N"),
                Title = title.Length <= 120 ? title : title[..119] + "…",
                Notes = dto.Notes?.Trim() ?? string.Empty,
                Status = TodoStatus.Pending,
                Priority = TodoMetadata.ParsePriority(dto.Priority, TodoPriority.Medium),
                Category = string.IsNullOrWhiteSpace(dto.Category) ? null : dto.Category.Trim().TrimStart('#'),
                DueAtUtc = dueUtc,
                RemindAtUtc = null,
                SourceSessionId = sourceSessionId,
                SourceMessageId = sourceMessageId,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
            });
        }

        return results;
    }

    public static string FormatChecklistMarkdown(IReadOnlyList<TodoItem> todos, string? heading = null)
    {
        var sb = new StringBuilder(Math.Max(128, todos.Count * 64));
        if (!string.IsNullOrWhiteSpace(heading))
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"## {heading}");
            sb.AppendLine();
        }

        foreach (var t in todos)
        {
            var box = t.Status == TodoStatus.Completed ? "[x]" : "[ ]";
            var meta = new List<string>(3);
            if (t.Priority is TodoPriority.Urgent or TodoPriority.High)
            {
                meta.Add($"!{TodoMetadata.GetPriorityDisplayName(t.Priority)}");
            }

            if (!string.IsNullOrWhiteSpace(t.Category))
            {
                meta.Add($"#{t.Category}");
            }

            if (t.DueAtUtc.HasValue)
            {
                meta.Add($"@{TodoQuickInputParser.FormatEditableDateTime(t.DueAtUtc)}");
            }

            var suffix = meta.Count > 0 ? $" ({string.Join(" · ", meta)})" : string.Empty;
            sb.AppendLine(CultureInfo.InvariantCulture, $"- {box} {t.Title}{suffix}");
            if (!string.IsNullOrWhiteSpace(t.Notes))
            {
                var firstNoteLine = t.Notes.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal).Trim();
                if (firstNoteLine.Length > 100)
                {
                    firstNoteLine = firstNoteLine[..99] + "…";
                }

                sb.AppendLine(CultureInfo.InvariantCulture, $"  - {CoreStrings.TodoChecklistNotePrefix}{firstNoteLine}");
            }
        }

        return sb.ToString().TrimEnd();
    }

    public static string BuildAiBreakdownPrompt(TodoItem todo)
    {
        ArgumentNullException.ThrowIfNull(todo);
        var colon = AppLocalization.IsZh ? "：" : ": ";
        var sb = new StringBuilder(512);
        sb.AppendLine(CoreStrings.TodoBreakdownPromptIntro);
        sb.AppendLine();
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **{CoreStrings.TodoFieldTitle}**{colon}{todo.Title}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **{CoreStrings.TodoFieldPriority}**{colon}{TodoMetadata.GetPriorityDisplayName(todo.Priority)}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **{CoreStrings.TodoFieldStatus}**{colon}{TodoMetadata.GetStatusDisplayName(todo.Status)}");
        if (!string.IsNullOrWhiteSpace(todo.Category))
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"- **{CoreStrings.TodoFieldCategory}**{colon}#{todo.Category}");
        }

        if (todo.DueAtUtc.HasValue)
        {
            var openParen = AppLocalization.IsZh ? "（" : " (";
            var closeParen = AppLocalization.IsZh ? "）" : ")";
            sb.AppendLine(CultureInfo.InvariantCulture, $"- **{CoreStrings.TodoFieldDue}**{colon}{TodoQuickInputParser.FormatEditableDateTime(todo.DueAtUtc)}{openParen}{TodoQuickInputParser.FormatDueBadge(todo.DueAtUtc)}{closeParen}");
        }

        if (!string.IsNullOrWhiteSpace(todo.Notes))
        {
            sb.AppendLine();
            sb.AppendLine(CultureInfo.InvariantCulture, $"**{CoreStrings.TodoFieldNotes}**{colon.TrimEnd()}");
            sb.AppendLine(todo.Notes);
        }

        return sb.ToString().TrimEnd();
    }

    public static string BuildAiDailyPlanPrompt(IReadOnlyList<TodoItem> openTodos)
    {
        var sb = new StringBuilder(1024);
        sb.AppendLine(CoreStrings.TodoDailyPlanHeader(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)));
        sb.AppendLine(CoreStrings.TodoDailyPlanIntro);
        sb.AppendLine();

        foreach (var t in openTodos.Take(30))
        {
            var due = t.DueAtUtc.HasValue ? CoreStrings.TodoDueInlinePrefix(TodoQuickInputParser.FormatDueBadge(t.DueAtUtc)) : string.Empty;
            var cat = !string.IsNullOrWhiteSpace(t.Category) ? $" · #{t.Category}" : string.Empty;
            var status = t.Status == TodoStatus.InProgress ? CoreStrings.TodoInProgressInline : string.Empty;
            sb.AppendLine(CultureInfo.InvariantCulture, $"- [{TodoMetadata.GetPriorityDisplayName(t.Priority)}] {t.Title}{status}{cat}{due}");
        }

        return sb.ToString().TrimEnd();
    }

    private static string StripSimpleMarkdown(string text)
    {
        var cleaned = text.Replace("**", string.Empty, StringComparison.Ordinal)
            .Replace("__", string.Empty, StringComparison.Ordinal)
            .Trim();
        return cleaned;
    }

    [GeneratedRegex(@"^\s*(?:[-*+]|\d+\.)\s+\[\s\]\s+(?<text>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex UncheckedChecklistRegex();
}
