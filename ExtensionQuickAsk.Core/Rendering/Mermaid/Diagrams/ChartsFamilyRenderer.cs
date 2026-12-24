using System.Globalization;
using System.Text.RegularExpressions;
using ExtensionQuickAsk.Core.Charts;

namespace ExtensionQuickAsk.Core.Rendering.Mermaid;

/// <summary>
/// Parsers and Fluent Direct2D renderers for all 10 Family E quantitative charts:
/// pie, gantt, quadrantChart, xychart, sankey (d3-sankey relaxation), radar,
/// treemap (squarify), venn, wardley, and cynefin (Spec §5.3).
/// </summary>
public static partial class ChartsFamilyRenderer
{
    public static MermaidDiagramCanvasOutput ParseAndRender(
        MermaidDetectionResult detection,
        MermaidFluentTheme theme,
        float dpiScale = 2.0f)
    {
        return detection.CanonicalType switch
        {
            "pie" => RenderPie(detection.BodyWithoutDirectivesAndAcc, detection.Config.Title, theme, dpiScale),
            "gantt" => RenderGantt(detection.BodyWithoutDirectivesAndAcc, detection.Config.Title, theme, dpiScale),
            "quadrantChart" => RenderQuadrant(detection.BodyWithoutDirectivesAndAcc, detection.Config.Title, theme, dpiScale),
            "xychart" => RenderXyChart(detection.BodyWithoutDirectivesAndAcc, detection.Config.Title, theme, dpiScale),
            "sankey" => RenderSankey(detection.BodyWithoutDirectivesAndAcc, detection.Config.Title, theme, dpiScale),
            "radar" => RenderRadar(detection.BodyWithoutDirectivesAndAcc, detection.Config.Title, theme, dpiScale),
            "treemap" => RenderTreemap(detection.BodyWithoutDirectivesAndAcc, detection.Config.Title, theme, dpiScale),
            "venn" => RenderVenn(detection.BodyWithoutDirectivesAndAcc, detection.Config.Title, theme, dpiScale),
            "wardley" => RenderWardley(detection.BodyWithoutDirectivesAndAcc, detection.Config.Title, theme, dpiScale),
            "cynefin" => RenderCynefin(detection.BodyWithoutDirectivesAndAcc, detection.Config.Title, theme, dpiScale),
            _ => throw new MermaidParseException(1, $"Unsupported chart diagram type '{detection.CanonicalType}'."),
        };
    }

    // =========================================================================
    // 1. Pie Chart
    // =========================================================================

    private static MermaidDiagramCanvasOutput RenderPie(string body, string? defaultTitle, MermaidFluentTheme theme, float dpiScale)
    {
        var title = defaultTitle;
        var showData = false;
        var slices = new List<(string Label, double Value)>();

        foreach (var raw in body.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("%%", StringComparison.Ordinal))
            {
                continue;
            }

            if (line.StartsWith("pie", StringComparison.OrdinalIgnoreCase))
            {
                showData = line.Contains("showData", StringComparison.OrdinalIgnoreCase);
                var tIdx = line.IndexOf("title ", StringComparison.OrdinalIgnoreCase);
                if (tIdx >= 0)
                {
                    title = line[(tIdx + 6)..].Trim();
                }

                continue;
            }

            if (line.StartsWith("title ", StringComparison.OrdinalIgnoreCase))
            {
                title = line["title ".Length..].Trim();
                continue;
            }

            var m = PieSliceRegex().Match(line);
            if (m.Success && double.TryParse(m.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var val) && val > 0)
            {
                slices.Add((m.Groups[1].Value.Trim(), val));
            }
        }

        if (slices.Count == 0)
        {
            throw new MermaidParseException(1, "No data slices found in pie chart.");
        }

        var total = slices.Sum(static s => s.Value);
        const float radius = 112f;
        var titleH = string.IsNullOrWhiteSpace(title) ? 0f : 34f;
        var legendW = 220f;
        var totalW = (radius * 2f) + legendW + 84f;
        var totalH = Math.Max((radius * 2f) + titleH + 48f, (slices.Count * 28f) + titleH + 56f);
        var (scale, outW, outH) = SequenceAndGridFamilyRenderer.FitCanvasSize(totalW, totalH);

        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(outW, outH, dpiScale);
        canvas.Clear(theme.CanvasBackground);
        canvas.Save();
        if (scale < 0.999f)
        {
            canvas.Scale(scale, scale);
        }

        var titleFont = new ChartFont("Segoe UI", theme.BaseFontSize + 2.5f, Bold: true);
        var lblFont = new ChartFont("Segoe UI", 11.5f, Bold: false);
        var pctFont = new ChartFont("Segoe UI", 11f, Bold: true);

        if (!string.IsNullOrWhiteSpace(title))
        {
            canvas.DrawText(title!, totalW * 0.5f, 12f, titleFont, theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Top);
        }

        var cx = 36f + radius;
        var cy = titleH + ((totalH - titleH) * 0.5f);
        var startDeg = -90.0;

        for (var i = 0; i < slices.Count; i++)
        {
            var (label, val) = slices[i];
            var frac = val / total;
            var sweep = frac * 360.0;
            var color = theme.CategoricalPalette[i % theme.CategoricalPalette.Count];

            if (slices.Count == 1)
            {
                canvas.DrawCircle(new ChartPoint(cx, cy), radius, color, new ChartStrokeStyle(theme.CanvasBackground, 2f));
            }
            else
            {
                var endDeg = startDeg + sweep;
                var a1 = startDeg * Math.PI / 180.0;
                var a2 = endDeg * Math.PI / 180.0;
                var x1 = cx + (float)(radius * Math.Cos(a1));
                var y1 = cy + (float)(radius * Math.Sin(a1));
                var x2 = cx + (float)(radius * Math.Cos(a2));
                var y2 = cy + (float)(radius * Math.Sin(a2));

                var path = new DiagramPath()
                    .MoveTo(cx, cy)
                    .LineTo(x1, y1)
                    .ArcTo(x2, y2, radius, radius, isLargeArc: sweep > 180.0, sweepClockwise: true)
                    .Close();
                canvas.FillPath(path, color);
                canvas.StrokePath(path, new DiagramStrokeStyle(theme.CanvasBackground, 1.8f));
            }

            if (frac >= 0.06)
            {
                var midRad = (startDeg + (sweep * 0.5)) * Math.PI / 180.0;
                var px = cx + (float)(radius * 0.64 * Math.Cos(midRad));
                var py = cy + (float)(radius * 0.64 * Math.Sin(midRad));
                var pctText = string.Create(CultureInfo.InvariantCulture, $"{Math.Round(frac * 100):0}%");
                canvas.DrawText(pctText, px, py, pctFont, ChartColor.White, ChartTextAlign.Center, ChartVerticalAlign.Middle);
            }

            // Legend entry
            var lx = cx + radius + 34f;
            var ly = titleH + 34f + (i * 26f);
            canvas.FillRoundedRect(new ChartRect(lx, ly - 6f, 12f, 12f), ChartCornerRadius.Uniform(3f), color);
            var legendText = showData
                ? string.Create(CultureInfo.InvariantCulture, $"{label} ({val:0.##})")
                : string.Create(CultureInfo.InvariantCulture, $"{label} ({frac * 100:0.#}%)");
            canvas.DrawText(legendText, lx + 18f, ly, lblFont, theme.TextPrimary, ChartTextAlign.Left, ChartVerticalAlign.Middle);

            startDeg += sweep;
        }

        canvas.Restore();
        return new MermaidDiagramCanvasOutput(canvas.EncodePng(), outW, outH, slices.Count, 0);
    }

    // =========================================================================
    // 2. Gantt Chart
    // =========================================================================

    private sealed record GanttTask(string Id, string Label, string Section, double StartDay, double DurationDays, string Status);

    private static MermaidDiagramCanvasOutput RenderGantt(string body, string? defaultTitle, MermaidFluentTheme theme, float dpiScale)
    {
        var title = defaultTitle;
        var currentSection = "Schedule";
        var tasks = new List<GanttTask>();
        var endById = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        DateTime? epoch = null;
        var cursorDay = 0.0;
        var autoIdx = 0;

        foreach (var raw in body.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("%%", StringComparison.Ordinal) ||
                line.StartsWith("gantt", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("dateFormat", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("axisFormat", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("excludes", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("todayMarker", StringComparison.OrdinalIgnoreCase))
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

            var colon = line.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            var label = line[..colon].Trim();
            var tokens = line[(colon + 1)..].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            autoIdx++;
            var id = string.Create(CultureInfo.InvariantCulture, $"t{autoIdx}");
            var status = "normal";
            var startDay = cursorDay;
            var duration = 2.0;

            foreach (var tok in tokens)
            {
                var lower = tok.ToLowerInvariant();
                if (lower is "done" or "active" or "crit" or "milestone")
                {
                    status = lower;
                }
                else if (lower.StartsWith("after ", StringComparison.Ordinal))
                {
                    var depId = tok["after ".Length..].Trim().Split(' ')[0];
                    if (endById.TryGetValue(depId, out var depEnd))
                    {
                        startDay = depEnd;
                    }
                }
                else if (DateTime.TryParse(tok, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
                {
                    epoch ??= dt;
                    var offset = (dt - epoch.Value).TotalDays;
                    if (offset < 0)
                    {
                        var shift = -offset;
                        epoch = dt;
                        for (var k = 0; k < tasks.Count; k++)
                        {
                            tasks[k] = tasks[k] with { StartDay = tasks[k].StartDay + shift };
                        }

                        foreach (var k in endById.Keys.ToList())
                        {
                            endById[k] += shift;
                        }

                        offset = 0;
                    }

                    startDay = offset;
                }
                else if (TryParseGanttDuration(tok, out var d))
                {
                    duration = d;
                }
                else if (!tok.Contains(' ', StringComparison.Ordinal))
                {
                    id = tok;
                }
            }

            if (status == "milestone")
            {
                duration = 0.25;
            }

            tasks.Add(new GanttTask(id, label, currentSection, startDay, duration, status));
            endById[id] = startDay + duration;
            cursorDay = startDay + duration;
        }

        if (tasks.Count == 0)
        {
            throw new MermaidParseException(1, "No tasks found in gantt diagram.");
        }

        var maxDay = Math.Max(1.0, tasks.Max(static t => t.StartDay + t.DurationDays));
        var leftW = 190f;
        var chartW = Math.Clamp((float)(maxDay * 34.0), 340f, 960f);
        var rowH = 34f;
        var titleH = string.IsNullOrWhiteSpace(title) ? 0f : 32f;
        var axisH = 26f;
        var totalW = leftW + chartW + 32f;
        var totalH = titleH + axisH + (tasks.Count * rowH) + 32f;
        var (scale, outW, outH) = SequenceAndGridFamilyRenderer.FitCanvasSize(totalW, totalH);

        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(outW, outH, dpiScale);
        canvas.Clear(theme.CanvasBackground);
        canvas.Save();
        if (scale < 0.999f)
        {
            canvas.Scale(scale, scale);
        }

        var smallFont = new ChartFont("Segoe UI", 10.5f, Bold: false);
        var boldFont = new ChartFont("Segoe UI", 11f, Bold: true);
        if (!string.IsNullOrWhiteSpace(title))
        {
            canvas.DrawText(title!, totalW * 0.5f, 10f, new ChartFont("Segoe UI", theme.BaseFontSize + 2f, Bold: true), theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Top);
        }

        var topY = 14f + titleH + axisH;
        var gridTicks = Math.Clamp((int)Math.Ceiling(maxDay), 4, 10);
        for (var g = 0; g <= gridTicks; g++)
        {
            var frac = g / (float)gridTicks;
            var gx = leftW + (frac * chartW);
            canvas.DrawLine(new ChartPoint(gx, topY - 4f), new ChartPoint(gx, topY + (tasks.Count * rowH)), new ChartStrokeStyle(theme.SubgraphStroke, 1f, [3f, 4f]));
            var dayVal = maxDay * frac;
            var tickLabel = epoch is { } ep
                ? ep.AddDays(dayVal).ToString("MM-dd", CultureInfo.InvariantCulture)
                : string.Create(CultureInfo.InvariantCulture, $"D{Math.Round(dayVal):0}");
            canvas.DrawText(tickLabel, gx, topY - 18f, smallFont, theme.TextMuted, ChartTextAlign.Center, ChartVerticalAlign.Top);
        }

        var sections = tasks.Select(static t => t.Section).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        for (var i = 0; i < tasks.Count; i++)
        {
            var t = tasks[i];
            var ry = topY + (i * rowH);
            if (i % 2 == 1)
            {
                canvas.FillRoundedRect(new ChartRect(14f, ry, totalW - 28f, rowH), ChartCornerRadius.Uniform(3f), theme.SubgraphFill);
            }

            canvas.DrawText(Truncate(t.Label, 24), leftW - 10f, ry + (rowH * 0.5f), smallFont, theme.TextPrimary, ChartTextAlign.Right, ChartVerticalAlign.Middle);

            var secIdx = sections.FindIndex(s => string.Equals(s, t.Section, StringComparison.OrdinalIgnoreCase));
            var barColor = t.Status switch
            {
                "crit" => theme.ErrorStroke,
                "done" => theme.TextMuted,
                "active" => theme.PrimaryAccent,
                _ => theme.CategoricalPalette[secIdx % theme.CategoricalPalette.Count],
            };

            var bx = leftW + (float)((t.StartDay / maxDay) * chartW);
            var bw = Math.Max(8f, (float)((t.DurationDays / maxDay) * chartW));
            if (t.Status == "milestone")
            {
                var cy = ry + (rowH * 0.5f);
                ChartPoint[] d = [new(bx, cy - 8f), new(bx + 8f, cy), new(bx, cy + 8f), new(bx - 8f, cy)];
                canvas.FillPolygon(d, theme.PrimaryAccent);
            }
            else
            {
                var bar = new ChartRect(bx, ry + 6f, bw, rowH - 12f);
                canvas.FillRoundedRect(bar, ChartCornerRadius.Uniform(4f), MermaidFluentTheme.Blend(theme.NodeFill, barColor, 0.72f));
                canvas.StrokeRoundedRect(bar, ChartCornerRadius.Uniform(4f), new ChartStrokeStyle(barColor, 1.2f));
                if (bw > 44f)
                {
                    canvas.DrawText(Truncate(t.Id, 10), bar.CenterX, bar.CenterY, boldFont, ChartColor.White, ChartTextAlign.Center, ChartVerticalAlign.Middle);
                }
            }
        }

        canvas.Restore();
        return new MermaidDiagramCanvasOutput(canvas.EncodePng(), outW, outH, tasks.Count, 0);
    }

    // =========================================================================
    // 3. Quadrant Chart
    // =========================================================================

    private static MermaidDiagramCanvasOutput RenderQuadrant(string body, string? defaultTitle, MermaidFluentTheme theme, float dpiScale)
    {
        var title = defaultTitle;
        var xLeft = "Low";
        var xRight = "High";
        var yBottom = "Low";
        var yTop = "High";
        var qLabels = new string[4] { "Quadrant 1", "Quadrant 2", "Quadrant 3", "Quadrant 4" };
        var points = new List<(string Label, double X, double Y)>();

        foreach (var raw in body.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("%%", StringComparison.Ordinal) ||
                line.StartsWith("quadrantChart", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (line.StartsWith("title ", StringComparison.OrdinalIgnoreCase))
            {
                title = line["title ".Length..].Trim();
                continue;
            }

            if (line.StartsWith("x-axis ", StringComparison.OrdinalIgnoreCase))
            {
                var parts = line["x-axis ".Length..].Split("-->", StringSplitOptions.TrimEntries);
                xLeft = parts[0];
                xRight = parts.Length > 1 ? parts[1] : string.Empty;
                continue;
            }

            if (line.StartsWith("y-axis ", StringComparison.OrdinalIgnoreCase))
            {
                var parts = line["y-axis ".Length..].Split("-->", StringSplitOptions.TrimEntries);
                yBottom = parts[0];
                yTop = parts.Length > 1 ? parts[1] : string.Empty;
                continue;
            }

            if (line.StartsWith("quadrant-", StringComparison.OrdinalIgnoreCase) && line.Length > 10 &&
                int.TryParse(line.AsSpan(9, 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var qNum) && qNum is >= 1 and <= 4)
            {
                qLabels[qNum - 1] = line[10..].Trim();
                continue;
            }

            var pm = QuadrantPointRegex().Match(line);
            if (pm.Success &&
                double.TryParse(pm.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var px) &&
                double.TryParse(pm.Groups[3].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var py))
            {
                points.Add((pm.Groups[1].Value.Trim(), Math.Clamp(px, 0.0, 1.0), Math.Clamp(py, 0.0, 1.0)));
            }
        }

        const float totalW = 580f;
        const float totalH = 440f;
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas((int)totalW, (int)totalH, dpiScale);
        canvas.Clear(theme.CanvasBackground);

        var titleFont = new ChartFont("Segoe UI", theme.BaseFontSize + 2f, Bold: true);
        var labelFont = new ChartFont("Segoe UI", 11f, Bold: false);
        var qFont = new ChartFont("Segoe UI", 11.5f, Bold: true);

        if (!string.IsNullOrWhiteSpace(title))
        {
            canvas.DrawText(title!, totalW * 0.5f, 12f, titleFont, theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Top);
        }

        var plot = new ChartRect(68f, 44f, totalW - 104f, totalH - 96f);
        var hw = plot.Width * 0.5f;
        var hh = plot.Height * 0.5f;

        // Q2 (top-left), Q1 (top-right), Q3 (bottom-left), Q4 (bottom-right)
        var qRects = new[]
        {
            new ChartRect(plot.Left + hw, plot.Top, hw, hh),           // Q1
            new ChartRect(plot.Left, plot.Top, hw, hh),                // Q2
            new ChartRect(plot.Left, plot.Top + hh, hw, hh),           // Q3
            new ChartRect(plot.Left + hw, plot.Top + hh, hw, hh),      // Q4
        };

        for (var q = 0; q < 4; q++)
        {
            var tint = MermaidFluentTheme.Blend(theme.NodeFill, theme.CategoricalPalette[q], theme.IsDark ? 0.14f : 0.09f);
            canvas.FillRoundedRect(qRects[q], ChartCornerRadius.Uniform(2f), tint);
            canvas.DrawText(qLabels[q], qRects[q].CenterX, qRects[q].Top + 14f, qFont, theme.TextSecondary, ChartTextAlign.Center, ChartVerticalAlign.Top);
        }

        canvas.StrokeRoundedRect(plot, ChartCornerRadius.Uniform(6f), new ChartStrokeStyle(theme.NodeStroke, 1.3f));
        canvas.DrawLine(new ChartPoint(plot.CenterX, plot.Top), new ChartPoint(plot.CenterX, plot.Bottom), new ChartStrokeStyle(theme.SubgraphStroke, 1.2f, [4f, 4f]));
        canvas.DrawLine(new ChartPoint(plot.Left, plot.CenterY), new ChartPoint(plot.Right, plot.CenterY), new ChartStrokeStyle(theme.SubgraphStroke, 1.2f, [4f, 4f]));

        canvas.DrawText(xLeft, plot.Left + 8f, plot.Bottom + 14f, labelFont, theme.TextSecondary, ChartTextAlign.Left, ChartVerticalAlign.Top);
        canvas.DrawText(xRight, plot.Right - 8f, plot.Bottom + 14f, labelFont, theme.TextSecondary, ChartTextAlign.Right, ChartVerticalAlign.Top);
        canvas.DrawText(yTop, plot.Left - 10f, plot.Top + 10f, labelFont, theme.TextSecondary, ChartTextAlign.Right, ChartVerticalAlign.Top);
        canvas.DrawText(yBottom, plot.Left - 10f, plot.Bottom - 10f, labelFont, theme.TextSecondary, ChartTextAlign.Right, ChartVerticalAlign.Bottom);

        for (var i = 0; i < points.Count; i++)
        {
            var (lbl, px, py) = points[i];
            var cx = plot.Left + (float)(px * plot.Width);
            var cy = plot.Bottom - (float)(py * plot.Height);
            var col = theme.CategoricalPalette[i % theme.CategoricalPalette.Count];
            canvas.DrawCircle(new ChartPoint(cx, cy), 6f, col, new ChartStrokeStyle(theme.CanvasBackground, 1.8f));
            canvas.DrawText(lbl, cx, cy - 10f, labelFont, theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Bottom);
        }

        return new MermaidDiagramCanvasOutput(canvas.EncodePng(), (int)totalW, (int)totalH, points.Count, 0);
    }

    // =========================================================================
    // 4. XY Chart (`xychart-beta` / `xychart`)
    // =========================================================================

    private static MermaidDiagramCanvasOutput RenderXyChart(string body, string? defaultTitle, MermaidFluentTheme theme, float dpiScale)
    {
        var title = defaultTitle;
        var xLabels = new List<string>();
        string? yTitle = null;
        double? yMinOpt = null;
        double? yMaxOpt = null;
        var barSeries = new List<List<double>>();
        var lineSeries = new List<List<double>>();

        foreach (var raw in body.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("%%", StringComparison.Ordinal) ||
                line.StartsWith("xychart", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (line.StartsWith("title ", StringComparison.OrdinalIgnoreCase))
            {
                title = Unquote(line["title ".Length..].Trim());
                continue;
            }

            if (line.StartsWith("x-axis", StringComparison.OrdinalIgnoreCase))
            {
                var lb = line.IndexOf('[');
                var rb = line.LastIndexOf(']');
                if (lb >= 0 && rb > lb)
                {
                    xLabels = line[(lb + 1)..rb].Split(',', StringSplitOptions.TrimEntries).Select(Unquote).ToList();
                }

                continue;
            }

            if (line.StartsWith("y-axis", StringComparison.OrdinalIgnoreCase))
            {
                var rest = line["y-axis".Length..].Trim();
                var qMatch = QuotedStringRegex().Match(rest);
                if (qMatch.Success)
                {
                    yTitle = qMatch.Groups[1].Value;
                    rest = rest[(qMatch.Index + qMatch.Length)..].Trim();
                }

                var rangeParts = rest.Split("-->", StringSplitOptions.TrimEntries);
                if (rangeParts.Length == 2 &&
                    double.TryParse(rangeParts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var mn) &&
                    double.TryParse(rangeParts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var mx) && mx > mn)
                {
                    yMinOpt = mn;
                    yMaxOpt = mx;
                }

                continue;
            }

            if (line.StartsWith("bar", StringComparison.OrdinalIgnoreCase))
            {
                var vals = ParseNumberList(line);
                if (vals.Count > 0)
                {
                    barSeries.Add(vals);
                }

                continue;
            }

            if (line.StartsWith("line", StringComparison.OrdinalIgnoreCase))
            {
                var vals = ParseNumberList(line);
                if (vals.Count > 0)
                {
                    lineSeries.Add(vals);
                }
            }
        }

        var allVals = barSeries.SelectMany(static s => s).Concat(lineSeries.SelectMany(static s => s)).ToList();
        if (allVals.Count == 0)
        {
            throw new MermaidParseException(1, "No bar or line data found in xychart.");
        }

        var count = Math.Max(xLabels.Count, Math.Max(barSeries.DefaultIfEmpty([]).Max(static s => s.Count), lineSeries.DefaultIfEmpty([]).Max(static s => s.Count)));
        while (xLabels.Count < count)
        {
            xLabels.Add((xLabels.Count + 1).ToString(CultureInfo.InvariantCulture));
        }

        var yMin = yMinOpt ?? Math.Min(0.0, allVals.Min());
        var yMax = yMaxOpt ?? (allVals.Max() * 1.1);
        if (yMax <= yMin)
        {
            yMax = yMin + 10.0;
        }

        const float totalW = 640f;
        const float totalH = 380f;
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas((int)totalW, (int)totalH, dpiScale);
        canvas.Clear(theme.CanvasBackground);

        var titleFont = new ChartFont("Segoe UI", theme.BaseFontSize + 2f, Bold: true);
        var axisFont = new ChartFont("Segoe UI", 10.5f, Bold: false);
        if (!string.IsNullOrWhiteSpace(title))
        {
            canvas.DrawText(title!, totalW * 0.5f, 12f, titleFont, theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Top);
        }

        var plot = new ChartRect(68f, 46f, totalW - 96f, totalH - 94f);
        if (!string.IsNullOrWhiteSpace(yTitle))
        {
            canvas.DrawText(yTitle!, 14f, plot.Top - 16f, axisFont, theme.TextSecondary, ChartTextAlign.Left, ChartVerticalAlign.Top);
        }

        // Gridlines & Y labels
        const int yTicks = 5;
        for (var i = 0; i <= yTicks; i++)
        {
            var frac = i / (float)yTicks;
            var y = plot.Bottom - (frac * plot.Height);
            canvas.DrawLine(new ChartPoint(plot.Left, y), new ChartPoint(plot.Right, y), new ChartStrokeStyle(theme.SubgraphStroke, 1f, i == 0 ? null : [3f, 4f]));
            var v = yMin + (frac * (yMax - yMin));
            canvas.DrawText(string.Create(CultureInfo.InvariantCulture, $"{v:0.##}"), plot.Left - 8f, y, axisFont, theme.TextMuted, ChartTextAlign.Right, ChartVerticalAlign.Middle);
        }

        var slotW = plot.Width / Math.Max(1, count);
        var barGroupW = slotW * 0.68f;
        var singleBarW = barSeries.Count > 0 ? barGroupW / barSeries.Count : barGroupW;

        for (var i = 0; i < count; i++)
        {
            var cx = plot.Left + ((i + 0.5f) * slotW);
            canvas.DrawText(Truncate(xLabels[i], 10), cx, plot.Bottom + 10f, axisFont, theme.TextSecondary, ChartTextAlign.Center, ChartVerticalAlign.Top);

            for (var bi = 0; bi < barSeries.Count; bi++)
            {
                if (i >= barSeries[bi].Count)
                {
                    continue;
                }

                var v = barSeries[bi][i];
                var h = (float)(((v - yMin) / (yMax - yMin)) * plot.Height);
                var bx = cx - (barGroupW * 0.5f) + (bi * singleBarW) + 2f;
                var barRect = new ChartRect(bx, plot.Bottom - Math.Max(2f, h), Math.Max(4f, singleBarW - 4f), Math.Max(2f, h));
                var col = theme.CategoricalPalette[bi % theme.CategoricalPalette.Count];
                canvas.FillRoundedRect(barRect, ChartCornerRadius.Uniform(3f), col);
            }
        }

        for (var li = 0; li < lineSeries.Count; li++)
        {
            var col = theme.CategoricalPalette[(barSeries.Count + li) % theme.CategoricalPalette.Count];
            var pts = new List<ChartPoint>(lineSeries[li].Count);
            for (var i = 0; i < lineSeries[li].Count; i++)
            {
                var cx = plot.Left + ((i + 0.5f) * slotW);
                var cy = plot.Bottom - (float)(((lineSeries[li][i] - yMin) / (yMax - yMin)) * plot.Height);
                pts.Add(new ChartPoint(cx, cy));
            }

            if (pts.Count >= 2)
            {
                canvas.DrawPolyline(pts, new ChartStrokeStyle(col, 2.4f), smooth: true);
            }

            foreach (var p in pts)
            {
                canvas.DrawCircle(p, 4.5f, col, new ChartStrokeStyle(theme.CanvasBackground, 1.6f));
            }
        }

        return new MermaidDiagramCanvasOutput(canvas.EncodePng(), (int)totalW, (int)totalH, count, barSeries.Count + lineSeries.Count);
    }

    // =========================================================================
    // 5. Sankey Diagram (d3-sankey topological column + Gauss-Seidel relaxation)
    // =========================================================================

    private sealed class SankeyNode(string name)
    {
        public string Name { get; } = name;
        public int Column { get; set; }
        public double Value { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Height { get; set; }
        public float OutCursor { get; set; }
        public float InCursor { get; set; }
        public List<SankeyLink> OutLinks { get; } = [];
        public List<SankeyLink> InLinks { get; } = [];
    }

    private sealed record SankeyLink(SankeyNode Source, SankeyNode Target, double Value);

    private static MermaidDiagramCanvasOutput RenderSankey(string body, string? title, MermaidFluentTheme theme, float dpiScale)
    {
        var nodes = new Dictionary<string, SankeyNode>(StringComparer.Ordinal);
        var nodeList = new List<SankeyNode>();
        var links = new List<SankeyLink>();

        SankeyNode GetNode(string name)
        {
            if (!nodes.TryGetValue(name, out var n))
            {
                n = new SankeyNode(name);
                nodes[name] = n;
                nodeList.Add(n);
            }

            return n;
        }

        foreach (var raw in body.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("%%", StringComparison.Ordinal) ||
                line.StartsWith("sankey", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var parts = line.Split(',', StringSplitOptions.TrimEntries);
            if (parts.Length >= 3 &&
                double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var val) && val > 0)
            {
                var src = GetNode(Unquote(parts[0]));
                var tgt = GetNode(Unquote(parts[1]));
                if (src == tgt)
                {
                    continue;
                }

                var link = new SankeyLink(src, tgt, val);
                links.Add(link);
                src.OutLinks.Add(link);
                tgt.InLinks.Add(link);
            }
        }

        if (links.Count == 0)
        {
            throw new MermaidParseException(1, "No source,target,value flows found in sankey diagram.");
        }

        // Compute node values & topological column assignment (longest path from sources)
        foreach (var n in nodeList)
        {
            n.Value = Math.Max(n.InLinks.Sum(static l => l.Value), n.OutLinks.Sum(static l => l.Value));
        }

        var changed = true;
        var guard = 0;
        while (changed && guard++ < nodeList.Count + 2)
        {
            changed = false;
            foreach (var l in links)
            {
                if (l.Target.Column <= l.Source.Column)
                {
                    l.Target.Column = l.Source.Column + 1;
                    changed = true;
                }
            }
        }

        var maxCol = Math.Max(1, nodeList.Max(static n => n.Column));
        var columns = Enumerable.Range(0, maxCol + 1).Select(_ => new List<SankeyNode>()).ToArray();
        foreach (var n in nodeList)
        {
            columns[n.Column].Add(n);
        }

        const float padX = 28f;
        var titleH = string.IsNullOrWhiteSpace(title) ? 0f : 32f;
        var padTop = 22f + titleH;
        const float nodeW = 16f;
        const float nodeGap = 14f;
        var plotW = Math.Clamp((maxCol * 190f) + 120f, 520f, 1100f);
        const float plotH = 340f;
        var totalW = plotW + (padX * 2f);
        var totalH = plotH + padTop + 26f;

        // Compute global value->height scale factor ky
        var ky = double.MaxValue;
        for (var c = 0; c <= maxCol; c++)
        {
            var colSum = columns[c].Sum(static n => n.Value);
            var availH = Math.Max(40f, plotH - ((columns[c].Count - 1) * nodeGap));
            if (colSum > 0)
            {
                ky = Math.Min(ky, availH / colSum);
            }
        }

        for (var c = 0; c <= maxCol; c++)
        {
            var x = padX + (maxCol == 0 ? 0f : (c / (float)maxCol) * (plotW - nodeW));
            var y = padTop;
            foreach (var n in columns[c])
            {
                n.X = x;
                n.Y = y;
                n.Height = Math.Max(10f, (float)(n.Value * ky));
                y += n.Height + nodeGap;
            }
        }

        // Gauss-Seidel vertical relaxation (d3-sankey style)
        for (var iter = 0; iter < 16; iter++)
        {
            var alpha = MathF.Pow(0.99f, iter);
            for (var c = 1; c <= maxCol; c++)
            {
                foreach (var n in columns[c])
                {
                    if (n.InLinks.Count == 0)
                    {
                        continue;
                    }

                    var weighted = n.InLinks.Sum(l => (l.Source.Y + (l.Source.Height * 0.5)) * l.Value) / n.InLinks.Sum(static l => l.Value);
                    n.Y += (float)((weighted - (n.Y + (n.Height * 0.5))) * alpha * 0.5);
                }

                ResolveColumnCollisions(columns[c], padTop, padTop + plotH, nodeGap);
            }

            for (var c = maxCol - 1; c >= 0; c--)
            {
                foreach (var n in columns[c])
                {
                    if (n.OutLinks.Count == 0)
                    {
                        continue;
                    }

                    var weighted = n.OutLinks.Sum(l => (l.Target.Y + (l.Target.Height * 0.5)) * l.Value) / n.OutLinks.Sum(static l => l.Value);
                    n.Y += (float)((weighted - (n.Y + (n.Height * 0.5))) * alpha * 0.5);
                }

                ResolveColumnCollisions(columns[c], padTop, padTop + plotH, nodeGap);
            }
        }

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

        var colorByNode = new Dictionary<SankeyNode, ChartColor>();
        for (var i = 0; i < nodeList.Count; i++)
        {
            colorByNode[nodeList[i]] = theme.CategoricalPalette[i % theme.CategoricalPalette.Count];
        }

        // Draw translucent cubic Bezier flow ribbons
        foreach (var l in links.OrderBy(static lk => lk.Source.Y).ThenBy(static lk => lk.Target.Y))
        {
            var thick = Math.Max(2f, (float)(l.Value * ky));
            var x0 = l.Source.X + nodeW;
            var y0 = l.Source.Y + l.Source.OutCursor;
            var x1 = l.Target.X;
            var y1 = l.Target.Y + l.Target.InCursor;
            l.Source.OutCursor += thick;
            l.Target.InCursor += thick;

            var midX = (x0 + x1) * 0.5f;
            var ribbon = new DiagramPath()
                .MoveTo(x0, y0)
                .CubicTo(midX, y0, midX, y1, x1, y1)
                .LineTo(x1, y1 + thick)
                .CubicTo(midX, y1 + thick, midX, y0 + thick, x0, y0 + thick)
                .Close();
            var baseCol = colorByNode[l.Source];
            canvas.FillPath(ribbon, new ChartColor(theme.IsDark ? (byte)96 : (byte)84, baseCol.R, baseCol.G, baseCol.B));
        }

        // Draw node bars & labels
        var labelFont = new ChartFont("Segoe UI", 11f, Bold: false);
        foreach (var n in nodeList)
        {
            var col = colorByNode[n];
            var rect = new ChartRect(n.X, n.Y, nodeW, n.Height);
            canvas.FillRoundedRect(rect, ChartCornerRadius.Uniform(3f), col);
            var isRightEdge = n.Column == maxCol;
            var lx = isRightEdge ? rect.Left - 8f : rect.Right + 8f;
            var align = isRightEdge ? ChartTextAlign.Right : ChartTextAlign.Left;
            canvas.DrawText(string.Create(CultureInfo.InvariantCulture, $"{n.Name} ({n.Value:0.##})"), lx, rect.CenterY, labelFont, theme.TextPrimary, align, ChartVerticalAlign.Middle);
        }

        canvas.Restore();
        return new MermaidDiagramCanvasOutput(canvas.EncodePng(), outW, outH, nodeList.Count, links.Count);
    }

    private static void ResolveColumnCollisions(List<SankeyNode> col, float minY, float maxY, float gap)
    {
        col.Sort(static (a, b) => a.Y.CompareTo(b.Y));
        var y = minY;
        for (var i = 0; i < col.Count; i++)
        {
            if (col[i].Y < y)
            {
                col[i].Y = y;
            }

            y = col[i].Y + col[i].Height + gap;
        }

        var overflow = y - gap - maxY;
        if (overflow > 0f && col.Count > 0)
        {
            col[^1].Y = Math.Max(minY, col[^1].Y - overflow);
            for (var i = col.Count - 2; i >= 0; i--)
            {
                var maxAllowed = col[i + 1].Y - gap - col[i].Height;
                if (col[i].Y > maxAllowed)
                {
                    col[i].Y = Math.Max(minY, maxAllowed);
                }
            }
        }
    }

    // =========================================================================
    // 6. Radar Chart (`radar-beta` / `radar`)
    // =========================================================================

    private static MermaidDiagramCanvasOutput RenderRadar(string body, string? defaultTitle, MermaidFluentTheme theme, float dpiScale)
    {
        var title = defaultTitle;
        var axes = new List<string>();
        var curves = new List<(string Label, List<double> Values)>();
        double? maxValOpt = null;

        foreach (var raw in body.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("%%", StringComparison.Ordinal) ||
                line.StartsWith("radar", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (line.StartsWith("title ", StringComparison.OrdinalIgnoreCase))
            {
                title = Unquote(line["title ".Length..].Trim());
                continue;
            }

            if (line.StartsWith("max ", StringComparison.OrdinalIgnoreCase) &&
                double.TryParse(line["max ".Length..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var mx))
            {
                maxValOpt = mx;
                continue;
            }

            if (line.StartsWith("axis ", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var a in line["axis ".Length..].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    var br = a.IndexOf('[');
                    axes.Add(br >= 0 && a.EndsWith(']') ? Unquote(a[(br + 1)..^1]) : Unquote(a));
                }

                continue;
            }

            if (line.StartsWith("curve ", StringComparison.OrdinalIgnoreCase))
            {
                var rest = line["curve ".Length..].Trim();
                var lb = rest.IndexOf('{');
                var rb = rest.LastIndexOf('}');
                if (lb > 0 && rb > lb)
                {
                    var namePart = rest[..lb].Trim();
                    var br = namePart.IndexOf('[');
                    var label = br >= 0 && namePart.EndsWith(']') ? Unquote(namePart[(br + 1)..^1]) : namePart;
                    var vals = rest[(lb + 1)..rb]
                        .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                        .Select(static s =>
                        {
                            var colon = s.IndexOf(':');
                            var numStr = colon >= 0 ? s[(colon + 1)..].Trim() : s;
                            return double.TryParse(numStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0.0;
                        })
                        .ToList();
                    curves.Add((label, vals));
                }
            }
        }

        if (axes.Count < 3 || curves.Count == 0)
        {
            throw new MermaidParseException(1, "Radar chart requires at least 3 axes and 1 curve.");
        }

        var maxVal = maxValOpt ?? Math.Max(1.0, curves.SelectMany(static c => c.Values).Max());
        const float totalW = 580f;
        const float totalH = 420f;
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas((int)totalW, (int)totalH, dpiScale);
        canvas.Clear(theme.CanvasBackground);

        var titleFont = new ChartFont("Segoe UI", theme.BaseFontSize + 2f, Bold: true);
        var lblFont = new ChartFont("Segoe UI", 11f, Bold: false);
        if (!string.IsNullOrWhiteSpace(title))
        {
            canvas.DrawText(title!, totalW * 0.5f, 12f, titleFont, theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Top);
        }

        var cx = 225f;
        var cy = 224f;
        var radius = 142f;
        var n = axes.Count;

        // Concentric polygonal web
        for (var ring = 1; ring <= 4; ring++)
        {
            var rr = radius * (ring / 4f);
            var ringPts = new ChartPoint[n];
            for (var i = 0; i < n; i++)
            {
                var ang = (-Math.PI * 0.5) + (i * 2.0 * Math.PI / n);
                ringPts[i] = new ChartPoint(cx + (float)(rr * Math.Cos(ang)), cy + (float)(rr * Math.Sin(ang)));
            }

            canvas.StrokePolygon(ringPts, new DiagramStrokeStyle(theme.SubgraphStroke, 1f));
        }

        // Spokes & axis labels
        for (var i = 0; i < n; i++)
        {
            var ang = (-Math.PI * 0.5) + (i * 2.0 * Math.PI / n);
            var ex = cx + (float)(radius * Math.Cos(ang));
            var ey = cy + (float)(radius * Math.Sin(ang));
            canvas.DrawLine(new ChartPoint(cx, cy), new ChartPoint(ex, ey), new ChartStrokeStyle(theme.SubgraphStroke, 1f));
            var lx = cx + (float)((radius + 20f) * Math.Cos(ang));
            var ly = cy + (float)((radius + 20f) * Math.Sin(ang));
            canvas.DrawText(axes[i], lx, ly, lblFont, theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Middle);
        }

        // Data polygons + legend
        for (var ci = 0; ci < curves.Count; ci++)
        {
            var (label, vals) = curves[ci];
            var col = theme.CategoricalPalette[ci % theme.CategoricalPalette.Count];
            var pts = new ChartPoint[n];
            for (var i = 0; i < n; i++)
            {
                var v = i < vals.Count ? vals[i] : 0.0;
                var rr = radius * (float)Math.Clamp(v / maxVal, 0.0, 1.0);
                var ang = (-Math.PI * 0.5) + (i * 2.0 * Math.PI / n);
                pts[i] = new ChartPoint(cx + (float)(rr * Math.Cos(ang)), cy + (float)(rr * Math.Sin(ang)));
            }

            canvas.FillPolygon(pts, new ChartColor(theme.IsDark ? (byte)76 : (byte)58, col.R, col.G, col.B));
            canvas.StrokePolygon(pts, new DiagramStrokeStyle(col, 2.2f));
            foreach (var p in pts)
            {
                canvas.DrawCircle(p, 3.8f, col);
            }

            var ly = 72f + (ci * 26f);
            canvas.FillRoundedRect(new ChartRect(420f, ly - 6f, 12f, 12f), ChartCornerRadius.Uniform(3f), col);
            canvas.DrawText(Truncate(label, 18), 438f, ly, lblFont, theme.TextPrimary, ChartTextAlign.Left, ChartVerticalAlign.Middle);
        }

        return new MermaidDiagramCanvasOutput(canvas.EncodePng(), (int)totalW, (int)totalH, n, curves.Count);
    }

    // =========================================================================
    // 7. Treemap (`treemap-beta` / `treemap` — squarify layout)
    // =========================================================================

    private sealed class TreemapNode(string name, double weight, int indent)
    {
        public string Name { get; } = name;
        public double OwnWeight { get; } = weight;
        public int Indent { get; } = indent;
        public List<TreemapNode> Children { get; } = [];
        public double TotalWeight => Children.Count == 0 ? Math.Max(0.1, OwnWeight) : Children.Sum(static c => c.TotalWeight);
    }

    private static MermaidDiagramCanvasOutput RenderTreemap(string body, string? title, MermaidFluentTheme theme, float dpiScale)
    {
        var root = new TreemapNode(title ?? "Treemap", 0, -1);
        var stack = new Stack<TreemapNode>();
        stack.Push(root);

        foreach (var raw in body.Split('\n'))
        {
            var trimmed = raw.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("%%", StringComparison.Ordinal) ||
                trimmed.StartsWith("treemap", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var indent = raw.Length - raw.TrimStart(' ', '\t').Length;
            var colon = trimmed.LastIndexOf(':');
            string name;
            var weight = 1.0;
            if (colon > 0 && double.TryParse(trimmed[(colon + 1)..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedW))
            {
                name = Unquote(trimmed[..colon].Trim());
                weight = Math.Max(0.1, parsedW);
            }
            else
            {
                name = Unquote(trimmed);
            }

            while (stack.Count > 1 && stack.Peek().Indent >= indent)
            {
                stack.Pop();
            }

            var node = new TreemapNode(name, weight, indent);
            stack.Peek().Children.Add(node);
            stack.Push(node);
        }

        if (root.Children.Count == 0)
        {
            throw new MermaidParseException(1, "No items found in treemap diagram.");
        }

        const float totalW = 640f;
        const float totalH = 420f;
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas((int)totalW, (int)totalH, dpiScale);
        canvas.Clear(theme.CanvasBackground);

        var titleH = string.IsNullOrWhiteSpace(title) ? 0f : 30f;
        if (!string.IsNullOrWhiteSpace(title))
        {
            canvas.DrawText(title!, totalW * 0.5f, 10f, new ChartFont("Segoe UI", theme.BaseFontSize + 2f, Bold: true), theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Top);
        }

        var count = 0;
        void DrawSquarified(List<TreemapNode> items, ChartRect bounds, int depth, int colorBase)
        {
            var sorted = items.OrderByDescending(static x => x.TotalWeight).ToList();
            var remRect = bounds;
            var remainingTotal = sorted.Sum(static x => x.TotalWeight);
            var idx = 0;
            while (idx < sorted.Count && remRect.Width > 4f && remRect.Height > 4f && remainingTotal > 0)
            {
                var item = sorted[idx];
                var frac = (float)(item.TotalWeight / remainingTotal);
                ChartRect cell;
                if (remRect.Width >= remRect.Height)
                {
                    var w = remRect.Width * frac;
                    cell = new ChartRect(remRect.Left, remRect.Top, w, remRect.Height);
                    remRect = new ChartRect(remRect.Left + w, remRect.Top, remRect.Width - w, remRect.Height);
                }
                else
                {
                    var h = remRect.Height * frac;
                    cell = new ChartRect(remRect.Left, remRect.Top, remRect.Width, h);
                    remRect = new ChartRect(remRect.Left, remRect.Top + h, remRect.Width, remRect.Height - h);
                }

                remainingTotal -= item.TotalWeight;
                count++;
                var col = theme.CategoricalPalette[(depth == 0 ? idx : colorBase) % theme.CategoricalPalette.Count];
                var insetRect = new ChartRect(cell.Left + 2f, cell.Top + 2f, Math.Max(2f, cell.Width - 4f), Math.Max(2f, cell.Height - 4f));
                var fill = MermaidFluentTheme.Blend(theme.NodeFill, col, depth == 0 ? 0.24f : 0.36f);
                canvas.FillRoundedRect(insetRect, ChartCornerRadius.Uniform(5f), fill);
                canvas.StrokeRoundedRect(insetRect, ChartCornerRadius.Uniform(5f), new ChartStrokeStyle(col, 1.3f));

                if (item.Children.Count > 0 && insetRect.Width > 36f && insetRect.Height > 36f)
                {
                    canvas.DrawText(Truncate(item.Name, (int)(insetRect.Width / 7.5f)), insetRect.Left + 6f, insetRect.Top + 4f, new ChartFont("Segoe UI", 10.5f, Bold: true), theme.TextPrimary, ChartTextAlign.Left, ChartVerticalAlign.Top);
                    var inner = new ChartRect(insetRect.Left + 4f, insetRect.Top + 22f, insetRect.Width - 8f, insetRect.Height - 26f);
                    DrawSquarified(item.Children, inner, depth + 1, idx);
                }
                else if (insetRect.Width > 28f && insetRect.Height > 22f)
                {
                    var lbl = string.Create(CultureInfo.InvariantCulture, $"{item.Name} ({item.TotalWeight:0.##})");
                    canvas.DrawText(Truncate(lbl, Math.Max(4, (int)(insetRect.Width / 7f))), insetRect.CenterX, insetRect.CenterY, new ChartFont("Segoe UI", 10.5f, Bold: false), theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Middle);
                }

                idx++;
            }
        }

        DrawSquarified(root.Children, new ChartRect(18f, 16f + titleH, totalW - 36f, totalH - 32f - titleH), 0, 0);
        return new MermaidDiagramCanvasOutput(canvas.EncodePng(), (int)totalW, (int)totalH, count, 0);
    }

    // =========================================================================
    // 8. Venn Diagram (`venn-beta` / `venn`)
    // =========================================================================

    private static MermaidDiagramCanvasOutput RenderVenn(string body, string? defaultTitle, MermaidFluentTheme theme, float dpiScale)
    {
        var title = defaultTitle;
        var sets = new List<(string Id, string Label, double Size)>();
        var unions = new List<(List<string> Ids, string Label)>();

        foreach (var raw in body.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("%%", StringComparison.Ordinal) ||
                line.StartsWith("venn", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (line.StartsWith("title ", StringComparison.OrdinalIgnoreCase))
            {
                title = Unquote(line["title ".Length..].Trim());
                continue;
            }

            if (line.StartsWith("set ", StringComparison.OrdinalIgnoreCase))
            {
                var rest = line["set ".Length..].Trim();
                var colon = rest.LastIndexOf(':');
                var size = 10.0;
                if (colon > 0 && double.TryParse(rest[(colon + 1)..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var sz))
                {
                    size = sz;
                    rest = rest[..colon].Trim();
                }

                var br = rest.IndexOf('[');
                var id = br > 0 ? rest[..br].Trim() : rest;
                var label = br > 0 && rest.EndsWith(']') ? Unquote(rest[(br + 1)..^1]) : id;
                sets.Add((id, label, size));
                continue;
            }

            if (line.StartsWith("union ", StringComparison.OrdinalIgnoreCase))
            {
                var rest = line["union ".Length..].Trim();
                var colon = rest.LastIndexOf(':');
                if (colon > 0)
                {
                    rest = rest[..colon].Trim();
                }

                var br = rest.IndexOf('[');
                var idsPart = br > 0 ? rest[..br].Trim() : rest;
                var label = br > 0 && rest.EndsWith(']') ? Unquote(rest[(br + 1)..^1]) : idsPart;
                var ids = idsPart.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
                unions.Add((ids, label));
            }
        }

        if (sets.Count == 0)
        {
            throw new MermaidParseException(1, "No sets found in venn diagram.");
        }

        const float totalW = 540f;
        const float totalH = 380f;
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas((int)totalW, (int)totalH, dpiScale);
        canvas.Clear(theme.CanvasBackground);

        if (!string.IsNullOrWhiteSpace(title))
        {
            canvas.DrawText(title!, totalW * 0.5f, 12f, new ChartFont("Segoe UI", theme.BaseFontSize + 2f, Bold: true), theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Top);
        }

        var centers = new Dictionary<string, ChartPoint>(StringComparer.Ordinal);
        var cx = totalW * 0.5f;
        var cy = (totalH * 0.5f) + 12f;
        const float r = 104f;
        var count = Math.Min(sets.Count, 3);
        for (var i = 0; i < count; i++)
        {
            ChartPoint c = count switch
            {
                1 => new(cx, cy),
                2 => new(cx + (i == 0 ? -62f : 62f), cy),
                _ => i switch
                {
                    0 => new(cx, cy - 48f),
                    1 => new(cx - 58f, cy + 44f),
                    _ => new(cx + 58f, cy + 44f),
                },
            };
            centers[sets[i].Id] = c;
            var col = theme.CategoricalPalette[i % theme.CategoricalPalette.Count];
            canvas.DrawCircle(c, r, new ChartColor(theme.IsDark ? (byte)80 : (byte)64, col.R, col.G, col.B), new ChartStrokeStyle(col, 2f));

            var lx = count == 1 ? c.X : c.X + ((c.X - cx) * 0.45f);
            var ly = count == 1 ? c.Y : c.Y + ((c.Y - cy) * 0.45f);
            canvas.DrawText(sets[i].Label, lx, ly, new ChartFont("Segoe UI", 12f, Bold: true), theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Middle);
        }

        foreach (var (ids, label) in unions)
        {
            var pts = ids.Where(centers.ContainsKey).Select(id => centers[id]).ToList();
            if (pts.Count > 0)
            {
                var avgX = pts.Average(static p => p.X);
                var avgY = pts.Average(static p => p.Y);
                canvas.DrawText(label, avgX, avgY, new ChartFont("Segoe UI", 10.5f, Bold: false), theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Middle);
            }
        }

        return new MermaidDiagramCanvasOutput(canvas.EncodePng(), (int)totalW, (int)totalH, sets.Count, unions.Count);
    }

    // =========================================================================
    // 9. Wardley Map
    // =========================================================================

    private static MermaidDiagramCanvasOutput RenderWardley(string body, string? defaultTitle, MermaidFluentTheme theme, float dpiScale)
    {
        var title = defaultTitle;
        var comps = new Dictionary<string, (double Vis, double Evo)>(StringComparer.OrdinalIgnoreCase);
        var edges = new List<(string From, string To)>();
        var evolves = new List<(string Name, double ToEvo)>();

        foreach (var raw in body.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("%%", StringComparison.Ordinal) ||
                line.StartsWith("wardley", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("size ", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (line.StartsWith("title ", StringComparison.OrdinalIgnoreCase))
            {
                title = line["title ".Length..].Trim();
                continue;
            }

            var cm = WardleyCompRegex().Match(line);
            if (cm.Success &&
                double.TryParse(cm.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var vis) &&
                double.TryParse(cm.Groups[3].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var evo))
            {
                comps[cm.Groups[1].Value.Trim()] = (Math.Clamp(vis, 0.0, 1.0), Math.Clamp(evo, 0.0, 1.0));
                continue;
            }

            var em = WardleyEvolveRegex().Match(line);
            if (em.Success && double.TryParse(em.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var ev))
            {
                evolves.Add((em.Groups[1].Value.Trim(), Math.Clamp(ev, 0.0, 1.0)));
                continue;
            }

            if (line.Contains("->", StringComparison.Ordinal))
            {
                var parts = line.Split("->", 2, StringSplitOptions.TrimEntries);
                if (parts.Length == 2)
                {
                    edges.Add((parts[0], parts[1]));
                }
            }
        }

        if (comps.Count == 0)
        {
            throw new MermaidParseException(1, "No components found in wardley map.");
        }

        const float totalW = 640f;
        const float totalH = 420f;
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas((int)totalW, (int)totalH, dpiScale);
        canvas.Clear(theme.CanvasBackground);

        if (!string.IsNullOrWhiteSpace(title))
        {
            canvas.DrawText(title!, totalW * 0.5f, 12f, new ChartFont("Segoe UI", theme.BaseFontSize + 2f, Bold: true), theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Top);
        }

        var plot = new ChartRect(64f, 44f, totalW - 92f, totalH - 92f);
        var axisFont = new ChartFont("Segoe UI", 10.5f, Bold: false);
        string[] stages = ["Genesis", "Custom", "Product", "Commodity"];
        for (var i = 0; i < 4; i++)
        {
            var sx = plot.Left + (i * (plot.Width * 0.25f));
            if (i > 0)
            {
                canvas.DrawLine(new ChartPoint(sx, plot.Top), new ChartPoint(sx, plot.Bottom), new ChartStrokeStyle(theme.SubgraphStroke, 1f, [4f, 4f]));
            }

            canvas.DrawText(stages[i], sx + (plot.Width * 0.125f), plot.Bottom + 10f, axisFont, theme.TextSecondary, ChartTextAlign.Center, ChartVerticalAlign.Top);
        }

        canvas.DrawLine(new ChartPoint(plot.Left, plot.Bottom), new ChartPoint(plot.Right, plot.Bottom), new ChartStrokeStyle(theme.EdgeStroke, 1.5f));
        canvas.DrawLine(new ChartPoint(plot.Left, plot.Bottom), new ChartPoint(plot.Left, plot.Top), new ChartStrokeStyle(theme.EdgeStroke, 1.5f));
        canvas.DrawText("Visible", plot.Left - 8f, plot.Top + 4f, axisFont, theme.TextMuted, ChartTextAlign.Right, ChartVerticalAlign.Top);
        canvas.DrawText("Invisible", plot.Left - 8f, plot.Bottom - 4f, axisFont, theme.TextMuted, ChartTextAlign.Right, ChartVerticalAlign.Bottom);

        ChartPoint MapPt(double vis, double evo) =>
            new(plot.Left + (float)(evo * plot.Width), plot.Bottom - (float)(vis * plot.Height));

        foreach (var (from, to) in edges)
        {
            if (comps.TryGetValue(from, out var c1) && comps.TryGetValue(to, out var c2))
            {
                canvas.DrawLine(MapPt(c1.Vis, c1.Evo), MapPt(c2.Vis, c2.Evo), new ChartStrokeStyle(theme.EdgeStroke, 1.4f));
            }
        }

        foreach (var (name, toEvo) in evolves)
        {
            if (comps.TryGetValue(name, out var c1))
            {
                var p1 = MapPt(c1.Vis, c1.Evo);
                var p2 = MapPt(c1.Vis, toEvo);
                canvas.DrawLine(p1, p2, new ChartStrokeStyle(theme.ErrorStroke, 1.6f, [4f, 3f]));
                MermaidShapeLibrary.DrawMarker(canvas, MermaidMarkerKind.Arrow, p2, p1, theme.ErrorStroke, theme.CanvasBackground);
                canvas.DrawCircle(p2, 5.5f, theme.ErrorStroke);
            }
        }

        foreach (var (name, (vis, evo)) in comps)
        {
            var pt = MapPt(vis, evo);
            canvas.DrawCircle(pt, 6f, theme.NodeFill, new ChartStrokeStyle(theme.PrimaryAccent, 2f));
            canvas.DrawText(name, pt.X + 9f, pt.Y - 4f, new ChartFont("Segoe UI", 11f, Bold: false), theme.TextPrimary, ChartTextAlign.Left, ChartVerticalAlign.Bottom);
        }

        return new MermaidDiagramCanvasOutput(canvas.EncodePng(), (int)totalW, (int)totalH, comps.Count, edges.Count);
    }

    // =========================================================================
    // 10. Cynefin Framework Diagram
    // =========================================================================

    private static MermaidDiagramCanvasOutput RenderCynefin(string body, string? defaultTitle, MermaidFluentTheme theme, float dpiScale)
    {
        var title = defaultTitle;
        var domains = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["complex"] = [],
            ["complicated"] = [],
            ["chaotic"] = [],
            ["clear"] = [],
            ["confused"] = [],
        };
        var currentDomain = "confused";

        foreach (var raw in body.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("%%", StringComparison.Ordinal) ||
                line.StartsWith("cynefin", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (line.StartsWith("title ", StringComparison.OrdinalIgnoreCase))
            {
                title = line["title ".Length..].Trim();
                continue;
            }

            var colon = line.IndexOf(':');
            var keyCandidate = (colon > 0 ? line[..colon] : line).Trim().ToLowerInvariant();
            if (keyCandidate is "complex" or "complicated" or "chaotic" or "clear" or "obvious" or "simple" or "confused" or "disorder" or "aporetic")
            {
                currentDomain = keyCandidate switch
                {
                    "obvious" or "simple" => "clear",
                    "disorder" or "aporetic" => "confused",
                    _ => keyCandidate,
                };
                if (colon > 0 && colon + 1 < line.Length)
                {
                    var rest = line[(colon + 1)..].Trim();
                    if (rest.Length > 0)
                    {
                        domains[currentDomain].Add(Unquote(rest));
                    }
                }

                continue;
            }

            domains[currentDomain].Add(Unquote(line.TrimStart('-', '*').Trim()));
        }

        const float totalW = 580f;
        const float totalH = 420f;
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas((int)totalW, (int)totalH, dpiScale);
        canvas.Clear(theme.CanvasBackground);

        if (!string.IsNullOrWhiteSpace(title))
        {
            canvas.DrawText(title!, totalW * 0.5f, 12f, new ChartFont("Segoe UI", theme.BaseFontSize + 2f, Bold: true), theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Top);
        }

        var plot = new ChartRect(28f, 44f, totalW - 56f, totalH - 68f);
        var hw = plot.Width * 0.5f;
        var hh = plot.Height * 0.5f;

        var cells = new[]
        {
            ("complex", "Complex", new ChartRect(plot.Left, plot.Top, hw, hh), theme.CategoricalPalette[3]),
            ("complicated", "Complicated", new ChartRect(plot.Left + hw, plot.Top, hw, hh), theme.CategoricalPalette[0]),
            ("chaotic", "Chaotic", new ChartRect(plot.Left, plot.Top + hh, hw, hh), theme.CategoricalPalette[5]),
            ("clear", "Clear", new ChartRect(plot.Left + hw, plot.Top + hh, hw, hh), theme.CategoricalPalette[1]),
        };

        var headFont = new ChartFont("Segoe UI", 12.5f, Bold: true);
        var itemFont = new ChartFont("Segoe UI", 11f, Bold: false);
        var totalItems = 0;

        foreach (var (key, heading, rect, col) in cells)
        {
            canvas.FillRoundedRect(rect, ChartCornerRadius.Uniform(4f), MermaidFluentTheme.Blend(theme.NodeFill, col, theme.IsDark ? 0.16f : 0.10f));
            canvas.StrokeRoundedRect(rect, ChartCornerRadius.Uniform(4f), new ChartStrokeStyle(theme.SubgraphStroke, 1.2f));
            canvas.DrawText(heading, rect.Left + 14f, rect.Top + 12f, headFont, col, ChartTextAlign.Left, ChartVerticalAlign.Top);

            var y = rect.Top + 36f;
            foreach (var it in domains[key])
            {
                totalItems++;
                canvas.DrawText($"- {Truncate(it, 28)}", rect.Left + 16f, y, itemFont, theme.TextPrimary, ChartTextAlign.Left, ChartVerticalAlign.Top);
                y += 20f;
            }
        }

        // Center Confused diamond
        var centerBox = new ChartRect(plot.CenterX - 58f, plot.CenterY - 40f, 116f, 80f);
        MermaidShapeLibrary.DrawNodeShape(canvas, MermaidNodeShape.Diamond, centerBox, theme.SurfaceFill, new DiagramStrokeStyle(theme.NodeStroke, 1.5f));
        canvas.DrawText("Confused", centerBox.CenterX, centerBox.CenterY - (domains["confused"].Count > 0 ? 8f : 0f), new ChartFont("Segoe UI", 10.5f, Bold: true), theme.TextSecondary, ChartTextAlign.Center, ChartVerticalAlign.Middle);
        if (domains["confused"].Count > 0)
        {
            totalItems += domains["confused"].Count;
            canvas.DrawText(Truncate(domains["confused"][0], 14), centerBox.CenterX, centerBox.CenterY + 10f, new ChartFont("Segoe UI", 9.5f, Bold: false), theme.TextMuted, ChartTextAlign.Center, ChartVerticalAlign.Middle);
        }

        return new MermaidDiagramCanvasOutput(canvas.EncodePng(), (int)totalW, (int)totalH, Math.Max(5, totalItems), 0);
    }

    private static bool TryParseGanttDuration(string token, out double days)
    {
        days = 0;
        var m = GanttDurationRegex().Match(token);
        if (!m.Success || !double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n))
        {
            return false;
        }

        days = m.Groups[2].Value.ToLowerInvariant() switch
        {
            "h" => Math.Max(0.25, n / 24.0),
            "w" => n * 7.0,
            "m" => n * 30.0,
            _ => n,
        };
        return true;
    }

    private static List<double> ParseNumberList(string line)
    {
        var lb = line.IndexOf('[');
        var rb = line.LastIndexOf(']');
        if (lb < 0 || rb <= lb)
        {
            return [];
        }

        var result = new List<double>();
        foreach (var tok in line[(lb + 1)..rb].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (double.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
            {
                result.Add(v);
            }
        }

        return result;
    }

    private static string Unquote(string s)
    {
        var t = s.Trim();
        return t.Length >= 2 && ((t[0] == '"' && t[^1] == '"') || (t[0] == '\'' && t[^1] == '\'')) ? t[1..^1] : t;
    }

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : $"{s[..Math.Max(1, max - 1)]}...";

    [GeneratedRegex(@"^""([^""]+)""\s*:\s*([0-9]+(?:\.[0-9]+)?)$", RegexOptions.CultureInvariant)]
    private static partial Regex PieSliceRegex();

    [GeneratedRegex(@"^([0-9]+(?:\.[0-9]+)?)\s*([dhwm])$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GanttDurationRegex();

    [GeneratedRegex(@"^([^:]+):\s*\[\s*([0-9.]+)\s*,\s*([0-9.]+)\s*\]$", RegexOptions.CultureInvariant)]
    private static partial Regex QuadrantPointRegex();

    [GeneratedRegex(@"""([^""]+)""", RegexOptions.CultureInvariant)]
    private static partial Regex QuotedStringRegex();

    [GeneratedRegex(@"^(?:component|anchor)\s+([^\[\r\n]+?)\s*\[\s*([0-9.]+)\s*,\s*([0-9.]+)\s*\]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WardleyCompRegex();

    [GeneratedRegex(@"^evolve\s+([^\r\n]+?)\s+([0-9.]+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WardleyEvolveRegex();
}
