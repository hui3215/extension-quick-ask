using System.Globalization;

namespace ExtensionQuickAsk.Core.Charts;

public readonly record struct ChartColor(byte A, byte R, byte G, byte B)
{
    public static ChartColor Transparent => new(0, 0, 0, 0);

    public static ChartColor White => new(255, 255, 255, 255);

    public uint ToArgb() =>
        ((uint)A << 24) | ((uint)R << 16) | ((uint)G << 8) | B;

    public ChartColor WithAlpha(byte alpha) => new(alpha, R, G, B);

    public ChartColor WithOpacity(float opacity) =>
        new((byte)Math.Clamp((int)Math.Round(opacity * 255f), 0, 255), R, G, B);

    public static ChartColor FromHex(string hex)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hex);
        var span = hex.AsSpan().Trim();
        if (span.StartsWith('#'))
        {
            span = span[1..];
        }

        if (span.Length == 6)
        {
            var r = byte.Parse(span[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var g = byte.Parse(span[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var b = byte.Parse(span[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return new ChartColor(255, r, g, b);
        }

        if (span.Length == 8)
        {
            var a = byte.Parse(span[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var r = byte.Parse(span[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var g = byte.Parse(span[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var b = byte.Parse(span[6..8], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return new ChartColor(a, r, g, b);
        }

        throw new FormatException($"Unsupported hex color: {hex}");
    }
}

public readonly record struct ChartPoint(float X, float Y);

public readonly record struct ChartSize(float Width, float Height);

public readonly record struct ChartRect(float X, float Y, float Width, float Height)
{
    public float Left => X;

    public float Top => Y;

    public float Right => X + Width;

    public float Bottom => Y + Height;

    public float CenterX => X + (Width / 2f);

    public float CenterY => Y + (Height / 2f);
}

public readonly record struct ChartPadding(float Top, float Right, float Bottom, float Left)
{
    public static ChartPadding Uniform(float value) => new(value, value, value, value);
}

public readonly record struct ChartCornerRadius(float TopLeft, float TopRight, float BottomRight, float BottomLeft)
{
    public static ChartCornerRadius Zero => new(0f, 0f, 0f, 0f);

    public static ChartCornerRadius Uniform(float radius) => new(radius, radius, radius, radius);

    public static ChartCornerRadius TopOnly(float radius) => new(radius, radius, 0f, 0f);

    public bool IsZero => TopLeft <= 0.05f && TopRight <= 0.05f && BottomRight <= 0.05f && BottomLeft <= 0.05f;
}

public readonly record struct ChartFont(
    string Family,
    float Size,
    bool Bold = false,
    bool Italic = false)
{
    public const string DefaultUiFamily = "Microsoft YaHei UI";

    public static ChartFont Regular(float size) => new(DefaultUiFamily, size, Bold: false);

    public static ChartFont Semibold(float size) => new(DefaultUiFamily, size, Bold: true);
}

public enum ChartTextAlign
{
    Left = 0,
    Center = 1,
    Right = 2,
}

public enum ChartVerticalAlign
{
    Top = 0,
    Middle = 1,
    Bottom = 2,
}

public sealed record ChartStrokeStyle(
    ChartColor Color,
    float Width = 1f,
    float[]? DashPattern = null,
    bool RoundCaps = false);

public readonly record struct ChartLinearGradient(
    ChartPoint Start,
    ChartPoint End,
    ChartColor StartColor,
    ChartColor EndColor);
