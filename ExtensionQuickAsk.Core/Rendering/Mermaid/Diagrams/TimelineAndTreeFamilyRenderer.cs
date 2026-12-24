using System.Globalization;
using System.Text.Json;
using ExtensionQuickAsk.Core.Charts;

namespace ExtensionQuickAsk.Core.Rendering.Mermaid;

/// <summary>
/// Parsers and Fluent Direct2D renderers for Family F (timeline, journey, ishikawa/fishbone,
/// treeview, json) and Family G (info) (Spec §5.3).
/// </summary>
public static class TimelineAndTreeFamilyRenderer
{
    public static MermaidDiagramCanvasOutput ParseAndRender(
        MermaidDetectionResult detection,
        MermaidFluentTheme theme,
        float dpiScale = 2.0f)
    {
        return detection.CanonicalType switch
        {
            "timeline" => RenderTimeline(detection.BodyWithoutDirectivesAndAcc, detection.Config.Title, theme, dpiScale),
            "journey" => RenderJourney(detection.BodyWithoutDirectivesAndAcc, detection.Config.Title, theme, dpiScale),
            "ishikawa" => RenderIshikawa(detection.BodyWithoutDirectivesAndAcc, detection.Config.Title, theme, dpiScale),
            "treeview" => RenderTreeView(detection.BodyWithoutDirectivesAndAcc, detection.Config.Title, theme, dpiScale),
            "json" => RenderJsonDiagram(detection.BodyWithoutDirectivesAndAcc, detection.Config.Title, theme, dpiScale),
            "info" => RenderInfoCard(theme, dpiScale),
            _ => throw new MermaidParseException(1, $"Unsupported timeline/tree/info diagram type '{detection.CanonicalType}'."),
        };
    }

    // =========================================================================
    // 1. Timeline
    // =========================================================================

    private sealed record TimelinePeriod(string Section, string Period, List<string> Events);

    private static MermaidDiagramCanvasOutput RenderTimeline(string body, string? defaultTitle, MermaidFluentTheme theme, float dpiScale)
    {
        var title = defaultTitle;
        var currentSection = string.Empty;
        var periods = new List<TimelinePeriod>();

        foreach (var raw in body.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("%%", StringComparison.Ordinal) ||
                line.StartsWith("timeline", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (line.StartsWith("title ", StringComparison.OrdinalIgnoreCase))
            {
                title = line["title ".Length..].Trim();
                continue;
            }

            if (line.StartsWith("section ", StringComparison.OrdinalIgnoreCase))
            {
                currentSection = line["section ".Length..].Trim();
                continue;
            }

            if (line.StartsWith(':') && periods.Count > 0)
            {
                periods[^1].Events.Add(line[1..].Trim());
                continue;
            }

            var parts = line.Split(':', StringSplitOptions.TrimEntries);
            var p = new TimelinePeriod(currentSection, parts[0], []);
            for (var i = 1; i < parts.Length; i++)
            {
                if (parts[i].Length > 0)
                {
                    p.Events.Add(parts[i]);
                }
            }

            periods.Add(p);
        }

        if (periods.Count == 0)
        {
            throw new MermaidParseException(1, "No periods found in timeline diagram.");
        }

        var colW = 166f;
        var colGap = 18f;
        var cardH = 44f;
        var cardGap = 10f;
        var titleH = string.IsNullOrWhiteSpace(title) ? 0f : 34f;
        var maxEvents = Math.Max(1, periods.Max(static p => p.Events.Count));
        var totalW = Math.Max(300f, 44f + (periods.Count * (colW + colGap)));
        var totalH = Math.Max(170f, titleH + 92f + (maxEvents * (cardH + cardGap)) + 26f);

        var (scale, outW, outH) = SequenceAndGridFamilyRenderer.FitCanvasSize(totalW, totalH);
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(outW, outH, dpiScale);
        canvas.Clear(theme.CanvasBackground);
        canvas.Save();
        if (scale < 0.999f)
        {
            canvas.Scale(scale, scale);
        }

        if (!string.IsNullOrWhiteSpace(title))
        {
            canvas.DrawText(title!, totalW * 0.5f, 12f, new ChartFont("Segoe UI", theme.BaseFontSize + 2f, Bold: true), theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Top);
        }

        var spineY = 58f + titleH;
        canvas.DrawLine(new ChartPoint(24f, spineY), new ChartPoint(totalW - 24f, spineY), new ChartStrokeStyle(theme.PrimaryAccent, 2.5f));
        MermaidShapeLibrary.DrawMarker(canvas, MermaidMarkerKind.Arrow, new ChartPoint(totalW - 24f, spineY), new ChartPoint(24f, spineY), theme.PrimaryAccent, theme.CanvasBackground);

        var sections = periods.Select(static p => p.Section).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var boldFont = new ChartFont("Segoe UI", 12f, Bold: true);
        var smallFont = new ChartFont("Segoe UI", 10.5f, Bold: false);

        var eventCount = 0;
        for (var i = 0; i < periods.Count; i++)
        {
            var p = periods[i];
            var secIdx = Math.Max(0, sections.FindIndex(s => string.Equals(s, p.Section, StringComparison.OrdinalIgnoreCase)));
            var col = theme.CategoricalPalette[(string.IsNullOrEmpty(p.Section) ? i : secIdx) % theme.CategoricalPalette.Count];
            var x = 26f + (i * (colW + colGap));

            var headerRect = new ChartRect(x, spineY - 22f, colW, 38f);
            canvas.FillRoundedRect(headerRect, ChartCornerRadius.Uniform(8f), MermaidFluentTheme.Blend(theme.NodeFill, col, 0.25f));
            canvas.StrokeRoundedRect(headerRect, ChartCornerRadius.Uniform(8f), new ChartStrokeStyle(col, 1.5f));
            canvas.DrawText(Truncate(p.Period, 20), headerRect.CenterX, headerRect.CenterY, boldFont, theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Middle);

            if (p.Events.Count > 0)
            {
                canvas.DrawLine(new ChartPoint(headerRect.CenterX, headerRect.Bottom), new ChartPoint(headerRect.CenterX, headerRect.Bottom + 16f), new ChartStrokeStyle(col, 1.3f, [3f, 3f]));
            }

            for (var ei = 0; ei < p.Events.Count; ei++)
            {
                eventCount++;
                var ey = headerRect.Bottom + 16f + (ei * (cardH + cardGap));
                var card = new ChartRect(x, ey, colW, cardH);
                canvas.FillRoundedRect(card, ChartCornerRadius.Uniform(6f), theme.NodeFill);
                canvas.StrokeRoundedRect(card, ChartCornerRadius.Uniform(6f), new ChartStrokeStyle(theme.NodeStroke, 1.1f));
                canvas.DrawText(Truncate(p.Events[ei], 22), card.CenterX, card.CenterY, smallFont, theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Middle);
            }
        }

        canvas.Restore();
        return new MermaidDiagramCanvasOutput(canvas.EncodePng(), outW, outH, periods.Count + eventCount, periods.Count);
    }

    // =========================================================================
    // 2. User Journey
    // =========================================================================

    private sealed record JourneyStep(string Section, string Task, int Score, List<string> Actors);

    private static MermaidDiagramCanvasOutput RenderJourney(string body, string? defaultTitle, MermaidFluentTheme theme, float dpiScale)
    {
        var title = defaultTitle;
        var currentSection = "Journey";
        var steps = new List<JourneyStep>();

        foreach (var raw in body.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("%%", StringComparison.Ordinal) ||
                line.StartsWith("journey", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (line.StartsWith("title ", StringComparison.OrdinalIgnoreCase))
            {
                title = line["title ".Length..].Trim();
                continue;
            }

            if (line.StartsWith("section ", StringComparison.OrdinalIgnoreCase))
            {
                currentSection = line["section ".Length..].Trim();
                continue;
            }

            var parts = line.Split(':', StringSplitOptions.TrimEntries);
            if (parts.Length >= 2 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var score))
            {
                var actors = parts.Length >= 3
                    ? parts[2].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList()
                    : [];
                steps.Add(new JourneyStep(currentSection, parts[0], Math.Clamp(score, 1, 5), actors));
            }
        }

        if (steps.Count == 0)
        {
            throw new MermaidParseException(1, "No tasks found in journey diagram.");
        }

        var stepW = 148f;
        var stepGap = 16f;
        var titleH = string.IsNullOrWhiteSpace(title) ? 0f : 32f;
        var totalW = Math.Max(340f, 52f + (steps.Count * (stepW + stepGap)));
        var totalH = 290f + titleH;

        var (scale, outW, outH) = SequenceAndGridFamilyRenderer.FitCanvasSize(totalW, totalH);
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(outW, outH, dpiScale);
        canvas.Clear(theme.CanvasBackground);
        canvas.Save();
        if (scale < 0.999f)
        {
            canvas.Scale(scale, scale);
        }

        if (!string.IsNullOrWhiteSpace(title))
        {
            canvas.DrawText(title!, totalW * 0.5f, 12f, new ChartFont("Segoe UI", theme.BaseFontSize + 2f, Bold: true), theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Top);
        }

        var actorsAll = steps.SelectMany(static s => s.Actors).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var plotTop = 58f + titleH;
        var plotH = 165f;
        var curvePts = new List<ChartPoint>(steps.Count);

        for (var i = 0; i < steps.Count; i++)
        {
            var st = steps[i];
            var x = 26f + (i * (stepW + stepGap));
            var yFrac = (5 - st.Score) / 4f;
            var cardY = plotTop + (yFrac * (plotH - 54f));
            var card = new ChartRect(x, cardY, stepW, 54f);
            curvePts.Add(new ChartPoint(card.CenterX, card.CenterY));

            var col = st.Score >= 4 ? theme.CategoricalPalette[1] : st.Score == 3 ? theme.CategoricalPalette[2] : theme.ErrorStroke;
            canvas.FillRoundedRect(card, ChartCornerRadius.Uniform(6f), MermaidFluentTheme.Blend(theme.NodeFill, col, 0.16f));
            canvas.StrokeRoundedRect(card, ChartCornerRadius.Uniform(6f), new ChartStrokeStyle(col, 1.4f));
            canvas.DrawText(Truncate(st.Task, 18), card.CenterX, card.Top + 16f, new ChartFont("Segoe UI", 11f, Bold: true), theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Middle);
            canvas.DrawText(string.Create(CultureInfo.InvariantCulture, $"Score {st.Score}/5"), card.CenterX, card.Bottom - 12f, new ChartFont("Segoe UI", 9.5f, Bold: false), theme.TextSecondary, ChartTextAlign.Center, ChartVerticalAlign.Middle);

            // Actor dots along top edge of card
            for (var ai = 0; ai < st.Actors.Count; ai++)
            {
                var actorIdx = actorsAll.FindIndex(a => string.Equals(a, st.Actors[ai], StringComparison.OrdinalIgnoreCase));
                var aCol = theme.CategoricalPalette[actorIdx % theme.CategoricalPalette.Count];
                canvas.DrawCircle(new ChartPoint(card.Left + 12f + (ai * 14f), card.Top), 5f, aCol, new ChartStrokeStyle(theme.CanvasBackground, 1.5f));
            }
        }

        if (curvePts.Count >= 2)
        {
            canvas.DrawPolyline(curvePts, new ChartStrokeStyle(theme.PrimaryAccent, 1.8f, [4f, 3f]), smooth: true);
        }

        // Actor legend at bottom
        var lx = 26f;
        var ly = totalH - 22f;
        for (var ai = 0; ai < actorsAll.Count; ai++)
        {
            var aCol = theme.CategoricalPalette[ai % theme.CategoricalPalette.Count];
            canvas.DrawCircle(new ChartPoint(lx + 6f, ly), 5f, aCol);
            canvas.DrawText(actorsAll[ai], lx + 16f, ly, new ChartFont("Segoe UI", 10.5f, Bold: false), theme.TextSecondary, ChartTextAlign.Left, ChartVerticalAlign.Middle);
            lx += Math.Max(74f, (actorsAll[ai].Length * 7.5f) + 32f);
        }

        canvas.Restore();
        return new MermaidDiagramCanvasOutput(canvas.EncodePng(), outW, outH, steps.Count, Math.Max(0, steps.Count - 1));
    }

    // =========================================================================
    // 3. Ishikawa / Fishbone Diagram
    // =========================================================================

    private sealed class FishboneCategory(string name)
    {
        public string Name { get; } = name;
        public List<string> Causes { get; } = [];
    }

    private static MermaidDiagramCanvasOutput RenderIshikawa(string body, string? title, MermaidFluentTheme theme, float dpiScale)
    {
        var effect = title ?? "Effect";
        var categories = new List<FishboneCategory>();
        var rootIndent = -1;
        var catIndent = -1;

        foreach (var raw in body.Split('\n'))
        {
            var trimmed = raw.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("%%", StringComparison.Ordinal) ||
                trimmed.StartsWith("ishikawa", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("fishbone", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var indent = raw.Length - raw.TrimStart(' ', '\t').Length;
            var clean = trimmed.TrimStart('-', '*').Trim();
            if (rootIndent < 0)
            {
                rootIndent = indent;
                effect = clean;
                continue;
            }

            if (catIndent < 0 || indent <= catIndent)
            {
                catIndent = indent;
                categories.Add(new FishboneCategory(clean));
            }
            else if (categories.Count > 0)
            {
                categories[^1].Causes.Add(clean);
            }
        }

        if (categories.Count == 0)
        {
            categories.Add(new FishboneCategory("Root Cause"));
        }

        var pairCols = Math.Max(1, (categories.Count + 1) / 2);
        var colW = 190f;
        var totalW = Math.Max(460f, 110f + (pairCols * colW) + 160f);
        const float totalH = 380f;
        var (scale, outW, outH) = SequenceAndGridFamilyRenderer.FitCanvasSize(totalW, totalH);

        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(outW, outH, dpiScale);
        canvas.Clear(theme.CanvasBackground);
        canvas.Save();
        if (scale < 0.999f)
        {
            canvas.Scale(scale, scale);
        }

        var spineY = totalH * 0.5f;
        var headRect = new ChartRect(totalW - 150f, spineY - 28f, 130f, 56f);
        canvas.DrawLine(new ChartPoint(28f, spineY), new ChartPoint(headRect.Left, spineY), new ChartStrokeStyle(theme.PrimaryAccent, 2.6f));
        MermaidShapeLibrary.DrawMarker(canvas, MermaidMarkerKind.Arrow, new ChartPoint(headRect.Left, spineY), new ChartPoint(28f, spineY), theme.PrimaryAccent, theme.CanvasBackground);

        canvas.FillRoundedRect(headRect, ChartCornerRadius.Uniform(8f), theme.PrimaryFill);
        canvas.StrokeRoundedRect(headRect, ChartCornerRadius.Uniform(8f), new ChartStrokeStyle(theme.PrimaryStroke, 1.8f));
        canvas.DrawText(Truncate(effect, 16), headRect.CenterX, headRect.CenterY, new ChartFont("Segoe UI", 12.5f, Bold: true), theme.PrimaryText, ChartTextAlign.Center, ChartVerticalAlign.Middle);

        var catFont = new ChartFont("Segoe UI", 11.5f, Bold: true);
        var causeFont = new ChartFont("Segoe UI", 10.5f, Bold: false);
        var nodeCount = 1 + categories.Count;

        for (var i = 0; i < categories.Count; i++)
        {
            var cat = categories[i];
            var isTop = i % 2 == 0;
            var colIdx = i / 2;
            var joinX = 120f + (colIdx * colW) + (isTop ? 0f : 36f);
            var tipX = joinX - 66f;
            var tipY = isTop ? 44f : totalH - 44f;
            var col = theme.CategoricalPalette[i % theme.CategoricalPalette.Count];

            canvas.DrawLine(new ChartPoint(tipX, tipY), new ChartPoint(joinX, spineY), new ChartStrokeStyle(col, 2f));
            var badge = new ChartRect(tipX - 58f, isTop ? tipY - 26f : tipY + 2f, 116f, 24f);
            canvas.FillRoundedRect(badge, ChartCornerRadius.Uniform(5f), MermaidFluentTheme.Blend(theme.NodeFill, col, 0.22f));
            canvas.StrokeRoundedRect(badge, ChartCornerRadius.Uniform(5f), new ChartStrokeStyle(col, 1.3f));
            canvas.DrawText(Truncate(cat.Name, 16), badge.CenterX, badge.CenterY, catFont, theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Middle);

            for (var ci = 0; ci < cat.Causes.Count; ci++)
            {
                nodeCount++;
                var frac = (ci + 1f) / (cat.Causes.Count + 1f);
                var bx = tipX + ((joinX - tipX) * frac);
                var by = tipY + ((spineY - tipY) * frac);
                canvas.DrawLine(new ChartPoint(bx - 16f, by), new ChartPoint(bx, by), new ChartStrokeStyle(theme.EdgeStroke, 1.2f));
                canvas.DrawText(Truncate(cat.Causes[ci], 18), bx - 20f, by, causeFont, theme.TextSecondary, ChartTextAlign.Right, ChartVerticalAlign.Middle);
            }
        }

        canvas.Restore();
        return new MermaidDiagramCanvasOutput(canvas.EncodePng(), outW, outH, nodeCount, categories.Count);
    }

    // =========================================================================
    // 4. TreeView Diagram
    // =========================================================================

    private sealed record TreeRow(string Text, int Depth, bool IsFolder);

    private static MermaidDiagramCanvasOutput RenderTreeView(string body, string? title, MermaidFluentTheme theme, float dpiScale)
    {
        var rawItems = new List<(string Text, int Indent)>();
        foreach (var raw in body.Split('\n'))
        {
            var trimmed = raw.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("%%", StringComparison.Ordinal) ||
                trimmed.StartsWith("treeview", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var indent = raw.Length - raw.TrimStart(' ', '\t').Length;
            var clean = trimmed.TrimStart('-', '*', '+').Trim().Trim('"');
            if (clean.Length > 0)
            {
                rawItems.Add((clean, indent));
            }
        }

        if (rawItems.Count == 0)
        {
            throw new MermaidParseException(1, "No nodes found in treeview diagram.");
        }

        var indentLevels = rawItems.Select(static r => r.Indent).Distinct().OrderBy(static x => x).ToList();
        var rows = new List<TreeRow>(rawItems.Count);
        for (var i = 0; i < rawItems.Count; i++)
        {
            var depth = indentLevels.IndexOf(rawItems[i].Indent);
            var hasChild = i + 1 < rawItems.Count && indentLevels.IndexOf(rawItems[i + 1].Indent) > depth;
            rows.Add(new TreeRow(rawItems[i].Text, depth, hasChild || rawItems[i].Text.EndsWith('/')));
        }

        var rowH = 30f;
        var indentW = 24f;
        var titleH = string.IsNullOrWhiteSpace(title) ? 0f : 30f;
        var maxLineW = rows.Max(r => (r.Depth * indentW) + (r.Text.Length * 7.8f) + 74f);
        var totalW = Math.Clamp(maxLineW + 32f, 280f, 920f);
        var totalH = Math.Max(100f, titleH + (rows.Count * rowH) + 32f);

        var (scale, outW, outH) = SequenceAndGridFamilyRenderer.FitCanvasSize(totalW, totalH);
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(outW, outH, dpiScale);
        canvas.Clear(theme.CanvasBackground);
        canvas.Save();
        if (scale < 0.999f)
        {
            canvas.Scale(scale, scale);
        }

        if (!string.IsNullOrWhiteSpace(title))
        {
            canvas.DrawText(title!, 20f, 12f, new ChartFont("Segoe UI", theme.BaseFontSize + 2f, Bold: true), theme.TextPrimary, ChartTextAlign.Left, ChartVerticalAlign.Top);
        }

        var monoFont = new ChartFont("Cascadia Mono", 11.5f, Bold: false);
        var guideStroke = new ChartStrokeStyle(theme.SubgraphStroke, 1.2f);
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var y = 18f + titleH + (i * rowH) + (rowH * 0.5f);
            var x = 22f + (r.Depth * indentW);

            if (r.Depth > 0)
            {
                var parentX = 22f + ((r.Depth - 1) * indentW) + 8f;
                canvas.DrawLine(new ChartPoint(parentX, y - (rowH * 0.5f)), new ChartPoint(parentX, y), guideStroke);
                canvas.DrawLine(new ChartPoint(parentX, y), new ChartPoint(x - 4f, y), guideStroke);
            }

            var badgeColor = r.IsFolder ? theme.PrimaryAccent : theme.CategoricalPalette[1];
            canvas.FillRoundedRect(new ChartRect(x, y - 6f, 12f, 12f), ChartCornerRadius.Uniform(r.IsFolder ? 3f : 6f), badgeColor);
            canvas.DrawText(r.Text, x + 20f, y, monoFont, theme.TextPrimary, ChartTextAlign.Left, ChartVerticalAlign.Middle);
        }

        canvas.Restore();
        return new MermaidDiagramCanvasOutput(canvas.EncodePng(), outW, outH, rows.Count, Math.Max(0, rows.Count - 1));
    }

    // =========================================================================
    // 5. JSON Structure Diagram
    // =========================================================================

    private static MermaidDiagramCanvasOutput RenderJsonDiagram(string body, string? title, MermaidFluentTheme theme, float dpiScale)
    {
        var lines = body.Split('\n');
        var startIdx = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            var t = lines[i].Trim();
            if (t.StartsWith("json", StringComparison.OrdinalIgnoreCase))
            {
                startIdx = i + 1;
                break;
            }
        }

        var jsonText = string.Join('\n', lines.Skip(startIdx)).Trim();
        if (string.IsNullOrWhiteSpace(jsonText))
        {
            throw new MermaidParseException(1, "Empty JSON diagram body.");
        }

        using var doc = JsonDocument.Parse(jsonText);
        var nodes = new List<HierarchicalNode>();
        var edges = new List<HierarchicalEdge>();
        var seq = 0;

        string Visit(JsonElement el, string label)
        {
            var id = string.Create(CultureInfo.InvariantCulture, $"j{++seq}");
            if (el.ValueKind == JsonValueKind.Object)
            {
                var primitives = new List<string>();
                var childObjects = new List<(string Key, JsonElement Val)>();
                foreach (var prop in el.EnumerateObject())
                {
                    if (prop.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                    {
                        childObjects.Add((prop.Name, prop.Value));
                    }
                    else
                    {
                        primitives.Add($"{prop.Name}: {prop.Value}");
                    }
                }

                nodes.Add(new HierarchicalNode(
                    id,
                    label,
                    MermaidNodeShape.Rect,
                    Sections: primitives.Count > 0 ? [string.Join('\n', primitives)] : null));

                foreach (var (k, v) in childObjects)
                {
                    var childId = Visit(v, k);
                    edges.Add(new HierarchicalEdge(id, childId, k));
                }
            }
            else if (el.ValueKind == JsonValueKind.Array)
            {
                var items = el.EnumerateArray().ToList();
                var scalarItems = items.All(static x => x.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array));
                if (scalarItems)
                {
                    nodes.Add(new HierarchicalNode(
                        id,
                        $"{label} [{items.Count}]",
                        MermaidNodeShape.Rounded,
                        Sections: items.Count > 0 ? [string.Join(", ", items.Select(static x => x.ToString()))] : null));
                }
                else
                {
                    nodes.Add(new HierarchicalNode(id, $"{label} [{items.Count}]", MermaidNodeShape.Rounded));
                    for (var i = 0; i < Math.Min(items.Count, 12); i++)
                    {
                        var cid = Visit(items[i], string.Create(CultureInfo.InvariantCulture, $"[{i}]"));
                        edges.Add(new HierarchicalEdge(id, cid));
                    }
                }
            }
            else
            {
                nodes.Add(new HierarchicalNode(id, $"{label}: {el}", MermaidNodeShape.Rounded));
            }

            return id;
        }

        Visit(doc.RootElement, title ?? "root");
        var model = new HierarchicalDiagramModel(
            "json",
            GraphDirection.LeftRight,
            nodes,
            edges,
            [],
            new Dictionary<string, MermaidNodeStyle>(),
            Title: title,
            UseOrthogonalRouting: true);
        return HierarchicalFamilyRenderer.Render(model, theme, SanitizedMermaidConfig.Empty, dpiScale);
    }

    // =========================================================================
    // 6. Info Card (Family G)
    // =========================================================================

    private static MermaidDiagramCanvasOutput RenderInfoCard(MermaidFluentTheme theme, float dpiScale)
    {
        const int w = 440;
        const int h = 156;
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(w, h, dpiScale);
        canvas.Clear(theme.CanvasBackground);

        var card = new ChartRect(14f, 14f, w - 28f, h - 28f);
        canvas.FillRoundedRect(card, ChartCornerRadius.Uniform(8f), theme.SurfaceFill);
        canvas.StrokeRoundedRect(card, ChartCornerRadius.Uniform(8f), new ChartStrokeStyle(theme.PrimaryAccent, 1.5f));
        canvas.FillRoundedRect(new ChartRect(card.Left, card.Top, 5f, card.Height), ChartCornerRadius.Uniform(2f), theme.PrimaryAccent);

        canvas.DrawText("ExtensionQuickAsk Native Mermaid Engine", card.Left + 20f, card.Top + 18f, new ChartFont("Segoe UI", 14f, Bold: true), theme.TextPrimary, ChartTextAlign.Left, ChartVerticalAlign.Top);
        canvas.DrawText(
            string.Create(CultureInfo.InvariantCulture, $"Baseline: Mermaid {MermaidBaselineCatalog.LockedMermaidVersion} ({MermaidBaselineCatalog.AllOfficialPlugins.Count} diagram types)"),
            card.Left + 20f,
            card.Top + 48f,
            new ChartFont("Segoe UI", 12f, Bold: false),
            theme.TextSecondary,
            ChartTextAlign.Left,
            ChartVerticalAlign.Top);
        canvas.DrawText("Backend: Direct2D + DirectWrite + WIC (Zero WebView)", card.Left + 20f, card.Top + 74f, new ChartFont("Segoe UI", 12f, Bold: false), theme.TextSecondary, ChartTextAlign.Left, ChartVerticalAlign.Top);
        canvas.DrawText("Theme: Command Palette Fluent 2", card.Left + 20f, card.Top + 100f, new ChartFont("Segoe UI", 11.5f, Bold: false), theme.PrimaryAccent, ChartTextAlign.Left, ChartVerticalAlign.Top);

        return new MermaidDiagramCanvasOutput(canvas.EncodePng(), w, h, 1, 0);
    }

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : $"{s[..Math.Max(1, max - 1)]}...";
}
