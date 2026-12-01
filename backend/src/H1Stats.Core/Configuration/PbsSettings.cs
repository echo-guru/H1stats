namespace H1Stats.Core.Configuration;

/// <summary>
/// Pharmaceutical Benefits Scheme (PBS) schedule data, used to show ATC classes and PBS indications on the
/// Medications page. The data comes from the Department of Health's PBS API
/// (<c>https://data-api.health.gov.au/pbs/api/v3</c>), which requires a free <c>Subscription-Key</c> from
/// <c>https://data-api-portal.health.gov.au/</c>. The key stays on the server and is never sent to the browser.
/// The API is rate limited (a small number of requests per window, shared by all users of a key), so the schedule
/// is downloaded in the background and stored locally; lookups never call the PBS API.
/// </summary>
public class PbsSettings
{
    public const string SectionName = "Pbs";
    public const string EnvSubscriptionKey = "PBS_SUBSCRIPTION_KEY";
    public const string EnvBaseUrl = "PBS_BASE_URL";

    public string BaseUrl { get; set; } = "https://data-api.health.gov.au/pbs/api/v3";

    public string SubscriptionKey { get; set; } = "";

    public int TimeoutSeconds { get; set; } = 120;

    /// <summary>Check for a new monthly schedule when the API starts and then every 12 hours.</summary>
    public bool AutoRefresh { get; set; } = true;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(SubscriptionKey);

    public static void ApplyEnvironmentOverrides(PbsSettings settings)
    {
        static string? Env(string name) =>
            Environment.GetEnvironmentVariable(name) is { } v && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;

        if (Env(EnvBaseUrl) is { } baseUrl) settings.BaseUrl = baseUrl;
        if (Env(EnvSubscriptionKey) is { } key) settings.SubscriptionKey = key;
    }
}
