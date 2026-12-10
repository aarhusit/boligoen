using System.Security.Cryptography;
using Boligoen.Client;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Boligoen.Web;

public sealed class BoligoenOptions
{
    /// <summary>How old a user's cached search may get before the next request triggers a refresh.</summary>
    public int RefreshMinutes { get; set; } = 15;
    /// <summary>A session that has not been used for this long is dropped, and the user logs in again.</summary>
    public int IdleMinutes { get; set; } = 120;
    /// <summary>Upper bound on concurrent sessions held in memory.</summary>
    public int MaxSessions { get; set; } = 200;
}

/// <summary>The boligoen.dk session lost its login (expired or logged out on the site).</summary>
public sealed class SessionExpiredException() : Exception("The boligoen.dk session has expired.");

/// <summary>
/// The public search, shared by everyone. boligoen.dk's search works without login, so this uses an anonymous client
/// and holds only public data. Refreshed at most once per RefreshMinutes (forced: once a minute).
/// </summary>
public sealed class PublicSearch(IOptions<BoligoenOptions> options, TimeProvider time, ILogger<PublicSearch> log)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private (IReadOnlyList<Department> Departments, DateTimeOffset Updated)? _result;

    public async Task<(IReadOnlyList<Department> Departments, DateTimeOffset Updated)> GetAsync(bool force, CancellationToken ct)
    {
        if (Fresh(force)) return _result!.Value;
        await _gate.WaitAsync(ct);
        try
        {
            if (Fresh(force)) return _result!.Value;
            using var client = new BoligoenClient();
            var departments = await client.SearchAsync(ct: ct);
            _result = (departments, time.GetUtcNow());
            log.LogInformation("Public search refreshed: {Departments} departments", departments.Count);
            return _result.Value;
        }
        finally
        {
            _gate.Release();
        }
    }

    private bool Fresh(bool force) =>
        _result is { } r && time.GetUtcNow() - r.Updated < (force ? TimeSpan.FromMinutes(1) : TimeSpan.FromMinutes(options.Value.RefreshMinutes));
}

/// <summary>The member's own data: waiting list (queue numbers) and offers. Only ever read through their session.</summary>
public sealed record PersonalData(IReadOnlyList<WaitlistDepartment> Waitlist, IReadOnlyList<Offer> Offers, DateTimeOffset Updated);

/// <summary>
/// One logged-in visitor. Holds only the boligoen.dk cookies (inside the client) and that user's own data.
/// The password is used once for the login and never stored.
/// </summary>
public sealed class UserSession(BoligoenClient client, Member member, TimeProvider time, BoligoenOptions options, ILogger log) : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private PersonalData? _data;

    public Member Member { get; } = member;

    public async Task<PersonalData> GetAsync(bool force, CancellationToken ct)
    {
        if (IsFresh(_data, force)) return _data!;

        await _gate.WaitAsync(ct);
        try
        {
            if (IsFresh(_data, force)) return _data!;
            if (await client.GetMemberAsync(ct) is null) throw new SessionExpiredException();

            IReadOnlyList<WaitlistDepartment> waitlist = [];
            try
            {
                waitlist = await client.GetWaitlistAsync(ct);
            }
            catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or System.Text.Json.JsonException)
            {
                log.LogWarning(ex, "Waiting list could not be fetched; showing listings without queue numbers");
            }
            IReadOnlyList<Offer> offers = [];
            try
            {
                offers = await client.GetOffersAsync(ct);
            }
            catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or System.Text.Json.JsonException)
            {
                log.LogWarning(ex, "Offers could not be fetched");
            }
            return _data = new(waitlist, offers, time.GetUtcNow());
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The offer letter PDF for one of this member's own offers (key companyNo_departmentNo_tenancyNo), or null.</summary>
    public async Task<byte[]?> GetOfferPdfAsync(string key, CancellationToken ct)
    {
        var data = await GetAsync(false, ct);
        var offer = data.Offers.FirstOrDefault(o => $"{o.CompanyNo}_{o.DepartmentNo}_{o.TenancyNo}" == key);
        if (offer?.OfferPdfLink is not { Length: > 0 } link || Listings.SiteUrl(link) is null) return null;
        return await client.GetOfferPdfAsync(link, ct);
    }

    // A forced refresh still waits a minute, so the button can't hammer the site.
    private bool IsFresh(PersonalData? d, bool force) =>
        d is not null && time.GetUtcNow() - d.Updated < (force ? TimeSpan.FromMinutes(1) : TimeSpan.FromMinutes(options.RefreshMinutes));

    public void Dispose()
    {
        client.Dispose();
        _gate.Dispose();
    }
}

/// <summary>In-memory sessions keyed by a random cookie value. Nothing is written to disk; a restart logs everyone out.</summary>
public sealed class UserSessions(IOptions<BoligoenOptions> options, TimeProvider time, ILogger<UserSessions> log) : IDisposable
{
    public const string CookieName = "bo_session";

    private readonly MemoryCache _sessions = new(new MemoryCacheOptions { SizeLimit = options.Value.MaxSessions });

    /// <summary>Logs in on boligoen.dk. Returns the new session id, or null when the site rejects the credentials.</summary>
    public async Task<string?> LoginAsync(string username, string password, CancellationToken ct)
    {
        var client = new BoligoenClient();
        try
        {
            await client.LoginAsync(username, password, ct);
            var member = await client.GetMemberAsync(ct) ?? throw new InvalidOperationException("No member after login.");
            var id = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            var session = new UserSession(client, member, time, options.Value, log);
            _sessions.Set(id, session, new MemoryCacheEntryOptions
            {
                Size = 1,
                SlidingExpiration = TimeSpan.FromMinutes(options.Value.IdleMinutes),
                PostEvictionCallbacks = { new PostEvictionCallbackRegistration { EvictionCallback = (_, v, _, _) => (v as IDisposable)?.Dispose() } },
            });
            return id;
        }
        catch (InvalidOperationException ex) when (ex.Message.StartsWith("Login failed", StringComparison.Ordinal))
        {
            client.Dispose();
            return null;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    public UserSession? Find(string? id) => id is not null && _sessions.TryGetValue(id, out UserSession? s) ? s : null;

    public void Remove(string? id)
    {
        if (id is not null) _sessions.Remove(id);
    }

    public void Dispose() => _sessions.Dispose();
}
