using System.Reflection;
using System.Text;
using ExtensionQuickAsk.Core.Localization;

namespace ExtensionQuickAsk.Core.Rendering;

public sealed record RenderCorpusSample(
    string Id,
    string Category,
    string Title,
    string Description,
    string Markdown,
    bool IsCustom,
    string? SourceFilePath = null);

/// <summary>
/// Loads shared built-in rendering corpus samples (embedded in ExtensionQuickAsk.Core so the
/// Render Debugger and unit/snapshot tests share the exact same fixtures) as well as optional
/// user-provided custom Markdown files from a local folder.
/// </summary>
public static class RenderCorpusRepository
{
    private const string ResourceMarker = ".Rendering.Corpus.";

    private static readonly (string Id, Func<string> CategoryGetter)[] BuiltInCatalog =
    [
        ("01-prose-chatgpt-layout", static () => CoreStrings.RenderCorpusCategoryProse),
        ("02-lists-and-tasks", static () => CoreStrings.RenderCorpusCategoryLists),
        ("03-tables", static () => CoreStrings.RenderCorpusCategoryTables),
        ("04-code-blocks", static () => CoreStrings.RenderCorpusCategoryCode),
        ("05-math-formulas", static () => CoreStrings.RenderCorpusCategoryMath),
        ("06-links-security", static () => CoreStrings.RenderCorpusCategorySecurity),
        ("07-mermaid-core-diagrams", static () => CoreStrings.RenderCorpusCategoryMermaid),
        ("08-mermaid-lenient-broken", static () => CoreStrings.RenderCorpusCategoryMermaidLenient),
        ("09-mermaid-config-whitelist", static () => CoreStrings.RenderCorpusCategoryMermaidConfig),
        ("10-reasoning-and-citations", static () => CoreStrings.RenderCorpusCategoryInteractive),
        ("11-vitepress-code-blocks", static () => CoreStrings.RenderCorpusCategoryCode),
    ];

    public static IReadOnlyList<RenderCorpusSample> LoadBuiltInSamples()
    {
        var assembly = typeof(RenderCorpusRepository).Assembly;
        var resourceNames = assembly.GetManifestResourceNames();
        var results = new List<RenderCorpusSample>(BuiltInCatalog.Length);

        foreach (var (id, categoryGetter) in BuiltInCatalog)
        {
            var expectedSuffix = $"{ResourceMarker}{id}.md";
            var match = resourceNames.FirstOrDefault(n => n.EndsWith(expectedSuffix, StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                continue;
            }

            using var stream = assembly.GetManifestResourceStream(match);
            if (stream is null)
            {
                continue;
            }

            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var content = reader.ReadToEnd();
            results.Add(new RenderCorpusSample(
                Id: id,
                Category: categoryGetter(),
                Title: CoreStrings.RenderCorpusSampleTitle(id),
                Description: CoreStrings.RenderCorpusSampleDesc(id),
                Markdown: content,
                IsCustom: false));
        }

        return results;
    }

    public static IReadOnlyList<RenderCorpusSample> LoadCustomSamples(string? customDirectory)
    {
        if (string.IsNullOrWhiteSpace(customDirectory) || !Directory.Exists(customDirectory))
        {
            return [];
        }

        var results = new List<RenderCorpusSample>();
        try
        {
            var files = Directory.EnumerateFiles(customDirectory, "*.md", SearchOption.TopDirectoryOnly)
                .OrderBy(static p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase);

            foreach (var file in files)
            {
                try
                {
                    var info = new FileInfo(file);
                    if (!info.Exists || info.Length > 512 * 1024)
                    {
                        continue;
                    }

                    var content = File.ReadAllText(file, Encoding.UTF8);
                    var name = Path.GetFileNameWithoutExtension(file);
                    results.Add(new RenderCorpusSample(
                        Id: $"custom.{name}",
                        Category: CoreStrings.RenderCorpusCategoryCustom,
                        Title: name,
                        Description: CoreStrings.RenderCorpusSampleDesc($"custom.{name}"),
                        Markdown: content,
                        IsCustom: true,
                        SourceFilePath: file));
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        return results;
    }
}
