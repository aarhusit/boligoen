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
