using Microsoft.Extensions.Logging;
using System.Globalization;
using Avalonia.Collections;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using LiveChartsCore;
using LiveChartsCore.Defaults;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using LogAnalyzerForWindows.Interfaces;
using LogAnalyzerForWindows.Models;
using LogAnalyzerForWindows.ViewModels.Messages;
using SkiaSharp;

namespace LogAnalyzerForWindows.ViewModels;

/// <remarks>Used from the UI thread; messages are sent on the UI thread.</remarks>
internal sealed partial class DashboardViewModel : ObservableObject, IDisposable,
    IRecipient<MonitoringStateChangedMessage>,
    IRecipient<LogsSavedMessage>,
    IRecipient<HistoryChangedMessage>
{
    private readonly ILogStatisticsService _statisticsService;
    private readonly IMessenger _messenger;
    private readonly ILogger _logger;
    private CancellationTokenSource? _loadingCts;
    private bool _disposed;

    public DashboardViewModel(
        ILogStatisticsService statisticsService,
        IMessenger messenger,
        ILogger<DashboardViewModel> logger)
    {
        _logger = logger;
        _statisticsService = statisticsService ?? throw new ArgumentNullException(nameof(statisticsService));
        _messenger = messenger ?? throw new ArgumentNullException(nameof(messenger));

        InitializeChartAxes();
        _messenger.RegisterAll(this);
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial SessionFilterOption? SelectedSession { get; set; }

    public AvaloniaList<SessionFilterOption> AvailableSessions { get; } = [SessionFilterOption.AllSessions];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotalLogs), nameof(ErrorCount), nameof(WarningCount), nameof(InformationCount))]
    public partial LogStatistics? Statistics { get; private set; }

    [ObservableProperty]
    public partial string StatusMessage { get; private set; } = "Ready";

    public int TotalLogs => Statistics?.TotalLogs ?? 0;
    public int ErrorCount => Statistics?.ErrorCount ?? 0;
    public int WarningCount => Statistics?.WarningCount ?? 0;
    public int InformationCount => Statistics?.InformationCount ?? 0;

    [ObservableProperty]
    public partial ISeries[] LevelPieSeries { get; private set; } = [];

    [ObservableProperty]
    public partial ISeries[] TimelineSeries { get; private set; } = [];

    [ObservableProperty]
    public partial Axis[] TimelineXAxes { get; private set; } = [];

    [ObservableProperty]
    public partial Axis[] TimelineYAxes { get; private set; } = [];

    [ObservableProperty]
    public partial Axis[] EventIdsXAxes { get; private set; } = [];

    [ObservableProperty]
    public partial Axis[] EventIdsYAxes { get; private set; } = [];

    [ObservableProperty]
    public partial ISeries[] TopSourcesSeries { get; private set; } = [];

    [ObservableProperty]
    public partial Axis[] SourcesXAxes { get; private set; } = [];

    [ObservableProperty]
    public partial Axis[] SourcesYAxes { get; private set; } = [];

    [ObservableProperty]
    public partial ISeries[] TopEventIdsSeries { get; private set; } = [];

    partial void OnSelectedSessionChanged(SessionFilterOption? value) => _ = LoadDashboardDataAsync();

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private Task RefreshAsync() => LoadDashboardDataAsync();

    private bool CanRefresh() => !IsLoading;

    public void Receive(MonitoringStateChangedMessage message)
    {
        if (!message.IsMonitoring)
        {
            _ = ReloadAllAsync();
        }
    }

    public void Receive(LogsSavedMessage message) => _ = LoadSessionsAsync();

    public void Receive(HistoryChangedMessage message) => _ = ReloadAllAsync();

    /// <summary>
    /// Reloads the session list and the charts after the stored data changed.
    /// </summary>
    public async Task ReloadAllAsync()
    {
        await _statisticsService.InvalidateCacheAsync();
        await LoadSessionsAsync();
        await LoadDashboardDataAsync();
    }

    public async Task LoadSessionsAsync()
    {
        try
        {
            var sessions = await _statisticsService.GetSessionsAsync();
            var previous = SelectedSession;

            AvailableSessions.Clear();
            AvailableSessions.Add(SessionFilterOption.AllSessions);
            AvailableSessions.AddRange(sessions.Select(SessionFilterOption.ForSession));

            // Records compare by value: keep the selection if that session still exists.
            SelectedSession = previous is not null && AvailableSessions.Contains(previous)
                ? previous
                : SessionFilterOption.AllSessions;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.Data.Common.DbException)
        {
            LogLoadSessionsFailed(_logger, ex);
        }
    }

    public async Task LoadDashboardDataAsync()
    {
        if (_loadingCts != null)
        {
            await _loadingCts.CancelAsync();
            _loadingCts.Dispose();
        }

        _loadingCts = new CancellationTokenSource();
        var token = _loadingCts.Token;

        IsLoading = true;
        StatusMessage = "Loading dashboard data...";

        try
        {
            var sessionId = SelectedSession?.SessionId;

            var stats = await _statisticsService.GetStatisticsAsync(sessionId, token);
            var timeSeries = await _statisticsService.GetTimeSeriesAsync(sessionId, TimeSpan.FromHours(1), token);
            var topSources = await _statisticsService.GetTopSourcesAsync(10, sessionId, token);
            var topEventIds = await _statisticsService.GetTopEventIdsAsync(10, sessionId, token);

            token.ThrowIfCancellationRequested();

            Statistics = stats;
            UpdateLevelPieChart(stats);
            UpdateTimelineChart(timeSeries);
            UpdateTopSourcesChart(topSources);
            UpdateTopEventIdsChart(topEventIds);

            StatusMessage = $"Dashboard loaded. Total: {stats.TotalLogs} logs";
        }
        catch (OperationCanceledException)
        {
            // A newer load replaced this one.
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.Data.Common.DbException)
        {
            LogLoadDashboardFailed(_logger, ex);
            StatusMessage = $"Error: {ex.Message}";
        }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                IsLoading = false;
            }
        }
    }

    private void InitializeChartAxes()
    {
        TimelineXAxes =
        [
            new Axis
            {
                Name = "Time",
                NamePaint = new SolidColorPaint(ChartPalette.AxisName),
                LabelsPaint = new SolidColorPaint(ChartPalette.AxisLabels),
                LabelsRotation = 45
            }
        ];

        TimelineYAxes =
        [
            new Axis
            {
                Name = "Count",
                NamePaint = new SolidColorPaint(ChartPalette.AxisName),
                LabelsPaint = new SolidColorPaint(ChartPalette.AxisLabels),
                MinLimit = 0
            }
        ];

        SourcesXAxes =
        [
            new Axis
            {
                Labels = [],
                LabelsPaint = new SolidColorPaint(ChartPalette.AxisLabels),
                LabelsRotation = 45
            }
        ];

        SourcesYAxes =
        [
            new Axis
            {
                Name = "Count",
                NamePaint = new SolidColorPaint(ChartPalette.AxisName),
                LabelsPaint = new SolidColorPaint(ChartPalette.AxisLabels),
                MinLimit = 0
            }
        ];

        EventIdsYAxes =
        [
            new Axis
            {
                Labels = [],
                LabelsPaint = new SolidColorPaint(ChartPalette.AxisLabels),
                TextSize = 12
            }
        ];

        EventIdsXAxes =
        [
            new Axis
            {
                Name = "Count",
                NamePaint = new SolidColorPaint(ChartPalette.AxisName),
                LabelsPaint = new SolidColorPaint(ChartPalette.AxisLabels),
                MinLimit = 0
            }
        ];
    }

    private void UpdateLevelPieChart(LogStatistics stats)
    {
        var data = new List<(string Name, int Value, SKColor Color)>
        {
            ("Error", stats.ErrorCount, ChartPalette.Error),
            ("Warning", stats.WarningCount, ChartPalette.Warning),
            ("Information", stats.InformationCount, ChartPalette.Information),
            ("Audit Success", stats.AuditSuccessCount, ChartPalette.AuditSuccess),
            ("Audit Failure", stats.AuditFailureCount, ChartPalette.AuditFailure),
            ("Other", stats.OtherCount, ChartPalette.Other)
        };

        LevelPieSeries = data
            .Where(d => d.Value > 0)
            .Select(d => new PieSeries<ObservableValue>
            {
                Name = d.Name,
                Values = [new(d.Value)],
                Fill = new SolidColorPaint(d.Color),
                DataLabelsPosition = LiveChartsCore.Measure.PolarLabelsPosition.Middle,
                DataLabelsPaint = new SolidColorPaint(ChartPalette.DataLabel),
                DataLabelsSize = 12,
                DataLabelsFormatter = _ => $"{d.Name} {d.Value}"
            })
            .Cast<ISeries>()
            .ToArray();
    }

    private void UpdateTimelineChart(List<TimeSeriesPoint> timeSeries)
    {
        if (timeSeries.Count == 0)
        {
            TimelineSeries = [];
            return;
        }

        TimelineSeries =
        [
            new LineSeries<DateTimePoint>
            {
                Name = "Log Events",
                Values = timeSeries.Select(p => new DateTimePoint(p.Time, p.Count)).ToList(),
                Fill = new SolidColorPaint(ChartPalette.TimelineArea),
                Stroke = new SolidColorPaint(ChartPalette.Timeline, 2),
                GeometryFill = new SolidColorPaint(ChartPalette.Timeline),
                GeometryStroke = new SolidColorPaint(ChartPalette.TimelinePointOutline, 1),
                GeometrySize = 6,
                LineSmoothness = 0.3
            }
        ];

        TimelineXAxes =
        [
            new DateTimeAxis(TimeSpan.FromHours(1), date => date.ToString("HH:mm", CultureInfo.InvariantCulture))
            {
                Name = "Time",
                NamePaint = new SolidColorPaint(ChartPalette.AxisName),
                LabelsPaint = new SolidColorPaint(ChartPalette.AxisLabels),
                LabelsRotation = 45
            }
        ];
    }

    private void UpdateTopSourcesChart(List<SourceCount> topSources)
    {
        if (topSources.Count == 0)
        {
            TopSourcesSeries = [];
            return;
        }

        TopSourcesSeries =
        [
            new ColumnSeries<int>
            {
                Name = "Events",
                Values = topSources.Select(s => s.Count).ToArray(),
                Fill = new SolidColorPaint(ChartPalette.Sources),
                Stroke = null,
                MaxBarWidth = 40
            }
        ];

        SourcesXAxes =
        [
            new Axis
            {
                Labels = topSources.Select(s => TruncateString(s.Source, 20)).ToArray(),
                LabelsPaint = new SolidColorPaint(ChartPalette.AxisLabels),
                LabelsRotation = 45
            }
        ];
    }

    private void UpdateTopEventIdsChart(List<EventIdCount> topEventIds)
    {
        if (topEventIds.Count == 0)
        {
            TopEventIdsSeries = [];
            EventIdsYAxes = [new Axis { Labels = [], LabelsPaint = new SolidColorPaint(ChartPalette.AxisLabels) }];
            return;
        }

        TopEventIdsSeries =
        [
            new RowSeries<int>
            {
                Name = "Event Count",
                Values = topEventIds.Select(e => e.Count).ToArray(),
                Fill = new SolidColorPaint(ChartPalette.EventIds),
                Stroke = null,
                MaxBarWidth = 25,
                DataLabelsPaint = new SolidColorPaint(ChartPalette.DataLabel),
                DataLabelsPosition = LiveChartsCore.Measure.DataLabelsPosition.End,
                DataLabelsFormatter = point => point.Coordinate.PrimaryValue.ToString(CultureInfo.InvariantCulture)
            }
        ];

        EventIdsYAxes =
        [
            new Axis
            {
                Labels = topEventIds.Select(e => $"ID: {e.EventId}").ToArray(),
                LabelsPaint = new SolidColorPaint(ChartPalette.AxisLabels),
                TextSize = 11
            }
        ];

        EventIdsXAxes =
        [
            new Axis
            {
                Name = "Count",
                NamePaint = new SolidColorPaint(ChartPalette.AxisName),
                LabelsPaint = new SolidColorPaint(ChartPalette.AxisLabels),
                MinLimit = 0
            }
        ];
    }

    private static string TruncateString(string value, int maxLength)
    {
        if (string.IsNullOrEmpty(value)) return value;
        return value.Length <= maxLength ? value : value[..(maxLength - 3)] + "...";
    }

    public void Dispose()
    {
        if (_disposed) return;

        _disposed = true;
        _messenger.UnregisterAll(this);
        _loadingCts?.Cancel();
        _loadingCts?.Dispose();
        _loadingCts = null;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Loading dashboard sessions failed")]
    private static partial void LogLoadSessionsFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Loading dashboard data failed")]
    private static partial void LogLoadDashboardFailed(ILogger logger, Exception exception);
}
