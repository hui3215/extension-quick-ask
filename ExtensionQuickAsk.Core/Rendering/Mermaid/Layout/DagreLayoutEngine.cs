using ExtensionQuickAsk.Core.Charts;

namespace ExtensionQuickAsk.Core.Rendering.Mermaid;

public enum GraphDirection
{
    TopBottom = 0,
    BottomTop = 1,
    LeftRight = 2,
    RightLeft = 3,
}

public enum EdgeLineStyle
{
    Solid = 0,
    Dotted = 1,
    Thick = 2,
    Invisible = 3,
}

public sealed record LayoutNodeInput(
    string Id,
    float Width,
    float Height,
    string? SubgraphId = null);

public sealed record LayoutEdgeInput(
    int Index,
    string SourceId,
    string TargetId,
    float LabelWidth = 0f,
    float LabelHeight = 0f);

public sealed record LayoutSubgraphInput(
    string Id,
    string Title,
    string? ParentId = null,
    float HeaderHeight = 26f);

public sealed record LayoutOptions(
    GraphDirection Direction = GraphDirection.TopBottom,
    float NodeSpacing = 44f,
    float RankSpacing = 54f,
    float Margin = 24f,
    bool UseOrthogonalRouting = false)
{
    public static LayoutOptions Default { get; } = new();
}

public sealed record PositionedNode(string Id, ChartRect Bounds, int Rank, int Order);

public sealed record PositionedEdge(
    int Index,
    string SourceId,
    string TargetId,
    IReadOnlyList<ChartPoint> Points,
    ChartPoint? LabelCenter);

public sealed record PositionedSubgraph(string Id, string Title, ChartRect Bounds, int Depth);

public sealed record GraphLayoutResult(
    float TotalWidth,
    float TotalHeight,
    IReadOnlyDictionary<string, PositionedNode> Nodes,
    IReadOnlyList<PositionedEdge> Edges,
    IReadOnlyList<PositionedSubgraph> Subgraphs,
    int CrossingCount);

/// <summary>
/// Sugiyama / dagre layered graph layout engine with compound subgraph support, plus clean-room
/// orthogonal Manhattan edge routing for Family B (<c>flowchart-elk</c> / <c>layout: elk</c>).
/// Implements greedy cycle removal, topological rank assignment + slack tightening, dummy-node
/// long-edge splitting, barycenter + adjacent-swap crossing minimization, balanced coordinate
/// assignment, and directional transforms (TB/BT/LR/RL).
/// </summary>
public static class DagreLayoutEngine
{
    public static GraphLayoutResult Compute(
        IReadOnlyList<LayoutNodeInput> nodes,
        IReadOnlyList<LayoutEdgeInput> edges,
        IReadOnlyList<LayoutSubgraphInput>? subgraphs = null,
        LayoutOptions? options = null)
    {
        var opts = options ?? LayoutOptions.Default;
        if (nodes.Count == 0)
        {
            return new GraphLayoutResult(
                200f,
                100f,
                new Dictionary<string, PositionedNode>(StringComparer.Ordinal),
                [],
                [],
                0);
        }

        var isHorizontal = opts.Direction is GraphDirection.LeftRight or GraphDirection.RightLeft;
        var isReversed = opts.Direction is GraphDirection.BottomTop or GraphDirection.RightLeft;

        // Work in canonical top-to-bottom coordinates (swap width/height when laying out LR/RL)
        var workNodes = new Dictionary<string, WorkNode>(nodes.Count, StringComparer.Ordinal);
        var nodeOrder = new List<WorkNode>(nodes.Count);
        for (var i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            if (workNodes.ContainsKey(n.Id))
            {
                continue;
            }

            var w = isHorizontal ? n.Height : n.Width;
            var h = isHorizontal ? n.Width : n.Height;
            var wn = new WorkNode(n.Id, w, h, n.SubgraphId, isDummy: false, originalIndex: i);
            workNodes[n.Id] = wn;
            nodeOrder.Add(wn);
        }

        // Filter valid edges & remove self-loops from DAG ranking (still routed cleanly afterward)
        var workEdges = new List<WorkEdge>(edges.Count);
        foreach (var e in edges)
        {
            if (workNodes.TryGetValue(e.SourceId, out var src) &&
                workNodes.TryGetValue(e.TargetId, out var tgt))
            {
                workEdges.Add(new WorkEdge(e, src, tgt));
            }
        }

        // Stage 1: Greedy cycle breaking (DFS back-edge reversal)
        BreakCycles(nodeOrder, workEdges);

        // Stage 2: Layer assignment (longest path + slack tightening)
        AssignRanks(nodeOrder, workEdges);

        // Stage 3: Split long edges spanning > 1 rank using dummy nodes
        var allNodes = new List<WorkNode>(nodeOrder);
        var rankEdges = SplitLongEdges(workEdges, allNodes, isHorizontal);

        // Build layers array
        var maxRank = allNodes.Max(static n => n.Rank);
        var layers = new List<WorkNode>[maxRank + 1];
        for (var r = 0; r <= maxRank; r++)
        {
            layers[r] = [];
        }

        // Group same-subgraph nodes close together in initial order to keep subgraphs compact
        foreach (var wn in allNodes.OrderBy(static n => n.SubgraphId ?? string.Empty, StringComparer.Ordinal).ThenBy(static n => n.OriginalIndex))
        {
            layers[wn.Rank].Add(wn);
        }

        RefreshLayerOrders(layers);

        // Stage 4: Crossing minimization (6-pass alternating barycenter + adjacent swap)
        MinimizeCrossings(layers, rankEdges, passes: 6);
        var crossings = CountTotalCrossings(layers, rankEdges);

        // Stage 5: Balanced coordinate assignment (horizontal center alignment + compaction)
        AssignCoordinates(layers, rankEdges, opts.NodeSpacing, opts.RankSpacing);

        // Normalize coordinates to positive origin + margin
        var minX = float.MaxValue;
        var minY = float.MaxValue;
        var maxX = float.MinValue;
        var maxY = float.MinValue;
        foreach (var n in allNodes)
        {
            minX = Math.Min(minX, n.X - (n.W * 0.5f));
            minY = Math.Min(minY, n.Y - (n.H * 0.5f));
            maxX = Math.Max(maxX, n.X + (n.W * 0.5f));
            maxY = Math.Max(maxY, n.Y + (n.H * 0.5f));
        }

        var spanW = Math.Max(1f, maxX - minX);
        var spanH = Math.Max(1f, maxY - minY);

        // Transform from canonical TB into requested direction (TB / BT / LR / RL)
        ChartPoint TransformPoint(float cx, float cy)
        {
            var nx = cx - minX;
            var ny = isReversed ? (maxY - cy) : (cy - minY);
            return isHorizontal
                ? new ChartPoint(ny + opts.Margin, nx + opts.Margin)
                : new ChartPoint(nx + opts.Margin, ny + opts.Margin);
        }

        var positionedNodes = new Dictionary<string, PositionedNode>(nodes.Count, StringComparer.Ordinal);
        foreach (var n in nodeOrder)
        {
            var orig = nodes[n.OriginalIndex];
            var center = TransformPoint(n.X, n.Y);
            var rect = new ChartRect(
                center.X - (orig.Width * 0.5f),
                center.Y - (orig.Height * 0.5f),
                orig.Width,
                orig.Height);
            positionedNodes[n.Id] = new PositionedNode(n.Id, rect, n.Rank, n.Order);
        }

        // Stage 6: Compute compound subgraph bounding boxes (inner-to-outer)
        var positionedSubgraphs = ComputeSubgraphBounds(subgraphs, nodes, positionedNodes, opts.Margin, out var extraPadX, out var extraPadY);
        if (extraPadX > 0f || extraPadY > 0f)
        {
            // Shift everything if subgraph headers extended past the top/left margin
            foreach (var key in positionedNodes.Keys.ToList())
            {
                var pn = positionedNodes[key];
                positionedNodes[key] = pn with
                {
                    Bounds = new ChartRect(pn.Bounds.X + extraPadX, pn.Bounds.Y + extraPadY, pn.Bounds.Width, pn.Bounds.Height),
                };
            }

            for (var i = 0; i < positionedSubgraphs.Count; i++)
            {
                var sg = positionedSubgraphs[i];
                positionedSubgraphs[i] = sg with
                {
                    Bounds = new ChartRect(sg.Bounds.X + extraPadX, sg.Bounds.Y + extraPadY, sg.Bounds.Width, sg.Bounds.Height),
                };
            }
        }

        // Stage 7: Route edges (smooth or clean-room orthogonal Manhattan) with boundary clipping
        // Count parallel / opposite edges sharing the same unordered node pair so they bow symmetrically without colliding
        var pairCounts = new Dictionary<(string A, string B), int>();
        var pairCursors = new Dictionary<(string A, string B), int>();
        foreach (var we in workEdges)
        {
            if (string.Equals(we.Original.SourceId, we.Original.TargetId, StringComparison.Ordinal))
            {
                continue;
            }

            var key = string.CompareOrdinal(we.Original.SourceId, we.Original.TargetId) <= 0
                ? (we.Original.SourceId, we.Original.TargetId)
                : (we.Original.TargetId, we.Original.SourceId);
            pairCounts[key] = pairCounts.TryGetValue(key, out var c) ? c + 1 : 1;
        }

        var positionedEdges = new List<PositionedEdge>(workEdges.Count);
        foreach (var we in workEdges)
        {
            var srcBounds = positionedNodes[we.Original.SourceId].Bounds;
            var tgtBounds = positionedNodes[we.Original.TargetId].Bounds;

            if (string.Equals(we.Original.SourceId, we.Original.TargetId, StringComparison.Ordinal))
            {
                // Self-loop routed cleanly to the right of the node
                var r = srcBounds.Right;
                var cy = srcBounds.CenterY;
                List<ChartPoint> loopPts =
                [
                    new(r, cy - 8f),
                    new(r + 28f, cy - 18f),
                    new(r + 28f, cy + 18f),
                    new(r, cy + 8f),
                ];
                positionedEdges.Add(new PositionedEdge(
                    we.Original.Index,
                    we.Original.SourceId,
                    we.Original.TargetId,
                    loopPts,
                    we.Original.LabelWidth > 0 ? new ChartPoint(r + 34f, cy) : null));
                continue;
            }

            var rawPts = new List<ChartPoint>(we.DummyChain.Count + 2)
            {
                new(srcBounds.CenterX, srcBounds.CenterY),
            };

            if (we.IsReversed)
            {
                for (var d = we.DummyChain.Count - 1; d >= 0; d--)
                {
                    var tp = TransformPoint(we.DummyChain[d].X, we.DummyChain[d].Y);
                    rawPts.Add(new ChartPoint(tp.X + extraPadX, tp.Y + extraPadY));
                }
            }
            else
            {
                for (var d = 0; d < we.DummyChain.Count; d++)
                {
                    var tp = TransformPoint(we.DummyChain[d].X, we.DummyChain[d].Y);
                    rawPts.Add(new ChartPoint(tp.X + extraPadX, tp.Y + extraPadY));
                }
            }

            rawPts.Add(new ChartPoint(tgtBounds.CenterX, tgtBounds.CenterY));

            var pairKey = string.CompareOrdinal(we.Original.SourceId, we.Original.TargetId) <= 0
                ? (we.Original.SourceId, we.Original.TargetId)
                : (we.Original.TargetId, we.Original.SourceId);
            var siblingCount = pairCounts.TryGetValue(pairKey, out var pc) ? pc : 1;
            var siblingSlot = pairCursors.TryGetValue(pairKey, out var ps) ? ps : 0;
            pairCursors[pairKey] = siblingSlot + 1;

            if (siblingCount > 1 && rawPts.Count == 2)
            {
                var aPos = positionedNodes[pairKey.Item1].Bounds;
                var bPos = positionedNodes[pairKey.Item2].Bounds;
                var dx = bPos.CenterX - aPos.CenterX;
                var dy = bPos.CenterY - aPos.CenterY;
                var dist = Math.Max(1f, MathF.Sqrt((dx * dx) + (dy * dy)));
                var nx = -dy / dist;
                var ny = dx / dist;
                var offsetMag = Math.Max(34f, (we.Original.LabelWidth * 0.45f) + 18f);
                var signedOffset = (siblingSlot - ((siblingCount - 1) * 0.5f)) * offsetMag * 1.6f;
                var mid = new ChartPoint(
                    ((rawPts[0].X + rawPts[1].X) * 0.5f) + (nx * signedOffset),
                    ((rawPts[0].Y + rawPts[1].Y) * 0.5f) + (ny * signedOffset));
                rawPts.Insert(1, mid);
            }

            List<ChartPoint> routed;
            if (opts.UseOrthogonalRouting)
            {
                routed = BuildOrthogonalRoute(rawPts, srcBounds, tgtBounds, isHorizontal);
            }
            else
            {
                routed = ClipPolylineToNodeBounds(rawPts, srcBounds, tgtBounds);
            }

            ChartPoint? labelCenter = null;
            if (we.Original.LabelWidth > 0f && routed.Count >= 2)
            {
                labelCenter = routed.Count == 3 && siblingCount > 1
                    ? routed[1]
                    : ComputePolylineMidpoint(routed);
            }

            positionedEdges.Add(new PositionedEdge(
                we.Original.Index,
                we.Original.SourceId,
                we.Original.TargetId,
                routed,
                labelCenter));
        }

        // Compute final canvas bounds across nodes, subgraphs, and edge points
        var finalMaxX = (isHorizontal ? spanH : spanW) + (opts.Margin * 2f) + extraPadX;
        var finalMaxY = (isHorizontal ? spanW : spanH) + (opts.Margin * 2f) + extraPadY;
        foreach (var pn in positionedNodes.Values)
        {
            finalMaxX = Math.Max(finalMaxX, pn.Bounds.Right + opts.Margin);
            finalMaxY = Math.Max(finalMaxY, pn.Bounds.Bottom + opts.Margin);
        }

        foreach (var sg in positionedSubgraphs)
        {
            finalMaxX = Math.Max(finalMaxX, sg.Bounds.Right + opts.Margin);
            finalMaxY = Math.Max(finalMaxY, sg.Bounds.Bottom + opts.Margin);
        }

        foreach (var pe in positionedEdges)
        {
            foreach (var pt in pe.Points)
            {
                finalMaxX = Math.Max(finalMaxX, pt.X + opts.Margin);
                finalMaxY = Math.Max(finalMaxY, pt.Y + opts.Margin);
            }
        }

        return new GraphLayoutResult(
            MathF.Ceiling(finalMaxX),
            MathF.Ceiling(finalMaxY),
            positionedNodes,
            positionedEdges,
            positionedSubgraphs,
            crossings);
    }

    private static void BreakCycles(List<WorkNode> nodes, List<WorkEdge> edges)
    {
        var outMap = new Dictionary<WorkNode, List<WorkEdge>>();
        foreach (var e in edges)
        {
            if (ReferenceEquals(e.EffectiveSource, e.EffectiveTarget))
            {
                continue;
            }

            if (!outMap.TryGetValue(e.EffectiveSource, out var list))
            {
                list = [];
                outMap[e.EffectiveSource] = list;
            }

            list.Add(e);
        }

        var state = new Dictionary<WorkNode, int>(nodes.Count); // 0=unvisited, 1=visiting, 2=done
        void Dfs(WorkNode u)
        {
            state[u] = 1;
            if (outMap.TryGetValue(u, out var list))
            {
                foreach (var e in list)
                {
                    var v = e.EffectiveTarget;
                    var st = state.GetValueOrDefault(v, 0);
                    if (st == 1)
                    {
                        e.IsReversed = true;
                        (e.EffectiveSource, e.EffectiveTarget) = (e.EffectiveTarget, e.EffectiveSource);
                    }
                    else if (st == 0)
                    {
                        Dfs(v);
                    }
                }
            }

            state[u] = 2;
        }

        foreach (var n in nodes)
        {
            if (state.GetValueOrDefault(n, 0) == 0)
            {
                Dfs(n);
            }
        }
    }

    private static void AssignRanks(List<WorkNode> nodes, List<WorkEdge> edges)
    {
        var inDeg = new Dictionary<WorkNode, int>(nodes.Count);
        var outgoing = new Dictionary<WorkNode, List<WorkNode>>(nodes.Count);
        foreach (var n in nodes)
        {
            inDeg[n] = 0;
            outgoing[n] = [];
            n.Rank = 0;
        }

        foreach (var e in edges)
        {
            if (ReferenceEquals(e.EffectiveSource, e.EffectiveTarget))
            {
                continue;
            }

            outgoing[e.EffectiveSource].Add(e.EffectiveTarget);
            inDeg[e.EffectiveTarget]++;
        }

        var queue = new Queue<WorkNode>();
        foreach (var n in nodes)
        {
            if (inDeg[n] == 0)
            {
                queue.Enqueue(n);
            }
        }

        while (queue.Count > 0)
        {
            var u = queue.Dequeue();
            foreach (var v in outgoing[u])
            {
                if (v.Rank < u.Rank + 1)
                {
                    v.Rank = u.Rank + 1;
                }

                if (--inDeg[v] == 0)
                {
                    queue.Enqueue(v);
                }
            }
        }

        // Slack tightening: pull sink-free roots closer to their immediate children
        for (var pass = 0; pass < 2; pass++)
        {
            foreach (var u in nodes)
            {
                var children = outgoing[u];
                if (children.Count == 0)
                {
                    continue;
                }

                var minChildRank = children.Min(static c => c.Rank);
                if (u.Rank < minChildRank - 1 && !edges.Any(e => ReferenceEquals(e.EffectiveTarget, u) && !ReferenceEquals(e.EffectiveSource, u)))
                {
                    u.Rank = minChildRank - 1;
                }
            }
        }
    }

    private static List<(WorkNode From, WorkNode To)> SplitLongEdges(
        List<WorkEdge> edges,
        List<WorkNode> allNodes,
        bool isHorizontal)
    {
        var rankEdges = new List<(WorkNode From, WorkNode To)>(edges.Count * 2);
        var dummyIdx = 0;

        foreach (var e in edges)
        {
            var u = e.EffectiveSource;
            var v = e.EffectiveTarget;
            if (ReferenceEquals(u, v))
            {
                continue;
            }

            var span = v.Rank - u.Rank;
            if (span <= 1)
            {
                rankEdges.Add((u, v));
                continue;
            }

            var prev = u;
            var midStep = span / 2;
            for (var step = 1; step < span; step++)
            {
                var isLabelDummy = step == midStep && e.Original.LabelWidth > 0f;
                var dw = isLabelDummy ? (isHorizontal ? e.Original.LabelHeight : e.Original.LabelWidth) : 12f;
                var dh = isLabelDummy ? (isHorizontal ? e.Original.LabelWidth : e.Original.LabelHeight) : 4f;
                var dummy = new WorkNode($"__d{++dummyIdx}", dw, dh, u.SubgraphId == v.SubgraphId ? u.SubgraphId : null, isDummy: true, originalIndex: allNodes.Count)
                {
                    Rank = u.Rank + step,
                };
                allNodes.Add(dummy);
                e.DummyChain.Add(dummy);
                rankEdges.Add((prev, dummy));
                prev = dummy;
            }

            rankEdges.Add((prev, v));
        }

        return rankEdges;
    }

    private static void MinimizeCrossings(
        List<WorkNode>[] layers,
        List<(WorkNode From, WorkNode To)> rankEdges,
        int passes)
    {
        var preds = new Dictionary<WorkNode, List<WorkNode>>();
        var succs = new Dictionary<WorkNode, List<WorkNode>>();
        foreach (var (u, v) in rankEdges)
        {
            if (!succs.TryGetValue(u, out var s))
            {
                s = [];
                succs[u] = s;
            }

            s.Add(v);
            if (!preds.TryGetValue(v, out var p))
            {
                p = [];
                preds[v] = p;
            }

            p.Add(u);
        }

        for (var p = 0; p < passes; p++)
        {
            // Top-down barycenter sweep
            for (var r = 1; r < layers.Length; r++)
            {
                OrderLayerByBarycenter(layers[r], preds);
                AdjacentSwapPass(layers[r], layers[r - 1], rankEdges, upperIsFixed: true);
            }

            // Bottom-up barycenter sweep
            for (var r = layers.Length - 2; r >= 0; r--)
            {
                OrderLayerByBarycenter(layers[r], succs);
                AdjacentSwapPass(layers[r], layers[r + 1], rankEdges, upperIsFixed: false);
            }
        }
    }

    private static void OrderLayerByBarycenter(List<WorkNode> layer, Dictionary<WorkNode, List<WorkNode>> neighbors)
    {
        if (layer.Count <= 1)
        {
            return;
        }

        var scored = new List<(WorkNode Node, float Bary, int CurrentOrder)>(layer.Count);
        for (var i = 0; i < layer.Count; i++)
        {
            var n = layer[i];
            if (neighbors.TryGetValue(n, out var nb) && nb.Count > 0)
            {
                var avg = nb.Average(static x => (float)x.Order);
                scored.Add((n, avg, i));
            }
            else
            {
                scored.Add((n, i, i));
            }
        }

        scored.Sort(static (a, b) =>
        {
            var c = a.Bary.CompareTo(b.Bary);
            return c != 0 ? c : a.CurrentOrder.CompareTo(b.CurrentOrder);
        });

        layer.Clear();
        for (var i = 0; i < scored.Count; i++)
        {
            scored[i].Node.Order = i;
            layer.Add(scored[i].Node);
        }
    }

    private static void AdjacentSwapPass(
        List<WorkNode> layer,
        List<WorkNode> neighborLayer,
        List<(WorkNode From, WorkNode To)> rankEdges,
        bool upperIsFixed)
    {
        if (layer.Count <= 1 || layer.Count > 40)
        {
            return;
        }

        var relevant = rankEdges
            .Where(e => upperIsFixed
                ? e.From.Rank == neighborLayer[0].Rank && e.To.Rank == layer[0].Rank
                : e.From.Rank == layer[0].Rank && e.To.Rank == neighborLayer[0].Rank)
            .ToList();

        if (relevant.Count <= 1)
        {
            return;
        }

        var improved = true;
        var guard = 0;
        while (improved && guard++ < 4)
        {
            improved = false;
            var currentCrossings = CountLayerPairCrossings(relevant);
            for (var i = 0; i < layer.Count - 1; i++)
            {
                (layer[i], layer[i + 1]) = (layer[i + 1], layer[i]);
                layer[i].Order = i;
                layer[i + 1].Order = i + 1;

                var nextCrossings = CountLayerPairCrossings(relevant);
                if (nextCrossings < currentCrossings)
                {
                    currentCrossings = nextCrossings;
                    improved = true;
                }
                else
                {
                    (layer[i], layer[i + 1]) = (layer[i + 1], layer[i]);
                    layer[i].Order = i;
                    layer[i + 1].Order = i + 1;
                }
            }
        }
    }

    private static int CountTotalCrossings(List<WorkNode>[] layers, List<(WorkNode From, WorkNode To)> rankEdges)
    {
        var total = 0;
        for (var r = 0; r < layers.Length - 1; r++)
        {
            var rLocal = r;
            var pair = rankEdges.Where(e => e.From.Rank == rLocal && e.To.Rank == rLocal + 1).ToList();
            total += CountLayerPairCrossings(pair);
        }

        return total;
    }

    private static int CountLayerPairCrossings(List<(WorkNode From, WorkNode To)> edges)
    {
        var crossings = 0;
        for (var i = 0; i < edges.Count; i++)
        {
            var (u1, v1) = edges[i];
            for (var j = i + 1; j < edges.Count; j++)
            {
                var (u2, v2) = edges[j];
                if ((u1.Order < u2.Order && v1.Order > v2.Order) ||
                    (u1.Order > u2.Order && v1.Order < v2.Order))
                {
                    crossings++;
                }
            }
        }

        return crossings;
    }

    private static void AssignCoordinates(
        List<WorkNode>[] layers,
        List<(WorkNode From, WorkNode To)> rankEdges,
        float nodeSpacing,
        float rankSpacing)
    {
        // Y coordinate per rank based on max node height in each rank
        var curY = 0f;
        for (var r = 0; r < layers.Length; r++)
        {
            var layer = layers[r];
            var maxH = layer.Count > 0 ? layer.Max(static n => n.H) : 20f;
            var centerY = curY + (maxH * 0.5f);
            foreach (var n in layer)
            {
                n.Y = centerY;
            }

            curY += maxH + rankSpacing;
        }

        // Initial centered X placement per layer
        for (var r = 0; r < layers.Length; r++)
        {
            var layer = layers[r];
            var totalW = 0f;
            for (var i = 0; i < layer.Count; i++)
            {
                totalW += layer[i].W + (i > 0 ? nodeSpacing : 0f);
            }

            var x = -totalW * 0.5f;
            for (var i = 0; i < layer.Count; i++)
            {
                layer[i].X = x + (layer[i].W * 0.5f);
                x += layer[i].W + nodeSpacing;
            }
        }

        // Brandes-Kopf-inspired median alignment relaxation (pull nodes toward connected parent/child X medians while preventing overlap)
        var preds = new Dictionary<WorkNode, List<WorkNode>>();
        var succs = new Dictionary<WorkNode, List<WorkNode>>();
        foreach (var (u, v) in rankEdges)
        {
            if (!succs.TryGetValue(u, out var s))
            {
                s = [];
                succs[u] = s;
            }

            s.Add(v);
            if (!preds.TryGetValue(v, out var p))
            {
                p = [];
                preds[v] = p;
            }

            p.Add(u);
        }

        for (var iter = 0; iter < 4; iter++)
        {
            for (var r = 1; r < layers.Length; r++)
            {
                RelaxLayerX(layers[r], preds, nodeSpacing);
            }

            for (var r = layers.Length - 2; r >= 0; r--)
            {
                RelaxLayerX(layers[r], succs, nodeSpacing);
            }
        }
    }

    private static void RelaxLayerX(List<WorkNode> layer, Dictionary<WorkNode, List<WorkNode>> neighbors, float nodeSpacing)
    {
        if (layer.Count == 0)
        {
            return;
        }

        foreach (var n in layer)
        {
            if (neighbors.TryGetValue(n, out var nb) && nb.Count > 0)
            {
                var target = nb.Average(static x => x.X);
                n.X = (n.X * 0.35f) + (target * 0.65f);
            }
        }

        // Enforce non-overlap left-to-right
        for (var i = 1; i < layer.Count; i++)
        {
            var prev = layer[i - 1];
            var curr = layer[i];
            var minCurrX = prev.X + (prev.W * 0.5f) + nodeSpacing + (curr.W * 0.5f);
            if (curr.X < minCurrX)
            {
                curr.X = minCurrX;
            }
        }

        // Re-center layer around 0 when unconstrained
        var leftEdge = layer[0].X - (layer[0].W * 0.5f);
        var rightEdge = layer[^1].X + (layer[^1].W * 0.5f);
        var shift = (leftEdge + rightEdge) * 0.5f;
        if (Math.Abs(shift) > 1f)
        {
            // Soft damping so alignment with neighbors is preserved
            shift *= 0.25f;
            foreach (var n in layer)
            {
                n.X -= shift;
            }
        }
    }

    private static List<PositionedSubgraph> ComputeSubgraphBounds(
        IReadOnlyList<LayoutSubgraphInput>? subgraphs,
        IReadOnlyList<LayoutNodeInput> nodeInputs,
        Dictionary<string, PositionedNode> positionedNodes,
        float canvasMargin,
        out float extraShiftX,
        out float extraShiftY)
    {
        extraShiftX = 0f;
        extraShiftY = 0f;
        if (subgraphs is null || subgraphs.Count == 0)
        {
            return [];
        }

        var byId = new Dictionary<string, LayoutSubgraphInput>(StringComparer.Ordinal);
        foreach (var sg in subgraphs)
        {
            byId[sg.Id] = sg;
        }

        var depthMap = new Dictionary<string, int>(StringComparer.Ordinal);
        int GetDepth(string id, int guard = 0)
        {
            if (guard > 12)
            {
                return 0;
            }

            if (depthMap.TryGetValue(id, out var cached))
            {
                return cached;
            }

            var d = byId.TryGetValue(id, out var sg) && !string.IsNullOrEmpty(sg.ParentId)
                ? GetDepth(sg.ParentId, guard + 1) + 1
                : 0;
            depthMap[id] = d;
            return d;
        }

        foreach (var sg in subgraphs)
        {
            _ = GetDepth(sg.Id);
        }

        var directNodes = new Dictionary<string, List<ChartRect>>(StringComparer.Ordinal);
        foreach (var n in nodeInputs)
        {
            if (!string.IsNullOrEmpty(n.SubgraphId) && positionedNodes.TryGetValue(n.Id, out var pn))
            {
                if (!directNodes.TryGetValue(n.SubgraphId, out var list))
                {
                    list = [];
                    directNodes[n.SubgraphId] = list;
                }

                list.Add(pn.Bounds);
            }
        }

        // Accumulate from deepest nested subgraph outward so parents enclose children cleanly
        var childBounds = new Dictionary<string, List<ChartRect>>(StringComparer.Ordinal);
        var results = new List<PositionedSubgraph>(subgraphs.Count);
        const float padX = 16f;
        const float padBottom = 14f;

        foreach (var sg in subgraphs.OrderByDescending(s => depthMap[s.Id]))
        {
            var rects = new List<ChartRect>();
            if (directNodes.TryGetValue(sg.Id, out var dn))
            {
                rects.AddRange(dn);
            }

            if (childBounds.TryGetValue(sg.Id, out var cb))
            {
                rects.AddRange(cb);
            }

            if (rects.Count == 0)
            {
                continue;
            }

            var minX = rects.Min(static r => r.Left) - padX;
            var minY = rects.Min(static r => r.Top) - (sg.HeaderHeight + 10f);
            var maxX = rects.Max(static r => r.Right) + padX;
            var maxY = rects.Max(static r => r.Bottom) + padBottom;
            var rect = new ChartRect(minX, minY, Math.Max(80f, maxX - minX), Math.Max(48f, maxY - minY));
            results.Add(new PositionedSubgraph(sg.Id, sg.Title, rect, depthMap[sg.Id]));

            if (!string.IsNullOrEmpty(sg.ParentId))
            {
                if (!childBounds.TryGetValue(sg.ParentId, out var pList))
                {
                    pList = [];
                    childBounds[sg.ParentId] = pList;
                }

                pList.Add(rect);
            }
        }

        // Order outer-to-inner for painter's algorithm rendering
        results.Sort(static (a, b) => a.Depth.CompareTo(b.Depth));

        foreach (var sg in results)
        {
            if (sg.Bounds.Left < canvasMargin)
            {
                extraShiftX = Math.Max(extraShiftX, canvasMargin - sg.Bounds.Left);
            }

            if (sg.Bounds.Top < canvasMargin)
            {
                extraShiftY = Math.Max(extraShiftY, canvasMargin - sg.Bounds.Top);
            }
        }

        return results;
    }

    private static List<ChartPoint> ClipPolylineToNodeBounds(
        List<ChartPoint> raw,
        ChartRect src,
        ChartRect tgt)
    {
        if (raw.Count < 2)
        {
            return raw;
        }

        var result = new List<ChartPoint>(raw);
        result[0] = ClipSegmentFromRectCenter(src, result[1]);
        result[^1] = ClipSegmentFromRectCenter(tgt, result[^2]);
        return result;
    }

    private static List<ChartPoint> BuildOrthogonalRoute(
        List<ChartPoint> raw,
        ChartRect src,
        ChartRect tgt,
        bool isHorizontal)
    {
        var p0 = raw[0];
        var pEnd = raw[^1];
        var startPort = isHorizontal
            ? new ChartPoint(pEnd.X >= p0.X ? src.Right : src.Left, src.CenterY)
            : new ChartPoint(src.CenterX, pEnd.Y >= p0.Y ? src.Bottom : src.Top);
        var endPort = isHorizontal
            ? new ChartPoint(pEnd.X >= p0.X ? tgt.Left : tgt.Right, tgt.CenterY)
            : new ChartPoint(tgt.CenterX, pEnd.Y >= p0.Y ? tgt.Top : tgt.Bottom);

        if (isHorizontal)
        {
            if (Math.Abs(startPort.Y - endPort.Y) < 2f)
            {
                return [startPort, endPort];
            }

            var midX = (startPort.X + endPort.X) * 0.5f;
            return [startPort, new ChartPoint(midX, startPort.Y), new ChartPoint(midX, endPort.Y), endPort];
        }
        else
        {
            if (Math.Abs(startPort.X - endPort.X) < 2f)
            {
                return [startPort, endPort];
            }

            var midY = (startPort.Y + endPort.Y) * 0.5f;
            return [startPort, new ChartPoint(startPort.X, midY), new ChartPoint(endPort.X, midY), endPort];
        }
    }

    private static ChartPoint ClipSegmentFromRectCenter(ChartRect rect, ChartPoint target)
    {
        var cx = rect.CenterX;
        var cy = rect.CenterY;
        var dx = target.X - cx;
        var dy = target.Y - cy;
        if (Math.Abs(dx) < 0.001f && Math.Abs(dy) < 0.001f)
        {
            return new ChartPoint(cx, cy);
        }

        var hw = Math.Max(1f, rect.Width * 0.5f);
        var hh = Math.Max(1f, rect.Height * 0.5f);
        var tx = Math.Abs(dx) > 0.001f ? hw / Math.Abs(dx) : float.MaxValue;
        var ty = Math.Abs(dy) > 0.001f ? hh / Math.Abs(dy) : float.MaxValue;
        var t = Math.Min(1f, Math.Min(tx, ty));
        return new ChartPoint(cx + (dx * t), cy + (dy * t));
    }

    private static ChartPoint ComputePolylineMidpoint(List<ChartPoint> pts)
    {
        var total = 0f;
        for (var i = 1; i < pts.Count; i++)
        {
            total += Dist(pts[i - 1], pts[i]);
        }

        var half = total * 0.5f;
        var acc = 0f;
        for (var i = 1; i < pts.Count; i++)
        {
            var seg = Dist(pts[i - 1], pts[i]);
            if (acc + seg >= half && seg > 0.001f)
            {
                var t = (half - acc) / seg;
                return new ChartPoint(
                    pts[i - 1].X + ((pts[i].X - pts[i - 1].X) * t),
                    pts[i - 1].Y + ((pts[i].Y - pts[i - 1].Y) * t));
            }

            acc += seg;
        }

        return pts[pts.Count / 2];
    }

    private static float Dist(ChartPoint a, ChartPoint b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        return MathF.Sqrt((dx * dx) + (dy * dy));
    }

    private static void RefreshLayerOrders(List<WorkNode>[] layers)
    {
        for (var r = 0; r < layers.Length; r++)
        {
            for (var i = 0; i < layers[r].Count; i++)
            {
                layers[r][i].Order = i;
            }
        }
    }

    private sealed class WorkNode(string id, float w, float h, string? subgraphId, bool isDummy, int originalIndex)
    {
        public string Id { get; } = id;

        public float W { get; } = w;

        public float H { get; } = h;

        public string? SubgraphId { get; } = subgraphId;

        public bool IsDummy { get; } = isDummy;

        public int OriginalIndex { get; } = originalIndex;

        public int Rank { get; set; }

        public int Order { get; set; }

        public float X { get; set; }

        public float Y { get; set; }
    }

    private sealed class WorkEdge(LayoutEdgeInput original, WorkNode src, WorkNode tgt)
    {
        public LayoutEdgeInput Original { get; } = original;

        public WorkNode EffectiveSource { get; set; } = src;

        public WorkNode EffectiveTarget { get; set; } = tgt;

        public bool IsReversed { get; set; }

        public List<WorkNode> DummyChain { get; } = [];
    }
}
