using ExtensionQuickAsk.Core.Charts;

namespace ExtensionQuickAsk.Core.Rendering.Mermaid;

public enum MermaidNodeShape
{
    Rect = 0,
    Rounded = 1,
    Stadium = 2,
    Subroutine = 3,
    Cylinder = 4,
    Circle = 5,
    DoubleCircle = 6,
    Asymmetric = 7,
    Diamond = 8,
    Hexagon = 9,
    Parallelogram = 10,
    ParallelogramAlt = 11,
    Trapezoid = 12,
    TrapezoidAlt = 13,
    Cloud = 14,
    Actor = 15,
    NoteFolded = 16,
    StartDot = 17,
    EndBullseye = 18,
    ForkBar = 19,
}

public enum MermaidMarkerKind
{
    None = 0,
    Arrow = 1,
    OpenArrow = 2,
    Cross = 3,
    Circle = 4,
    HollowTriangle = 5,
    FilledDiamond = 6,
    HollowDiamond = 7,
    CrowsFootOne = 8,
    CrowsFootZeroOrOne = 9,
    CrowsFootMany = 10,
    CrowsFootZeroOrMany = 11,
}

/// <summary>
/// Shared vector shape and marker library drawn onto <see cref="IDiagramCanvas"/> (Direct2D v2)
/// covering all 14+ flowchart shapes, UML/ER/State/C4 primitives, and arrowheads (Spec §5.2).
/// </summary>
public static class MermaidShapeLibrary
{
    public static void DrawNodeShape(
        IDiagramCanvas canvas,
        MermaidNodeShape shape,
        ChartRect rect,
        ChartColor fill,
        DiagramStrokeStyle stroke,
        float defaultCornerRadius = 4f)
    {
        switch (shape)
        {
            case MermaidNodeShape.Rect:
                canvas.FillRoundedRect(rect, ChartCornerRadius.Uniform(2f), fill);
                canvas.StrokeRoundedRect(rect, ChartCornerRadius.Uniform(2f), ToChartStroke(stroke));
                break;

            case MermaidNodeShape.Rounded:
                canvas.FillRoundedRect(rect, ChartCornerRadius.Uniform(Math.Max(defaultCornerRadius, 8f)), fill);
                canvas.StrokeRoundedRect(rect, ChartCornerRadius.Uniform(Math.Max(defaultCornerRadius, 8f)), ToChartStroke(stroke));
                break;

            case MermaidNodeShape.Stadium:
                var pillR = Math.Min(rect.Width, rect.Height) * 0.5f;
                canvas.FillRoundedRect(rect, ChartCornerRadius.Uniform(pillR), fill);
                canvas.StrokeRoundedRect(rect, ChartCornerRadius.Uniform(pillR), ToChartStroke(stroke));
                break;

            case MermaidNodeShape.Subroutine:
                canvas.FillRoundedRect(rect, ChartCornerRadius.Uniform(2f), fill);
                canvas.StrokeRoundedRect(rect, ChartCornerRadius.Uniform(2f), ToChartStroke(stroke));
                var inset = Math.Min(10f, rect.Width * 0.14f);
                canvas.DrawLine(new ChartPoint(rect.Left + inset, rect.Top), new ChartPoint(rect.Left + inset, rect.Bottom), ToChartStroke(stroke));
                canvas.DrawLine(new ChartPoint(rect.Right - inset, rect.Top), new ChartPoint(rect.Right - inset, rect.Bottom), ToChartStroke(stroke));
                break;

            case MermaidNodeShape.Cylinder:
                DrawCylinder(canvas, rect, fill, stroke);
                break;

            case MermaidNodeShape.Circle:
                var r = Math.Min(rect.Width, rect.Height) * 0.5f;
                canvas.DrawEllipse(new ChartPoint(rect.CenterX, rect.CenterY), r, r, fill, stroke);
                break;

            case MermaidNodeShape.DoubleCircle:
                var outerR = Math.Min(rect.Width, rect.Height) * 0.5f;
                canvas.DrawEllipse(new ChartPoint(rect.CenterX, rect.CenterY), outerR, outerR, fill, stroke);
                canvas.DrawEllipse(new ChartPoint(rect.CenterX, rect.CenterY), Math.Max(4f, outerR - 4.5f), Math.Max(4f, outerR - 4.5f), null, stroke);
                break;

            case MermaidNodeShape.Asymmetric:
                var notch = Math.Min(14f, rect.Width * 0.18f);
                ChartPoint[] flag =
                [
                    new(rect.Left, rect.Top),
                    new(rect.Right, rect.Top),
                    new(rect.Right, rect.Bottom),
                    new(rect.Left, rect.Bottom),
                    new(rect.Left + notch, rect.CenterY),
                ];
                canvas.FillPolygon(flag, fill);
                canvas.StrokePolygon(flag, stroke);
                break;

            case MermaidNodeShape.Diamond:
                ChartPoint[] diamond =
                [
                    new(rect.CenterX, rect.Top),
                    new(rect.Right, rect.CenterY),
                    new(rect.CenterX, rect.Bottom),
                    new(rect.Left, rect.CenterY),
                ];
                canvas.FillPolygon(diamond, fill);
                canvas.StrokePolygon(diamond, stroke);
                break;

            case MermaidNodeShape.Hexagon:
                var hexDx = Math.Min(14f, rect.Width * 0.18f);
                ChartPoint[] hex =
                [
                    new(rect.Left + hexDx, rect.Top),
                    new(rect.Right - hexDx, rect.Top),
                    new(rect.Right, rect.CenterY),
                    new(rect.Right - hexDx, rect.Bottom),
                    new(rect.Left + hexDx, rect.Bottom),
                    new(rect.Left, rect.CenterY),
                ];
                canvas.FillPolygon(hex, fill);
                canvas.StrokePolygon(hex, stroke);
                break;

            case MermaidNodeShape.Parallelogram:
                var skew = Math.Min(14f, rect.Width * 0.18f);
                ChartPoint[] para =
                [
                    new(rect.Left + skew, rect.Top),
                    new(rect.Right, rect.Top),
                    new(rect.Right - skew, rect.Bottom),
                    new(rect.Left, rect.Bottom),
                ];
                canvas.FillPolygon(para, fill);
                canvas.StrokePolygon(para, stroke);
                break;

            case MermaidNodeShape.ParallelogramAlt:
                var skewAlt = Math.Min(14f, rect.Width * 0.18f);
                ChartPoint[] paraAlt =
                [
                    new(rect.Left, rect.Top),
                    new(rect.Right - skewAlt, rect.Top),
                    new(rect.Right, rect.Bottom),
                    new(rect.Left + skewAlt, rect.Bottom),
                ];
                canvas.FillPolygon(paraAlt, fill);
                canvas.StrokePolygon(paraAlt, stroke);
                break;

            case MermaidNodeShape.Trapezoid:
                var trap = Math.Min(14f, rect.Width * 0.18f);
                ChartPoint[] trapezoid =
                [
                    new(rect.Left + trap, rect.Top),
                    new(rect.Right - trap, rect.Top),
                    new(rect.Right, rect.Bottom),
                    new(rect.Left, rect.Bottom),
                ];
                canvas.FillPolygon(trapezoid, fill);
                canvas.StrokePolygon(trapezoid, stroke);
                break;

            case MermaidNodeShape.TrapezoidAlt:
                var trapAlt = Math.Min(14f, rect.Width * 0.18f);
                ChartPoint[] trapezoidAlt =
                [
                    new(rect.Left, rect.Top),
                    new(rect.Right, rect.Top),
                    new(rect.Right - trapAlt, rect.Bottom),
                    new(rect.Left + trapAlt, rect.Bottom),
                ];
                canvas.FillPolygon(trapezoidAlt, fill);
                canvas.StrokePolygon(trapezoidAlt, stroke);
                break;

            case MermaidNodeShape.Cloud:
                DrawCloud(canvas, rect, fill, stroke);
                break;

            case MermaidNodeShape.Actor:
                DrawStickActor(canvas, rect, stroke);
                break;

            case MermaidNodeShape.NoteFolded:
                DrawFoldedNote(canvas, rect, fill, stroke);
                break;

            case MermaidNodeShape.StartDot:
                var dotR = Math.Min(10f, Math.Min(rect.Width, rect.Height) * 0.45f);
                canvas.DrawEllipse(new ChartPoint(rect.CenterX, rect.CenterY), dotR, dotR, stroke.Color, null);
                break;

            case MermaidNodeShape.EndBullseye:
                var bullR = Math.Min(12f, Math.Min(rect.Width, rect.Height) * 0.48f);
                canvas.DrawEllipse(new ChartPoint(rect.CenterX, rect.CenterY), bullR, bullR, fill, stroke);
                canvas.DrawEllipse(new ChartPoint(rect.CenterX, rect.CenterY), bullR * 0.55f, bullR * 0.55f, stroke.Color, null);
                break;

            case MermaidNodeShape.ForkBar:
                canvas.FillRoundedRect(rect, ChartCornerRadius.Uniform(3f), stroke.Color);
                break;
        }
    }

    public static void DrawMarker(
        IDiagramCanvas canvas,
        MermaidMarkerKind marker,
        ChartPoint tip,
        ChartPoint fromDirPoint,
        ChartColor strokeColor,
        ChartColor hollowFill)
    {
        if (marker == MermaidMarkerKind.None)
        {
            return;
        }

        var dx = tip.X - fromDirPoint.X;
        var dy = tip.Y - fromDirPoint.Y;
        var len = MathF.Sqrt((dx * dx) + (dy * dy));
        if (len < 0.001f)
        {
            return;
        }

        var ux = dx / len;
        var uy = dy / len;
        var px = -uy;
        var py = ux;
        var stroke = new DiagramStrokeStyle(strokeColor, 1.5f);

        switch (marker)
        {
            case MermaidMarkerKind.Arrow:
            {
                const float size = 9f;
                const float halfW = 4.2f;
                var bx = tip.X - (ux * size);
                var by = tip.Y - (uy * size);
                canvas.FillPolygon(
                    [tip, new(bx + (px * halfW), by + (py * halfW)), new(bx - (px * halfW), by - (py * halfW))],
                    strokeColor);
                break;
            }

            case MermaidMarkerKind.OpenArrow:
            {
                const float size = 9f;
                const float halfW = 4.5f;
                var bx = tip.X - (ux * size);
                var by = tip.Y - (uy * size);
                var path = new DiagramPath()
                    .MoveTo(bx + (px * halfW), by + (py * halfW))
                    .LineTo(tip.X, tip.Y)
                    .LineTo(bx - (px * halfW), by - (py * halfW));
                canvas.StrokePath(path, stroke);
                break;
            }

            case MermaidMarkerKind.HollowTriangle:
            {
                const float size = 11f;
                const float halfW = 5.5f;
                var bx = tip.X - (ux * size);
                var by = tip.Y - (uy * size);
                ChartPoint[] tri = [tip, new(bx + (px * halfW), by + (py * halfW)), new(bx - (px * halfW), by - (py * halfW))];
                canvas.FillPolygon(tri, hollowFill);
                canvas.StrokePolygon(tri, stroke);
                break;
            }

            case MermaidMarkerKind.FilledDiamond:
            case MermaidMarkerKind.HollowDiamond:
            {
                const float halfLen = 6.5f;
                const float halfW = 4.5f;
                var midX = tip.X - (ux * halfLen);
                var midY = tip.Y - (uy * halfLen);
                var backX = tip.X - (ux * halfLen * 2f);
                var backY = tip.Y - (uy * halfLen * 2f);
                ChartPoint[] d =
                [
                    tip,
                    new(midX + (px * halfW), midY + (py * halfW)),
                    new(backX, backY),
                    new(midX - (px * halfW), midY - (py * halfW)),
                ];
                canvas.FillPolygon(d, marker == MermaidMarkerKind.FilledDiamond ? strokeColor : hollowFill);
                canvas.StrokePolygon(d, stroke);
                break;
            }

            case MermaidMarkerKind.Circle:
            {
                const float r = 4.2f;
                var cx = tip.X - (ux * r);
                var cy = tip.Y - (uy * r);
                canvas.DrawEllipse(new ChartPoint(cx, cy), r, r, hollowFill, stroke);
                break;
            }

            case MermaidMarkerKind.Cross:
            {
                const float r = 4.5f;
                var cx = tip.X - (ux * 5f);
                var cy = tip.Y - (uy * 5f);
                canvas.DrawLine(new ChartPoint(cx - r, cy - r), new ChartPoint(cx + r, cy + r), ToChartStroke(stroke));
                canvas.DrawLine(new ChartPoint(cx + r, cy - r), new ChartPoint(cx - r, cy + r), ToChartStroke(stroke));
                break;
            }

            case MermaidMarkerKind.CrowsFootOne:
            case MermaidMarkerKind.CrowsFootZeroOrOne:
            case MermaidMarkerKind.CrowsFootMany:
            case MermaidMarkerKind.CrowsFootZeroOrMany:
            {
                var bar1X = tip.X - (ux * 6f);
                var bar1Y = tip.Y - (uy * 6f);
                var bar2X = tip.X - (ux * 11f);
                var bar2Y = tip.Y - (uy * 11f);

                if (marker is MermaidMarkerKind.CrowsFootMany or MermaidMarkerKind.CrowsFootZeroOrMany)
                {
                    canvas.DrawLine(new ChartPoint(bar1X, bar1Y), new ChartPoint(tip.X + (px * 6f), tip.Y + (py * 6f)), ToChartStroke(stroke));
                    canvas.DrawLine(new ChartPoint(bar1X, bar1Y), new ChartPoint(tip.X - (px * 6f), tip.Y - (py * 6f)), ToChartStroke(stroke));
                }
                else
                {
                    canvas.DrawLine(new ChartPoint(bar1X + (px * 5.5f), bar1Y + (py * 5.5f)), new ChartPoint(bar1X - (px * 5.5f), bar1Y - (py * 5.5f)), ToChartStroke(stroke));
                }

                if (marker is MermaidMarkerKind.CrowsFootZeroOrOne or MermaidMarkerKind.CrowsFootZeroOrMany)
                {
                    canvas.DrawEllipse(new ChartPoint(bar2X, bar2Y), 3.6f, 3.6f, hollowFill, stroke);
                }
                else
                {
                    canvas.DrawLine(new ChartPoint(bar2X + (px * 5.5f), bar2Y + (py * 5.5f)), new ChartPoint(bar2X - (px * 5.5f), bar2Y - (py * 5.5f)), ToChartStroke(stroke));
                }

                break;
            }
        }
    }

    public static void DrawRoundedOrthogonalPolyline(
        IDiagramCanvas canvas,
        IReadOnlyList<ChartPoint> points,
        DiagramStrokeStyle stroke,
        float cornerRadius = 6f)
    {
        if (points.Count < 2)
        {
            return;
        }

        if (points.Count == 2)
        {
            canvas.DrawLine(points[0], points[1], ToChartStroke(stroke));
            return;
        }

        var path = new DiagramPath().MoveTo(points[0].X, points[0].Y);
        for (var i = 1; i < points.Count - 1; i++)
        {
            var prev = points[i - 1];
            var curr = points[i];
            var next = points[i + 1];

            var v1x = curr.X - prev.X;
            var v1y = curr.Y - prev.Y;
            var v2x = next.X - curr.X;
            var v2y = next.Y - curr.Y;
            var l1 = MathF.Sqrt((v1x * v1x) + (v1y * v1y));
            var l2 = MathF.Sqrt((v2x * v2x) + (v2y * v2y));
            var r = Math.Min(cornerRadius, Math.Min(l1, l2) * 0.45f);

            if (r > 0.5f && l1 > 0.5f && l2 > 0.5f)
            {
                var p1x = curr.X - ((v1x / l1) * r);
                var p1y = curr.Y - ((v1y / l1) * r);
                var p2x = curr.X + ((v2x / l2) * r);
                var p2y = curr.Y + ((v2y / l2) * r);
                path.LineTo(p1x, p1y);
                path.QuadTo(curr.X, curr.Y, p2x, p2y);
            }
            else
            {
                path.LineTo(curr.X, curr.Y);
            }
        }

        path.LineTo(points[^1].X, points[^1].Y);
        canvas.StrokePath(path, stroke);
    }

    private static void DrawCylinder(IDiagramCanvas canvas, ChartRect rect, ChartColor fill, DiagramStrokeStyle stroke)
    {
        var capRy = Math.Clamp(rect.Height * 0.16f, 5f, 11f);
        var bodyTop = rect.Top + capRy;
        var bodyBottom = rect.Bottom - capRy;
        var rx = rect.Width * 0.5f;

        var bodyPath = new DiagramPath()
            .MoveTo(rect.Left, bodyTop)
            .LineTo(rect.Left, bodyBottom)
            .ArcTo(rect.Right, bodyBottom, rx, capRy, sweepClockwise: false)
            .LineTo(rect.Right, bodyTop)
            .ArcTo(rect.Left, bodyTop, rx, capRy, sweepClockwise: false)
            .Close();

        canvas.FillPath(bodyPath, fill);
        canvas.StrokePath(bodyPath, stroke);
        canvas.DrawEllipse(new ChartPoint(rect.CenterX, bodyTop), rx, capRy, fill, stroke);
    }

    private static void DrawCloud(IDiagramCanvas canvas, ChartRect rect, ChartColor fill, DiagramStrokeStyle stroke)
    {
        var rx = rect.Width * 0.48f;
        var ry = rect.Height * 0.44f;
        canvas.DrawEllipse(new ChartPoint(rect.CenterX, rect.CenterY), rx, ry, fill, stroke);
    }

    private static void DrawStickActor(IDiagramCanvas canvas, ChartRect rect, DiagramStrokeStyle stroke)
    {
        var cx = rect.CenterX;
        var headR = Math.Min(9f, rect.Height * 0.16f);
        var headY = rect.Top + headR + 2f;
        var neckY = headY + headR;
        var hipY = neckY + (rect.Height * 0.28f);
        var armY = neckY + (rect.Height * 0.10f);
        var footY = Math.Min(rect.Bottom - 2f, hipY + (rect.Height * 0.24f));
        var s = ToChartStroke(stroke);

        canvas.DrawCircle(new ChartPoint(cx, headY), headR, null, s);
        canvas.DrawLine(new ChartPoint(cx, neckY), new ChartPoint(cx, hipY), s);
        canvas.DrawLine(new ChartPoint(cx - 13f, armY), new ChartPoint(cx + 13f, armY), s);
        canvas.DrawLine(new ChartPoint(cx, hipY), new ChartPoint(cx - 10f, footY), s);
        canvas.DrawLine(new ChartPoint(cx, hipY), new ChartPoint(cx + 10f, footY), s);
    }

    private static void DrawFoldedNote(IDiagramCanvas canvas, ChartRect rect, ChartColor fill, DiagramStrokeStyle stroke)
    {
        var fold = Math.Min(10f, rect.Width * 0.18f);
        ChartPoint[] poly =
        [
            new(rect.Left, rect.Top),
            new(rect.Right - fold, rect.Top),
            new(rect.Right, rect.Top + fold),
            new(rect.Right, rect.Bottom),
            new(rect.Left, rect.Bottom),
        ];
        canvas.FillPolygon(poly, fill);
        canvas.StrokePolygon(poly, stroke);
        var foldPath = new DiagramPath()
            .MoveTo(rect.Right - fold, rect.Top)
            .LineTo(rect.Right - fold, rect.Top + fold)
            .LineTo(rect.Right, rect.Top + fold);
        canvas.StrokePath(foldPath, stroke);
    }

    private static ChartStrokeStyle ToChartStroke(DiagramStrokeStyle s) =>
        new(s.Color, s.Width, s.DashPattern, s.StartCap == DiagramLineCap.Round);
}
