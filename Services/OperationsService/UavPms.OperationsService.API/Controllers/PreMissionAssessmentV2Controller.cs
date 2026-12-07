using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UavPms.OperationsService.Application.Features.Assessments;
using UavPms.OperationsService.Application.Features.Assessments.DTOs;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;

using MediatR;
using UavPms.OperationsService.Application.Features.Assessments.Commands.ConfirmAssessment;
using UavPms.OperationsService.Application.Features.Assessments.Queries.EvaluateResourceReadiness;

namespace UavPms.OperationsService.API.Controllers;

[ApiController]
[ApiVersion("1.0")]
[ApiVersion("2.0")]
[Route("api/v{version:apiVersion}/pre-mission-assessments")]
// Roles are set per action: technicians may read assessments (MF01 drone technical inspection) but not change them.
[Authorize]
public sealed class PreMissionAssessmentV2Controller : ControllerBase
{
    // BD-07: mọi role được ĐỌC Pre-Mission trong vùng được gán; ghi chỉ SystemAdmin/Manager. Service kiểm tra vùng.
    private const string AssessmentReaders = UserRoles.AllAuthenticatedRoles;

    private readonly PreMissionAssessmentService _service;
    private readonly ISender? _mediator;

    public PreMissionAssessmentV2Controller(PreMissionAssessmentService service, ISender? mediator = null)
    {
        _service = service;
        _mediator = mediator;
    }

    [HttpPost]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    [ProducesResponseType(typeof(PreMissionAssessmentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create([FromBody] CreateAssessmentRequest request, CancellationToken ct)
    {
        if (request.HasLegacyDroneIds)
            throw new BusinessRuleException("MF01_DRONE_IDS_NOT_ALLOWED", "MF01 nhận số lượng UAV qua maxDronesLimit; chọn UAV tại MF02.");
        var assessment = await _service.CreateAsync(
            request.RegionId,
            request.PlannedStart,
            request.PlannedEnd,
            request.TowerIds,
            request.BoundaryWkt,
            request.IdempotencyKey,
            ct,
            // Thiếu số lượng = 0 để service trả 400 INVALID_ROLE_HEADCOUNT thay vì ngầm mặc định 1.
            request.InspectorCount ?? 0,
            request.AnalystCount ?? 0,
            request.TechnicianCount ?? 0,
            request.MaxDronesLimit ?? 1,
            request.ProjectId);
        return Ok(assessment.ToDto());
    }

    [HttpGet]
    [Authorize(Roles = AssessmentReaders)]
    public async Task<IActionResult> List(
        [FromQuery] string? status,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? search = null,
        CancellationToken ct = default)
    {
        var list = await _service.ListAsync(status, search, ct);

        var pagedList = list.Skip((Math.Max(1, page) - 1) * pageSize).Take(pageSize).ToList();
        return Ok(pagedList.Select(a => a.ToDto()));
    }

    [HttpGet("{id:guid}")]
    [Authorize(Roles = AssessmentReaders)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        var assessment = await _service.GetAsync(id, ct);
        return Ok(assessment.ToDto());
    }

    [HttpPost("{id:guid}/evaluate")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    public async Task<IActionResult> Evaluate(Guid id, CancellationToken ct)
    {
        var assessment = await _service.EvaluateAsync(id, ct);
        return Ok(assessment.ToDto());
    }

    [HttpPost("{id:guid}/re-evaluate")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    public async Task<IActionResult> ReEvaluate(Guid id, [FromBody] ReEvaluateAssessmentRequest? request, CancellationToken ct)
    {
        if (request?.HasLegacyDroneIds == true)
            throw new BusinessRuleException("MF01_DRONE_IDS_NOT_ALLOWED", "MF01 nhận số lượng UAV qua maxDronesLimit; chọn UAV tại MF02.");
        var assessment = await _service.ReEvaluateAsync(id, request, ct);
        return Ok(assessment.ToDto());
    }

    [HttpPost("{id:guid}/create-mission")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    public async Task<IActionResult> CreateMission(Guid id, [FromBody] CreateMissionFromAssessmentRequest request, CancellationToken ct)
    {
        var finalRequest = request.AssessmentId == id
            ? request
            : request with { AssessmentId = id };

        var mission = await _service.CreateMissionFromAssessmentAsync(finalRequest, ct);
        return Ok(mission);
    }

    [HttpPost("{id:guid}/mark-completed")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    public async Task<IActionResult> MarkCompleted(Guid id, [FromBody] MarkAssessmentCompletedRequest? request, CancellationToken ct)
    {
        var assessment = await _service.MarkCompletedAsync(id, request?.MissionId, ct);
        return Ok(assessment.ToDto());
    }

    [HttpPost("{id:guid}/consume")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    public async Task<IActionResult> Consume(Guid id, [FromBody] MarkAssessmentCompletedRequest? request, CancellationToken ct)
    {
        var assessment = await _service.MarkCompletedAsync(id, request?.MissionId, ct);
        return Ok(assessment.ToDto());
    }

    [HttpPost("{id:guid}/cancel")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    public async Task<IActionResult> Cancel(Guid id, [FromBody] CancelAssessmentRequest? request, CancellationToken ct)
    {
        var assessment = await _service.CancelAsync(id, request?.Reason, ct);
        return Ok(assessment.ToDto());
    }

    [HttpPost("{id:guid}/confirm")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    public async Task<IActionResult> Confirm(Guid id, CancellationToken ct)
    {
        if (_mediator != null)
        {
            var result = await _mediator.Send(new ConfirmAssessmentCommand(id), ct);
            return Ok(result);
        }
        var assessment = await _service.EvaluateAsync(id, ct);
        return Ok(assessment.ToDto());
    }

    /// <summary>Read-only: returns the stored result of the last evaluation. Use POST {id}/re-evaluate to refresh it.</summary>
    [HttpGet("{id:guid}/resource-readiness")]
    [Authorize(Roles = AssessmentReaders)]
    public async Task<IActionResult> GetResourceReadiness(Guid id, CancellationToken ct)
    {
        if (_mediator != null)
        {
            var result = await _mediator.Send(new EvaluateResourceReadinessQuery(id), ct);
            return Ok(result);
        }
        var assessment = await _service.GetAsync(id, ct);
        return Ok(assessment.ToDto());
    }
}
