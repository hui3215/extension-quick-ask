namespace ExtensionQuickAsk.Core.Charts;

/// <summary>
/// Central factory for Drawing Foundation v2 canvases (Spec §4):
/// prefers <see cref="NativeDirect2DCanvas"/> (Direct2D + DirectWrite + WIC) with automatic
/// fallback to <see cref="NativeGdiPlusChartCanvas"/> if Direct2D initialization fails.
/// </summary>
public static class DiagramCanvasFactory
{
    public static IChartCanvas CreateChartCanvas(
        float logicalWidth,
        float logicalHeight,
        float dpiScale = 2.0f,
        bool preferDirect2D = true,
        string? fontFamilyOverride = null)
    {
        if (preferDirect2D)
        {
            try
            {
                return new NativeDirect2DCanvas(logicalWidth, logicalHeight, dpiScale, fontFamilyOverride);
            }
            catch
            {
                // Graceful fallback to GDI+ when Direct2D/WIC is unavailable
            }
        }

        return new NativeGdiPlusChartCanvas(logicalWidth, logicalHeight, dpiScale);
    }

    public static IDiagramCanvas CreateDiagramCanvas(
        float logicalWidth,
        float logicalHeight,
        float dpiScale = 2.0f,
        string? fontFamilyOverride = null) =>
        new NativeDirect2DCanvas(logicalWidth, logicalHeight, dpiScale, fontFamilyOverride);
}
