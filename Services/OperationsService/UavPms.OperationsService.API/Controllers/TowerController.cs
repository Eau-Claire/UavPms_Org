using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Asp.Versioning;
using MediatR;
using NetTopologySuite;
using NetTopologySuite.Geometries;
using UavPms.OperationsService.Application.Features.Towers.Commands;
using UavPms.OperationsService.Application.Features.Towers.Queries;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.API.Controllers;

/// <summary>
/// Cột điện: gắn khu vực và tuyến dây 110kV (Region → TransmissionLine → Tower &amp; Span).
/// </summary>
[ApiController]
[Route("api/v{version:apiVersion}/towers")]
[ApiVersion("1.0")]
[Authorize(Roles = UserRoles.AllAuthenticatedRoles)]
public class TowerController : ControllerBase
{
    private readonly ISender _mediator;

    public TowerController(ISender mediator)
    {
        _mediator = mediator;
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetPaged(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] Guid? regionId = null,
        [FromQuery] string? search = null,
        [FromQuery] Guid? transmissionLineId = null,
        [FromQuery] bool? isActive = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortOrder = null,
        [FromQuery] bool includeInactive = false)
    {
        var result = await _mediator.Send(new GetTowersQuery(
            page, pageSize, regionId, search, transmissionLineId, isActive, sortBy, sortOrder, includeInactive));
        return Ok(new ApiResponse(true, "Lấy danh sách cột điện thành công.", result));
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(Guid id)
    {
        var result = await _mediator.Send(new GetTowerByIdQuery(id));
        return Ok(new ApiResponse(true, "Lấy thông tin cột điện thành công.", result));
    }

    /// <summary>
    /// Trang chi tiết cột điện: danh sách bất thường (detected_anomalies) và lịch sử bảo trì, có phân trang,
    /// lọc theo validationStatus (bất thường) và khoảng thời gian tạo, kèm thống kê của cột.
    /// </summary>
    [HttpGet("{id:guid}/history")]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetHistory(
        Guid id,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? validationStatus = null,
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null)
    {
        var result = await _mediator.Send(new GetTowerHistoryQuery(id, page, pageSize, validationStatus, from, to));
        return Ok(new ApiResponse(true, "Lấy lịch sử cột điện thành công.", result));
    }

    [HttpPost("spatial-query")]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SpatialQuery([FromBody] SpatialQueryRequest request)
    {
        if (!TryCreatePolygon(request.Geometry, out var polygon, out var error))
        {
            return BadRequest(new ApiResponse(false, error));
        }

        var result = await _mediator.Send(new SpatialTowerQuery(
            polygon!,
            request.Filters?.RegionId,
            request.Filters?.TransmissionLineId));
        return Ok(new ApiResponse(true, "Spatial towers retrieved successfully.", result));
    }

    [HttpPost]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create([FromBody] CreateTowerRequest request)
    {
        var result = await _mediator.Send(new CreateTowerCommand(
            request.RegionId,
            request.TransmissionLineId,
            request.TowerCode,
            request.TowerType,
            request.Address,
            request.Latitude,
            request.Longitude,
            request.SequenceOrder,
            request.IsActive));
        return CreatedAtAction(nameof(GetById), new { id = result.Id }, new ApiResponse(true, "Tạo cột điện thành công.", result));
    }

    [HttpPut("{id:guid}")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateTowerRequest request)
    {
        var result = await _mediator.Send(new UpdateTowerCommand(
            id,
            request.RegionId,
            request.TransmissionLineId,
            request.TowerCode,
            request.TowerType,
            request.Address,
            request.Latitude,
            request.Longitude,
            request.SequenceOrder,
            request.IsActive));
        return Ok(new ApiResponse(true, "Cập nhật cột điện thành công.", result));
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Delete(Guid id)
    {
        await _mediator.Send(new DeleteTowerCommand(id));
        return Ok(new ApiResponse(true, "Đã ngừng hoạt động cột điện (deprecated, dùng PUT/PATCH isActive)."));
    }

    /// <summary>
    /// Nhập cột điện từ Excel hoặc CSV 7 cột: TransmissionLineCode, TowerCode, Latitude, Longitude, TowerType, Address, SequenceOrder.
    /// </summary>
    [HttpPost("import")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Import(IFormFile file)
    {
        if (file == null || file.Length == 0)
        {
            return BadRequest(new ApiResponse(false, "Vui lòng chọn tệp Excel hoặc CSV hợp lệ."));
        }

        using var stream = file.OpenReadStream();
        var result = await _mediator.Send(new ImportTowersCommand(stream, file.FileName));
        return Ok(new ApiResponse(true, "Nhập dữ liệu cột điện hàng loạt thành công.", result));
    }

    private static bool TryCreatePolygon(GeoJsonGeometry? geometry, out Polygon? polygon, out string error)
    {
        polygon = null;
        error = "INVALID_GEOMETRY";

        if (geometry is null || !string.Equals(geometry.Type, "Polygon", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (geometry.Coordinates.Length == 0 || geometry.Coordinates[0].Length < 4)
        {
            return false;
        }

        var shell = geometry.Coordinates[0]
            .Select(point => point.Length >= 2 ? new Coordinate(point[0], point[1]) : null)
            .ToArray();

        if (shell.Any(point => point is null))
        {
            return false;
        }

        var coordinates = shell.Select(point => point!).ToList();
        if (!coordinates[0].Equals2D(coordinates[^1])) return false;

        if (coordinates.Any(c => c.X is < -180 or > 180 || c.Y is < -90 or > 90)) return false;

        var geometryFactory = NtsGeometryServices.Instance.CreateGeometryFactory(srid: 4326);
        polygon = geometryFactory.CreatePolygon(coordinates.ToArray());
        if (!polygon.IsValid || polygon.IsEmpty)
        {
            polygon = null;
            return false;
        }

        error = string.Empty;
        return true;
    }
}

// ==========================================
// CÁC REQUEST DTO KHAI BÁO Ở CUỐI FILE CONTROLLER
// ==========================================

public record CreateTowerRequest(
    Guid RegionId,
    string TowerCode,
    double Latitude,
    double Longitude,
    Guid TransmissionLineId = default,
    string? TowerType = null,
    string? Address = null,
    int SequenceOrder = 1,
    bool IsActive = true
);

public record UpdateTowerRequest(
    Guid RegionId,
    string TowerCode,
    double Latitude,
    double Longitude,
    Guid TransmissionLineId = default,
    string? TowerType = null,
    string? Address = null,
    int SequenceOrder = 1,
    bool IsActive = true
);

public record SpatialQueryRequest(GeoJsonGeometry? Geometry, SpatialQueryFilters? Filters = null);
public record SpatialQueryFilters(Guid? RegionId, Guid? TransmissionLineId = null);
public record GeoJsonGeometry(string Type, double[][][] Coordinates);
