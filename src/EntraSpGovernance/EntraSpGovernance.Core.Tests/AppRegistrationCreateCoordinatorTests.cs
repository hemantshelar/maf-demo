using EntraSpGovernance.Core.Graph;
using EntraSpGovernance.Core.Models;

namespace EntraSpGovernance.Core.Tests;

public class AppRegistrationCreateCoordinatorTests
{
    [Fact]
    public async Task ExecuteOnceAsync_SecondSerialCall_ReturnsSkippedExistsWithoutSecondOperation()
    {
        var coordinator = new AppRegistrationCreateCoordinator();
        var key = AppRegistrationCreateCoordinator.KeyForDisplayName("TEST_DEMO_1");
        var callCount = 0;

        var first = await coordinator.ExecuteOnceAsync(
            key,
            _ =>
            {
                callCount++;
                return Task.FromResult(new AppProvisioningResultDto
                {
                    Status = ProvisioningStatus.Created,
                    DisplayName = "TEST_DEMO_1",
                    ApplicationId = "obj-1",
                    AppId = "app-1",
                    Message = "App registration created."
                });
            });

        var second = await coordinator.ExecuteOnceAsync(
            key,
            _ =>
            {
                callCount++;
                return Task.FromResult(new AppProvisioningResultDto
                {
                    Status = ProvisioningStatus.Created,
                    DisplayName = "TEST_DEMO_1",
                    ApplicationId = "obj-2",
                    AppId = "app-2",
                    Message = "Should not run."
                });
            });

        Assert.Equal(ProvisioningStatus.Created, first.Status);
        Assert.Equal(ProvisioningStatus.SkippedExists, second.Status);
        Assert.Equal("app-1", second.AppId);
        Assert.Equal(1, callCount);
    }

    [Fact]
    public async Task ExecuteOnceAsync_ConcurrentCalls_OnlyOneOperationRuns()
    {
        var coordinator = new AppRegistrationCreateCoordinator();
        var key = AppRegistrationCreateCoordinator.KeyForDisplayName("TEST_DEMO_1");
        var callCount = 0;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<AppProvisioningResultDto> Run() =>
            coordinator.ExecuteOnceAsync(
                key,
                async ct =>
                {
                    Interlocked.Increment(ref callCount);
                    await gate.Task.WaitAsync(ct);
                    return new AppProvisioningResultDto
                    {
                        Status = ProvisioningStatus.Created,
                        DisplayName = "TEST_DEMO_1",
                        ApplicationId = "obj-1",
                        AppId = "app-1",
                        Message = "App registration created."
                    };
                });

        var task1 = Run();
        var task2 = Run();

        await Task.Delay(50);
        gate.SetResult();
        var results = await Task.WhenAll(task1, task2);

        Assert.Equal(1, callCount);
        Assert.Equal(1, results.Count(r => r.Status == ProvisioningStatus.Created));
        Assert.Equal(1, results.Count(r => r.Status == ProvisioningStatus.SkippedExists));
        Assert.All(results, r => Assert.Equal("app-1", r.AppId));
    }

    [Fact]
    public async Task ExecuteOnceAsync_DifferentKeys_RunIndependently()
    {
        var coordinator = new AppRegistrationCreateCoordinator();
        var callCount = 0;

        await coordinator.ExecuteOnceAsync(
            AppRegistrationCreateCoordinator.KeyForDisplayName("APP_A"),
            _ =>
            {
                Interlocked.Increment(ref callCount);
                return Task.FromResult(new AppProvisioningResultDto { Status = ProvisioningStatus.Created, AppId = "a" });
            });

        await coordinator.ExecuteOnceAsync(
            AppRegistrationCreateCoordinator.KeyForDisplayName("APP_B"),
            _ =>
            {
                Interlocked.Increment(ref callCount);
                return Task.FromResult(new AppProvisioningResultDto { Status = ProvisioningStatus.Created, AppId = "b" });
            });

        Assert.Equal(2, callCount);
    }
}
