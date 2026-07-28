using Kibo.TestingFramework.Models;

namespace Kibo.TestingFramework.Builders;

/// <summary>
/// Fluent builder for a single <see cref="LineItem"/>. Has random-but-valid
/// defaults out of the box; every setter is overridable individually.
///
/// Intentionally does NOT validate values (e.g. negative quantity/price are
/// allowed through) — Task 4's edge-case tests need to construct exactly
/// those "invalid" payloads to see how the API actually responds.
/// </summary>
public sealed class LineItemBuilder
{
    private string _productCode = RandomData.ProductCode();
    private int _quantity = RandomData.Quantity();
    private decimal _unitPrice = RandomData.UnitPrice();

    public LineItemBuilder WithProductCode(string productCode)
    {
        _productCode = productCode;
        return this;
    }

    public LineItemBuilder WithQuantity(int quantity)
    {
        _quantity = quantity;
        return this;
    }

    public LineItemBuilder WithUnitPrice(decimal unitPrice)
    {
        _unitPrice = unitPrice;
        return this;
    }

    public LineItem Build() => new()
    {
        ProductCode = _productCode,
        Quantity = _quantity,
        UnitPrice = _unitPrice
    };
}
