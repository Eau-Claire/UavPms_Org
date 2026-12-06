using System;
using System.Threading;
using System.Threading.Tasks;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using UavPms.OperationsService.Application.Features.Maintenance;
using UavPms.OperationsService.Application.Features.Maintenance.DTOs;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.API.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/maintenance/tickets")]
[Authorize]
public class MaintenanceTicketController : ControllerBase
{
    private readonly IMaintenanceTicketService _ticketService;

    public MaintenanceTicketController(IMaintenanceTicketService ticketService)
    {
        _ticketService = ticketService;
    }

    /// <summary>
    /// Tạo phiếu bảo trì mới (Chỉ dành cho Manager hoặc Admin; anomaly phải Confirmed và chưa có phiếu đang mở)
    /// </summary>
    [HttpPost]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateTicket([FromBody] CreateMaintenanceTicketRequest request, CancellationToken ct)
    {
        var result = await _ticketService.CreateTicketAsync(request, ct);
        return StatusCode(StatusCodes.Status201Created, new ApiResponse(true, "Maintenance ticket created successfully.", result));
    }

    /// <summary>
    /// Giao hoặc đổi kỹ thuật viên cho phiếu đang Open (Chỉ dành cho Manager hoặc Admin)
    /// </summary>
    [HttpPut("{id:guid}/assign")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AssignTechnician([FromRoute] Guid id, [FromBody] AssignTechnicianRequest request, CancellationToken ct)
    {
        var result = await _ticketService.AssignTechnicianAsync(id, request, ct);
        return Ok(new ApiResponse(true, "Technician assigned successfully.", result));
    }

    [HttpPut("{id:guid}/due-date")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ExtendDueDate([FromRoute] Guid id, [FromBody] ExtendTicketDueDateRequest request, CancellationToken ct)
    {
        var result = await _ticketService.ExtendDueDateAsync(id, request.DueDate, ct);
        return Ok(new ApiResponse(true, "Ticket due date extended successfully.", result));
    }

    /// <summary>
    /// Danh sách kỹ thuật viên đang hoạt động và số phiếu chưa đóng của từng người
    /// </summary>
    [HttpGet("technicians")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetTechnicians([FromQuery] Guid? ticketId, CancellationToken ct)
    {
        var result = await _ticketService.GetTechniciansAsync(ticketId, ct);
        return Ok(new ApiResponse(true, "Technicians retrieved successfully.", result));
    }

    /// <summary>
    /// Cập nhật trạng thái phiếu bảo trì (InProgress / PendingVerification / Rework / Closed / Cancelled)
    /// </summary>
    [HttpPut("{id:guid}/status")]
    [Authorize(Roles = UserRoles.AdminManagerTechnician)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateStatus([FromRoute] Guid id, [FromBody] UpdateTicketStatusRequest request, CancellationToken ct)
    {
        var result = await _ticketService.UpdateTicketStatusAsync(id, request, ct);
        return Ok(new ApiResponse(true, "Maintenance ticket status updated successfully.", result));
    }

    /// <summary>
    /// Upload ảnh minh chứng trước/sau sửa chữa và ghi chú kỹ thuật viên
    /// </summary>
    [HttpPost("{id:guid}/proof")]
    // Minh chứng chỉ do Technician được giao ghi (spec §4 D-07); Manager/Admin chỉ xem/duyệt đóng.
    [Authorize(Roles = UserRoles.Technician)]
    [Consumes("multipart/form-data")]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UploadProof(
        [FromRoute] Guid id,
        // No [FromForm] on IFormFile: Swashbuckle rejects it and the whole swagger.json fails (500).
        IFormFile file,
        [FromForm] string? technicianNotes,
        // Before | After (BE-REQ-204 bắt buộc đủ cả Before và After khi gửi nghiệm thu).
        [FromForm] string? proofType,
        CancellationToken ct)
    {
        var result = await _ticketService.UploadProofAsync(id, file, technicianNotes, proofType, ct);
        return Ok(new ApiResponse(true, "Repair proof photo uploaded successfully.", result));
    }

    /// <summary>
    /// [V3 Deprecated] Khai báo vật tư đã ngừng nhận mới (410 Gone); giữ nguyên dữ liệu cũ ở GET chi tiết phiếu.
    /// </summary>
    [HttpPost("{id:guid}/materials")]
    [Authorize]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status410Gone)]
    public IActionResult LogMaterial([FromRoute] Guid id)
    {
        return StatusCode(
            StatusCodes.Status410Gone,
            new ApiResponse(false, "Material logging endpoint has been retired in V3; historical MaterialLogs remain read-only on ticket details.", ErrorCode: "ENDPOINT_GONE"));
    }

    /// <summary>
    /// Nghiệm thu và đóng phiếu bảo trì (Chỉ dành cho Manager hoặc Admin; bắt buộc verificationNotes)
    /// </summary>
    [HttpPut("{id:guid}/close")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CloseTicket(
        [FromRoute] Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] CloseMaintenanceTicketRequest? request = null,
        CancellationToken ct = default)
    {
        var result = await _ticketService.CloseTicketAsync(id, request, ct);
        return Ok(new ApiResponse(true, "Maintenance ticket closed successfully.", result));
    }

    /// <summary>
    /// Lấy danh sách phiếu bảo trì được phân công cho kỹ thuật viên đang đăng nhập
    /// </summary>
    [HttpGet("my")]
    [Authorize(Roles = UserRoles.Technician)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetMyTickets(CancellationToken ct)
    {
        var result = await _ticketService.GetMyTicketsAsync(ct);
        return Ok(new ApiResponse(true, "Assigned maintenance tickets retrieved successfully.", result));
    }

    /// <summary>
    /// Lấy danh sách toàn bộ phiếu bảo trì (hỗ trợ page 1-based / alias pageIndex và bộ lọc, mới nhất trước)
    /// </summary>
    [HttpGet]
    // Inspector/Analyst không xem phiếu bảo trì (spec §4); service lọc theo vùng / phiếu được giao.
    [Authorize(Roles = UserRoles.AdminManagerTechnician)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetTickets(
        [FromQuery] int? page = null,
        [FromQuery] int pageIndex = 0,
        [FromQuery] int pageSize = 10,
        [FromQuery] string? status = null,
        [FromQuery] string? priority = null,
        [FromQuery] string? search = null,
        CancellationToken ct = default)
    {
        var effectivePageIndex = page is >= 1 ? page.Value - 1 : pageIndex;
        var result = await _ticketService.GetTicketsAsync(effectivePageIndex, pageSize, status, priority, search, ct);
        return Ok(new ApiResponse(true, "Maintenance tickets retrieved successfully.", result));
    }

    /// <summary>
    /// Lấy chi tiết phiếu bảo trì theo ID
    /// </summary>
    [HttpGet("{id:guid}")]
    [Authorize(Roles = UserRoles.AdminManagerTechnician)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetTicketById([FromRoute] Guid id, CancellationToken ct)
    {
        var result = await _ticketService.GetTicketByIdAsync(id, ct);
        return Ok(new ApiResponse(true, "Maintenance ticket retrieved successfully.", result));
    }
}
