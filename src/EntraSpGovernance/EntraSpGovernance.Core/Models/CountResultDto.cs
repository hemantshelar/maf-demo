namespace EntraSpGovernance.Core.Models;

public sealed class CountResultDto<T>
{
    public int Count { get; set; }
    public IReadOnlyList<T> Items { get; set; } = [];
}
