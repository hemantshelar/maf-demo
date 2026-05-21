using EntraSpGovernance.Core.Models;

namespace EntraSpGovernance.Core.Tests;

public class ApplicationRegistrationTests
{
    [Fact]
    public void CountResultDto_StoresCountAndItems()
    {
        var dto = new CountResultDto<ApplicationRegistrationDto>
        {
            Count = 2,
            Items =
            [
                new() { DisplayName = "APP_REG_MAF_DEMO", AppId = "fb3aebe7-c914-4c79-8da9-7ab77d84584c" },
                new() { DisplayName = "MT-APP-REG", AppId = "ca991637-3132-47d7-968a-b7108777b50b" }
            ]
        };

        Assert.Equal(2, dto.Count);
        Assert.Equal(2, dto.Items.Count);
    }
}
