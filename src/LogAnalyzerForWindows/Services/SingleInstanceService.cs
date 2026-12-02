using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace LogAnalyzerForWindows.Services;

/// <summary>
/// One instance per user session. A second start signals the running instance over a named pipe,
/// which shows its window even when it is hidden in the tray, and then exits.
/// </summary>
/// <remarks>
/// The mutex and the pipe grant access to the current user explicitly, so an elevated instance and a
/// non-elevated one (same user, different tokens) can still see and signal each other.
/// </remarks>
[SupportedOSPlatform("windows")]
internal sealed partial class SingleInstanceService : IDisposable
{
    private const string MutexName = @"Local\AzioEventLogAnalyzer_SingleInstance";
    private const string PipeNamePrefix = "AzioEventLogAnalyzer_Activation_";
    private const string ActivationMessage = "ACTIVATE";
    private const int PipeConnectTimeoutMs = 1000;
    private const int ListenerRetryDelayMs = 1000;

    private const int SW_RESTORE = 9;
    private const int ASFW_ANY = -1;

    private readonly CancellationTokenSource _listenerCts = new();
    private readonly SecurityIdentifier _userSid;
    private readonly string _pipeName;
    private Mutex? _mutex;
    private bool _ownsMutex;
    private bool _disposed;

    public SingleInstanceService()
    {
        using var identity = WindowsIdentity.GetCurrent();
        _userSid = identity.User ?? throw new InvalidOperationException("Cannot determine the current user.");

        // Pipe names are machine-wide: include the user so instances of different users do not collide.
        _pipeName = PipeNamePrefix + _userSid.Value;
    }

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(IntPtr hWnd);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(IntPtr hWnd);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int dwProcessId);

    /// <summary>
    /// Tries to become the single running instance.
    /// </summary>
    /// <param name="waitForPreviousInstance">
    /// How long to wait for a previous instance to exit, e.g. the non-elevated instance that started this elevated one.
    /// </param>
    /// <returns><see langword="false"/> when another instance is running; it has been asked to show its window.</returns>
    public bool TryStart(TimeSpan waitForPreviousInstance)
    {
        try
        {
            var security = new MutexSecurity();
            security.AddAccessRule(new MutexAccessRule(_userSid, MutexRights.FullControl, AccessControlType.Allow));

            _mutex = MutexAcl.Create(initiallyOwned: false, MutexName, out _, security);
            _ownsMutex = _mutex.WaitOne(waitForPreviousInstance);
        }
        catch (AbandonedMutexException)
        {
            // The previous instance crashed; the mutex is now owned by this instance.
            _ownsMutex = true;
            Debug.WriteLine("Acquired abandoned mutex from crashed instance.");
        }
        catch (UnauthorizedAccessException ex)
        {
            // The mutex exists but cannot be opened: an instance of an older version (default ACL) is running.
            Debug.WriteLine($"Single-instance mutex is not accessible: {ex.Message}");
            _ownsMutex = false;
        }

        if (_ownsMutex)
        {
            return true;
        }

        Debug.WriteLine("Another instance is already running. Activating it...");
        ActivateRunningInstance();
        return false;
    }

    private void ActivateRunningInstance()
    {
        // This process was just started by the user, so it may hand the foreground right to the running instance.
        AllowSetForegroundWindow(ASFW_ANY);

        if (!TrySendActivationSignal())
        {
            ActivateVisibleWindow();
        }
    }

    private bool TrySendActivationSignal()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.Out);
            client.Connect(PipeConnectTimeoutMs);

            var message = Encoding.UTF8.GetBytes(ActivationMessage);
            client.Write(message, 0, message.Length);
            client.Flush();

            Debug.WriteLine("Activation signal sent via named pipe.");
            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"Could not send activation signal: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Fallback for an instance that does not listen on the pipe (older version). Works only for a visible window.
    /// </summary>
    private static void ActivateVisibleWindow()
    {
        var currentProcessName = Process.GetCurrentProcess().ProcessName;

        foreach (var process in Process.GetProcessesByName(currentProcessName))
        {
            using (process)
            {
                if (process.Id == Environment.ProcessId)
                {
                    continue;
                }

                var hWnd = process.MainWindowHandle;
                if (hWnd == IntPtr.Zero)
                {
                    continue;
                }

                if (IsIconic(hWnd))
                {
                    ShowWindow(hWnd, SW_RESTORE);
                }

                SetForegroundWindow(hWnd);
                Debug.WriteLine($"Activated existing window (PID: {process.Id})");
                return;
            }
        }
    }

    public void StartListeningForActivation(Action onActivationRequested)
    {
        ArgumentNullException.ThrowIfNull(onActivationRequested);

        var token = _listenerCts.Token;
        _ = Task.Run(() => ListenForActivationAsync(onActivationRequested, token), CancellationToken.None);
    }

    private async Task ListenForActivationAsync(Action onActivationRequested, CancellationToken cancellationToken)
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(_userSid, PipeAccessRights.FullControl, AccessControlType.Allow));

        var buffer = new byte[64];

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var server = NamedPipeServerStreamAcl.Create(
                    _pipeName,
                    PipeDirection.In,
                    maxNumberOfServerInstances: 1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous,
                    inBufferSize: 0,
                    outBufferSize: 0,
                    security);

                await using (server.ConfigureAwait(false))
                {
                    await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);

                    var bytesRead = await server.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                    var message = Encoding.UTF8.GetString(buffer, 0, bytesRead);

                    if (message == ActivationMessage)
                    {
                        Debug.WriteLine("Activation signal received.");
                        onActivationRequested();
                    }
                }
            }
            catch (Exception ex) when (cancellationToken.IsCancellationRequested &&
                                       ex is OperationCanceledException or ObjectDisposedException)
            {
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // E.g. the pipe instance still belongs to the instance that is exiting after an elevated restart.
                Debug.WriteLine($"Error in activation listener: {ex.Message}");

                try
                {
                    await Task.Delay(ListenerRetryDelayMs, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _listenerCts.Cancel();
        _listenerCts.Dispose();

        try
        {
            if (_ownsMutex)
            {
                _mutex?.ReleaseMutex();
                Debug.WriteLine("Mutex released.");
            }
        }
        catch (ApplicationException ex)
        {
            Debug.WriteLine($"Mutex already released: {ex.Message}");
        }
        finally
        {
            _mutex?.Dispose();
            _mutex = null;
        }
    }
}
