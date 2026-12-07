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
using UavPms.AIInspectionService.Application.Features.FieldReports;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.AIInspectionService.API.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/field-reports")]
[Authorize]
public class FieldReportsController : ControllerBase
{
    private readonly ISender _mediator;

    public FieldReportsController(ISender mediator)
    {
        _mediator = mediator;
    }

    /// <summary>
    /// Tạo báo lỗi hiện trường (Inspector/Technician trong UserGeographicScopes trực tiếp; không GPS, không đẩy FastAPI).
    /// </summary>
    [HttpPost]
    [Authorize(Roles = UserRoles.AdminInspectorTechnician)]
    [Consumes("multipart/form-data")]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CreateFieldReport(
        [FromForm] CreateFieldReportFormRequest request,
        CancellationToken cancellationToken = default)
    {
        var files = (request.Files ?? new List<IFormFile>())
            .Select(f => new FieldReportUploadedFile(f.FileName, f.ContentType, f.Length, f.OpenReadStream))
            .ToList();

        var result = await _mediator.Send(new CreateFieldReportCommand(
            request.TargetAssetType,
            request.TowerId,
            request.SpanId,
            request.CategoryCode,
            request.Severity,
            request.Description,
            request.SourceTicketId,
            files), cancellationToken);

        return StatusCode(StatusCodes.Status201Created, new ApiResponse(true, "Field report created successfully.", result));
    }

    /// <summary>
    /// Danh sách báo lỗi hiện trường theo phạm vi vùng trực tiếp (phân trang 1-based, mới nhất trước).
    /// </summary>
    [HttpGet]
    [Authorize(Roles = UserRoles.AllAuthenticatedRoles)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetFieldReports(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? status = null,
        [FromQuery] string? severity = null,
        [FromQuery] string? targetAssetType = null,
        [FromQuery] Guid? regionId = null,
        [FromQuery] string? search = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _mediator.Send(
            new GetFieldReportsQuery(page, pageSize, status, severity, targetAssetType, regionId, search),
            cancellationToken);
        return Ok(new ApiResponse(true, "Field reports retrieved successfully.", result));
    }
}

public class CreateFieldReportFormRequest
{
    [FromForm(Name = "targetAssetType")]
    public string TargetAssetType { get; set; } = string.Empty;

    [FromForm(Name = "towerId")]
    public Guid? TowerId { get; set; }

    [FromForm(Name = "spanId")]
    public Guid? SpanId { get; set; }

    [FromForm(Name = "categoryCode")]
    public string CategoryCode { get; set; } = string.Empty;

    [FromForm(Name = "severity")]
    public string Severity { get; set; } = FieldReportRules.SeverityNormal;

    [FromForm(Name = "description")]
    public string Description { get; set; } = string.Empty;

    [FromForm(Name = "sourceTicketId")]
    public Guid? SourceTicketId { get; set; }

    [FromForm(Name = "files")]
    public List<IFormFile>? Files { get; set; }
}
