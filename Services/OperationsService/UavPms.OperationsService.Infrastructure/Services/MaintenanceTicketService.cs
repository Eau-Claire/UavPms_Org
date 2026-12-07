using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Common.Utilities;
using UavPms.OperationsService.Application.Features.Maintenance;
using UavPms.OperationsService.Application.Features.Maintenance.DTOs;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Application.Common.Interfaces;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Events;

namespace UavPms.OperationsService.Infrastructure.Services;

public class MaintenanceTicketService : IMaintenanceTicketService
{
    private const int MaxCancelReasonLength = 500;

    private readonly ApplicationDbContext _db;
    private readonly ICurrentUserServices _currentUser;
    private readonly IFileStorageService? _fileStorage;

    public MaintenanceTicketService(
        ApplicationDbContext db,
        ICurrentUserServices currentUser,
        IFileStorageService? fileStorage = null)
    {
        _db = db;
        _currentUser = currentUser;
        _fileStorage = fileStorage;
    }

    public async Task<MaintenanceTicketDto> CreateTicketAsync(CreateMaintenanceTicketRequest request, CancellationToken ct = default)
    {
        // 1. Description validation
        if (string.IsNullOrWhiteSpace(request.Description) || request.Description.Length > 1000)
        {
            throw new BusinessRuleException("Description is required and max 1000 characters");
        }

        // 2. Priority validation
        TicketPriority parsedPriority;
        if (string.Equals(request.Priority, "Critical", StringComparison.OrdinalIgnoreCase))
        {
            parsedPriority = TicketPriority.Emergency;
        }
        else if (!Enum.TryParse(request.Priority, true, out parsedPriority))
        {
            throw new BusinessRuleException("Priority must be one of: Low, Medium, High, Emergency");
        }

        // 3. DueDate validation
        if (request.DueDate.HasValue && request.DueDate.Value < DateTime.UtcNow.AddMinutes(-5))
        {
            throw new BusinessRuleException("Due date cannot be in the past");
        }

        // 4. Anomaly validation (tải kèm Tower, Span và Mission/Project để auto-fill & kiểm tra vùng)
        var anomaly = await _db.DetectedAnomalies
            .Include(a => a.Tower)
            .Include(a => a.Span!)
                .ThenInclude(s => s.TransmissionLine)
            .Include(a => a.Media!)
                .ThenInclude(m => m.Mission)
            .FirstOrDefaultAsync(a => a.Id == request.AnomalyId && !a.IsDeleted, ct);
        if (anomaly == null)
        {
            throw new NotFoundException("Anomaly not found");
        }

        // Manager chỉ tạo phiếu cho defect trong vùng của mình (SystemAdmin mọi vùng).
        var ticketRegionId = await AnomalyRegionIdAsync(anomaly.Id, ct);
        if (!await RegionScope.IsGrantedAsync(_db, _currentUser, ticketRegionId, ct))
        {
            throw new ForbiddenException("TICKET_REGION_SCOPE_REQUIRED");
        }

        // BE-REQ-204 FR-002: chỉ tạo phiếu từ anomaly đã Confirmed.
        if (!string.Equals(anomaly.ValidationStatus, DetectedAnomaly.StatusConfirmed, StringComparison.OrdinalIgnoreCase))
        {
            throw new BusinessRuleException("ANOMALY_NOT_CONFIRMED", "A maintenance ticket can only be created from a Confirmed anomaly.");
        }

        // Mỗi defect chỉ một phiếu đang mở; phiếu cũ đã đóng hoặc hủy thì được tạo phiếu mới.
        var hasOpenTicket = await _db.MaintenanceTickets.AnyAsync(t => t.AnomalyId == anomaly.Id && !t.IsDeleted &&
            t.Status != TicketStatus.Closed && t.Status != TicketStatus.Cancelled, ct);
        if (hasOpenTicket)
        {
            throw new BusinessRuleException(ConflictErrorCodes.TicketAlreadyOpen, "This defect already has an open maintenance ticket.");
        }

        // 5. Technician optional (null => phiếu Open; có TechnicianId => kiểm tra Active + đúng vùng => Assigned)
        User? tech = null;
        if (request.TechnicianId is Guid techId && techId != Guid.Empty)
        {
            tech = await LoadTechnicianAsync(techId, ct);
            await EnsureTechnicianEligibleAsync(tech, ticketRegionId, ct);
        }

        // 6. Generate TicketCode
        var today = DateTime.UtcNow.Date;
        var countToday = await _db.MaintenanceTickets.CountAsync(t => t.CreatedAt >= today, ct);
        var ticketCode = $"TCK-{DateTime.UtcNow:yyyyMMdd}-{(countToday + 1):D3}";

        var managerId = _currentUser.UserId != Guid.Empty ? _currentUser.UserId : (tech?.CreatedBy ?? Guid.Empty);
        var now = DateTime.UtcNow;

        var ticket = new MaintenanceTicket
        {
            Id = Guid.NewGuid(),
            TicketCode = ticketCode,
            AnomalyId = request.AnomalyId,
            Anomaly = anomaly,
            MissionId = anomaly.Media?.MissionId,
            ProjectId = anomaly.Media?.Mission?.ProjectId,
            ManagerId = managerId,
            TechnicianId = tech?.Id,
            Technician = tech,
            Status = tech != null ? TicketStatus.Assigned : TicketStatus.Open,
            Priority = parsedPriority,
            Description = request.Description,
            DueDate = request.DueDate,
            AssignedAt = tech != null ? now : null,
            CreatedAt = now,
            IsDeleted = false
        };

        _db.MaintenanceTickets.Add(ticket);

        // Audit Log
        _db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            UserId = managerId,
            TableName = "MaintenanceTickets",
            RecordId = ticket.Id,
            ActionType = "TicketCreated",
            NewValues = JsonSerializer.Serialize(new { ticket.TicketCode, ticket.Status, ticket.Priority, ticket.TechnicianId, ticket.MissionId, ticket.ProjectId }),
            OldValues = "{}",
            IpAddress = _currentUser.IpAddress ?? "",
            UserAgent = _currentUser.UserAgent ?? "",
            CreatedAt = now
        });

        if (tech != null)
        {
            MaintenanceTicketNotifications.NotifyTechnicianAssigned(_db, ticket, tech.Id, anomaly.TowerId, now);
        }
        await AddTicketEventAsync(ticket, MaintenanceTicketRealtimeEvent.Created, ct);

        await _db.SaveChangesAsync(ct);

        return MapToDto(ticket);
    }

    /// <summary>
    /// Giao (hoặc đổi) kỹ thuật viên cho phiếu chưa bắt đầu; phiếu tự sinh khi duyệt bất thường chưa có kỹ thuật viên.
    /// </summary>
    public async Task<MaintenanceTicketDto> AssignTechnicianAsync(Guid ticketId, AssignTechnicianRequest request, CancellationToken ct = default)
    {
        var ticket = await _db.MaintenanceTickets
            .Include(t => t.Anomaly)
                .ThenInclude(a => a!.Tower)
            .FirstOrDefaultAsync(t => t.Id == ticketId && !t.IsDeleted, ct)
            ?? throw new NotFoundException("Maintenance ticket not found");

        await EnsureManagerTicketScopeAsync(ticket, ct);

        if (ticket.Status is not (TicketStatus.Open or TicketStatus.Assigned))
        {
            throw new BusinessRuleException("TICKET_NOT_OPEN", $"Only Open or Assigned tickets can be (re)assigned; this ticket is '{ticket.Status}'.");
        }

        if (request.DueDate.HasValue && request.DueDate.Value < DateTime.UtcNow.AddMinutes(-5))
        {
            throw new BusinessRuleException("Due date cannot be in the past");
        }

        var tech = await LoadTechnicianAsync(request.TechnicianId, ct);
        await EnsureTechnicianEligibleAsync(tech, await AnomalyRegionIdAsync(ticket.AnomalyId, ct), ct);
        var old = new { ticket.TechnicianId, ticket.DueDate, Status = ticket.Status.ToString() };
        var now = DateTime.UtcNow;

        ticket.TechnicianId = tech.Id;
        ticket.Technician = tech;
        ticket.Status = TicketStatus.Assigned;
        if (request.DueDate.HasValue && request.DueDate != ticket.DueDate)
        {
            // Hạn mới thì các mốc nhắc / quá hạn tính lại từ đầu (spec §5.6).
            ticket.DueDate = request.DueDate;
            ticket.DueReminderNotifiedAt = null;
            ticket.OverdueNotifiedAt = null;
        }
        ticket.AssignedAt = now;
        ticket.UpdatedAt = now;

        _db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            UserId = _currentUser.UserId,
            TableName = "MaintenanceTickets",
            RecordId = ticket.Id,
            ActionType = "TicketAssigned",
            OldValues = JsonSerializer.Serialize(old),
            NewValues = JsonSerializer.Serialize(new { ticket.TechnicianId, ticket.DueDate }),
            IpAddress = _currentUser.IpAddress ?? "",
            UserAgent = _currentUser.UserAgent ?? "",
            CreatedAt = now
        });

        // Mỗi phiếu chỉ một Technician: người cũ mất quyền ngay (TechnicianId đổi) nên báo cho họ biết phiếu đã chuyển.
        // Giao lại đúng người đang giữ phiếu (thường để đổi hạn) thì không báo "phiếu mới" lần nữa.
        var previousTechnicianId = old.TechnicianId != tech.Id ? old.TechnicianId : null;
        if (old.TechnicianId != tech.Id)
        {
            MaintenanceTicketNotifications.NotifyTechnicianAssigned(_db, ticket, tech.Id, ticket.Anomaly?.TowerId, now);
        }
        NotifyTicketParty(previousTechnicianId, ticket, NotificationTypes.MaintenanceUnassigned, "Phiếu bảo trì đã chuyển người",
            $"Phiếu bảo trì {ticket.TicketCode} đã được giao cho kỹ thuật viên khác; bạn không còn xử lý phiếu này.");
        await AddTicketEventAsync(ticket, MaintenanceTicketRealtimeEvent.Assigned, ct, previousTechnicianId);

        await _db.SaveChangesAsync(ct);
        return MapToDto(ticket);
    }

    public async Task<MaintenanceTicketDto> ExtendDueDateAsync(Guid ticketId, DateTime dueDate, CancellationToken ct = default)
    {
        var ticket = await _db.MaintenanceTickets.FirstOrDefaultAsync(t => t.Id == ticketId && !t.IsDeleted, ct)
            ?? throw new NotFoundException("Maintenance ticket not found");
        await EnsureManagerTicketScopeAsync(ticket, ct);
        if (ticket.Status is not (TicketStatus.Open or TicketStatus.Assigned or TicketStatus.InProgress))
            throw new BusinessRuleException("TICKET_DUE_DATE_LOCKED", "Due date cannot be changed in this status.");
        if (dueDate.Kind != DateTimeKind.Utc || dueDate <= DateTime.UtcNow ||
            (ticket.DueDate.HasValue && dueDate <= ticket.DueDate.Value))
            throw new BusinessRuleException("DUE_DATE_MUST_EXTEND", "New due date must be UTC, future and later than the current due date.");

        var oldDueDate = ticket.DueDate;
        ticket.DueDate = dueDate;
        ticket.DueReminderNotifiedAt = null;
        ticket.OverdueNotifiedAt = null;
        ticket.UpdatedAt = DateTime.UtcNow;
        _db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(), UserId = _currentUser.UserId, TableName = "MaintenanceTickets", RecordId = ticket.Id,
            ActionType = "TicketDueDateExtended", OldValues = JsonSerializer.Serialize(new { DueDate = oldDueDate }),
            NewValues = JsonSerializer.Serialize(new { ticket.DueDate }), IpAddress = _currentUser.IpAddress ?? "",
            UserAgent = _currentUser.UserAgent ?? "", CreatedAt = DateTime.UtcNow
        });
        await AddTicketEventAsync(ticket, MaintenanceTicketRealtimeEvent.DueDateChanged, ct);
        await _db.SaveChangesAsync(ct);
        return MapToDto(ticket);
    }

    /// <summary>Kỹ thuật viên đang hoạt động kèm số phiếu chưa đóng, để chọn khi giao phiếu.</summary>
    /// <summary>
    /// Danh sách chọn Technician khi giao phiếu, chỉ gồm người giao được (cùng luật EnsureTechnicianEligibleAsync):
    /// có ticketId thì lấy Technician có vùng của phiếu; không có thì SystemAdmin thấy tất cả, Manager thấy Technician
    /// cùng vùng với mình.
    /// </summary>
    public async Task<IReadOnlyList<TechnicianSummaryDto>> GetTechniciansAsync(Guid? ticketId, CancellationToken ct = default)
    {
        var technicianRoles = new[] { UserRoles.Technician.ToLower(), UserRoles.Technician.ToLower() };
        var query = _db.Users.AsNoTracking()
            .Where(u => !u.IsDeleted && (u.Status == "Active" || u.Status == "Enabled") &&
                        u.UserRoles.Any(ur => technicianRoles.Contains(ur.Role!.RoleName.ToLower())));

        var regionIds = await PickerRegionIdsAsync(ticketId, ct);
        if (regionIds != null)
        {
            query = query.Where(u => _db.UserGeographicScopes.Any(s => s.UserId == u.Id && regionIds.Contains(s.RegionId) && !s.IsDeleted));
        }

        return await query
            .OrderBy(u => u.FullName)
            .Select(u => new TechnicianSummaryDto
            {
                Id = u.Id,
                FullName = u.FullName,
                Email = u.Email,
                ActiveTicketCount = _db.MaintenanceTickets.Count(t => t.TechnicianId == u.Id && !t.IsDeleted &&
                    t.Status != TicketStatus.Closed && t.Status != TicketStatus.Cancelled)
            })
            .ToListAsync(ct);
    }

    /// <summary>Vùng dùng để lọc danh sách chọn Technician; null = không lọc (SystemAdmin không truyền phiếu).</summary>
    private async Task<IReadOnlyList<Guid>?> PickerRegionIdsAsync(Guid? ticketId, CancellationToken ct)
    {
        if (ticketId is Guid id)
        {
            var ticket = await _db.MaintenanceTickets.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id && !t.IsDeleted, ct)
                ?? throw new NotFoundException("Maintenance ticket not found");
            await EnsureManagerTicketScopeAsync(ticket, ct);
            var ticketRegionId = await AnomalyRegionIdAsync(ticket.AnomalyId, ct);
            return ticketRegionId is Guid regionId ? new[] { regionId } : null;
        }

        if (RegionScope.IsSystemAdmin(_currentUser))
        {
            return null;
        }

        var userId = _currentUser.UserId;
        return await _db.UserGeographicScopes.AsNoTracking()
            .Where(s => s.UserId == userId && !s.IsDeleted)
            .Select(s => s.RegionId)
            .Distinct()
            .ToListAsync(ct);
    }

    private async Task<User> LoadTechnicianAsync(Guid technicianId, CancellationToken ct)
    {
        var tech = await _db.Users
            .Include(u => u.UserRoles)
                .ThenInclude(ur => ur.Role)
            .FirstOrDefaultAsync(u => u.Id == technicianId && !u.IsDeleted, ct)
            ?? throw new NotFoundException("Technician not found");

        var isTechnician = tech.UserRoles.Any(ur =>
            string.Equals(ur.Role?.RoleName, UserRoles.Technician, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(ur.Role?.RoleName, UserRoles.Technician, StringComparison.OrdinalIgnoreCase));

        if (!isTechnician)
        {
            throw new BusinessRuleException("Assigned user is not a Technician");
        }

        return tech;
    }

    /// <summary>
    /// Cùng luật với phân công nhiệm vụ: chỉ giao phiếu cho Technician còn hoạt động và có vùng của phiếu (vùng của cột lỗi),
    /// để phiếu không rơi vào tài khoản đã khóa hoặc người không làm việc ở vùng đó.
    /// </summary>
    private async Task EnsureTechnicianEligibleAsync(User technician, Guid? ticketRegionId, CancellationToken ct)
    {
        if (!MissionResourceGuard.IsActive(technician.Status))
        {
            throw new BusinessRuleException("TECHNICIAN_INACTIVE", "The selected technician account is not active.");
        }

        if (ticketRegionId is not Guid regionId)
        {
            return;
        }

        var inRegion = await _db.UserGeographicScopes
            .AnyAsync(s => s.UserId == technician.Id && s.RegionId == regionId && !s.IsDeleted, ct);
        if (!inRegion)
        {
            throw new BusinessRuleException("TECHNICIAN_OUTSIDE_TICKET_REGION", "The selected technician is not assigned to the ticket's region.");
        }
    }

    public Task<MaintenanceTicketDto> UpdateTicketStatusAsync(Guid ticketId, string newStatus, string? reason = null, CancellationToken ct = default) =>
        UpdateTicketStatusAsync(ticketId, new UpdateTicketStatusRequest { Status = newStatus, Reason = reason }, ct);

    public async Task<MaintenanceTicketDto> UpdateTicketStatusAsync(Guid ticketId, UpdateTicketStatusRequest request, CancellationToken ct = default)
    {
        var ticket = await TicketsForCommandQuery()
            .FirstOrDefaultAsync(t => t.Id == ticketId && !t.IsDeleted, ct);

        if (ticket == null)
        {
            throw new NotFoundException("Maintenance ticket not found");
        }

        // IDOR Guard
        await EnsureTicketAccessAsync(ticket, ct);

        // Terminal State Guard (Closed / Cancelled)
        if (ticket.Status is TicketStatus.Closed or TicketStatus.Cancelled)
        {
            throw new BusinessRuleException($"Cannot modify status of a terminal ticket ('{ticket.Status}').");
        }

        var newStatus = request.Status;
        if (string.Equals(newStatus, "InProgress", StringComparison.OrdinalIgnoreCase))
        {
            if (ticket.Status == TicketStatus.PendingVerification)
            {
                await ReturnForReworkAsync(ticket, request, ct);
            }
            else if (ticket.Status is TicketStatus.Assigned or TicketStatus.Open)
            {
                StartTicketProgress(ticket);
            }
            else
            {
                throw new BusinessRuleException($"Cannot transition ticket from '{ticket.Status}' to InProgress.");
            }
        }
        else if (string.Equals(newStatus, "PendingVerification", StringComparison.OrdinalIgnoreCase))
        {
            await SubmitForVerificationAsync(ticket, request, ct);
        }
        else if (string.Equals(newStatus, "Closed", StringComparison.OrdinalIgnoreCase))
        {
            if (!IsManagerOrAdmin())
            {
                throw new ForbiddenException("TICKET_CLOSE_REQUIRES_MANAGER: Only a Manager or SystemAdmin can accept and close a ticket.");
            }
            return await CloseTicketAsync(ticketId, new CloseMaintenanceTicketRequest { VerificationNotes = request.VerificationNotes ?? request.Reason }, ct);
        }
        else if (string.Equals(newStatus, "Cancelled", StringComparison.OrdinalIgnoreCase))
        {
            CancelTicketWithGuard(ticket, request);
        }
        else
        {
            throw new BusinessRuleException($"Invalid status: {newStatus}");
        }

        ticket.UpdatedAt = DateTime.UtcNow;
        await AddTicketEventAsync(ticket, MaintenanceTicketRealtimeEvent.StatusChanged, ct);
        await _db.SaveChangesAsync(ct);

        return MapToDto(ticket);
    }

    private async Task ReturnForReworkAsync(MaintenanceTicket ticket, UpdateTicketStatusRequest request, CancellationToken ct)
    {
        if (!IsManagerOrAdmin())
        {
            throw new ForbiddenException("TICKET_REJECT_REQUIRES_MANAGER: Only a Manager or SystemAdmin can reject repair proofs for rework.");
        }

        var reworkReason = MaintenanceTicketV3Rules.ValidateReworkReason(request.ReworkReason ?? request.Reason);
        var now = DateTime.UtcNow;
        var nextNumber = (await _db.MaintenanceTicketReworks
            .Where(r => r.TicketId == ticket.Id && !r.IsDeleted)
            .MaxAsync(r => (int?)r.ReworkNumber, ct) ?? 0) + 1;

        var rework = new MaintenanceTicketRework
        {
            Id = Guid.NewGuid(),
            TicketId = ticket.Id,
            ReworkNumber = nextNumber,
            Reason = reworkReason,
            RequestedById = _currentUser.UserId != Guid.Empty ? _currentUser.UserId : ticket.ManagerId,
            RequestedAt = now,
            CreatedAt = now
        };
        _db.MaintenanceTicketReworks.Add(rework);
        ticket.Reworks.Add(rework);

        // ActualStartedAt (StartedAt) giữ nguyên lần đầu, không ghi đè khi rework.
        ticket.Status = TicketStatus.InProgress;
        _db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            UserId = rework.RequestedById,
            TableName = "MaintenanceTickets",
            RecordId = ticket.Id,
            ActionType = "TicketReturnedForRework",
            OldValues = JsonSerializer.Serialize(new { Status = nameof(TicketStatus.PendingVerification) }),
            NewValues = JsonSerializer.Serialize(new { ReworkNumber = nextNumber, Reason = reworkReason }),
            IpAddress = _currentUser.IpAddress ?? "",
            UserAgent = _currentUser.UserAgent ?? "",
            CreatedAt = now
        });

        NotifyTicketParty(ticket.TechnicianId, ticket, "MAINTENANCE_REWORK_REQUIRED", "Yêu cầu sửa chữa lại",
            $"Minh chứng cho phiếu bảo trì {ticket.TicketCode} bị từ chối: {reworkReason}. Vui lòng thực hiện và tải lại minh chứng.");
    }

    private void StartTicketProgress(MaintenanceTicket ticket)
    {
        EnsureRepairWorker(ticket);
        if (ticket.TechnicianId == null)
        {
            throw new BusinessRuleException("Cannot start progress on a ticket that has no technician assigned.");
        }
        ticket.Status = TicketStatus.InProgress;
        ticket.StartedAt ??= DateTime.UtcNow;
        NotifyTicketParty(ticket.ManagerId, ticket, "MAINTENANCE_STARTED", "Phiếu bảo trì đang thực hiện",
            $"Kỹ thuật viên đã bắt đầu xử lý phiếu {ticket.TicketCode}.");
    }

    private async Task SubmitForVerificationAsync(MaintenanceTicket ticket, UpdateTicketStatusRequest request, CancellationToken ct)
    {
        if (ticket.Status != TicketStatus.InProgress)
        {
            throw new BusinessRuleException($"Cannot transition ticket directly from {ticket.Status} to PendingVerification");
        }
        EnsureRepairWorker(ticket);

        // BE-REQ-204 (supersede FR-014): bắt buộc >= 1 ảnh Before và >= 1 ảnh After trong MaintenanceProofs.
        var proofTypes = await _db.MaintenanceProofs
            .Where(p => p.TicketId == ticket.Id && !p.IsDeleted)
            .Select(p => p.ProofType)
            .Distinct()
            .ToListAsync(ct);
        if (!proofTypes.Contains(MaintenanceProof.ProofTypeBefore) || !proofTypes.Contains(MaintenanceProof.ProofTypeAfter))
        {
            throw new BusinessRuleException("REPAIR_PROOF_BEFORE_AFTER_REQUIRED", "Both before-repair and after-repair photos are required before verification.");
        }

        var now = DateTime.UtcNow;
        ticket.RootCause = MaintenanceTicketV3Rules.ValidateRootCause(request.RootCause);
        ticket.CorrectiveAction = MaintenanceTicketV3Rules.ValidateCorrectiveAction(request.CorrectiveAction);
        ticket.ExecutionMethod = MaintenanceTicketV3Rules.ValidateExecutionMethod(request.ExecutionMethod);
        ticket.ActualCompletedAt = MaintenanceTicketV3Rules.ValidateActualCompletedAt(request.ActualCompletedAt, ticket.StartedAt, now);

        var openReworks = await _db.MaintenanceTicketReworks
            .Where(r => r.TicketId == ticket.Id && !r.IsDeleted && r.ResubmittedAt == null)
            .ToListAsync(ct);
        foreach (var rework in openReworks)
        {
            rework.ResubmittedAt = now;
            rework.UpdatedAt = now;
        }

        ticket.Status = TicketStatus.PendingVerification;
        NotifyTicketParty(ticket.ManagerId, ticket, "MAINTENANCE_PENDING_VERIFICATION", "Phiếu bảo trì chờ nghiệm thu",
            $"Phiếu {ticket.TicketCode} đã có minh chứng trước/sau và báo cáo kỹ thuật, chờ bạn nghiệm thu.");
    }

    private void CancelTicketWithGuard(MaintenanceTicket ticket, UpdateTicketStatusRequest request)
    {
        if (!IsManagerOrAdmin())
        {
            throw new ForbiddenException("TICKET_CANCEL_REQUIRES_MANAGER: Only a Manager or SystemAdmin can cancel a ticket.");
        }
        // Chỉ hủy khi chưa ai bắt đầu sửa; giữ nguyên DetectedAnomaly Confirmed để tạo phiếu mới.
        if (ticket.Status is not (TicketStatus.Open or TicketStatus.Assigned))
        {
            throw new BusinessRuleException("TICKET_CANCEL_NOT_ALLOWED",
                $"Only Open or Assigned tickets can be cancelled; current status is '{ticket.Status}'.");
        }
        var rawReason = request.CancelReason ?? request.Reason;
        if (string.IsNullOrWhiteSpace(rawReason))
        {
            throw new BusinessRuleException("CANCEL_REASON_REQUIRED", "A reason is required to cancel a maintenance ticket.");
        }
        var trimmed = rawReason.Trim();
        if (trimmed.Length > MaxCancelReasonLength)
        {
            throw new BusinessRuleException("CANCEL_REASON_TOO_LONG", $"The cancel reason is limited to {MaxCancelReasonLength} characters.");
        }
        CancelTicket(ticket, trimmed);
    }

    public async Task<MaintenanceProofDto> UploadProofAsync(Guid ticketId, IFormFile file, string? technicianNotes, string? proofType = null, CancellationToken ct = default)
    {
        var ticket = await _db.MaintenanceTickets.FirstOrDefaultAsync(t => t.Id == ticketId && !t.IsDeleted, ct);
        if (ticket == null)
        {
            throw new NotFoundException("Maintenance ticket not found");
        }

        EnsureRepairWorker(ticket);
        EnsureTicketEditable(ticket);

        if (file == null || file.Length == 0 || file.Length > 50 * 1024 * 1024)
        {
            throw new BusinessRuleException("File must not be empty and cannot exceed 50MB");
        }

        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        var prohibited = new[] { ".exe", ".php", ".sh", ".bat", ".cmd", ".dll", ".com", ".py", ".js" };
        var allowed = new[] { ".jpg", ".jpeg", ".png", ".webp", ".tif", ".tiff" };

        if (prohibited.Contains(ext) || !allowed.Contains(ext))
        {
            throw new BusinessRuleException("File extension is prohibited");
        }

        // The proof photo is stored in MinIO (or local storage without MinIO); a placeholder URL is used only
        // when no storage service is wired (unit tests).
        string fileUrl;
        if (_fileStorage != null)
        {
            await using var stream = file.OpenReadStream();
            try
            {
                fileUrl = await _fileStorage.SaveImageAsync(stream, file.FileName, ct);
            }
            catch (Exception ex) when (ex is not BusinessRuleException)
            {
                throw new InfrastructureOperationException("STORAGE_FAILURE", "Failed to store maintenance proof.", ex);
            }
        }
        else
        {
            fileUrl = $"https://storage.uavpms.internal/proofs/{ticket.Id}/{FileSanitizer.GenerateUniqueFileName(file.FileName)}";
        }

        var proof = new MaintenanceProof
        {
            Id = Guid.NewGuid(),
            TicketId = ticket.Id,
            UploadedBy = _currentUser.UserId != Guid.Empty ? _currentUser.UserId : ticket.TechnicianId ?? ticket.ManagerId,
            ProofType = NormalizeProofType(proofType),
            FileUrl = fileUrl,
            TechnicianNotes = technicianNotes ?? "",
            UploadedAt = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        _db.MaintenanceProofs.Add(proof);
        await AddTicketEventAsync(ticket, MaintenanceTicketRealtimeEvent.ProofUploaded, ct);
        await _db.SaveChangesAsync(ct);

        return new MaintenanceProofDto
        {
            Id = proof.Id,
            TicketId = proof.TicketId,
            UploadedBy = proof.UploadedBy,
            ProofType = proof.ProofType,
            FileUrl = proof.FileUrl,
            AfterRepairImageUrl = proof.ProofType == MaintenanceProof.ProofTypeAfter ? proof.FileUrl : string.Empty,
            TechnicianNotes = proof.TechnicianNotes,
            UploadedAt = proof.UploadedAt
        };
    }

    public Task<MaterialLogDto> LogMaterialAsync(Guid ticketId, LogMaterialRequest request, CancellationToken ct = default) =>
        throw new BusinessRuleException("ENDPOINT_GONE", "Material logging endpoint has been retired in V3; historical MaterialLogs remain read-only.");

    public Task<MaintenanceTicketDto> CloseTicketAsync(Guid ticketId, CancellationToken ct = default) =>
        CloseTicketAsync(ticketId, null, ct);

    public async Task<MaintenanceTicketDto> CloseTicketAsync(Guid ticketId, CloseMaintenanceTicketRequest? request, CancellationToken ct = default)
    {
        var ticket = await TicketsForCommandQuery()
            .FirstOrDefaultAsync(t => t.Id == ticketId && !t.IsDeleted, ct);

        if (ticket == null)
        {
            throw new NotFoundException("Maintenance ticket not found");
        }

        await EnsureManagerTicketScopeAsync(ticket, ct);

        if (ticket.Status != TicketStatus.PendingVerification)
        {
            throw new BusinessRuleException("TICKET_NOT_PENDING_VERIFICATION", $"Cannot close ticket from status '{ticket.Status}'. Must be in PendingVerification.");
        }

        var verificationNotes = MaintenanceTicketV3Rules.ValidateVerificationNotes(request?.VerificationNotes);

        var proofTypes = await _db.MaintenanceProofs
            .Where(p => p.TicketId == ticketId && !p.IsDeleted)
            .Select(p => p.ProofType)
            .Distinct()
            .ToListAsync(ct);
        if (!proofTypes.Contains(MaintenanceProof.ProofTypeBefore) || !proofTypes.Contains(MaintenanceProof.ProofTypeAfter))
        {
            throw new BusinessRuleException("REPAIR_PROOF_BEFORE_AFTER_REQUIRED", "Both before-repair and after-repair photos are required before closing a ticket.");
        }

        var oldStatus = ticket.Status.ToString();
        ticket.VerificationNotes = verificationNotes;
        ticket.Status = TicketStatus.Closed;
        NotifyTicketParty(ticket.TechnicianId, ticket, "MAINTENANCE_CLOSED", "Phiếu bảo trì đã đóng",
            $"Phiếu {ticket.TicketCode} đã được nghiệm thu và đóng.");
        ticket.ResolvedAt = DateTime.UtcNow;
        ticket.UpdatedAt = DateTime.UtcNow;

        await AddTicketEventAsync(ticket, MaintenanceTicketRealtimeEvent.Closed, ct);

        // Auto-resolve linked anomaly
        var anomaly = await _db.DetectedAnomalies.FirstOrDefaultAsync(a => a.Id == ticket.AnomalyId, ct);
        if (anomaly != null)
        {
            anomaly.ValidationStatus = "Resolved";
            anomaly.UpdatedAt = DateTime.UtcNow;
        }

        // Audit Log
        _db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            UserId = _currentUser.UserId != Guid.Empty ? _currentUser.UserId : ticket.ManagerId,
            TableName = "MaintenanceTickets",
            RecordId = ticket.Id,
            ActionType = "TicketClosed",
            NewValues = JsonSerializer.Serialize(new { ticket.TicketCode, Status = "Resolved", VerificationNotes = verificationNotes, ResolvedAt = ticket.ResolvedAt }),
            OldValues = JsonSerializer.Serialize(new { ticket.TicketCode, Status = oldStatus }),
            IpAddress = _currentUser.IpAddress ?? "",
            UserAgent = _currentUser.UserAgent ?? "",
            CreatedAt = DateTime.UtcNow
        });

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (anomaly != null && ex.InnerException?.Message.Contains("CK_DetectedAnomalies_ValidationStatus") == true)
        {
            _db.Entry(anomaly).State = EntityState.Unchanged;
            await _db.SaveChangesAsync(ct);
        }

        return MapToDto(ticket);
    }

    private IQueryable<MaintenanceTicket> TicketsForCommandQuery() =>
        _db.MaintenanceTickets
            .Include(t => t.MaintenanceProofs)
            .Include(t => t.MaterialLogs)
            .Include(t => t.Reworks)
            .Where(t => !t.IsDeleted);

    private IQueryable<MaintenanceTicket> TicketsWithDetailsQuery() =>
        _db.MaintenanceTickets
            .Include(t => t.Anomaly!)
                .ThenInclude(a => a.Tower)
            .Include(t => t.Anomaly!)
                .ThenInclude(a => a.Span!)
                    .ThenInclude(s => s.TransmissionLine)
            .Include(t => t.Anomaly!)
                .ThenInclude(a => a.Category)
            .Include(t => t.Anomaly!)
                .ThenInclude(a => a.Media)
            .Include(t => t.Manager)
            .Include(t => t.Technician)
            .Include(t => t.MaintenanceProofs)
            .Include(t => t.MaterialLogs)
            .Include(t => t.Reworks)
                .ThenInclude(r => r.RequestedBy)
            .AsSplitQuery()
            .Where(t => !t.IsDeleted);

    public async Task<IReadOnlyList<MaintenanceTicketDto>> GetMyTicketsAsync(CancellationToken ct = default)
    {
        var uid = _currentUser.UserId;
        var tickets = await TicketsWithDetailsQuery()
            .Where(t => t.TechnicianId == uid ||
                (t.TechnicianId == null && t.Status == TicketStatus.Open && _db.MissionAssignments.Any(a =>
                    a.UserId == uid && a.AssignmentRole == MissionAssignment.TechnicianRole &&
                    a.Status == MissionAssignmentStatus.Active && !a.IsDeleted &&
                    a.MissionId == t.Anomaly!.Media!.MissionId)))
            .OrderByDescending(t => t.CreatedAt)
            .ThenByDescending(t => t.Id)
            .ToListAsync(ct);

        return tickets.Select(MapToDto).ToList();
    }

    public async Task<PagedTicketsDto> GetTicketsAsync(int pageIndex, int pageSize, string? status, string? priority, string? search = null, CancellationToken ct = default)
    {
        pageIndex = Math.Max(0, pageIndex);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = TicketsWithDetailsQuery();

        // Spec §4 v2.1: SystemAdmin thấy mọi phiếu; Technician thấy phiếu được giao; Manager thấy phiếu trong vùng
        // (vùng theo cột/khoảng cột của defect, defect chưa gắn tài sản thì theo vùng nhiệm vụ).
        if (!RegionScope.IsSystemAdmin(_currentUser))
        {
            var uid = _currentUser.UserId;
            var isManager = RegionScope.HasRole(_currentUser, UserRoles.Manager);
            var isTechnician = RegionScope.HasRole(_currentUser, UserRoles.Technician);
            var regionIds = RegionScope.RegionIds(_db, uid);
            query = query.Where(t => t.TechnicianId == uid ||
                (isTechnician && t.TechnicianId == null && t.Status == TicketStatus.Open &&
                    _db.MissionAssignments.Any(a => a.UserId == uid &&
                        a.AssignmentRole == MissionAssignment.TechnicianRole &&
                        a.Status == MissionAssignmentStatus.Active && !a.IsDeleted &&
                        a.MissionId == t.Anomaly!.Media!.MissionId)) || (isManager && (
                (t.Anomaly!.TowerId != null && regionIds.Contains(t.Anomaly.Tower!.RegionId)) ||
                (t.Anomaly!.Span != null && t.Anomaly.Span.TransmissionLine != null && regionIds.Contains(t.Anomaly.Span.TransmissionLine.RegionId)) ||
                (t.Anomaly!.TowerId == null && t.Anomaly!.SpanId == null && t.Anomaly.Media != null && t.Anomaly.Media.Mission != null
                    && t.Anomaly.Media.Mission.RegionId != null && regionIds.Contains(t.Anomaly.Media.Mission.RegionId.Value)))));
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            if (Enum.TryParse<TicketStatus>(status, true, out var s))
            {
                query = query.Where(t => t.Status == s);
            }
        }

        if (!string.IsNullOrWhiteSpace(priority))
        {
            if (Enum.TryParse<TicketPriority>(priority, true, out var p))
            {
                query = query.Where(t => t.Priority == p);
            }
        }

        // Tìm trong SQL sau khi đã lọc phạm vi xem, để tổng số và phân trang khớp kết quả tìm.
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(t => t.TicketCode.ToLower().Contains(term) ||
                t.Description.ToLower().Contains(term) ||
                (t.Anomaly!.Tower != null && t.Anomaly.Tower.TowerCode.ToLower().Contains(term)) ||
                (t.Anomaly!.Span != null && t.Anomaly.Span.SpanCode.ToLower().Contains(term)) ||
                (t.Technician != null && t.Technician.FullName.ToLower().Contains(term)));
        }

        var total = await query.CountAsync(ct);
        var skip = pageIndex * pageSize;
        var items = await query
            .OrderByDescending(t => t.CreatedAt)
            .ThenByDescending(t => t.Id)
            .Skip(skip)
            .Take(pageSize)
            .ToListAsync(ct);

        return new PagedTicketsDto
        {
            Items = items.Select(MapToDto).ToList(),
            TotalCount = total,
            Page = pageIndex + 1,
            PageIndex = pageIndex,
            PageSize = pageSize
        };
    }

    public async Task<MaintenanceTicketDto> GetTicketByIdAsync(Guid ticketId, CancellationToken ct = default)
    {
        var ticket = await TicketsWithDetailsQuery()
            .FirstOrDefaultAsync(t => t.Id == ticketId, ct);

        if (ticket == null)
        {
            throw new NotFoundException("Maintenance ticket not found");
        }

        await EnsureTicketAccessAsync(ticket, ct);

        var dto = MapToDto(ticket);
        if (ticket.Anomaly != null)
        {
            var a = ticket.Anomaly;
            dto.Anomaly = new
            {
                a.Id,
                a.ValidationStatus,
                a.TargetAssetType,
                a.TowerId,
                a.SpanId,
                a.ConfidenceScore,
                a.MediaId,
                MissionId = a.Media?.MissionId ?? ticket.MissionId,
                CategoryCode = a.Category?.CategoryCode,
                CategoryName = a.Category?.CategoryName,
                a.Category?.IsEmergencyClass,
                ImageUrl = a.ImageUrl ?? a.Media?.FileUrl,
                a.CropUrl,
                a.BoundingBox,
                a.AnalystNotes,
                a.ValidatedAt
            };
        }

        return dto;
    }

    private bool IsManagerOrAdmin() =>
        (_currentUser.Roles ?? Array.Empty<string>()).Any(r =>
            string.Equals(r, UserRoles.Manager, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(r, UserRoles.SystemAdmin, StringComparison.OrdinalIgnoreCase));

    /// <summary>Proofs and materials belong to the repair, so they are only accepted while the ticket is open for work.</summary>
    private static void EnsureTicketEditable(MaintenanceTicket ticket)
    {
        if (ticket.Status is TicketStatus.Closed or TicketStatus.Cancelled)
        {
            throw new BusinessRuleException("TICKET_CLOSED", "The ticket is already closed.");
        }
    }

    /// <summary>Chỉ Technician được giao phiếu được sửa chữa và gửi nghiệm thu.</summary>
    private void EnsureRepairWorker(MaintenanceTicket ticket)
    {
        if (!RegionScope.IsSystemAdmin(_currentUser) &&
            RegionScope.HasRole(_currentUser, UserRoles.Technician) &&
            ticket.TechnicianId == _currentUser.UserId)
            return;
        throw new ForbiddenException("TICKET_WORK_REQUIRES_TECHNICIAN");
    }

    /// <summary>Vùng của phiếu: theo cột điện / khoảng cột của defect; defect chưa gắn tài sản thì theo vùng của nhiệm vụ.</summary>
    private Task<Guid?> AnomalyRegionIdAsync(Guid anomalyId, CancellationToken ct) =>
        _db.DetectedAnomalies
            .Where(a => a.Id == anomalyId)
            .Select(a => a.Tower != null
                ? (Guid?)a.Tower.RegionId
                : (a.Span != null && a.Span.TransmissionLine != null
                    ? (Guid?)a.Span.TransmissionLine.RegionId
                    : (a.Media != null && a.Media.Mission != null ? a.Media.Mission.RegionId : null)))
            .FirstOrDefaultAsync(ct);

    /// <summary>Manager chỉ thao tác phiếu trong vùng của mình, kể cả phiếu mình phụ trách (spec §4 v2.1).</summary>
    private async Task<bool> IsManagerOfTicketAsync(MaintenanceTicket ticket, CancellationToken ct)
    {
        if (!RegionScope.HasRole(_currentUser, UserRoles.Manager))
            return false;
        return await RegionScope.IsGrantedAsync(_db, _currentUser, await AnomalyRegionIdAsync(ticket.AnomalyId, ct), ct);
    }

    /// <summary>Giao / đóng phiếu: SystemAdmin hoặc Manager của vùng.</summary>
    private async Task EnsureManagerTicketScopeAsync(MaintenanceTicket ticket, CancellationToken ct)
    {
        if (RegionScope.IsSystemAdmin(_currentUser) || await IsManagerOfTicketAsync(ticket, ct))
            return;
        throw new ForbiddenException("TICKET_REGION_SCOPE_REQUIRED");
    }

    /// <summary>
    /// Xem / xử lý phiếu: SystemAdmin, Technician được giao phiếu, hoặc Manager của vùng.
    /// Quyền theo trạng thái (trả lại, đóng, hủy) vẫn kiểm tra riêng trong UpdateTicketStatusAsync.
    /// </summary>
    private async Task EnsureTicketAccessAsync(MaintenanceTicket ticket, CancellationToken ct)
    {
        if (RegionScope.IsSystemAdmin(_currentUser) || ticket.TechnicianId == _currentUser.UserId)
            return;
        if (ticket.TechnicianId == null && ticket.Status == TicketStatus.Open &&
            RegionScope.HasRole(_currentUser, UserRoles.Technician) &&
            await _db.MissionAssignments.AnyAsync(a => a.UserId == _currentUser.UserId &&
                a.AssignmentRole == MissionAssignment.TechnicianRole &&
                a.Status == MissionAssignmentStatus.Active && !a.IsDeleted &&
                _db.DetectedAnomalies.Any(d => d.Id == ticket.AnomalyId && d.Media != null && d.Media.MissionId == a.MissionId), ct))
            return;
        if (await IsManagerOfTicketAsync(ticket, ct))
            return;
        throw new ForbiddenException("Technician is not assigned to this ticket");
    }

    private static MaintenanceTicketDto MapToDto(MaintenanceTicket t)
    {
        return new MaintenanceTicketDto
        {
            Id = t.Id,
            TicketCode = t.TicketCode,
            AnomalyId = t.AnomalyId,
            MissionId = t.MissionId ?? t.Anomaly?.Media?.MissionId,
            ProjectId = t.ProjectId ?? t.Anomaly?.Media?.Mission?.ProjectId,
            TowerId = t.Anomaly?.TowerId,
            SpanId = t.Anomaly?.SpanId,
            ManagerId = t.ManagerId,
            TechnicianId = t.TechnicianId,
            Status = t.Status.ToString(),
            Priority = t.Priority.ToString(),
            Description = t.Description,
            RootCause = t.RootCause,
            CorrectiveAction = t.CorrectiveAction,
            ExecutionMethod = t.ExecutionMethod,
            DueDate = t.DueDate,
            AssignedAt = t.AssignedAt,
            StartedAt = t.StartedAt,
            ActualCompletedAt = t.ActualCompletedAt,
            VerificationNotes = t.VerificationNotes,
            ResolvedAt = t.ResolvedAt,
            CreatedAt = t.CreatedAt,
            // Set when the query loaded them (lists and detail), so list rows can show tower and technician.
            Tower = t.Anomaly?.Tower == null ? null : new { t.Anomaly.Tower.Id, t.Anomaly.Tower.TowerCode, t.Anomaly.Tower.TowerType, t.Anomaly.Tower.RegionId },
            Technician = t.Technician == null ? null : new { t.Technician.Id, t.Technician.Email, t.Technician.FullName, Username = t.Technician.Email },
            Span = t.Anomaly?.Span == null ? null : new { t.Anomaly.Span.Id, t.Anomaly.Span.SpanCode, t.Anomaly.Span.TransmissionLineId },
            Manager = t.Manager == null ? null : new { t.Manager.Id, t.Manager.Email, FullName = t.Manager.FullName, Username = t.Manager.Email },
            MaintenanceProofs = t.MaintenanceProofs?.Where(p => !p.IsDeleted).Select(p => new MaintenanceProofDto
            {
                Id = p.Id,
                TicketId = p.TicketId,
                UploadedBy = p.UploadedBy,
                ProofType = p.ProofType,
                FileUrl = p.FileUrl,
                AfterRepairImageUrl = p.ProofType == MaintenanceProof.ProofTypeAfter ? p.FileUrl : string.Empty,
                TechnicianNotes = p.TechnicianNotes,
                UploadedAt = p.UploadedAt
            }).ToList() ?? new(),
            MaterialLogs = t.MaterialLogs?.Where(m => !m.IsDeleted).Select(m => new MaterialLogDto
            {
                Id = m.Id,
                TicketId = m.TicketId,
                LoggedBy = m.LoggedBy,
                ComponentName = m.ComponentName,
                ComponentCode = m.ComponentCode,
                QuantityUsed = m.QuantityUsed,
                Unit = m.Unit,
                FieldObservations = m.FieldObservations,
                LoggedAt = m.LoggedAt
            }).ToList() ?? new(),
            Reworks = t.Reworks?
                .Where(r => !r.IsDeleted)
                .OrderBy(r => r.ReworkNumber)
                .Select(r => new MaintenanceTicketReworkDto
                {
                    Id = r.Id,
                    TicketId = r.TicketId,
                    ReworkNumber = r.ReworkNumber,
                    Reason = r.Reason,
                    RequestedById = r.RequestedById,
                    RequestedByName = r.RequestedBy?.FullName,
                    RequestedAt = r.RequestedAt,
                    ResubmittedAt = r.ResubmittedAt
                }).ToList() ?? new()
        };
    }

    /// <summary>
    /// Thông báo 2 chiều Technician ↔ Manager của phiếu (spec Luồng 5 mục 3): một bản ghi DB cho đúng một người nhận.
    /// Bỏ qua khi không có người nhận hoặc người nhận chính là người vừa thao tác (tự thao tác thì không cần tự báo).
    /// </summary>
    private void NotifyTicketParty(Guid? recipientId, MaintenanceTicket ticket, string type, string title, string body)
    {
        if (recipientId is not Guid userId || userId == Guid.Empty || userId == _currentUser.UserId)
            return;

        var now = DateTime.UtcNow;
        var notification = new Notification
        {
            UserId = userId,
            Title = title,
            Body = body,
            Type = type,
            ReferenceType = NotificationTypes.MaintenanceTicketReference,
            ReferenceId = ticket.Id,
            SentAt = now,
        };
        _db.Notifications.Add(notification);
        // Cùng transaction với bản ghi: NotificationService nhận sự kiện, tìm đúng thông báo này và đẩy chuông SignalR.
        _db.OutboxMessages.Add(MaintenanceTicketNotifications.PushEventFor(notification));
    }

    /// <summary>
    /// Sự kiện realtime của phiếu (một sự kiện mỗi thao tác) ghi vào outbox cùng transaction với thay đổi, để màn chi tiết
    /// phiếu của Manager / Technician và nhóm nhiệm vụ tự cập nhật. Chỉ mang trạng thái, FE gọi lại API theo quyền.
    /// </summary>
    private async Task AddTicketEventAsync(MaintenanceTicket ticket, string type, CancellationToken ct, Guid? previousTechnicianId = null)
    {
        var missionId = await _db.DetectedAnomalies
            .Where(a => a.Id == ticket.AnomalyId && a.Media != null)
            .Select(a => (Guid?)a.Media!.MissionId)
            .FirstOrDefaultAsync(ct);
        var now = DateTime.UtcNow;
        var ticketEvent = new MaintenanceTicketRealtimeEvent
        {
            TicketId = ticket.Id,
            TicketCode = ticket.TicketCode,
            Type = type,
            Status = ticket.Status.ToString(),
            MissionId = missionId,
            ManagerId = ticket.ManagerId,
            TechnicianId = ticket.TechnicianId,
            PreviousTechnicianId = previousTechnicianId,
            Timestamp = now
        };
        _db.OutboxMessages.Add(new OutboxMessage
        {
            Id = Guid.NewGuid(),
            MessageType = nameof(MaintenanceTicketRealtimeEvent),
            Payload = JsonSerializer.Serialize(ticketEvent),
            OccurredAt = now
        });
    }

    /// <summary>
    /// Chuyển phiếu sang Cancelled, ghi audit kèm lý do và báo Technician đang giữ phiếu + Manager phụ trách
    /// (người vừa hủy thì không tự báo). Defect giữ nguyên trạng thái đã duyệt nên Manager tạo được phiếu mới nếu vẫn cần sửa.
    /// </summary>
    private void CancelTicket(MaintenanceTicket ticket, string reason)
    {
        var previousStatus = ticket.Status.ToString();
        ticket.Status = TicketStatus.Cancelled;
        _db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            UserId = _currentUser.UserId,
            TableName = "MaintenanceTickets",
            RecordId = ticket.Id,
            ActionType = "TicketCancelled",
            OldValues = JsonSerializer.Serialize(new { Status = previousStatus }),
            NewValues = JsonSerializer.Serialize(new { Status = ticket.Status.ToString(), Reason = reason }),
            IpAddress = _currentUser.IpAddress ?? "",
            UserAgent = _currentUser.UserAgent ?? "",
            CreatedAt = DateTime.UtcNow
        });

        const string title = "Phiếu bảo trì đã bị hủy";
        NotifyTicketParty(ticket.TechnicianId, ticket, NotificationTypes.MaintenanceCancelled, title,
            $"Phiếu bảo trì {ticket.TicketCode} đã bị hủy: {reason}. Bạn không cần xử lý phiếu này nữa.");
        if (ticket.ManagerId != ticket.TechnicianId)
        {
            NotifyTicketParty(ticket.ManagerId, ticket, NotificationTypes.MaintenanceCancelled, title,
                $"Phiếu bảo trì {ticket.TicketCode} đã bị hủy: {reason}. Nếu khuyết tật vẫn cần sửa, hãy tạo phiếu mới.");
        }
    }

    /// <summary>Loại minh chứng hợp lệ: Before / After (không gửi thì After để tương thích client cũ).</summary>
    private static string NormalizeProofType(string? proofType)
    {
        if (string.IsNullOrWhiteSpace(proofType))
            return MaintenanceProof.ProofTypeAfter;
        if (string.Equals(proofType.Trim(), MaintenanceProof.ProofTypeBefore, StringComparison.OrdinalIgnoreCase))
            return MaintenanceProof.ProofTypeBefore;
        if (string.Equals(proofType.Trim(), MaintenanceProof.ProofTypeAfter, StringComparison.OrdinalIgnoreCase))
            return MaintenanceProof.ProofTypeAfter;
        throw new BusinessRuleException("INVALID_PROOF_TYPE", "proofType must be Before or After.");
    }
}
