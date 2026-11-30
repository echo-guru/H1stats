namespace H1Stats.Core.Configuration;

/// <summary>
/// Australian Medicines Terminology (AMT) lookup. AMT is queried from a FHIR terminology server
/// (Ontoserver). Defaults to the public CSIRO demonstration server so the tool works out of the box;
/// for production use point it at the National Clinical Terminology Service (NCTS):
/// <c>https://api.healthterminologies.gov.au/integration/v2/fhir</c> with the free NCTS client
/// credentials (<c>AMT_CLIENT_ID</c> / <c>AMT_CLIENT_SECRET</c>).
/// Credentials are never sent to the browser.
/// </summary>
public class AmtSettings
{
    public const string SectionName = "Amt";
    public const string EnvBaseUrl = "AMT_BASE_URL";
    public const string EnvClientId = "AMT_CLIENT_ID";
    public const string EnvClientSecret = "AMT_CLIENT_SECRET";
    public const string EnvTokenUrl = "AMT_TOKEN_URL";

    /// <summary>FHIR base URL of the terminology server (no trailing slash needed).</summary>
    public string BaseUrl { get; set; } = "https://r4.ontoserver.csiro.au/fhir";

    /// <summary>
    /// SNOMED CT-AU edition (module) URI. Left unversioned so the server's latest release is used.
    /// </summary>
    public string EditionUri { get; set; } = "http://snomed.info/sct/32506021000036107";

    /// <summary>OAuth2 client-credentials token endpoint. Only used when ClientId/ClientSecret are set.</summary>
    public string TokenUrl { get; set; } = "https://api.healthterminologies.gov.au/oauth2/token";

    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";

    public int TimeoutSeconds { get; set; } = 30;

    public bool UsesAuthentication =>
        !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);

    public static void ApplyEnvironmentOverrides(AmtSettings settings)
    {
        static string? Env(string name) =>
            Environment.GetEnvironmentVariable(name) is { } v && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;

        if (Env(EnvBaseUrl) is { } baseUrl) settings.BaseUrl = baseUrl;
        if (Env(EnvTokenUrl) is { } tokenUrl) settings.TokenUrl = tokenUrl;
        if (Env(EnvClientId) is { } id) settings.ClientId = id;
        if (Env(EnvClientSecret) is { } secret) settings.ClientSecret = secret;
    }
}
