using System.Text.Json;
using Boligoen.Client;

namespace Boligoen.Client.Tests;

public class AvailabilityTests
{
    // Trimmed shape of a real DoSearch response.
    private const string Sample = """
    [
      { "CompanyNo": 167, "DepartmentNo": 311, "Key": "167_311", "Name": "Solbakken", "ZipCity": "5000 Odense C", "ShortWaittime": false,
        "TenancyRenderGroups": [
          { "ApartmentType": 2, "ApartmentTypeText": "Lejligheder", "HasAvaliable": true, "HasAvaliableTimeLimited": true,
            "Tenancies": [
              { "CompanyNo": 167, "DepartmentNo": 311, "TenancyNo": 252, "Key": "167_311_252", "Rooms": 1, "BbrSqm": 45, "RentGross": 3170, "RentNet": 2620, "Available": true, "LimitedTimeEndDateAsString": "" },
              { "CompanyNo": 167, "DepartmentNo": 311, "TenancyNo": 46, "Key": "167_311_46", "Rooms": 2, "BbrSqm": 60, "RentGross": 4222, "RentNet": 3074, "Available": false, "LimitedTimeEndDateAsString": "01-06-2024" },
              { "CompanyNo": 167, "DepartmentNo": 311, "TenancyNo": 99, "Key": "167_311_99", "Rooms": 3, "BbrSqm": 80, "RentGross": 6000, "RentNet": 5000, "Available": false }
            ] },
          { "ApartmentType": 3, "ApartmentTypeText": "Hus/Rækkehus", "HasAvaliable": false, "HasAvaliableTimeLimited": false, "Tenancies": [] }
        ] },
      { "CompanyNo": 1, "DepartmentNo": 2, "Key": "1_2", "Name": "Kort", "ShortWaittime": true,
        "TenancyRenderGroups": [ { "ApartmentType": 1, "ApartmentTypeText": "Studieboliger", "HasAvaliable": false, "HasAvaliableTimeLimited": false, "Tenancies": [] } ] },
      { "CompanyNo": 1, "DepartmentNo": 3, "Key": "1_3", "Name": "Ingen grupper", "ShortWaittime": false, "TenancyRenderGroups": null }
    ]
    """;

    private static List<Department> Departments() =>
        JsonSerializer.Deserialize<List<Department>>(Sample, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

    [Fact]
    public void Finds_groups_with_free_button_and_only_free_tenancies()
    {
        var groups = Availability.FindAvailable(Departments(), includeShortWaittime: false);

        var g = Assert.Single(groups);
        Assert.Equal("2_167_311", g.ButtonKey);
        Assert.Equal([AvailabilityKind.Available, AvailabilityKind.TimeLimited], g.Kinds.Order());
        Assert.Equal([252, 46], g.Tenancies.Select(t => t.TenancyNo));
    }

    [Fact]
    public void Includes_short_waittime_departments_when_asked()
    {
        var groups = Availability.FindAvailable(Departments());

        Assert.Equal(2, groups.Count);
        Assert.Contains(groups, g => g.ButtonKey == "1_1_2" && g.Kinds.Contains(AvailabilityKind.ShortWaittime));
    }
}
