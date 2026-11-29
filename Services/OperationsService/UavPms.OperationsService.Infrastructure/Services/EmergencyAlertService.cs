using UavPms.OperationsService.Domain.Enums;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Alerts;
using UavPms.OperationsService.Application.Features.Alerts.DTOs;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.Shared.Contracts.Events;

namespace UavPms.OperationsService.Infrastructure.Services;

public class EmergencyAlertService : IEmergencyAlertService
{
    private readonly ApplicationDbContext _db;
    private readonly ILogger<EmergencyAlertService> _logger;
    private readonly ICurrentUserServices _currentUser;

    public EmergencyAlertService(
        ApplicationDbContext db,
        ILogger<EmergencyAlertService> logger,
        ICurrentUserServices currentUser)
    {
        _db = db;
        _logger = logger;
        _currentUser = currentUser;
    }

    /// <summary>Cảnh báo của các nhiệm vụ người gọi được xem (spec §4, lọc trong SQL).</summary>
    private IQueryable<EmergencyAlert> VisibleAlerts
    {
        get
        {
            if (RegionScope.IsSystemAdmin(_currentUser))
                return _db.EmergencyAlerts;
            var missionIds = MissionScope.VisibleIds(_db, _currentUser);
            return _db.EmergencyAlerts.Where(a => missionIds.Contains(a.Anomaly!.Media!.MissionId));
        }
    }

    public async Task<List<ActiveEmergencyAlertDto>> GetActiveAlertsAsync(CancellationToken ct = default)
    {
        var alerts = await VisibleAlerts
            .AsNoTracking()
            .Include(a => a.Anomaly!)
                .ThenInclude(an => an.Tower)
            .Include(a => a.Anomaly!)
                .ThenInclude(an => an.Media)
            .Include(a => a.Anomaly)
                .ThenInclude(an => an!.Category)
            .Where(a => a.Status == "Open")
            .OrderByDescending(a => a.TriggeredAt)
            .ToListAsync(ct);

        return alerts.Select(MapToActiveDto).ToList();
    }

    public async Task<PaginatedAlertsResponse> GetAlertHistoryAsync(string? status, int page, int pageSize, CancellationToken ct = default)
    {
        if (page < 1) page = 1;
        if (pageSize < 1) pageSize = 10;
        if (pageSize > 100) pageSize = 100;

        var query = VisibleAlerts
            .AsNoTracking()
            .Include(a => a.Anomaly!)
                .ThenInclude(an => an.Tower)
            .Include(a => a.Anomaly!)
                .ThenInclude(an => an.Media)
            .Include(a => a.ReviewedBy)
            .Include(a => a.Anomaly)
                .ThenInclude(an => an!.Category)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(status))
        {
            var trimmedStatus = status.Trim().ToLower();
            query = query.Where(a => a.Status.ToLower() == trimmedStatus);
        }

        var totalCount = await query.CountAsync(ct);

        var items = await query
            .OrderByDescending(a => a.TriggeredAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(a => new EmergencyAlertHistoryDto
            {
                Id = a.Id,
                TowerCode = a.Anomaly != null && a.Anomaly.Tower != null ? a.Anomaly.Tower.TowerCode : "N/A",
                AlertType = a.Anomaly != null && a.Anomaly.Category != null ? a.Anomaly.Category.CategoryName : "Critical Hazard",
                Priority = a.Priority,
                Status = a.Status,
                TriggeredAt = a.TriggeredAt,
                ResolvedAt = a.ResolvedAt,
                ReviewedBy = a.ReviewedBy != null ? (!string.IsNullOrWhiteSpace(a.ReviewedBy.FullName) ? a.ReviewedBy.FullName : a.ReviewedBy.Email) : null,
                Notes = a.Notes
            })
            .ToListAsync(ct);

        return new PaginatedAlertsResponse
        {
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize,
            Items = items
        };
    }

    public async Task<EmergencyAlertDetailDto?> GetAlertByIdAsync(Guid id, CancellationToken ct = default)
    {
        var alert = await VisibleAlerts
            .AsNoTracking()
            .Include(a => a.Anomaly!)
                .ThenInclude(an => an.Tower)
            .Include(a => a.Anomaly!)
                .ThenInclude(an => an.Media)
            .Include(a => a.ReviewedBy)
            .Include(a => a.Anomaly)
                .ThenInclude(an => an!.Category)
            .Include(a => a.AlertEscalations)
                .ThenInclude(e => e.EscalatedByUser)
            .Include(a => a.AlertEscalations)
                .ThenInclude(e => e.EscalatedToUser)
            .FirstOrDefaultAsync(a => a.Id == id, ct);

        if (alert == null) return null;

        return MapToDetailDto(alert);
    }

    public async Task<bool> ReviewAlertAsync(Guid id, Guid reviewerId, ReviewEmergencyAlertRequest request, CancellationToken ct = default)
    {
        var alert = await VisibleAlerts.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (alert == null) return false;

        if (string.Equals(alert.Status, "Resolved", StringComparison.OrdinalIgnoreCase))
            throw new BusinessRuleException("ALERT_ALREADY_RESOLVED", "Emergency alert has already been resolved.");

        string normalizedStatus;
        if (string.Equals(request.Status, "Acknowledged", StringComparison.OrdinalIgnoreCase))
        {
            normalizedStatus = "Acknowledged";
        }
        else if (string.Equals(request.Status, "Resolved", StringComparison.OrdinalIgnoreCase))
        {
            normalizedStatus = "Resolved";
        }
        else
        {
            throw new BusinessRuleException("INVALID_ALERT_STATUS", $"Invalid alert status '{request.Status}'. Allowed values: Acknowledged, Resolved.");
        }

        alert.Status = normalizedStatus;
        if (normalizedStatus == "Resolved")
        {
            alert.ResolvedAt = DateTime.UtcNow;
        }
        alert.ReviewedById = reviewerId;
        alert.Notes = request.Notes;
        alert.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);
        _logger.LogInformation("EmergencyAlert {AlertId} reviewed by {UserId}: Status = {Status}", id, reviewerId, normalizedStatus);
        return true;
    }

    private static ActiveEmergencyAlertDto MapToActiveDto(EmergencyAlert a)
    {
        return new ActiveEmergencyAlertDto
        {
            Id = a.Id,
            AnomalyId = a.AnomalyId,
            TowerId = a.Anomaly?.TowerId,
            TowerCode = a.Anomaly?.Tower?.TowerCode ?? "N/A",
            AlertType = a.Anomaly?.Category?.CategoryName ?? "Wildfire / Flashover",
            CategoryName = a.Anomaly?.Category?.CategoryName ?? "Insulator Flashover",
            Priority = string.IsNullOrWhiteSpace(a.Priority) ? "Critical" : a.Priority,
            Status = a.Status,
            DeliveryLatencySeconds = a.ReceivedAt.HasValue ? Math.Max(0, (int)(a.ReceivedAt.Value - a.TriggeredAt).TotalSeconds) : 0,
            TriggeredAt = a.TriggeredAt,
            Location = new AlertLocationDto
            {
                Latitude = a.Anomaly?.Tower?.Geom?.Coordinate.Y ?? a.Anomaly?.Location?.Y,
                Longitude = a.Anomaly?.Tower?.Geom?.Coordinate.X ?? a.Anomaly?.Location?.X,
                TowerCode = a.Anomaly?.Tower?.TowerCode
            },
            Evidence = new AlertEvidenceDto
            {
                MediaUrl = a.Anomaly?.ImageUrl ?? a.Anomaly?.CropUrl,
                BoundingBox = a.Anomaly?.BoundingBox,
                ConfidenceScore = a.Anomaly?.ConfidenceScore
            }
        };
    }

    private static EmergencyAlertDetailDto MapToDetailDto(EmergencyAlert a)
    {
        return new EmergencyAlertDetailDto
        {
            Id = a.Id,
            AnomalyId = a.AnomalyId,
            TowerId = a.Anomaly?.TowerId,
            TowerCode = a.Anomaly?.Tower?.TowerCode ?? "N/A",
            MissionId = a.Anomaly?.Media?.MissionId ?? Guid.Empty,
            AlertType = a.Anomaly?.Category?.CategoryName ?? "Wildfire / Flashover",
            CategoryName = a.Anomaly?.Category?.CategoryName ?? "Insulator Flashover",
            Priority = string.IsNullOrWhiteSpace(a.Priority) ? "Critical" : a.Priority,
            Status = a.Status,
            DeliveryLatencySeconds = a.ReceivedAt.HasValue ? Math.Max(0, (int)(a.ReceivedAt.Value - a.TriggeredAt).TotalSeconds) : 0,
            TriggeredAt = a.TriggeredAt,
            ReceivedAt = a.ReceivedAt,
            ResolvedAt = a.ResolvedAt,
            ReviewedByUserId = a.ReviewedById,
            ReviewedByName = a.ReviewedBy != null ? (!string.IsNullOrWhiteSpace(a.ReviewedBy.FullName) ? a.ReviewedBy.FullName : a.ReviewedBy.Email) : null,
            Notes = a.Notes,
            Location = new AlertLocationDto
            {
                Latitude = a.Anomaly?.Tower?.Geom?.Coordinate.Y ?? a.Anomaly?.Location?.Y,
                Longitude = a.Anomaly?.Tower?.Geom?.Coordinate.X ?? a.Anomaly?.Location?.X,
                TowerCode = a.Anomaly?.Tower?.TowerCode
            },
            Evidence = new AlertEvidenceDto
            {
                MediaUrl = a.Anomaly?.ImageUrl ?? a.Anomaly?.CropUrl,
                BoundingBox = a.Anomaly?.BoundingBox,
                ConfidenceScore = a.Anomaly?.ConfidenceScore
            },
            Escalations = a.AlertEscalations.Select(e => new AlertEscalationDto
            {
                Id = e.Id,
                EscalatedBy = e.EscalatedBy,
                EscalatedByName = e.EscalatedByUser != null ? (!string.IsNullOrWhiteSpace(e.EscalatedByUser.FullName) ? e.EscalatedByUser.FullName : e.EscalatedByUser.Email) : "Analyst",
                EscalatedTo = e.EscalatedTo,
                EscalatedToName = e.EscalatedToUser != null ? (!string.IsNullOrWhiteSpace(e.EscalatedToUser.FullName) ? e.EscalatedToUser.FullName : e.EscalatedToUser.Email) : "Manager",
                Reason = e.Reason,
                EscalatedAt = e.EscalatedAt
            }).OrderByDescending(e => e.EscalatedAt).ToList()
        };
    }
}
