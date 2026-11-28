using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Readers.UseCases;
using soft.square.net.WebApi.Modules.Readers.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.Readers.Infrastructure.Http;

/// <summary>
/// Calls another module's API through the gateway (<c>Readers:ApiBaseUrl</c>), never in process, for the tenant of the
/// current scope. A call is either anonymous (the published side, read as any reader reads it) or the module's service
/// client's; it never carries a user's token.
/// </summary>
public sealed class ModuleGateway(HttpClient http, ServiceTokenSource tokens, ITenantContext tenant, IOptions<ReadersOptions> options)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>A GET with no token, as an anonymous reader sends it.</summary>
    public Task<HttpResponseMessage> GetPublicAsync(string source, string path, CancellationToken ct) => SendAsync(source, path, null, ct);

    /// <summary>
    /// What a module answers the service client: its value, "no such thing", or "not allowed" (also when no service
    /// client is configured). Everything else throws <see cref="SourceUnavailableException"/>.
    /// </summary>
    public async Task<SourceAnswer<T>> GetAsync<T>(string source, string path, CancellationToken ct) where T : class
    {
        if (!tokens.IsConfigured) return SourceAnswer<T>.Denied;
        var token = await tokens.GetAsync(ct);
        using var response = await SendAsync(source, path, token, ct);
        switch (response.StatusCode)
        {
            case HttpStatusCode.NotFound: return SourceAnswer<T>.NotFound;
            case HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden: return SourceAnswer<T>.Denied;
        }
        if (!response.IsSuccessStatusCode) throw Failure(source, response);
        return SourceAnswer<T>.Ok(await ReadAsync<T>(source, response, ct));
    }

    public static async Task<T> ReadAsync<T>(string source, HttpResponseMessage response, CancellationToken ct) where T : class
    {
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            return await JsonSerializer.DeserializeAsync<T>(stream, Json, ct)
                   ?? throw new SourceUnavailableException(source, "its answer was empty");
        }
        catch (Exception e) when (e is JsonException or HttpRequestException or IOException)
        {
            throw new SourceUnavailableException(source, "its answer could not be read", e);
        }
    }

    public static SourceUnavailableException Failure(string source, HttpResponseMessage response) =>
        new(source, $"it answered {(int)response.StatusCode}");

    private async Task<HttpResponseMessage> SendAsync(string source, string path, string? token, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, options.Value.ApiBaseUrl.TrimEnd('/') + path);
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (tenant.TenantId is { } id) request.Headers.TryAddWithoutValidation(TenancyNames.Header, id);
        try
        {
            return await http.SendAsync(request, ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new SourceUnavailableException(source, "it could not be reached", e);
        }
    }
}

/// <summary>
/// The module's own access token (client credentials, the <c>Readers:Service*</c> settings), cached until a minute before
/// it expires.
/// </summary>
public sealed class ServiceTokenSource(HttpClient http, IOptions<ReadersOptions> options)
{
    private const string Source = "The identity service";

    private readonly SemaphoreSlim _lock = new(1, 1);
    private string? _token;
    private DateTimeOffset _expires;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(options.Value.ServiceAuthority) && !string.IsNullOrWhiteSpace(options.Value.ServiceClientId)
        && !string.IsNullOrWhiteSpace(options.Value.ServiceClientSecret);

    public async Task<string> GetAsync(CancellationToken ct)
    {
        if (_token is { } cached && _expires > DateTimeOffset.UtcNow.AddMinutes(1)) return cached;
        await _lock.WaitAsync(ct);
        try
        {
            if (_token is { } again && _expires > DateTimeOffset.UtcNow.AddMinutes(1)) return again;
            var o = options.Value;
            using var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = o.ServiceClientId,
                ["client_secret"] = o.ServiceClientSecret,
                ["scope"] = "api"
            });
            using var response = await http.PostAsync($"{o.ServiceAuthority.TrimEnd('/')}/connect/token", form, ct);
            if (!response.IsSuccessStatusCode) throw ModuleGateway.Failure(Source, response);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            _token = json.RootElement.GetProperty("access_token").GetString()
                     ?? throw new SourceUnavailableException(Source, "it returned no token");
            _expires = DateTimeOffset.UtcNow.AddSeconds(
                json.RootElement.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var seconds) ? seconds : 300);
            return _token;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or KeyNotFoundException
                                  || e is TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new SourceUnavailableException(Source, "no token could be had", e);
        }
        finally
        {
            _lock.Release();
        }
    }
}
