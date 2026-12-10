using System.Text.Json;
using Boligoen.Client;

namespace Boligoen.Client.Tests;

public class QueueTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string Departments = """
    [ { "CompanyNo": 167, "DepartmentNo": 14, "Key": "167_14", "Name": "Egeparken", "ZipCity": "5240 Odense NØ",
        "TenancyRenderGroups": [ { "ApartmentType": 2, "ApartmentTypeText": "Lejligheder", "HasAvaliable": true, "HasAvaliableTimeLimited": false,
          "Tenancies": [
            { "CompanyNo": 167, "DepartmentNo": 14, "TenancyNo": 4002, "Key": "167_14_4002", "Rooms": 1, "TenancyType": 1, "BbrSqm": 33, "Available": true },
            { "CompanyNo": 167, "DepartmentNo": 14, "TenancyNo": 4065, "Key": "167_14_4065", "Rooms": 1, "TenancyType": 1, "BbrSqm": 34, "Available": true },
            { "CompanyNo": 167, "DepartmentNo": 14, "TenancyNo": 4322, "Key": "167_14_4322", "Rooms": 4, "TenancyType": 1, "BbrSqm": 111, "Available": true }
          ] } ] } ]
    """;

    private const string Waitlist = """
    [ { "CompanyNo": 167, "DepartmentNo": 14, "DepartmentName": "Egeparken",
        "WaitlistRenderGroups": [ { "ApartmentTypeText": "Lejligheder", "DepartmentWaitList": [
          { "CompanyNo": 167, "DepartmentNo": 14, "TenancyNo": 4002, "Key": "167_14_4002", "Rooms": 1, "Sqm": 33, "LMType": 1, "LejlTypeNavn": "Lejlighed", "RentGross": 3012, "PrioNo": 7, "DepartmentName": "Egeparken", "ZipCity": "5240 Odense NØ" },
          { "CompanyNo": 167, "DepartmentNo": 14, "TenancyNo": 4373, "Key": "167_14_4373", "Rooms": 1, "Sqm": 56, "LMType": 1, "LejlTypeNavn": "Lejlighed", "RentGross": 4000, "PrioNo": 30, "DepartmentName": "Egeparken", "ZipCity": "5240 Odense NØ" }
        ] } ] } ]
    """;

    [Fact]
    public void Exact_key_wins_then_nearest_size_with_same_rooms_and_lease_type()
    {
        var snap = Listings.Build(
            JsonSerializer.Deserialize<List<Department>>(Departments, Web)!,
            DateTimeOffset.UnixEpoch,
            JsonSerializer.Deserialize<List<WaitlistDepartment>>(Waitlist, Web)!);

        var q = snap.Listings.ToDictionary(l => l.Id, l => l.Queue);
        Assert.Equal(new QueuePosition(7, true), q["167_14_4002"]);
        Assert.Equal(new QueuePosition(7, false), q["167_14_4065"]); // 34 m² is nearer 33 than 56
        Assert.Null(q["167_14_4322"]);                                 // not signed up for 4 rooms
        Assert.Equal(2, snap.Waitlist.Count);
        Assert.Equal(("167_14", "5240", "Odense NØ", 7), (snap.Waitlist[0].DepartmentKey, snap.Waitlist[0].Zip, snap.Waitlist[0].City, snap.Waitlist[0].Number));
    }
}

public class OfferTests
{
    [Fact]
    public void Offer_gets_monthly_total_floor_plan_and_department_location()
    {
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var deps = JsonSerializer.Deserialize<List<Department>>("""
            [ { "CompanyNo": 167, "DepartmentNo": 320, "Key": "167_320", "Name": "Ejerslykke afd. 320", "ZipCity": "5230 Odense M", "MapData": { "X": 55.37, "Y": 10.43 } } ]
            """, web)!;
        var offers = JsonSerializer.Deserialize<List<Offer>>("""
            [ { "CompanyNo": 167, "DepartmentNo": 320, "TenancyNo": 264, "DateAvailable": "2027-02-01T00:00:00", "OfferDate": "2026-12-03T00:00:00",
                "AnswerDate": "2026-12-10T23:59:00", "DepartmentName": "Ejerslykke afd. 320", "CompanyName": "CIVICA", "Address": "Carl Blochs Vej", "Location": "35, 2. mf.",
                "TenancyFloorPlan": "/Media/BoligExtra/Floorplans/167/320/264/01-320-32005.pdf", "OfferState": 1,
                "Tenancy": { "Rooms": 1, "BbrSqm": 44, "Deposit": 2368, "RentNet": 2216, "ZipCity": "5230 Odense M",
                  "Rents": [ { "Field": 1, "Value": 2216 }, { "Field": 4, "Value": 400 }, { "Field": 5, "Value": 200 }, { "Field": 11, "Value": 2368 } ] } } ]
            """, web)!;

        var o = Assert.Single(Listings.Build(deps, DateTimeOffset.UnixEpoch, null, offers).Offers);
        Assert.Equal(("167_320_264", "Carl Blochs Vej 35, 2. mf.", "5230", "Odense M"), (o.Key, o.Address, o.Zip, o.City));
        Assert.Equal((2216m, 2816m, 2368m), (o.RentNet, o.RentTotal, o.Deposit));
        Assert.Equal(("2027-02-01", "2026-12-03", new DateTime(2026, 12, 10, 23, 59, 0)), (o.AvailableFrom, o.OfferDate, o.AnswerBy!.Value));
        Assert.Equal("https://boligoen.dk/Media/BoligExtra/Floorplans/167/320/264/01-320-32005.pdf", o.FloorPlan);
        Assert.Equal((55.37, 10.43), (o.Lat!.Value, o.Lng!.Value));
        Assert.Equal("Carl Blochs Vej 35", o.Street);
        Assert.False(o.AtAddress);
    }

    [Theory]
    [InlineData("Asser Rigs Vej 12, 3. 3", "Asser Rigs Vej 12")]
    [InlineData("Carl Blochs Vej 35, 2. mf.", "Carl Blochs Vej 35")]
    [InlineData("Carl Blochs Vej 35 st. tv", "Carl Blochs Vej 35")]
    [InlineData("Vestergade 12A, 1. th", "Vestergade 12A")]
    [InlineData("Vestergade 12 B, 1. th", "Vestergade 12 B")]
    [InlineData("H.C. Andersens Vej 7 1. 2", "H.C. Andersens Vej 7")]
    [InlineData("Sdr. Boulevard 105", "Sdr. Boulevard 105")]
    public void Street_address_drops_floor_and_door(string address, string street) =>
        Assert.Equal(street, Listings.StreetAddress(address));
}

public class OfferOrderTests
{
    [Fact]
    public void Offers_are_sorted_by_available_from_then_rent_unknown_date_last()
    {
        var offers = JsonSerializer.Deserialize<List<Offer>>("""
            [ { "CompanyNo": 1, "DepartmentNo": 1, "TenancyNo": 1, "DateAvailable": "2027-03-01T00:00:00", "Tenancy": { "RentNet": 5000 } },
              { "CompanyNo": 1, "DepartmentNo": 1, "TenancyNo": 2, "Tenancy": { "RentNet": 3000 } },
              { "CompanyNo": 1, "DepartmentNo": 1, "TenancyNo": 3, "DateAvailable": "2027-01-15T00:00:00", "Tenancy": { "RentNet": 6000 } },
              { "CompanyNo": 1, "DepartmentNo": 1, "TenancyNo": 4, "DateAvailable": "2027-01-15T00:00:00", "Tenancy": { "RentNet": 4000 } } ]
            """, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        var keys = Listings.Build([], DateTimeOffset.UnixEpoch, null, offers).Offers.Select(o => o.Key);
        Assert.Equal(["1_1_4", "1_1_3", "1_1_1", "1_1_2"], keys);
    }
}

public class OfferAnswerTests
{
    [Fact]
    public void Declined_offers_are_kept_and_marked_for_tidligere_tilbud()
    {
        var offers = JsonSerializer.Deserialize<List<Offer>>("""
            [ { "CompanyNo": 1, "DepartmentNo": 1, "TenancyNo": 1, "Answer": "Nej" },
              { "CompanyNo": 1, "DepartmentNo": 1, "TenancyNo": 2, "Answer": "" },
              { "CompanyNo": 1, "DepartmentNo": 1, "TenancyNo": 3 },
              { "CompanyNo": 1, "DepartmentNo": 1, "TenancyNo": 4, "Answer": "Ja" } ]
            """, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        var items = Listings.Build([], DateTimeOffset.UnixEpoch, null, offers).Offers.ToDictionary(o => o.Key);
        Assert.Equal(4, items.Count);
        Assert.True(items["1_1_4"].Accepted);
        Assert.False(items["1_1_4"].Declined);
        Assert.False(items["1_1_1"].Accepted);
        Assert.True(items["1_1_1"].Declined);
        Assert.Equal("Nej", items["1_1_1"].Answer);
        Assert.False(items["1_1_2"].Declined);
        Assert.Null(items["1_1_2"].Answer);
        Assert.False(items["1_1_3"].Declined);
    }

    [Fact]
    public void Offer_pdf_and_floor_plan_links_point_to_boligoen_only()
    {
        var offers = JsonSerializer.Deserialize<List<Offer>>("""
            [ { "CompanyNo": 1, "DepartmentNo": 1, "TenancyNo": 1, "OfferPdfLink": "/umbraco/api/offers/getofferpdf?id=42", "TenancyFloorPlan": "/Media/x.pdf" },
              { "CompanyNo": 1, "DepartmentNo": 1, "TenancyNo": 2, "OfferPdfLink": "https://evil.example/x.pdf", "TenancyFloorPlan": "javascript:alert(1)" } ]
            """, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        var items = Listings.Build([], DateTimeOffset.UnixEpoch, null, offers).Offers.ToDictionary(o => o.Key);
        Assert.Equal("https://boligoen.dk/umbraco/api/offers/getofferpdf?id=42", items["1_1_1"].OfferPdf);
        Assert.Equal("https://boligoen.dk/Media/x.pdf", items["1_1_1"].FloorPlan);
        Assert.Null(items["1_1_2"].OfferPdf);
        Assert.Null(items["1_1_2"].FloorPlan);
    }

    [Fact]
    public void Priority_is_read_as_number_or_numeric_string_and_ignored_otherwise()
    {
        var offers = JsonSerializer.Deserialize<List<Offer>>("""
            [ { "CompanyNo": 1, "DepartmentNo": 1, "TenancyNo": 1, "Priority": 7 },
              { "CompanyNo": 1, "DepartmentNo": 1, "TenancyNo": 2, "Priority": "12" },
              { "CompanyNo": 1, "DepartmentNo": 1, "TenancyNo": 3, "Priority": "ukendt" },
              { "CompanyNo": 1, "DepartmentNo": 1, "TenancyNo": 4, "Priority": null } ]
            """, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        var items = Listings.Build([], DateTimeOffset.UnixEpoch, null, offers).Offers.ToDictionary(o => o.Key, o => o.Priority);
        Assert.Equal(7, items["1_1_1"]);
        Assert.Equal(12, items["1_1_2"]);
        Assert.Null(items["1_1_3"]);
        Assert.Null(items["1_1_4"]);
    }
}

public class OfferPdfAnalyzerTests
{
    [Fact]
    public void Answer_is_parsed_and_days_run_from_move_in_to_latest_move_out()
    {
        var r = OfferPdfAnalyzer.Parse("""
            {"time_limited":true,"move_in":"2027-01-01","end_date":"2027-03-15","latest_move_out":"2027-03-01","quote":"Tidsbegrænset udlejning til d. 15-03-2027","summary":"Tidsbegrænset."}
            """);
        Assert.True(r.TimeLimited);
        Assert.Equal(59, r.Days);
        Assert.Null(OfferPdfAnalyzer.Parse("""{"time_limited":false,"move_in":"","end_date":"","latest_move_out":"","quote":"","summary":"Nej."}""").Days);
        Assert.Equal(73, (r with { LatestMoveOut = null }).Days);
    }
}

public class NotifiedRentTests
{
    private static OfferTenancy T(decimal net, decimal? tenth) => new(2, 60, 0, net, null,
        Enumerable.Range(1, 10).Select(i => new RentLine("x", i, 0m)).Concat(tenth is { } v ? [new RentLine("x", 11, v)] : []).ToList());

    [Fact]
    public void Notified_rent_is_the_eleventh_line_when_positive_and_different()
    {
        Assert.Equal(6100m, Listings.Notified(T(6000m, 6100m)));
        Assert.Null(Listings.Notified(T(6000m, 6000m)));
        Assert.Null(Listings.Notified(T(6000m, 0m)));
        Assert.Null(Listings.Notified(T(6000m, null)));
    }
}
