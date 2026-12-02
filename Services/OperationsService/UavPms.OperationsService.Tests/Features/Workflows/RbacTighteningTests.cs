using System.Reflection;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using UavPms.OperationsService.API.Controllers;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Tests.Features.Workflows;

/// <summary>
/// Rà RBAC 02/12 (Human Owner chốt):
/// - SystemSettings chỉ SystemAdmin, kể cả đọc: không có endpoint đọc setting cho role khác.
/// - Vùng: Manager chỉ được sửa; tạo và xóa vùng chỉ SystemAdmin.
/// - Báo cáo: Technician không xem (giống Inspector).
/// - Nhận / hoãn nhiệm vụ, bắt đầu bay, xác nhận chỉ dành cho người được giao (và SystemAdmin): bỏ Manager ở controller
///   cho khớp với kiểm tra bên trong service.
/// </summary>
public class RbacTighteningTests
{
    [Fact]
    public void SystemSettings_HaveNoReadEndpointForOtherRoles()
    {
        var controllers = typeof(SystemSettingsController).Assembly.GetTypes()
            .Where(t => t.Name.Contains("SystemSetting", StringComparison.Ordinal) && t.Name.EndsWith("Controller", StringComparison.Ordinal));

        controllers.Should().ContainSingle().Which.Should().Be(typeof(SystemSettingsController));
        typeof(SystemSettingsController).GetCustomAttribute<AuthorizeAttribute>()!.Roles.Should().Be(UserRoles.SystemAdmin);
        typeof(SettingKeys).GetMember("PublicKeys").Should().BeEmpty();
    }

    [Fact]
    public void Regions_ManagerMayOnlyUpdate_AdminCreatesAndDeletes()
    {
        Roles(typeof(RegionController), nameof(RegionController.Create)).Should().BeEquivalentTo(UserRoles.SystemAdmin);
        Roles(typeof(RegionController), nameof(RegionController.Update)).Should().BeEquivalentTo(UserRoles.SystemAdmin, UserRoles.Manager);
        Roles(typeof(RegionController), nameof(RegionController.Delete)).Should().BeEquivalentTo(UserRoles.SystemAdmin);
    }

    [Theory]
    [InlineData(nameof(ReportController.GetPaged))]
    [InlineData(nameof(ReportController.GetStatistics))]
    [InlineData(nameof(ReportController.GetById))]
    public void Reports_AreNotVisibleToTechnician(string action)
    {
        Roles(typeof(ReportController), action).Should().BeEquivalentTo(UserRoles.SystemAdmin, UserRoles.Manager, UserRoles.Analyst);
    }

    [Fact]
    public void CrewOnlyMissionActions_DoNotListManager()
    {
        Roles(typeof(MissionController), nameof(MissionController.AcceptAssignment))
            .Should().BeEquivalentTo(UserRoles.SystemAdmin, UserRoles.Inspector, UserRoles.Analyst, UserRoles.Technician);
        Roles(typeof(MissionController), nameof(MissionController.PostponeAssignment))
            .Should().BeEquivalentTo(UserRoles.SystemAdmin, UserRoles.Inspector, UserRoles.Analyst, UserRoles.Technician);
        Roles(typeof(MissionController), nameof(MissionController.Start)).Should().BeEquivalentTo(UserRoles.SystemAdmin, UserRoles.Inspector);
        Roles(typeof(MissionController), nameof(MissionController.Confirm)).Should().BeEquivalentTo(UserRoles.SystemAdmin, UserRoles.Inspector);
    }

    /// <summary>Role hiệu lực của action: [Authorize] trên action nếu có, không thì của controller.</summary>
    private static string[] Roles(Type controller, string action)
    {
        var method = controller.GetMethods().Single(m => m.Name == action && m.DeclaringType == controller);
        var roles = method.GetCustomAttribute<AuthorizeAttribute>()?.Roles ?? controller.GetCustomAttribute<AuthorizeAttribute>()!.Roles!;
        return roles.Split(',', StringSplitOptions.TrimEntries);
    }
}
