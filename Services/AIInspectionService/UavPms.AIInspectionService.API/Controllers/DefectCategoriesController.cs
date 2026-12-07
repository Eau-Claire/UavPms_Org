using System.Threading;
using System.Threading.Tasks;
using Asp.Versioning;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using UavPms.AIInspectionService.Application.Features.DefectCategories;
using UavPms.AIInspectionService.Application.Features.FieldReports;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.AIInspectionService.API.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/defect-categories")]
[Authorize]
public class DefectCategoriesController : ControllerBase
{
    private readonly ISender _mediator;

    public DefectCategoriesController(ISender mediator)
    {
        _mediator = mediator;
    }

    /// <summary>
    /// Danh mục loại khuyết tật (5 class AI + mã OTHER dùng thủ công).
    /// </summary>
    [HttpGet]
    [Authorize(Roles = UserRoles.AllAuthenticatedRoles)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetDefectCategories(CancellationToken cancellationToken = default)
    {
        var result = await _mediator.Send(new GetDefectCategoriesQuery(), cancellationToken);
        return Ok(new ApiResponse(true, "Defect categories retrieved successfully.", result));
    }
}
