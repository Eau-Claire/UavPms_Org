using System;
using System.Threading;
using System.Threading.Tasks;
using Asp.Versioning;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using UavPms.AIInspectionService.Application.Features.MediaReview;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.AIInspectionService.API.Controllers;

/// <summary>
/// Quy trình Analyst thẩm định độc lập với AI: xác nhận sạch, cắt frame video và tạo lỗi thủ công (BE-REQ-205).
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/missions/{missionId:guid}/media")]
[Authorize(Roles = UserRoles.AdminAnalyst)]
public class MissionMediaReviewController : ControllerBase
{
    private readonly ISender _mediator;

    public MissionMediaReviewController(ISender mediator)
    {
        _mediator = mediator;
    }

    /// <summary>Đánh dấu media đã kiểm tra và không còn khuyết tật chưa bác bỏ.</summary>
    [HttpPost("{mediaId:guid}/mark-clean")]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> MarkClean(
        Guid missionId,
        Guid mediaId,
        CancellationToken cancellationToken = default)
    {
        var result = await _mediator.Send(new MarkMediaCleanCommand(missionId, mediaId), cancellationToken);
        return Ok(new ApiResponse(true, "Media marked as clean.", result));
    }

    /// <summary>Lưu ảnh frame cắt thủ công từ video gốc của Mission (không đẩy FastAPI).</summary>
    [HttpPost("{mediaId:guid}/captured-frames")]
    [Consumes("multipart/form-data")]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateCapturedFrame(
        Guid missionId,
        Guid mediaId,
        IFormFile file,
        [FromForm] double timestampSeconds,
        CancellationToken cancellationToken = default)
    {
        var result = await _mediator.Send(new CreateCapturedFrameCommand(
            missionId,
            mediaId,
            timestampSeconds,
            file?.FileName ?? string.Empty,
            file?.ContentType ?? string.Empty,
            file?.Length ?? 0,
            () => file?.OpenReadStream() ?? System.IO.Stream.Null), cancellationToken);

        return StatusCode(StatusCodes.Status201Created, new ApiResponse(true, "Captured frame saved successfully.", result));
    }

    /// <summary>Tạo lỗi thủ công trên media/frame cắt, chốt thẳng Confirmed và sinh phiếu bảo trì Open.</summary>
    [HttpPost("{mediaId:guid}/manual-anomalies")]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateManualAnomaly(
        Guid missionId,
        Guid mediaId,
        [FromBody] CreateManualAnomalyRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await _mediator.Send(new CreateManualAnomalyCommand(
            missionId,
            mediaId,
            request.TargetAssetType,
            request.TowerId,
            request.SpanId,
            request.CategoryCode,
            request.Severity,
            request.Description,
            request.BoundingBox), cancellationToken);

        return StatusCode(StatusCodes.Status201Created, new ApiResponse(true, "Manual anomaly created and confirmed.", result));
    }
}
