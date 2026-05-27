using EntraSpGovernance.Core.Models;

namespace EntraSpGovernance.Core.Tests;

public class AppProvisioningResultTests
{
    [Fact]
    public void SkippedExists_Result_HasExpectedShape()
    {
        var result = new AppProvisioningResultDto
        {
            Status = ProvisioningStatus.SkippedExists,
            DisplayName = "TEST_APP",
            ApplicationId = "obj-123",
            AppId = "app-guid",
            Message = "App registration already exists."
        };

        Assert.Equal(ProvisioningStatus.SkippedExists, result.Status);
        Assert.Equal("TEST_APP", result.DisplayName);
        Assert.Equal("obj-123", result.ApplicationId);
        Assert.Equal("app-guid", result.AppId);
    }
}
