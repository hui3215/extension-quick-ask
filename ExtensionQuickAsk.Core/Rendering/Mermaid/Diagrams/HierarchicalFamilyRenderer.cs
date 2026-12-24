using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ExtensionQuickAsk.Core.Charts;

namespace ExtensionQuickAsk.Core.Rendering.Mermaid;

public sealed record MermaidNodeStyle(
    ChartColor? Fill = null,
    ChartColor? Stroke = null,
    ChartColor? Color = null,
    float? StrokeWidth = null,
    float[]? DashPattern = null);

public sealed record HierarchicalNode(
    string Id,
    string Label,
    MermaidNodeShape Shape = MermaidNodeShape.Rounded,
    string? SubgraphId = null,
    string? ClassName = null,
    MermaidNodeStyle? InlineStyle = null,
    IReadOnlyList<string>? Sections = null,
    string? Stereotype = null);

public sealed record HierarchicalEdge(
    string SourceId,
    string TargetId,
    string? Label = null,
    EdgeLineStyle LineStyle = EdgeLineStyle.Solid,
    MermaidMarkerKind StartMarker = MermaidMarkerKind.None,
    MermaidMarkerKind EndMarker = MermaidMarkerKind.Arrow,
    string? SourceCardinality = null,
    string? TargetCardinality = null,
    MermaidNodeStyle? InlineStyle = null);

public sealed record HierarchicalSubgraph(
    string Id,
    string Title,
    string? ParentId = null);

public sealed record HierarchicalDiagramModel(
    string DiagramType,
    GraphDirection Direction,
    IReadOnlyList<HierarchicalNode> Nodes,
    IReadOnlyList<HierarchicalEdge> Edges,
    IReadOnlyList<HierarchicalSubgraph> Subgraphs,
    IReadOnlyDictionary<string, MermaidNodeStyle> ClassDefs,
    string? Title = null,
    bool UseOrthogonalRouting = false);

/// <summary>
/// Parsers and unified Fluent Direct2D renderer for Family A (Hierarchical dagre: flowchart,
/// classDiagram, stateDiagram, erDiagram, requirementDiagram, usecase, agentflow) and
/// Family B (Clean-Room ELK Layered: flowchart-elk &amp; layout: elk) (Spec §5.3).
/// </summary>
public static partial class HierarchicalFamilyRenderer
{
    public const int MaxNodes = 500;
    public const int MaxEdges = 500;

    public static HierarchicalDiagramModel Parse(MermaidDetectionResult detection)
    {
        var useElk = detection.Family == MermaidDiagramFamily.ElkLayered ||
                     string.Equals(detection.Config.Layout, "elk", StringComparison.OrdinalIgnoreCase);

        var model = detection.CanonicalType switch
        {
            "flowchart" or "flowchart-elk" => ParseFlowchart(detection.BodyWithoutDirectivesAndAcc, detection.Config.Title, useElk),
            "classDiagram" => ParseClassDiagram(detection.BodyWithoutDirectivesAndAcc, detection.Config.Title, useElk),
            "stateDiagram" => ParseStateDiagram(detection.BodyWithoutDirectivesAndAcc, detection.Config.Title, useElk),
            "erDiagram" => ParseErDiagram(detection.BodyWithoutDirectivesAndAcc, detection.Config.Title, useElk),
            "requirementDiagram" => ParseRequirementDiagram(detection.BodyWithoutDirectivesAndAcc, detection.Config.Title, useElk),
            "usecase" => ParseUseCaseDiagram(detection.BodyWithoutDirectivesAndAcc, detection.Config.Title, useElk),
            "agentflow" => ParseAgentFlowDiagram(detection.BodyWithoutDirectivesAndAcc, detection.Config.Title, useElk),
            _ => throw new MermaidParseException(1, $"Unsupported hierarchical diagram type '{detection.CanonicalType}'."),
        };

        if (model.Nodes.Count == 0)
        {
            throw new MermaidParseException(1, $"No nodes found in {detection.CanonicalType} diagram.");
        }

        return model;
    }

    public static MermaidDiagramCanvasOutput Render(
        HierarchicalDiagramModel model,
        MermaidFluentTheme theme,
        SanitizedMermaidConfig config,
        float dpiScale = 2.0f)
    {
        var baseFont = new ChartFont("Segoe UI", theme.BaseFontSize, Bold: false);
        var boldFont = new ChartFont("Segoe UI", theme.BaseFontSize, Bold: true);
        var smallFont = new ChartFont("Segoe UI", Math.Max(10f, theme.BaseFontSize - 1.5f), Bold: false);
        var titleFont = new ChartFont("Segoe UI", theme.BaseFontSize + 2.5f, Bold: true);

        var wrappingWidth = MermaidLabelRenderer.DefaultWrappingWidth;
        var nodeSpacing = 44f;
        var rankSpacing = 54f;
        if (config.DiagramOptions.TryGetValue("flowchart", out var fcOpts))
        {
            if (fcOpts.TryGetValue("wrappingWidth", out var ww) && ww is double wwd)
            {
                wrappingWidth = (float)wwd;
            }

            if (fcOpts.TryGetValue("nodeSpacing", out var ns) && ns is double nsd)
            {
                nodeSpacing = (float)nsd;
            }

            if (fcOpts.TryGetValue("rankSpacing", out var rs) && rs is double rsd)
            {
                rankSpacing = (float)rsd;
            }
        }

        // Measure all nodes and edge labels using DirectWrite
        var preparedLabels = new Dictionary<string, PreparedMermaidLabel>(model.Nodes.Count, StringComparer.Ordinal);
        var layoutNodes = new List<LayoutNodeInput>(model.Nodes.Count);
        var layoutEdges = new List<LayoutEdgeInput>(model.Edges.Count);
        var edgeLabels = new Dictionary<int, PreparedMermaidLabel>();

        using (var measure = DiagramCanvasFactory.CreateDiagramCanvas(600, 120, 1.0f))
        {
            foreach (var node in model.Nodes.Take(MaxNodes))
            {
                var lbl = MermaidLabelRenderer.Prepare(measure, node.Label, node.Sections is { Count: > 0 } ? boldFont : baseFont, wrappingWidth);
                preparedLabels[node.Id] = lbl;
                var (nw, nh) = MeasureNodeBox(measure, node, lbl, smallFont, wrappingWidth);
                layoutNodes.Add(new LayoutNodeInput(node.Id, nw, nh, node.SubgraphId));
            }

            var edgeLimit = Math.Min(model.Edges.Count, MaxEdges);
            for (var i = 0; i < edgeLimit; i++)
            {
                var edge = model.Edges[i];
                var lw = 0f;
                var lh = 0f;
                if (!string.IsNullOrWhiteSpace(edge.Label))
                {
                    var el = MermaidLabelRenderer.Prepare(measure, edge.Label, smallFont, 160f);
                    edgeLabels[i] = el;
                    lw = el.Width + 12f;
                    lh = el.Height + 6f;
                }

                layoutEdges.Add(new LayoutEdgeInput(i, edge.SourceId, edge.TargetId, lw, lh));
            }
        }

        var layoutSubgraphs = model.Subgraphs
            .Select(static s => new LayoutSubgraphInput(s.Id, s.Title, s.ParentId))
            .ToList();

        var layout = DagreLayoutEngine.Compute(
            layoutNodes,
            layoutEdges,
            layoutSubgraphs,
            new LayoutOptions(
                Direction: model.Direction,
                NodeSpacing: nodeSpacing,
                RankSpacing: rankSpacing,
                Margin: 24f,
                UseOrthogonalRouting: model.UseOrthogonalRouting));

        var titleOffsetY = string.IsNullOrWhiteSpace(model.Title) ? 0f : 32f;
        var rawW = Math.Max(200f, layout.TotalWidth);
        var rawH = Math.Max(110f, layout.TotalHeight + titleOffsetY);

        var scale = 1.0f;
        if (rawW > 1600f)
        {
            scale = Math.Min(scale, 1600f / rawW);
        }

        if (rawH > 1400f)
        {
            scale = Math.Min(scale, 1400f / rawH);
        }

        var outW = Math.Max(160, (int)Math.Ceiling(rawW * scale));
        var outH = Math.Max(100, (int)Math.Ceiling(rawH * scale));

        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(outW, outH, dpiScale);
        canvas.Clear(theme.CanvasBackground);

        canvas.Save();
        if (scale < 0.999f)
        {
            canvas.Scale(scale, scale);
        }

        if (!string.IsNullOrWhiteSpace(model.Title))
        {
            canvas.DrawText(model.Title!, rawW * 0.5f, 12f, titleFont, theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Top);
            canvas.Translate(0f, titleOffsetY);
        }

        // 1. Draw compound subgraphs (outer-to-inner)
        foreach (var sg in layout.Subgraphs)
        {
            canvas.FillRoundedRect(sg.Bounds, ChartCornerRadius.Uniform(theme.GroupCornerRadius), theme.SubgraphFill);
            canvas.StrokeRoundedRect(sg.Bounds, ChartCornerRadius.Uniform(theme.GroupCornerRadius), new ChartStrokeStyle(theme.SubgraphStroke, 1.2f, [5f, 4f]));
            if (!string.IsNullOrWhiteSpace(sg.Title))
            {
                canvas.DrawText(sg.Title, sg.Bounds.Left + 12f, sg.Bounds.Top + 7f, boldFont, theme.TextSecondary, ChartTextAlign.Left, ChartVerticalAlign.Top);
            }
        }

        // 2. Draw edges + markers + edge labels
        var nodeLookup = model.Nodes.Take(MaxNodes).ToDictionary(static n => n.Id, StringComparer.Ordinal);
        for (var i = 0; i < layout.Edges.Count; i++)
        {
            var pe = layout.Edges[i];
            var edgeModel = model.Edges[pe.Index];
            if (edgeModel.LineStyle == EdgeLineStyle.Invisible || pe.Points.Count < 2)
            {
                continue;
            }

            var edgePts = pe.Points.ToList();
            if (nodeLookup.TryGetValue(edgeModel.SourceId, out var srcModel) &&
                srcModel.Shape == MermaidNodeShape.Diamond &&
                layout.Nodes.TryGetValue(edgeModel.SourceId, out var srcPn))
            {
                edgePts[0] = ClipToDiamondPerimeter(srcPn.Bounds, edgePts[1]);
            }

            if (nodeLookup.TryGetValue(edgeModel.TargetId, out var tgtModel) &&
                tgtModel.Shape == MermaidNodeShape.Diamond &&
                layout.Nodes.TryGetValue(edgeModel.TargetId, out var tgtPn))
            {
                edgePts[^1] = ClipToDiamondPerimeter(tgtPn.Bounds, edgePts[^2]);
            }

            var edgeColor = edgeModel.InlineStyle?.Stroke ?? theme.EdgeStroke;
            var edgeWidth = edgeModel.InlineStyle?.StrokeWidth ?? (edgeModel.LineStyle == EdgeLineStyle.Thick ? 2.6f : 1.5f);
            var dash = edgeModel.LineStyle == EdgeLineStyle.Dotted ? new[] { 4f, 4f } : edgeModel.InlineStyle?.DashPattern;
            var strokeStyle = new DiagramStrokeStyle(edgeColor, edgeWidth, dash);

            if (model.UseOrthogonalRouting)
            {
                MermaidShapeLibrary.DrawRoundedOrthogonalPolyline(canvas, edgePts, strokeStyle, cornerRadius: 7f);
            }
            else
            {
                canvas.DrawPolyline(edgePts, new ChartStrokeStyle(edgeColor, edgeWidth, dash, RoundCaps: true), smooth: edgePts.Count >= 3);
            }

            if (edgeModel.EndMarker != MermaidMarkerKind.None)
            {
                MermaidShapeLibrary.DrawMarker(canvas, edgeModel.EndMarker, edgePts[^1], edgePts[^2], edgeColor, theme.CanvasBackground);
            }

            if (edgeModel.StartMarker != MermaidMarkerKind.None)
            {
                MermaidShapeLibrary.DrawMarker(canvas, edgeModel.StartMarker, edgePts[0], edgePts[1], edgeColor, theme.CanvasBackground);
            }

            if (pe.LabelCenter is ChartPoint lc && edgeLabels.TryGetValue(pe.Index, out var el))
            {
                var lw = el.Width + 10f;
                var lh = el.Height + 6f;
                var lr = new ChartRect(lc.X - (lw * 0.5f), lc.Y - (lh * 0.5f), lw, lh);
                canvas.FillRoundedRect(lr, ChartCornerRadius.Uniform(4f), theme.EdgeLabelFill);
                canvas.StrokeRoundedRect(lr, ChartCornerRadius.Uniform(4f), new ChartStrokeStyle(theme.NodeStroke.WithOpacity(0.5f), 0.8f));
                MermaidLabelRenderer.Draw(canvas, el, lr, smallFont, theme.TextPrimary);
            }
        }

        // 3. Draw nodes
        foreach (var node in model.Nodes.Take(MaxNodes))
        {
            if (!layout.Nodes.TryGetValue(node.Id, out var pn))
            {
                continue;
            }

            var resolvedStyle = ResolveNodeStyle(node, model.ClassDefs, theme);
            var fill = resolvedStyle.Fill ?? theme.NodeFill;
            var strokeColor = resolvedStyle.Stroke ?? theme.NodeStroke;
            var textColor = resolvedStyle.Color ?? theme.TextPrimary;
            var strokeWidth = resolvedStyle.StrokeWidth ?? 1.4f;
            var stroke = new DiagramStrokeStyle(strokeColor, strokeWidth, resolvedStyle.DashPattern);

            if (node.Sections is { Count: > 0 })
            {
                DrawCompartmentBox(canvas, node, pn.Bounds, fill, stroke, textColor, theme, boldFont, smallFont);
            }
            else if (node.Shape == MermaidNodeShape.Actor)
            {
                var actorRect = new ChartRect(pn.Bounds.Left, pn.Bounds.Top, pn.Bounds.Width, Math.Max(34f, pn.Bounds.Height - 20f));
                MermaidShapeLibrary.DrawNodeShape(canvas, MermaidNodeShape.Actor, actorRect, fill, stroke, theme.NodeCornerRadius);
                var labelRect = new ChartRect(pn.Bounds.Left, pn.Bounds.Bottom - 20f, pn.Bounds.Width, 20f);
                MermaidLabelRenderer.Draw(canvas, preparedLabels[node.Id], labelRect, smallFont, textColor);
            }
            else
            {
                MermaidShapeLibrary.DrawNodeShape(canvas, node.Shape, pn.Bounds, fill, stroke, theme.NodeCornerRadius);
                if (node.Shape is not (MermaidNodeShape.StartDot or MermaidNodeShape.EndBullseye or MermaidNodeShape.ForkBar))
                {
                    var insetX = node.Shape is MermaidNodeShape.Diamond or MermaidNodeShape.Hexagon ? 14f : 8f;
                    var textRect = new ChartRect(pn.Bounds.Left + insetX, pn.Bounds.Top + 4f, Math.Max(16f, pn.Bounds.Width - (insetX * 2f)), Math.Max(16f, pn.Bounds.Height - 8f));
                    MermaidLabelRenderer.Draw(canvas, preparedLabels[node.Id], textRect, baseFont, textColor);
                }
            }
        }

        canvas.Restore();

        return new MermaidDiagramCanvasOutput(
            canvas.EncodePng(),
            outW,
            outH,
            model.Nodes.Count,
            model.Edges.Count,
            layout.CrossingCount);
    }

    private static ChartPoint ClipToDiamondPerimeter(ChartRect rect, ChartPoint target)
    {
        var cx = rect.CenterX;
        var cy = rect.CenterY;
        var dx = target.X - cx;
        var dy = target.Y - cy;
        var hw = Math.Max(1f, rect.Width * 0.5f);
        var hh = Math.Max(1f, rect.Height * 0.5f);
        var norm = (Math.Abs(dx) / hw) + (Math.Abs(dy) / hh);
        if (norm < 0.001f)
        {
            return new ChartPoint(cx, cy);
        }

        var t = Math.Min(1f, 1f / norm);
        return new ChartPoint(cx + (dx * t), cy + (dy * t));
    }

    private static (float Width, float Height) MeasureNodeBox(
        IDiagramCanvas measure,
        HierarchicalNode node,
        PreparedMermaidLabel label,
        ChartFont smallFont,
        float wrappingWidth)
    {
        if (node.Shape is MermaidNodeShape.StartDot or MermaidNodeShape.EndBullseye)
        {
            return (26f, 26f);
        }

        if (node.Shape == MermaidNodeShape.ForkBar)
        {
            return (96f, 10f);
        }

        if (node.Shape == MermaidNodeShape.Actor)
        {
            return (Math.Max(68f, label.Width + 16f), 74f);
        }

        if (node.Sections is { Count: > 0 })
        {
            var maxW = Math.Max(130f, label.Width + 28f);
            var h = 28f + (string.IsNullOrWhiteSpace(node.Stereotype) ? 0f : 16f);
            foreach (var sec in node.Sections)
            {
                if (string.IsNullOrWhiteSpace(sec))
                {
                    continue;
                }

                h += 8f;
                foreach (var row in sec.Split('\n'))
                {
                    var sz = measure.MeasureText(row.Trim(), smallFont);
                    maxW = Math.Max(maxW, Math.Min(wrappingWidth + 60f, sz.Width + 24f));
                    h += Math.Max(16f, sz.Height + 3f);
                }
            }

            return (maxW, Math.Max(46f, h + 8f));
        }

        var padX = node.Shape switch
        {
            MermaidNodeShape.Diamond => 38f,
            MermaidNodeShape.Hexagon or MermaidNodeShape.Parallelogram or MermaidNodeShape.ParallelogramAlt => 34f,
            MermaidNodeShape.Circle or MermaidNodeShape.DoubleCircle => 26f,
            _ => 26f,
        };
        var padY = node.Shape switch
        {
            MermaidNodeShape.Diamond => 28f,
            MermaidNodeShape.Cylinder => 26f,
            _ => 18f,
        };

        var w = Math.Max(64f, label.Width + padX);
        var height = Math.Max(36f, label.Height + padY);
        if (node.Shape is MermaidNodeShape.Circle or MermaidNodeShape.DoubleCircle)
        {
            var d = Math.Max(w, height);
            return (d, d);
        }

        return (w, height);
    }

    private static void DrawCompartmentBox(
        IDiagramCanvas canvas,
        HierarchicalNode node,
        ChartRect bounds,
        ChartColor fill,
        DiagramStrokeStyle stroke,
        ChartColor textColor,
        MermaidFluentTheme theme,
        ChartFont boldFont,
        ChartFont smallFont)
    {
        canvas.FillRoundedRect(bounds, ChartCornerRadius.Uniform(6f), fill);
        var headerH = 26f + (string.IsNullOrWhiteSpace(node.Stereotype) ? 0f : 15f);
        var headerRect = new ChartRect(bounds.Left, bounds.Top, bounds.Width, headerH);
        canvas.FillRoundedRect(headerRect, ChartCornerRadius.TopOnly(6f), theme.PrimaryFill);
        canvas.StrokeRoundedRect(bounds, ChartCornerRadius.Uniform(6f), new ChartStrokeStyle(stroke.Color, stroke.Width));

        var y = bounds.Top + 5f;
        if (!string.IsNullOrWhiteSpace(node.Stereotype))
        {
            canvas.DrawText($"«{node.Stereotype}»", bounds.CenterX, y, smallFont, theme.TextSecondary, ChartTextAlign.Center, ChartVerticalAlign.Top);
            y += 15f;
        }

        canvas.DrawText(node.Label, bounds.CenterX, y, boldFont, textColor, ChartTextAlign.Center, ChartVerticalAlign.Top);
        y = bounds.Top + headerH;

        foreach (var sec in node.Sections!)
        {
            if (string.IsNullOrWhiteSpace(sec))
            {
                continue;
            }

            canvas.DrawLine(new ChartPoint(bounds.Left, y), new ChartPoint(bounds.Right, y), new ChartStrokeStyle(stroke.Color.WithOpacity(0.6f), 1f));
            y += 5f;
            foreach (var row in sec.Split('\n'))
            {
                var trimmed = row.Trim();
                if (trimmed.Length == 0)
                {
                    continue;
                }

                canvas.DrawText(trimmed, bounds.Left + 10f, y, smallFont, textColor, ChartTextAlign.Left, ChartVerticalAlign.Top);
                y += 17f;
            }
        }
    }

    private static MermaidNodeStyle ResolveNodeStyle(
        HierarchicalNode node,
        IReadOnlyDictionary<string, MermaidNodeStyle> classDefs,
        MermaidFluentTheme theme)
    {
        MermaidNodeStyle? cls = null;
        if (!string.IsNullOrWhiteSpace(node.ClassName) && classDefs.TryGetValue(node.ClassName, out var found))
        {
            cls = found;
        }

        var fill = node.InlineStyle?.Fill ?? cls?.Fill ?? theme.NodeFill;
        var stroke = node.InlineStyle?.Stroke ?? cls?.Stroke ?? theme.NodeStroke;
        var color = node.InlineStyle?.Color ?? cls?.Color ?? theme.TextPrimary;
        var width = node.InlineStyle?.StrokeWidth ?? cls?.StrokeWidth;
        var dash = node.InlineStyle?.DashPattern ?? cls?.DashPattern;
        return new MermaidNodeStyle(fill, stroke, color, width, dash);
    }

    // ==================== PARSERS ====================

    private static HierarchicalDiagramModel ParseFlowchart(string body, string? title, bool useElk)
    {
        var lines = body.Split('\n');
        var direction = GraphDirection.TopBottom;
        var nodes = new Dictionary<string, HierarchicalNode>(StringComparer.Ordinal);
        var nodeOrder = new List<string>();
        var edges = new List<HierarchicalEdge>();
        var subgraphs = new List<HierarchicalSubgraph>();
        var sgStack = new Stack<string>();
        var classDefs = new Dictionary<string, MermaidNodeStyle>(StringComparer.Ordinal);
        var classAssignments = new Dictionary<string, string>(StringComparer.Ordinal);
        var styleAssignments = new Dictionary<string, MermaidNodeStyle>(StringComparer.Ordinal);
        var headerSeen = false;
        var autoSgIdx = 0;

        HierarchicalNode EnsureNode(string id, string? label = null, MermaidNodeShape? shape = null, string? cls = null)
        {
            var currentSg = sgStack.Count > 0 ? sgStack.Peek() : null;
            if (!nodes.TryGetValue(id, out var existing))
            {
                var created = new HierarchicalNode(
                    id,
                    label ?? id,
                    shape ?? MermaidNodeShape.Rounded,
                    currentSg,
                    cls);
                nodes[id] = created;
                nodeOrder.Add(id);
                return created;
            }

            var updated = existing with
            {
                Label = !string.IsNullOrEmpty(label) ? label : existing.Label,
                Shape = shape ?? existing.Shape,
                SubgraphId = existing.SubgraphId ?? currentSg,
                ClassName = cls ?? existing.ClassName,
            };
            nodes[id] = updated;
            return updated;
        }

        for (var i = 0; i < lines.Length; i++)
        {
            var rawLine = lines[i].Trim();
            if (rawLine.Length == 0 || rawLine.StartsWith("%%", StringComparison.Ordinal))
            {
                continue;
            }

            // Support semicolon-separated statements on a single line outside quotes
            foreach (var stmt in SplitStatementsOutsideQuotes(rawLine))
            {
                var line = stmt.Trim();
                if (line.Length == 0)
                {
                    continue;
                }

                if (!headerSeen)
                {
                    headerSeen = true;
                    direction = ParseDirection(line, GraphDirection.TopBottom);
                    continue;
                }

                if (line.StartsWith("direction ", StringComparison.OrdinalIgnoreCase))
                {
                    if (sgStack.Count == 0)
                    {
                        direction = ParseDirection(line, direction);
                    }

                    continue;
                }

                if (line.StartsWith("subgraph", StringComparison.OrdinalIgnoreCase) &&
                    (line.Length == 8 || char.IsWhiteSpace(line[8])))
                {
                    var rest = line.Length > 8 ? line[8..].Trim() : string.Empty;
                    string sgId;
                    string sgTitle;
                    var bracketMatch = SubgraphBracketRegex().Match(rest);
                    if (bracketMatch.Success)
                    {
                        sgId = bracketMatch.Groups[1].Value.Trim();
                        sgTitle = Unquote(bracketMatch.Groups[2].Value.Trim());
                    }
                    else if (!string.IsNullOrEmpty(rest))
                    {
                        sgTitle = Unquote(rest);
                        sgId = $"sg_{++autoSgIdx}";
                    }
                    else
                    {
                        sgId = $"sg_{++autoSgIdx}";
                        sgTitle = sgId;
                    }

                    var parent = sgStack.Count > 0 ? sgStack.Peek() : null;
                    subgraphs.Add(new HierarchicalSubgraph(sgId, sgTitle, parent));
                    sgStack.Push(sgId);
                    continue;
                }

                if (string.Equals(line, "end", StringComparison.OrdinalIgnoreCase))
                {
                    if (sgStack.Count > 0)
                    {
                        sgStack.Pop();
                    }

                    continue;
                }

                if (line.StartsWith("classDef ", StringComparison.OrdinalIgnoreCase))
                {
                    var rest = line["classDef ".Length..].Trim();
                    var sp = rest.IndexOf(' ');
                    if (sp > 0)
                    {
                        var clsName = rest[..sp].Trim();
                        var css = rest[(sp + 1)..].Trim();
                        classDefs[clsName] = ParseInlineCss(css);
                    }

                    continue;
                }

                if (line.StartsWith("class ", StringComparison.OrdinalIgnoreCase))
                {
                    var rest = line["class ".Length..].Trim();
                    var lastSpace = rest.LastIndexOf(' ');
                    if (lastSpace > 0)
                    {
                        var nodeIds = rest[..lastSpace].Split(',');
                        var clsName = rest[(lastSpace + 1)..].Trim();
                        foreach (var nid in nodeIds)
                        {
                            var clean = nid.Trim();
                            if (clean.Length > 0)
                            {
                                classAssignments[clean] = clsName;
                            }
                        }
                    }

                    continue;
                }

                if (line.StartsWith("style ", StringComparison.OrdinalIgnoreCase))
                {
                    var rest = line["style ".Length..].Trim();
                    var sp = rest.IndexOf(' ');
                    if (sp > 0)
                    {
                        var nid = rest[..sp].Trim();
                        styleAssignments[nid] = ParseInlineCss(rest[(sp + 1)..].Trim());
                    }

                    continue;
                }

                if (line.StartsWith("linkStyle ", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("click ", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // Parse node & edge chains: A[Start] -->|ok| B{Check} & C((End))
                ParseFlowchartChain(line, EnsureNode, edges, lineNumber: i + 1);
            }
        }

        var finalNodes = new List<HierarchicalNode>(nodeOrder.Count);
        foreach (var id in nodeOrder)
        {
            var n = nodes[id];
            if (classAssignments.TryGetValue(id, out var cls))
            {
                n = n with { ClassName = cls };
            }

            if (styleAssignments.TryGetValue(id, out var st))
            {
                n = n with { InlineStyle = st };
            }

            finalNodes.Add(n);
        }

        return new HierarchicalDiagramModel(
            useElk ? "flowchart-elk" : "flowchart",
            direction,
            finalNodes,
            edges,
            subgraphs,
            classDefs,
            Title: title,
            UseOrthogonalRouting: useElk);
    }

    private static void ParseFlowchartChain(
        string line,
        Func<string, string?, MermaidNodeShape?, string?, HierarchicalNode> ensureNode,
        List<HierarchicalEdge> edges,
        int lineNumber)
    {
        var tokens = SplitFlowchartEdges(line);
        if (tokens.Groups.Count == 0)
        {
            return;
        }

        var resolvedGroups = new List<List<string>>(tokens.Groups.Count);
        foreach (var groupRaw in tokens.Groups)
        {
            var ids = new List<string>();
            foreach (var part in SplitOutsideQuotesAndBrackets(groupRaw, '&'))
            {
                var trimmed = part.Trim();
                if (trimmed.Length == 0)
                {
                    continue;
                }

                if (TryParseFlowNodeToken(trimmed, out var id, out var label, out var shape, out var cls))
                {
                    // Guard against unquoted reserved keyword used as node ID in strict mode (triggers L2 lenient mode!)
                    if (string.Equals(id, "end", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new MermaidParseException(lineNumber, "Reserved keyword 'end' used as node identifier.");
                    }

                    ensureNode(id, label, shape, cls);
                    ids.Add(id);
                }
                else
                {
                    throw new MermaidParseException(lineNumber, $"Invalid flowchart node token '{trimmed}'.");
                }
            }

            if (ids.Count > 0)
            {
                resolvedGroups.Add(ids);
            }
        }

        for (var eIdx = 0; eIdx < tokens.Edges.Count && eIdx + 1 < resolvedGroups.Count; eIdx++)
        {
            var edgeSpec = tokens.Edges[eIdx];
            foreach (var src in resolvedGroups[eIdx])
            {
                foreach (var tgt in resolvedGroups[eIdx + 1])
                {
                    edges.Add(new HierarchicalEdge(
                        src,
                        tgt,
                        edgeSpec.Label,
                        edgeSpec.LineStyle,
                        edgeSpec.StartMarker,
                        edgeSpec.EndMarker));
                }
            }
        }
    }

    private static bool TryParseFlowNodeToken(
        string token,
        out string id,
        out string? label,
        out MermaidNodeShape? shape,
        out string? className)
    {
        id = string.Empty;
        label = null;
        shape = null;
        className = null;

        var working = token.Trim();
        // Extract trailing :::className
        var classIdx = working.LastIndexOf(":::", StringComparison.Ordinal);
        if (classIdx > 0)
        {
            className = working[(classIdx + 3)..].Trim();
            working = working[..classIdx].Trim();
        }

        if (working.Length == 0)
        {
            return false;
        }

        // Handle Mermaid v11+ `id@{ shape: diam, label: "..." }` syntax
        var atIdx = working.IndexOf("@{", StringComparison.Ordinal);
        if (atIdx > 0 && working.EndsWith('}'))
        {
            id = working[..atIdx].Trim();
            var body = working[(atIdx + 2)..^1];
            var shapeMatch = AtShapeRegex().Match(body);
            var labelMatch = AtLabelRegex().Match(body);
            if (labelMatch.Success)
            {
                label = Unquote(labelMatch.Groups[1].Value);
            }

            if (shapeMatch.Success)
            {
                shape = MapV11ShapeName(shapeMatch.Groups[1].Value);
            }

            return IsValidNodeId(id);
        }

        // Find first shape delimiter `[`, `(`, `{`, `>`
        var delimIdx = -1;
        for (var i = 0; i < working.Length; i++)
        {
            if (working[i] is '[' or '(' or '{' or '>')
            {
                delimIdx = i;
                break;
            }
        }

        if (delimIdx < 0)
        {
            id = working;
            return IsValidNodeId(id);
        }

        id = working[..delimIdx].Trim();
        if (!IsValidNodeId(id))
        {
            return false;
        }

        var rest = working[delimIdx..].Trim();
        if (rest.Length < 2)
        {
            return false;
        }

        // Detect all 14 official flowchart shapes
        if (rest.StartsWith("(((", StringComparison.Ordinal) && rest.EndsWith(")))", StringComparison.Ordinal))
        {
            shape = MermaidNodeShape.DoubleCircle;
            label = Unquote(rest[3..^3]);
            return true;
        }

        if (rest.StartsWith("((", StringComparison.Ordinal) && rest.EndsWith("))", StringComparison.Ordinal))
        {
            shape = MermaidNodeShape.Circle;
            label = Unquote(rest[2..^2]);
            return true;
        }

        if (rest.StartsWith("([", StringComparison.Ordinal) && rest.EndsWith("])", StringComparison.Ordinal))
        {
            shape = MermaidNodeShape.Stadium;
            label = Unquote(rest[2..^2]);
            return true;
        }

        if (rest.StartsWith("[[", StringComparison.Ordinal) && rest.EndsWith("]]", StringComparison.Ordinal))
        {
            shape = MermaidNodeShape.Subroutine;
            label = Unquote(rest[2..^2]);
            return true;
        }

        if (rest.StartsWith("[(", StringComparison.Ordinal) && rest.EndsWith(")]", StringComparison.Ordinal))
        {
            shape = MermaidNodeShape.Cylinder;
            label = Unquote(rest[2..^2]);
            return true;
        }

        if (rest.StartsWith("{{", StringComparison.Ordinal) && rest.EndsWith("}}", StringComparison.Ordinal))
        {
            shape = MermaidNodeShape.Hexagon;
            label = Unquote(rest[2..^2]);
            return true;
        }

        if (rest.StartsWith("[/", StringComparison.Ordinal) && rest.EndsWith("/]", StringComparison.Ordinal))
        {
            shape = MermaidNodeShape.Parallelogram;
            label = Unquote(rest[2..^2]);
            return true;
        }

        if (rest.StartsWith("[\\", StringComparison.Ordinal) && rest.EndsWith("\\]", StringComparison.Ordinal))
        {
            shape = MermaidNodeShape.ParallelogramAlt;
            label = Unquote(rest[2..^2]);
            return true;
        }

        if (rest.StartsWith("[/", StringComparison.Ordinal) && rest.EndsWith("\\]", StringComparison.Ordinal))
        {
            shape = MermaidNodeShape.Trapezoid;
            label = Unquote(rest[2..^2]);
            return true;
        }

        if (rest.StartsWith("[\\", StringComparison.Ordinal) && rest.EndsWith("/]", StringComparison.Ordinal))
        {
            shape = MermaidNodeShape.TrapezoidAlt;
            label = Unquote(rest[2..^2]);
            return true;
        }

        if (rest.StartsWith('>') && rest.EndsWith(']'))
        {
            shape = MermaidNodeShape.Asymmetric;
            label = Unquote(rest[1..^1]);
            return true;
        }

        if (rest.StartsWith('[') && rest.EndsWith(']'))
        {
            var inner = rest[1..^1];
            // Strict check: unquoted label with raw parens/angle brackets triggers lenient rule L1
            if (!(inner.StartsWith('"') && inner.EndsWith('"')) &&
                inner.IndexOfAny(['(', ')', '<', '>']) >= 0)
            {
                return false;
            }

            shape = MermaidNodeShape.Rect;
            label = Unquote(inner);
            return true;
        }

        if (rest.StartsWith('(') && rest.EndsWith(')'))
        {
            shape = MermaidNodeShape.Rounded;
            label = Unquote(rest[1..^1]);
            return true;
        }

        if (rest.StartsWith('{') && rest.EndsWith('}'))
        {
            shape = MermaidNodeShape.Diamond;
            label = Unquote(rest[1..^1]);
            return true;
        }

        return false;
    }

    private static (List<string> Groups, List<ParsedEdgeOp> Edges) SplitFlowchartEdges(string line)
    {
        var groups = new List<string>();
        var edges = new List<ParsedEdgeOp>();

        var inQuote = false;
        var bracketDepth = 0;
        var parenDepth = 0;
        var braceDepth = 0;
        var segStart = 0;
        var i = 0;

        while (i < line.Length)
        {
            var c = line[i];
            if (c == '"')
            {
                inQuote = !inQuote;
                i++;
                continue;
            }

            if (inQuote)
            {
                i++;
                continue;
            }

            if (c == '[')
            {
                bracketDepth++;
                i++;
                continue;
            }

            if (c == ']' && bracketDepth > 0)
            {
                bracketDepth--;
                i++;
                continue;
            }

            if (c == '(')
            {
                parenDepth++;
                i++;
                continue;
            }

            if (c == ')' && parenDepth > 0)
            {
                parenDepth--;
                i++;
                continue;
            }

            if (c == '{')
            {
                braceDepth++;
                i++;
                continue;
            }

            if (c == '}' && braceDepth > 0)
            {
                braceDepth--;
                i++;
                continue;
            }

            if (bracketDepth == 0 && parenDepth == 0 && braceDepth == 0 &&
                TryMatchFlowEdgeAt(line, i, out var op, out var matchLen))
            {
                groups.Add(line[segStart..i].Trim());
                edges.Add(op);
                i += matchLen;
                segStart = i;
                continue;
            }

            i++;
        }

        if (segStart <= line.Length)
        {
            var tail = line[segStart..].Trim();
            if (tail.Length > 0)
            {
                groups.Add(tail);
            }
        }

        return (groups, edges);
    }

    private static bool TryMatchFlowEdgeAt(string line, int index, out ParsedEdgeOp op, out int length)
    {
        op = default;
        length = 0;
        var m = FlowEdgeOpRegex().Match(line, index);
        if (!m.Success || m.Index != index)
        {
            return false;
        }

        var raw = m.Value;
        // Reject malformed trailing `>` right after `|label|` in strict mode (caught by L4 lenient mode)
        if (m.Index + m.Length < line.Length && raw.EndsWith('|') && line[m.Index + m.Length] == '>')
        {
            return false;
        }

        var label = m.Groups["pipe"].Success ? Unquote(m.Groups["pipe"].Value.Trim())
            : (m.Groups["mid"].Success ? Unquote(m.Groups["mid"].Value.Trim()) : null);

        var lineStyle = raw.Contains('=', StringComparison.Ordinal)
            ? EdgeLineStyle.Thick
            : raw.Contains('.', StringComparison.Ordinal)
                ? EdgeLineStyle.Dotted
                : raw.StartsWith("~~~", StringComparison.Ordinal)
                    ? EdgeLineStyle.Invisible
                    : EdgeLineStyle.Solid;

        var startMarker = raw.StartsWith('<') ? MermaidMarkerKind.Arrow
            : raw.StartsWith('o') ? MermaidMarkerKind.Circle
            : raw.StartsWith('x') ? MermaidMarkerKind.Cross
            : MermaidMarkerKind.None;

        var opCore = m.Groups["op"].Value;
        var endMarker = opCore.EndsWith('>') ? MermaidMarkerKind.Arrow
            : opCore.EndsWith('o') ? MermaidMarkerKind.Circle
            : opCore.EndsWith('x') ? MermaidMarkerKind.Cross
            : MermaidMarkerKind.None;

        op = new ParsedEdgeOp(lineStyle, startMarker, endMarker, label);
        length = m.Length;
        return true;
    }

    private static HierarchicalDiagramModel ParseClassDiagram(string body, string? title, bool useElk)
    {
        var lines = body.Split('\n');
        var classes = new Dictionary<string, (string Name, string? Stereotype, List<string> Fields, List<string> Methods, string? Namespace)>(StringComparer.Ordinal);
        var order = new List<string>();
        var edges = new List<HierarchicalEdge>();
        var subgraphs = new List<HierarchicalSubgraph>();
        var direction = GraphDirection.TopBottom;
        string? currentClass = null;
        string? currentNamespace = null;
        var headerSeen = false;

        void EnsureClass(string name)
        {
            if (!classes.ContainsKey(name))
            {
                classes[name] = (name, null, [], [], currentNamespace);
                order.Add(name);
            }
        }

        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("%%", StringComparison.Ordinal))
            {
                continue;
            }

            if (!headerSeen)
            {
                headerSeen = true;
                continue;
            }

            if (line.StartsWith("direction ", StringComparison.OrdinalIgnoreCase))
            {
                direction = ParseDirection(line, direction);
                continue;
            }

            if (line.StartsWith("namespace ", StringComparison.OrdinalIgnoreCase))
            {
                var nsName = line["namespace ".Length..].TrimEnd('{').Trim();
                currentNamespace = nsName;
                subgraphs.Add(new HierarchicalSubgraph(nsName, nsName));
                continue;
            }

            if (line == "}")
            {
                if (currentClass is not null)
                {
                    currentClass = null;
                }
                else
                {
                    currentNamespace = null;
                }

                continue;
            }

            if (currentClass is not null)
            {
                var entry = classes[currentClass];
                if (line.StartsWith("<<", StringComparison.Ordinal) && line.EndsWith(">>", StringComparison.Ordinal))
                {
                    classes[currentClass] = entry with { Stereotype = line[2..^2].Trim() };
                }
                else if (line.Contains('(', StringComparison.Ordinal))
                {
                    entry.Methods.Add(line);
                }
                else
                {
                    entry.Fields.Add(line);
                }

                continue;
            }

            var classDecl = ClassDeclRegex().Match(line);
            if (classDecl.Success)
            {
                var name = classDecl.Groups[1].Value;
                EnsureClass(name);
                if (line.EndsWith('{'))
                {
                    currentClass = name;
                }

                continue;
            }

            var relMatch = ClassRelRegex().Match(line);
            if (relMatch.Success)
            {
                var left = relMatch.Groups[1].Value;
                var op = relMatch.Groups[2].Value;
                var right = relMatch.Groups[3].Value;
                var lbl = relMatch.Groups[4].Success ? relMatch.Groups[4].Value.Trim() : null;
                EnsureClass(left);
                EnsureClass(right);

                var dotted = op.Contains("..", StringComparison.Ordinal);
                var startM = op.StartsWith("<|", StringComparison.Ordinal) ? MermaidMarkerKind.HollowTriangle
                    : op.StartsWith('*') ? MermaidMarkerKind.FilledDiamond
                    : op.StartsWith('o') ? MermaidMarkerKind.HollowDiamond
                    : op.StartsWith('<') ? MermaidMarkerKind.OpenArrow
                    : MermaidMarkerKind.None;
                var endM = op.EndsWith("|>", StringComparison.Ordinal) ? MermaidMarkerKind.HollowTriangle
                    : op.EndsWith('*') ? MermaidMarkerKind.FilledDiamond
                    : op.EndsWith('o') ? MermaidMarkerKind.HollowDiamond
                    : op.EndsWith('>') ? MermaidMarkerKind.OpenArrow
                    : MermaidMarkerKind.None;

                edges.Add(new HierarchicalEdge(left, right, lbl, dotted ? EdgeLineStyle.Dotted : EdgeLineStyle.Solid, startM, endM));
                continue;
            }

            var memberLine = ClassMemberLineRegex().Match(line);
            if (memberLine.Success)
            {
                var clsName = memberLine.Groups[1].Value;
                var member = memberLine.Groups[2].Value.Trim();
                EnsureClass(clsName);
                if (member.Contains('(', StringComparison.Ordinal))
                {
                    classes[clsName].Methods.Add(member);
                }
                else
                {
                    classes[clsName].Fields.Add(member);
                }
            }
        }

        var nodes = new List<HierarchicalNode>(order.Count);
        foreach (var name in order)
        {
            var c = classes[name];
            var sections = new List<string>();
            if (c.Fields.Count > 0)
            {
                sections.Add(string.Join('\n', c.Fields));
            }

            if (c.Methods.Count > 0)
            {
                sections.Add(string.Join('\n', c.Methods));
            }

            nodes.Add(new HierarchicalNode(
                c.Name,
                c.Name,
                MermaidNodeShape.Rounded,
                c.Namespace,
                Sections: sections.Count > 0 ? sections : [" "],
                Stereotype: c.Stereotype));
        }

        return new HierarchicalDiagramModel("classDiagram", direction, nodes, edges, subgraphs, new Dictionary<string, MermaidNodeStyle>(), Title: title, UseOrthogonalRouting: useElk);
    }

    private static HierarchicalDiagramModel ParseStateDiagram(string body, string? title, bool useElk)
    {
        var lines = body.Split('\n');
        var nodes = new Dictionary<string, HierarchicalNode>(StringComparer.Ordinal);
        var order = new List<string>();
        var edges = new List<HierarchicalEdge>();
        var subgraphs = new List<HierarchicalSubgraph>();
        var sgStack = new Stack<string>();
        var direction = GraphDirection.TopBottom;
        var headerSeen = false;
        var startIdx = 0;
        var endIdx = 0;

        string EnsureState(string rawId, bool isTarget)
        {
            if (rawId == "[*]")
            {
                if (!isTarget)
                {
                    var sid = $"__start_{++startIdx}";
                    nodes[sid] = new HierarchicalNode(sid, string.Empty, MermaidNodeShape.StartDot, sgStack.Count > 0 ? sgStack.Peek() : null);
                    order.Add(sid);
                    return sid;
                }
                else
                {
                    var eid = $"__end_{++endIdx}";
                    nodes[eid] = new HierarchicalNode(eid, string.Empty, MermaidNodeShape.EndBullseye, sgStack.Count > 0 ? sgStack.Peek() : null);
                    order.Add(eid);
                    return eid;
                }
            }

            if (!nodes.ContainsKey(rawId))
            {
                nodes[rawId] = new HierarchicalNode(rawId, rawId, MermaidNodeShape.Rounded, sgStack.Count > 0 ? sgStack.Peek() : null);
                order.Add(rawId);
            }

            return rawId;
        }

        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("%%", StringComparison.Ordinal) || line == "--")
            {
                continue;
            }

            if (!headerSeen)
            {
                headerSeen = true;
                continue;
            }

            if (line.StartsWith("direction ", StringComparison.OrdinalIgnoreCase))
            {
                direction = ParseDirection(line, direction);
                continue;
            }

            if (line == "}")
            {
                if (sgStack.Count > 0)
                {
                    sgStack.Pop();
                }

                continue;
            }

            var compMatch = StateCompositeRegex().Match(line);
            if (compMatch.Success)
            {
                var sgId = compMatch.Groups[1].Value;
                var sgTitle = compMatch.Groups[2].Success ? Unquote(compMatch.Groups[2].Value) : sgId;
                subgraphs.Add(new HierarchicalSubgraph(sgId, sgTitle, sgStack.Count > 0 ? sgStack.Peek() : null));
                sgStack.Push(sgId);
                continue;
            }

            var aliasMatch = StateAliasRegex().Match(line);
            if (aliasMatch.Success)
            {
                var desc = Unquote(aliasMatch.Groups[1].Value);
                var sid = aliasMatch.Groups[2].Value;
                nodes[sid] = new HierarchicalNode(sid, desc, MermaidNodeShape.Rounded, sgStack.Count > 0 ? sgStack.Peek() : null);
                if (!order.Contains(sid))
                {
                    order.Add(sid);
                }

                continue;
            }

            var stereoMatch = StateStereotypeRegex().Match(line);
            if (stereoMatch.Success)
            {
                var sid = stereoMatch.Groups[1].Value;
                var kind = stereoMatch.Groups[2].Value.ToLowerInvariant();
                var shape = kind is "fork" or "join" ? MermaidNodeShape.ForkBar : MermaidNodeShape.Diamond;
                nodes[sid] = new HierarchicalNode(sid, string.Empty, shape, sgStack.Count > 0 ? sgStack.Peek() : null);
                if (!order.Contains(sid))
                {
                    order.Add(sid);
                }

                continue;
            }

            var transMatch = StateTransitionRegex().Match(line);
            if (transMatch.Success)
            {
                var src = EnsureState(transMatch.Groups[1].Value.Trim(), isTarget: false);
                var tgt = EnsureState(transMatch.Groups[2].Value.Trim(), isTarget: true);
                var lbl = transMatch.Groups[3].Success ? transMatch.Groups[3].Value.Trim() : null;
                edges.Add(new HierarchicalEdge(src, tgt, lbl, EdgeLineStyle.Solid, MermaidMarkerKind.None, MermaidMarkerKind.Arrow));
            }
        }

        return new HierarchicalDiagramModel(
            "stateDiagram",
            direction,
            order.Select(id => nodes[id]).ToList(),
            edges,
            subgraphs,
            new Dictionary<string, MermaidNodeStyle>(),
            Title: title,
            UseOrthogonalRouting: useElk);
    }

    private static HierarchicalDiagramModel ParseErDiagram(string body, string? title, bool useElk)
    {
        var lines = body.Split('\n');
        var entities = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var order = new List<string>();
        var edges = new List<HierarchicalEdge>();
        string? currentEntity = null;
        var headerSeen = false;

        void EnsureEntity(string name)
        {
            if (!entities.ContainsKey(name))
            {
                entities[name] = [];
                order.Add(name);
            }
        }

        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("%%", StringComparison.Ordinal))
            {
                continue;
            }

            if (!headerSeen)
            {
                headerSeen = true;
                continue;
            }

            if (line == "}")
            {
                currentEntity = null;
                continue;
            }

            if (currentEntity is not null)
            {
                entities[currentEntity].Add(line);
                continue;
            }

            if (line.EndsWith('{'))
            {
                var name = line[..^1].Trim().Trim('"');
                if (name.Length > 0)
                {
                    EnsureEntity(name);
                    currentEntity = name;
                }

                continue;
            }

            var relMatch = ErRelRegex().Match(line);
            if (relMatch.Success)
            {
                var left = relMatch.Groups[1].Value.Trim('"');
                var leftCard = relMatch.Groups[2].Value;
                var lineTok = relMatch.Groups[3].Value;
                var rightCard = relMatch.Groups[4].Value;
                var right = relMatch.Groups[5].Value.Trim('"');
                var lbl = relMatch.Groups[6].Success ? Unquote(relMatch.Groups[6].Value.Trim()) : null;

                EnsureEntity(left);
                EnsureEntity(right);
                edges.Add(new HierarchicalEdge(
                    left,
                    right,
                    lbl,
                    lineTok == ".." ? EdgeLineStyle.Dotted : EdgeLineStyle.Solid,
                    MapErCardinality(leftCard),
                    MapErCardinality(rightCard)));
            }
        }

        var nodes = order.Select(name => new HierarchicalNode(
            name,
            name,
            MermaidNodeShape.Rounded,
            Sections: entities[name].Count > 0 ? [string.Join('\n', entities[name])] : [" "])).ToList();

        return new HierarchicalDiagramModel("erDiagram", GraphDirection.TopBottom, nodes, edges, [], new Dictionary<string, MermaidNodeStyle>(), Title: title, UseOrthogonalRouting: useElk);
    }

    private static HierarchicalDiagramModel ParseRequirementDiagram(string body, string? title, bool useElk)
    {
        var lines = body.Split('\n');
        var nodes = new Dictionary<string, (string Stereo, List<string> Props)>(StringComparer.Ordinal);
        var order = new List<string>();
        var edges = new List<HierarchicalEdge>();
        string? currentName = null;
        var headerSeen = false;

        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("%%", StringComparison.Ordinal))
            {
                continue;
            }

            if (!headerSeen)
            {
                headerSeen = true;
                continue;
            }

            if (line == "}")
            {
                currentName = null;
                continue;
            }

            if (currentName is not null)
            {
                nodes[currentName].Props.Add(line);
                continue;
            }

            var blockMatch = ReqBlockRegex().Match(line);
            if (blockMatch.Success)
            {
                var stereo = blockMatch.Groups[1].Value;
                var name = Unquote(blockMatch.Groups[2].Value.Trim());
                nodes[name] = (stereo, []);
                if (!order.Contains(name))
                {
                    order.Add(name);
                }

                currentName = name;
                continue;
            }

            var relMatch = ReqRelRegex().Match(line);
            if (relMatch.Success)
            {
                var src = Unquote(relMatch.Groups[1].Value.Trim());
                var rel = relMatch.Groups[2].Value.Trim();
                var tgt = Unquote(relMatch.Groups[3].Value.Trim());
                if (!nodes.ContainsKey(src))
                {
                    nodes[src] = ("element", []);
                    order.Add(src);
                }

                if (!nodes.ContainsKey(tgt))
                {
                    nodes[tgt] = ("requirement", []);
                    order.Add(tgt);
                }

                edges.Add(new HierarchicalEdge(src, tgt, $"«{rel}»", EdgeLineStyle.Dotted, MermaidMarkerKind.None, MermaidMarkerKind.Arrow));
            }
        }

        var hNodes = order.Select(n => new HierarchicalNode(
            n,
            n,
            MermaidNodeShape.Rounded,
            Sections: nodes[n].Props.Count > 0 ? [string.Join('\n', nodes[n].Props)] : [" "],
            Stereotype: nodes[n].Stereo)).ToList();

        return new HierarchicalDiagramModel("requirementDiagram", GraphDirection.TopBottom, hNodes, edges, [], new Dictionary<string, MermaidNodeStyle>(), Title: title, UseOrthogonalRouting: useElk);
    }

    private static HierarchicalDiagramModel ParseUseCaseDiagram(string body, string? title, bool useElk)
    {
        var lines = body.Split('\n');
        var nodes = new Dictionary<string, HierarchicalNode>(StringComparer.Ordinal);
        var order = new List<string>();
        var edges = new List<HierarchicalEdge>();
        var subgraphs = new List<HierarchicalSubgraph>();
        string? currentBoundary = null;
        var headerSeen = false;

        void EnsureNode(string id, string? lbl = null, MermaidNodeShape? shape = null)
        {
            if (!nodes.TryGetValue(id, out var ex))
            {
                nodes[id] = new HierarchicalNode(id, lbl ?? id, shape ?? MermaidNodeShape.Stadium, currentBoundary);
                order.Add(id);
            }
            else if (lbl is not null || shape is not null)
            {
                nodes[id] = ex with { Label = lbl ?? ex.Label, Shape = shape ?? ex.Shape };
            }
        }

        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("%%", StringComparison.Ordinal))
            {
                continue;
            }

            if (!headerSeen)
            {
                headerSeen = true;
                continue;
            }

            if (line == "}" || string.Equals(line, "end", StringComparison.OrdinalIgnoreCase))
            {
                currentBoundary = null;
                continue;
            }

            if (line.StartsWith("actor ", StringComparison.OrdinalIgnoreCase))
            {
                var parts = line["actor ".Length..].Split(" as ", StringSplitOptions.TrimEntries);
                var label = Unquote(parts[0]);
                var id = parts.Length > 1 ? parts[1] : label;
                EnsureNode(id, label, MermaidNodeShape.Actor);
                continue;
            }

            if (line.StartsWith("usecase ", StringComparison.OrdinalIgnoreCase))
            {
                var parts = line["usecase ".Length..].Split(" as ", StringSplitOptions.TrimEntries);
                var label = Unquote(parts[0]);
                var id = parts.Length > 1 ? parts[1] : label;
                EnsureNode(id, label, MermaidNodeShape.Stadium);
                continue;
            }

            if ((line.StartsWith("system ", StringComparison.OrdinalIgnoreCase) ||
                 line.StartsWith("package ", StringComparison.OrdinalIgnoreCase) ||
                 line.StartsWith("boundary ", StringComparison.OrdinalIgnoreCase)) &&
                line.EndsWith('{'))
            {
                var sp = line.IndexOf(' ');
                var bTitle = Unquote(line[(sp + 1)..^1].Trim());
                currentBoundary = bTitle;
                subgraphs.Add(new HierarchicalSubgraph(bTitle, bTitle));
                continue;
            }

            var edgeMatch = GenericArrowLineRegex().Match(line);
            if (edgeMatch.Success)
            {
                var s = edgeMatch.Groups[1].Value.Trim();
                var op = edgeMatch.Groups[2].Value;
                var t = edgeMatch.Groups[3].Value.Trim();
                var lbl = edgeMatch.Groups[4].Success ? edgeMatch.Groups[4].Value.Trim() : null;
                EnsureNode(s);
                EnsureNode(t);
                edges.Add(new HierarchicalEdge(
                    s,
                    t,
                    lbl,
                    op.Contains('.', StringComparison.Ordinal) ? EdgeLineStyle.Dotted : EdgeLineStyle.Solid,
                    MermaidMarkerKind.None,
                    op.Contains('>', StringComparison.Ordinal) ? MermaidMarkerKind.Arrow : MermaidMarkerKind.None));
            }
        }

        return new HierarchicalDiagramModel("usecase", GraphDirection.LeftRight, order.Select(id => nodes[id]).ToList(), edges, subgraphs, new Dictionary<string, MermaidNodeStyle>(), Title: title, UseOrthogonalRouting: useElk);
    }

    private static HierarchicalDiagramModel ParseAgentFlowDiagram(string body, string? title, bool useElk)
    {
        // AgentFlow shares flowchart-like declarations plus typed `agent`, `tool`, `memory`, `router` nodes
        var lines = body.Split('\n');
        var rewritten = new StringBuilder(body.Length + 64);
        rewritten.AppendLine("flowchart LR");
        var headerSeen = false;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (!headerSeen && line.Length > 0 && !line.StartsWith("%%", StringComparison.Ordinal))
            {
                headerSeen = true;
                continue;
            }

            if (line.StartsWith("agent ", StringComparison.OrdinalIgnoreCase))
            {
                var rest = line["agent ".Length..].Trim();
                rewritten.AppendLine(RewriteTypedAgentNode(rest, "(", ")"));
            }
            else if (line.StartsWith("tool ", StringComparison.OrdinalIgnoreCase))
            {
                var rest = line["tool ".Length..].Trim();
                rewritten.AppendLine(RewriteTypedAgentNode(rest, "[[", "]]"));
            }
            else if (line.StartsWith("memory ", StringComparison.OrdinalIgnoreCase))
            {
                var rest = line["memory ".Length..].Trim();
                rewritten.AppendLine(RewriteTypedAgentNode(rest, "[(", ")]"));
            }
            else
            {
                rewritten.AppendLine(raw);
            }
        }

        var parsed = ParseFlowchart(rewritten.ToString(), title, useElk);
        return parsed with { DiagramType = "agentflow" };
    }

    private static string RewriteTypedAgentNode(string rest, string open, string close)
    {
        var sp = rest.IndexOf(' ');
        if (sp <= 0)
        {
            return $"{rest}{open}\"{rest}\"{close}";
        }

        var id = rest[..sp].Trim();
        var lbl = Unquote(rest[(sp + 1)..].Trim());
        return $"{id}{open}\"{lbl}\"{close}";
    }

    private static MermaidMarkerKind MapErCardinality(string raw)
    {
        if (raw.Contains('{', StringComparison.Ordinal) || raw.Contains('}', StringComparison.Ordinal))
        {
            return raw.Contains('o', StringComparison.Ordinal)
                ? MermaidMarkerKind.CrowsFootZeroOrMany
                : MermaidMarkerKind.CrowsFootMany;
        }

        return raw.Contains('o', StringComparison.Ordinal)
            ? MermaidMarkerKind.CrowsFootZeroOrOne
            : MermaidMarkerKind.CrowsFootOne;
    }

    private static GraphDirection ParseDirection(string headerLine, GraphDirection fallback)
    {
        var upper = headerLine.ToUpperInvariant();
        if (upper.Contains(" LR", StringComparison.Ordinal))
        {
            return GraphDirection.LeftRight;
        }

        if (upper.Contains(" RL", StringComparison.Ordinal))
        {
            return GraphDirection.RightLeft;
        }

        if (upper.Contains(" BT", StringComparison.Ordinal))
        {
            return GraphDirection.BottomTop;
        }

        if (upper.Contains(" TB", StringComparison.Ordinal) || upper.Contains(" TD", StringComparison.Ordinal))
        {
            return GraphDirection.TopBottom;
        }

        return fallback;
    }

    private static MermaidNodeStyle ParseInlineCss(string css)
    {
        ChartColor? fill = null;
        ChartColor? stroke = null;
        ChartColor? color = null;
        float? strokeWidth = null;
        float[]? dash = null;

        foreach (var pair in css.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var colon = pair.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            var k = pair[..colon].Trim().ToLowerInvariant();
            var v = pair[(colon + 1)..].Trim().TrimEnd(';');
            switch (k)
            {
                case "fill":
                    if (MermaidFluentTheme.TryParseCssColor(v, out var fc))
                    {
                        fill = fc;
                    }

                    break;
                case "stroke":
                    if (MermaidFluentTheme.TryParseCssColor(v, out var sc))
                    {
                        stroke = sc;
                    }

                    break;
                case "color":
                    if (MermaidFluentTheme.TryParseCssColor(v, out var tc))
                    {
                        color = tc;
                    }

                    break;
                case "stroke-width":
                    var numStr = v.EndsWith("px", StringComparison.OrdinalIgnoreCase) ? v[..^2].Trim() : v;
                    if (float.TryParse(numStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var sw))
                    {
                        strokeWidth = Math.Clamp(sw, 0.5f, 8f);
                    }

                    break;
                case "stroke-dasharray":
                    dash = [4f, 4f];
                    break;
            }
        }

        return new MermaidNodeStyle(fill, stroke, color, strokeWidth, dash);
    }

    private static MermaidNodeShape MapV11ShapeName(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "rect" or "proc" or "process" => MermaidNodeShape.Rect,
        "rounded" or "event" => MermaidNodeShape.Rounded,
        "stadium" or "pill" or "terminal" => MermaidNodeShape.Stadium,
        "subproc" or "subroutine" or "fr-rect" => MermaidNodeShape.Subroutine,
        "cyl" or "db" or "database" => MermaidNodeShape.Cylinder,
        "circ" or "circle" => MermaidNodeShape.Circle,
        "dbl-circ" or "doublecircle" => MermaidNodeShape.DoubleCircle,
        "diam" or "diamond" or "decision" => MermaidNodeShape.Diamond,
        "hex" or "hexagon" => MermaidNodeShape.Hexagon,
        "lean-r" or "parallelogram" => MermaidNodeShape.Parallelogram,
        "lean-l" => MermaidNodeShape.ParallelogramAlt,
        "trap-b" or "trapezoid" => MermaidNodeShape.Trapezoid,
        "trap-t" => MermaidNodeShape.TrapezoidAlt,
        "cloud" => MermaidNodeShape.Cloud,
        "odd" or "flag" => MermaidNodeShape.Asymmetric,
        _ => MermaidNodeShape.Rounded,
    };

    private static bool IsValidNodeId(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        for (var i = 0; i < id.Length; i++)
        {
            var c = id[i];
            if (!(char.IsLetterOrDigit(c) || c is '_' or '-' or '.'))
            {
                return false;
            }
        }

        return true;
    }

    private static string Unquote(string s)
    {
        var t = s.Trim();
        return t.Length >= 2 && ((t[0] == '"' && t[^1] == '"') || (t[0] == '\'' && t[^1] == '\''))
            ? t[1..^1]
            : t;
    }

    private static IEnumerable<string> SplitStatementsOutsideQuotes(string line)
    {
        var inQuote = false;
        var start = 0;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '"')
            {
                inQuote = !inQuote;
            }
            else if (line[i] == ';' && !inQuote)
            {
                yield return line[start..i];
                start = i + 1;
            }
        }

        if (start <= line.Length)
        {
            yield return line[start..];
        }
    }

    private static IEnumerable<string> SplitOutsideQuotesAndBrackets(string text, char sep)
    {
        var inQuote = false;
        var depth = 0;
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '"')
            {
                inQuote = !inQuote;
            }
            else if (!inQuote)
            {
                if (c is '[' or '(' or '{')
                {
                    depth++;
                }
                else if (c is ']' or ')' or '}' && depth > 0)
                {
                    depth--;
                }
                else if (c == sep && depth == 0)
                {
                    yield return text[start..i];
                    start = i + 1;
                }
            }
        }

        if (start <= text.Length)
        {
            yield return text[start..];
        }
    }

    private readonly record struct ParsedEdgeOp(
        EdgeLineStyle LineStyle,
        MermaidMarkerKind StartMarker,
        MermaidMarkerKind EndMarker,
        string? Label);

    [GeneratedRegex(@"^([^\[\s]+)\s*\[([^\]]+)\]$", RegexOptions.CultureInvariant)]
    private static partial Regex SubgraphBracketRegex();

    [GeneratedRegex(@"(?:(?<op><--?>|o--o|x--x|<==?>|<-\.->|-->|--o|--x|---|-\.->|-\.-|===>|==>|===|~~~)(?:\s*\|(?<pipe>[^|]+)\|)?|--\s+(?<mid>[^-=\r\n]+?)\s+(?<op2>-->|---|-\.->|==>))", RegexOptions.CultureInvariant)]
    private static partial Regex FlowEdgeOpRegex();

    [GeneratedRegex(@"shape\s*:\s*([A-Za-z0-9\-_]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AtShapeRegex();

    [GeneratedRegex(@"label\s*:\s*(""[^""]*""|'[^']*'|[^,}]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AtLabelRegex();

    [GeneratedRegex(@"^class\s+([A-Za-z_][A-Za-z0-9_~-]*)(?:\s*\{)?$", RegexOptions.CultureInvariant)]
    private static partial Regex ClassDeclRegex();

    [GeneratedRegex(@"^([A-Za-z_][A-Za-z0-9_]*)\s+(?:""[^""]*""\s+)?(<\|--|\*--|o--|-->|--|\.\.>|\.\.\|>|<\.\.|<--|<\|\.\.|--\*|--o|--\|>)\s+(?:""[^""]*""\s+)?([A-Za-z_][A-Za-z0-9_]*)(?:\s*:\s*(.+))?$", RegexOptions.CultureInvariant)]
    private static partial Regex ClassRelRegex();

    [GeneratedRegex(@"^([A-Za-z_][A-Za-z0-9_]*)\s*:\s*(.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex ClassMemberLineRegex();

    [GeneratedRegex(@"^state\s+(?:(""[^""]+"")\s+as\s+)?([A-Za-z_][A-Za-z0-9_]*)\s*\{$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StateCompositeRegex();

    [GeneratedRegex(@"^state\s+(""[^""]+"")\s+as\s+([A-Za-z_][A-Za-z0-9_]*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StateAliasRegex();

    [GeneratedRegex(@"^state\s+([A-Za-z_][A-Za-z0-9_]*)\s*<<\s*(fork|join|choice)\s*>>$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StateStereotypeRegex();

    [GeneratedRegex(@"^(\[\*\]|[A-Za-z_][A-Za-z0-9_]*)\s*-->\s*(\[\*\]|[A-Za-z_][A-Za-z0-9_]*)(?:\s*:\s*(.+))?$", RegexOptions.CultureInvariant)]
    private static partial Regex StateTransitionRegex();

    [GeneratedRegex(@"^([A-Za-z0-9_\-""]+)\s+([|o\}\{]{2})(--|\.\.)([|o\}\{]{2})\s+([A-Za-z0-9_\-""]+)(?:\s*:\s*(.+))?$", RegexOptions.CultureInvariant)]
    private static partial Regex ErRelRegex();

    [GeneratedRegex(@"^(requirement|functionalRequirement|interfaceRequirement|performanceRequirement|physicalRequirement|designConstraint|element)\s+([^{]+)\{$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReqBlockRegex();

    [GeneratedRegex(@"^([^-]+?)\s*-\s*([A-Za-z]+)\s*->\s*(.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex ReqRelRegex();

    [GeneratedRegex(@"^([A-Za-z_][A-Za-z0-9_]*)\s*(-->|---|-\.->|\.\.>|--)\s*([A-Za-z_][A-Za-z0-9_]*)(?:\s*:\s*(.+))?$", RegexOptions.CultureInvariant)]
    private static partial Regex GenericArrowLineRegex();
}

public sealed record MermaidDiagramCanvasOutput(
    byte[] PngBytes,
    int LogicalWidth,
    int LogicalHeight,
    int NodeCount,
    int EdgeCount,
    int CrossingCount = 0);

public sealed class MermaidParseException : Exception
{
    public MermaidParseException(int lineNumber, string message)
        : base($"Line {lineNumber}: {message}")
    {
        LineNumber = lineNumber;
    }

    public int LineNumber { get; }
}
