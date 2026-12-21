using System.Globalization;
using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Localization;

public static partial class CoreStrings
{
    public static string DefaultSessionTitle => AppLocalization.T("新对话", "New Chat");
    public static string DefaultQuickAskTitle => AppLocalization.T("快速提问", "Quick Ask");
    public static string DefaultAiChatTitle => AppLocalization.T("AI 对话", "AI Chat");
    public static string AttachmentTitlePrefix(string fileName) => AppLocalization.IsZh
        ? $"附件：{fileName}"
        : $"Attachment: {fileName}";

    // Memory categories & defaults
    public static string MemoryCategoryDisplayName(string normalizedCategory) => normalizedCategory switch
    {
        MemoryCategories.Preference => AppLocalization.T("偏好", "Preference"),
        MemoryCategories.Profile => AppLocalization.T("个人背景", "Profile"),
        MemoryCategories.Project => AppLocalization.T("项目与技术栈", "Project & Stack"),
        MemoryCategories.Rule => AppLocalization.T("长期约束", "Rule"),
        _ => AppLocalization.T("事实笔记", "Fact & Note"),
    };

    public static string MemoryCategoryShortLabel(string normalizedCategory) => normalizedCategory switch
    {
        MemoryCategories.Preference => AppLocalization.T("偏好", "Pref"),
        MemoryCategories.Profile => AppLocalization.T("背景", "Profile"),
        MemoryCategories.Project => AppLocalization.T("项目", "Project"),
        MemoryCategories.Rule => AppLocalization.T("约束", "Rule"),
        _ => AppLocalization.T("笔记", "Note"),
    };

    public static string UntitledMemory => AppLocalization.T("未命名记忆", "Untitled Memory");

    // Todo metadata & due badges
    public static string TodoPriorityDisplayName(TodoPriority priority) => priority switch
    {
        TodoPriority.Urgent => AppLocalization.T("紧急", "Urgent"),
        TodoPriority.High => AppLocalization.T("高优", "High"),
        TodoPriority.Medium => AppLocalization.T("中优", "Medium"),
        TodoPriority.Low => AppLocalization.T("低优", "Low"),
        _ => AppLocalization.T("中优", "Medium"),
    };

    public static string TodoStatusDisplayName(TodoStatus status) => status switch
    {
        TodoStatus.Pending => AppLocalization.T("待办", "Pending"),
        TodoStatus.InProgress => AppLocalization.T("进行中", "In Progress"),
        TodoStatus.Completed => AppLocalization.T("已完成", "Completed"),
        TodoStatus.Archived => AppLocalization.T("已归档", "Archived"),
        _ => AppLocalization.T("待办", "Pending"),
    };

    public static string TodoOverdueDays(int days) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"逾期 {days} 天")
        : string.Create(CultureInfo.InvariantCulture, $"Overdue {days}d");

    public static string TodoOverdueTime(string hhmm) => AppLocalization.IsZh
        ? $"已逾期 {hhmm}"
        : $"Overdue {hhmm}";

    public static string TodoDueToday => AppLocalization.T("今日到期", "Due Today");
    public static string TodoDayToday => AppLocalization.T("今天", "Today");
    public static string TodoDayTomorrow => AppLocalization.T("明天", "Tomorrow");
    public static string TodoDayAfterTomorrow => AppLocalization.T("后天", "In 2 days");

    public static string TodoChecklistNotePrefix => AppLocalization.T("备注：", "Notes: ");
    public static string TodoFieldTitle => AppLocalization.T("任务标题", "Title");
    public static string TodoFieldPriority => AppLocalization.T("优先级", "Priority");
    public static string TodoFieldStatus => AppLocalization.T("当前状态", "Status");
    public static string TodoFieldCategory => AppLocalization.T("分类", "Category");
    public static string TodoFieldDue => AppLocalization.T("截止时间", "Due");
    public static string TodoFieldNotes => AppLocalization.T("任务备注", "Notes");
    public static string TodoDueInlinePrefix(string badge) => AppLocalization.IsZh
        ? $" · 截止 {badge}"
        : $" · Due {badge}";
    public static string TodoInProgressInline => AppLocalization.T(" · [进行中]", " · [In Progress]");

    // QuickPromptParser preset titles
    public static string QuickPresetMemories => AppLocalization.T("长期记忆库", "Long-Term Memory");
    public static string QuickPresetRemember => AppLocalization.T("记入长期记忆", "Save to Memory");
    public static string QuickPresetTodos => AppLocalization.T("待办清单", "Todo List");
    public static string QuickPresetAddTodo => AppLocalization.T("快速新建待办", "Quick Add Todo");
    public static string QuickPresetWebSearch => AppLocalization.T("联网搜索", "Web Search");

    // ChatTaskManager task status/result messages
    public static string SessionNotFound => AppLocalization.T("会话不存在。", "Session not found.");
    public static string StopBeforeExtractTodos => AppLocalization.T(
        "当前会话正在生成，请先停止生成再提取待办。",
        "Generation is in progress. Please stop it before extracting todos.");
    public static string LocalExtractedTodos(int added, int skipped)
    {
        if (added > 0)
        {
            return AppLocalization.IsZh
                ? (skipped > 0 ? $"已本地零消耗提取 {added} 条待办（去重 {skipped} 条）" : $"已本地零消耗提取 {added} 条待办")
                : (skipped > 0 ? $"Extracted {added} {(added == 1 ? "todo" : "todos")} locally ({skipped} duplicate{(skipped == 1 ? "" : "s")} skipped)" : $"Extracted {added} {(added == 1 ? "todo" : "todos")} locally");
        }

        return AppLocalization.IsZh
            ? $"检测到的 {skipped} 条待办均已在清单中"
            : $"All {skipped} detected {(skipped == 1 ? "todo is" : "todos are")} already in your list";
    }

    public static string NoContentToExtractTodos => AppLocalization.T(
        "当前会话暂无可提取的对话内容。",
        "No conversation content available to extract todos from.");
    public static string AiExtractTodosFailed(string error) => AppLocalization.IsZh
        ? $"AI 提取待办失败：{error}"
        : $"AI todo extraction failed: {error}";
    public static string NoActionableTodosFound => AppLocalization.T(
        "未在当前对话中发现可执行的待办事项",
        "No actionable todos found in this conversation.");
    public static string AiExtractedTodos(int added, int skipped)
    {
        if (added > 0)
        {
            return AppLocalization.IsZh
                ? (skipped > 0 ? $"已 AI 智能提取 {added} 条待办（自动去重 {skipped} 条）" : $"已 AI 智能提取 {added} 条待办并加入清单")
                : (skipped > 0 ? $"AI extracted {added} {(added == 1 ? "todo" : "todos")} ({skipped} duplicate{(skipped == 1 ? "" : "s")} skipped)" : $"AI extracted and added {added} {(added == 1 ? "todo" : "todos")}");
        }

        return AppLocalization.IsZh
            ? $"提取的 {skipped} 条待办均已存在，未重复添加"
            : $"All {skipped} extracted {(skipped == 1 ? "todo" : "todos")} already exist; none added";
    }

    public static string StopBeforeExtractMemories => AppLocalization.T(
        "当前会话正在生成，请先停止生成再提炼记忆。",
        "Generation is in progress. Please stop it before extracting memories.");
    public static string NoContentToExtractMemories => AppLocalization.T(
        "当前会话暂无可提炼的对话内容。",
        "No conversation content available to extract memories from.");
    public static string AiExtractMemoriesFailed(string error) => AppLocalization.IsZh
        ? $"提炼记忆失败：{error}"
        : $"Memory extraction failed: {error}";
    public static string NoNewMemoriesFound => AppLocalization.T(
        "本次对话未发现需要长期记忆的新信息",
        "No new long-term memories found in this conversation.");
    public static string AiExtractedMemories(int added, int skipped)
    {
        if (added > 0)
        {
            return AppLocalization.IsZh
                ? (skipped > 0 ? $"已提炼并保存 {added} 条长期记忆（自动去重 {skipped} 条）" : $"已提炼并保存 {added} 条长期记忆")
                : (skipped > 0 ? $"Extracted and saved {added} {(added == 1 ? "memory" : "memories")} ({skipped} duplicate{(skipped == 1 ? "" : "s")} skipped)" : $"Extracted and saved {added} {(added == 1 ? "memory" : "memories")}");
        }

        return AppLocalization.IsZh
            ? $"提炼的 {skipped} 条记忆均已存在，未重复保存"
            : $"All {skipped} extracted {(skipped == 1 ? "memory" : "memories")} already exist; none added";
    }

    public static string ContextResetDivider => AppLocalization.T("--- 新上下文 ---", "--- New Context ---");
    public static string ContextCompressedDivider => AppLocalization.T("--- 已压缩历史上下文 ---", "--- Compressed Earlier Context ---");
    public static string StopBeforeCompressContext => AppLocalization.T(
        "当前会话正在生成，请先停止生成再压缩上下文。",
        "Generation is in progress. Please stop it before compressing context.");
    public static string InsufficientContextToCompress => AppLocalization.T(
        "当前有效上下文不足 1 轮，无需压缩摘要。",
        "Less than 1 active turn in context; nothing to compress.");
    public static string SummaryGenerationFailed(string error) => AppLocalization.IsZh
        ? $"生成摘要失败：{error}"
        : $"Failed to generate summary: {error}";
    public static string EmptySummaryReturned => AppLocalization.T(
        "模型未返回有效摘要内容。",
        "The model did not return a valid summary.");
    public static string ContextCompressedSuccess(int charCount) => AppLocalization.IsZh
        ? $"已将早期上下文压缩为 {charCount} 字摘要并开启新上下文"
        : $"Compressed earlier context into a {charCount}-character summary and started a fresh context";

    public static string ProviderDisabledError(string displayName) => AppLocalization.IsZh
        ? $"[{displayName}] 当前已被停用，请在「模型与 API 配置」中启用后再试。"
        : $"[{displayName}] is currently disabled. Please enable it in 'AI Models & API Config' and retry.";
    public static string BlockedToolErrorJson(string toolName) => AppLocalization.IsZh
        ? $"工具 {toolName} 当前未启用或不受支持。"
        : $"Tool '{toolName}' is currently disabled or unsupported.";
    public static string BlockedToolDisplayNote(string toolName) => AppLocalization.IsZh
        ? $"> **工具调用** · 已拦截未启用工具 `{toolName}`"
        : $"> **Tool Call** · Blocked disabled tool `{toolName}`";
    public static string EmptyModelResponseError(string baseUrl, string model) => AppLocalization.IsZh
        ? $"模型未返回任何有效内容（请求已结束但未解析到文本）。请检查 Base URL（{baseUrl}）与模型名称（{model}）是否匹配，或前往「模型与 API 配置」测试连通性。"
        : $"The model returned no valid content (stream ended with no text). Verify Base URL ({baseUrl}) and model ({model}), or test connectivity in 'AI Models & API Config'.";
    public static string GenerationErrorPrefix(string message) => AppLocalization.IsZh
        ? $"生成异常：{message}"
        : $"Generation error: {message}";
    public static string NotificationEmptyReplyPreview => AppLocalization.T(
        "回复已生成完成，点击查看详情。",
        "Reply finished generating. Click to view details.");
}
