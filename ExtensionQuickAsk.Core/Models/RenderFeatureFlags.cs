using System.Globalization;
using ExtensionQuickAsk.Core.Rendering.CodeBlocks;

namespace ExtensionQuickAsk.Core.Models;

/// <summary>
/// Immutable snapshot of per-module rendering feature flags captured at the start of each render pass (Spec 12.6).
/// Security policies (link whitelist &amp; Mermaid config whitelist) are always active and intentionally have no toggles.
/// </summary>
public sealed record RenderFeatureFlags(
    bool EnableAdaptiveProseRendering = false,
    bool EnableFluentCodeCard = false,
    bool EnableFluentReasoningPanel = false,
    bool EnableCitationPills = false,
    bool EnableNativeMermaidEngine = false,
    bool EnableMermaidLenientMode = true,
    bool EnableNativeMathRendering = false,
    bool ShowRenderDebugger = false,
    CodeBlockStyle CodeBlockStyle = CodeBlockStyle.Legacy,
    bool ShowCodeLineNumbers = false)
{
    public static RenderFeatureFlags Legacy { get; } = new();

    public static RenderFeatureFlags AllEnabled { get; } = new(
        EnableAdaptiveProseRendering: true,
        EnableFluentCodeCard: true,
        EnableFluentReasoningPanel: true,
        EnableCitationPills: true,
        EnableNativeMermaidEngine: true,
        EnableMermaidLenientMode: true,
        EnableNativeMathRendering: true,
        ShowRenderDebugger: true,
        CodeBlockStyle: CodeBlockStyle.VitePressMac,
        ShowCodeLineNumbers: true);

    public bool HasAnyExperimentalRenderEnabled =>
        EnableAdaptiveProseRendering ||
        EnableFluentCodeCard ||
        EnableFluentReasoningPanel ||
        EnableCitationPills ||
        EnableNativeMermaidEngine ||
        EnableNativeMathRendering ||
        CodeBlockStyle != CodeBlockStyle.Legacy;

    /// <summary>
    /// Deterministic compact signature included in render/prefix/image cache keys.
    /// Excludes <see cref="ShowRenderDebugger"/> because debugger visibility does not alter card output.
    /// </summary>
    public string ComputeCacheSignature() => string.Create(
        CultureInfo.InvariantCulture,
        $"rf:{(EnableAdaptiveProseRendering ? 1 : 0)}{(EnableFluentCodeCard ? 1 : 0)}{(EnableFluentReasoningPanel ? 1 : 0)}{(EnableCitationPills ? 1 : 0)}{(EnableNativeMermaidEngine ? 1 : 0)}{(EnableMermaidLenientMode ? 1 : 0)}{(EnableNativeMathRendering ? 1 : 0)}:{(int)CodeBlockStyle}:{(ShowCodeLineNumbers ? 1 : 0)}");

    public bool DiffersInRenderOutputFrom(RenderFeatureFlags other) =>
        EnableAdaptiveProseRendering != other.EnableAdaptiveProseRendering ||
        EnableFluentCodeCard != other.EnableFluentCodeCard ||
        EnableFluentReasoningPanel != other.EnableFluentReasoningPanel ||
        EnableCitationPills != other.EnableCitationPills ||
        EnableNativeMermaidEngine != other.EnableNativeMermaidEngine ||
        EnableMermaidLenientMode != other.EnableMermaidLenientMode ||
        EnableNativeMathRendering != other.EnableNativeMathRendering ||
        CodeBlockStyle != other.CodeBlockStyle ||
        ShowCodeLineNumbers != other.ShowCodeLineNumbers;

    public bool DiffersInCodeBlockFrom(RenderFeatureFlags other) =>
        CodeBlockStyle != other.CodeBlockStyle ||
        ShowCodeLineNumbers != other.ShowCodeLineNumbers ||
        EnableFluentCodeCard != other.EnableFluentCodeCard;

    public bool DiffersInMermaidFrom(RenderFeatureFlags other) =>
        EnableNativeMermaidEngine != other.EnableNativeMermaidEngine ||
        EnableMermaidLenientMode != other.EnableMermaidLenientMode;
}
