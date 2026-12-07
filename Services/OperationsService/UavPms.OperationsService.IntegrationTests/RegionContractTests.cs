using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

/// <summary>
/// Màn quản trị khu vực đọc `code`, `name`, `isActive`, `createdAt`, `updatedAt` (camelCase) từ /api/v1/regions;
/// chạy qua pipeline ASP.NET Core thật với JWT thật.
/// </summary>
public class RegionContractTests : IDisposable
{
    private const string Url = "/api/v1/regions";
    private readonly Be101World _world = new();

    public void Dispose() => _world.Dispose();

    private static JsonElement Data(JsonElement body) => body.GetProperty("data");

    private static JsonElement? FindItem(JsonElement listBody, Guid id) =>
        Data(listBody).GetProperty("items").EnumerateArray()
            .Cast<JsonElement?>()
            .FirstOrDefault(item => item!.Value.GetProperty("id").GetGuid() == id);

    [Fact]
    public async Task ExistingRegion_ListAndDetailReturnItsCode()
    {
        var seed = await _world.SeedRegionAsync();
        var adminId = await _world.SeedUserAsync(new[] { UserRoles.SystemAdmin });
        var admin = _world.Client(adminId, UserRoles.SystemAdmin);

        var list = await Be101World.ReadJsonAsync(await admin.GetAsync($"{Url}?page=1&pageSize=100&includeInactive=true"));
        var item = FindItem(list, seed.RegionId);
        item.Should().NotBeNull();
        item!.Value.GetProperty("code").GetString().Should().StartWith("R-");
        item.Value.GetProperty("name").GetString().Should().StartWith("Region ");
        item.Value.GetProperty("regionName").GetString().Should().StartWith("Region ");
        item.Value.GetProperty("isActive").GetBoolean().Should().BeTrue();
        item.Value.TryGetProperty("description", out _).Should().BeTrue();
        item.Value.TryGetProperty("createdAt", out _).Should().BeTrue();
        item.Value.TryGetProperty("updatedAt", out _).Should().BeTrue();

        var detail = Data(await Be101World.ReadJsonAsync(await admin.GetAsync($"{Url}/{seed.RegionId}")));
        detail.GetProperty("code").GetString().Should().Be(item.Value.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Admin_CreateAndUpdate_SaveNormalizedCode_AndRejectDuplicates()
    {
        var adminId = await _world.SeedUserAsync(new[] { UserRoles.SystemAdmin });
        var admin = _world.Client(adminId, UserRoles.SystemAdmin);

        // FE gửi cả name lẫn regionName; mã được trim + in hoa.
        var created = await Be101World.PostJsonAsync(admin, Url, new
        {
            code = " hcm-test-p9 ", name = "Phường 9 (test)", regionName = "Phường 9 (test)", type = RegionTypes.Province
        });
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var region = Data(await Be101World.ReadJsonAsync(created));
        var id = region.GetProperty("id").GetGuid();
        region.GetProperty("code").GetString().Should().Be("HCM-TEST-P9");
        region.GetProperty("name").GetString().Should().Be("Phường 9 (test)");
        region.GetProperty("type").GetString().Should().Be(RegionTypes.Province);

        var duplicate = await Be101World.PostJsonAsync(admin, Url, new { code = "HCM-TEST-P9", name = "Khác", type = RegionTypes.Province });
        duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var updated = await admin.PutAsJsonAsync($"{Url}/{id}", new { code = "hcm-test-p9b", name = "Phường 9", type = RegionTypes.Province }, Be101World.Json);
        updated.StatusCode.Should().Be(HttpStatusCode.OK);
        var updatedBody = Data(await Be101World.ReadJsonAsync(updated));
        updatedBody.GetProperty("code").GetString().Should().Be("HCM-TEST-P9B");
        updatedBody.GetProperty("name").GetString().Should().Be("Phường 9");
    }

    [Fact]
    public async Task MissingCode_Returns400()
    {
        var adminId = await _world.SeedUserAsync(new[] { UserRoles.SystemAdmin });
        var admin = _world.Client(adminId, UserRoles.SystemAdmin);

        var response = await Be101World.PostJsonAsync(admin, Url, new { name = "Không mã" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
