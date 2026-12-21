using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Serialization;
using ExtensionQuickAsk.Core.Storage;

namespace ExtensionQuickAsk.Core.Services;

public sealed record MemoryRetrievalResult(
    IReadOnlyList<UserMemory> SelectedMemories,
    string? FormattedPromptBlock,
    int TotalChars)
{
    public static MemoryRetrievalResult Empty { get; } = new([], null, 0);
}

public static partial class MemoryRetrievalService
{
    private static string BlockHeader => CoreStrings.MemoryInjectionBlockHeader;

    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "and", "for", "with", "that", "this", "from", "have", "what", "when", "where", "how", "why",
        "please", "help", "can", "you", "are", "was", "were", "will", "would", "could", "should",
        "请问", "帮我", "帮忙", "一下", "什么", "怎么", "如何", "为什么", "可以", "这个", "那个", "现在", "需要", "想要",
    };

    public static MemoryRetrievalResult RetrieveForConversation(
        IMemoryRepository repository,
        ChatSession session,
        IReadOnlyList<ChatMessage> eligibleMessages,
        GlobalChatSettings settings)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(settings);

        if (!settings.EnableLongTermMemory || !session.UseMemory)
        {
            return MemoryRetrievalResult.Empty;
        }

        var queryText = BuildUserQueryText(eligibleMessages);
        return RetrieveForQuery(repository, queryText, settings);
    }

    public static MemoryRetrievalResult RetrieveForQuery(
        IMemoryRepository repository,
        string? queryText,
        GlobalChatSettings settings)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(settings);

        if (!settings.EnableLongTermMemory)
        {
            return MemoryRetrievalResult.Empty;
        }

        var maxItems = Math.Clamp(settings.MemoryMaxInjectItems, 1, 30);
        var maxChars = Math.Clamp(settings.MemoryMaxInjectChars, 200, 6000);

        var selected = new List<UserMemory>(maxItems);
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var lines = new List<string>(maxItems);
        var header = BlockHeader;
        var usedChars = header.Length;

        // Layer 1: Always-inject pinned enabled memories (ordered by UpdatedAtUtc DESC)
        var pinned = repository.GetPinnedEnabledMemories();
        foreach (var mem in pinned)
        {
            if (selected.Count >= maxItems)
            {
                break;
            }

            if (TryAppendMemory(mem, selected, seenIds, lines, ref usedChars, maxChars, allowTruncateFirst: selected.Count == 0))
            {
                continue;
            }

            if (selected.Count > 0)
            {
                break;
            }
        }

        // Layer 2: On-demand relevant enabled non-pinned memories (FTS5 + keyword matching)
        if (selected.Count < maxItems && !string.IsNullOrWhiteSpace(queryText) && usedChars + 24 < maxChars)
        {
            var ranked = RecallRelevantNonPinned(repository, queryText, maxCandidates: maxItems * 3);
            foreach (var mem in ranked)
            {
                if (selected.Count >= maxItems)
                {
                    break;
                }

                if (seenIds.Contains(mem.Id))
                {
                    continue;
                }

                TryAppendMemory(mem, selected, seenIds, lines, ref usedChars, maxChars, allowTruncateFirst: selected.Count == 0);
            }
        }

        if (selected.Count == 0)
        {
            return MemoryRetrievalResult.Empty;
        }

        var block = header + "\n" + string.Join("\n", lines);
        return new MemoryRetrievalResult(selected, block, block.Length);
    }

    public static IReadOnlyList<string> ExtractQueryTerms(string? queryText)
    {
        if (string.IsNullOrWhiteSpace(queryText))
        {
            return [];
        }

        var text = queryText.Length <= 400 ? queryText : queryText[..400];
        var terms = new List<string>(16);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (Match match in AsciiTermRegex().Matches(text))
        {
            var token = match.Value.Trim();
            if (token.Length >= 2 && !StopWords.Contains(token) && seen.Add(token))
            {
                terms.Add(token);
            }
        }

        foreach (Match match in CjkRunRegex().Matches(text))
        {
            var run = match.Value.Trim();
            if (run.Length < 2)
            {
                continue;
            }

            if (run.Length <= 8)
            {
                if (!StopWords.Contains(run) && seen.Add(run))
                {
                    terms.Add(run);
                }

                if (run.Length >= 4)
                {
                    AddCjkSubTerms(run, terms, seen, 3);
                    AddCjkSubTerms(run, terms, seen, 2);
                }
            }
            else
            {
                AddCjkSubTerms(run, terms, seen, 4);
                AddCjkSubTerms(run, terms, seen, 3);
                AddCjkSubTerms(run, terms, seen, 2);
            }

            if (terms.Count >= 18)
            {
                break;
            }
        }

        return terms.Take(16).ToList();
    }

    public static string SerializeBackupJson(IReadOnlyList<UserMemory> memories)
    {
        var payload = new MemoryBackupPayload
        {
            Version = 1,
            ExportedAtUtc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Memories = [.. memories],
        };
        return JsonSerializer.Serialize(payload, CoreJsonContext.Default.MemoryBackupPayload);
    }

    public static IReadOnlyList<UserMemory> ParseBackupJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        var trimmed = json.Trim();
        try
        {
            if (trimmed.StartsWith('['))
            {
                return JsonSerializer.Deserialize(trimmed, CoreJsonContext.Default.ListUserMemory) ?? [];
            }

            var payload = JsonSerializer.Deserialize(trimmed, CoreJsonContext.Default.MemoryBackupPayload);
            return payload?.Memories ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static IReadOnlyList<UserMemory> ParseExtractedMemoriesJson(string? rawModelOutput, string? sourceSessionId)
    {
        if (string.IsNullOrWhiteSpace(rawModelOutput))
        {
            return [];
        }

        var jsonSlice = ExtractJsonArraySlice(rawModelOutput);
        if (string.IsNullOrWhiteSpace(jsonSlice))
        {
            return [];
        }

        List<ExtractedMemoryDto>? dtos;
        try
        {
            dtos = JsonSerializer.Deserialize(jsonSlice, CoreJsonContext.Default.ListExtractedMemoryDto);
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
        var results = new List<UserMemory>(dtos.Count);
        foreach (var dto in dtos)
        {
            var content = dto.Content?.Trim();
            if (string.IsNullOrWhiteSpace(content))
            {
                continue;
            }

            var title = string.IsNullOrWhiteSpace(dto.Title)
                ? UserMemory.DeriveShortTitle(content)
                : dto.Title.Trim();
            results.Add(new UserMemory
            {
                Id = Guid.NewGuid().ToString("N"),
                Title = title,
                Content = content,
                Category = MemoryCategories.Normalize(dto.Category),
                Keywords = dto.Keywords?.Trim() ?? string.Empty,
                IsPinned = false,
                IsEnabled = true,
                SourceSessionId = sourceSessionId,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
            });
        }

        return results;
    }

    private static string BuildUserQueryText(IReadOnlyList<ChatMessage> eligibleMessages)
    {
        var userSnippets = new List<string>(2);
        for (var i = eligibleMessages.Count - 1; i >= 0 && userSnippets.Count < 2; i--)
        {
            var msg = eligibleMessages[i];
            if (string.Equals(msg.Role, ChatMessageRole.User, StringComparison.Ordinal) &&
                !string.IsNullOrWhiteSpace(msg.Content))
            {
                var content = msg.Content.Trim();
                userSnippets.Add(content.Length <= 220 ? content : content[..220]);
            }
        }

        return string.Join(" ", userSnippets);
    }

    private static List<UserMemory> RecallRelevantNonPinned(
        IMemoryRepository repository,
        string queryText,
        int maxCandidates)
    {
        var terms = ExtractQueryTerms(queryText);
        var scoreById = new Dictionary<string, (UserMemory Memory, int Score)>(StringComparer.Ordinal);

        // 1. FTS5 / LIKE candidates from SQLite
        if (terms.Count > 0)
        {
            var ftsHits = repository.SearchEnabledMemoriesByFts(terms, limit: Math.Max(20, maxCandidates));
            foreach (var mem in ftsHits)
            {
                var score = ScoreMemoryMatch(mem, queryText, terms, fromFts: true);
                if (score > 0)
                {
                    scoreById[mem.Id] = (mem, score);
                }
            }
        }

        // 2. Also scan enabled non-pinned memories for explicit keyword matches (fast local scan for short keywords)
        var nonPinnedPool = repository.GetEnabledNonPinnedMemories(limit: 200);
        foreach (var mem in nonPinnedPool)
        {
            var score = ScoreMemoryMatch(mem, queryText, terms, fromFts: scoreById.ContainsKey(mem.Id));
            if (score > 0)
            {
                if (!scoreById.TryGetValue(mem.Id, out var existing) || score > existing.Score)
                {
                    scoreById[mem.Id] = (mem, score);
                }
            }
        }

        return scoreById.Values
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.Memory.UpdatedAtUtc)
            .Take(maxCandidates)
            .Select(x => x.Memory)
            .ToList();
    }

    private static int ScoreMemoryMatch(UserMemory mem, string queryText, IReadOnlyList<string> terms, bool fromFts)
    {
        var score = fromFts ? 4 : 0;

        // Strong boost when user's query explicitly mentions any configured keyword
        foreach (var kw in mem.GetKeywordList())
        {
            if (kw.Length >= 2 && queryText.Contains(kw, StringComparison.OrdinalIgnoreCase))
            {
                score += 10;
            }
        }

        // Title and content term matches
        foreach (var term in terms)
        {
            if (mem.Title.Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                score += 6;
            }
            else if (mem.Content.Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                score += 3;
            }
        }

        return score;
    }

    private static bool TryAppendMemory(
        UserMemory memory,
        List<UserMemory> selected,
        HashSet<string> seenIds,
        List<string> lines,
        ref int usedChars,
        int maxChars,
        bool allowTruncateFirst)
    {
        var categoryLabel = MemoryCategories.GetShortLabel(memory.Category);
        var cleanTitle = memory.Title.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal).Trim();
        var cleanContent = memory.Content.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal).Trim();
        var sep = AppLocalization.IsZh ? "：" : ": ";
        var line = string.Equals(cleanTitle, cleanContent, StringComparison.OrdinalIgnoreCase)
            ? $"- [{categoryLabel}] {cleanContent}"
            : $"- [{categoryLabel}] {cleanTitle}{sep}{cleanContent}";

        var additionalChars = line.Length + 1;
        if (usedChars + additionalChars > maxChars)
        {
            if (!allowTruncateFirst)
            {
                return false;
            }

            var remaining = maxChars - usedChars - 4;
            if (remaining < 16)
            {
                return false;
            }

            line = line[..remaining] + "…";
            additionalChars = line.Length + 1;
        }

        seenIds.Add(memory.Id);
        selected.Add(memory);
        lines.Add(line);
        usedChars += additionalChars;
        return true;
    }

    private static void AddCjkSubTerms(string run, List<string> terms, HashSet<string> seen, int window)
    {
        if (run.Length < window)
        {
            return;
        }

        var step = run.Length > 10 ? 2 : 1;
        for (var i = 0; i + window <= run.Length && terms.Count < 18; i += step)
        {
            var sub = run.Substring(i, window);
            if (!StopWords.Contains(sub) && seen.Add(sub))
            {
                terms.Add(sub);
            }
        }
    }

    internal static string? ExtractJsonArraySlice(string raw)
    {
        var start = raw.IndexOf('[', StringComparison.Ordinal);
        var end = raw.LastIndexOf(']');
        if (start < 0 || end <= start)
        {
            return null;
        }

        return raw[start..(end + 1)];
    }

    [GeneratedRegex(@"[A-Za-z0-9_#+\.\-]{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex AsciiTermRegex();

    [GeneratedRegex(@"[\u4e00-\u9fff]{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex CjkRunRegex();
}
