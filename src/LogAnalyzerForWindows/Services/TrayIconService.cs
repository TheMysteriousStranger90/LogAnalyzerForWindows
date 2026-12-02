using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Threading;
using LogAnalyzerForWindows.Interfaces;
using Microsoft.Extensions.Logging;

namespace LogAnalyzerForWindows.Services;

/// <remarks>Used from the UI thread; public members post their work to it.</remarks>
internal sealed partial class TrayIconService(ILogger<TrayIconService> logger) : ITrayIconService, IDisposable
{
    // The icon is an AvaloniaResource of this assembly (AssemblyName = AzioEventLogAnalyzer).
    private static readonly Uri IconUri = new("avares://AzioEventLogAnalyzer/Assets/icon.ico");

    private TrayIcon? _trayIcon;
    private Window? _mainWindow;
    private bool _isInitialized;
    private bool _disposed;
    private bool _pendingMinimizeToTray;

    public event Action? ShowWindowRequested;
    public event Action? ExitRequested;

    public void Initialize(Window mainWindow)
    {
        ArgumentNullException.ThrowIfNull(mainWindow);

        if (_isInitialized) return;

        _mainWindow = mainWindow;

        if (_mainWindow.IsLoaded)
        {
            CreateTrayIconSafe();
        }
        else
        {
            _mainWindow.Opened += OnMainWindowOpened;
        }

        _isInitialized = true;
    }

    private void OnMainWindowOpened(object? sender, EventArgs e)
    {
        if (_mainWindow is not null)
        {
            _mainWindow.Opened -= OnMainWindowOpened;
        }

        Dispatcher.UIThread.Post(() =>
        {
            CreateTrayIconSafe();

            if (_pendingMinimizeToTray)
            {
                _pendingMinimizeToTray = false;
                MinimizeToTrayInternal();
            }
        }, DispatcherPriority.Loaded);
    }

    private void CreateTrayIconSafe()
    {
        try
        {
            CreateTrayIcon();
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            LogTrayIconFailed(logger, ex);
        }
    }

    private void CreateTrayIcon()
    {
        if (_trayIcon is not null) return;

        var menu = new NativeMenu();

        var showMenuItem = new NativeMenuItem("Show Log Analyzer");
        showMenuItem.Click += (_, _) => ShowWindow();
        menu.Add(showMenuItem);

        menu.Add(new NativeMenuItemSeparator());

        var exitMenuItem = new NativeMenuItem("Exit");
        exitMenuItem.Click += (_, _) => ExitApplication();
        menu.Add(exitMenuItem);

        _trayIcon = new TrayIcon
        {
            ToolTipText = "Log Analyzer for Windows",
            Menu = menu,
            IsVisible = false,
            Icon = LoadIcon()
        };

        _trayIcon.Clicked += OnTrayIconClicked;

        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime)
        {
            var icons = TrayIcon.GetIcons(Application.Current);
            if (icons is null)
            {
                TrayIcon.SetIcons(Application.Current, [_trayIcon]);
            }
            else if (!icons.Contains(_trayIcon))
            {
                icons.Add(_trayIcon);
            }
        }

        LogTrayIconCreated(logger);
    }

    private WindowIcon? LoadIcon()
    {
        try
        {
            using var stream = AssetLoader.Open(IconUri);
            return new WindowIcon(stream);
        }
        catch (Exception ex) when (ex is FileNotFoundException or IOException or ArgumentException)
        {
            // The tray icon still works, Windows shows a default image.
            LogTrayIconImageFailed(logger, IconUri, ex);
            return null;
        }
    }

    private void OnTrayIconClicked(object? sender, EventArgs e) => ShowWindow();

    public void ShowTrayIcon()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_trayIcon is not null)
            {
                _trayIcon.IsVisible = true;
            }
        });
    }

    public void HideTrayIcon()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_trayIcon is not null)
            {
                _trayIcon.IsVisible = false;
            }
        });
    }

    public void MinimizeToTray()
    {
        if (_mainWindow is null) return;

        if (_trayIcon is null)
        {
            // The window has not opened yet; minimize as soon as the tray icon exists.
            _pendingMinimizeToTray = true;
            return;
        }

        MinimizeToTrayInternal();
    }

    private void MinimizeToTrayInternal()
    {
        if (_mainWindow is null) return;

        Dispatcher.UIThread.Post(() =>
        {
            ShowTrayIcon();
            _mainWindow.ShowInTaskbar = false;
            _mainWindow.Hide();
            LogMinimizedToTray(logger);
        }, DispatcherPriority.Background);
    }

    public void RestoreFromTray() => ShowWindow();

    public void ShowWindow()
    {
        if (_mainWindow is null) return;

        Dispatcher.UIThread.Post(() =>
        {
            _mainWindow.ShowInTaskbar = true;
            _mainWindow.Show();
            _mainWindow.WindowState = WindowState.Normal;
            _mainWindow.Activate();
            _mainWindow.Focus();
            HideTrayIcon();
            ShowWindowRequested?.Invoke();
        });
    }

    private void ExitApplication()
    {
        Dispatcher.UIThread.Post(() =>
        {
            HideTrayIcon();
            ExitRequested?.Invoke();

            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                desktop.Shutdown();
            }
        });
    }

    public void UpdateToolTip(string text)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_trayIcon is not null)
            {
                _trayIcon.ToolTipText = text;
            }
        });
    }

    public void Dispose()
    {
        if (_disposed) return;

        if (_mainWindow is not null)
        {
            _mainWindow.Opened -= OnMainWindowOpened;
        }

        if (_trayIcon is not null)
        {
            _trayIcon.Clicked -= OnTrayIconClicked;
            _trayIcon.IsVisible = false;
            _trayIcon.Dispose();
        }

        _trayIcon = null;
        _mainWindow = null;
        _disposed = true;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The tray icon could not be created")]
    private static partial void LogTrayIconFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The tray icon image {IconUri} could not be loaded")]
    private static partial void LogTrayIconImageFailed(ILogger logger, Uri iconUri, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Tray icon created")]
    private static partial void LogTrayIconCreated(ILogger logger);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Window minimized to the tray")]
    private static partial void LogMinimizedToTray(ILogger logger);
}
