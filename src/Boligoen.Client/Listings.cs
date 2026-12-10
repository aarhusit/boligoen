using System.Text.RegularExpressions;

namespace Boligoen.Client;

/// <summary>One free tenancy, flattened for a map/list UI.</summary>
public sealed record Listing(
    string Id, // {CompanyNo}_{DepartmentNo}_{TenancyNo}
    string ButtonKey,
    string DepartmentKey,
    string Department,
    int CompanyNo,
    string Company,
    int DepartmentNo,
    int TenancyNo,
    double? Lat,
    double? Lng,
    string Address,
    string Zip,
    string City,
    string Type,
    IReadOnlyList<string> Kinds, // "ledig" | "tidsbegr"
    int Rooms,
    int Sqm,
    decimal Rent,
    decimal RentNet,
    decimal Deposit,
    string? MoveIn,
    string? LimitedUntil,
    bool Elevator,
    string? Pets,
    string? Url,
    string? Image,
    IReadOnlyList<string> FloorPlans,
    QueuePosition? Queue);

/// <summary>
/// The member's number in the queue for a listing. Exact = the waiting list has this very tenancy;
/// otherwise it is the nearest-sized tenancy of the same rooms and lease type in the same department.
/// </summary>
public sealed record QueuePosition(int Number, bool Exact);

/// <summary>One line of the member's waiting list, flattened for the UI.</summary>
public sealed record WaitlistItem(string Key, string DepartmentKey, string Department, string Zip, string City, string Type, int Rooms, double Sqm, decimal Rent, int Number);

/// <summary>A department flagged "kort ventetid" (no individual tenancies are listed for those).</summary>
public sealed record ShortWaitDepartment(string DepartmentKey, string Department, int CompanyNo, string Company, int DepartmentNo, double? Lat, double? Lng, string Zip, string City, string? Url, string? Image);

public sealed record ListingSnapshot(DateTimeOffset Updated, int DepartmentsSearched, IReadOnlyList<Listing> Listings, IReadOnlyList<ShortWaitDepartment> ShortWait, IReadOnlyList<WaitlistItem> Waitlist, IReadOnlyList<OfferItem> Offers);

/// <summary>A housing offer, flattened for the UI. Dates are yyyy-MM-dd, AnswerBy is local time as given by the site.</summary>
public sealed record OfferItem(
    string Key, string DepartmentKey, string Department, string? Company, string Address, string Zip, string City,
    int Rooms, int Sqm, decimal RentNet, decimal RentTotal, decimal Deposit,
    string? AvailableFrom, string? OfferDate, DateTime? AnswerBy, int State,
    string? FloorPlan, string? Image, double? Lat, double? Lng,
    string Street, // street + house number without floor/door, e.g. "Asser Rigs Vej 12"; what gets geocoded
    bool AtAddress = false, // true when Lat/Lng is the address itself, false when it is the department's map point
    string? Answer = null,
    string? OfferPdf = null,
    int? Priority = null, // the member's place on the waiting list for this offer
    decimal? RentNotified = null) // "Varslet husleje ekskl. forbrug": a coming rent change, when it differs from RentNet
{
    /// <summary>The member said no: shown under "Tidligere tilbud" instead of the current offers.</summary>
    public bool Declined => string.Equals(Answer?.Trim(), "Nej", StringComparison.OrdinalIgnoreCase);

    /// <summary>The member said yes: shown under "Accepterede tilbud".</summary>
    public bool Accepted => string.Equals(Answer?.Trim(), "Ja", StringComparison.OrdinalIgnoreCase);
}

public static partial class Listings
{
    public static ListingSnapshot Build(IReadOnlyList<Department> departments, DateTimeOffset updated, IReadOnlyList<WaitlistDepartment>? waitlist = null, IReadOnlyList<Offer>? offers = null)
    {
        var byKey = departments.DistinctBy(d => d.Key).ToDictionary(d => d.Key);
        var offerItems = (offers ?? [])
            .Select(o => ToOffer(o, byKey.GetValueOrDefault($"{o.CompanyNo}_{o.DepartmentNo}")))
            .OrderBy(o => o.AvailableFrom ?? "9999-12-31") // yyyy-MM-dd sorts as a date; unknown last
            .ThenBy(o => o.RentTotal)
            .ToList();

        var wishes = (waitlist ?? [])
            .SelectMany(d => d.WaitlistRenderGroups ?? [])
            .SelectMany(g => g.DepartmentWaitList ?? [])
            .DistinctBy(w => w.Key)
            .ToList();

        var listings = Availability.FindAvailable(departments, includeShortWaittime: false)
            .SelectMany(g => g.Tenancies.Select(t => ToListing(g, t, FindQueue(t, wishes))))
            .ToList();

        var waitItems = wishes
            .OrderBy(w => w.DepartmentName).ThenBy(w => w.Rooms).ThenBy(w => w.Sqm)
            .Select(w =>
            {
                var (zip, city) = SplitZip(w.ZipCity);
                return new WaitlistItem(w.Key, $"{w.CompanyNo}_{w.DepartmentNo}", Clean(w.DepartmentName), zip, city,
                    Clean(w.LejlTypeNavn), w.Rooms, w.Sqm, w.RentGross, w.PrioNo);
            })
            .ToList();

        var shortWait = departments.Where(d => d.ShortWaittime)
            .Select(d =>
            {
                var (zip, city) = SplitZip(d.ZipCity);
                return new ShortWaitDepartment(d.Key, d.Name, d.CompanyNo, Companies.Name(d.CompanyNo), d.DepartmentNo, d.MapData?.Lat, d.MapData?.Lng, zip, city, SafeUrl(d.WebAddress), ImageUrl(d));
            })
            .ToList();

        return new(updated, departments.Count, listings, shortWait, waitItems, offerItems);
    }

    private static OfferItem ToOffer(Offer o, Department? d)
    {
        var t = o.Tenancy;
        var (zip, city) = SplitZip(t?.ZipCity ?? d?.ZipCity);
        // Monthly total = the first block of rent lines (rent + heating + water + ...).
        var lines = (t?.Rents ?? []).Where(r => r.Field is >= 1 and <= 10).ToList();
        var total = lines.Count > 0 ? lines.Sum(r => r.Value) : t?.RentNet ?? 0;
        static string? Day(DateTime? x) => x?.ToString("yyyy-MM-dd");

        return new(
            $"{o.CompanyNo}_{o.DepartmentNo}_{o.TenancyNo}", $"{o.CompanyNo}_{o.DepartmentNo}",
            Clean(o.DepartmentName ?? d?.Name), NullIfEmpty(Clean(o.CompanyName)),
            Clean($"{o.Address} {o.Location}"), zip, city,
            t?.Rooms ?? 0, t?.BbrSqm ?? 0, t?.RentNet ?? 0, total, t?.Deposit ?? 0,
            Day(o.DateAvailable), Day(o.OfferDate), o.AnswerDate, o.OfferState,
            SiteUrl(o.TenancyFloorPlan), d is null ? null : ImageUrl(d), d?.MapData?.Lat, d?.MapData?.Lng,
            StreetAddress($"{o.Address} {o.Location}"), Answer: NullIfEmpty(Clean(o.Answer)), OfferPdf: SiteUrl(o.OfferPdfLink), Priority: Number(o.Priority), RentNotified: Notified(t));
    }

    /// <summary>"Asser Rigs Vej 12, 3. 3" / "Carl Blochs Vej 35 st. tv" -> "Asser Rigs Vej 12" / "Carl Blochs Vej 35".</summary>
    public static string StreetAddress(string? address)
    {
        var s = Clean(address).Split(',')[0].Trim();
        var m = HouseNumber().Match(s);
        return m.Success ? m.Groups[1].Value : s;
    }

    internal static QueuePosition? FindQueue(Tenancy t, IReadOnlyList<WaitlistEntry> wishes)
    {
        if (wishes.FirstOrDefault(w => w.Key == t.Key) is { } exact)
            return new(exact.PrioNo, true);

        var similar = wishes
            .Where(w => w.CompanyNo == t.CompanyNo && w.DepartmentNo == t.DepartmentNo && w.Rooms == t.Rooms && w.LMType == t.TenancyType)
            .MinBy(w => Math.Abs(w.Sqm - t.BbrSqm));
        return similar is null ? null : new(similar.PrioNo, false);
    }

    private static Listing ToListing(AvailableGroup g, Tenancy t, QueuePosition? queue)
    {
        var d = g.Department;
        var (zip, city) = SplitZip(d.ZipCity);
        List<string> kinds = [];
        if (g.Kinds.Contains(AvailabilityKind.Available)) kinds.Add("ledig");
        if (g.Kinds.Contains(AvailabilityKind.TimeLimited)) kinds.Add("tidsbegr");

        return new(
            t.Key, g.ButtonKey, d.Key, d.Name, d.CompanyNo, Companies.Name(d.CompanyNo), d.DepartmentNo, t.TenancyNo,
            d.MapData?.Lat, d.MapData?.Lng,
            Clean(t.Address), zip, city, g.ApartmentTypeText, kinds,
            t.Rooms, t.BbrSqm, t.RentGross, t.RentNet, t.Deposit,
            NullIfEmpty(t.RelocationDateAsString), NullIfEmpty(t.LimitedTimeEndDateAsString),
            t.Elevator,
            NullIfEmpty(Clean(d.DepartmentTexts?.FirstOrDefault(x => x.Headline == "Husdyr")?.Text)),
            SafeUrl(d.WebAddress),
            ImageUrl(d),
            [.. (t.FloorPlans ?? []).Select(f => MediaUrl(f.Link)).OfType<string>().Distinct()],
            queue);
    }

    /// <summary>Absolute boligoen.dk URL for a site-relative /Media/ path; anything else is dropped.</summary>
    /// <summary>boligoen.dk's own offer page shows Tenancy.Rents[10] (by position) as the notified rent when it is &gt; 0 and differs from RentNet.</summary>
    public static decimal? Notified(OfferTenancy? t) =>
        t?.Rents is { Count: > 10 } r && r[10].Value > 0 && r[10].Value != t.RentNet ? r[10].Value : null;

    /// <summary>A positive whole number from a JSON number or numeric string; anything else is null.</summary>
    internal static int? Number(System.Text.Json.JsonElement? e) => e switch
    {
        { ValueKind: System.Text.Json.JsonValueKind.Number } n when n.TryGetInt32(out var i) && i > 0 => i,
        { ValueKind: System.Text.Json.JsonValueKind.String } s when int.TryParse(s.GetString(), out var i) && i > 0 => i,
        _ => null,
    };

    /// <summary>A link on boligoen.dk, made absolute: site-relative "/..." or an absolute https://boligoen.dk/ URL; anything else is dropped.</summary>
    public static string? SiteUrl(string? link)
    {
        link = link?.Trim();
        if (string.IsNullOrEmpty(link)) return null;
        if (link.StartsWith('/') && !link.StartsWith("//")) return new Uri(BoligoenClient.BaseAddress, link).AbsoluteUri;
        return Uri.TryCreate(link, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps
            && (u.Host == BoligoenClient.BaseAddress.Host || u.Host.EndsWith("." + BoligoenClient.BaseAddress.Host)) ? u.AbsoluteUri : null;
    }

    internal static string? MediaUrl(string? link) =>
        link?.StartsWith("/Media/", StringComparison.OrdinalIgnoreCase) == true
            ? new Uri(BoligoenClient.BaseAddress, link).AbsoluteUri
            : null;

    /// <summary>
    /// First department photo, resized by the site's own imagegen.ashx (same URL the site uses, 800 px wide).
    /// </summary>
    internal static string? ImageUrl(Department d)
    {
        var link = d.DepartmentImages?
            .Where(i => i.Link?.StartsWith("/Media/", StringComparison.OrdinalIgnoreCase) == true)
            .OrderBy(i => i.FileIndex ?? int.MaxValue)
            .Select(i => i.Link)
            .FirstOrDefault();
        return link is null
            ? null
            : $"{BoligoenClient.BaseAddress}imagegen.ashx?image={Uri.EscapeDataString(link)}&width=800&constrain=false&pad=true";
    }

    /// <summary>"5230 M" / "5000  Odense C" -> ("5230", "M") / ("5000", "Odense C").</summary>
    internal static (string Zip, string City) SplitZip(string? zipCity)
    {
        var m = ZipRegex().Match(zipCity ?? "");
        return m.Success ? (m.Groups[1].Value, Clean(m.Groups[2].Value)) : ("", Clean(zipCity));
    }

    private static string Clean(string? s) =>
        Spaces().Replace(Tags().Replace(s ?? "", " ").Replace("&nbsp;", " "), " ").Trim();

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    private static string? SafeUrl(string? s) =>
        Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps ? u.ToString() : null;

    [GeneratedRegex(@"(\d{4})\s*(.*)")] private static partial Regex ZipRegex();
    [GeneratedRegex(@"^(.*?\p{L}.*?\s\d+(?:\s?[A-Za-zÆØÅæøå](?![\p{L}.]))?)(?![\d])")] private static partial Regex HouseNumber();
    [GeneratedRegex("<[^>]+>")] private static partial Regex Tags();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
}
