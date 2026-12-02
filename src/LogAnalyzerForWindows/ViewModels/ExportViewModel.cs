using Microsoft.Extensions.Logging;
using System.Net.Mail;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LogAnalyzerForWindows.Interfaces;

namespace LogAnalyzerForWindows.ViewModels;

/// <summary>
/// Output options and the export folder: export format, opening and archiving the folder, emailing the latest archive.
/// </summary>
/// <remarks>
/// Commands and properties are used from the UI thread. File watcher events arrive on thread-pool threads
/// and reach the UI state only through <see cref="IUiDispatcher"/>.
/// </remarks>
internal sealed partial class ExportViewModel : ObservableObject, IDisposable
{
    private readonly string _logFolderPath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AzioEventLogAnalyzer");

    private readonly IFileSystemService _fileSystemService;
    private readonly IEmailService _emailService;
    private readonly IUiDispatcher _dispatcher;
    private readonly StatusViewModel _status;
    private readonly FileSystemWatcher? _folderWatcher;
    private readonly ILogger _logger;

    public ExportViewModel(
        IFileSystemService fileSystemService,
        IEmailService emailService,
        IUiDispatcher dispatcher,
        StatusViewModel status,
        ILogger<ExportViewModel> logger)
    {
        _logger = logger;
        _fileSystemService = fileSystemService;
        _emailService = emailService;
        _dispatcher = dispatcher;
        _status = status;

        Directory.CreateDirectory(_logFolderPath);
        _folderWatcher = CreateFolderWatcher();
    }

    public IReadOnlyList<string> Formats { get; } = ["TXT", "JSON", "CSV", "HTML"];

    [ObservableProperty]
    public partial string SelectedFormat { get; set; } = "TXT";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendEmailCommand))]
    public partial string UserEmail { get; set; } = string.Empty;

    public bool IsFolderExists => Directory.Exists(_logFolderPath);

    /// <summary>
    /// Only the application's own folder (date folders and archives), not the whole Documents tree.
    /// </summary>
    private FileSystemWatcher? CreateFolderWatcher()
    {
        var watcher = new FileSystemWatcher(_logFolderPath)
        {
            NotifyFilter = NotifyFilters.DirectoryName | NotifyFilters.FileName,
            IncludeSubdirectories = true
        };

        watcher.Created += OnLogFolderChanged;
        watcher.Deleted += OnLogFolderChanged;
        watcher.Renamed += OnLogFolderChanged;

        try
        {
            watcher.EnableRaisingEvents = true;
            return watcher;
        }
        catch (Exception ex) when (ex is IOException or PlatformNotSupportedException or ArgumentException)
        {
            LogWatcherFailed(_logger, ex);
            watcher.Dispose();
            return null;
        }
    }

    private void OnLogFolderChanged(object sender, FileSystemEventArgs e)
    {
        _dispatcher.Post(() =>
        {
            OnPropertyChanged(nameof(IsFolderExists));
            OpenFolderCommand.NotifyCanExecuteChanged();
            ArchiveLatestFolderCommand.NotifyCanExecuteChanged();
            SendEmailCommand.NotifyCanExecuteChanged();
        });
    }

    private bool CanUseFolder() => IsFolderExists;

    [RelayCommand(CanExecute = nameof(CanUseFolder))]
    private void OpenFolder()
    {
        _fileSystemService.OpenFolder(_logFolderPath, message => _status.Message = message);
    }

    [RelayCommand(CanExecute = nameof(CanUseFolder))]
    private async Task ArchiveLatestFolderAsync()
    {
        _status.Message = "Archiving...";
        _status.IsBusy = true;

        try
        {
            // Zipping is CPU and disk work: keep it off the UI thread; messages come back through the dispatcher.
            await Task.Run(() =>
                _fileSystemService.ArchiveLatestFolder(_logFolderPath, message => _dispatcher.Post(() => _status.Message = message)));
        }
        finally
        {
            _status.IsBusy = false;
            SendEmailCommand.NotifyCanExecuteChanged();
        }
    }

    private bool CanSendEmail()
    {
        if (!IsValidEmail(UserEmail)) return false;

        try
        {
            return Directory.Exists(_logFolderPath) && Directory.EnumerateFiles(_logFolderPath, "*.zip").Any();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            LogZipCheckFailed(_logger, ex);
            return false;
        }
    }

    private static bool IsValidEmail(string email)
    {
        if (string.IsNullOrWhiteSpace(email))
            return false;

        try
        {
            return new MailAddress(email).Address == email;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanSendEmail))]
    private async Task SendEmailAsync()
    {
        _status.Message = "Sending email...";
        _status.IsBusy = true;

        try
        {
            var latestZipFile = Directory.GetFiles(_logFolderPath, "*.zip").MaxBy(File.GetCreationTimeUtc);
            if (latestZipFile is null)
            {
                _status.Message = "No archive files found to send.";
                return;
            }

            await _emailService.SendEmailAsync(
                "Log Analysis Recipient",
                UserEmail,
                "AzioEventLogAnalyzer - Logs",
                $"Please find the latest log archive attached ({Path.GetFileName(latestZipFile)}).",
                latestZipFile);

            _status.Message = "Email sent successfully.";
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            // Configuration, authentication, TLS, network, timeout and attachment errors (see EmailSender).
            _status.Message = $"Error sending email: {ex.Message}";
        }
        finally
        {
            _status.IsBusy = false;
        }
    }

    public void Dispose()
    {
        if (_folderWatcher is null) return;

        _folderWatcher.EnableRaisingEvents = false;
        _folderWatcher.Created -= OnLogFolderChanged;
        _folderWatcher.Deleted -= OnLogFolderChanged;
        _folderWatcher.Renamed -= OnLogFolderChanged;
        _folderWatcher.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Watching the log folder failed; folder buttons will not refresh by themselves")]
    private static partial void LogWatcherFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Checking for archives failed")]
    private static partial void LogZipCheckFailed(ILogger logger, Exception exception);
}
