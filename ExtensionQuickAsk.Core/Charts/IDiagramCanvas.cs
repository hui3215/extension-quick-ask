namespace ExtensionQuickAsk.Core.Charts;

/// <summary>
/// Drawing Foundation v2 canvas interface extending <see cref="IChartCanvas"/> with vector paths,
/// transforms, polygons, ellipses, DirectWrite multiline rich-text layout, and Fluent icon glyph
/// rendering shared by ECharts, Placeholders, CSharpMath, and the native Mermaid engine (Spec §4).
/// </summary>
public interface IDiagramCanvas : IChartCanvas
{
    void Translate(float dx, float dy);

    void Scale(float sx, float sy);

    void Rotate(float angleDegrees);

    void FillPath(DiagramPath path, ChartColor color);

    void StrokePath(DiagramPath path, DiagramStrokeStyle stroke);

    void FillPolygon(IReadOnlyList<ChartPoint> points, ChartColor color);

    void StrokePolygon(IReadOnlyList<ChartPoint> points, DiagramStrokeStyle stroke);

    void DrawEllipse(
        ChartPoint center,
        float radiusX,
        float radiusY,
        ChartColor? fill,
        DiagramStrokeStyle? stroke = null);

    ChartSize MeasureTextLayout(string text, ChartFont font, DiagramTextLayoutOptions options);

    void DrawTextLayout(
        string text,
        ChartRect bounds,
        ChartFont font,
        ChartColor defaultColor,
        DiagramTextLayoutOptions options);

    void DrawIconGlyph(
        char glyph,
        ChartRect bounds,
        ChartColor color,
        float fontSize = 16f);
}
