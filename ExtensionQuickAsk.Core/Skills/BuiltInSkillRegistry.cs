using System.Globalization;
using System.Reflection;
using System.Text;

namespace ExtensionQuickAsk.Core.Skills;

/// <summary>
/// Discovers, parses, and caches all internal built-in skills embedded under
/// <c>Skills/BuiltIn/&lt;skill-id&gt;/SKILL.md</c> and <c>references/*.md</c>.
/// Built-in skills are strictly internal to the extension and never exposed as user files or UI settings.
/// </summary>
public sealed class BuiltInSkillRegistry
{
    private const string ResourceMarker = ".Skills.BuiltIn.";
    private const string SkillEntrySuffix = ".SKILL.md";
    private const string ReferenceFolderMarker = ".references.";

    private static readonly Lazy<BuiltInSkillRegistry> SharedDefault = new(LoadFromCoreAssembly);

    private readonly IReadOnlyList<BuiltInSkillDefinition> _skills;
    private readonly Dictionary<string, BuiltInSkillDefinition> _skillsById;

    public BuiltInSkillRegistry(IReadOnlyList<BuiltInSkillDefinition> skills)
    {
        ArgumentNullException.ThrowIfNull(skills);
        var ordered = skills
            .OrderBy(static s => s.Priority)
            .ThenBy(static s => s.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();
        _skills = ordered;
        _skillsById = new Dictionary<string, BuiltInSkillDefinition>(ordered.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var skill in ordered)
        {
            _skillsById[skill.Id] = skill;
        }
    }

    public static BuiltInSkillRegistry Default => SharedDefault.Value;

    public IReadOnlyList<BuiltInSkillDefinition> AllSkills => _skills;

    public BuiltInSkillDefinition? GetSkill(string? skillId)
    {
        if (string.IsNullOrWhiteSpace(skillId))
        {
            return null;
        }

        return _skillsById.TryGetValue(skillId.Trim(), out var skill) ? skill : null;
    }

    public BuiltInSkillTopic? GetTopic(string? skillId, string? topicId)
    {
        if (string.IsNullOrWhiteSpace(topicId))
        {
            return null;
        }

        var skill = GetSkill(skillId);
        if (skill is null)
        {
            return null;
        }

        var normalized = topicId.Trim();
        for (var i = 0; i < skill.Topics.Count; i++)
        {
            if (string.Equals(skill.Topics[i].Id, normalized, StringComparison.OrdinalIgnoreCase))
            {
                return skill.Topics[i];
            }
        }

        return null;
    }

    private static BuiltInSkillRegistry LoadFromCoreAssembly() =>
        LoadFromAssembly(typeof(BuiltInSkillRegistry).Assembly);

    public static BuiltInSkillRegistry LoadFromAssembly(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        var resourceNames = assembly.GetManifestResourceNames();
        var skillEntries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var referenceEntries = new Dictionary<string, List<(string FileStem, string ResourceName)>>(StringComparer.OrdinalIgnoreCase);

        foreach (var resourceName in resourceNames)
        {
            var markerIdx = resourceName.IndexOf(ResourceMarker, StringComparison.OrdinalIgnoreCase);
            if (markerIdx < 0 || !resourceName.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var tail = resourceName[(markerIdx + ResourceMarker.Length)..];

            if (tail.EndsWith(SkillEntrySuffix, StringComparison.OrdinalIgnoreCase))
            {
                var folderKey = tail[..^SkillEntrySuffix.Length];
                if (!string.IsNullOrWhiteSpace(folderKey))
                {
                    skillEntries[folderKey] = resourceName;
                }

                continue;
            }

            var refIdx = tail.IndexOf(ReferenceFolderMarker, StringComparison.OrdinalIgnoreCase);
            if (refIdx > 0)
            {
                var folderKey = tail[..refIdx];
                var fileWithExt = tail[(refIdx + ReferenceFolderMarker.Length)..];
                if (fileWithExt.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
                {
                    var stem = fileWithExt[..^3];
                    if (!referenceEntries.TryGetValue(folderKey, out var list))
                    {
                        list = [];
                        referenceEntries[folderKey] = list;
                    }

                    list.Add((stem, resourceName));
                }
            }
        }

        var definitions = new List<BuiltInSkillDefinition>(skillEntries.Count);
        foreach (var (folderKey, skillResource) in skillEntries)
        {
            var rawSkill = ReadResourceText(assembly, skillResource);
            if (string.IsNullOrWhiteSpace(rawSkill))
            {
                continue;
            }

            var parsed = SkillFrontmatterParser.Parse(rawSkill);
            var skillId = GetScalar(parsed, "id")
                          ?? GetScalar(parsed, "name")
                          ?? folderKey.Replace('_', '-');
            var name = GetScalar(parsed, "name") ?? skillId;
            var version = GetScalar(parsed, "version") ?? "1.0.0";
            var description = GetScalar(parsed, "description") ?? string.Empty;
            var priority = ParseInt(GetScalar(parsed, "priority"), defaultValue: 100);
            var activation = ParseActivationMode(GetScalar(parsed, "activation"));
            var requiredFlags = GetList(parsed, "requires_flags");

            var topics = new List<BuiltInSkillTopic>();
            if (referenceEntries.TryGetValue(folderKey, out var refList))
            {
                foreach (var (fileStem, refResource) in refList)
                {
                    var rawTopic = ReadResourceText(assembly, refResource);
                    if (string.IsNullOrWhiteSpace(rawTopic))
                    {
                        continue;
                    }

                    var parsedTopic = SkillFrontmatterParser.Parse(rawTopic);
                    var topicId = GetScalar(parsedTopic, "id") ?? fileStem;
                    var title = GetScalar(parsedTopic, "title") ?? topicId;
                    var topicDesc = GetScalar(parsedTopic, "description") ?? string.Empty;
                    var topicPriority = ParseInt(GetScalar(parsedTopic, "priority"), defaultValue: 100);
                    var topicFlags = GetList(parsedTopic, "requires_flags");
                    var triggerSubstrings = MergeLists(
                        GetList(parsedTopic, "triggers_zh"),
                        GetList(parsedTopic, "triggers_substrings"));
                    var triggerEn = GetList(parsedTopic, "triggers_en");
                    var triggerOnWeb = ParseBool(GetScalar(parsedTopic, "trigger_when_web_tools"));

                    if (!string.IsNullOrWhiteSpace(parsedTopic.Body))
                    {
                        topics.Add(new BuiltInSkillTopic(
                            Id: topicId,
                            Title: title,
                            Description: topicDesc,
                            Priority: topicPriority,
                            RequiredFlags: topicFlags,
                            TriggerSubstrings: triggerSubstrings,
                            TriggerEnglishWords: triggerEn,
                            TriggerWhenWebToolsActive: triggerOnWeb,
                            BodyMarkdown: parsedTopic.Body));
                    }
                }
            }

            topics.Sort(static (a, b) =>
            {
                var cmp = a.Priority.CompareTo(b.Priority);
                return cmp != 0 ? cmp : StringComparer.OrdinalIgnoreCase.Compare(a.Id, b.Id);
            });

            definitions.Add(new BuiltInSkillDefinition(
                Id: skillId,
                Name: name,
                Version: version,
                Description: description,
                Priority: priority,
                Activation: activation,
                RequiredFlags: requiredFlags,
                CoreBodyMarkdown: parsed.Body,
                Topics: topics));
        }

        return new BuiltInSkillRegistry(definitions);
    }

    private static string ReadResourceText(Assembly assembly, string resourceName)
    {
        using var stream = assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            return string.Empty;
        }

        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static string? GetScalar(ParsedSkillDocument doc, string key) =>
        doc.Scalars.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : null;

    private static IReadOnlyList<string> GetList(ParsedSkillDocument doc, string key) =>
        doc.Lists.TryGetValue(key, out var list) ? list : [];

    private static List<string> MergeLists(IReadOnlyList<string> first, IReadOnlyList<string> second)
    {
        if (first.Count == 0 && second.Count == 0)
        {
            return [];
        }

        var merged = new List<string>(first.Count + second.Count);
        merged.AddRange(first);
        merged.AddRange(second);
        return merged;
    }

    private static int ParseInt(string? raw, int defaultValue) =>
        int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : defaultValue;

    private static bool ParseBool(string? raw) =>
        bool.TryParse(raw, out var parsed) && parsed;

    private static SkillActivationMode ParseActivationMode(string? raw) =>
        string.Equals(raw, "conditional", StringComparison.OrdinalIgnoreCase)
            ? SkillActivationMode.Conditional
            : SkillActivationMode.Always;
}
