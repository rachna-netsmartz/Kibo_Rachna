using Kibo.TestingFramework.Client;

namespace Kibo.LegacyTests;

/// <summary>
/// Shares one <see cref="KiboApiClient"/> (and therefore one underlying
/// HttpClient) across every test in a class, via xUnit's
/// <see cref="IClassFixture{TFixture}"/>. Replaces the legacy pattern of
/// constructing a brand-new, never-disposed HttpClient in every test method.
/// </summary>
public sealed class KiboApiClientFixture : IDisposable
{
    public KiboApiClient Client { get; } = new();

    public void Dispose() => Client.Dispose();
}
