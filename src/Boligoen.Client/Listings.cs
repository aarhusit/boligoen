using System.Text.RegularExpressions;

namespace Boligoen.Client;

/// <summary>One free tenancy, flattened for a map/list UI.</summary>
public sealed record Listing(
    string Id,
    string ButtonKey,
    string DepartmentKey,
    string Department,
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
    string? Url);

/// <summary>A department flagged "kort ventetid" (no individual tenancies are listed for those).</summary>
public sealed record ShortWaitDepartment(string DepartmentKey, string Department, double? Lat, double? Lng, string Zip, string City, string? Url);

public sealed record ListingSnapshot(DateTimeOffset Updated, int DepartmentsSearched, IReadOnlyList<Listing> Listings, IReadOnlyList<ShortWaitDepartment> ShortWait);

public static partial class Listings
{
    public static ListingSnapshot Build(IReadOnlyList<Department> departments, DateTimeOffset updated)
    {
        var listings = Availability.FindAvailable(departments, includeShortWaittime: false)
            .SelectMany(g => g.Tenancies.Select(t => ToListing(g, t)))
            .ToList();

        var shortWait = departments.Where(d => d.ShortWaittime)
            .Select(d =>
            {
                var (zip, city) = SplitZip(d.ZipCity);
                return new ShortWaitDepartment(d.Key, d.Name, d.MapData?.Lat, d.MapData?.Lng, zip, city, SafeUrl(d.WebAddress));
            })
            .ToList();

        return new(updated, departments.Count, listings, shortWait);
    }

    private static Listing ToListing(AvailableGroup g, Tenancy t)
    {
        var d = g.Department;
        var (zip, city) = SplitZip(d.ZipCity);
        List<string> kinds = [];
        if (g.Kinds.Contains(AvailabilityKind.Available)) kinds.Add("ledig");
        if (g.Kinds.Contains(AvailabilityKind.TimeLimited)) kinds.Add("tidsbegr");

        return new(
            t.Key, g.ButtonKey, d.Key, d.Name, d.MapData?.Lat, d.MapData?.Lng,
            Clean(t.Address), zip, city, g.ApartmentTypeText, kinds,
            t.Rooms, t.BbrSqm, t.RentGross, t.RentNet, t.Deposit,
            NullIfEmpty(t.RelocationDateAsString), NullIfEmpty(t.LimitedTimeEndDateAsString),
            t.Elevator,
            NullIfEmpty(Clean(d.DepartmentTexts?.FirstOrDefault(x => x.Headline == "Husdyr")?.Text)),
            SafeUrl(d.WebAddress));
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
    [GeneratedRegex("<[^>]+>")] private static partial Regex Tags();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
}
