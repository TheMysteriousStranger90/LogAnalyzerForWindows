using Microsoft.Extensions.Logging;
using System.Threading.Channels;
using LogAnalyzerForWindows.Interfaces;
using LogAnalyzerForWindows.Models.Reader.Interfaces;

namespace LogAnalyzerForWindows.Models;

internal sealed partial class LogMonitor(ILogger<LogMonitor> logger) : ILogMonitor, IDisposable
{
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
    public event EventHandler<MonitoringFailedEventArgs>? MonitoringFailed;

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
                // Wait instead of dropping: a slow consumer must not lose events.
                FullMode = BoundedChannelFullMode.Wait,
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
            // E.g. access denied to the log, or the log does not exist.
            LogSessionFailed(logger, ex);
            MonitoringFailed?.Invoke(this, new MonitoringFailedEventArgs(ex.Message));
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
            await foreach (var logs in reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (logs.Count > 0)
                {
                    await writer.WriteAsync(logs, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal stop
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
                    LogHandlerFailed(logger, ex);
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

    [LoggerMessage(Level = LogLevel.Error, Message = "Monitoring session failed")]
    private static partial void LogSessionFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "A LogsChanged handler failed")]
    private static partial void LogHandlerFailed(ILogger logger, Exception exception);
}

internal sealed class LogsChangedEventArgs : EventArgs
{
    public IReadOnlyList<LogEntry> Logs { get; }

    public LogsChangedEventArgs(IReadOnlyList<LogEntry> logs)
    {
        Logs = logs ?? throw new ArgumentNullException(nameof(logs));
    }
}
