namespace soft.square.net.WebApi.Modules.Readers.Infrastructure.Http;

/// <summary>
/// The module's one HTTP client. The module owns and disposes it, with no <c>IHttpClientFactory</c>: the factory's
/// handler timers keep an unloaded module in memory for minutes. Redirects are not followed (Storage answers a public
/// file with one, and that is the answer) and no cookies are kept. Connections are renewed so DNS changes are seen.
/// </summary>
public sealed class ModuleHttp : IDisposable
{
    public HttpClient Client { get; } = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    })
    {
        Timeout = TimeSpan.FromSeconds(20)
    };

    public void Dispose() => Client.Dispose();
}
