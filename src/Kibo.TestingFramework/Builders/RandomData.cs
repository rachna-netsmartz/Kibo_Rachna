namespace Kibo.TestingFramework.Builders;

/// <summary>
/// Hand-rolled random value generation for builder defaults. Deliberately not
/// a third-party faker library (e.g. Bogus) — keeps Kibo.TestingFramework
/// dependency-free, and the randomness needs here are simple enough
/// (an email, a SKU, a quantity, a price) that a library would be overkill.
/// Uses <see cref="Random.Shared"/>, which is thread-safe, so builders are
/// safe to use from parallel test execution.
/// </summary>
internal static class RandomData
{
    internal static string Email() =>
        $"test-{Guid.NewGuid():N}@kibo-test.example";

    internal static string ProductCode() =>
        $"SKU-{Random.Shared.Next(1, 10_000):D4}";

    internal static int Quantity() =>
        Random.Shared.Next(1, 6);

    internal static decimal UnitPrice() =>
        Math.Round((decimal)Random.Shared.NextDouble() * 100 + 1m, 2);
}
