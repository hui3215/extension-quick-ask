using System.Globalization;
using ExtensionQuickAsk.Core.Localization;

namespace ExtensionQuickAsk.Localization;

internal static partial class UiStrings
{
    // Render Debugger (Spec 12.7)
    public static string TopRenderDebuggerTitle => AppLocalization.T("渲染调试台 · AI Chat", "Render Debugger · AI Chat");
    public static string TopRenderDebuggerSubtitle => AppLocalization.T(
        "逐项查看测试用例集、新旧对照、剪贴板实测与 Command Palette 能力探针",
        "Inspect corpus fixtures, new-vs-legacy comparisons, clipboard rendering & CmdPal capability probes");

    public static string RenderDebuggerPageTitle => AppLocalization.T("渲染调试台 · Render Debugger", "Render Debugger");
    public static string RenderDebuggerPlaceholder => AppLocalization.T(
        "搜索内置样本、图族或探针（支持剪贴板实测与批量导出）…",
        "Search corpus samples, diagram families, or probes (supports clipboard & batch export)…");

    public static string RenderDebugFilterAll => AppLocalization.T("全部", "All");
    public static string RenderDebugFilterProbes => AppLocalization.T("探针与工具", "Probes & Tools");
    public static string RenderDebugFilterMarkdown => AppLocalization.T("正文与代码", "Prose & Code");
    public static string RenderDebugFilterMathSecurity => AppLocalization.T("公式与安全", "Math & Security");
    public static string RenderDebugFilterMermaid => AppLocalization.T("Mermaid", "Mermaid");
    public static string RenderDebugFilterCustom => AppLocalization.T("自定义样本", "Custom");

    public static string RenderDebugProbesItemTitle => AppLocalization.T("M0 · Command Palette 宿主能力实测（7 项探针）", "M0 · Command Palette Capability Probes (7 Probes)");
    public static string RenderDebugProbesItemSubtitle => AppLocalization.T(
        "实测卡片表面、TextBlock 转义、7 语义色、ToggleVisibility、Submit 原地刷新、表格与本地图片",
        "Verify card surfaces, TextBlock escaping, 7 semantic colors, ToggleVisibility, Submit refresh, tables & file:// media");

    public static string RenderDebugClipboardItemTitle => AppLocalization.T("从剪贴板渲染 Markdown", "Render Markdown from Clipboard");
    public static string RenderDebugClipboardItemSubtitle => AppLocalization.T(
        "读取当前剪贴板文本并用完整渲染与诊断管线实时预览",
        "Read current clipboard text and preview it through the full render + diagnostics pipeline");

    public static string RenderDebugOpenCustomFolderTitle => AppLocalization.T("打开自定义样本文件夹", "Open Custom Samples Folder");
    public static string RenderDebugOpenCustomFolderSubtitle(string path) => AppLocalization.IsZh
        ? $"放入任意 .md 文件即可在此列表预览 · {path}"
        : $"Drop any .md files here to preview in this list · {path}";

    public static string RenderDebugBatchExportTitle => AppLocalization.T("批量导出全部样本与诊断", "Batch Export All Samples & Diagnostics");
    public static string RenderDebugBatchExportSubtitle => AppLocalization.T(
        "将全部样本的归一化结果、卡片 JSON 与诊断信息导出到本地目录（零上传）",
        "Export normalized Markdown, card JSON payloads, and diagnostics locally (zero uploads)");

    public static string RenderDebugExportSuccessToast(int sampleCount, int fileCount) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"已导出 {sampleCount} 份样本（共 {fileCount} 个文件）并打开目录")
        : string.Create(CultureInfo.InvariantCulture, $"Exported {sampleCount} samples ({fileCount} files) and opened folder");

    public static string RenderDebugExportFailedToast(string err) => AppLocalization.IsZh
        ? $"批量导出失败：{err}"
        : $"Batch export failed: {err}";

    public static string RenderDebugSectionCompareNew => AppLocalization.T(
        "### [新版预览] 归一化 + Fluent 代码卡片 + 链接白名单\n\n---",
        "### [New Preview] Normalized + Fluent Code Cards + Link Whitelist\n\n---");

    public static string RenderDebugSectionCompareLegacy => AppLocalization.T(
        "---\n\n### [旧版对照] 原有 MarkdownContent + 旧代码卡片（仍启用链接白名单）\n\n---",
        "---\n\n### [Legacy Baseline] Existing MarkdownContent + Legacy Code Cards (Link Whitelist Active)\n\n---");

    public static string RenderDebugCmdToggleCompare(bool isCompare) => isCompare
        ? AppLocalization.T("切换为单栏新版预览", "Switch to Single New Preview")
        : AppLocalization.T("切换为新旧上下对照模式", "Switch to New vs Legacy Compare Mode");

    public static string RenderDebugCmdToggleLineNumbers(bool enabled) => enabled
        ? AppLocalization.T("关闭代码行号预览", "Hide Code Line Numbers Preview")
        : AppLocalization.T("开启代码行号预览（双列对齐测试）", "Show Code Line Numbers Preview");

    public static string RenderDebugCmdCopyCardJson => AppLocalization.T("复制 Adaptive Card JSON", "Copy Adaptive Card JSON");
    public static string RenderDebugCmdCopyDiagnostics => AppLocalization.T("复制诊断摘要", "Copy Diagnostics Summary");
    public static string RenderDebugCmdClearCacheRerender => AppLocalization.T("清理缓存并重新渲染", "Clear Caches & Re-render");
    public static string RenderDebugCmdRefreshClipboard => AppLocalization.T("重新读取剪贴板", "Reload from Clipboard");

    public static string RenderDebugNoCardJsonToast => AppLocalization.T("该样本未生成 Adaptive Card JSON", "No Adaptive Card JSON generated for this sample");
    public static string RenderDebugCopiedCardJsonToast(int count) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"已复制 {count} 张卡片的 JSON")
        : string.Create(CultureInfo.InvariantCulture, $"Copied JSON for {count} {(count == 1 ? "card" : "cards")}");
    public static string RenderDebugCopiedDiagnosticsToast => AppLocalization.T("已复制渲染诊断摘要", "Render diagnostics summary copied");
    public static string RenderDebugCachesClearedToast => AppLocalization.T("已清理渲染缓存并重新生成", "Render caches cleared and re-rendered");
    public static string RenderDebugClipboardEmptyMd => AppLocalization.T(
        "> *剪贴板中暂无文本内容。复制任意 Markdown 或 Mermaid 片段后按「重新读取剪贴板」。*",
        "> *No text found in clipboard. Copy any Markdown or Mermaid snippet and click 'Reload from Clipboard'.*");

    public static string RenderDebugDiagCardTitle => AppLocalization.T("渲染诊断面板 · Diagnostics", "Render Diagnostics Panel");
    public static string RenderDebugProbeCounterToast(int count, string source) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"探针 4 已触发原地刷新 #{count}（来源：{source}）")
        : string.Create(CultureInfo.InvariantCulture, $"Probe 4 triggered in-place refresh #{count} (source: {source})");
    public static string RenderDebugProbeNoopToast => AppLocalization.T("探针按钮点击正常响应", "Probe action responded normally");
}
