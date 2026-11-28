using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;
using Microsoft.Extensions.Localization;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.MudTail;
using soft.square.net.WebApi.Modules.Readers.Client;

namespace soft.square.net.Module.Readers;

/// <summary>
/// What every page of this module shares: the API client on the host's "WebApi" HttpClient (the gateway, with the
/// access token), the texts (English keys, Arabic in i18n/ar.json), one-call-at-a-time state and readable errors.
/// </summary>
public abstract class ReadersPageBase : ComponentBase
{
    [Inject] protected IHttpClientFactory HttpClients { get; set; } = default!;
    [Inject] protected IStringLocalizerFactory Texts { get; set; } = default!;
    [Inject] protected MudTailRuntime MudTail { get; set; } = default!;

    private IStringLocalizer? _l;

    /// <summary>The module's texts: <c>L["English text"]</c>.</summary>
    protected IStringLocalizer L => _l ??= Texts.Create(typeof(ReadersPageBase));

    private HttpClient? _http;

    /// <summary>The module's routes (/api/readers/...) reach the pool that runs the module through the gateway.</summary>
    protected ReadersClient Api => new(_http ??= HttpClients.CreateClient(HttpClientNames.WebApi));

    protected bool Busy { get; private set; }
    protected string? Error { get; set; }

    /// <summary>The HTTP status of the last failed call, or null.</summary>
    protected int? FailedStatus { get; private set; }

    /// <summary>Runs one API call: busy flag, error message and toast, and <paramref name="then"/> when it succeeded.</summary>
    protected async Task<bool> RunAsync(Func<Task> call, Func<Task>? then = null, bool toast = true)
    {
        Busy = true;
        Error = null;
        FailedStatus = null;
        StateHasChanged();
        try
        {
            await call();
        }
        catch (AccessTokenNotAvailableException ex)
        {
            ex.Redirect(); // the session ended: sign in again and come back
            return false;
        }
        catch (Exception ex)
        {
            FailedStatus = (ex as ReadersApiException)?.StatusCode;
            Error = Describe(ex);
            if (toast) await MudTail.ToastAsync(Error, "error");
            return false;
        }
        finally
        {
            Busy = false;
            StateHasChanged();
        }

        if (then is not null) await then();
        StateHasChanged();
        return true;
    }

    /// <summary>A failed call in words: the status's own meaning, with the server's explanation when it gave one.</summary>
    protected string Describe(Exception ex) => ex switch
    {
        ReadersApiException { StatusCode: 400 } api => ProblemDetail(api) ?? L["The values were not accepted."],
        ReadersApiException { StatusCode: 401 } => L["Your session was not accepted. Sign in again."],
        ReadersApiException { StatusCode: 403 } api => ProblemDetail(api) is { } detail
            ? L["You may not do this: {0}", detail]
            : L["Your account lacks the permission for this."],
        ReadersApiException { StatusCode: 404 } api => ProblemDetail(api) ?? L["Not found."],
        ReadersApiException { StatusCode: 409 } api => ProblemDetail(api) ?? L["Someone changed this meanwhile. Reload and try again."],
        ReadersApiException { StatusCode: 503 } api => ProblemDetail(api) ?? L["The server could not do this now. Try again."],
        ReadersApiException api => L["The request failed ({0}).", api.StatusCode],
        HttpRequestException => L["The server could not be reached."],
        _ => L["Something went wrong: {0}", ex.Message],
    };

    /// <summary>The "detail" of a problem-details response body, if it is one.</summary>
    private static string? ProblemDetail(ReadersApiException api)
    {
        if (string.IsNullOrWhiteSpace(api.Response) || !api.Response.TrimStart().StartsWith('{')) return null;
        try
        {
            using var json = JsonDocument.Parse(api.Response);
            return json.RootElement.TryGetProperty("detail", out var value) && value.GetString() is { Length: > 0 } text ? text : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    protected static string When(DateTimeOffset? at) => at?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "";
}
