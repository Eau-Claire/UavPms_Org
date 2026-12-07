using System;
using FluentAssertions;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Maintenance;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using Xunit;

namespace UavPms.OperationsService.Tests.Features.Maintenance;

/// <summary>
/// BE-REQ-204 Unit Tests (FR-003..FR-006): kiểm tra chuẩn hóa ExecutionMethod,
/// độ dài RootCause / CorrectiveAction (10..2000), ActualCompletedAt >= StartedAt và <= hiện tại,
/// VerificationNotes / ReworkReason, và bất biến ActualStartedAt (StartedAt) qua rework.
/// </summary>
public class Be204MaintenanceV3UnitTests
{
    [Fact]
    public void FR004_ValidateExecutionMethod_AllowsPowerCutAndHotlineCaseInsensitive_RejectsOthers()
    {
        MaintenanceTicketV3Rules.ValidateExecutionMethod("powercut").Should().Be("PowerCut");
        MaintenanceTicketV3Rules.ValidateExecutionMethod(" HOTLINE ").Should().Be("Hotline");

        var invalid = () => MaintenanceTicketV3Rules.ValidateExecutionMethod("ColdLine");
        invalid.Should().Throw<BusinessRuleException>().Where(e => e.Code == "INVALID_EXECUTION_METHOD");

        var missing = () => MaintenanceTicketV3Rules.ValidateExecutionMethod("   ");
        missing.Should().Throw<BusinessRuleException>().Where(e => e.Code == "INVALID_EXECUTION_METHOD");
    }

    [Fact]
    public void FR004_ValidateRootCauseAndCorrectiveAction_Enforces10To2000TrimmedChars()
    {
        MaintenanceTicketV3Rules.ValidateRootCause("  Sứ cách điện bị nứt do phóng điện bề mặt  ")
            .Should().Be("Sứ cách điện bị nứt do phóng điện bề mặt");
        MaintenanceTicketV3Rules.ValidateCorrectiveAction("  Thay thế chuỗi sứ cách điện 110kV mới và vệ sinh phụ kiện  ")
            .Should().Be("Thay thế chuỗi sứ cách điện 110kV mới và vệ sinh phụ kiện");

        var shortCause = () => MaintenanceTicketV3Rules.ValidateRootCause("  Quá ngắn ");
        shortCause.Should().Throw<BusinessRuleException>().Where(e => e.Code == "INVALID_ROOT_CAUSE_LENGTH");

        var emptyCause = () => MaintenanceTicketV3Rules.ValidateRootCause(null);
        emptyCause.Should().Throw<BusinessRuleException>().Where(e => e.Code == "ROOT_CAUSE_REQUIRED");

        var longAction = () => MaintenanceTicketV3Rules.ValidateCorrectiveAction(new string('A', 2001));
        longAction.Should().Throw<BusinessRuleException>().Where(e => e.Code == "INVALID_CORRECTIVE_ACTION_LENGTH");
    }

    [Fact]
    public void FR004_ValidateActualCompletedAt_RequiresBetweenStartedAtAndUtcNow()
    {
        var now = new DateTime(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc);
        var startedAt = now.AddHours(-2);

        MaintenanceTicketV3Rules.ValidateActualCompletedAt(now.AddMinutes(-5), startedAt, now)
            .Should().Be(now.AddMinutes(-5));

        var missing = () => MaintenanceTicketV3Rules.ValidateActualCompletedAt(null, startedAt, now);
        missing.Should().Throw<BusinessRuleException>().Where(e => e.Code == "ACTUAL_COMPLETED_AT_REQUIRED");

        var beforeStart = () => MaintenanceTicketV3Rules.ValidateActualCompletedAt(startedAt.AddMinutes(-1), startedAt, now);
        beforeStart.Should().Throw<BusinessRuleException>().Where(e => e.Code == "INVALID_ACTUAL_COMPLETED_AT");

        var inFuture = () => MaintenanceTicketV3Rules.ValidateActualCompletedAt(now.AddMinutes(2), startedAt, now);
        inFuture.Should().Throw<BusinessRuleException>().Where(e => e.Code == "INVALID_ACTUAL_COMPLETED_AT");
    }

    [Fact]
    public void FR005_FR006_ValidateVerificationNotesAndReworkReason_RequireNonEmptyWithinLimit()
    {
        MaintenanceTicketV3Rules.ValidateVerificationNotes("  Đã nghiệm thu đạt yêu cầu kỹ thuật  ")
            .Should().Be("Đã nghiệm thu đạt yêu cầu kỹ thuật");
        MaintenanceTicketV3Rules.ValidateReworkReason("  Ảnh sau sửa bị mờ, cần chụp lại góc cận  ")
            .Should().Be("Ảnh sau sửa bị mờ, cần chụp lại góc cận");

        var missingClose = () => MaintenanceTicketV3Rules.ValidateVerificationNotes(" ");
        missingClose.Should().Throw<BusinessRuleException>().Where(e => e.Code == "VERIFICATION_NOTES_REQUIRED");

        var missingRework = () => MaintenanceTicketV3Rules.ValidateReworkReason(null);
        missingRework.Should().Throw<BusinessRuleException>().Where(e => e.Code == "REWORK_REASON_REQUIRED");
    }

    [Fact]
    public void FR003_MaintenanceTicketStartProgress_SetsStartedAtOnlyOnFirstStart()
    {
        var firstStart = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        var ticket = new MaintenanceTicket
        {
            TicketCode = "TK-204",
            AnomalyId = Guid.NewGuid(),
            ManagerId = Guid.NewGuid(),
            TechnicianId = Guid.NewGuid(),
            Status = TicketStatus.Assigned,
            StartedAt = firstStart
        };

        ticket.StartProgress();
        ticket.Status.Should().Be(TicketStatus.InProgress);
        ticket.StartedAt.Should().Be(firstStart);
    }
}
