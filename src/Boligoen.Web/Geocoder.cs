using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Json;
using Boligoen.Client;

namespace Boligoen.Web;

/// <summary>
/// Places offers on their street address (street + house number) via OpenStreetMap Nominatim, which carries the
/// Danish address register. DAWA closed on 1 July 2026 and its successors need a token, Nominatim does not.
/// Nominatim's usage policy: at most 1 request/s and a descriptive User-Agent, so lookups are serialised and cached.
/// </summary>
public sealed class Geocoder(IHttpClientFactory factory, ILogger<Geocoder> log)
{
    public const string ClientName = "nominatim";

    private readonly ConcurrentDictionary<string, (double Lat, double Lng)?> _cache = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTime _last = DateTime.MinValue;

    /// <summary>Offers with Lat/Lng moved to the address where it is found; the department's point is kept otherwise.</summary>
    public async Task<IReadOnlyList<OfferItem>> PlaceAsync(IReadOnlyList<OfferItem> offers, CancellationToken ct)
    {
        List<OfferItem> result = [];
        foreach (var o in offers)
        {
            var p = await FindAsync(o.Street, o.Zip, ct);
            result.Add(p is { } x ? o with { Lat = x.Lat, Lng = x.Lng, AtAddress = true } : o);
        }
        return result;
    }

    public async Task<(double Lat, double Lng)?> FindAsync(string street, string zip, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(street) || zip.Length != 4) return null;
        var key = $"{street.ToLowerInvariant()}|{zip}";
        if (_cache.TryGetValue(key, out var hit)) return hit;

        await _gate.WaitAsync(ct);
        try
        {
            if (_cache.TryGetValue(key, out hit)) return hit;
            var wait = _last.AddSeconds(1.1) - DateTime.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
            _last = DateTime.UtcNow;

            var url = $"search?street={Uri.EscapeDataString(street)}&postalcode={zip}&countrycodes=dk&format=jsonv2&limit=1";
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            var found = await factory.CreateClient(ClientName).GetFromJsonAsync<List<Place>>(url, timeout.Token);
            (double, double)? p = found is [var f, ..]
                && double.TryParse(f.Lat, CultureInfo.InvariantCulture, out var lat)
                && double.TryParse(f.Lon, CultureInfo.InvariantCulture, out var lng)
                ? (lat, lng) : null;
            _cache[key] = p; // a miss is cached too, so an unknown address is not asked for again
            return p;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException && !ct.IsCancellationRequested)
        {
            log.LogWarning(ex, "Geocoding {Street}, {Zip} failed", street, zip);
            return null; // not cached: try again on the next refresh
        }
        finally
        {
            _gate.Release();
        }
    }

    private sealed record Place(string? Lat, string? Lon);
}
