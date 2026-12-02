using Microsoft.Extensions.Logging;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using LogAnalyzerForWindows.Interfaces;
using LogAnalyzerForWindows.Models;

namespace LogAnalyzerForWindows.ViewModels;

/// <summary>
/// The Security tab: failed logons, remote desktop logons, privileged logons and account changes,
/// read from this computer's Security log (administrator rights) or from an exported .evtx file.
/// </summary>
/// <remarks>Used from the UI thread. A newer load cancels the running one.</remarks>
internal sealed partial class SecurityDashboardViewModel(
    ISecurityAuditService auditService,
    IElevationService elevationService,
    IDialogService dialogService,
    ILogger<SecurityDashboardViewModel> logger) : ObservableObject, IDisposable
{
    private CancellationTokenSource? _loadCts;
    private bool _loadedOnce;

    public IReadOnlyList<SecurityPeriod> Periods { get; } = SecurityPeriod.All;

    [ObservableProperty]
    public partial SecurityPeriod SelectedPeriod { get; set; } = SecurityPeriod.All[1];

    /// <summary>An exported Security log; <see langword="null"/> for this computer's Security log.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsElevation), nameof(SourceText))]
    [NotifyCanExecuteChangedFor(nameof(UseThisComputerCommand))]
    public partial string? SourceFile { get; private set; }

    /// <summary>This computer's Security log is selected, but the application runs without administrator rights.</summary>
    public bool NeedsElevation => SourceFile is null && !elevationService.IsElevated;

    public string SourceText => SourceFile is null ? "This computer (Security log)" : Path.GetFileName(SourceFile);

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial string StatusText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial int FailedLogons { get; private set; }

    [ObservableProperty]
    public partial int RemoteLogons { get; private set; }

    [ObservableProperty]
    public partial int PrivilegeUses { get; private set; }

    [ObservableProperty]
    public partial int AccountChanges { get; private set; }

    public RangeObservableCollection<NameCount> TopFailedAccounts { get; } = [];
    public RangeObservableCollection<NameCount> TopFailedAddresses { get; } = [];
    public RangeObservableCollection<SecurityEvent> RemoteLogonList { get; } = [];
    public RangeObservableCollection<SecurityEvent> PrivilegeUseList { get; } = [];
    public RangeObservableCollection<SecurityEvent> AccountChangeList { get; } = [];

    [ObservableProperty]
    public partial ISeries[] FailedLogonSeries { get; private set; } = [];

    [ObservableProperty]
    public partial Axis[] FailedLogonXAxes { get; private set; } = [];

    [ObservableProperty]
    public partial Axis[] FailedLogonYAxes { get; private set; } = [];

    partial void OnSelectedPeriodChanged(SecurityPeriod value)
    {
        if (_loadedOnce)
        {
            _ = LoadAsync();
        }
    }

    /// <summary>Loads the data the first time the tab is shown.</summary>
    public Task ActivateAsync() => _loadedOnce ? Task.CompletedTask : LoadAsync();

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    [RelayCommand]
    private async Task OpenFileAsync()
    {
        if (await dialogService.PickEvtxFileAsync() is { } path)
        {
            SourceFile = path;
            await LoadAsync();
        }
    }

    private bool CanUseThisComputer() => SourceFile is not null;

    [RelayCommand(CanExecute = nameof(CanUseThisComputer))]
    private Task UseThisComputerAsync()
    {
        SourceFile = null;
        return LoadAsync();
    }

    public async Task LoadAsync()
    {
        // The new load becomes current before anything is awaited, so each previous load is cancelled exactly once.
        var previous = _loadCts;
        var cts = new CancellationTokenSource();
        _loadCts = cts;
        _loadedOnce = true;

        if (previous is not null)
        {
            await previous.CancelAsync();
            previous.Dispose();
        }

        if (cts != _loadCts)
        {
            return;
        }

        if (NeedsElevation)
        {
            Apply(SecurityAuditAggregator.Summarize([], SelectedPeriod.Duration));
            StatusText = "Reading this computer's Security log requires administrator rights.";
            return;
        }

        IsLoading = true;
        StatusText = $"Reading {SourceText}...";

        try
        {
            var result = await auditService.ReadAsync(SourceFile, SelectedPeriod.Duration, cts.Token);
            if (cts != _loadCts)
            {
                return; // A newer load was started.
            }

            Apply(SecurityAuditAggregator.Summarize(result.Events, SelectedPeriod.Duration));
            StatusText = result.LimitReached
                ? $"{result.Events.Count} security events read; some queries hit the limit, only their newest events are shown."
                : $"{result.Events.Count} security events read from {SourceText}.";
        }
        catch (OperationCanceledException)
        {
            // A newer load replaced this one.
        }
        catch (UnauthorizedAccessException ex)
        {
            LogLoadFailed(logger, ex);
            StatusText = "Access to the Security log was denied. Use 'Restart as Administrator'.";
        }
        catch (EventLogException ex)
        {
            LogLoadFailed(logger, ex);
            StatusText = $"Reading {SourceText} failed: {ex.Message}";
        }
        finally
        {
            if (cts == _loadCts)
            {
                IsLoading = false;
            }
        }
    }

    private void Apply(SecuritySummary summary)
    {
        FailedLogons = summary.FailedLogons;
        RemoteLogons = summary.RemoteLogons;
        PrivilegeUses = summary.PrivilegeUses;
        AccountChanges = summary.AccountChanges;

        TopFailedAccounts.ReplaceAll(summary.TopFailedAccounts);
        TopFailedAddresses.ReplaceAll(summary.TopFailedAddresses);
        RemoteLogonList.ReplaceAll(summary.RemoteLogonList);
        PrivilegeUseList.ReplaceAll(summary.PrivilegeUseList);
        AccountChangeList.ReplaceAll(summary.AccountChangeList);

        var format = summary.IsHourly ? "MM-dd HH:00" : "yyyy-MM-dd";
        FailedLogonSeries =
        [
            new ColumnSeries<int>
            {
                Name = "Failed logons",
                Values = summary.FailedLogonsOverTime.Select(p => p.Count).ToArray(),
                Fill = new SolidColorPaint(ChartPalette.FailedLogons),
                Stroke = null,
                MaxBarWidth = 30
            }
        ];
        FailedLogonXAxes =
        [
            new Axis
            {
                Labels = summary.FailedLogonsOverTime
                    .Select(p => p.Time.ToString(format, CultureInfo.InvariantCulture))
                    .ToArray(),
                LabelsPaint = new SolidColorPaint(ChartPalette.AxisLabels),
                LabelsRotation = 45,
                TextSize = 11
            }
        ];
        FailedLogonYAxes =
        [
            new Axis
            {
                Name = "Failed logons",
                NamePaint = new SolidColorPaint(ChartPalette.AxisName),
                LabelsPaint = new SolidColorPaint(ChartPalette.AxisLabels),
                MinLimit = 0
            }
        ];
    }

    public void Dispose()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reading security events failed")]
    private static partial void LogLoadFailed(ILogger logger, Exception exception);
}
