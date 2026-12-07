using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Asp.Versioning;
using MediatR;
using UavPms.OperationsService.Application.Features.Regions.Commands.CreateRegion;
using UavPms.OperationsService.Application.Features.Regions.Commands.UpdateRegion;
using UavPms.OperationsService.Application.Features.Regions.Commands.DeleteRegion;
using UavPms.OperationsService.Application.Features.Regions.Queries.GetRegions;
using UavPms.OperationsService.Application.Features.Regions.Queries.GetRegionById;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.API.Controllers;

[ApiController]
[Route("api/v{version:apiVersion}/regions")]
[ApiVersion("1.0")]
[Authorize(Roles = UserRoles.AllAuthenticatedRoles)]
public class RegionController : ControllerBase
{
    private readonly ISender _mediator;

    public RegionController(ISender mediator)
    {
        _mediator = mediator;
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetPaged([FromQuery] int page = 1, [FromQuery] int pageSize = 10, [FromQuery] string? search = null)
    {
        var query = new GetRegionsQuery(page, pageSize, search);
        var result = await _mediator.Send(query);
        return Ok(new ApiResponse(true, "Lấy danh sách vùng miền thành công.", result));
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(Guid id)
    {
        var query = new GetRegionByIdQuery(id);
        var result = await _mediator.Send(query);
        return Ok(new ApiResponse(true, "Lấy thông tin vùng miền thành công.", result));
    }

    [HttpPost]
    // Tạo vùng (dữ liệu nền) chỉ SystemAdmin; Manager chỉ sửa thông tin vùng trong phạm vi của mình.
    [Authorize(Roles = UserRoles.SystemAdmin)]
    public async Task<IActionResult> Create([FromBody] CreateRegionRequest request)
    {
        var command = new CreateRegionCommand(request.Code ?? string.Empty, request.ResolvedName);
        var result = await _mediator.Send(command);
        return CreatedAtAction(nameof(GetById), new { id = result.Id }, new ApiResponse(true, "Tạo vùng miền thành công.", result));
    }

    [HttpPut("{id:guid}")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateRegionRequest request)
    {
        var command = new UpdateRegionCommand(id, request.Code ?? string.Empty, request.ResolvedName);
        var result = await _mediator.Send(command);
        return Ok(new ApiResponse(true, "Cập nhật vùng miền thành công.", result));
    }

    [HttpDelete("{id:guid}")]
    // Xóa vùng (cột, nhiệm vụ, phạm vi user gắn vào) chỉ SystemAdmin.
    [Authorize(Roles = UserRoles.SystemAdmin)]
    public async Task<IActionResult> Delete(Guid id)
    {
        var command = new DeleteRegionCommand(id);
        await _mediator.Send(command);
        return Ok(new ApiResponse(true, "Xóa vùng miền thành công."));
    }
}

// ==========================================
// CÁC REQUEST DTO KHAI BÁO Ở CUỐI FILE CONTROLLER
// ==========================================

// FE gửi cả `name` lẫn `regionName`; client cũ chỉ gửi `regionName`.
public record CreateRegionRequest(string? Code, string? Name, string? RegionName)
{
    public string ResolvedName => Name ?? RegionName ?? string.Empty;
}

public record UpdateRegionRequest(string? Code, string? Name, string? RegionName)
{
    public string ResolvedName => Name ?? RegionName ?? string.Empty;
}
