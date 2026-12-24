namespace ExtensionQuickAsk.Core.Charts;

public enum DiagramLineCap
{
    Flat = 0,
    Round = 1,
    Square = 2,
    Triangle = 3,
}

public enum DiagramLineJoin
{
    Miter = 0,
    Bevel = 1,
    Round = 2,
}

public sealed record DiagramStrokeStyle(
    ChartColor Color,
    float Width = 1.5f,
    float[]? DashPattern = null,
    DiagramLineCap StartCap = DiagramLineCap.Round,
    DiagramLineCap EndCap = DiagramLineCap.Round,
    DiagramLineCap DashCap = DiagramLineCap.Flat,
    DiagramLineJoin LineJoin = DiagramLineJoin.Round);

public readonly record struct DiagramTextSpan(
    int StartIndex,
    int Length,
    bool Bold = false,
    bool Italic = false,
    ChartColor? Color = null);

public sealed record DiagramTextLayoutOptions(
    float MaxWidth = 10_000f,
    bool WordWrap = true,
    ChartTextAlign HorizontalAlign = ChartTextAlign.Left,
    ChartVerticalAlign VerticalAlign = ChartVerticalAlign.Top,
    IReadOnlyList<DiagramTextSpan>? Spans = null)
{
    public static DiagramTextLayoutOptions SingleLineLeft { get; } = new(WordWrap: false);
}

public enum DiagramPathCommandKind
{
    MoveTo = 0,
    LineTo = 1,
    CubicTo = 2,
    QuadTo = 3,
    ArcTo = 4,
    Close = 5,
}

public readonly record struct DiagramPathCommand(
    DiagramPathCommandKind Kind,
    float X1 = 0,
    float Y1 = 0,
    float X2 = 0,
    float Y2 = 0,
    float X3 = 0,
    float Y3 = 0,
    float RotationDeg = 0,
    bool IsLargeArc = false,
    bool SweepClockwise = true);

/// <summary>
/// Backend-agnostic vector path builder executed by Direct2D (<see cref="NativeDirect2DCanvas"/>)
/// or fallback canvases for Mermaid edges, curves, arrowheads, shapes, and CSharpMath glyphs.
/// </summary>
public sealed class DiagramPath
{
    private readonly List<DiagramPathCommand> _commands = [];

    public IReadOnlyList<DiagramPathCommand> Commands => _commands;

    public bool IsEmpty => _commands.Count == 0;

    public DiagramPath MoveTo(float x, float y)
    {
        _commands.Add(new DiagramPathCommand(DiagramPathCommandKind.MoveTo, x, y));
        return this;
    }

    public DiagramPath LineTo(float x, float y)
    {
        _commands.Add(new DiagramPathCommand(DiagramPathCommandKind.LineTo, x, y));
        return this;
    }

    public DiagramPath CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y)
    {
        _commands.Add(new DiagramPathCommand(DiagramPathCommandKind.CubicTo, c1x, c1y, c2x, c2y, x, y));
        return this;
    }

    public DiagramPath QuadTo(float cx, float cy, float x, float y)
    {
        _commands.Add(new DiagramPathCommand(DiagramPathCommandKind.QuadTo, cx, cy, x, y));
        return this;
    }

    public DiagramPath ArcTo(
        float endX,
        float endY,
        float radiusX,
        float radiusY,
        float rotationDeg = 0f,
        bool isLargeArc = false,
        bool sweepClockwise = true)
    {
        _commands.Add(new DiagramPathCommand(
            DiagramPathCommandKind.ArcTo,
            endX,
            endY,
            radiusX,
            radiusY,
            RotationDeg: rotationDeg,
            IsLargeArc: isLargeArc,
            SweepClockwise: sweepClockwise));
        return this;
    }

    public DiagramPath Close()
    {
        _commands.Add(new DiagramPathCommand(DiagramPathCommandKind.Close));
        return this;
    }
}
