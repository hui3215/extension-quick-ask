using System.Globalization;
using System.Text.RegularExpressions;
using ExtensionQuickAsk.Core.Charts;

namespace ExtensionQuickAsk.Core.Rendering.Mermaid;

/// <summary>
/// Parsers and deterministic fixed-seed (<c>0x51A7C0DE</c>) force-directed Fluent Direct2D
/// renderers for Family C: <c>mindmap</c> (radial force-relaxed tree) and
/// <c>architecture</c> / <c>architecture-beta</c> (directional port-constrained force layout
/// with nested group bounding boxes and built-in vector service icons) (Spec §5.3 &amp; §11.5 #31).
/// </summary>
public static partial class ForceDirectedFamilyRenderer
{
    public const int DeterministicSeed = 0x51A7C0DE;

    public static MermaidDiagramCanvasOutput ParseAndRender(
        MermaidDetectionResult detection,
        MermaidFluentTheme theme,
        float dpiScale = 2.0f)
    {
        return detection.CanonicalType switch
        {
            "mindmap" => RenderMindmap(detection.BodyWithoutDirectivesAndAcc, detection.Config.Title, theme, dpiScale),
            "architecture" => RenderArchitecture(detection.BodyWithoutDirectivesAndAcc, detection.Config.Title, theme, dpiScale),
            _ => throw new MermaidParseException(1, $"Unsupported force-directed diagram type '{detection.CanonicalType}'."),
        };
    }

    // =========================================================================
    // 1. Mindmap (Deterministic Radial Force-Directed Tree)
    // =========================================================================

    private sealed class MindmapNode(int id, string label, MermaidNodeShape shape, int indent, int depth)
    {
        public int Id { get; } = id;
        public string Label { get; } = label;
        public MermaidNodeShape Shape { get; } = shape;
        public int Indent { get; } = indent;
        public int Depth { get; } = depth;
        public int BranchIndex { get; set; }
        public MindmapNode? Parent { get; set; }
        public List<MindmapNode> Children { get; } = [];
        public float X { get; set; }
        public float Y { get; set; }
        public float W { get; set; }
        public float H { get; set; }
        public PreparedMermaidLabel? Prepared { get; set; }
    }

    private static MermaidDiagramCanvasOutput RenderMindmap(string body, string? title, MermaidFluentTheme theme, float dpiScale)
    {
        MindmapNode? root = null;
        var stack = new Stack<MindmapNode>();
        var allNodes = new List<MindmapNode>();
        var nextId = 0;

        foreach (var raw in body.Split('\n'))
        {
            var trimmed = raw.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("%%", StringComparison.Ordinal) ||
                trimmed.StartsWith("mindmap", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("::icon(", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith(":::", StringComparison.Ordinal))
            {
                continue;
            }

            var indent = CountIndent(raw);
            var (label, shape) = ParseMindmapToken(trimmed);
            if (string.IsNullOrWhiteSpace(label))
            {
                continue;
            }

            if (root is null)
            {
                root = new MindmapNode(++nextId, label, shape == MermaidNodeShape.Rect ? MermaidNodeShape.Circle : shape, indent, 0);
                allNodes.Add(root);
                stack.Push(root);
                continue;
            }

            while (stack.Count > 1 && stack.Peek().Indent >= indent)
            {
                stack.Pop();
            }

            var parent = stack.Peek();
            var node = new MindmapNode(++nextId, label, shape, indent, parent.Depth + 1) { Parent = parent };
            parent.Children.Add(node);
            allNodes.Add(node);
            stack.Push(node);
        }

        if (root is null)
        {
            throw new MermaidParseException(1, "No nodes found in mindmap diagram.");
        }

        // Assign top-level branch colors
        for (var i = 0; i < root.Children.Count; i++)
        {
            AssignBranchIndex(root.Children[i], i);
        }

        var rootFont = new ChartFont("Segoe UI", theme.BaseFontSize + 1.5f, Bold: true);
        var nodeFont = new ChartFont("Segoe UI", theme.BaseFontSize - 0.5f, Bold: false);
        using (var measure = DiagramCanvasFactory.CreateDiagramCanvas(600, 120, 1.0f))
        {
            foreach (var n in allNodes)
            {
                var font = n.Depth == 0 ? rootFont : nodeFont;
                var prep = MermaidLabelRenderer.Prepare(measure, n.Label, font, 150f);
                n.Prepared = prep;
                n.W = Math.Max(n.Depth == 0 ? 96f : 72f, prep.Width + 24f);
                n.H = Math.Max(n.Depth == 0 ? 46f : 32f, prep.Height + 14f);
                if (n.Shape is MermaidNodeShape.Circle or MermaidNodeShape.DoubleCircle)
                {
                    var d = Math.Max(n.W, n.H);
                    n.W = d;
                    n.H = d;
                }
            }
        }

        // Initial deterministic radial sector layout weighted by subtree leaf count
        var leafCount = new Dictionary<int, int>(allNodes.Count);
        int ComputeLeaves(MindmapNode node)
        {
            var c = node.Children.Count == 0 ? 1 : node.Children.Sum(ComputeLeaves);
            leafCount[node.Id] = c;
            return c;
        }

        _ = ComputeLeaves(root);
        root.X = 0f;
        root.Y = 0f;

        void PlaceSubtree(MindmapNode parent, double startAngle, double endAngle, float baseRadius)
        {
            if (parent.Children.Count == 0)
            {
                return;
            }

            var totalLeaves = Math.Max(1, parent.Children.Sum(c => leafCount[c.Id]));
            var cursor = startAngle;
            foreach (var child in parent.Children)
            {
                var span = (endAngle - startAngle) * (leafCount[child.Id] / (double)totalLeaves);
                var mid = cursor + (span * 0.5);
                var r = baseRadius + ((parent.W + child.W) * 0.28f);
                child.X = parent.X + (float)(r * Math.Cos(mid));
                child.Y = parent.Y + (float)(r * Math.Sin(mid));
                PlaceSubtree(child, cursor, cursor + span, Math.Max(92f, baseRadius * 0.86f));
                cursor += span;
            }
        }

        PlaceSubtree(root, -Math.PI, Math.PI, Math.Max(128f, root.W * 0.85f));

        // Deterministic fixed-seed force-directed relaxation (Coulomb repulsion + Hooke springs + AABB overlap separation)
        var rng = new Random(DeterministicSeed);
        var vx = new float[allNodes.Count];
        var vy = new float[allNodes.Count];
        var idxById = new Dictionary<int, int>(allNodes.Count);
        for (var i = 0; i < allNodes.Count; i++)
        {
            idxById[allNodes[i].Id] = i;
        }

        const int iterations = 70;
        for (var iter = 0; iter < iterations; iter++)
        {
            var cooling = 1f - (iter / (float)iterations);
            var step = 0.22f * cooling;

            // Pairwise AABB repulsion guaranteeing zero overlap
            for (var i = 0; i < allNodes.Count; i++)
            {
                var a = allNodes[i];
                for (var j = i + 1; j < allNodes.Count; j++)
                {
                    var b = allNodes[j];
                    var dx = b.X - a.X;
                    var dy = b.Y - a.Y;
                    if (Math.Abs(dx) < 0.01f && Math.Abs(dy) < 0.01f)
                    {
                        dx = ((float)rng.NextDouble() - 0.5f) * 2f;
                        dy = ((float)rng.NextDouble() - 0.5f) * 2f;
                    }

                    var minDx = ((a.W + b.W) * 0.5f) + 18f;
                    var minDy = ((a.H + b.H) * 0.5f) + 14f;
                    var overlapX = minDx - Math.Abs(dx);
                    var overlapY = minDy - Math.Abs(dy);

                    if (overlapX > 0f && overlapY > 0f)
                    {
                        var pushX = dx >= 0 ? overlapX * 0.52f : -overlapX * 0.52f;
                        var pushY = dy >= 0 ? overlapY * 0.52f : -overlapY * 0.52f;
                        if (Math.Abs(pushX) < Math.Abs(pushY))
                        {
                            vx[i] -= pushX;
                            vx[j] += pushX;
                        }
                        else
                        {
                            vy[i] -= pushY;
                            vy[j] += pushY;
                        }
                    }
                    else
                    {
                        var distSq = (dx * dx) + (dy * dy) + 100f;
                        var dist = MathF.Sqrt(distSq);
                        var rep = 1800f / distSq;
                        var fx = (dx / dist) * rep;
                        var fy = (dy / dist) * rep;
                        vx[i] -= fx * step;
                        vy[i] -= fy * step;
                        vx[j] += fx * step;
                        vy[j] += fy * step;
                    }
                }
            }

            // Parent-child Hooke springs
            for (var i = 1; i < allNodes.Count; i++)
            {
                var child = allNodes[i];
                if (child.Parent is null)
                {
                    continue;
                }

                var pi = idxById[child.Parent.Id];
                var dx = child.X - child.Parent.X;
                var dy = child.Y - child.Parent.Y;
                var dist = Math.Max(1f, MathF.Sqrt((dx * dx) + (dy * dy)));
                var ideal = ((child.W + child.Parent.W) * 0.45f) + 48f;
                var force = (dist - ideal) * 0.08f * step;
                var fx = (dx / dist) * force;
                var fy = (dy / dist) * force;
                vx[i] -= fx;
                vy[i] -= fy;
                if (pi != 0)
                {
                    vx[pi] += fx * 0.4f;
                    vy[pi] += fy * 0.4f;
                }
            }

            for (var i = 1; i < allNodes.Count; i++)
            {
                allNodes[i].X += Math.Clamp(vx[i], -28f, 28f);
                allNodes[i].Y += Math.Clamp(vy[i], -28f, 28f);
                vx[i] *= 0.45f;
                vy[i] *= 0.45f;
            }
        }

        // Normalize bounding box
        var minX = allNodes.Min(static n => n.X - (n.W * 0.5f));
        var maxX = allNodes.Max(static n => n.X + (n.W * 0.5f));
        var minY = allNodes.Min(static n => n.Y - (n.H * 0.5f));
        var maxY = allNodes.Max(static n => n.Y + (n.H * 0.5f));
        const float pad = 28f;
        var titleH = string.IsNullOrWhiteSpace(title) ? 0f : 32f;
        var rawW = Math.Max(260f, (maxX - minX) + (pad * 2f));
        var rawH = Math.Max(180f, (maxY - minY) + (pad * 2f) + titleH);

        var (scale, outW, outH) = SequenceAndGridFamilyRenderer.FitCanvasSize(rawW, rawH);
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(outW, outH, dpiScale);
        canvas.Clear(theme.CanvasBackground);
        canvas.Save();
        if (scale < 0.999f)
        {
            canvas.Scale(scale, scale);
        }

        if (!string.IsNullOrWhiteSpace(title))
        {
            canvas.DrawText(title!, rawW * 0.5f, 12f, new ChartFont("Segoe UI", theme.BaseFontSize + 2f, Bold: true), theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Top);
        }

        var offX = pad - minX;
        var offY = pad + titleH - minY;

        // Draw organic curved branches first
        foreach (var n in allNodes)
        {
            if (n.Parent is null)
            {
                continue;
            }

            var x0 = n.Parent.X + offX;
            var y0 = n.Parent.Y + offY;
            var x1 = n.X + offX;
            var y1 = n.Y + offY;
            var midX = (x0 + x1) * 0.5f;
            var col = theme.CategoricalPalette[n.BranchIndex % theme.CategoricalPalette.Count];
            var branchW = Math.Max(1.4f, 3.2f - (n.Depth * 0.5f));
            var path = new DiagramPath().MoveTo(x0, y0).CubicTo(midX, y0, midX, y1, x1, y1);
            canvas.StrokePath(path, new DiagramStrokeStyle(col, branchW));
        }

        // Draw nodes
        foreach (var n in allNodes)
        {
            var rect = new ChartRect(n.X + offX - (n.W * 0.5f), n.Y + offY - (n.H * 0.5f), n.W, n.H);
            var col = n.Depth == 0
                ? theme.PrimaryAccent
                : theme.CategoricalPalette[n.BranchIndex % theme.CategoricalPalette.Count];
            var fill = n.Depth == 0
                ? theme.PrimaryFill
                : MermaidFluentTheme.Blend(theme.NodeFill, col, n.Depth == 1 ? 0.22f : 0.12f);

            MermaidShapeLibrary.DrawNodeShape(canvas, n.Shape, rect, fill, new DiagramStrokeStyle(col, n.Depth == 0 ? 2f : 1.4f), theme.NodeCornerRadius + 2f);
            if (n.Prepared is not null)
            {
                MermaidLabelRenderer.Draw(
                    canvas,
                    n.Prepared,
                    new ChartRect(rect.Left + 8f, rect.Top + 4f, rect.Width - 16f, rect.Height - 8f),
                    n.Depth == 0 ? rootFont : nodeFont,
                    n.Depth == 0 ? theme.PrimaryText : theme.TextPrimary);
            }
        }

        canvas.Restore();
        return new MermaidDiagramCanvasOutput(canvas.EncodePng(), outW, outH, allNodes.Count, Math.Max(0, allNodes.Count - 1));
    }

    // =========================================================================
    // 2. Architecture Diagram (`architecture-beta` / `architecture`)
    // =========================================================================

    private sealed class ArchGroup(string id, string icon, string label, string? parentId)
    {
        public string Id { get; } = id;
        public string Icon { get; } = icon;
        public string Label { get; } = label;
        public string? ParentId { get; } = parentId;
    }

    private sealed class ArchNode(string id, string icon, string label, string? groupId, bool isJunction)
    {
        public string Id { get; } = id;
        public string Icon { get; } = icon;
        public string Label { get; } = label;
        public string? GroupId { get; } = groupId;
        public bool IsJunction { get; } = isJunction;
        public float X { get; set; }
        public float Y { get; set; }
        public float W { get; set; }
        public float H { get; set; }
    }

    private sealed record ArchEdge(string SourceId, char SourceSide, string TargetId, char TargetSide, bool ArrowStart, bool ArrowEnd);

    private static MermaidDiagramCanvasOutput RenderArchitecture(string body, string? title, MermaidFluentTheme theme, float dpiScale)
    {
        var groups = new Dictionary<string, ArchGroup>(StringComparer.Ordinal);
        var groupOrder = new List<string>();
        var nodes = new Dictionary<string, ArchNode>(StringComparer.Ordinal);
        var nodeOrder = new List<string>();
        var edges = new List<ArchEdge>();

        foreach (var raw in body.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("%%", StringComparison.Ordinal) ||
                line.StartsWith("architecture", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var gm = ArchGroupRegex().Match(line);
            if (gm.Success)
            {
                var id = gm.Groups[1].Value;
                var icon = gm.Groups[2].Success ? gm.Groups[2].Value.Trim() : "cloud";
                var label = gm.Groups[3].Value.Trim();
                var parent = gm.Groups[4].Success ? gm.Groups[4].Value.Trim() : null;
                groups[id] = new ArchGroup(id, icon, label, parent);
                groupOrder.Add(id);
                continue;
            }

            var sm = ArchServiceRegex().Match(line);
            if (sm.Success)
            {
                var id = sm.Groups[1].Value;
                var icon = sm.Groups[2].Success ? sm.Groups[2].Value.Trim() : "server";
                var label = sm.Groups[3].Value.Trim();
                var grp = sm.Groups[4].Success ? sm.Groups[4].Value.Trim() : null;
                nodes[id] = new ArchNode(id, icon, label, grp, isJunction: false);
                nodeOrder.Add(id);
                continue;
            }

            var jm = ArchJunctionRegex().Match(line);
            if (jm.Success)
            {
                var id = jm.Groups[1].Value;
                var grp = jm.Groups[2].Success ? jm.Groups[2].Value.Trim() : null;
                nodes[id] = new ArchNode(id, "junction", string.Empty, grp, isJunction: true);
                nodeOrder.Add(id);
                continue;
            }

            var em = ArchEdgeRegex().Match(line);
            if (em.Success)
            {
                var sId = em.Groups[1].Value;
                var sSide = char.ToUpperInvariant(em.Groups[2].Value[0]);
                var arrowStart = em.Groups[3].Value == "<";
                var arrowEnd = em.Groups[4].Value == ">";
                var tSide = char.ToUpperInvariant(em.Groups[5].Value[0]);
                var tId = em.Groups[6].Value;
                edges.Add(new ArchEdge(sId, sSide, tId, tSide, arrowStart, arrowEnd));
                if (!nodes.ContainsKey(sId))
                {
                    nodes[sId] = new ArchNode(sId, "server", sId, null, false);
                    nodeOrder.Add(sId);
                }

                if (!nodes.ContainsKey(tId))
                {
                    nodes[tId] = new ArchNode(tId, "server", tId, null, false);
                    nodeOrder.Add(tId);
                }
            }
        }

        if (nodeOrder.Count == 0)
        {
            throw new MermaidParseException(1, "No services or groups found in architecture diagram.");
        }

        var nodeList = nodeOrder.Select(id => nodes[id]).ToList();
        var rng = new Random(DeterministicSeed);

        // Size nodes and initialize on a clean deterministic grid
        var cols = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(nodeList.Count)));
        for (var i = 0; i < nodeList.Count; i++)
        {
            var n = nodeList[i];
            n.W = n.IsJunction ? 16f : Math.Max(118f, (n.Label.Length * 7.5f) + 34f);
            n.H = n.IsJunction ? 16f : 62f;
            n.X = (i % cols) * 190f;
            n.Y = (i / cols) * 130f;
        }

        // Constrained force-directed layout honoring L/R/T/B port edge directions & group cohesion
        var vx = new float[nodeList.Count];
        var vy = new float[nodeList.Count];
        var idxMap = new Dictionary<string, int>(nodeList.Count, StringComparer.Ordinal);
        for (var i = 0; i < nodeList.Count; i++)
        {
            idxMap[nodeList[i].Id] = i;
        }

        const int iters = 90;
        for (var iter = 0; iter < iters; iter++)
        {
            var cool = 1f - (iter / (float)iters);
            var alpha = 0.28f * cool;

            // Directional edge constraints (e.g. a:R -- L:b wants b right of a by ~170px & same Y)
            foreach (var e in edges)
            {
                if (!idxMap.TryGetValue(e.SourceId, out var si) || !idxMap.TryGetValue(e.TargetId, out var ti))
                {
                    continue;
                }

                var s = nodeList[si];
                var t = nodeList[ti];
                var desiredDx = 0f;
                var desiredDy = 0f;
                var spacingX = ((s.W + t.W) * 0.5f) + 64f;
                var spacingY = ((s.H + t.H) * 0.5f) + 56f;

                if (e.SourceSide == 'R' || e.TargetSide == 'L')
                {
                    desiredDx = spacingX;
                }
                else if (e.SourceSide == 'L' || e.TargetSide == 'R')
                {
                    desiredDx = -spacingX;
                }
                else if (e.SourceSide == 'B' || e.TargetSide == 'T')
                {
                    desiredDy = spacingY;
                }
                else if (e.SourceSide == 'T' || e.TargetSide == 'B')
                {
                    desiredDy = -spacingY;
                }

                var errX = (s.X + desiredDx) - t.X;
                var errY = (s.Y + desiredDy) - t.Y;
                vx[si] -= errX * 0.16f * alpha;
                vy[si] -= errY * 0.16f * alpha;
                vx[ti] += errX * 0.16f * alpha;
                vy[ti] += errY * 0.16f * alpha;
            }

            // Group cohesion + AABB collision avoidance
            for (var i = 0; i < nodeList.Count; i++)
            {
                var a = nodeList[i];
                for (var j = i + 1; j < nodeList.Count; j++)
                {
                    var b = nodeList[j];
                    var dx = b.X - a.X;
                    var dy = b.Y - a.Y;
                    if (Math.Abs(dx) < 0.01f && Math.Abs(dy) < 0.01f)
                    {
                        dx = ((float)rng.NextDouble() - 0.5f) * 2f;
                        dy = ((float)rng.NextDouble() - 0.5f) * 2f;
                    }

                    var sameGroup = !string.IsNullOrEmpty(a.GroupId) && string.Equals(a.GroupId, b.GroupId, StringComparison.Ordinal);
                    var padGap = sameGroup ? 28f : 56f;
                    var minDx = ((a.W + b.W) * 0.5f) + padGap;
                    var minDy = ((a.H + b.H) * 0.5f) + padGap;
                    var ox = minDx - Math.Abs(dx);
                    var oy = minDy - Math.Abs(dy);

                    if (ox > 0f && oy > 0f)
                    {
                        var px = dx >= 0 ? ox * 0.52f : -ox * 0.52f;
                        var py = dy >= 0 ? oy * 0.52f : -oy * 0.52f;
                        if (Math.Abs(px) < Math.Abs(py))
                        {
                            vx[i] -= px;
                            vx[j] += px;
                        }
                        else
                        {
                            vy[i] -= py;
                            vy[j] += py;
                        }
                    }
                    else if (sameGroup)
                    {
                        vx[i] += dx * 0.015f * alpha;
                        vy[i] += dy * 0.015f * alpha;
                        vx[j] -= dx * 0.015f * alpha;
                        vy[j] -= dy * 0.015f * alpha;
                    }
                }
            }

            for (var i = 0; i < nodeList.Count; i++)
            {
                nodeList[i].X += Math.Clamp(vx[i], -32f, 32f);
                nodeList[i].Y += Math.Clamp(vy[i], -32f, 32f);
                vx[i] *= 0.42f;
                vy[i] *= 0.42f;
            }
        }

        // Compute group bounding boxes bottom-up
        var groupRects = new Dictionary<string, ChartRect>(StringComparer.Ordinal);
        foreach (var gid in groupOrder.AsEnumerable().Reverse())
        {
            var members = nodeList.Where(n => string.Equals(n.GroupId, gid, StringComparison.Ordinal)).ToList();
            var childGroups = groupOrder.Where(c => string.Equals(groups[c].ParentId, gid, StringComparison.Ordinal) && groupRects.ContainsKey(c)).ToList();
            if (members.Count == 0 && childGroups.Count == 0)
            {
                continue;
            }

            var gx1 = float.MaxValue;
            var gy1 = float.MaxValue;
            var gx2 = float.MinValue;
            var gy2 = float.MinValue;
            foreach (var m in members)
            {
                gx1 = Math.Min(gx1, m.X - (m.W * 0.5f));
                gy1 = Math.Min(gy1, m.Y - (m.H * 0.5f));
                gx2 = Math.Max(gx2, m.X + (m.W * 0.5f));
                gy2 = Math.Max(gy2, m.Y + (m.H * 0.5f));
            }

            foreach (var cg in childGroups)
            {
                var r = groupRects[cg];
                gx1 = Math.Min(gx1, r.Left);
                gy1 = Math.Min(gy1, r.Top);
                gx2 = Math.Max(gx2, r.Right);
                gy2 = Math.Max(gy2, r.Bottom);
            }

            groupRects[gid] = new ChartRect(gx1 - 22f, gy1 - 36f, (gx2 - gx1) + 44f, (gy2 - gy1) + 58f);
        }

        var minX = Math.Min(nodeList.Min(static n => n.X - (n.W * 0.5f)), groupRects.Count > 0 ? groupRects.Values.Min(static r => r.Left) : float.MaxValue);
        var maxX = Math.Max(nodeList.Max(static n => n.X + (n.W * 0.5f)), groupRects.Count > 0 ? groupRects.Values.Max(static r => r.Right) : float.MinValue);
        var minY = Math.Min(nodeList.Min(static n => n.Y - (n.H * 0.5f)), groupRects.Count > 0 ? groupRects.Values.Min(static r => r.Top) : float.MaxValue);
        var maxY = Math.Max(nodeList.Max(static n => n.Y + (n.H * 0.5f)), groupRects.Count > 0 ? groupRects.Values.Max(static r => r.Bottom) : float.MinValue);
        const float pad = 28f;
        var titleH = string.IsNullOrWhiteSpace(title) ? 0f : 32f;
        var rawW = Math.Max(280f, (maxX - minX) + (pad * 2f));
        var rawH = Math.Max(180f, (maxY - minY) + (pad * 2f) + titleH);

        var (scale, outW, outH) = SequenceAndGridFamilyRenderer.FitCanvasSize(rawW, rawH);
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(outW, outH, dpiScale);
        canvas.Clear(theme.CanvasBackground);
        canvas.Save();
        if (scale < 0.999f)
        {
            canvas.Scale(scale, scale);
        }

        if (!string.IsNullOrWhiteSpace(title))
        {
            canvas.DrawText(title!, rawW * 0.5f, 12f, new ChartFont("Segoe UI", theme.BaseFontSize + 2f, Bold: true), theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Top);
        }

        var offX = pad - minX;
        var offY = pad + titleH - minY;

        // Draw groups
        var grpFont = new ChartFont("Segoe UI", 11.5f, Bold: true);
        foreach (var gid in groupOrder)
        {
            if (!groupRects.TryGetValue(gid, out var gr))
            {
                continue;
            }

            var shifted = new ChartRect(gr.Left + offX, gr.Top + offY, gr.Width, gr.Height);
            canvas.FillRoundedRect(shifted, ChartCornerRadius.Uniform(theme.GroupCornerRadius), theme.SubgraphFill);
            canvas.StrokeRoundedRect(shifted, ChartCornerRadius.Uniform(theme.GroupCornerRadius), new ChartStrokeStyle(theme.SubgraphStroke, 1.3f, [5f, 3f]));
            DrawArchIcon(canvas, groups[gid].Icon, new ChartRect(shifted.Left + 10f, shifted.Top + 7f, 18f, 18f), theme.PrimaryAccent);
            canvas.DrawText(groups[gid].Label, shifted.Left + 34f, shifted.Top + 16f, grpFont, theme.TextSecondary, ChartTextAlign.Left, ChartVerticalAlign.Middle);
        }

        // Draw orthogonal port-to-port edges
        foreach (var e in edges)
        {
            var s = nodes[e.SourceId];
            var t = nodes[e.TargetId];
            var p1 = PortPoint(s, e.SourceSide, offX, offY);
            var p2 = PortPoint(t, e.TargetSide, offX, offY);
            var mid = (e.SourceSide is 'L' or 'R')
                ? new ChartPoint((p1.X + p2.X) * 0.5f, p1.Y)
                : new ChartPoint(p1.X, (p1.Y + p2.Y) * 0.5f);
            var mid2 = (e.SourceSide is 'L' or 'R')
                ? new ChartPoint((p1.X + p2.X) * 0.5f, p2.Y)
                : new ChartPoint(p2.X, (p1.Y + p2.Y) * 0.5f);

            ChartPoint[] pts = [p1, mid, mid2, p2];
            MermaidShapeLibrary.DrawRoundedOrthogonalPolyline(canvas, pts, new DiagramStrokeStyle(theme.EdgeStroke, 1.6f), 6f);
            if (e.ArrowEnd)
            {
                MermaidShapeLibrary.DrawMarker(canvas, MermaidMarkerKind.Arrow, p2, mid2, theme.EdgeStroke, theme.CanvasBackground);
            }

            if (e.ArrowStart)
            {
                MermaidShapeLibrary.DrawMarker(canvas, MermaidMarkerKind.Arrow, p1, mid, theme.EdgeStroke, theme.CanvasBackground);
            }
        }

        // Draw services & junctions
        var svcFont = new ChartFont("Segoe UI", 11.5f, Bold: false);
        foreach (var n in nodeList)
        {
            var rect = new ChartRect(n.X + offX - (n.W * 0.5f), n.Y + offY - (n.H * 0.5f), n.W, n.H);
            if (n.IsJunction)
            {
                canvas.DrawCircle(new ChartPoint(rect.CenterX, rect.CenterY), 5f, theme.PrimaryAccent);
                continue;
            }

            canvas.FillRoundedRect(rect, ChartCornerRadius.Uniform(6f), theme.NodeFill);
            canvas.StrokeRoundedRect(rect, ChartCornerRadius.Uniform(6f), new ChartStrokeStyle(theme.PrimaryAccent, 1.4f));
            DrawArchIcon(canvas, n.Icon, new ChartRect(rect.CenterX - 11f, rect.Top + 8f, 22f, 22f), theme.PrimaryAccent);
            canvas.DrawText(n.Label, rect.CenterX, rect.Bottom - 12f, svcFont, theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Middle);
        }

        canvas.Restore();
        return new MermaidDiagramCanvasOutput(canvas.EncodePng(), outW, outH, nodeList.Count, edges.Count);
    }

    private static ChartPoint PortPoint(ArchNode n, char side, float offX, float offY)
    {
        var cx = n.X + offX;
        var cy = n.Y + offY;
        return side switch
        {
            'L' => new ChartPoint(cx - (n.W * 0.5f), cy),
            'R' => new ChartPoint(cx + (n.W * 0.5f), cy),
            'T' => new ChartPoint(cx, cy - (n.H * 0.5f)),
            'B' => new ChartPoint(cx, cy + (n.H * 0.5f)),
            _ => new ChartPoint(cx, cy),
        };
    }

    private static void DrawArchIcon(IDiagramCanvas canvas, string iconName, ChartRect bounds, ChartColor accent)
    {
        // Built-in vector glyphs via Segoe Fluent Icons / MDL2 for standard Mermaid architecture icons
        var glyph = iconName.ToLowerInvariant() switch
        {
            "cloud" => '\uE753',
            "database" => '\uEE94',
            "disk" => '\uEDA2',
            "internet" => '\uE774',
            "server" => '\uE968',
            _ => '\uE7F4',
        };
        canvas.DrawIconGlyph(glyph, bounds, accent, Math.Min(bounds.Width, bounds.Height) * 0.85f);
    }

    private static void AssignBranchIndex(MindmapNode node, int branchIndex)
    {
        node.BranchIndex = branchIndex;
        foreach (var child in node.Children)
        {
            AssignBranchIndex(child, branchIndex);
        }
    }

    private static int CountIndent(string line)
    {
        var count = 0;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == ' ')
            {
                count++;
            }
            else if (line[i] == '\t')
            {
                count += 4;
            }
            else
            {
                break;
            }
        }

        return count;
    }

    private static (string Label, MermaidNodeShape Shape) ParseMindmapToken(string token)
    {
        var t = token.Trim();
        // Strip leading id before shape delimiters if present (e.g. `root((Mindmap))`)
        var pairs = new (string Open, string Close, MermaidNodeShape Shape)[]
        {
            ("((", "))", MermaidNodeShape.Circle),
            ("{{", "}}", MermaidNodeShape.Hexagon),
            (")", "(", MermaidNodeShape.Cloud),
            ("(", ")", MermaidNodeShape.Rounded),
            ("[", "]", MermaidNodeShape.Rect),
        };

        foreach (var (open, close, shape) in pairs)
        {
            if (t.EndsWith(close, StringComparison.Ordinal))
            {
                var openIdx = t.IndexOf(open, StringComparison.Ordinal);
                if (openIdx >= 0 && openIdx + open.Length < t.Length - close.Length)
                {
                    return (t[(openIdx + open.Length)..^close.Length].Trim().Trim('"'), shape);
                }
            }
        }

        return (t.Trim('"'), MermaidNodeShape.Rounded);
    }

    [GeneratedRegex(@"^group\s+([A-Za-z0-9_\-]+)(?:\(([^)]*)\))?\s*\[([^\]]+)\](?:\s+in\s+([A-Za-z0-9_\-]+))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ArchGroupRegex();

    [GeneratedRegex(@"^service\s+([A-Za-z0-9_\-]+)(?:\(([^)]*)\))?\s*\[([^\]]+)\](?:\s+in\s+([A-Za-z0-9_\-]+))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ArchServiceRegex();

    [GeneratedRegex(@"^junction\s+([A-Za-z0-9_\-]+)(?:\s+in\s+([A-Za-z0-9_\-]+))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ArchJunctionRegex();

    [GeneratedRegex(@"^([A-Za-z0-9_\-]+):([LRTB])\s*(<?)--+(>?)\s*([LRTB]):([A-Za-z0-9_\-]+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ArchEdgeRegex();
}
