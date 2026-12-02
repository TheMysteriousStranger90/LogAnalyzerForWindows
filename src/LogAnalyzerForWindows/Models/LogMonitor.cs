using System.Diagnostics;
using System.Threading.Channels;
using LogAnalyzerForWindows.Interfaces;
using LogAnalyzerForWindows.Models.Reader.Interfaces;

namespace LogAnalyzerForWindows.Models;

internal sealed class LogMonitor : ILogMonitor, IDisposable
{
    private const int PollingIntervalMs = 1000;
    private const int ErrorRetryDelayMs = 5000;
    private const int ChannelCapacity = 100;

    private readonly Lock _sync = new();

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Usage",
        "CA2213:Disposable fields should be disposed",
        Justification = "Each session disposes its own CancellationTokenSource in RunSessionAsync once its loops have finished; " +
                        "disposing it in Dispose could race with loops that still observe the token.")]
    private CancellationTokenSource? _cts;
    private volatile bool _isMonitoring;
    private bool _disposed;

    public bool IsMonitoring => _isMonitoring;

    public event EventHandler<LogsChangedEventArgs>? LogsChanged;
    public event EventHandler? MonitoringStarted;
    public event EventHandler? MonitoringStopped;

    public void Monitor(ILogReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        CancellationTokenSource cts;
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            // IsMonitoring stays true until both loops of the previous session have finished,
            // so a new session never shares a channel or a token with the old one.
            if (_isMonitoring) return;

            cts = new CancellationTokenSource();
            _cts = cts;
            _isMonitoring = true;
        }

        // Each session owns its channel: a producer that is still finishing cannot complete the channel of the next session.
        var channel = Channel.CreateBounded<IReadOnlyList<LogEntry>>(
            new BoundedChannelOptions(ChannelCapacity)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = true
            });

        MonitoringStarted?.Invoke(this, EventArgs.Empty);

        _ = RunSessionAsync(reader, channel, cts);
    }

    public void StopMonitoring()
    {
        lock (_sync)
        {
            _cts?.Cancel();
        }
    }

    private async Task RunSessionAsync(
        ILogReader reader,
        Channel<IReadOnlyList<LogEntry>> channel,
        CancellationTokenSource cts)
    {
        var token = cts.Token;

        try
        {
            var producer = Task.Run(() => ProduceLogsAsync(reader, channel.Writer, token), CancellationToken.None);
            var consumer = Task.Run(() => ConsumeLogsAsync(channel.Reader, token), CancellationToken.None);

            await Task.WhenAll(producer, consumer).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Critical error in monitoring session: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            lock (_sync)
            {
                if (ReferenceEquals(_cts, cts))
                {
                    _cts = null;
                }

                cts.Dispose();
                _isMonitoring = false;
            }

            MonitoringStopped?.Invoke(this, EventArgs.Empty);
        }
    }

    private static async Task ProduceLogsAsync(
        ILogReader reader,
        ChannelWriter<IReadOnlyList<LogEntry>> writer,
        CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    var logs = await reader.ReadLogsAsync(cancellationToken).ConfigureAwait(false);

                    if (logs.Count > 0)
                    {
                        await writer.WriteAsync(logs, cancellationToken).ConfigureAwait(false);
                    }

                    await Task.Delay(PollingIntervalMs, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Error reading logs: {ex.GetType().Name}: {ex.Message}");

                    try
                    {
                        await Task.Delay(ErrorRetryDelayMs, cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            }
        }
        finally
        {
            writer.TryComplete();
        }
    }

    private async Task ConsumeLogsAsync(
        ChannelReader<IReadOnlyList<LogEntry>> reader,
        CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var logs in reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    LogsChanged?.Invoke(this, new LogsChangedEventArgs(logs));
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Error in LogsChanged handler: {ex.GetType().Name}: {ex.Message}");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal cancellation
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;

            _disposed = true;
            _cts?.Cancel();
        }
    }
}

internal sealed class LogsChangedEventArgs : EventArgs
{
    public IReadOnlyList<LogEntry> Logs { get; }

    public LogsChangedEventArgs(IReadOnlyList<LogEntry> logs)
    {
        Logs = logs ?? throw new ArgumentNullException(nameof(logs));
    }
}
