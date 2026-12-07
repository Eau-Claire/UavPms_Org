using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using UavPms.OperationsService.Application.Features.Towers.Commands;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Authorization;
using UavPms.OperationsService.Infrastructure.Persistence;
using NetTopologySuite.Geometries;
using UavPms.OperationsService.Infrastructure.Repositories;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

/// <summary>
/// POST /towers/import chạy với DbContext bật retry như production (EnableRetryOnFailure); trước đây handler mở
/// transaction thủ công nên mọi lần import đều 500. Số dòng nhập + bỏ qua phải khớp tổng số dòng dữ liệu.
/// </summary>
[Collection(PostgresCollection.Name)]
public class TowerImportTests
{
    private readonly PostgresFixture _pg;

    public TowerImportTests(PostgresFixture pg) => _pg = pg;

    [Fact]
    public async Task ValidRows_AreAllImported_WithRetryingStrategy()
    {
        if (!_pg.Available) return;
        var tag = Guid.NewGuid().ToString("N")[..8];
        var regionCode = await SeedRegionAsync(tag);

        // Q2b (BE-REQ-201): đổi PoleType -> TowerType
        var csv = new StringBuilder("RegionCode,TowerCode,Latitude,Longitude,TowerType,Address\n");
        for (var i = 1; i <= 5; i++)
            csv.AppendLine($"{regionCode},T-{tag}-{i},21.0{i},105.8{i},Steel,Addr {i}");

        var result = await ImportAsync(csv.ToString(), await AdminAsync(tag));

        result.ImportedCount.Should().Be(5);
        result.SkippedCount.Should().Be(0);
        await using var db = _pg.CreateContext();
        (await db.Towers.CountAsync(t => t.TowerCode.StartsWith($"T-{tag}-"))).Should().Be(5);
    }

    [Fact]
    public async Task InvalidRows_AreCountedAsSkipped()
    {
        if (!_pg.Available) return;
        var tag = Guid.NewGuid().ToString("N")[..8];
        var regionCode = await SeedRegionAsync(tag);

        var csv = $"""
            RegionCode,TowerCode,Latitude,Longitude
            {regionCode},T-{tag}-1,21.01,105.81
            {regionCode},T-{tag}-2,21.02,105.82
            {regionCode},T-{tag}-1,21.03,105.83
            NO-SUCH-REGION,T-{tag}-3,21.04,105.84
            {regionCode},,21.05,105.85
            {regionCode},T-{tag}-4,abc,105.86
            {regionCode},T-{tag}-5,91,105.87
            {regionCode},T-{tag}-6,21.08,181
            {regionCode},T-{tag}-7,21.09
            """;

        var result = await ImportAsync(csv, await AdminAsync(tag));

        result.ImportedCount.Should().Be(2);
        result.SkippedCount.Should().Be(7);
        await using var db = _pg.CreateContext();
        (await db.Towers.CountAsync(t => t.TowerCode.StartsWith($"T-{tag}-"))).Should().Be(2);
    }

    [Fact]
    public async Task CodeAlreadyUsedOutsideManagerRegion_IsSkipped_NotA500()
    {
        if (!_pg.Available) return;
        var tag = Guid.NewGuid().ToString("N")[..8];
        var ownRegion = await SeedRegionAsync(tag);
        var otherRegion = await SeedRegionAsync(tag + "x");
        var managerId = await InsertUserAsync($"m-{tag}@it.test", UserRoles.Manager);
        await using (var db = _pg.CreateContext())
        {
            var own = await db.Regions.SingleAsync(r => r.Code == ownRegion);
            var other = await db.Regions.SingleAsync(r => r.Code == otherRegion);
            db.UserGeographicScopes.Add(new UserGeographicScope { UserId = managerId, RegionId = own.Id });
            db.Towers.Add(new Tower { Id = Guid.NewGuid(), RegionId = other.Id, TowerCode = $"T-{tag}-taken", Geom = new Point(105, 21) { SRID = 4326 } });
            await db.SaveChangesAsync();
        }

        // Q2b (BE-REQ-201): unique theo (TransmissionLineId, TowerCode); mã trùng ở vùng/tuyến khác vẫn import được, trùng trong cùng tuyến bị skip.
        var csv = $"""
            RegionCode,TowerCode,Latitude,Longitude
            {ownRegion},T-{tag}-taken,21.01,105.81
            {ownRegion},T-{tag}-taken,21.01,105.81
            {ownRegion},T-{tag}-new,21.02,105.82
            """;

        var result = await ImportAsync(csv, User(managerId, UserRoles.Manager));

        result.ImportedCount.Should().Be(2);
        result.SkippedCount.Should().Be(1);
    }

    private async Task<ICurrentUserServices> AdminAsync(string tag) =>
        User(await InsertUserAsync($"a-{tag}@it.test", UserRoles.SystemAdmin), UserRoles.SystemAdmin);

    /// <summary>AuditLogs có FK tới Users; Users mang PasswordHash chỉ IdentityService map nên chèn bằng SQL.</summary>
    private async Task<Guid> InsertUserAsync(string email, string role)
    {
        await using var db = _pg.CreateContext();
        var userId = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Users" ("Id", "FullName", "Email", "Phone", "Status", "IsEmailVerified", "PasswordHash", "CreatedAt", "IsDeleted")
            VALUES ({userId}, 'IT user', {email}, '', 'Active', true, 'x', now(), false)
            """);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Roles" ("RoleName", "Description") VALUES ({role}, '') ON CONFLICT ("RoleName") DO NOTHING
            """);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "UserRoles" ("UserId", "RoleId", "AssignedAt")
            SELECT {userId}, "Id", now() FROM "Roles" WHERE "RoleName" = {role}
            """);
        return userId;
    }

    private static ICurrentUserServices User(Guid id, string role)
    {
        var user = new Mock<ICurrentUserServices>();
        user.SetupGet(u => u.UserId).Returns(id);
        user.SetupGet(u => u.IsAuthenticated).Returns(true);
        user.SetupGet(u => u.Roles).Returns(new[] { role });
        return user.Object;
    }

    private async Task<ImportTowersResponse> ImportAsync(string csv, ICurrentUserServices user)
    {
        await using var db = CreateRetryingContext(user);
        var handler = new ImportTowersCommandHandler(
            new RegionRepository(db),
            new TowerRepository(db, new GeographicAccessFilter(db, user)),
            new UnitOfWork(db));
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv));
        return await handler.Handle(new ImportTowersCommand(stream, "towers.csv"), CancellationToken.None);
    }

    // Cấu hình giống DependencyInjection của OperationsService: bật retry khiến transaction thủ công bị từ chối.
    private ApplicationDbContext CreateRetryingContext(ICurrentUserServices user)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(_pg.ConnectionString, o =>
            {
                o.UseNetTopologySuite();
                o.EnableRetryOnFailure(3, TimeSpan.FromSeconds(1), null);
            })
            .Options;
        return new ApplicationDbContext(options, user);
    }

    private async Task<string> SeedRegionAsync(string tag)
    {
        await using var db = _pg.CreateContext();
        var parent = new Region { Id = Guid.NewGuid(), Code = $"P-{tag}", Name = "Province", Type = "Province" };
        var region = new Region { Id = Guid.NewGuid(), Code = $"R-{tag}", Name = "Region", Type = "Ward", ParentId = parent.Id };
        db.Regions.AddRange(parent, region);
        await db.SaveChangesAsync();
        return region.Code;
    }
}
