using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Asp.Versioning;
using MediatR;
using UavPms.OperationsService.Application.Features.Reports.Commands;
using UavPms.OperationsService.Application.Common.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using UavPms.OperationsService.Application.Features.Reports.Queries.DownloadReport;
using UavPms.OperationsService.Application.Features.Reports.Queries.GetReportById;
using UavPms.OperationsService.Application.Features.Reports.Queries.GetReportsPaged;
using UavPms.OperationsService.Application.Features.Reports.Queries.GetReportStatistics;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.API.Controllers;

[ApiController]
[Route("api/v{version:apiVersion}/reports")]
[ApiVersion("1.0")]
[Authorize(Roles = UserRoles.AdminAndManager)]
[ProducesResponseType(typeof(ApiResponse), 400)]
[ProducesResponseType(typeof(ApiResponse), 401)]
[ProducesResponseType(typeof(ApiResponse), 403)]
[ProducesResponseType(typeof(ApiResponse), 404)]
public class ReportController : ControllerBase
{
    private readonly ISender _mediator;

    public ReportController(ISender mediator)
    {
        _mediator = mediator;
    }

    /// <summary>
    /// Lấy danh sách báo cáo có hỗ trợ phân trang, tìm kiếm và bộ lọc server-side.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse), 200)]
    public async Task<IActionResult> GetPaged(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string? type = null,
        [FromQuery] string? status = null,
        [FromQuery] Guid? regionId = null,
        [FromQuery] string? search = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortOrder = null,
        [FromQuery] Guid? sourceId = null)
    {
        var query = new GetReportsPagedQuery(
            page,
            pageSize,
            type,
            status,
            regionId,
            search,
            sortBy,
            sortOrder,
            sourceId
        );
        var result = await _mediator.Send(query);
        return Ok(new ApiResponse(true, "Lấy danh sách báo cáo thành công.", result));
    }

    /// <summary>
    /// Lấy số liệu thống kê tổng hợp báo cáo theo loại và trạng thái.
    /// </summary>
    [HttpGet("statistics")]
    [ProducesResponseType(typeof(ApiResponse), 200)]
    public async Task<IActionResult> GetStatistics(
        [FromQuery] DateTimeOffset? from = null,
        [FromQuery] DateTimeOffset? to = null,
        [FromQuery] string? period = null)
    {
        var query = new GetReportStatisticsQuery(from, to, period);
        var result = await _mediator.Send(query);
        return Ok(new ApiResponse(true, "Lấy thống kê báo cáo thành công.", result));
    }

    /// <summary>
    /// Lấy thông tin chi tiết một báo cáo theo ID.
    /// </summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse), 200)]
    public async Task<IActionResult> GetById(Guid id)
    {
        var query = new GetReportByIdQuery(id);
        var result = await _mediator.Send(query);
        return Ok(new ApiResponse(true, "Lấy thông tin báo cáo thành công.", result));
    }

    /// <summary>Tạo phiên bản mới cho biên bản nhiệm vụ đã hoàn tất.</summary>
    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse), 201)]
    [ProducesResponseType(typeof(ApiResponse), 409)]
    public async Task<IActionResult> Create([FromBody] CreateReportRequest request)
    {
        if (string.Equals(request.Type, "ClosedTicket", StringComparison.OrdinalIgnoreCase))
            throw new BusinessRuleException(ConflictErrorCodes.ReportReadOnly, "Biên bản nghiệm thu chỉ được sinh khi đóng phiếu.");
        if (!string.Equals(request.Type, "MissionAudit", StringComparison.OrdinalIgnoreCase))
            throw new BusinessRuleException("REPORT_TYPE_UNSUPPORTED", "Chỉ nhiệm vụ đã hoàn tất có thể tạo phiên bản mới.");
        if (!request.MissionId.HasValue || request.RegionId.HasValue || request.MissionIds?.Count > 0)
            throw new BusinessRuleException("REPORT_SOURCE_REQUIRED", "Chỉ nhận một mã nhiệm vụ; hệ thống tự xác định vùng.");
        var result = await _mediator.Send(new CreateMissionReportRevision(request.MissionId.Value));
        return CreatedAtAction(nameof(GetById), new { id = result.Id }, new ApiResponse(true, "Đã tạo phiên bản biên bản mới.", result));
    }

    /// <summary>Giữ route tương thích; báo cáo hiện là tài liệu chỉ đọc.</summary>
    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse), 409)]
    public Task<IActionResult> Update(Guid id, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] UpdateReportRequest? request) => DenyWriteAsync(id);

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse), 409)]
    public Task<IActionResult> Delete(Guid id) => DenyWriteAsync(id);

    [HttpPut("{id:guid}/submit")]
    [ProducesResponseType(typeof(ApiResponse), 409)]
    public Task<IActionResult> Submit(Guid id) => DenyWriteAsync(id);

    [HttpPut("{id:guid}/approve")]
    [ProducesResponseType(typeof(ApiResponse), 409)]
    public Task<IActionResult> Approve(Guid id) => DenyWriteAsync(id);

    [HttpPut("{id:guid}/reject")]
    [ProducesResponseType(typeof(ApiResponse), 409)]
    public Task<IActionResult> Reject(Guid id, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RejectReportRequest? request) => DenyWriteAsync(id);

    private async Task<IActionResult> DenyWriteAsync(Guid id)
    {
        await _mediator.Send(new DenyReportMutation(id));
        return Conflict(new ApiResponse(false, "Báo cáo chỉ đọc."));
    }

    /// <summary>Phát hành PDF từ JSON cố định. Gọi lại trả đúng bản đã phát hành.</summary>
    [HttpPost("{id:guid}/generate")]
    [ProducesResponseType(typeof(FileStreamResult), 200, "application/pdf")]
    [ProducesResponseType(typeof(ApiResponse), 409)]
    public Task<IActionResult> Generate(Guid id, [FromQuery] string format = "pdf") => SendPdfAsync(id, format, true);

    /// <summary>Tải PDF đã phát hành. Biên bản V3 chưa phát hành trả 409.</summary>
    [HttpGet("{id:guid}/download")]
    [ProducesResponseType(typeof(FileStreamResult), 200, "application/pdf")]
    [ProducesResponseType(typeof(ApiResponse), 409)]
    public Task<IActionResult> Download(Guid id, [FromQuery] string format = "pdf") => SendPdfAsync(id, format, false);

    private async Task<IActionResult> SendPdfAsync(Guid id, string format, bool generate)
    {
        var result = await _mediator.Send(new DownloadReportQuery(id, format, generate));
        return File(result.FileStream, result.ContentType, result.FileName);
    }
}

public record CreateReportRequest(
    string? Title = null,
    string? Type = null,
    Guid? RegionId = null,
    List<Guid>? MissionIds = null,
    string? Description = null,
    DateTimeOffset? DateFrom = null,
    DateTimeOffset? DateTo = null,
    Guid? MissionId = null
);

public record UpdateReportRequest(
    string? Title = null,
    string? Description = null,
    Guid? RegionId = null,
    List<Guid>? MissionIds = null,
    DateTimeOffset? DateFrom = null,
    DateTimeOffset? DateTo = null
);

public record RejectReportRequest(string? Reason = null);