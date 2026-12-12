using System.Text.Json;
using Asp.Versioning;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using UavPms.OperationsService.Application.Features.Missions;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Application.Features.Missions.Commands.DeleteMission;
using UavPms.OperationsService.Application.Features.Missions.Commands.UpdateMission;
using UavPms.OperationsService.Application.Features.Missions.Queries.GetMissionDetails;
using UavPms.OperationsService.Application.Features.Missions.Queries.GetMyMissions;
using UavPms.OperationsService.Application.Features.Missions.Queries.ListMissions;
using UavPms.Shared.Contracts.Constants;

using UavPms.OperationsService.Application.Features.Assessments;
using UavPms.OperationsService.Application.Features.Assessments.DTOs;
using UavPms.OperationsService.Application.Features.Missions.DTOs;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Infrastructure.Services;

namespace UavPms.OperationsService.API.Controllers;

[ApiController]
[Route("api/v{version:apiVersion}/missions")]
[ApiVersion("1.0")]
[Authorize]
public class MissionController : ControllerBase
{
    private readonly ISender _mediator;
    private readonly IMissionLifecycleService? _lifecycle;
    private readonly IPreMissionAssessmentService? _assessments;
    private readonly IConfiguration? _configuration;

    public MissionController(
        ISender mediator,
        IMissionLifecycleService? lifecycle = null,
        IPreMissionAssessmentService? assessments = null,
        IConfiguration? configuration = null)
    {
        _mediator = mediator;
        _lifecycle = lifecycle;
        _assessments = assessments;
        _configuration = configuration;
    }

    /// <summary>Nội dung nhiệm vụ nháp (tạo từ hồ sơ tiền nhiệm vụ với saveAsDraft) để mở lại màn hình sửa.</summary>
    [HttpGet("{id:guid}/draft")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    public async Task<IActionResult> GetDraft(Guid id, CancellationToken ct)
    {
        var draft = await _assessments!.GetDraftMissionAsync(id, ct);
        return Ok(new ApiResponse(true, "Draft mission retrieved", draft));
    }

    /// <summary>Sửa nhiệm vụ nháp: thông tin, nhân sự theo 3 vai trò, UAV. Nháp không khóa lịch và chưa báo ai.</summary>
    [HttpPut("{id:guid}/draft")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    public async Task<IActionResult> UpdateDraft(Guid id, [FromBody] UpdateDraftMissionRequest request, CancellationToken ct)
    {
        var draft = await _assessments!.UpdateDraftMissionAsync(id, request, ct);
        return Ok(new ApiResponse(true, "Draft mission saved", draft));
    }

    /// <summary>Gửi xác nhận nhiệm vụ nháp: kiểm tra đủ điều kiện, khóa lịch, chuyển Draft → PendingAcceptance và báo thành viên.</summary>
    [HttpPost("{id:guid}/dispatch")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    public async Task<IActionResult> DispatchDraft(Guid id, [FromBody] DispatchDraftMissionRequest? request, CancellationToken ct)
    {
        var mission = await _assessments!.DispatchDraftMissionAsync(id, request, ct);
        return Ok(new ApiResponse(true, "Mission dispatched", new
        {
            mission.Id,
            mission.MissionCode,
            Status = mission.Status.ToString(),
            mission.ConfirmationDeadline
        }));
    }

    [HttpPost("{id:guid}/scope/resolve")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    public async Task<IActionResult> ResolveScope(Guid id, [FromBody] MissionScopeRequest request, CancellationToken ct)
    {
        var towers = await _lifecycle!.ResolveScopeAsync(id, request.BoundaryWkt, ct);
        return Ok(new ApiResponse(true, "Mission scope resolved", towers.Select(MapScopeAsset).ToList()));
    }

    [HttpPut("{id:guid}/towers")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    public async Task<IActionResult> ConfirmAssets(Guid id, [FromBody] MissionAssetsRequest request, CancellationToken ct) { await _lifecycle!.ConfirmAssetsAsync(id, request.BoundaryWkt, request.TowerIds, ct); return Ok(new ApiResponse(true, "Mission towers confirmed")); }

    [HttpGet("{id:guid}/assignments")]
    [Authorize(Roles = UserRoles.AllAuthenticatedRoles)]
    public async Task<IActionResult> GetAssignments(Guid id, CancellationToken ct)
    {
        if (_lifecycle == null) return BadRequest(new ApiResponse(false, "Lifecycle service unavailable"));
        var result = await _lifecycle.GetAssignmentsOverviewAsync(id, ct);
        return Ok(new ApiResponse(true, "Mission assignments overview retrieved successfully", result));
    }

    [HttpPost("{id:guid}/assignments")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    public async Task<IActionResult> Assign(Guid id, [FromBody] MissionAssignmentRequest request, CancellationToken ct)
    {
        var assignment = await _lifecycle!.AssignAsync(id, new Mf01Assignment(request.UserId, request.AssignmentRole, request.IsRequired), ct);
        return Ok(new ApiResponse(true, "Mission assignment added", MapAssignment(assignment)));
    }

    [HttpDelete("{id:guid}/assignments/{assignmentId:guid}")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    public async Task<IActionResult> RemoveAssignment(Guid id, Guid assignmentId, CancellationToken ct) { await _lifecycle!.RemoveAssignmentAsync(id, assignmentId, ct); return Ok(new ApiResponse(true, "Mission assignment removed")); }

    [HttpPost("{id:guid}/assignments/{assignmentId:guid}/reassign")]
    [HttpPost("{id:guid}/assignments/reassign")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    public async Task<IActionResult> Reassign(Guid id, [FromBody] ReassignAssignmentRequest request, [FromRoute] Guid? assignmentId = null, CancellationToken ct = default)
    {
        if (_lifecycle == null) return BadRequest(new ApiResponse(false, "Lifecycle service unavailable"));
        var targetAssignmentId = assignmentId ?? request.AssignmentId;
        var updatedRequest = request with { AssignmentId = targetAssignmentId };
        var assignment = await _lifecycle.ReassignAsync(id, updatedRequest, ct);
        return Ok(new ApiResponse(true, "Mission assignment reassigned successfully", MapAssignment(assignment)));
    }

    [HttpPut("{id:guid}/drone")]
    [HttpPost("{id:guid}/drone")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    public async Task<IActionResult> AssignDrone(Guid id, [FromBody] MissionDroneRequest request, CancellationToken ct) { await _lifecycle!.AssignDroneAsync(id, request.DroneId, ct); return Ok(new ApiResponse(true, "Mission drone assigned")); }

    [HttpPost("{id:guid}/check-in")]
    // Chỉ Inspector được giao (SystemAdmin khi được giao làm Inspector) check-in; service kiểm tra phân công.
    [Authorize(Roles = UserRoles.AdminInspector)]
    public async Task<IActionResult> CheckIn(Guid id, [FromBody] MissionCheckInRequest? request = null, CancellationToken ct = default)
    {
        if (request?.Latitude.HasValue == true && (request.Latitude < -90 || request.Latitude > 90))
            return BadRequest(new ApiResponse(false, "Latitude must be between -90 and 90."));

        if (request?.Longitude.HasValue == true && (request.Longitude < -180 || request.Longitude > 180))
            return BadRequest(new ApiResponse(false, "Longitude must be between -180 and 180."));

        var checkIn = await _lifecycle!.CheckInAsync(id, request?.Latitude, request?.Longitude, ct);
        return Ok(new ApiResponse(true, "Checked in", MapCheckIn(checkIn)));
    }

    [HttpPut("{id:guid}/targets/{towerId:guid}/inspection")]
    // BE-REQ-216: route tương thích chỉ nhận Inspected; FE mới không dùng để kết thúc chuyến.
    [Authorize(Roles = UserRoles.AdminInspector)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RecordTargetProgress(Guid id, Guid towerId, [FromBody] RecordTargetProgressRequest request, CancellationToken ct)
    {
        var progress = await _lifecycle!.RecordTargetProgressAsync(id, towerId, request.Status, request.SkipReason, ct);
        return Ok(new ApiResponse(true, "Target progress recorded", progress));
    }

    [HttpPost("{id:guid}/assignments/accept")]
    // Chỉ người được giao (service kiểm tra assignment của chính họ); Manager không được giao nên không liệt kê.
    [Authorize(Roles = UserRoles.AdminInspectorAnalystTechnician)]
    public async Task<IActionResult> AcceptAssignment(Guid id, CancellationToken ct)
    {
        if (_lifecycle == null) return BadRequest(new ApiResponse(false, "Lifecycle service unavailable"));
        var assignment = await _lifecycle.AcceptAssignmentAsync(id, ct);
        return Ok(new ApiResponse(true, "Assignment accepted", MapAssignment(assignment)));
    }

    [HttpPost("{id:guid}/assignments/postpone")]
    [Authorize(Roles = UserRoles.AdminInspectorAnalystTechnician)]
    public async Task<IActionResult> PostponeAssignment(Guid id, [FromBody] PostponeAssignmentRequest request, CancellationToken ct)
    {
        if (_lifecycle == null) return BadRequest(new ApiResponse(false, "Lifecycle service unavailable"));
        var assignment = await _lifecycle.PostponeAssignmentAsync(id, request.Reason, ct);
        return Ok(new ApiResponse(true, "Assignment postponed", MapAssignment(assignment)));
    }

    [HttpPost("{id:guid}/start")]
    // FR-008: Inspector đã check-in (hoặc SystemAdmin) bắt đầu bay.
    [Authorize(Roles = UserRoles.AdminInspector)]
    public async Task<IActionResult> Start(Guid id, CancellationToken ct) { await _lifecycle!.StartAsync(id, ct); return Ok(new ApiResponse(true, "Mission started")); }
    [HttpPost("{id:guid}/complete")]
    [Authorize(Roles = UserRoles.AdminInspector)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Complete(Guid id, CancellationToken ct) { await _lifecycle!.CompleteAsync(id, ct); return Ok(new ApiResponse(true, "Mission completed")); }

    [HttpPost("{id:guid}/flight-log")]
    [Authorize(Roles = UserRoles.AdminManagerInspector)]
    public async Task<IActionResult> UploadFlightLog(Guid id, [FromBody] UploadFlightLogRequest request, CancellationToken ct)
    {
        if (_lifecycle == null) return BadRequest(new ApiResponse(false, "Lifecycle service unavailable"));
        var log = await _lifecycle.UploadFlightLogAsync(id, request, ct);
        return Ok(new ApiResponse(true, "Flight log uploaded successfully", MapFlightLog(log)));
    }

    [HttpGet("{id:guid}/flight-logs")]
    [Authorize(Roles = UserRoles.AllAuthenticatedRoles)]
    public async Task<IActionResult> GetFlightLogs(Guid id, CancellationToken ct)
    {
        if (_lifecycle == null) return BadRequest(new ApiResponse(false, "Lifecycle service unavailable"));
        var logs = await _lifecycle.GetFlightLogsAsync(id, ct);
        return Ok(new ApiResponse(true, "Flight logs retrieved successfully", logs.Select(MapFlightLog)));
    }

    [HttpPost("{id:guid}/incidents")]
    [Authorize(Roles = UserRoles.AdminManagerInspector)]
    public async Task<IActionResult> SubmitIncident(Guid id, [FromBody] SubmitIncidentReportRequest request, CancellationToken ct)
    {
        if (_lifecycle == null) return BadRequest(new ApiResponse(false, "Lifecycle service unavailable"));
        var incident = await _lifecycle.SubmitIncidentReportAsync(id, request, ct);
        return Ok(new ApiResponse(true, "Incident report submitted successfully", MapIncidentReport(incident)));
    }

    [HttpGet("{id:guid}/incidents")]
    [Authorize(Roles = UserRoles.AllAuthenticatedRoles)]
    public async Task<IActionResult> GetIncidents(Guid id, CancellationToken ct)
    {
        if (_lifecycle == null) return BadRequest(new ApiResponse(false, "Lifecycle service unavailable"));
        var incidents = await _lifecycle.GetIncidentReportsAsync(id, ct);
        return Ok(new ApiResponse(true, "Incident reports retrieved successfully", incidents.Select(MapIncidentReport)));
    }

    [HttpPost("{id:guid}/media")]
    // Upload ảnh/video trong nhiệm vụ: Inspector, Analyst; Manager không upload (spec §4).
    [Authorize(Roles = UserRoles.AdminInspectorAnalyst)]
    [Consumes("multipart/form-data")]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UploadMedia(
        Guid id,
        [FromForm] DateTime? capturedAt,
        [FromForm] double? latitude,
        [FromForm] double? longitude,
        IFormFile file,
        CancellationToken ct = default)
    {
        // FR-012: FE không gửi cột; handler đọc EXIF (GPS, DateTimeOriginal), gắn cột mục tiêu gần nhất và chỉ dùng
        // giờ hiện tại khi EXIF cũng không có giờ chụp.
        await using var stream = file?.OpenReadStream() ?? Stream.Null;

        var command = new UavPms.OperationsService.Application.Features.Inspections.Commands.UploadImage.UploadInspectionImageCommand
        {
            MissionId = id,
            CapturedAt = capturedAt ?? default,
            Latitude = latitude,
            Longitude = longitude,
            FileStream = stream,
            FileName = file?.FileName ?? string.Empty,
            ContentType = file?.ContentType ?? string.Empty,
        };

        var result = await _mediator.Send(command, ct);
        return Ok(new ApiResponse(true, "Media uploaded successfully.", result));
    }
    [HttpPost("{id:guid}/cancel")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Cancel(Guid id, [FromBody] CancelMissionRequest? request = null, CancellationToken ct = default)
    {
        if (_lifecycle == null) return BadRequest(new ApiResponse(false, "Lifecycle service unavailable"));
        var mission = await _lifecycle.CancelMissionAsync(id, request?.Reason, ct);
        return Ok(new ApiResponse(true, "Mission cancelled", MapMissionResult(mission)));
    }

    [HttpPost("{id:guid}/confirm")]
    [Authorize(Roles = UserRoles.AdminInspector)]
    public async Task<IActionResult> Confirm(Guid id, [FromBody] ConfirmMissionRequest? request = null, CancellationToken ct = default)
    {
        if (_lifecycle == null) return BadRequest(new ApiResponse(false, "Lifecycle service unavailable"));
        var mission = await _lifecycle.ConfirmMissionAsync(id, request?.Reason, ct);
        return Ok(new ApiResponse(true, "Mission confirmed successfully", MapMissionResult(mission)));
    }

    [HttpPost("{id:guid}/suspend")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    public async Task<IActionResult> Suspend(Guid id, [FromBody] SuspendMissionRequest request, CancellationToken ct)
    {
        if (_lifecycle == null) return BadRequest(new ApiResponse(false, "Lifecycle service unavailable"));
        var mission = await _lifecycle.SuspendMissionAsync(id, request.Reason, ct);
        return Ok(new ApiResponse(true, "Mission suspended successfully", MapMissionResult(mission)));
    }

    [HttpPost("{id:guid}/resume")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    public async Task<IActionResult> Resume(Guid id, [FromBody] ResumeMissionRequest? request = null, CancellationToken ct = default)
    {
        if (_lifecycle == null) return BadRequest(new ApiResponse(false, "Lifecycle service unavailable"));
        var mission = await _lifecycle.ResumeMissionAsync(id, request?.Reason, ct);
        return Ok(new ApiResponse(true, "Mission resumed successfully", MapMissionResult(mission)));
    }

    /// <summary>Manager action (UC-MF02-09). A member postpones their own assignment with /assignments/postpone (BR-30).</summary>
    [HttpPost("{id:guid}/postpone")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    public async Task<IActionResult> Postpone(Guid id, [FromBody] PostponeAssignmentRequest request, CancellationToken ct)
    {
        if (_lifecycle == null) return BadRequest(new ApiResponse(false, "Lifecycle service unavailable"));
        var mission = await _lifecycle.PostponeMissionAsync(id, request.Reason, ct);
        return Ok(new ApiResponse(true, "Mission postponed successfully", MapMissionResult(mission)));
    }

    [HttpPost("{id:guid}/remind")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    public async Task<IActionResult> Remind(Guid id, [FromBody] RemindMissionRequest? request = null, CancellationToken ct = default)
    {
        if (_lifecycle == null) return BadRequest(new ApiResponse(false, "Lifecycle service unavailable"));
        await _lifecycle.RemindMissionAsync(id, request?.Reason, ct);
        return Ok(new ApiResponse(true, "Mission reminder sent successfully"));
    }

    [HttpPost("{id:guid}/communications")]
    [Authorize(Roles = UserRoles.AdminManagerInspector)]
    public async Task<IActionResult> AddCommunication(Guid id, [FromBody] SendCommunicationRequest request, CancellationToken ct)
    {
        if (_lifecycle == null) return BadRequest(new ApiResponse(false, "Lifecycle service unavailable"));
        var log = await _lifecycle.AddCommunicationAsync(id, request.Message, ct);
        return Ok(new ApiResponse(true, "Communication message recorded", log));
    }

    [HttpGet("{id:guid}/communications")]
    [Authorize(Roles = UserRoles.AllAuthenticatedRoles)]
    public async Task<IActionResult> GetCommunications(Guid id, CancellationToken ct)
    {
        if (_lifecycle == null) return BadRequest(new ApiResponse(false, "Lifecycle service unavailable"));
        var logs = await _lifecycle.GetCommunicationsAsync(id, ct);
        return Ok(new ApiResponse(true, "Communications retrieved successfully", logs));
    }

    [HttpGet("{id:guid}/activities")]
    [Authorize(Roles = UserRoles.AllAuthenticatedRoles)]
    public async Task<IActionResult> GetActivities(Guid id, CancellationToken ct)
    {
        if (_lifecycle == null) return BadRequest(new ApiResponse(false, "Lifecycle service unavailable"));
        var logs = await _lifecycle.GetActivitiesAsync(id, ct);
        return Ok(new ApiResponse(true, "Activities retrieved successfully", logs));
    }

    [HttpPost("{id:guid}/activities")]
    [Authorize(Roles = UserRoles.AllAuthenticatedRoles)]
    public async Task<IActionResult> AddActivity(
        Guid id,
        [FromBody] CreateMissionActivityRequest request,
        CancellationToken ct)
    {
        if (_lifecycle == null) return BadRequest(new ApiResponse(false, "Lifecycle service unavailable"));
        var activity = await _lifecycle.AddActivityAsync(id, request, ct);
        return Ok(new ApiResponse(true, "Activity recorded successfully", activity));
    }

    [HttpGet("{id:guid}/detections")]
    // Mọi thành viên nhiệm vụ và Manager trong vùng được xem; service kiểm tra chi tiết (RequireViewMissionDefects).
    [Authorize(Roles = UserRoles.AllAuthenticatedRoles)]
    public async Task<IActionResult> GetDetections(
        Guid id,
        [FromQuery] string? status = null,
        [FromQuery] string? mediaType = null,
        [FromQuery] bool? isEmergency = null,
        CancellationToken ct = default)
    {
        if (_lifecycle == null) return BadRequest(new ApiResponse(false, "Lifecycle service unavailable"));
        var detections = await _lifecycle.GetMissionDetectionsAsync(id, status, mediaType, isEmergency, ct);
        return Ok(new ApiResponse(true, "Mission detections retrieved successfully", detections));
    }

    [HttpPost("{missionId:guid}/detections/{detectionId:guid}/review")]
    [HttpPut("{missionId:guid}/detections/{detectionId:guid}/review")]
    [Authorize(Roles = UserRoles.AdminAnalyst)]
    public async Task<IActionResult> ReviewDetection(
        Guid missionId,
        Guid detectionId,
        [FromBody] ReviewDetectionRequest request,
        CancellationToken ct = default)
    {
        if (_lifecycle == null) return BadRequest(new ApiResponse(false, "Lifecycle service unavailable"));
        var result = await _lifecycle.ReviewDetectionAsync(missionId, detectionId, request, ct);
        return Ok(new ApiResponse(true, "AI detection review saved successfully", result));
    }

    [HttpGet("{id:guid}/maintenance-tasks")]
    [Authorize(Roles = UserRoles.AllAuthenticatedRoles)]
    public async Task<IActionResult> GetMaintenanceTasks(Guid id, CancellationToken ct = default)
    {
        if (_lifecycle == null) return BadRequest(new ApiResponse(false, "Lifecycle service unavailable"));
        var tasks = await _lifecycle.GetMissionMaintenanceTasksAsync(id, ct);
        return Ok(new ApiResponse(true, "Maintenance tasks retrieved successfully", tasks));
    }

    [HttpPut("{id:guid}")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    [Consumes("application/json", "text/json", "application/*+json")]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update(
        Guid id, [FromBody] JsonElement body, [FromServices] IOptions<JsonOptions> json, CancellationToken cancellationToken = default)
    {
        if (body.ValueKind == JsonValueKind.Object && MissionScheduleUpdate.HasSchedule(body))
        {
            if (_lifecycle == null) return BadRequest(new ApiResponse(false, "Lifecycle service unavailable"));
            var schedule = MissionScheduleUpdate.Parse(body);
            var updated = await _lifecycle.RescheduleAsync(id, schedule.Start, schedule.End, cancellationToken);
            return Ok(new ApiResponse(true, "Mission rescheduled successfully", updated));
        }

        return await UpdateMissionInformationAsync(id, body, json.Value.JsonSerializerOptions, cancellationToken);
    }

    private async Task<IActionResult> UpdateMissionInformationAsync(
        Guid id, JsonElement body, JsonSerializerOptions json, CancellationToken cancellationToken)
    {
        UpdateMissionRequest? request;
        try
        {
            request = body.Deserialize<UpdateMissionRequest>(json);
        }
        catch (JsonException ex)
        {
            ModelState.AddModelError(ex.Path ?? "$", ex.Message);
            request = null;
        }

        if (request == null)
        {
            ModelState.AddModelError("request", "The request field is required.");
            return ValidationProblem(ModelState);
        }
        if (!TryValidateModel(request))
            return ValidationProblem(ModelState);
        var command = new UpdateMissionCommand(
            id, request.Title, request.RouteData, request.AssignedToUserId, request.DroneCode, request.Status, request.Description);
        var result = await _mediator.Send(command, cancellationToken);
        return Ok(new ApiResponse(true, "Mission updated successfully", result));
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken = default)
    {
        await _mediator.Send(new DeleteMissionCommand(id), cancellationToken);
        return Ok(new ApiResponse(true, "Mission deleted successfully"));
    }

    [HttpPost("check-resource-conflicts")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    public async Task<IActionResult> CheckResourceConflicts(
        [FromBody] CheckResourceConflictsRequest request,
        CancellationToken ct)
    {
        if (_lifecycle == null) return BadRequest(new ApiResponse(false, "Lifecycle service unavailable"));
        var result = await _lifecycle.CheckResourceConflictsAsync(request, ct);
        return Ok(new ApiResponse(true, "Resource conflict check completed", result));
    }

    [HttpPatch("{id:guid}/priority")]
    [HttpPut("{id:guid}/priority")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    public async Task<IActionResult> UpdatePriority(
        Guid id,
        [FromBody] UpdateMissionPriorityRequest request,
        CancellationToken ct)
    {
        if (_lifecycle == null) return BadRequest(new ApiResponse(false, "Lifecycle service unavailable"));
        await _lifecycle.UpdatePriorityAsync(id, request, ct);
        var details = await _mediator.Send(new GetMissionDetailsQuery(id), ct);
        return Ok(new ApiResponse(true, "Mission priority updated successfully", details));
    }

    [HttpGet]
    [Authorize(Roles = UserRoles.AllAuthenticatedRoles)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> List(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string? search = null,
        [FromQuery] string? status = null,
        [FromQuery] string? priority = null,
        [FromQuery] string? sortBy = "createdAt",
        [FromQuery] bool sortDescending = true,
        CancellationToken cancellationToken = default)
    {
        if (page <= 0 || pageSize <= 0)
        {
            return BadRequest(new ApiResponse(false, "Invalid page or page size"));
        }

        if (pageSize > 100)
        {
            return BadRequest(new ApiResponse(false, "Invalid page or page size"));
        }
        
        var query = new ListMissionsQuery(page, pageSize, search, status, sortBy, sortDescending, priority);
        var result = await _mediator.Send(query, cancellationToken);
        return Ok(new ApiResponse(true, "Mission list retrieved successfully", result));
    }

    [HttpGet("{id:guid}")]
    [Authorize(Roles = UserRoles.AllAuthenticatedRoles)]
    [ProducesResponseType(typeof(ApiResponse<MissionDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken = default)
    {
        var result = await _mediator.Send(new GetMissionDetailsQuery(id), cancellationToken);
        result.ShowsTowerProgress = ProjectMissionProgressCutover.ShowsTowerProgress(
            _configuration, result.Status, result.ActualCompleted);
        return Ok(new ApiResponse<MissionDto>(true, "Mission details retrieved successfully", result));
    }

    [HttpGet("my")]
    [Authorize(Roles = UserRoles.AllAuthenticatedRoles)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetMyMissions(CancellationToken cancellationToken = default)
    {
        var result = await _mediator.Send(new GetMyMissionsQuery(), cancellationToken);
        return Ok(new ApiResponse(true, "Missions retrieved successfully", result));
    }

    private static DateTime ToUtc(DateTime dt) =>
        dt.Kind switch
        {
            DateTimeKind.Utc => dt,
            DateTimeKind.Local => dt.ToUniversalTime(),
            _ => DateTime.SpecifyKind(dt, DateTimeKind.Utc)
        };

    private static MissionOperationResultDto MapMissionResult(Mission m) => new()
    {
        Id = m.Id,
        MissionCode = m.MissionCode,
        Title = m.Title,
        Status = m.Status.ToString(),
        Priority = m.Priority.ToString(),
        RegionId = m.RegionId,
        InspectorId = m.PrimaryInspectorId(),
        UavId = m.UavId,
        ManagerId = m.ManagerId,
        PlannedStart = m.PlannedStart,
        PlannedEnd = m.PlannedEnd,
        ConfirmationDeadline = m.ConfirmationDeadline,
        AcceptedAt = m.AcceptedAt,
        StartedAt = m.StartedAt,
        EndedAt = m.EndedAt,
        PostponedAt = m.PostponedAt,
        ManagerInstructions = m.ManagerInstructions,
        Version = m.Version,
        CreatedAt = m.CreatedAt,
        UpdatedAt = m.UpdatedAt
    };

    private static MissionAssignmentResponseDto MapAssignment(MissionAssignment a) => new()
    {
        Id = a.Id,
        MissionId = a.MissionId,
        UserId = a.UserId,
        AssignmentRole = a.AssignmentRole,
        Status = a.Status.ToString(),
        ResponseStatus = a.ResponseStatus.ToString(),
        IsRequired = a.IsRequired,
        AssignedAt = a.AssignedAt,
        RespondedAt = a.RespondedAt,
        ResponseReason = a.ResponseReason,
        Version = a.Version,
        CreatedAt = a.CreatedAt,
        UpdatedAt = a.UpdatedAt
    };

    private static MissionCheckInResponseDto MapCheckIn(MissionCheckIn c) => new()
    {
        Id = c.Id,
        MissionId = c.MissionId,
        UserId = c.UserId,
        CheckedInAt = c.CheckedInAt,
        Status = c.Status.ToString(),
        CreatedAt = c.CreatedAt
    };

    private static MissionScopeTowerDto MapScopeAsset(Tower a) => new()
    {
        Id = a.Id,
        TowerCode = a.TowerCode,
        RegionId = a.RegionId,
        Latitude = a.Geom?.Coordinate.Y,
        Longitude = a.Geom?.Coordinate.X
    };

    private static MissionFlightLogDto MapFlightLog(MissionFlightLog l) => new()
    {
        Id = l.Id,
        MissionId = l.MissionId,
        GpsTrack = l.GpsTrack,
        MinBatteryRecorded = l.MinBatteryRecorded,
        MaxAltitudeM = l.MaxAltitudeM,
        FlightDurationSeconds = l.FlightDurationSeconds,
        ConnectionStatus = l.ConnectionStatus,
        RecordedAt = l.RecordedAt
    };

    private static IncidentReportDto MapIncidentReport(IncidentReport r) => new()
    {
        Id = r.Id,
        MissionId = r.MissionId,
        ReportedBy = r.ReportedBy,
        ReporterName = r.Reporter?.FullName ?? string.Empty,
        TowerId = r.TowerId,
        IncidentType = r.IncidentType,
        Severity = r.Severity,
        Description = r.Description,
        Status = r.Status,
        ReportedAt = r.ReportedAt
    };
    private static string? SerializeChecklistJson(object? checklist) => checklist switch
    {
        null => null,
        string s => string.IsNullOrWhiteSpace(s) ? null : s,
        JsonElement el => el.ValueKind == JsonValueKind.Null || el.ValueKind == JsonValueKind.Undefined ? null : el.GetRawText(),
        _ => JsonSerializer.Serialize(checklist)
    };
}

public record MissionScopeRequest(string BoundaryWkt);
public record MissionAssetsRequest(string BoundaryWkt, IReadOnlyCollection<Guid> TowerIds);
public record MissionAssignmentRequest(Guid UserId, string AssignmentRole, bool IsRequired = true);
public record MissionDroneRequest(Guid DroneId);
public record MissionHandoverRequest(
    Guid DroneId,
    Guid ReceivedBy,
    string Condition,
    bool Accepted = true,
    Guid? ReceivedByUserId = null,
    object? InitialChecklist = null);

public record ConfirmMissionRequest(string? Reason = null);
public record SuspendMissionRequest(string Reason);
public record ResumeMissionRequest(string? Reason = null);
public record CancelMissionRequest(string? Reason = null);
public record RemindMissionRequest(string? Reason = null);
public record SendCommunicationRequest(string Message);

public record UpdateMissionRequest(
    string Title,
    string RouteData,
    Guid AssignedToUserId,
    string DroneCode,
    string Status,
    string? Description);
