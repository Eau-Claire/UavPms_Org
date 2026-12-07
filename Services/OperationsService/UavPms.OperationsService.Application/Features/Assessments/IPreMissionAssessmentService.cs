using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UavPms.OperationsService.Application.Features.Assessments.DTOs;
using UavPms.OperationsService.Domain.Entities;

namespace UavPms.OperationsService.Application.Features.Assessments;

public interface IPreMissionAssessmentService
{
    Task<PreMissionAssessment> CreateAsync(
        Guid regionId,
        DateTime plannedStart,
        DateTime plannedEnd,
        IReadOnlyCollection<Guid> towerIds,
        CancellationToken ct);

    Task<PreMissionAssessment> CreateAsync(
        Guid regionId,
        DateTime plannedStart,
        DateTime plannedEnd,
        IReadOnlyCollection<Guid> towerIds,
        string? boundaryWkt,
        string? idempotencyKey,
        CancellationToken ct,
        int requiredInspectors = 1,
        int requiredAnalysts = 1,
        int requiredTechnicians = 1,
        int maxDronesLimit = 1,
        Guid? projectId = null);

    Task<PreMissionAssessment> GetAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<PreMissionAssessment>> ListAsync(CancellationToken ct);
    Task<IReadOnlyList<PreMissionAssessment>> ListAsync(string? status, CancellationToken ct);
    /// <summary>Danh sách có tìm kiếm theo mã PMA, vùng, nhiệm vụ, cột điện hoặc Manager (lọc trong SQL trước khi giới hạn 100).</summary>
    Task<IReadOnlyList<PreMissionAssessment>> ListAsync(string? status, string? search, CancellationToken ct);
    Task<PreMissionAssessment> EvaluateAsync(Guid id, CancellationToken ct);
    Task<Mission> CreateMissionFromAssessmentAsync(CreateMissionFromAssessmentRequest request, CancellationToken ct);
    Task<Mission> CreateMissionAsync(Guid assessmentId, string title, Guid inspectorId, Guid droneId, CancellationToken ct);
    Task<DraftMissionDto> GetDraftMissionAsync(Guid missionId, CancellationToken ct);
    Task<DraftMissionDto> UpdateDraftMissionAsync(Guid missionId, UpdateDraftMissionRequest request, CancellationToken ct);
    Task<Mission> DispatchDraftMissionAsync(Guid missionId, DispatchDraftMissionRequest? request, CancellationToken ct);
    Task<PreMissionAssessment> MarkCompletedAsync(Guid assessmentId, Guid? missionId, CancellationToken ct);
    Task<PreMissionAssessment> CancelAsync(Guid id, string? reason, CancellationToken ct);
}
