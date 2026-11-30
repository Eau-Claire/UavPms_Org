using UavPms.OperationsService.Application.Features.Assessments.DTOs;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Tests.Common.Utilities;

/// <summary>
/// Users that pass the BR-18 re-validation done when people are put on a mission: Active, verified, a field role
/// and, when a region is given, a geographic scope for it.
/// </summary>
internal static class FieldUsers
{
    public static User Add(ApplicationDbContext db, Guid id, Guid? regionId = null, string role = UserRoles.Inspector)
    {
        var user = new User { Id = id, Status = "Active", IsEmailVerified = true, FullName = $"{role} {id.ToString()[..8]}" };
        user.UserRoles.Add(new UserRole { UserId = id, Role = new Role { RoleName = role } });
        db.Users.Add(user);
        if (regionId.HasValue) AddScope(db, id, regionId.Value);
        return user;
    }

    public static void AddScope(ApplicationDbContext db, Guid userId, Guid regionId) =>
        db.UserGeographicScopes.Add(new UserGeographicScope { Id = Guid.NewGuid(), UserId = userId, RegionId = regionId });

    /// <summary>
    /// BR-039: nhiệm vụ cần đủ Inspector, Analyst và Technician bắt buộc. Thêm một Analyst và một Technician hợp lệ
    /// (có vùng, là ứng viên của hồ sơ) rồi trả danh sách nhân sự gồm người truyền vào và hai người này.
    /// </summary>
    public static List<MissionPersonnelAssignmentRequest> WithSupportRoles(
        ApplicationDbContext db, PreMissionAssessment assessment, params MissionPersonnelAssignmentRequest[] personnel)
    {
        var roster = personnel.ToList();
        foreach (var (accountRole, assignmentRole) in new[] { (UserRoles.Analyst, "ANALYST"), (UserRoles.Technician, "TECHNICIAN") })
        {
            var userId = Guid.NewGuid();
            Add(db, userId, assessment.RegionId, accountRole);
            // Add trực tiếp (không qua navigation) để EF coi là bản ghi mới dù hồ sơ đã được lưu.
            db.Add(new PreMissionAssessmentPersonnel
            {
                AssessmentId = assessment.Id, UserId = userId,
                EligibilityStatus = ResourceEligibilityStatus.Eligible, AvailabilityStatus = ResourceAvailabilityStatus.Available
            });
            roster.Add(new MissionPersonnelAssignmentRequest(userId, assignmentRole, true));
        }
        db.SaveChanges();
        return roster;
    }
}
