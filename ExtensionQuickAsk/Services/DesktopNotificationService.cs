using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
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
                ? $"AI 对话异常：{info.SessionTitle}"
                : $"AI 新回复：{info.SessionTitle}";

            var body = string.IsNullOrWhiteSpace(info.Summary)
                ? (info.Status == SessionRunStatus.Error ? "请求失败，点击 Dock 栏或命令面板查看详情并重试。" : "后台回复已完成，可在 Dock 栏一键查看。")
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
            Debug.WriteLine($"[QuickAsk] Desktop toast failed: {ex.Message}");
        }
    }

    public static bool IsCommandPaletteForeground()
    {
        try
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero)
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
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
}
