using Microsoft.Extensions.Logging;
using System.Data.Common;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using LogAnalyzerForWindows.Database.Repositories;
using LogAnalyzerForWindows.Models;
using LogAnalyzerForWindows.ViewModels.Messages;

namespace LogAnalyzerForWindows.ViewModels;

/// <summary>
/// The grouped history view: one row per kind of event, with marking as known or muted.
/// </summary>
/// <remarks>
/// Used from the UI thread. A response that arrives after a newer load was started is discarded.
/// </remarks>
internal sealed partial class EventGroupsViewModel(
    ILogRepository repository,
    IMessenger messenger,
    StatusViewModel status,
    ILogger<EventGroupsViewModel> logger) : ObservableObject
{
    /// <summary>At most this many groups are listed (the most recent ones).</summary>
    internal const int MaxGroups = 1000;

    private LogFilter _filter = LogFilter.None;
    private int _loadVersion;

    public RangeObservableCollection<EventGroup> Groups { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MarkKnownCommand), nameof(MuteCommand), nameof(ClearMarkCommand),
        nameof(ShowEventsCommand))]
    public partial EventGroup? SelectedGroup { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    public partial int TotalGroups { get; private set; }

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    public string Summary => TotalGroups > Groups.Count
        ? $"Showing the {Groups.Count} most recent of {TotalGroups} kinds of events"
        : $"{TotalGroups} kinds of events";

    /// <summary>
    /// Raised with the fingerprint of the selected group when the user asks to see its entries.
    /// </summary>
    public event EventHandler<string>? ShowEventsRequested;

    /// <summary>
    /// Lists the groups among the entries matching <paramref name="filter"/>.
    /// </summary>
    public Task LoadAsync(LogFilter filter)
    {
        // The grouped view lists every kind of event, so a filter for one kind does not apply here.
        _filter = filter with { Fingerprint = null };
        return ReloadAsync();
    }

    public async Task ReloadAsync()
    {
        var version = ++_loadVersion;
        IsLoading = true;

        try
        {
            var (groups, totalGroups) = await repository.GetEventGroupsAsync(_filter, MaxGroups);
            if (version != _loadVersion)
            {
                return;
            }

            var selectedFingerprint = SelectedGroup?.Fingerprint;
            Groups.ReplaceAll(groups);
            TotalGroups = totalGroups;
            OnPropertyChanged(nameof(Summary));
            SelectedGroup = groups.FirstOrDefault(g => g.Fingerprint == selectedFingerprint);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or DbException)
        {
            LogLoadFailed(logger, ex);
            status.Message = $"Error loading event groups: {ex.Message}";
        }
        finally
        {
            if (version == _loadVersion)
            {
                IsLoading = false;
            }
        }
    }

    private bool CanMarkKnown() => SelectedGroup is { Mark: not EventTypeMark.Known };

    [RelayCommand(CanExecute = nameof(CanMarkKnown))]
    private Task MarkKnownAsync() => SetMarkAsync(EventTypeMark.Known);

    private bool CanMute() => SelectedGroup is { Mark: not EventTypeMark.Muted };

    [RelayCommand(CanExecute = nameof(CanMute))]
    private Task MuteAsync() => SetMarkAsync(EventTypeMark.Muted);

    private bool CanClearMark() => SelectedGroup is { Mark: not null };

    [RelayCommand(CanExecute = nameof(CanClearMark))]
    private Task ClearMarkAsync() => SetMarkAsync(null);

    private bool HasSelection() => SelectedGroup is not null;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void ShowEvents()
    {
        if (SelectedGroup is { } group)
        {
            ShowEventsRequested?.Invoke(this, group.Fingerprint);
        }
    }

    private async Task SetMarkAsync(EventTypeMark? mark)
    {
        if (SelectedGroup is not { } group)
        {
            return;
        }

        try
        {
            await repository.SetEventTypeMarkAsync(group.Fingerprint, mark);
            messenger.Send(new EventTypeMarkChangedMessage(group.Fingerprint, mark));

            status.Message = mark switch
            {
                EventTypeMark.Known => $"Marked as known: {Describe(group)}",
                EventTypeMark.Muted => $"Muted: {Describe(group)}. Its entries are still stored.",
                _ => $"Mark removed: {Describe(group)}"
            };

            await ReloadAsync();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or DbException)
        {
            LogMarkFailed(logger, ex);
            status.Message = $"Error changing the mark: {ex.Message}";
        }
    }

    private static string Describe(EventGroup group) => $"{group.Source} {group.EventId}";

    [LoggerMessage(Level = LogLevel.Warning, Message = "Loading event groups failed")]
    private static partial void LogLoadFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Changing the mark of a kind of event failed")]
    private static partial void LogMarkFailed(ILogger logger, Exception exception);
}
