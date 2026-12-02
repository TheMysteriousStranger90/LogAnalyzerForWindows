using Microsoft.Extensions.Logging;
using System.Data.Common;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LogAnalyzerForWindows.Database.Repositories;
using LogAnalyzerForWindows.Interfaces;
using LogAnalyzerForWindows.Models;
using LogAnalyzerForWindows.Models.Reader;

namespace LogAnalyzerForWindows.ViewModels;

/// <summary>
/// The details of one stored entry: its fields, the event data, the XML and the reference entry for the event.
/// </summary>
/// <remarks>Used from the UI thread. A response that arrives after a newer entry was selected is discarded.</remarks>
internal sealed partial class EventDetailsViewModel(
    ILogRepository repository,
    IEventKnowledgeBase knowledgeBase,
    IClipboardService clipboard,
    StatusViewModel status,
    ILogger<EventDetailsViewModel> logger) : ObservableObject
{
    private int _loadVersion;

    /// <summary>Time, level, source and the other common fields.</summary>
    public RangeObservableCollection<EventField> General { get; } = [];

    /// <summary>The event-specific fields (EventData / UserData).</summary>
    public RangeObservableCollection<EventField> Fields { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVisible), nameof(HelpMissingText))]
    public partial LogEntry? Entry { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasXml))]
    [NotifyCanExecuteChangedFor(nameof(CopyXmlCommand))]
    public partial string? Xml { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHelp))]
    public partial EventKnowledgeEntry? Help { get; private set; }

    /// <summary>Closed by the user; selecting another entry opens the panel again.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVisible))]
    public partial bool IsOpen { get; private set; }

    public bool IsVisible => IsOpen && Entry is not null;

    public bool HasXml => Xml is not null;

    public bool HasFields => Fields.Count > 0;

    public bool HasHelp => Help is not null;

    public string HelpMissingText => Entry is null
        ? string.Empty
        : $"No reference entry for {Entry.Source} {Entry.EventId}. The message and the event data describe the event.";

    /// <summary>
    /// Shows the stored entry with this key; <see langword="null"/> clears the panel (nothing selected).
    /// </summary>
    public async Task ShowAsync(int? entryId)
    {
        var version = ++_loadVersion;

        if (entryId is not { } id)
        {
            Apply(null);
            return;
        }

        try
        {
            var entry = await repository.GetEntryAsync(id);
            if (version != _loadVersion)
            {
                return;
            }

            Apply(entry);
            IsOpen = entry is not null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or DbException)
        {
            LogLoadFailed(logger, id, ex);
            status.Message = $"Error loading the event details: {ex.Message}";
        }
    }

    private void Apply(LogEntry? entry)
    {
        Entry = entry;
        Xml = EventRecordMapper.FormatXml(entry?.Xml);
        General.ReplaceAll(entry is null ? [] : DescribeGeneral(entry));
        Fields.ReplaceAll(entry is null
            ? []
            : EventRecordMapper.FromJson(entry.EventDataJson).Select(f => new EventField(f.Key, f.Value)));
        OnPropertyChanged(nameof(HasFields));
        Help = entry is null ? null : knowledgeBase.Find(entry.Source, entry.EventId);
    }

    private static IEnumerable<EventField> DescribeGeneral(LogEntry entry)
    {
        yield return new("Time", entry.Timestamp?.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture) ?? string.Empty);
        yield return new("Level", entry.Level ?? string.Empty);
        yield return new("Event ID", entry.EventId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty);
        yield return new("Source", entry.Source ?? string.Empty);
        yield return new("Log", entry.LogName ?? string.Empty);
        yield return new("Computer", entry.Computer ?? string.Empty);
        yield return new("Record ID", entry.RecordId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty);
        yield return new("Message", entry.Message ?? string.Empty);
    }

    [RelayCommand(CanExecute = nameof(HasXml))]
    private async Task CopyXmlAsync()
    {
        if (Xml is null)
        {
            return;
        }

        status.Message = await clipboard.SetTextAsync(Xml)
            ? "The event XML was copied to the clipboard."
            : "The clipboard is not available.";
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Loading the details of entry {EntryId} failed")]
    private static partial void LogLoadFailed(ILogger logger, int entryId, Exception exception);
}
