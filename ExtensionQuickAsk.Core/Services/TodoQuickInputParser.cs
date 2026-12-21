using System.Globalization;
using System.Text.RegularExpressions;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Services;

public sealed record ParsedTodoInput(
    string RawInput,
    string Title,
    TodoPriority Priority,
    bool HasExplicitPriority,
    string? Category,
    long? DueAtUtc,
    long? RemindAtUtc,
    string? DueDisplayLabel)
{
    public TodoItem ToTodoItem(string? sourceSessionId = null, long? sourceMessageId = null)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return new TodoItem
        {
            Id = Guid.NewGuid().ToString("N"),
            Title = string.IsNullOrWhiteSpace(Title) ? RawInput.Trim() : Title.Trim(),
            Notes = string.Empty,
            Status = TodoStatus.Pending,
            Priority = Priority,
            Category = string.IsNullOrWhiteSpace(Category) ? null : Category.Trim(),
            DueAtUtc = DueAtUtc,
            RemindAtUtc = RemindAtUtc,
            IsReminded = false,
            SourceSessionId = sourceSessionId,
            SourceMessageId = sourceMessageId,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
    }
}

public static partial class TodoQuickInputParser
{
    public static ParsedTodoInput Parse(string? rawInput, DateTimeOffset? nowLocal = null)
    {
        var raw = rawInput?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(raw))
        {
            return new ParsedTodoInput(string.Empty, string.Empty, TodoPriority.Medium, false, null, null, null, null);
        }

        var referenceNow = nowLocal ?? DateTimeOffset.Now;
        var working = raw;
        var priority = TodoPriority.Medium;
        var hasExplicitPriority = false;
        string? category = null;
        long? dueAtUtc = null;
        long? remindAtUtc = null;
        string? dueDisplay = null;

        // 1. Extract priority token: !紧急 / !高 / !中 / !低 / !p0 / !p1 / !p2 / !p3 / !urgent / !high / !medium / !low (supports full-width ！)
        working = PriorityTokenRegex().Replace(working, m =>
        {
            if (hasExplicitPriority)
            {
                return m.Value;
            }

            var token = m.Groups["p"].Value.ToLowerInvariant();
            priority = token switch
            {
                "紧急" or "urgent" or "p0" => TodoPriority.Urgent,
                "高" or "高优" or "high" or "p1" => TodoPriority.High,
                "中" or "中优" or "medium" or "p2" => TodoPriority.Medium,
                "低" or "低优" or "low" or "p3" => TodoPriority.Low,
                _ => TodoPriority.Medium,
            };
            hasExplicitPriority = true;
            return " ";
        });

        // 2. Extract due date & optional time: @今天 / @today / @明天 / @tomorrow / @后天 / @yyyy-MM-dd / @MM-dd [HH:mm]
        working = DueTokenRegex().Replace(working, m =>
        {
            if (dueAtUtc.HasValue)
            {
                return m.Value;
            }

            var dateToken = m.Groups["date"].Value;
            var timeToken = m.Groups["time"].Success ? m.Groups["time"].Value : null;
            if (TryResolveDateAndTime(dateToken, timeToken, referenceNow, out var due, out var remind, out var label))
            {
                dueAtUtc = due;
                remindAtUtc = remind;
                dueDisplay = label;
                return " ";
            }

            return m.Value;
        });

        // 3. Extract category hashtag: #工作 / #学习 / #项目名 (supports full-width ＃)
        working = CategoryTokenRegex().Replace(working, m =>
        {
            if (category is not null)
            {
                return m.Value;
            }

            var cat = m.Groups["cat"].Value.Trim();
            if (!string.IsNullOrEmpty(cat))
            {
                category = cat;
                return " ";
            }

            return m.Value;
        });

        var cleanTitle = MultiWhitespaceRegex().Replace(working, " ").Trim();
        if (string.IsNullOrWhiteSpace(cleanTitle))
        {
            cleanTitle = raw;
        }

        return new ParsedTodoInput(
            RawInput: raw,
            Title: cleanTitle,
            Priority: priority,
            HasExplicitPriority: hasExplicitPriority,
            Category: category,
            DueAtUtc: dueAtUtc,
            RemindAtUtc: remindAtUtc,
            DueDisplayLabel: dueDisplay);
    }

    public static bool TryParseFormDateTime(string? text, bool defaultEndOfDay, DateTimeOffset? nowLocal, out long? utcMs)
    {
        utcMs = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        var referenceNow = nowLocal ?? DateTimeOffset.Now;
        var trimmed = text.Trim().TrimStart('@', '＠').Replace('：', ':');

        var m = StandaloneDateTimeRegex().Match(trimmed);
        if (m.Success)
        {
            var datePart = m.Groups["date"].Value;
            var timePart = m.Groups["time"].Success ? m.Groups["time"].Value : null;
            if (TryResolveDateAndTime(datePart, timePart, referenceNow, out var due, out var remind, out _))
            {
                utcMs = timePart is not null
                    ? remind ?? due
                    : (defaultEndOfDay ? due : new DateTimeOffset(DateTimeOffset.FromUnixTimeMilliseconds(due).ToLocalTime().Date.AddHours(9), referenceNow.Offset).ToUnixTimeMilliseconds());
                return true;
            }
        }

        if (DateTimeOffset.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var parsed) ||
            DateTimeOffset.TryParse(trimmed, CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out parsed))
        {
            if (defaultEndOfDay && parsed.Hour == 0 && parsed.Minute == 0 && !trimmed.Contains(':', StringComparison.Ordinal))
            {
                parsed = new DateTimeOffset(parsed.Year, parsed.Month, parsed.Day, 23, 59, 59, parsed.Offset);
            }

            utcMs = parsed.ToUnixTimeMilliseconds();
            return true;
        }

        return false;
    }

    public static string FormatDueBadge(long? dueAtUtc, DateTimeOffset? nowLocal = null)
    {
        if (!dueAtUtc.HasValue)
        {
            return string.Empty;
        }

        var now = nowLocal ?? DateTimeOffset.Now;
        var dueLocal = DateTimeOffset.FromUnixTimeMilliseconds(dueAtUtc.Value).ToLocalTime();
        var hasExplicitTime = !(dueLocal.Hour == 23 && dueLocal.Minute == 59);
        var timeSuffix = hasExplicitTime ? $" {dueLocal.ToString("HH:mm", CultureInfo.InvariantCulture)}" : string.Empty;

        var dayDiff = (dueLocal.Date - now.Date).Days;
        if (dueLocal < now && (dayDiff < 0 || hasExplicitTime))
        {
            return dayDiff < 0
                ? CoreStrings.TodoOverdueDays(-dayDiff)
                : CoreStrings.TodoOverdueTime(dueLocal.ToString("HH:mm", CultureInfo.InvariantCulture));
        }

        return dayDiff switch
        {
            0 => hasExplicitTime ? $"{CoreStrings.TodoDayToday}{timeSuffix}" : CoreStrings.TodoDueToday,
            1 => $"{CoreStrings.TodoDayTomorrow}{timeSuffix}",
            2 => $"{CoreStrings.TodoDayAfterTomorrow}{timeSuffix}",
            _ when dueLocal.Year == now.Year => $"{dueLocal.ToString("MM-dd", CultureInfo.InvariantCulture)}{timeSuffix}",
            _ => $"{dueLocal.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}{timeSuffix}",
        };
    }

    public static string FormatEditableDateTime(long? utcMs)
    {
        if (!utcMs.HasValue)
        {
            return string.Empty;
        }

        var local = DateTimeOffset.FromUnixTimeMilliseconds(utcMs.Value).ToLocalTime();
        if (local.Hour == 23 && local.Minute == 59)
        {
            return local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        return local.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    }

    private static bool TryResolveDateAndTime(
        string dateToken,
        string? timeToken,
        DateTimeOffset referenceNow,
        out long dueAtUtc,
        out long? remindAtUtc,
        out string displayLabel)
    {
        dueAtUtc = 0;
        remindAtUtc = null;
        displayLabel = string.Empty;

        DateTime targetDate;
        string friendlyDay;
        var lower = dateToken.Trim().ToLowerInvariant();
        if (lower is "今天" or "today")
        {
            targetDate = referenceNow.Date;
            friendlyDay = CoreStrings.TodoDayToday;
        }
        else if (lower is "明天" or "tomorrow")
        {
            targetDate = referenceNow.Date.AddDays(1);
            friendlyDay = CoreStrings.TodoDayTomorrow;
        }
        else if (lower == "后天")
        {
            targetDate = referenceNow.Date.AddDays(2);
            friendlyDay = CoreStrings.TodoDayAfterTomorrow;
        }
        else if (DateTime.TryParseExact(lower, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fullDate))
        {
            targetDate = fullDate.Date;
            friendlyDay = fullDate.Year == referenceNow.Year
                ? fullDate.ToString("MM-dd", CultureInfo.InvariantCulture)
                : fullDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        else if (DateTime.TryParseExact($"{referenceNow.Year}-{lower}", "yyyy-M-d", CultureInfo.InvariantCulture, DateTimeStyles.None, out var shortDate))
        {
            targetDate = shortDate.Date;
            friendlyDay = shortDate.ToString("MM-dd", CultureInfo.InvariantCulture);
        }
        else
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(timeToken))
        {
            var normalizedTime = timeToken.Trim().Replace('：', ':');
            if (TimeSpan.TryParseExact(normalizedTime, [@"h\:mm", @"hh\:mm"], CultureInfo.InvariantCulture, out var tod) &&
                tod >= TimeSpan.Zero && tod < TimeSpan.FromHours(24))
            {
                var localDt = new DateTimeOffset(targetDate.Add(tod), referenceNow.Offset);
                dueAtUtc = localDt.ToUnixTimeMilliseconds();
                remindAtUtc = dueAtUtc;
                displayLabel = $"{friendlyDay} {localDt.ToString("HH:mm", CultureInfo.InvariantCulture)}";
                return true;
            }
        }

        var endOfDay = new DateTimeOffset(targetDate.AddHours(23).AddMinutes(59).AddSeconds(59), referenceNow.Offset);
        dueAtUtc = endOfDay.ToUnixTimeMilliseconds();
        remindAtUtc = null;
        displayLabel = friendlyDay;
        return true;
    }

    [GeneratedRegex(@"(?:^|(?<=\s))[!！](?<p>紧急|高优|中优|低优|高|中|低|urgent|high|medium|low|p[0-3])(?=$|\s)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PriorityTokenRegex();

    [GeneratedRegex(@"(?:^|(?<=\s))[@＠](?<date>今天|明天|后天|today|tomorrow|\d{4}-\d{1,2}-\d{1,2}|\d{1,2}-\d{1,2})(?:\s*(?<time>\d{1,2}[:：]\d{2}))?(?=$|\s)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DueTokenRegex();

    [GeneratedRegex(@"(?:^|(?<=\s))[#＃](?<cat>[^\s#＃!！@＠]{1,24})(?=$|\s)", RegexOptions.CultureInvariant)]
    private static partial Regex CategoryTokenRegex();

    [GeneratedRegex(@"^(?<date>今天|明天|后天|today|tomorrow|\d{4}-\d{1,2}-\d{1,2}|\d{1,2}-\d{1,2})(?:\s+(?<time>\d{1,2}[:：]\d{2}))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StandaloneDateTimeRegex();

    [GeneratedRegex(@"\s{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex MultiWhitespaceRegex();
}
