namespace ExtensionQuickAsk.Core.Charts;

public interface IChartCanvas : IDisposable
{
    float LogicalWidth { get; }

    float LogicalHeight { get; }

    float DpiScale { get; }

    void Clear(ChartColor color);

    void Save();

    void Restore();

    void SetClipRoundedRect(ChartRect rect, ChartCornerRadius radius);

    void FillRoundedRect(ChartRect rect, ChartCornerRadius radius, ChartColor color);

    void FillRoundedRectGradient(ChartRect rect, ChartCornerRadius radius, ChartLinearGradient gradient);

    void StrokeRoundedRect(ChartRect rect, ChartCornerRadius radius, ChartStrokeStyle stroke);

    void DrawLine(ChartPoint start, ChartPoint target, ChartStrokeStyle stroke);

    void DrawPolyline(IReadOnlyList<ChartPoint> points, ChartStrokeStyle stroke, bool smooth = false);

    void FillAreaGradient(IReadOnlyList<ChartPoint> points, float baselineY, ChartLinearGradient gradient, bool smooth = false);

    void DrawCircle(ChartPoint center, float radius, ChartColor? fill, ChartStrokeStyle? stroke = null);

    void DrawArc(ChartPoint center, float radius, float startAngleDeg, float sweepAngleDeg, ChartStrokeStyle stroke);

    void DrawCheckmark(ChartRect box, ChartColor color, float strokeWidth = 1.8f);

    ChartSize MeasureText(string text, ChartFont font);

    void DrawText(
        string text,
        float x,
        float y,
        ChartFont font,
        ChartColor color,
        ChartTextAlign horizontalAlign = ChartTextAlign.Left,
        ChartVerticalAlign verticalAlign = ChartVerticalAlign.Top);

    byte[] EncodePng();
}
