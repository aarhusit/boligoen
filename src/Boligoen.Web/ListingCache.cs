using Boligoen.Client;
using Microsoft.Extensions.Options;

namespace Boligoen.Web;

public sealed class BoligoenOptions
{
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    /// <summary>How old the cached search may get before the next request triggers a refresh.</summary>
    public int RefreshMinutes { get; set; } = 15;
}

/// <summary>Logs in and searches at most once per RefreshMinutes; concurrent callers share one refresh.</summary>
public sealed class ListingCache(IOptions<BoligoenOptions> options, TimeProvider time, ILogger<ListingCache> log)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ListingSnapshot? _snapshot;

    public async Task<ListingSnapshot> GetAsync(bool force, CancellationToken ct)
    {
        if (IsFresh(_snapshot, force)) return _snapshot!;

        await _gate.WaitAsync(ct);
        try
        {
            if (IsFresh(_snapshot, force)) return _snapshot!;

            var o = options.Value;
            if (string.IsNullOrEmpty(o.Username) || string.IsNullOrEmpty(o.Password))
                throw new InvalidOperationException("Boligoen__Username / Boligoen__Password are not set.");

            using var client = new BoligoenClient();
            await client.LoginAsync(o.Username, o.Password, ct);
            var departments = await client.SearchAsync(ct: ct);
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
            _snapshot = Listings.Build(departments, time.GetUtcNow(), waitlist, offers);
            log.LogInformation("Refreshed: {Departments} departments, {Listings} free tenancies", departments.Count, _snapshot.Listings.Count);
            return _snapshot;
        }
        finally
        {
            _gate.Release();
        }
    }

    // A forced refresh still waits a minute between logins, so the button can't hammer the site.
    private bool IsFresh(ListingSnapshot? s, bool force) =>
        s is not null && time.GetUtcNow() - s.Updated < (force ? TimeSpan.FromMinutes(1) : TimeSpan.FromMinutes(options.Value.RefreshMinutes));
}
