using System.Globalization;
using System.Text;
using System.Text.Json;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Rendering.CodeBlocks;
using ExtensionQuickAsk.Core.Rendering.Mermaid;
using ExtensionQuickAsk.Core.Security;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Skills;
using ExtensionQuickAsk.Core.Utilities;

namespace ExtensionQuickAsk.Core.Rendering;

public sealed record RenderDebugExportResult(
    string OutputDirectory,
    int SampleCount,
    int FilesWritten);

/// <summary>
/// Batch-exports RenderCorpus samples, normalized/sanitized outputs, Fluent &amp; Legacy Adaptive Card
/// JSON payloads, and link/Mermaid-config diagnostics to a local folder for offline review (Spec 12.7).
/// Strictly local-only; never uploads data.
/// </summary>
public static class RenderDebugExporter
{
    public static RenderDebugExportResult ExportSamples(
        IReadOnlyList<RenderCorpusSample> samples,
        string baseExportDirectory)
    {
        ArgumentNullException.ThrowIfNull(samples);
        if (string.IsNullOrWhiteSpace(baseExportDirectory))
        {
            throw new ArgumentException("Export directory is required.", nameof(baseExportDirectory));
        }

        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        var runDir = Path.Combine(baseExportDirectory, $"render_debug_{stamp}");
        Directory.CreateDirectory(runDir);

        var filesWritten = 0;
        using var mermaidEngine = new NativeMermaidEngine();
        var mathCacheDir = Path.Combine(runDir, "_math_temp");
        var mathRenderer = new NativeMathRenderer(mathCacheDir, SystemThemeDetector.IsSystemDarkTheme);
        var summaryBuilder = new StringBuilder(4096);
        summaryBuilder.AppendLine("# Render Debug Batch Export");
        summaryBuilder.AppendLine();
        summaryBuilder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"- Samples: {samples.Count}"));
        summaryBuilder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"- Locked Mermaid Baseline: {MermaidBaselineCatalog.LockedMermaidVersion} ({MermaidBaselineCatalog.AllOfficialPlugins.Count} plugins)"));
        summaryBuilder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"- Native Mermaid Engine: {NativeMermaidEngine.EngineVersion}"));
        summaryBuilder.AppendLine();

        foreach (var sample in samples)
        {
            var safeFolder = SanitizeFileName(sample.Id);
            var sampleDir = Path.Combine(runDir, safeFolder);
            Directory.CreateDirectory(sampleDir);

            // 1. Original, Normalized, and Link-Sanitized Markdown
            var norm = MarkdownNormalizer.Normalize(sample.Markdown);
            var sanitized = SafeLinkPolicy.SanitizeMarkdownLinks(norm.NormalizedMarkdown);

            File.WriteAllText(Path.Combine(sampleDir, "01_source.md"), sample.Markdown, Encoding.UTF8);
            File.WriteAllText(Path.Combine(sampleDir, "02_normalized.md"), norm.NormalizedMarkdown, Encoding.UTF8);
            File.WriteAllText(Path.Combine(sampleDir, "03_sanitized.md"), sanitized.SanitizedMarkdown, Encoding.UTF8);
            filesWritten += 3;

            // 2. Compiled Adaptive Prose Cards + Native Math PNGs + VitePress Code & CodeGroup PNGs
            var compiled = AdaptiveMarkdownCompiler.Compile(sanitized.SanitizedMarkdown);
            var proseIdx = 0;
            var mathIdx = 0;
            var vpCodeIdx = 0;
            var vpGroupIdx = 0;
            foreach (var seg in compiled.Segments)
            {
                if (seg.Kind == CompiledSegmentKind.AdaptiveProseCard && !string.IsNullOrEmpty(seg.TemplateJson))
                {
                    proseIdx++;
                    File.WriteAllText(Path.Combine(sampleDir, $"prose_{proseIdx:D2}.template.json"), seg.TemplateJson, Encoding.UTF8);
                    File.WriteAllText(Path.Combine(sampleDir, $"prose_{proseIdx:D2}.data.json"), seg.DataJson ?? "{}", Encoding.UTF8);
                    filesWritten += 2;
                }
                else if (seg.Kind == CompiledSegmentKind.MathBlock && !string.IsNullOrWhiteSpace(seg.RawContent))
                {
                    mathIdx++;
                    var darkMath = mathRenderer.RenderOrGetCached(seg.RawContent, isDisplayMode: true, isDarkOverride: true);
                    if (darkMath.PngBytes is { Length: > 0 })
                    {
                        File.WriteAllBytes(Path.Combine(sampleDir, $"math_{mathIdx:D2}_dark.png"), darkMath.PngBytes);
                        filesWritten++;
                    }

                    var lightMath = mathRenderer.RenderOrGetCached(seg.RawContent, isDisplayMode: true, isDarkOverride: false);
                    if (lightMath.PngBytes is { Length: > 0 })
                    {
                        File.WriteAllBytes(Path.Combine(sampleDir, $"math_{mathIdx:D2}_light.png"), lightMath.PngBytes);
                        filesWritten++;
                    }
                }
                else if (seg.Kind == CompiledSegmentKind.CodeBlock && seg.RawContent is not null)
                {
                    vpCodeIdx++;
                    var parsedDoc = VitePressCodeParser.ParseCodeDocument(seg.RawContent, seg.FullInfoString ?? seg.Language);
                    var vpDark = VitePressCodeCardBuilder.BuildSingle(parsedDoc, new VitePressCodeCardOptions(IsDark: true));
                    var vpLight = VitePressCodeCardBuilder.BuildSingle(parsedDoc, new VitePressCodeCardOptions(IsDark: false));
                    File.WriteAllText(Path.Combine(sampleDir, $"vp_code_{vpCodeIdx:D2}_dark.template.json"), vpDark.TemplateJson, Encoding.UTF8);
                    File.WriteAllText(Path.Combine(sampleDir, $"vp_code_{vpCodeIdx:D2}_dark.data.json"), vpDark.DataJson, Encoding.UTF8);
                    File.WriteAllText(Path.Combine(sampleDir, $"vp_code_{vpCodeIdx:D2}_light.template.json"), vpLight.TemplateJson, Encoding.UTF8);
                    File.WriteAllText(Path.Combine(sampleDir, $"vp_code_{vpCodeIdx:D2}_light.data.json"), vpLight.DataJson, Encoding.UTF8);
                    filesWritten += 4;
                }
                else if (seg.Kind == CompiledSegmentKind.CodeGroup && seg.CodeGroupTabs is { Count: > 0 })
                {
                    vpGroupIdx++;
                    for (var tabIdx = 0; tabIdx < seg.CodeGroupTabs.Count; tabIdx++)
                    {
                        var vpTab = VitePressCodeCardBuilder.BuildCodeGroup(
                            seg.CodeGroupTabs,
                            tabIdx,
                            new VitePressCodeCardOptions(IsDark: true));
                        File.WriteAllText(Path.Combine(sampleDir, $"vp_group_{vpGroupIdx:D2}_tab{tabIdx + 1:D2}.template.json"), vpTab.TemplateJson, Encoding.UTF8);
                        File.WriteAllText(Path.Combine(sampleDir, $"vp_group_{vpGroupIdx:D2}_tab{tabIdx + 1:D2}.data.json"), vpTab.DataJson, Encoding.UTF8);
                        filesWritten += 2;
                    }
                }
            }

            // 3. Code blocks (Fluent vs Legacy Adaptive Card JSON) + Native Mermaid PNGs
            var codeBlocks = MarkdownConversationFormatter.ExtractAllCodeBlocks(sample.Markdown);
            var mermaidDiagCount = 0;
            var mermaidOkCount = 0;
            var mermaidRepairedCount = 0;
            for (var i = 0; i < codeBlocks.Count; i++)
            {
                var cb = codeBlocks[i];
                if (string.Equals(cb.Language, "mermaid", StringComparison.OrdinalIgnoreCase))
                {
                    mermaidDiagCount++;
                    var cfg = MermaidConfigWhitelist.ParseAndFilter(cb.Code);
                    var darkRes = mermaidEngine.Render(cb.Code, isDark: true, enableLenientMode: true, dpiScale: 2.0f);
                    var lightRes = mermaidEngine.Render(cb.Code, isDark: false, enableLenientMode: true, dpiScale: 2.0f);
                    if (darkRes.Success)
                    {
                        mermaidOkCount++;
                    }

                    if (darkRes.WasLenientRepaired)
                    {
                        mermaidRepairedCount++;
                    }

                    var cfgReport = FormatMermaidConfigDiagnostic(cb.Index, cfg, darkRes);
                    File.WriteAllText(Path.Combine(sampleDir, $"mermaid_{mermaidDiagCount:D2}_config.txt"), cfgReport, Encoding.UTF8);
                    filesWritten++;

                    var darkPng = darkRes.Success ? darkRes.PngBytes : darkRes.ErrorCardPngBytes;
                    if (darkPng is { Length: > 0 })
                    {
                        var suffix = darkRes.Success ? "dark" : "error_dark";
                        File.WriteAllBytes(Path.Combine(sampleDir, $"mermaid_{mermaidDiagCount:D2}_{suffix}.png"), darkPng);
                        filesWritten++;
                    }

                    var lightPng = lightRes.Success ? lightRes.PngBytes : lightRes.ErrorCardPngBytes;
                    if (lightPng is { Length: > 0 })
                    {
                        var suffix = lightRes.Success ? "light" : "error_light";
                        File.WriteAllBytes(Path.Combine(sampleDir, $"mermaid_{mermaidDiagCount:D2}_{suffix}.png"), lightPng);
                        filesWritten++;
                    }

                    if (darkRes.WasLenientRepaired && darkRes.RepairResult is not null)
                    {
                        File.WriteAllText(Path.Combine(sampleDir, $"mermaid_{mermaidDiagCount:D2}_repaired.mmd"), darkRes.RepairResult.RepairedSource, Encoding.UTF8);
                        filesWritten++;
                    }

                    continue;
                }

                var fluentCard = CodeBlockCardBuilder.Build(cb.Code, cb.Language, cb.LineCount, FluentCodeCardOptions.FluentDefault);
                var legacyCard = CodeBlockCardBuilder.Build(cb.Code, cb.Language, cb.LineCount, FluentCodeCardOptions.Legacy);
                File.WriteAllText(Path.Combine(sampleDir, $"code_{i + 1:D2}_fluent.template.json"), fluentCard.TemplateJson, Encoding.UTF8);
                File.WriteAllText(Path.Combine(sampleDir, $"code_{i + 1:D2}_fluent.data.json"), fluentCard.DataJson, Encoding.UTF8);
                File.WriteAllText(Path.Combine(sampleDir, $"code_{i + 1:D2}_legacy.template.json"), legacyCard.TemplateJson, Encoding.UTF8);
                filesWritten += 3;
            }

            // 4. Per-sample diagnostics JSON
            var diagText = BuildSampleDiagnosticsJson(sample, norm.Stats, sanitized.Diagnostics, codeBlocks.Count, mermaidDiagCount);
            File.WriteAllText(Path.Combine(sampleDir, "diagnostics.json"), diagText, Encoding.UTF8);
            filesWritten++;

            summaryBuilder.AppendLine(string.Create(
                CultureInfo.InvariantCulture,
                $"- `{sample.Id}`: proseCards={proseIdx}, mathPngs={mathIdx}, normChanges={norm.Stats.TotalChanges}, linksBlocked={sanitized.BlockedCount}, linksRewritten={sanitized.RewrittenCount}, codeBlocks={codeBlocks.Count}, mermaid={mermaidOkCount}/{mermaidDiagCount} (repaired={mermaidRepairedCount})"));
        }

        try
        {
            if (Directory.Exists(mathCacheDir))
            {
                Directory.Delete(mathCacheDir, recursive: true);
            }
        }
        catch
        {
        }

        // Also export the 7 M0 CmdPal probe cards + probe local PNG
        var probeDir = Path.Combine(runDir, "_cmdpal_probes");
        Directory.CreateDirectory(probeDir);
        var probePngPath = Path.Combine(probeDir, "probe_local_dark.png");
        var probePngBytes = ImagePlaceholderRenderer.RenderPng(260, 96, isDark: true, isError: false, altText: "Local Canvas PNG", host: "M0 file:// PNG Probe", dpiScale: 2.0f);
        File.WriteAllBytes(probePngPath, probePngBytes);
        filesWritten++;
        var probePngUri = new Uri(probePngPath, UriKind.Absolute).AbsoluteUri;
        foreach (var probe in CmdPalCapabilityProbeBuilder.BuildAllProbes(localPngFileUri: probePngUri))
        {
            File.WriteAllText(Path.Combine(probeDir, $"{probe.Id}.template.json"), probe.TemplateJson, Encoding.UTF8);
            File.WriteAllText(Path.Combine(probeDir, $"{probe.Id}.data.json"), probe.DataJson, Encoding.UTF8);
            filesWritten += 2;
        }

        // Export developer-only built-in skill composition snapshot for offline verification
        var skillSnapshot = BuildBuiltInSkillSnapshotMarkdown();
        File.WriteAllText(Path.Combine(runDir, "builtin_skill_snapshot.md"), skillSnapshot, Encoding.UTF8);
        filesWritten++;

        File.WriteAllText(Path.Combine(runDir, "SUMMARY.md"), summaryBuilder.ToString(), Encoding.UTF8);
        filesWritten++;

        return new RenderDebugExportResult(runDir, samples.Count, filesWritten);
    }

    private static string BuildBuiltInSkillSnapshotMarkdown()
    {
        var registry = BuiltInSkillRegistry.Default;
        var sb = new StringBuilder(4096);
        sb.AppendLine("# Built-in Skill Composition Snapshot (Developer Only)");
        sb.AppendLine();
        sb.AppendLine(CultureInfo.InvariantCulture, $"- Registered built-in skills: {registry.AllSkills.Count}");
        foreach (var skill in registry.AllSkills)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"  - `{skill.Id}` v{skill.Version} (priority={skill.Priority}, activation={skill.Activation}, topics={skill.Topics.Count})");
            foreach (var topic in skill.Topics)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"    - `{topic.Id}` (priority={topic.Priority}, flags=[{string.Join(", ", topic.RequiredFlags)}], webTrigger={topic.TriggerWhenWebToolsActive})");
            }
        }

        sb.AppendLine();

        var scenarios = new (string Label, SkillResolutionContext Context)[]
        {
            ("AllEnabled / Casual Chat", new SkillResolutionContext(RenderFeatureFlags.AllEnabled, MermaidRenderMode.LocalOnly, HasActiveWebTools: false, LatestUserPrompt: "Hello, how are you today?")),
            ("AllEnabled / Code + CodeGroup", new SkillResolutionContext(RenderFeatureFlags.AllEnabled, MermaidRenderMode.LocalOnly, HasActiveWebTools: false, LatestUserPrompt: "Compare pnpm and yarn install commands and show a TypeScript config diff")),
            ("AllEnabled / Mermaid Diagram", new SkillResolutionContext(RenderFeatureFlags.AllEnabled, MermaidRenderMode.LocalOnly, HasActiveWebTools: false, LatestUserPrompt: "Draw an OAuth2 authorization sequence diagram")),
            ("AllEnabled / Math + Table", new SkillResolutionContext(RenderFeatureFlags.AllEnabled, MermaidRenderMode.LocalOnly, HasActiveWebTools: false, LatestUserPrompt: "Derive the attention softmax formula and summarize in a comparison table")),
            ("AllEnabled / Web Search Active", new SkillResolutionContext(RenderFeatureFlags.AllEnabled, MermaidRenderMode.LocalOnly, HasActiveWebTools: true, LatestUserPrompt: "Search latest .NET 10 release highlights")),
            ("Legacy Flags / Mermaid Off", new SkillResolutionContext(RenderFeatureFlags.Legacy, MermaidRenderMode.Off, HasActiveWebTools: false, LatestUserPrompt: "Show code diff and draw flowchart")),
        };

        foreach (var (label, ctx) in scenarios)
        {
            var composed = BuiltInSkillComposer.Compose(ctx, registry);
            sb.AppendLine(CultureInfo.InvariantCulture, $"## Scenario: {label}");
            sb.AppendLine();
            sb.AppendLine(CultureInfo.InvariantCulture, $"- Active skills: `{string.Join(", ", composed.ActiveSkillIds)}`");
            sb.AppendLine(CultureInfo.InvariantCulture, $"- Active topics: `{(composed.ActiveTopicIds.Count == 0 ? "(none)" : string.Join(", ", composed.ActiveTopicIds))}`");
            sb.AppendLine(CultureInfo.InvariantCulture, $"- Estimated size: {composed.EstimatedChars} chars (~{composed.EstimatedTokens} conservative tokens)");
            sb.AppendLine();
            if (!string.IsNullOrWhiteSpace(composed.StableCoreBlock))
            {
                sb.AppendLine("### Layer 1 · Stable Core");
                sb.AppendLine();
                sb.AppendLine("````markdown");
                sb.AppendLine(composed.StableCoreBlock);
                sb.AppendLine("````");
                sb.AppendLine();
            }

            if (!string.IsNullOrWhiteSpace(composed.DynamicReferenceBlock))
            {
                sb.AppendLine("### Layer 2 · Dynamic References");
                sb.AppendLine();
                sb.AppendLine("````markdown");
                sb.AppendLine(composed.DynamicReferenceBlock);
                sb.AppendLine("````");
                sb.AppendLine();
            }
        }

        return sb.ToString();
    }

    private static string FormatMermaidConfigDiagnostic(int index, SanitizedMermaidConfig cfg, NativeMermaidRenderResult? render = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"Mermaid Block #{index}");
        if (render is not null)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"Render: ok={render.Success}, type={render.DiagramType}, family={render.Family}, elapsed={render.ElapsedMs:F1}ms, size={render.LogicalWidth}x{render.LogicalHeight}, lenientRepaired={render.WasLenientRepaired}");
            if (!string.IsNullOrWhiteSpace(render.ErrorMessage))
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"Error: {render.ErrorMessage}");
            }

            if (render.WasLenientRepaired && render.RepairResult is not null)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"Repair Notice: {render.RepairResult.FormatNotice()}");
                foreach (var edit in render.RepairResult.Edits)
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"  - Line {edit.LineNumber} [{edit.RuleId}]: {edit.Summary}");
                }
            }
        }
        sb.AppendLine(CultureInfo.InvariantCulture, $"Title: {cfg.Title ?? "(none)"}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Layout: {cfg.Layout}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Look: {cfg.Look}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Allowed ThemeVariables ({cfg.ThemeVariables.Count}):");
        foreach (var kv in cfg.ThemeVariables)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"  - {kv.Key} = {kv.Value}");
        }

        sb.AppendLine(CultureInfo.InvariantCulture, $"Allowed DiagramOptions ({cfg.DiagramOptions.Count}):");
        foreach (var d in cfg.DiagramOptions)
        {
            foreach (var opt in d.Value)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"  - {d.Key}.{opt.Key} = {opt.Value}");
            }
        }

        sb.AppendLine(CultureInfo.InvariantCulture, $"Ignored Entries ({cfg.IgnoredEntries.Count}):");
        foreach (var ign in cfg.IgnoredEntries)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"  - {ign.Path} ({ign.Reason})");
        }

        return sb.ToString();
    }

    private static string BuildSampleDiagnosticsJson(
        RenderCorpusSample sample,
        MarkdownNormalizationStats norm,
        IReadOnlyList<SafeLinkDiagnostic> links,
        int codeBlockCount,
        int mermaidCount)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true, Encoder = FluentCardBuilder.RelaxedWriterOptions.Encoder }))
        {
            w.WriteStartObject();
            w.WriteString("id", sample.Id);
            w.WriteString("category", sample.Category);
            w.WriteBoolean("isCustom", sample.IsCustom);
            w.WriteNumber("sourceLength", sample.Markdown.Length);
            w.WriteNumber("codeBlockCount", codeBlockCount);
            w.WriteNumber("mermaidBlockCount", mermaidCount);

            w.WriteStartObject("normalization");
            w.WriteNumber("mathDelimitersConverted", norm.MathDelimitersConverted);
            w.WriteNumber("inlineMathConverted", norm.InlineMathConverted);
            w.WriteNumber("htmlTagsDowngraded", norm.HtmlTagsDowngraded);
            w.WriteNumber("listLinesNormalized", norm.ListLinesNormalized);
            w.WriteNumber("softBreaksJoined", norm.SoftBreaksJoined);
            w.WriteEndObject();

            w.WriteStartArray("linkDiagnostics");
            foreach (var l in links)
            {
                w.WriteStartObject();
                w.WriteString("originalUrl", l.OriginalUrl);
                w.WriteString("decision", l.Decision.ToString());
                if (l.NormalizedUrl is not null)
                {
                    w.WriteString("normalizedUrl", l.NormalizedUrl);
                }

                if (l.Reason is not null)
                {
                    w.WriteString("reason", l.Reason);
                }

                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static string SanitizeFileName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "sample";
        }

        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(raw.Length);
        for (var i = 0; i < raw.Length; i++)
        {
            var c = raw[i];
            sb.Append(Array.IndexOf(invalid, c) >= 0 || c is ' ' ? '_' : c);
        }

        return sb.ToString();
    }
}
