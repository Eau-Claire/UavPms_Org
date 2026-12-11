using Microsoft.EntityFrameworkCore;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Missions;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Infrastructure.Services;

public sealed partial class MissionLifecycleService
{
    public async Task<RescheduledMission> RescheduleAsync(Guid missionId, DateTime plannedStart, DateTime plannedEnd, CancellationToken ct)
    {
        var mission = await ManagedMission(missionId, ct, missingIsNotFound: true);
        if (mission.Status != MissionStatus.Postponed || mission.StartedAt is not null)
            throw new BusinessRuleException("INVALID_MISSION_STATE", "Only a postponed mission that has not started can be rescheduled.");

        var now = DateTime.UtcNow;
        if (plannedStart <= now || plannedEnd <= plannedStart)
            throw new BusinessRuleException("INVALID_PLANNED_TIME", "The new start must be in the future and before the end.");

        var assessment = await RequireRescheduleAssessmentAsync(mission, plannedStart, plannedEnd, ct);
        var assigned = mission.ActiveAssignments().ToArray();
        var bookings = await _db.ResourceBookings.Where(b => b.MissionId == missionId && b.Status == ResourceBookingStatus.Active)
            .ToListAsync(ct);
        var users = assigned.Select(a => a.UserId).Distinct().Order().ToArray();
        var drones = bookings.Select(b => b.DroneId).Append(mission.UavId)
            .OfType<Guid>().Distinct().Order().ToArray();
        await RequireResourcesFreeAsync(missionId, plannedStart, plannedEnd, users, drones, ct);

        var deadline = await MissionResourceGuard.ConfirmationDeadlineAsync(_db, now, plannedStart, ct);
        await _db.Entry(mission).Collection(m => m.CheckIns).LoadAsync(ct);
        // Lịch mới phải check-in lại bằng GPS, không dùng xác nhận hiện trường của lịch cũ.
        CloseMemberFieldRecords(mission);
        MoveBookings(bookings, mission.Id, users, drones, plannedStart, plannedEnd);
        ReopenAcceptance(mission, assigned, plannedStart, plannedEnd, deadline);
        Audit(mission.Id, "MISSION_RESCHEDULED");

        // Một SaveChanges để lỗi booking cũng rollback lịch, phân công, thông báo và outbox.
        await SaveConcurrency(ct);
        return new(mission.Id, assessment.Id, mission.Status.ToString(), plannedStart, plannedEnd, deadline);
    }

    private async Task<PreMissionAssessment> RequireRescheduleAssessmentAsync(
        Mission mission, DateTime start, DateTime end, CancellationToken ct)
    {
        var assessment = await _db.PreMissionAssessments.AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == mission.PreMissionAssessmentId, ct);
        // MF01 đã dùng có thể là Completed; vẫn dùng đúng cửa sổ và hạn của phiếu đó.
        if (assessment is null || assessment.Status is not (PreMissionAssessmentStatus.Ready or PreMissionAssessmentStatus.Completed)
            || assessment.ValidUntil is not { } validUntil || validUntil <= start)
            throw new BusinessRuleException("ASSESSMENT_EXPIRED_OR_NOT_READY", "The linked assessment must be valid at the new planned start.");
        if (start < assessment.PlannedStart || end > assessment.PlannedEnd)
            throw new BusinessRuleException(ConflictErrorCodes.MissionWindowOutsideAssessment, "The new schedule must be within the linked assessment window.");
        return assessment;
    }

    private async Task RequireResourcesFreeAsync(
        Guid missionId, DateTime start, DateTime end, Guid[] users, Guid[] drones, CancellationToken ct)
    {
        foreach (var user in users)
            await MissionResourceGuard.EnsureUserNotBookedAsync(_db, user, start, end, missionId, ct);
        foreach (var drone in drones)
            await MissionResourceGuard.EnsureDroneNotBookedAsync(_db, drone, start, end, missionId, ct);
    }

    private void MoveBookings(
        List<ResourceBooking> current, Guid missionId, Guid[] users, Guid[] drones, DateTime start, DateTime end)
    {
        var resources = users.Select(id => ((Guid?)id, (Guid?)null))
            .Concat(drones.Select(id => ((Guid?)null, (Guid?)id))).ToHashSet();
        foreach (var booking in current)
        {
            if (resources.Remove((booking.UserId, booking.DroneId)))
            {
                booking.StartAt = start;
                booking.EndAt = end;
                continue;
            }

            booking.Status = ResourceBookingStatus.Cancelled;
        }

        foreach (var (user, drone) in resources)
            _db.ResourceBookings.Add(new ResourceBooking
            {
                MissionId = missionId, UserId = user, DroneId = drone, StartAt = start, EndAt = end
            });
    }

    private void ReopenAcceptance(
        Mission mission, MissionAssignment[] assigned, DateTime start, DateTime end, DateTime deadline)
    {
        mission.PlannedStart = start;
        mission.PlannedEnd = end;
        mission.ConfirmationDeadline = deadline;
        mission.AcceptedAt = null;
        mission.PostponedAt = null;
        mission.PostponeReason = null;
        mission.OverdueNotifiedAt = null;
        mission.CheckInOverdueNotifiedAt = null;
        mission.Status = MissionStatus.PendingAcceptance;
        TouchMission(mission);

        foreach (var assignment in assigned)
        {
            assignment.ResponseStatus = MissionAssignmentResponse.Pending;
            assignment.ResponseReason = null;
            assignment.RespondedAt = null;
            assignment.Version++;
        }

        foreach (var member in assigned.DistinctBy(a => a.UserId))
            Notify(member.UserId, mission, "MISSION_DISPATCH", member.AssignmentRole);
    }
}
