namespace LogAnalyzerForWindows.Services;

/// <summary>
/// The settings were saved, but auto-start could not be changed; the saved value is the actual state.
/// </summary>
internal sealed class AutoStartException : InvalidOperationException
{
    public AutoStartException()
    {
    }

    public AutoStartException(string message)
        : base(message)
    {
    }

    public AutoStartException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
