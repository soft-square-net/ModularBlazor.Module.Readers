namespace soft.square.net.WebApi.Modules.Readers.UseCases;

/// <summary>Module settings (section <c>Readers</c>; defaults in the manifest, changed on the Host Modules page).</summary>
public sealed class ReadersOptions
{
    /// <summary>The gateway the module reads the other modules through.</summary>
    public string ApiBaseUrl { get; set; } = "http://localhost:5080";

    /// <summary>
    /// The address readers (and the CDN) load public files from: media URLs are
    /// <c>{MediaBaseUrl}/api/storage/public/{tenant}/{fileId}/media</c>. Empty: <see cref="ApiBaseUrl"/>.
    /// </summary>
    public string MediaBaseUrl { get; set; } = "";

    // The module's own service client (client credentials, scope "api"): the export runs in the background, with no
    // user's token. It reads names and filing with it; published text, views and public files are read anonymously.
    public string ServiceAuthority { get; set; } = "";
    public string ServiceClientId { get; set; } = "";
    public string ServiceClientSecret { get; set; } = "";

    /// <summary>How often the export queue is looked at.</summary>
    public TimeSpan ExportInterval { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>The most posts one tick exports for their events, per tenant.</summary>
    public int ExportBatchSize { get; set; } = 10;

    /// <summary>The most posts of a resync one tick exports, per tenant: the resync's rate limit.</summary>
    public int ResyncBatchSize { get; set; } = 5;

    /// <summary>The feed events a resync reads per tick (Content's most is 500).</summary>
    public int ResyncFeedPageSize { get; set; } = 500;

    /// <summary>How long a post cannot be sent as breaking again in the same culture.</summary>
    public TimeSpan BreakingRepeatDelay { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>The largest page the export list returns.</summary>
    public int MaxPageSize { get; set; } = 100;
}
