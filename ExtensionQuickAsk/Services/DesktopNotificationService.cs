using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Utilities;
using ExtensionQuickAsk.Localization;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace ExtensionQuickAsk.Services;

internal static class DesktopNotificationService
{
    private const string UnpackagedAppUserModelId = "Springhui.ExtensionQuickAsk";

    public static void NotifyBackgroundCompletion(BackgroundNotificationInfo info) =>
        NotifyBackgroundCompletion(info, GlobalChatSettings.Default);

    public static void NotifyBackgroundCompletion(BackgroundNotificationInfo info, GlobalChatSettings settings)
    {
        if (!settings.EnableDesktopNotifications || settings.NotificationMode == DesktopNotificationMode.Muted)
        {
            return;
        }

        if (settings.NotificationMode == DesktopNotificationMode.ErrorsOnly && info.Status != SessionRunStatus.Error)
        {
            return;
        }

        try
        {
            var heading = info.Status == SessionRunStatus.Error
                ? UiStrings.NotifChatErrorHeading(info.SessionTitle)
                : UiStrings.NotifChatReplyHeading(info.SessionTitle);

            var body = string.IsNullOrWhiteSpace(info.Summary)
                ? (info.Status == SessionRunStatus.Error ? UiStrings.NotifChatErrorFallbackBody : UiStrings.NotifChatReplyFallbackBody)
                : info.Summary;

            var escapedHeading = SecurityElement.Escape(heading) ?? heading;
            var escapedBody = SecurityElement.Escape(body) ?? body;
            var audioXml = settings.SilentDesktopNotifications ? "<audio silent=\"true\" />" : string.Empty;

            var toastXmlString = $"""
                <toast>
                    <visual>
                        <binding template="ToastGeneric">
                            <text>{escapedHeading}</text>
                            <text>{escapedBody}</text>
                        </binding>
                    </visual>
                    {audioXml}
                </toast>
                """;

            var xmlDoc = new XmlDocument();
            xmlDoc.LoadXml(toastXmlString);
            var toast = new ToastNotification(xmlDoc)
            {
                Tag = info.SessionId.Length > 16 ? info.SessionId[..16] : info.SessionId,
                Group = "QuickAskAiChat",
            };

            try
            {
                ToastNotificationManager.CreateToastNotifier().Show(toast);
            }
            catch (Exception)
            {
                // Fallback for unpackaged (WinGet EXE) deployments without MSIX package identity
                ToastNotificationManager.CreateToastNotifier(UnpackagedAppUserModelId).Show(toast);
            }
        }
        catch (Exception ex)
        {
            DiagnosticLogger.LogWarning("Notification", $"Desktop toast failed: {ex.Message}");
        }
    }

    public static void NotifyTodoReminder(TodoItem todo, GlobalChatSettings settings)
    {
        if (!settings.EnableTodoReminders ||
            !settings.EnableDesktopNotifications ||
            settings.NotificationMode == DesktopNotificationMode.Muted)
        {
            return;
        }

        try
        {
            var priorityLabel = TodoMetadata.GetPriorityDisplayName(todo.Priority);
            var heading = UiStrings.NotifTodoHeading(priorityLabel, todo.Title);
            var bodyParts = new System.Collections.Generic.List<string>(3);
            if (!string.IsNullOrWhiteSpace(todo.Category))
            {
                bodyParts.Add($"#{todo.Category}");
            }

            if (todo.DueAtUtc.HasValue)
            {
                bodyParts.Add(UiStrings.NotifTodoDue(TodoQuickInputParser.FormatDueBadge(todo.DueAtUtc)));
            }

            if (!string.IsNullOrWhiteSpace(todo.Notes))
            {
                var snippet = todo.Notes.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal).Trim();
                bodyParts.Add(snippet.Length <= 80 ? snippet : snippet[..79] + "…");
            }

            var body = bodyParts.Count > 0 ? string.Join(" · ", bodyParts) : UiStrings.NotifTodoFallbackBody;
            var escapedHeading = SecurityElement.Escape(heading) ?? heading;
            var escapedBody = SecurityElement.Escape(body) ?? body;
            var audioXml = settings.SilentDesktopNotifications ? "<audio silent=\"true\" />" : string.Empty;

            var toastXmlString = $"""
                <toast>
                    <visual>
                        <binding template="ToastGeneric">
                            <text>{escapedHeading}</text>
                            <text>{escapedBody}</text>
                        </binding>
                    </visual>
                    {audioXml}
                </toast>
                """;

            var xmlDoc = new XmlDocument();
            xmlDoc.LoadXml(toastXmlString);
            var tag = todo.Id.Length > 16 ? todo.Id[..16] : todo.Id;
            var toast = new ToastNotification(xmlDoc)
            {
                Tag = tag,
                Group = "QuickAskTodo",
            };

            try
            {
                ToastNotificationManager.CreateToastNotifier().Show(toast);
            }
            catch (Exception)
            {
                ToastNotificationManager.CreateToastNotifier(UnpackagedAppUserModelId).Show(toast);
            }
        }
        catch (Exception ex)
        {
            DiagnosticLogger.LogWarning("Notification", $"Todo reminder toast failed: {ex.Message}");
        }
    }

    public static bool IsCommandPaletteForeground()
    {
        try
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero || !IsWindowVisible(hwnd))
            {
                return false;
            }

            _ = GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == 0)
            {
                return false;
            }

            using var proc = Process.GetProcessById((int)pid);
            var name = proc.ProcessName;
            return name.Contains("CmdPal", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("CommandPalette", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
}
