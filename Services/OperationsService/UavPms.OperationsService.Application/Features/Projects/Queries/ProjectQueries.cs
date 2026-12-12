using FluentValidation;
using MediatR;
using UavPms.OperationsService.Application.Common.Validation;
using UavPms.OperationsService.Application.Features.Projects.DTOs;

namespace UavPms.OperationsService.Application.Features.Projects.Queries;

public record GetInspectionProjectsQuery(
    int Page = 1,
    int PageSize = 10,
    Guid? RegionId = null,
    string? Status = null,
    string? Search = null) : IRequest<PaginatedProjectsResponse>;

public record GetInspectionProjectByIdQuery(Guid Id) : IRequest<InspectionProjectDetailDto>;

public sealed class GetInspectionProjectsQueryValidator : AbstractValidator<GetInspectionProjectsQuery>
{
    public GetInspectionProjectsQueryValidator() => PaginationRules.Apply(this, q => q.Page, q => q.PageSize);
}

public sealed class GetInspectionProjectsQueryHandler : IRequestHandler<GetInspectionProjectsQuery, PaginatedProjectsResponse>
{
    private readonly IInspectionProjectService _service;
    public GetInspectionProjectsQueryHandler(IInspectionProjectService service) => _service = service;

    public Task<PaginatedProjectsResponse> Handle(GetInspectionProjectsQuery request, CancellationToken ct) =>
        _service.GetPagedAsync(request.Page, request.PageSize, request.RegionId, request.Status, request.Search, ct);
}

public sealed class GetInspectionProjectByIdQueryHandler : IRequestHandler<GetInspectionProjectByIdQuery, InspectionProjectDetailDto>
{
    private readonly IInspectionProjectService _service;
    public GetInspectionProjectByIdQueryHandler(IInspectionProjectService service) => _service = service;

    public Task<InspectionProjectDetailDto> Handle(GetInspectionProjectByIdQuery request, CancellationToken ct) =>
        _service.GetByIdAsync(request.Id, ct);
}
