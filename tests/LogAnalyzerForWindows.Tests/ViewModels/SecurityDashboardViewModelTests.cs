using LogAnalyzerForWindows.Models;
using LogAnalyzerForWindows.Tests.Infrastructure;
using LogAnalyzerForWindows.ViewModels;
using Microsoft.Extensions.Logging.Abstractions;

namespace LogAnalyzerForWindows.Tests.ViewModels;

public sealed class SecurityDashboardViewModelTests
{
    private readonly FakeSecurityAuditService _audit = new();
    private readonly FakeDialogService _dialogs = new();

    private SecurityDashboardViewModel CreateViewModel(bool isElevated) =>
        new(_audit, new FakeElevationService(isElevated), _dialogs, NullLogger<SecurityDashboardViewModel>.Instance);

    [Fact]
    public async Task LoadAsync_ThisComputerWithoutAdministratorRights_DoesNotReadAndExplains()
    {
        // Arrange
        using var viewModel = CreateViewModel(isElevated: false);

        // Act
        await viewModel.LoadAsync();

        // Assert
        Assert.True(viewModel.NeedsElevation);
        Assert.Empty(_audit.Calls);
        Assert.Contains("administrator", viewModel.StatusText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task OpenFileCommand_WithoutAdministratorRights_ReadsTheFile()
    {
        // Arrange
        _dialogs.PickedFile = @"C:\logs\security.evtx";
        _audit.Events.Add(new SecurityEvent(SecurityEventKind.FailedLogon, 4625, new DateTime(2026, 3, 4, 10, 0, 0),
            Account: "admin", IpAddress: "203.0.113.7"));
        _audit.Events.Add(new SecurityEvent(SecurityEventKind.RemoteLogon, 4624, new DateTime(2026, 3, 4, 11, 0, 0),
            Account: "alice"));
        using var viewModel = CreateViewModel(isElevated: false);

        // Act
        await viewModel.OpenFileCommand.ExecuteAsync(null);

        // Assert
        Assert.False(viewModel.NeedsElevation);
        Assert.Equal(@"C:\logs\security.evtx", Assert.Single(_audit.Calls).FilePath);
        Assert.Equal(1, viewModel.FailedLogons);
        Assert.Equal(1, viewModel.RemoteLogons);
        Assert.Equal("203.0.113.7", Assert.Single(viewModel.TopFailedAddresses).Name);
        Assert.Equal("security.evtx", viewModel.SourceText);
    }

    [Fact]
    public async Task SelectedPeriod_ChangedAfterLoading_ReadsAgainWithThatPeriod()
    {
        // Arrange
        using var viewModel = CreateViewModel(isElevated: true);
        await viewModel.LoadAsync();

        // Act
        viewModel.SelectedPeriod = SecurityPeriod.All[^1]; // all events
        await WaitUntilAsync(() => _audit.Calls.Count == 2);

        // Assert
        Assert.Equal(2, _audit.Calls.Count);
        Assert.Null(_audit.Calls[1].Period);
    }

    [Fact]
    public async Task ActivateAsync_SecondTime_DoesNotReadAgain()
    {
        // Arrange
        using var viewModel = CreateViewModel(isElevated: true);
        await viewModel.ActivateAsync();

        // Act
        await viewModel.ActivateAsync();

        // Assert
        Assert.Single(_audit.Calls);
    }

    // A property setter starts the load without awaiting it.
    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }
}
