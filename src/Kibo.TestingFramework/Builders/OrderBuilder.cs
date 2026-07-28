using Kibo.TestingFramework.Models;

namespace Kibo.TestingFramework.Builders;

/// <summary>
/// Fluent, one-line test data construction for <see cref="Order"/>.
///
/// Anti-pattern eliminated: raw inline JSON string literals hand-built in
/// every legacy test (tests/Kibo.LegacyTests/OrderTests.cs:33-44, 68-79,
/// 101-112). A zero-config <c>new OrderBuilder().Build()</c> already
/// produces a fully valid order — every setter below is optional.
///
/// <example>
/// <code>
/// var order = new OrderBuilder()
///     .WithCustomerEmail("test@kibo.com")
///     .WithItems(2)                 // 2 random line items
///     .ForTenant("tenant-xyz")
///     .Build();
/// </code>
/// </example>
/// </summary>
public sealed class OrderBuilder
{
    private const string DefaultTenantId = "tenant-default";

    private string _customerEmail = RandomData.Email();
    private string _tenantId = DefaultTenantId;
    private List<LineItem> _lineItems = new() { new LineItemBuilder().Build() };

    public OrderBuilder WithCustomerEmail(string email)
    {
        _customerEmail = email;
        return this;
    }

    public OrderBuilder ForTenant(string tenantId)
    {
        _tenantId = tenantId;
        return this;
    }

    /// <summary>Replaces the current line items with <paramref name="count"/> randomly generated ones. Pass 0 for an empty-cart order (useful for Task 4's empty-lineItems edge case).</summary>
    public OrderBuilder WithItems(int count)
    {
        if (count < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(count), count, "Line item count cannot be negative.");
        }

        _lineItems = Enumerable.Range(0, count)
            .Select(_ => new LineItemBuilder().Build())
            .ToList();

        return this;
    }

    /// <summary>Adds one specific, fully-built line item on top of whatever is already present.</summary>
    public OrderBuilder WithItem(LineItem item)
    {
        _lineItems.Add(item);
        return this;
    }

    /// <summary>Adds one line item configured via a nested <see cref="LineItemBuilder"/>, e.g. to combine random items with a specific edge-case one.</summary>
    public OrderBuilder WithItem(Action<LineItemBuilder> configure)
    {
        var builder = new LineItemBuilder();
        configure(builder);
        _lineItems.Add(builder.Build());
        return this;
    }

    /// <summary>Replaces all line items wholesale.</summary>
    public OrderBuilder WithLineItems(IEnumerable<LineItem> items)
    {
        _lineItems = items.ToList();
        return this;
    }

    public Order Build() => new()
    {
        CustomerEmail = _customerEmail,
        TenantId = _tenantId,
        Status = "Pending",
        // Defensive copy: two orders built from the same builder instance
        // must not alias the same List<LineItem>.
        LineItems = new List<LineItem>(_lineItems)
    };
}
