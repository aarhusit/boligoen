using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Boligoen.Client;

/// <summary>
/// Read-only client for boligoen.dk (Umbraco + BoligExtra).
/// Flow: GET / (ufprt token) -> POST / (login) -> GET /soeg-bolig/ (ufprt) -> POST /soeg-bolig/ (criteria into session)
/// -> GET /BoligExtra/aspx/DoSearch (JSON with all departments + tenancies).
/// </summary>
public sealed partial class BoligoenClient : IDisposable
{
    public static readonly Uri BaseAddress = new("https://boligoen.dk/");

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _http;

    public BoligoenClient(HttpMessageHandler? handler = null)
    {
        handler ??= new HttpClientHandler { CookieContainer = new CookieContainer(), AllowAutoRedirect = false };
        _http = new HttpClient(handler) { BaseAddress = BaseAddress, Timeout = TimeSpan.FromMinutes(2) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; BoligoenClient/1.0)");
    }

    public async Task LoginAsync(string username, string password, CancellationToken ct = default)
    {
        var html = await _http.GetStringAsync("/", ct);
        var token = ExtractUfprtAfter(html, "name=\"Username\"")
            ?? throw new InvalidOperationException("Login form (ufprt) not found on front page.");

        using var form = new MultipartFormDataContent
        {
            { new StringContent(""), "RedirectUrl" },
            { new StringContent(username), "Username" },
            { new StringContent(password), "Password" },
            { new StringContent(token), "ufprt" },
        };
        using var res = await _http.PostAsync("/", form, ct);

        // Success = 302 to /min-side/. A failed login re-renders the page with 200.
        if (res.StatusCode != HttpStatusCode.Redirect || await GetMemberAsync(ct) is null)
            throw new InvalidOperationException($"Login failed (HTTP {(int)res.StatusCode}).");
    }

    public async Task<Member?> GetMemberAsync(CancellationToken ct = default)
    {
        var body = await _http.GetStringAsync("/umbraco/surface/interessent/GetLoggedInInteressent", ct);
        return string.IsNullOrWhiteSpace(body) ? null : JsonSerializer.Deserialize<Member>(body, Json);
    }

    /// <summary>Runs a search with the given criteria and returns every department in the result.</summary>
    public async Task<IReadOnlyList<Department>> SearchAsync(SearchCriteria? criteria = null, CancellationToken ct = default)
    {
        criteria ??= new();
        var html = await _http.GetStringAsync("/soeg-bolig/", ct);
        var token = ExtractUfprtAfter(html, "id=\"searchForm\"")
            ?? throw new InvalidOperationException("Search form (ufprt) not found.");

        using (var form = criteria.ToForm(token))
        using (var res = await _http.PostAsync("/soeg-bolig/", form, ct))
            res.EnsureSuccessStatusCode();

        // DoSearch 302s to /500.html unless it looks like the site's own XHR.
        using var req = new HttpRequestMessage(HttpMethod.Get, $"/BoligExtra/aspx/DoSearch?_={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}");
        req.Headers.Add("X-Requested-With", "XMLHttpRequest");
        req.Headers.Referrer = new Uri(BaseAddress, "/soeg-bolig/");
        req.Headers.Accept.ParseAdd("application/json");
        using var search = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (search.StatusCode != HttpStatusCode.OK)
            throw new InvalidOperationException($"DoSearch failed (HTTP {(int)search.StatusCode} {search.Headers.Location}).");

        return await search.Content.ReadFromJsonAsync<List<Department>>(Json, ct) ?? [];
    }

    /// <summary>The logged-in member's waiting list with queue numbers (read-only).</summary>
    public async Task<IReadOnlyList<WaitlistDepartment>> GetWaitlistAsync(CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"/umbraco/surface/wish/GetMemberWaitlistGrouped?random={Random.Shared.NextDouble()}");
        req.Headers.Add("X-Requested-With", "XMLHttpRequest");
        req.Headers.Referrer = new Uri(BaseAddress, "/min-side/");
        req.Headers.Accept.ParseAdd("application/json");
        using var res = await _http.SendAsync(req, ct);
        if (res.StatusCode != HttpStatusCode.OK)
            throw new InvalidOperationException($"GetMemberWaitlistGrouped failed (HTTP {(int)res.StatusCode}).");
        return await res.Content.ReadFromJsonAsync<List<WaitlistDepartment>>(Json, ct) ?? [];
    }

    /// <summary>Current housing offers for the logged-in member (read-only; answering is left to boligoen.dk).</summary>
    public async Task<IReadOnlyList<Offer>> GetOffersAsync(CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "/umbraco/api/offers/getofferlist");
        req.Headers.Referrer = new Uri(BaseAddress, "/min-side/boligtilbud/");
        req.Headers.Accept.ParseAdd("application/json");
        using var res = await _http.SendAsync(req, ct);
        if (res.StatusCode != HttpStatusCode.OK)
            throw new InvalidOperationException($"getofferlist failed (HTTP {(int)res.StatusCode}).");
        return await res.Content.ReadFromJsonAsync<List<Offer>>(Json, ct) ?? [];
    }

    /// <summary>
    /// Downloads an offer letter PDF (OfferPdfLink, e.g. /umbraco/incom/filesurface/GetOfferFile?...) with this session's
    /// cookies. Only boligoen.dk links; returns null when the site sends anything but a PDF.
    /// </summary>
    public async Task<byte[]?> GetOfferPdfAsync(string link, CancellationToken ct = default)
    {
        var url = Listings.SiteUrl(link) ?? throw new ArgumentException("Not a boligoen.dk link.", nameof(link));
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Referrer = new Uri(BaseAddress, "/min-side/boligtilbud/");
        using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (res.StatusCode != HttpStatusCode.OK) return null;
        if (res.Content.Headers.ContentLength > MaxPdfBytes) return null;
        var bytes = await res.Content.ReadAsByteArrayAsync(ct);
        return bytes.Length is > 4 and <= MaxPdfBytes && bytes.AsSpan(0, 5).SequenceEqual("%PDF-"u8) ? bytes : null;
    }

    private const int MaxPdfBytes = 20 * 1024 * 1024;

    private static string? ExtractUfprtAfter(string html, string marker)
    {
        var i = html.IndexOf(marker, StringComparison.Ordinal);
        if (i < 0) return null;
        var m = UfprtRegex().Match(html, i);
        return m.Success ? m.Groups[1].Value : null;
    }

    [GeneratedRegex("""name=['"]ufprt['"][^>]*value=['"]([0-9A-Fa-f]+)['"]""")]
    private static partial Regex UfprtRegex();

    public void Dispose() => _http.Dispose();
}

public sealed record Member(int InteressentNo, string Name, int MemberNo);
