using System.Text.Json;
using Boligoen.Client;

namespace Boligoen.Client.Tests;

public class ListingsTests
{
    private const string Sample = """
    [
      { "CompanyNo": 167, "DepartmentNo": 311, "Key": "167_311", "Name": "Solbakken", "ZipCity": "5000  Odense C", "WebAddress": "https://civica.dk/solbakken/",
        "MapData": { "X": 55.41, "Y": 10.42 },
        "DepartmentImages": [ { "Link": "/Media/BoligExtra/DepartmentImages/167/311/2/B.JPG", "FileIndex": 2 }, { "Link": "/Media/BoligExtra/DepartmentImages/167/311/1/Solbakken 1.JPG", "FileIndex": 1 } ],
        "DepartmentTexts": [ { "Headline": "Husdyr", "Text": "Ingen husdyr.<br />Dog 1 hund i rækkehusene." } ],
        "TenancyRenderGroups": [
          { "ApartmentType": 2, "ApartmentTypeText": "Lejligheder", "HasAvaliable": true, "HasAvaliableTimeLimited": false,
            "Tenancies": [
              { "TenancyNo": 252, "Key": "167_311_252", "Address": "Asser Rigs Vej 12,  3. 3", "Rooms": 1, "BbrSqm": 45, "RentGross": 3170, "RentNet": 2620, "Deposit": 6300, "Available": true, "Elevator": true, "RelocationDateAsString": "01-12-2026", "LimitedTimeEndDateAsString": "",
                "FloorPlans": [ { "Link": "/Media/BoligExtra/Floorplans/167/311/252/01 311.pdf" }, { "Link": "https://evil.example/x.pdf" } ] },
              { "TenancyNo": 99, "Key": "167_311_99", "Available": false }
            ] } ] },
      { "CompanyNo": 1, "DepartmentNo": 2, "Key": "1_2", "Name": "Kort", "ZipCity": "5230 M", "ShortWaittime": true, "WebAddress": "javascript:alert(1)", "TenancyRenderGroups": [] }
    ]
    """;

    [Fact]
    public void Flattens_free_tenancies_with_location_and_clean_text()
    {
        var deps = JsonSerializer.Deserialize<List<Department>>(Sample, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var snap = Listings.Build(deps, DateTimeOffset.UnixEpoch);

        var l = Assert.Single(snap.Listings);
        Assert.Equal(("167_311_252", "2_167_311", 55.41, 10.42), (l.Id, l.ButtonKey, l.Lat!.Value, l.Lng!.Value));
        Assert.Equal(("5000", "Odense C", "Asser Rigs Vej 12, 3. 3"), (l.Zip, l.City, l.Address));
        Assert.Equal(["ledig"], l.Kinds);
        Assert.Equal((167, "Civica", 311, 252), (l.CompanyNo, l.Company, l.DepartmentNo, l.TenancyNo));
        Assert.Null(l.LimitedUntil);
        Assert.True(l.Elevator);
        Assert.Equal(["https://boligoen.dk/Media/BoligExtra/Floorplans/167/311/252/01%20311.pdf"], l.FloorPlans);
        Assert.Equal("Ingen husdyr. Dog 1 hund i rækkehusene.", l.Pets);
        Assert.Equal("https://boligoen.dk/imagegen.ashx?image=%2FMedia%2FBoligExtra%2FDepartmentImages%2F167%2F311%2F1%2FSolbakken%201.JPG&width=800&constrain=false&pad=true", l.Image);

        var s = Assert.Single(snap.ShortWait);
        Assert.Equal(("5230", "M"), (s.Zip, s.City));
        Assert.Null(s.Url); // non-https links are dropped
        Assert.Null(s.Image);
    }
}
