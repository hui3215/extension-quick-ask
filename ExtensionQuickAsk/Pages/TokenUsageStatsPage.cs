using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Threading;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class TokenUsageStatsPage : ContentPage, IDisposable
{
    public const string CommandId = "quickask.cmd.token-usage";

    private const int DashboardLogicalWidth = 820;

    private readonly AppServices _services;
    private readonly Action? _onStatsMutated;
    private readonly bool _subscribed;
    private readonly Lock _stateLock = new();
    private readonly MarkdownContent _heatmapView = new(string.Empty);
    private readonly MarkdownContent _modelTrendView = new(string.Empty);
    private readonly HashSet<string> _excludedModels = new(StringComparer.OrdinalIgnoreCase);

    private TokenActivityMode _activityMode = TokenActivityMode.Daily;
    private TokenTrendWindow _trendWindow = TokenTrendWindow.Last7Days;
    private IContent[] _contentItems = [];
    private bool _hasRenderedOnce;
    private bool _wasEmpty;
    private bool _lastHadModelToggleBar;
    private bool _lastShowCost;
    private bool _disposed;

    public TokenUsageStatsPage(AppServices services, Action? onStatsMutated = null, bool subscribeLiveEvents = false)
    {
        _services = services;
        _onStatsMutated = onStatsMutated;
        _subscribed = subscribeLiveEvents;

        Id = CommandId;
        Name = "AI Token 用量统计";
        Title = "AI Token 用量统计";
        Icon = IconCatalog.TokenStats;
        AccentColor = IconCatalog.TokenUsageAccent;
        Details = null; // Full-width single-column analytics canvas (no right Details sidebar)

        if (_subscribed)
        {
            _services.TaskManager.TokenUsageRecorded += OnTokenUsageRecorded;
            _services.SettingsManager.Changed += OnSettingsChanged;
        }
    }

    public override IContent[] GetContent()
    {
        _services.TaskManager.MarkSessionDismissed();
        RefreshDashboard(rebuildCards: true, suppressItemsChanged: true);
        lock (_stateLock)
        {
            return _contentItems;
        }
    }

    public void Dispose()
    {
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_subscribed)
            {
                _services.TaskManager.TokenUsageRecorded -= OnTokenUsageRecorded;
                _services.SettingsManager.Changed -= OnSettingsChanged;
            }
        }
    }

    private void RefreshDashboard(bool rebuildCards, bool suppressItemsChanged = false)
    {
        var shouldRaiseItemsChanged = false;
        var itemCount = 0;

        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            var global = _services.SettingsManager.GetSnapshot();
            var showCost = global.ShowEstimatedCostInTokenStats;
            var dashboard = _services.Repository.QueryTokenUsageDashboard(_trendWindow);
            var isEmpty = dashboard.ActivityOverview.TotalRequests == 0;

            Details = null;
            IsLoading = false;

            if (isEmpty)
            {
                if (rebuildCards || !_hasRenderedOnce || !_wasEmpty)
                {
                    var emptyCard = new DashboardCardForm(
                        TokenUsageDashboardCardBuilder.BuildEmptyStateCardJson(),
                        HandleCardAction);
                    _contentItems = [emptyCard];
                    _wasEmpty = true;
                    _lastHadModelToggleBar = false;
                    _hasRenderedOnce = true;
                    shouldRaiseItemsChanged = !suppressItemsChanged;
                    itemCount = _contentItems.Length;
                }

                Commands = BuildCommands(dashboard, showCost);
            }
            else
            {
                var isDark = _services.TokenChartRenderer.IsDarkTheme;

                // Pure Native Canvas Control 1: 52-week Calendar Heatmap / Weekly Bars / Cumulative Smooth Area
                var (activityOption, activityFp) = TokenUsageChartFactory.CreateActivityChart(
                    dashboard.Heatmap,
                    _activityMode,
                    isDark);
                var heatmapEntry = _services.TokenChartRenderer.RenderOrGetCached(
                    activityFp,
                    activityOption,
                    DashboardLogicalWidth);
                _heatmapView.Body = BuildChartImageMarkdown("Token 活动视图", heatmapEntry);

                // Pure Native Canvas Control 2: Colored checkbox legend + Grouped multi-model 3-shade stacked bars
                var (trendOption, trendFp) = TokenUsageChartFactory.CreateModelTrendChart(
                    dashboard,
                    _excludedModels,
                    isDark);
                var modelChartEntry = _services.TokenChartRenderer.RenderOrGetCached(
                    trendFp,
                    trendOption,
                    DashboardLogicalWidth);
                _modelTrendView.Body = BuildChartImageMarkdown("按模型每日用量柱状图", modelChartEntry);

                var showModelToggleBar = dashboard.ModelSeries.Count >= 2;
                var structureNeedsRebuild = rebuildCards ||
                                            !_hasRenderedOnce ||
                                            _wasEmpty ||
                                            _lastHadModelToggleBar != showModelToggleBar ||
                                            _lastShowCost != showCost;

                if (structureNeedsRebuild)
                {
                    double? allTimeCostUsd = null;
                    double? windowCostUsd = null;
                    if (showCost)
                    {
                        var providersById = _services.FallbackMetadataCache.GetSnapshot().ProvidersById;
                        var reportRange = _trendWindow == TokenTrendWindow.Last30Days
                            ? TokenUsageTimeRange.Last30Days
                            : TokenUsageTimeRange.Last7Days;

                        var allTimeReport = _services.Repository.QueryTokenUsageReport(TokenUsageTimeRange.AllTime, trendDays: 1);
                        var windowReport = _services.Repository.QueryTokenUsageReport(
                            reportRange,
                            trendDays: _trendWindow == TokenTrendWindow.Last30Days ? 30 : 7);

                        allTimeCostUsd = TokenUsageDashboardCardBuilder.EstimateReportCostUsd(
                            allTimeReport,
                            providersById,
                            _services.ModelCatalog);
                        windowCostUsd = TokenUsageDashboardCardBuilder.EstimateReportCostUsd(
                            windowReport,
                            providersById,
                            _services.ModelCatalog)
                            ?? TokenUsageDashboardCardBuilder.EstimateSeriesCostUsd(
                                dashboard.ModelSeries,
                                providersById,
                                _services.ModelCatalog);
                    }

                    var activityHeaderCard = new DashboardCardForm(
                        TokenUsageDashboardCardBuilder.BuildActivityHeaderCardJson(
                            dashboard.ActivityOverview,
                            _activityMode,
                            showEstimatedCost: showCost,
                            allTimeEstimatedCostUsd: allTimeCostUsd),
                        HandleCardAction);
                    var trendKpiCard = new DashboardCardForm(
                        TokenUsageDashboardCardBuilder.BuildTrendKpiCardJson(
                            _trendWindow,
                            dashboard.TrendKpi,
                            showEstimatedCost: showCost,
                            windowEstimatedCostUsd: windowCostUsd),
                        HandleCardAction);

                    if (showModelToggleBar)
                    {
                        var modelToggleCard = new DashboardCardForm(
                            TokenUsageDashboardCardBuilder.BuildModelToggleCardJson(dashboard.ModelSeries, _excludedModels),
                            HandleCardAction);
                        _contentItems =
                        [
                            activityHeaderCard,
                            _heatmapView,
                            trendKpiCard,
                            _modelTrendView,
                            modelToggleCard,
                        ];
                    }
                    else
                    {
                        _contentItems =
                        [
                            activityHeaderCard,
                            _heatmapView,
                            trendKpiCard,
                            _modelTrendView,
                        ];
                    }

                    _wasEmpty = false;
                    _lastHadModelToggleBar = showModelToggleBar;
                    _lastShowCost = showCost;
                    _hasRenderedOnce = true;
                    shouldRaiseItemsChanged = !suppressItemsChanged;
                    itemCount = _contentItems.Length;
                }

                Commands = BuildCommands(dashboard, showCost);
            }
        }

        if (shouldRaiseItemsChanged)
        {
            RaiseItemsChanged(itemCount);
        }
    }

    private CommandResult HandleCardAction(string data)
    {
        if (string.IsNullOrWhiteSpace(data))
        {
            return CommandResult.KeepOpen();
        }

        try
        {
            var obj = JsonNode.Parse(data)?.AsObject();
            var action = obj?["action"]?.ToString();
            var value = obj?["value"]?.ToString();
            if (string.IsNullOrWhiteSpace(action))
            {
                return CommandResult.KeepOpen();
            }

            var changed = false;
            lock (_stateLock)
            {
                switch (action)
                {
                    case "activityMode":
                        var nextMode = value switch
                        {
                            "weekly" => TokenActivityMode.Weekly,
                            "cumulative" => TokenActivityMode.Cumulative,
                            _ => TokenActivityMode.Daily,
                        };
                        if (_activityMode != nextMode)
                        {
                            _activityMode = nextMode;
                            changed = true;
                        }

                        break;

                    case "trendWindow":
                        var nextWindow = string.Equals(value, "30d", StringComparison.OrdinalIgnoreCase)
                            ? TokenTrendWindow.Last30Days
                            : TokenTrendWindow.Last7Days;
                        if (_trendWindow != nextWindow)
                        {
                            _trendWindow = nextWindow;
                            changed = true;
                        }

                        break;

                    case "toggleModel":
                        if (!string.IsNullOrWhiteSpace(value))
                        {
                            if (!_excludedModels.Remove(value))
                            {
                                _excludedModels.Add(value);
                            }

                            changed = true;
                        }

                        break;

                    case "selectAllModels":
                        if (_excludedModels.Count > 0)
                        {
                            _excludedModels.Clear();
                            changed = true;
                        }

                        break;
                }
            }

            if (changed)
            {
                RefreshDashboard(rebuildCards: true);
            }
        }
        catch
        {
        }

        return CommandResult.KeepOpen();
    }

    private static string BuildChartImageMarkdown(string altText, ChartCacheEntry entry)
    {
        if (entry.State == ChartRenderState.Ready && !string.IsNullOrWhiteSpace(entry.ImageFilePath))
        {
            var fileUri = new Uri(entry.ImageFilePath, UriKind.Absolute).AbsoluteUri;
            return string.Create(
                CultureInfo.InvariantCulture,
                $"![{altText}]({fileUri}?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth={DashboardLogicalWidth})");
        }

        var detail = string.IsNullOrWhiteSpace(entry.ErrorMessage) ? string.Empty : $"（{entry.ErrorMessage}）";
        return string.Create(CultureInfo.InvariantCulture, $"「{altText}」Canvas 绘制异常{detail}，请按 **Ctrl+R** 重试或按 **Ctrl+Shift+C** 复制文本统计报告。");
    }

    private IContextItem[] BuildCommands(TokenUsageDashboardData dashboard, bool showCost)
    {
        var reportRange = _trendWindow == TokenTrendWindow.Last30Days
            ? TokenUsageTimeRange.Last30Days
            : TokenUsageTimeRange.Last7Days;

        var items = new List<IContextItem>
        {
            new CommandContextItem(new AnonymousCommand(() =>
            {
                _services.TokenChartRenderer.ClearCache();
                RefreshDashboard(rebuildCards: true);
            })
            {
                Name = "刷新统计看板",
                Icon = IconCatalog.Regenerate,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = "刷新统计看板",
                Icon = IconCatalog.Regenerate,
                RequestedShortcut = KeyboardShortcuts.RegenerateOrRefresh,
            },
            new CommandContextItem(new AnonymousCommand(() =>
            {
                var report = _services.Repository.QueryTokenUsageReport(reportRange, trendDays: _trendWindow == TokenTrendWindow.Last30Days ? 30 : 7);
                var md = TokenUsageReportFormatter.BuildDashboardMarkdownReport(dashboard, report, showCost);
                ClipboardHelper.SetText(md);
            })
            {
                Name = "复制 Markdown 统计报告",
                Icon = IconCatalog.Copy,
                Result = CommandResult.ShowToast(new ToastArgs
                {
                    Message = "已复制全插件 Token 统计 Markdown 报告",
                    Result = CommandResult.KeepOpen(),
                }),
            })
            {
                Title = "复制完整 Markdown 统计报告",
                Subtitle = "含活跃度指标、同比趋势与按日期/按模型消耗明细",
                Icon = IconCatalog.Copy,
                RequestedShortcut = KeyboardShortcuts.CopyFullReply,
            },
            new Separator(),
            new CommandContextItem(new AnonymousCommand(() =>
            {
                lock (_stateLock)
                {
                    _trendWindow = _trendWindow == TokenTrendWindow.Last7Days
                        ? TokenTrendWindow.Last30Days
                        : TokenTrendWindow.Last7Days;
                }

                RefreshDashboard(rebuildCards: true);
            })
            {
                Name = _trendWindow == TokenTrendWindow.Last7Days ? "切换趋势周期：近 30 日" : "切换趋势周期：近 7 日",
                Icon = IconCatalog.Calendar,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = _trendWindow == TokenTrendWindow.Last7Days ? "切换趋势周期：近 30 日" : "切换趋势周期：近 7 日",
                Icon = IconCatalog.Calendar,
                RequestedShortcut = KeyboardShortcuts.SecondaryAction,
            },
            new CommandContextItem(new AnonymousCommand(() =>
            {
                lock (_stateLock)
                {
                    _activityMode = _activityMode switch
                    {
                        TokenActivityMode.Daily => TokenActivityMode.Weekly,
                        TokenActivityMode.Weekly => TokenActivityMode.Cumulative,
                        _ => TokenActivityMode.Daily,
                    };
                }

                RefreshDashboard(rebuildCards: true);
            })
            {
                Name = "切换活动视图（每日 / 每周 / 累计）",
                Icon = IconCatalog.TokenStats,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = "切换活动视图（每日 → 每周 → 累计）",
                Icon = IconCatalog.TokenStats,
            },
        };

        if (_excludedModels.Count > 0)
        {
            items.Add(new CommandContextItem(new AnonymousCommand(() =>
            {
                lock (_stateLock)
                {
                    _excludedModels.Clear();
                }

                RefreshDashboard(rebuildCards: true);
            })
            {
                Name = "显示全部模型",
                Icon = IconCatalog.CheckMark,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = "恢复显示全部模型",
                Icon = IconCatalog.CheckMark,
            });
        }

        items.Add(new Separator());
        items.Add(new CommandContextItem(new AnonymousCommand(() =>
        {
            var report = _services.Repository.QueryTokenUsageReport(reportRange, trendDays: _trendWindow == TokenTrendWindow.Last30Days ? 30 : 7);
            var path = _services.ExportService.ExportTokenUsageDashboardMarkdown(dashboard, report, showCost);
            ClipboardHelper.SetText(path);
        })
        {
            Name = "导出 Markdown 统计报告",
            Icon = IconCatalog.Export,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = $"已导出 Markdown 报告至 {_services.ExportService.ExportDirectory}（路径已复制）",
                Result = CommandResult.KeepOpen(),
            }),
        })
        {
            Title = "导出统计报告为 .md 文件",
            Subtitle = $"保存至 {_services.ExportService.ExportDirectory}",
            Icon = IconCatalog.Export,
        });

        items.Add(new CommandContextItem(new AnonymousCommand(() =>
        {
            var records = _services.Repository.QueryTokenUsageRecordsForExport(TokenUsageTimeRange.AllTime);
            var path = _services.ExportService.ExportTokenUsageCsv(records);
            ClipboardHelper.SetText(path);
        })
        {
            Name = "导出 CSV 明细账单",
            Icon = IconCatalog.Export,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = $"已导出全部 CSV 用量明细至 {_services.ExportService.ExportDirectory}（路径已复制）",
                Result = CommandResult.KeepOpen(),
            }),
        })
        {
            Title = "导出全部原始明细为 .csv 文件",
            Subtitle = "UTF-8 BOM 格式，可直接用 Excel 打开分析",
            Icon = IconCatalog.Export,
        });

        if (dashboard.ActivityOverview.TotalRequests == 0)
        {
            items.Add(new CommandContextItem(new QuickAskLauncherPage(_services))
            {
                Title = "发起快速提问",
                Icon = IconCatalog.QuickAsk,
            });
        }
        else
        {
            items.Add(new Separator());
            items.Add(new CommandContextItem(new AnonymousCommand(null)
            {
                Name = "重置历史统计",
                Icon = IconCatalog.Delete,
                Result = CommandResult.Confirm(new ConfirmationArgs
                {
                    Title = "确认清空全部 Token 用量历史统计？",
                    Description = "仅清空独立 Token 账本记录，不会影响您的任何历史会话、长期记忆、待办清单与 API 密钥。",
                    IsPrimaryCommandCritical = true,
                    PrimaryCommand = new AnonymousCommand(() =>
                    {
                        _services.Repository.ResetTokenUsageHistory();
                        lock (_stateLock)
                        {
                            _excludedModels.Clear();
                        }

                        _services.TokenChartRenderer.ClearCache();
                        _onStatsMutated?.Invoke();
                        RefreshDashboard(rebuildCards: true);
                    })
                    {
                        Name = "确认清空统计",
                        Result = CommandResult.ShowToast(new ToastArgs
                        {
                            Message = "已重置全部历史 Token 用量统计",
                            Result = CommandResult.KeepOpen(),
                        }),
                    },
                }),
            })
            {
                Title = "重置全部历史统计",
                Subtitle = "仅清空用量账本，不影响会话、记忆与待办",
                Icon = IconCatalog.Delete,
                IsCritical = true,
                RequestedShortcut = KeyboardShortcuts.DeleteSession,
            });
        }

        return [.. items];
    }

    private void OnTokenUsageRecorded()
    {
        RefreshDashboard(rebuildCards: true);
    }

    private void OnSettingsChanged()
    {
        var showCost = _services.SettingsManager.GetSnapshot().ShowEstimatedCostInTokenStats;
        bool needsRefresh;
        lock (_stateLock)
        {
            needsRefresh = !_disposed && _hasRenderedOnce && _lastShowCost != showCost;
        }

        if (needsRefresh)
        {
            RefreshDashboard(rebuildCards: true);
        }
    }

    private sealed partial class DashboardCardForm : FormContent
    {
        private readonly Func<string, CommandResult> _onAction;

        public DashboardCardForm(string templateJson, Func<string, CommandResult> onAction)
        {
            _onAction = onAction;
            TemplateJson = templateJson;
        }

        public override ICommandResult SubmitForm(string inputs, string data) => _onAction(data);
    }
}
