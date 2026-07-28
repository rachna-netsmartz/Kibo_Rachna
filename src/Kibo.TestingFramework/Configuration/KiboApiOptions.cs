namespace Kibo.TestingFramework.Configuration;

/// <summary>
/// Resolves Kibo API client configuration.
///
/// Anti-pattern eliminated: legacy tests hardcoded "http://localhost:5000"
/// in four separate places (OrderTests.cs:27,63,95,146). Here the base URL
/// has a single resolution path so it only ever needs to change in one spot.
///
/// Precedence: explicit constructor argument &gt; environment variable &gt; default.
/// </summary>
public sealed class KiboApiOptions
{
    private const string DefaultBaseUrl = "http://localhost:5000";
    private const string BaseUrlEnvVar = "KIBO_API_BASE_URL";
    private const string LoggingEnvVar = "KIBO_TEST_LOGGING";

    /// <summary>Base URL of the Kibo Mock API, e.g. "http://localhost:5000".</summary>
    public string BaseUrl { get; }

    /// <summary>Whether request/response bodies are captured in diagnostic logs. Off by default.</summary>
    public bool EnableLogging { get; }

    /// <summary>Tenant header attached to requests that don't specify one explicitly.</summary>
    public string? DefaultTenantId { get; }

    public KiboApiOptions(string? baseUrl = null, bool? enableLogging = null, string? defaultTenantId = null)
    {
        BaseUrl = baseUrl
            ?? Environment.GetEnvironmentVariable(BaseUrlEnvVar)
            ?? DefaultBaseUrl;

        EnableLogging = enableLogging
            ?? (bool.TryParse(Environment.GetEnvironmentVariable(LoggingEnvVar), out var parsedLogging) && parsedLogging);

        DefaultTenantId = defaultTenantId;
    }
}
