using UavPms.OperationsService.Application.Features.Projects.DTOs;

namespace UavPms.OperationsService.Application.Features.Projects;

public interface IInspectionProjectService
{
    Task<PaginatedProjectsResponse> GetPagedAsync(
        int page,
        int pageSize,
        Guid? regionId,
        string? status,
        string? search,
        CancellationToken ct);

    Task<InspectionProjectDetailDto> GetByIdAsync(Guid projectId, CancellationToken ct);

    Task<InspectionProjectDto> CreateAsync(CreateInspectionProjectRequest request, CancellationToken ct);

    Task<InspectionProjectDto> UpdateAsync(Guid projectId, UpdateInspectionProjectRequest request, CancellationToken ct);

    Task<InspectionProjectDetailDto> UpdateTowersAsync(Guid projectId, UpdateProjectTowersRequest request, CancellationToken ct);

    Task<InspectionProjectDto> ActivateAsync(Guid projectId, CancellationToken ct);

    Task<InspectionProjectDto> CompleteAsync(Guid projectId, string? earlyCloseReason, CancellationToken ct);

    Task<InspectionProjectDto> CancelAsync(Guid projectId, string? reason, CancellationToken ct);

    Task<PaginatedMakeupTowersResponse> GetMakeupTowersAsync(Guid projectId, int page, int pageSize, CancellationToken ct);
}
