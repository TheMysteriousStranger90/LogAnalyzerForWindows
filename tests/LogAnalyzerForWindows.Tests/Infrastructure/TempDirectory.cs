namespace LogAnalyzerForWindows.Tests.Infrastructure;

/// <summary>
/// A unique folder under %TEMP% that is deleted after the test.
/// </summary>
internal sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Path = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "AzioEventLogAnalyzer.Tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string Combine(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // A file is still in use; %TEMP% is cleaned up by the system eventually.
        }
    }
}
