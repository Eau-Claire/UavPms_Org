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
using UavPms.Shared.Contracts.Settings;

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
    private readonly IMediaUrlSigner _urlSigner;

    public AnomaliesController(
        IAnomalyRepository anomalyRepository,
        ISender mediator,
        IMissionAccessPolicy accessPolicy,
        IMediaUrlSigner? urlSigner = null)
    {
        _anomalyRepository = anomalyRepository;
        _mediator = mediator;
        _accessPolicy = accessPolicy;
        _urlSigner = urlSigner ?? NoOpMediaUrlSigner.Instance;
    }

    /// <summary>
    /// Gán tài sản Tower XOR Span cho bất thường (bắt buộc trước khi xác nhận)
    /// </summary>
    [HttpPut("{id:guid}/tower")]
    [Authorize(Roles = UserRoles.AdminAnalyst)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AssignTower(
        [FromRoute] Guid id,
        [FromBody] AssignAnomalyTowerRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await _mediator.Send(
            new AssignAnomalyTowerCommand(id, request.TowerId, request.TargetAssetType, request.SpanId),
            cancellationToken);
        return Ok(new ApiResponse(true, "Asset assigned to anomaly.", result));
    }

    /// <summary>
    /// Gợi ý cột điện gần nhất theo vị trí GPS của bất thường (hoặc vị trí chụp của media)
    /// </summary>
    [HttpGet("{id:guid}/tower-suggestions")]
    [Authorize(Roles = UserRoles.AdminManagerAnalyst)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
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
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> GetAnomalyById([FromRoute] Guid id, CancellationToken cancellationToken = default)
    {
        var a = await _anomalyRepository.GetByIdWithDetailAsync(id);
        if (a == null)
            return NotFound(new ApiResponse(false, $"Anomaly with ID {id} was not found.", ErrorCode: "NOT_FOUND"));

        var canView = a.ReportedById.HasValue && a.Media?.Mission == null
            ? await _accessPolicy.CanAccessAnomalyAsync(a, requireReviewPermission: false)
            : await _accessPolicy.CanViewAsync(a.Media?.Mission);
        if (!canView)
            return NotFound(new ApiResponse(false, $"Anomaly with ID {id} was not found.", ErrorCode: "NOT_FOUND"));
        return Ok(new ApiResponse(true, "Anomaly retrieved successfully.", MapAnomalyPayload(a)));
    }

    /// <summary>
    /// Lấy danh sách các anomaly/phát hiện với bộ lọc trạng thái (All, Pending, Confirmed, Rejected, Resolved)
    /// </summary>
    [HttpGet]
    [Authorize(Roles = UserRoles.AllAuthenticatedRoles)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetAnomalies(
        [FromQuery] int? page = null,
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 12,
        [FromQuery] string? status = null,
        [FromQuery] string? search = null,
        CancellationToken cancellationToken = default)
    {
        // C-05: `page` 1-based la chuan; `pageIndex` giu lai lam alias cho FE cu (W-11).
        pageIndex = page ?? pageIndex;
        if (pageIndex < 1) pageIndex = 1;
        if (pageSize < 1) pageSize = 12;
        if (pageSize > PagingDefaults.MaxPageSize)
            return BadRequest(new ApiResponse(false, PagingDefaults.MaxPageSizeMessage, ErrorCode: "VALIDATION_ERROR"));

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
                    (sStatus == "confirmed" && a.ValidationStatus == DetectedAnomaly.StatusConfirmed) ||
                    (sStatus == "rejected" && a.ValidationStatus == DetectedAnomaly.StatusRejected) ||
                    (sStatus == "resolved" && a.ValidationStatus == DetectedAnomaly.StatusResolved)
                ).ToList();
            }
        }

        allAnomalies = FilterBySearch(allAnomalies, search);
        var totalCount = allAnomalies.Count;
        var totalPages = (int)Math.Ceiling((double)totalCount / pageSize);
        var pagedItems = allAnomalies
            .Skip((pageIndex - 1) * pageSize)
            .Take(pageSize)
            .Select(MapAnomalyPayload)
            .ToList();

        return Ok(new ApiResponse(true, "Anomalies retrieved successfully.", new
        {
            items = pagedItems,
            totalCount,
            page = pageIndex,
            pageIndex,
            pageSize,
            totalPages
        }));
    }

    /// <summary>
    /// Lấy danh sách các anomaly/phát hiện đang chờ thẩm định (Pending validation)
    /// </summary>
    [HttpGet("pending")]
    [Authorize(Roles = UserRoles.AllAuthenticatedRoles)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetPendingAnomalies(
        [FromQuery] int? page = null,
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 12,
        [FromQuery] string? search = null,
        CancellationToken cancellationToken = default)
    {
        // C-05: `page` 1-based la chuan; `pageIndex` giu lai lam alias cho FE cu (W-11).
        pageIndex = page ?? pageIndex;
        if (pageIndex < 1) pageIndex = 1;
        if (pageSize < 1) pageSize = 12;
        if (pageSize > PagingDefaults.MaxPageSize)
            return BadRequest(new ApiResponse(false, PagingDefaults.MaxPageSizeMessage, ErrorCode: "VALIDATION_ERROR"));

        var anomalies = await _anomalyRepository.GetPendingWithDetailsAsync(await _accessPolicy.GetVisibilityAsync());
        anomalies = FilterBySearch(anomalies, search);

        var totalCount = anomalies.Count;
        var totalPages = (int)Math.Ceiling((double)totalCount / pageSize);
        var pagedItems = anomalies
            .Skip((pageIndex - 1) * pageSize)
            .Take(pageSize)
            .Select(MapAnomalyPayload)
            .ToList();

        return Ok(new ApiResponse(true, "Pending anomalies retrieved successfully.", new
        {
            items = pagedItems,
            totalCount,
            page = pageIndex,
            pageIndex,
            pageSize,
            totalPages
        }));
    }

    /// <summary>
    /// Thẩm định anomaly (Xác nhận Confirmed hoặc Bác bỏ Rejected) — chuẩn hóa cùng một luồng với ReviewMissionAiDetection
    /// </summary>
    [HttpPut("{id:guid}/validate")]
    [Authorize(Roles = UserRoles.AdminAnalyst)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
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
                TargetAssetType = request.TargetAssetType,
                TowerId = request.TowerId,
                SpanId = request.SpanId
            }, cancellationToken);

            return Ok(new ApiResponse(true, "Anomaly validated successfully.", result));
        }
        catch (KeyNotFoundException)
        {
            return NotFound(new ApiResponse(false, $"Anomaly with ID {id} was not found.", ErrorCode: "NOT_FOUND"));
        }
    }

    private static IReadOnlyList<DetectedAnomaly> FilterBySearch(IReadOnlyList<DetectedAnomaly> items, string? search)
    {
        if (string.IsNullOrWhiteSpace(search))
            return items;

        var s = search.Trim().ToLowerInvariant();
        return items.Where(a =>
            (a.Category?.CategoryName != null && a.Category.CategoryName.ToLowerInvariant().Contains(s)) ||
            (a.Category?.CategoryCode != null && a.Category.CategoryCode.ToLowerInvariant().Contains(s)) ||
            (a.Tower?.TowerCode != null && a.Tower.TowerCode.ToLowerInvariant().Contains(s)) ||
            (a.Span?.SpanCode != null && a.Span.SpanCode.ToLowerInvariant().Contains(s)) ||
            (a.TowerId != null && a.TowerId.Value.ToString().Contains(s)) ||
            (a.Media?.Mission?.MissionCode != null && a.Media.Mission.MissionCode.ToLowerInvariant().Contains(s)) ||
            (a.Media?.Mission?.Title != null && a.Media.Mission.Title.ToLowerInvariant().Contains(s)) ||
            (a.Description != null && a.Description.ToLowerInvariant().Contains(s)) ||
            a.Id.ToString().ToLowerInvariant().Contains(s)
        ).ToList();
    }

    private object MapAnomalyPayload(DetectedAnomaly a)
    {
        var mediaItems = a.AnomalyMedia
            .Where(am => !am.IsDeleted && am.Media != null)
            .OrderBy(am => am.DisplayOrder)
            .Select(am => new
            {
                mediaId = am.MediaId,
                fileUrl = _urlSigner.Sign(am.Media!.FileUrl) ?? am.Media!.FileUrl,
                mediaType = am.Media.MediaType,
                source = am.Media.Source,
                displayOrder = am.DisplayOrder
            })
            .ToList();

        var imageUrl = _urlSigner.Sign(a.ImageUrl);
        var cropUrl = _urlSigner.Sign(a.CropUrl);
        var mediaFileUrl = _urlSigner.Sign(a.Media?.FileUrl);
        var primaryMediaUrl = imageUrl
            ?? cropUrl
            ?? mediaFileUrl
            ?? mediaItems.FirstOrDefault()?.fileUrl
            ?? string.Empty;

        return new
        {
            id = a.Id.ToString(),
            mediaUrl = primaryMediaUrl,
            imageUrl,
            cropUrl,
            latitude = a.Location?.Y,
            longitude = a.Location?.X,
            timestampSeconds = a.FrameTimeSeconds,
            targetAssetType = a.TargetAssetType ?? (a.SpanId.HasValue ? DetectedAnomaly.AssetTypeSpan : (a.TowerId.HasValue ? DetectedAnomaly.AssetTypeTower : null)),
            towerId = a.TowerId,
            towerCode = a.Tower?.TowerCode ?? string.Empty,
            spanId = a.SpanId,
            spanCode = a.Span?.SpanCode ?? string.Empty,
            sourceTicketId = a.SourceTicketId,
            reportedById = a.ReportedById,
            reportedByName = a.ReportedBy?.FullName,
            description = a.Description,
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
            severityLevel = a.Severity,
            isEmergency = a.IsEmergencySeverity(),
            priority = DefectPriority(a),
            mediaItems
        };
    }

    private static string DefectPriority(DetectedAnomaly anomaly) =>
        anomaly.IsEmergencySeverity() ? MaintenanceTicket.PriorityEmergency : MaintenanceTicket.PriorityHigh;
}

public record AssignAnomalyTowerRequest(Guid? TowerId = null, string? TargetAssetType = null, Guid? SpanId = null);

public record AnomalyValidateRequestDto(
    string Status,
    string? AnalystNotes = null,
    string? AnalystFeedbackJson = null,
    string? OverrideSeverity = null,
    Guid? TowerId = null,
    string? TargetAssetType = null,
    Guid? SpanId = null
);
