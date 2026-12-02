using LogAnalyzerForWindows.Database.Repositories;
using LogAnalyzerForWindows.Services;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;

namespace LogAnalyzerForWindows.Tests.Infrastructure;

/// <summary>
/// Real service instances wired the way the application wires them.
/// </summary>
internal static class TestServices
{
    public static LogStatisticsService CreateStatistics(ILogRepository repository)
    {
        var provider = new ServiceCollection().AddHybridCache().Services.BuildServiceProvider();
        return new LogStatisticsService(repository, provider.GetRequiredService<HybridCache>());
    }
}
