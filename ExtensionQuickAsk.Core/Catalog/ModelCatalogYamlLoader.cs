using System.Globalization;
using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Catalog;

public static class ModelCatalogYamlLoader
{
    public const string EmbeddedResourceName = "ExtensionQuickAsk.Core.Catalog.models.yaml";

    public static ModelCatalogDocument LoadEmbeddedSnapshot()
    {
        var assembly = typeof(ModelCatalogYamlLoader).Assembly;
        using var stream = assembly.GetManifestResourceStream(EmbeddedResourceName)
            ?? throw new InvalidOperationException($"Embedded model catalog resource '{EmbeddedResourceName}' was not found.");
        using var reader = new StreamReader(stream);
        var yaml = reader.ReadToEnd();
        return Load(yaml, currentAppVersion: null, enforceAppVersion: false);
    }

    public static bool TryLoad(
        string yamlText,
        Version? currentAppVersion,
        out ModelCatalogDocument? document,
        out string? error)
    {
        try
        {
            document = Load(yamlText, currentAppVersion, enforceAppVersion: currentAppVersion is not null);
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is YamlParseException or FormatException or ArgumentException)
        {
            document = null;
            error = ex.Message;
            return false;
        }
    }

    public static ModelCatalogDocument Load(
        string yamlText,
        Version? currentAppVersion = null,
        bool enforceAppVersion = true)
    {
        var rootNode = CatalogYamlParser.Parse(yamlText);
        if (rootNode is not YamlMappingNode root)
        {
            throw new YamlParseException("Catalog root must be a YAML mapping.", rootNode.LineNumber);
        }

        var schemaVersion = ReadRequiredInt(root, "schemaVersion");
        if (schemaVersion != ModelCatalogDocument.SupportedSchemaVersion)
        {
            throw new YamlParseException(
                $"Unsupported catalog schemaVersion {schemaVersion} (supported: {ModelCatalogDocument.SupportedSchemaVersion}).",
                root.LineNumber);
        }

        var catalogVersion = ReadRequiredString(root, "catalogVersion");
        var minAppVersion = ReadRequiredString(root, "minAppVersion");

        if (enforceAppVersion && currentAppVersion is not null)
        {
            if (!TryParseNormalizedVersion(minAppVersion, out var minVer))
            {
                throw new YamlParseException($"Invalid minAppVersion '{minAppVersion}'.", root.LineNumber);
            }

            var normalizedCurrent = NormalizeVersion(currentAppVersion);
            if (minVer > normalizedCurrent)
            {
                throw new YamlParseException(
                    $"Catalog requires app version >= {minAppVersion}, current version is {normalizedCurrent}.",
                    root.LineNumber);
            }
        }

        var providers = ReadProviders(root);
        var customPresets = ReadCustomPresets(root);
        var inferenceRules = ReadInferenceRules(root);

        return new ModelCatalogDocument(
            schemaVersion,
            catalogVersion,
            minAppVersion,
            providers,
            customPresets,
            inferenceRules);
    }

    public static bool TryParseNormalizedVersion(string? text, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim().TrimStart('v', 'V');
        if (!Version.TryParse(trimmed, out var parsed))
        {
            return false;
        }

        version = NormalizeVersion(parsed);
        return true;
    }

    public static Version NormalizeVersion(Version v) =>
        new(
            Math.Max(0, v.Major),
            Math.Max(0, v.Minor),
            Math.Max(0, v.Build),
            Math.Max(0, v.Revision));

    public static int CompareCatalogVersions(string? left, string? right)
    {
        var leftParts = ParseDotSegments(left);
        var rightParts = ParseDotSegments(right);
        var len = Math.Max(leftParts.Length, rightParts.Length);
        for (var i = 0; i < len; i++)
        {
            var l = i < leftParts.Length ? leftParts[i] : 0;
            var r = i < rightParts.Length ? rightParts[i] : 0;
            var cmp = l.CompareTo(r);
            if (cmp != 0)
            {
                return cmp;
            }
        }

        return string.Compare(left ?? string.Empty, right ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    private static int[] ParseDotSegments(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return [];
        }

        var parts = version.Trim().Split('.', StringSplitOptions.RemoveEmptyEntries);
        var result = new int[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            result[i] = int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var val) ? val : 0;
        }

        return result;
    }

    private static List<CatalogProviderEntry> ReadProviders(YamlMappingNode root)
    {
        if (!root.TryGet("providers", out var node) || node is not YamlSequenceNode seq || seq.Items.Count == 0)
        {
            throw new YamlParseException("Catalog must contain a non-empty 'providers' list.", root.LineNumber);
        }

        var list = new List<CatalogProviderEntry>(seq.Items.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in seq.Items)
        {
            if (item is not YamlMappingNode map)
            {
                throw new YamlParseException("Provider entry must be a mapping.", item.LineNumber);
            }

            var id = ReadRequiredString(map, "id").ToLowerInvariant();
            if (!seen.Add(id))
            {
                throw new YamlParseException($"Duplicate provider id '{id}'.", map.LineNumber);
            }

            var displayName = ReadRequiredString(map, "displayName");
            var shortName = ReadOptionalString(map, "shortName") ?? displayName;
            var protocol = ProviderProtocols.Normalize(ReadRequiredString(map, "protocol"), id);
            var defaultBaseUrl = ReadRequiredString(map, "defaultBaseUrl");
            var defaultModel = ReadRequiredString(map, "defaultModel");
            var cap = ReadOptionalInt(map, "defaultMaxOutputTokensCap") ?? 65_536;
            var recommended = ReadStringList(map, "recommendedModels");
            var models = ReadModels(map);

            list.Add(new CatalogProviderEntry(
                id,
                displayName,
                shortName,
                protocol,
                defaultBaseUrl,
                defaultModel,
                Math.Max(256, cap),
                recommended,
                models));
        }

        return list;
    }

    private static List<CatalogModelEntry> ReadModels(YamlMappingNode providerMap)
    {
        if (!providerMap.TryGet("models", out var node) || node is not YamlSequenceNode seq || seq.Items.Count == 0)
        {
            throw new YamlParseException("Provider must contain a non-empty 'models' list.", providerMap.LineNumber);
        }

        var list = new List<CatalogModelEntry>(seq.Items.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in seq.Items)
        {
            if (item is not YamlMappingNode map)
            {
                throw new YamlParseException("Model entry must be a mapping.", item.LineNumber);
            }

            var id = ReadRequiredString(map, "id");
            if (!seen.Add(id))
            {
                throw new YamlParseException($"Duplicate model id '{id}'.", map.LineNumber);
            }

            var displayName = ReadOptionalString(map, "displayName");
            var contextWindow = ReadRequiredInt(map, "contextWindow");
            if (contextWindow < 1024)
            {
                throw new YamlParseException($"Model '{id}' contextWindow must be >= 1024.", map.LineNumber);
            }

            var maxOutputTokens = ReadOptionalInt(map, "maxOutputTokens");
            if (maxOutputTokens.HasValue && maxOutputTokens.Value <= 0)
            {
                throw new YamlParseException($"Model '{id}' maxOutputTokens must be positive.", map.LineNumber);
            }

            var supportsTemperature = ReadOptionalBool(map, "supportsTemperature");
            var capabilities = ReadCapabilities(map) ?? new CatalogCapabilities();
            var reasoning = ReadReasoningConfig(map);
            var pricing = ReadPricing(map);
            var deprecated = ReadOptionalBool(map, "deprecated") ?? false;
            var deprecatedNote = ReadOptionalString(map, "deprecatedNote");
            var releasedAt = ReadOptionalString(map, "releasedAt");

            list.Add(new CatalogModelEntry(
                id,
                displayName,
                contextWindow,
                maxOutputTokens,
                supportsTemperature,
                capabilities,
                reasoning,
                pricing,
                deprecated,
                deprecatedNote,
                releasedAt));
        }

        return list;
    }

    private static List<CatalogCustomPresetEntry> ReadCustomPresets(YamlMappingNode root)
    {
        if (!root.TryGet("customPresets", out var node) || node is not YamlSequenceNode seq)
        {
            return [];
        }

        var list = new List<CatalogCustomPresetEntry>(seq.Items.Count);
        foreach (var item in seq.Items)
        {
            if (item is not YamlMappingNode map)
            {
                throw new YamlParseException("Custom preset entry must be a mapping.", item.LineNumber);
            }

            var presetId = ReadRequiredString(map, "presetId").ToLowerInvariant();
            var displayName = ReadRequiredString(map, "displayName");
            var subtitle = ReadOptionalString(map, "subtitle") ?? string.Empty;
            var protocol = ProviderProtocols.Normalize(ReadRequiredString(map, "protocol"), presetId);
            var defaultBaseUrl = ReadRequiredString(map, "defaultBaseUrl");
            var defaultModel = ReadRequiredString(map, "defaultModel");
            var recommended = ReadStringList(map, "recommendedModels");
            var alias = ReadRequiredString(map, "alias").TrimStart('@').ToLowerInvariant();
            var requiresApiKey = ReadOptionalBool(map, "requiresApiKey") ?? true;
            var defaultHeaders = ReadStringDictionary(map, "defaultHeaders");

            list.Add(new CatalogCustomPresetEntry(
                presetId,
                displayName,
                subtitle,
                protocol,
                defaultBaseUrl,
                defaultModel,
                recommended,
                alias,
                requiresApiKey,
                defaultHeaders));
        }

        return list;
    }

    private static List<CatalogInferenceRule> ReadInferenceRules(YamlMappingNode root)
    {
        if (!root.TryGet("inferenceRules", out var node) || node is not YamlSequenceNode seq)
        {
            return [];
        }

        var list = new List<CatalogInferenceRule>(seq.Items.Count);
        foreach (var item in seq.Items)
        {
            if (item is not YamlMappingNode map)
            {
                throw new YamlParseException("Inference rule must be a mapping.", item.LineNumber);
            }

            var name = ReadRequiredString(map, "name");
            var matchTypeRaw = ReadRequiredString(map, "matchType").ToLowerInvariant();
            var matchType = matchTypeRaw switch
            {
                "prefix" => InferenceMatchType.Prefix,
                "contains" => InferenceMatchType.Contains,
                "regex" => InferenceMatchType.Regex,
                _ => throw new YamlParseException($"Unknown matchType '{matchTypeRaw}' in rule '{name}'.", map.LineNumber),
            };

            var pattern = ReadRequiredString(map, "pattern");
            var providerId = ReadOptionalString(map, "providerId");
            var contextWindow = ReadOptionalInt(map, "contextWindow");
            var maxOutputTokens = ReadOptionalInt(map, "maxOutputTokens");
            var supportsTemperature = ReadOptionalBool(map, "supportsTemperature");
            var capabilities = ReadCapabilities(map);
            var reasoning = ReadReasoningConfig(map);

            list.Add(new CatalogInferenceRule(
                name,
                matchType,
                pattern,
                providerId,
                contextWindow,
                maxOutputTokens,
                supportsTemperature,
                capabilities,
                reasoning));
        }

        return list;
    }

    private static CatalogCapabilities? ReadCapabilities(YamlMappingNode parent)
    {
        if (!parent.TryGet("capabilities", out var node) || node is not YamlMappingNode map)
        {
            return null;
        }

        return new CatalogCapabilities(
            Vision: ReadOptionalBool(map, "vision"),
            Reasoning: ReadOptionalBool(map, "reasoning"),
            ToolCalling: ReadOptionalBool(map, "toolCalling"));
    }

    private static CatalogReasoningConfig? ReadReasoningConfig(YamlMappingNode parent)
    {
        if (!parent.TryGet("reasoning", out var node) || node is not YamlMappingNode map)
        {
            return null;
        }

        var levels = ReadStringList(map, "levels")
            .Select(l => ModelCatalogDisplayHelpers.NormalizeReasoningLevel(l) ?? l.Trim().ToLowerInvariant())
            .Where(l => !string.IsNullOrEmpty(l))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (levels.Count == 0)
        {
            throw new YamlParseException("reasoning.levels must contain at least one level.", map.LineNumber);
        }

        var defaultLevelRaw = ReadRequiredString(map, "defaultLevel");
        var defaultLevel = ModelCatalogDisplayHelpers.NormalizeReasoningLevel(defaultLevelRaw) ?? defaultLevelRaw.Trim().ToLowerInvariant();
        var strategy = ModelCatalogDisplayHelpers.ParseStrategy(ReadRequiredString(map, "strategy"));
        var budgetTokens = ReadIntDictionary(map, "budgetTokens");

        return new CatalogReasoningConfig(levels, defaultLevel, strategy, budgetTokens);
    }

    private static CatalogPricing? ReadPricing(YamlMappingNode parent)
    {
        if (!parent.TryGet("pricing", out var node) || node is not YamlMappingNode map)
        {
            return null;
        }

        var input = ReadOptionalDouble(map, "input");
        var output = ReadOptionalDouble(map, "output");
        var cached = ReadOptionalDouble(map, "cachedInput");
        if (!input.HasValue && !output.HasValue && !cached.HasValue)
        {
            return null;
        }

        return new CatalogPricing(input, output, cached);
    }

    private static string ReadRequiredString(YamlMappingNode map, string key)
    {
        var value = ReadOptionalString(map, key);
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new YamlParseException($"Missing required string field '{key}'.", map.LineNumber);
        }

        return value;
    }

    private static string? ReadOptionalString(YamlMappingNode map, string key)
    {
        if (!map.TryGet(key, out var node) || node is null)
        {
            return null;
        }

        if (node is not YamlScalarNode scalar)
        {
            throw new YamlParseException($"Field '{key}' must be a scalar string.", node.LineNumber);
        }

        return scalar.IsNull ? null : scalar.Value;
    }

    private static int ReadRequiredInt(YamlMappingNode map, string key)
    {
        var value = ReadOptionalInt(map, key);
        if (!value.HasValue)
        {
            throw new YamlParseException($"Missing required integer field '{key}'.", map.LineNumber);
        }

        return value.Value;
    }

    private static int? ReadOptionalInt(YamlMappingNode map, string key)
    {
        if (!map.TryGet(key, out var node) || node is null)
        {
            return null;
        }

        if (node is not YamlScalarNode scalar)
        {
            throw new YamlParseException($"Field '{key}' must be an integer.", node.LineNumber);
        }

        if (scalar.IsNull)
        {
            return null;
        }

        var cleaned = scalar.Value!.Replace("_", string.Empty, StringComparison.Ordinal);
        if (!int.TryParse(cleaned, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            throw new YamlParseException($"Invalid integer '{scalar.Value}' for field '{key}'.", scalar.LineNumber);
        }

        return parsed;
    }

    private static double? ReadOptionalDouble(YamlMappingNode map, string key)
    {
        if (!map.TryGet(key, out var node) || node is null)
        {
            return null;
        }

        if (node is not YamlScalarNode scalar)
        {
            throw new YamlParseException($"Field '{key}' must be a number.", node.LineNumber);
        }

        if (scalar.IsNull)
        {
            return null;
        }

        if (!double.TryParse(scalar.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ||
            double.IsNaN(parsed) || double.IsInfinity(parsed) || parsed < 0)
        {
            throw new YamlParseException($"Invalid non-negative number '{scalar.Value}' for field '{key}'.", scalar.LineNumber);
        }

        return parsed;
    }

    private static bool? ReadOptionalBool(YamlMappingNode map, string key)
    {
        if (!map.TryGet(key, out var node) || node is null)
        {
            return null;
        }

        if (node is not YamlScalarNode scalar)
        {
            throw new YamlParseException($"Field '{key}' must be a boolean.", node.LineNumber);
        }

        if (scalar.IsNull)
        {
            return null;
        }

        if (string.Equals(scalar.Value, "true", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(scalar.Value, "false", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        throw new YamlParseException($"Invalid boolean '{scalar.Value}' for field '{key}'.", scalar.LineNumber);
    }

    private static List<string> ReadStringList(YamlMappingNode map, string key)
    {
        if (!map.TryGet(key, out var node) || node is null)
        {
            return [];
        }

        if (node is not YamlSequenceNode seq)
        {
            throw new YamlParseException($"Field '{key}' must be a sequence.", node.LineNumber);
        }

        var list = new List<string>(seq.Items.Count);
        foreach (var item in seq.Items)
        {
            if (item is not YamlScalarNode scalar || scalar.IsNull || string.IsNullOrWhiteSpace(scalar.Value))
            {
                continue;
            }

            list.Add(scalar.Value.Trim());
        }

        return list;
    }

    private static Dictionary<string, string>? ReadStringDictionary(YamlMappingNode map, string key)
    {
        if (!map.TryGet(key, out var node) || node is null)
        {
            return null;
        }

        if (node is not YamlMappingNode dictNode)
        {
            throw new YamlParseException($"Field '{key}' must be a mapping.", node.LineNumber);
        }

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in dictNode.Entries)
        {
            if (v is YamlScalarNode scalar && !scalar.IsNull && scalar.Value is not null)
            {
                result[k] = scalar.Value;
            }
        }

        return result.Count > 0 ? result : null;
    }

    private static Dictionary<string, int>? ReadIntDictionary(YamlMappingNode map, string key)
    {
        if (!map.TryGet(key, out var node) || node is null)
        {
            return null;
        }

        if (node is not YamlMappingNode dictNode)
        {
            throw new YamlParseException($"Field '{key}' must be a mapping.", node.LineNumber);
        }

        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in dictNode.Entries)
        {
            if (v is YamlScalarNode scalar && !scalar.IsNull &&
                int.TryParse(scalar.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
                parsed >= 0)
            {
                result[k] = parsed;
            }
        }

        return result.Count > 0 ? result : null;
    }
}
