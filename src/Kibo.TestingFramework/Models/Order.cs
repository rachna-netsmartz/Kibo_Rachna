namespace Kibo.TestingFramework.Models;

/// <summary>
/// Client-side DTO mirroring Kibo.MockApi.Models.Order. Deliberately not shared
/// with the MockApi project — the framework talks to the API only over HTTP,
/// the way a real external test suite would against a deployed service.
/// </summary>
public sealed class Order
{
    public Guid Id { get; set; }
    public string TenantId { get; set; } = string.Empty;
    public string CustomerEmail { get; set; } = string.Empty;
    public string Status { get; set; } = "Pending";
    public List<LineItem> LineItems { get; set; } = new();
}

public sealed class LineItem
{
    public string ProductCode { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
}
