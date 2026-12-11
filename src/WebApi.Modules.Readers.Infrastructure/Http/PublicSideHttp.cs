using System.Net.Http.Json;
using System.Net;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Readers.UseCases;
using soft.square.net.WebApi.Modules.Readers.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.Readers.Infrastructure.Http;

/// <summary>ContentDesigner's anonymous render of a published post (<c>/api/contentdesigner/render</c>).</summary>
/// <remarks>
/// The platform answers 401 to an anonymous call of a route nobody mapped: here, ContentDesigner is not installed (or is
/// switched off). A tenant without it must still be exported, so that is <see cref="SourceStatus.Denied"/>: no view.
/// </remarks>
public sealed class DesignViewsHttp(ModuleGateway gateway) : IDesignViews
{
    private const string Source = "ContentDesigner";

    /// <summary>
    /// Asks without a <c>view</c> first (a design with one web page answers it for every device). When ContentDesigner says
    /// the design has a page per view (<c>X-Design-Outputs</c> is not <c>responsive</c>), asks again for <c>view=mobile</c>:
    /// the reader app is the mobile audience and never picks by device. The AMP page has no views.
    /// </summary>
    public async Task<SourceAnswer<string>> RenderAsync(string publicId, string culture, bool amp, CancellationToken ct)
    {
        var path = Path(publicId, culture, amp, view: null);
        var (answer, perView) = await GetAsync(path, ct);
        if (amp || !perView) return answer;
        return (await GetAsync(Path(publicId, culture, amp, ViewMobile), ct)).Answer;
    }

    public const string ViewMobile = "mobile";

    private static string Path(string publicId, string culture, bool amp, string? view) =>
        $"/api/contentdesigner/render/{Uri.EscapeDataString(publicId)}{(amp ? "/amp" : "")}?culture={Uri.EscapeDataString(culture)}"
        + (view is null ? "" : $"&view={view}");

    private async Task<(SourceAnswer<string> Answer, bool PerView)> GetAsync(string path, CancellationToken ct)
    {
        using var response = await gateway.GetPublicAsync(Source, path, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return (SourceAnswer<string>.NotFound, false);
        if (response.StatusCode == HttpStatusCode.Unauthorized) return (SourceAnswer<string>.Denied, false);
        if (!response.IsSuccessStatusCode) throw ModuleGateway.Failure(Source, response);
        try
        {
            var html = await response.Content.ReadAsStringAsync(ct);
            var outputs = response.Headers.TryGetValues("X-Design-Outputs", out var values) ? string.Join(",", values).Trim() : null;
            var perView = !string.IsNullOrEmpty(outputs) && !outputs.Equals("responsive", StringComparison.OrdinalIgnoreCase);
            return (string.IsNullOrWhiteSpace(html) ? SourceAnswer<string>.NotFound : SourceAnswer<string>.Ok(html), perView);
        }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            throw new SourceUnavailableException(Source, "its answer could not be read", e);
        }
    }
}

/// <summary>
/// Storage's anonymous public address of a file (<c>/api/storage/public/{tenant}/{fileId}/{name}</c>): a redirect when the
/// file is in a public folder, 404 otherwise (401 where Storage is not installed). Asked without a token, and the
/// redirect is not followed.
/// </summary>
public sealed class PublicMediaHttp(HttpClient http, IOptions<ReadersOptions> options) : IPublicMedia
{
    private const string Source = "Storage";

    public async Task<string?> UrlAsync(string tenantId, Guid fileId, CancellationToken ct)
    {
        var path = $"/api/storage/public/{Uri.EscapeDataString(tenantId)}/{fileId:D}/media";
        try
        {
            using var response = await http.GetAsync(options.Value.ApiBaseUrl.TrimEnd('/') + path, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized) return null;
            if ((int)response.StatusCode is not (>= 300 and < 400)) throw ModuleGateway.Failure(Source, response);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new SourceUnavailableException(Source, "it could not be reached", e);
        }
        return Shown() + path;
    }

    private sealed record SizeWire(int Width, int Height);
    private sealed record CropWire(string? Name, List<SizeWire>? Sizes);
    private sealed record ImageWire(string? Path, string? Slug, string? Version, List<string>? Formats, List<CropWire>? Crops);

    /// <summary>
    /// Storage's anonymous image info (<c>/api/storage/images/{tenant}/{fileId}</c>): 404 for a file that is no public
    /// image (401 where Storage is not installed). The URLs are those of the whole picture (crop <c>original</c>), webp when
    /// offered.
    /// </summary>
    public async Task<IReadOnlyList<RenditionSize>?> SizesAsync(string tenantId, Guid fileId, CancellationToken ct)
    {
        var path = $"/api/storage/images/{Uri.EscapeDataString(tenantId)}/{fileId:D}";
        ImageWire? image;
        try
        {
            using var response = await http.GetAsync(options.Value.ApiBaseUrl.TrimEnd('/') + path, ct);
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized) return null;
            if (!response.IsSuccessStatusCode) throw ModuleGateway.Failure(Source, response);
            image = await response.Content.ReadFromJsonAsync<ImageWire>(System.Text.Json.JsonSerializerOptions.Web, ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new SourceUnavailableException(Source, "it could not be reached", e);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }

        if (image is not { Path: { Length: > 0 } imagePath, Slug: { Length: > 0 } slug, Version: { Length: > 0 } version }
            || !imagePath.StartsWith("/", StringComparison.Ordinal))
            return null;
        var crop = image.Crops?.FirstOrDefault(c => c.Name == "original") ?? image.Crops?.FirstOrDefault();
        var format = image.Formats?.Contains("webp") == true ? "webp" : "jpg";
        var sizes = (crop?.Sizes ?? []).Where(z => z.Width > 0 && z.Height > 0).OrderBy(z => z.Width)
            .Select(z => new RenditionSize(z.Width, z.Height,
                $"{Shown()}{imagePath}/{z.Width}x{z.Height}/{Uri.EscapeDataString(slug)}.{format}?v={Uri.EscapeDataString(version)}"))
            .ToList();
        return sizes.Count == 0 ? null : sizes;
    }

    private string Shown() =>
        (string.IsNullOrWhiteSpace(options.Value.MediaBaseUrl) ? options.Value.ApiBaseUrl : options.Value.MediaBaseUrl).TrimEnd('/');
}
