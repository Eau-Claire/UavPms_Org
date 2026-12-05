using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Asp.Versioning;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using UavPms.AIInspectionService.Application.Common.Exceptions;
using UavPms.AIInspectionService.Application.Common.Security;
using UavPms.AIInspectionService.Application.Features.AIAnalysis.Commands.ReviewMissionAiDetection;
using UavPms.AIInspectionService.Application.Features.Anomalies;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Interfaces.Repositories;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.AIInspectionService.API.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/anomalies")]
[Authorize]
public class AnomaliesController : ControllerBase
{
    private readonly IAnomalyRepository _anomalyRepository;
    private readonly ISender _mediator;
    private readonly IMissionAccessPolicy _accessPolicy;

    public AnomaliesController(IAnomalyRepository anomalyRepository, ISender mediator, IMissionAccessPolicy accessPolicy)
    {
        _anomalyRepository = anomalyRepository;
        _mediator = mediator;
        _accessPolicy = accessPolicy;
    }

    /// <summary>
    /// Gán cột điện cho bất thường (bắt buộc trước khi xác nhận)
    /// </summary>
    [HttpPut("{id:guid}/tower")]
    // Đổi cột thủ công đi cùng quyền duyệt defect: Analyst và SystemAdmin (spec §4).
    [Authorize(Roles = UserRoles.AdminAnalyst)]
    public async Task<IActionResult> AssignTower(
        [FromRoute] Guid id,
        [FromBody] AssignAnomalyTowerRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await _mediator.Send(new AssignAnomalyTowerCommand(id, request.TowerId), cancellationToken);
        return Ok(new ApiResponse(true, "Tower assigned to anomaly.", result));
    }

    /// <summary>
    /// Gợi ý cột điện gần nhất theo vị trí GPS của bất thường (hoặc vị trí chụp của media)
    /// </summary>
    [HttpGet("{id:guid}/tower-suggestions")]
    [Authorize(Roles = UserRoles.AdminManagerAnalyst)]
    public async Task<IActionResult> GetTowerSuggestions(
        [FromRoute] Guid id,
        [FromQuery] double radiusMeters = 300,
        [FromQuery] int limit = 5,
        CancellationToken cancellationToken = default)
    {
        var result = await _mediator.Send(new GetAnomalyTowerSuggestionsQuery(id, radiusMeters, limit), cancellationToken);
        return Ok(new ApiResponse(true, "Tower suggestions retrieved.", result));
    }

    /// <summary>
    /// Lấy chi tiết anomaly theo Id
    /// </summary>
    [HttpGet("{id:guid}")]
    [Authorize(Roles = UserRoles.AllAuthenticatedRoles)]
    public async Task<IActionResult> GetAnomalyById([FromRoute] Guid id, CancellationToken cancellationToken = default)
    {
        var a = await _anomalyRepository.GetByIdWithDetailAsync(id);
        if (a == null)
        {
            return NotFound(new ApiResponse(false, $"Anomaly with ID {id} was not found.", ErrorCode: "NOT_FOUND"));
        }

        // Defect gắn với nhiệm vụ: chỉ người tham gia nhiệm vụ (hoặc Manager/Analyst của vùng) được xem.
        if (!await _accessPolicy.CanViewAsync(a.Media?.Mission))
        {
            throw new ForbiddenException("MISSION_DEFECT_ACCESS_DENIED");
        }

        return Ok(new ApiResponse(true, "Anomaly retrieved successfully.", new
        {
            id = a.Id.ToString(),
            mediaUrl = a.ImageUrl ?? a.CropUrl ?? a.Media?.FileUrl ?? string.Empty,
            imageUrl = a.ImageUrl,
            cropUrl = a.CropUrl,
            latitude = a.Location?.Y,
            longitude = a.Location?.X,
            timestampSeconds = a.FrameTimeSeconds,
            towerId = a.TowerId,
            towerCode = a.Tower?.TowerCode ?? string.Empty,
            missionId = a.Media?.MissionId,
            missionCode = a.Media?.Mission?.MissionCode ?? string.Empty,
            missionName = a.Media?.Mission?.Title ?? string.Empty,
            categoryName = a.Category?.CategoryName ?? string.Empty,
            categoryCode = a.Category?.CategoryCode ?? string.Empty,
            boundingBox = a.BoundingBox,
            confidenceScore = a.ConfidenceScore,
            validationStatus = string.IsNullOrWhiteSpace(a.ValidationStatus) ? DetectedAnomaly.StatusInReview : a.ValidationStatus,
            analystNotes = a.AnalystNotes,
            aiModelName = a.GetAiSource(),
            aiSource = a.GetAiSource(),
            analysisRunId = a.AnalysisRunId,
            supersededById = a.SupersededById,
            createdAt = a.CreatedAt.ToString("o"),
            severity = a.Category?.SeverityWeight ?? 0,
            isEmergency = a.Category?.IsEmergencyClass == true,
            priority = DefectPriority(a)
        }));
    }

    /// <summary>
    /// Lấy danh sách các anomaly/phát hiện với bộ lọc trạng thái (All, Pending, Confirmed, Rejected, Resolved)
    /// </summary>
    [HttpGet]
    [Authorize(Roles = UserRoles.AdminManagerAnalyst)]
    public async Task<IActionResult> GetAnomalies(
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 12,
        [FromQuery] string? status = null,
        [FromQuery] string? search = null,
        CancellationToken cancellationToken = default)
    {
        if (pageIndex < 1) pageIndex = 1;
        if (pageSize < 1) pageSize = 12;

        IReadOnlyList<DetectedAnomaly> allAnomalies;
        var visibility = await _accessPolicy.GetVisibilityAsync();
        var sStatus = status?.Trim().ToLowerInvariant();
        if (sStatus == "pending" || sStatus == "inreview")
        {
            allAnomalies = await _anomalyRepository.GetPendingWithDetailsAsync(visibility);
        }
        else
        {
            allAnomalies = await _anomalyRepository.GetAllWithDetailsAsync(visibility);
            if (!string.IsNullOrWhiteSpace(sStatus) && sStatus != "all")
            {
                allAnomalies = allAnomalies.Where(a =>
                    string.Equals(a.ValidationStatus, sStatus, StringComparison.OrdinalIgnoreCase) ||
                    (sStatus == "confirmed" && (a.ValidationStatus == DetectedAnomaly.StatusConfirmed || a.ValidationStatus == "Confirmed")) ||
                    (sStatus == "rejected" && (a.ValidationStatus == DetectedAnomaly.StatusRejected || a.ValidationStatus == "Rejected")) ||
                    (sStatus == "resolved" && (a.ValidationStatus == "Resolved" || a.ValidationStatus == "resolved"))
                ).ToList();
            }
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLowerInvariant();
            allAnomalies = allAnomalies.Where(a =>
                (a.Category?.CategoryName != null && a.Category.CategoryName.ToLowerInvariant().Contains(s)) ||
                (a.Category?.CategoryCode != null && a.Category.CategoryCode.ToLowerInvariant().Contains(s)) ||
                (a.Tower?.TowerCode != null && a.Tower.TowerCode.ToLowerInvariant().Contains(s)) ||
                (a.TowerId != null && a.TowerId.Value.ToString().Contains(s)) ||
                (a.Media?.Mission?.MissionCode != null && a.Media.Mission.MissionCode.ToLowerInvariant().Contains(s)) ||
                (a.Media?.Mission?.Title != null && a.Media.Mission.Title.ToLowerInvariant().Contains(s)) ||
                a.Id.ToString().ToLowerInvariant().Contains(s)
            ).ToList();
        }

        var totalCount = allAnomalies.Count;
        var totalPages = (int)Math.Ceiling((double)totalCount / pageSize);
        var pagedItems = allAnomalies
            .Skip((pageIndex - 1) * pageSize)
            .Take(pageSize)
            .Select(a => new
            {
                id = a.Id.ToString(),
                mediaUrl = a.ImageUrl ?? a.CropUrl ?? a.Media?.FileUrl ?? string.Empty,
                imageUrl = a.ImageUrl,
                cropUrl = a.CropUrl,
                latitude = a.Location?.Y,
                longitude = a.Location?.X,
                timestampSeconds = a.FrameTimeSeconds,
                towerId = a.TowerId,
                towerCode = a.Tower?.TowerCode ?? string.Empty,
                missionId = a.Media?.MissionId,
                missionCode = a.Media?.Mission?.MissionCode ?? string.Empty,
                missionName = a.Media?.Mission?.Title ?? string.Empty,
                categoryName = a.Category?.CategoryName ?? string.Empty,
                categoryCode = a.Category?.CategoryCode ?? string.Empty,
                boundingBox = a.BoundingBox,
                confidenceScore = a.ConfidenceScore,
                validationStatus = string.IsNullOrWhiteSpace(a.ValidationStatus) ? DetectedAnomaly.StatusInReview : a.ValidationStatus,
                analystNotes = a.AnalystNotes,
                aiModelName = a.GetAiSource(),
                aiSource = a.GetAiSource(),
                analysisRunId = a.AnalysisRunId,
                supersededById = a.SupersededById,
                createdAt = a.CreatedAt.ToString("o"),
                severity = a.Category?.SeverityWeight ?? 0,
                isEmergency = a.Category?.IsEmergencyClass == true,
                priority = DefectPriority(a)
            })
            .ToList();

        return Ok(new ApiResponse(true, "Anomalies retrieved successfully.", new
        {
            items = pagedItems,
            totalCount,
            pageIndex,
            pageSize,
            totalPages
        }));
    }

    /// <summary>
    /// Lấy danh sách các anomaly/phát hiện đang chờ thẩm định (Pending validation)
    /// </summary>
    [HttpGet("pending")]
    [Authorize(Roles = UserRoles.AdminManagerAnalyst)]
    public async Task<IActionResult> GetPendingAnomalies(
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 12,
        [FromQuery] string? search = null,
        CancellationToken cancellationToken = default)
    {
        if (pageIndex < 1) pageIndex = 1;
        if (pageSize < 1) pageSize = 12;

        // Analyst thấy defect chờ duyệt của nhiệm vụ được giao hoặc thuộc vùng của mình (lọc trong SQL).
        var anomalies = await _anomalyRepository.GetPendingWithDetailsAsync(await _accessPolicy.GetVisibilityAsync());

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLowerInvariant();
            anomalies = anomalies.Where(a =>
                (a.Category?.CategoryName != null && a.Category.CategoryName.ToLowerInvariant().Contains(s)) ||
                (a.Category?.CategoryCode != null && a.Category.CategoryCode.ToLowerInvariant().Contains(s)) ||
                (a.Tower?.TowerCode != null && a.Tower.TowerCode.ToLowerInvariant().Contains(s)) ||
                (a.TowerId != null && a.TowerId.Value.ToString().Contains(s)) ||
                (a.Media?.Mission?.MissionCode != null && a.Media.Mission.MissionCode.ToLowerInvariant().Contains(s)) ||
                (a.Media?.Mission?.Title != null && a.Media.Mission.Title.ToLowerInvariant().Contains(s))
            ).ToList();
        }

        var totalCount = anomalies.Count;
        var totalPages = (int)Math.Ceiling((double)totalCount / pageSize);
        var pagedItems = anomalies
            .Skip((pageIndex - 1) * pageSize)
            .Take(pageSize)
            .Select(a => new
            {
                id = a.Id.ToString(),
                mediaUrl = a.ImageUrl ?? a.CropUrl ?? a.Media?.FileUrl ?? string.Empty,
                imageUrl = a.ImageUrl,
                cropUrl = a.CropUrl,
                latitude = a.Location?.Y,
                longitude = a.Location?.X,
                timestampSeconds = a.FrameTimeSeconds,
                towerId = a.TowerId,
                towerCode = a.Tower?.TowerCode ?? string.Empty,
                missionId = a.Media?.MissionId,
                missionCode = a.Media?.Mission?.MissionCode ?? string.Empty,
                missionName = a.Media?.Mission?.Title ?? string.Empty,
                categoryName = a.Category?.CategoryName ?? string.Empty,
                categoryCode = a.Category?.CategoryCode ?? string.Empty,
                boundingBox = a.BoundingBox,
                confidenceScore = a.ConfidenceScore,
                validationStatus = string.IsNullOrWhiteSpace(a.ValidationStatus) ? DetectedAnomaly.StatusInReview : a.ValidationStatus,
                analystNotes = a.AnalystNotes,
                aiModelName = a.GetAiSource(),
                aiSource = a.GetAiSource(),
                analysisRunId = a.AnalysisRunId,
                supersededById = a.SupersededById,
                createdAt = a.CreatedAt.ToString("o"),
                severity = a.Category?.SeverityWeight ?? 0,
                isEmergency = a.Category?.IsEmergencyClass == true,
                priority = DefectPriority(a)
            })
            .ToList();

        return Ok(new ApiResponse(true, "Pending anomalies retrieved successfully.", new
        {
            items = pagedItems,
            totalCount,
            pageIndex,
            pageSize,
            totalPages
        }));
    }

    /// <summary>
    /// Thẩm định anomaly (Xác nhận Confirmed hoặc Bác bỏ Rejected) — chuẩn hóa cùng một luồng với ReviewMissionAiDetection
    /// </summary>
    [HttpPut("{id:guid}/validate")]
    // Duyệt defect: Analyst và SystemAdmin (spec §4).
    [Authorize(Roles = UserRoles.AdminAnalyst)]
    public async Task<IActionResult> ValidateAnomaly(
        [FromRoute] Guid id,
        [FromBody] AnomalyValidateRequestDto request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _mediator.Send(new ReviewMissionAiDetectionCommand
            {
                MissionId = Guid.Empty,
                DetectionId = id,
                Decision = request.Status,
                Notes = request.AnalystNotes,
                AnalystFeedbackJson = request.AnalystFeedbackJson,
                OverrideSeverity = request.OverrideSeverity,
                TowerId = request.TowerId
            }, cancellationToken);

            return Ok(new ApiResponse(true, "Anomaly validated successfully.", result));
        }
        catch (KeyNotFoundException)
        {
            return NotFound(new ApiResponse(false, $"Anomaly with ID {id} was not found.", ErrorCode: "NOT_FOUND"));
        }
    }

    // Mức ưu tiên hiển thị của sự cố, cùng luật với phiếu bảo trì tự sinh khi xác nhận (khẩn → Emergency, còn lại → High).
    private static string DefectPriority(DetectedAnomaly anomaly) =>
        anomaly.IsEmergencySeverity() ? MaintenanceTicket.PriorityEmergency : MaintenanceTicket.PriorityHigh;
}

public record AssignAnomalyTowerRequest(Guid TowerId);

public record AnomalyValidateRequestDto(
    string Status,
    string? AnalystNotes = null,
    string? AnalystFeedbackJson = null,
    string? OverrideSeverity = null,
    Guid? TowerId = null
);
