using FluentValidation;
using MediatR;
using UavPms.OperationsService.Application.Features.Projects.DTOs;
using UavPms.OperationsService.Domain.Entities;

namespace UavPms.OperationsService.Application.Features.Projects.Commands;

public record CreateInspectionProjectCommand(
    string ProjectCode,
    string Name,
    string? Description,
    Guid RegionId,
    DateTime StartDate,
    DateTime EndDate,
    IReadOnlyCollection<Guid>? TransmissionLineIds,
    IReadOnlyCollection<Guid>? TowerIds) : IRequest<InspectionProjectDto>;

public record UpdateInspectionProjectCommand(
    Guid Id,
    string ProjectCode,
    string Name,
    string? Description,
    Guid RegionId,
    DateTime StartDate,
    DateTime EndDate) : IRequest<InspectionProjectDto>;

public record UpdateProjectTowersCommand(
    Guid Id,
    IReadOnlyCollection<Guid>? TransmissionLineIds,
    IReadOnlyCollection<Guid>? TowerIds) : IRequest<InspectionProjectDetailDto>;

public record ActivateInspectionProjectCommand(Guid Id) : IRequest<InspectionProjectDto>;

public record CompleteInspectionProjectCommand(Guid Id, string? EarlyCloseReason) : IRequest<InspectionProjectDto>;

public record CancelInspectionProjectCommand(Guid Id, string? Reason) : IRequest<InspectionProjectDto>;

public sealed class CreateInspectionProjectCommandValidator : AbstractValidator<CreateInspectionProjectCommand>
{
    public CreateInspectionProjectCommandValidator()
    {
        RuleFor(x => x.ProjectCode).NotEmpty().MaximumLength(InspectionProject.ProjectCodeMaxLength);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(InspectionProject.NameMaxLength);
        RuleFor(x => x.RegionId).NotEmpty();
    }
}

public sealed class UpdateInspectionProjectCommandValidator : AbstractValidator<UpdateInspectionProjectCommand>
{
    public UpdateInspectionProjectCommandValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.ProjectCode).NotEmpty().MaximumLength(InspectionProject.ProjectCodeMaxLength);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(InspectionProject.NameMaxLength);
        RuleFor(x => x.RegionId).NotEmpty();
    }
}

public sealed class CreateInspectionProjectCommandHandler : IRequestHandler<CreateInspectionProjectCommand, InspectionProjectDto>
{
    private readonly IInspectionProjectService _service;
    public CreateInspectionProjectCommandHandler(IInspectionProjectService service) => _service = service;

    public Task<InspectionProjectDto> Handle(CreateInspectionProjectCommand request, CancellationToken ct) =>
        _service.CreateAsync(new CreateInspectionProjectRequest(
            request.ProjectCode,
            request.Name,
            request.Description,
            request.RegionId,
            request.StartDate,
            request.EndDate,
            request.TransmissionLineIds,
            request.TowerIds), ct);
}

public sealed class UpdateInspectionProjectCommandHandler : IRequestHandler<UpdateInspectionProjectCommand, InspectionProjectDto>
{
    private readonly IInspectionProjectService _service;
    public UpdateInspectionProjectCommandHandler(IInspectionProjectService service) => _service = service;

    public Task<InspectionProjectDto> Handle(UpdateInspectionProjectCommand request, CancellationToken ct) =>
        _service.UpdateAsync(request.Id, new UpdateInspectionProjectRequest(
            request.ProjectCode,
            request.Name,
            request.Description,
            request.RegionId,
            request.StartDate,
            request.EndDate), ct);
}

public sealed class UpdateProjectTowersCommandHandler : IRequestHandler<UpdateProjectTowersCommand, InspectionProjectDetailDto>
{
    private readonly IInspectionProjectService _service;
    public UpdateProjectTowersCommandHandler(IInspectionProjectService service) => _service = service;

    public Task<InspectionProjectDetailDto> Handle(UpdateProjectTowersCommand request, CancellationToken ct) =>
        _service.UpdateTowersAsync(request.Id, new UpdateProjectTowersRequest(request.TransmissionLineIds, request.TowerIds), ct);
}

public sealed class ActivateInspectionProjectCommandHandler : IRequestHandler<ActivateInspectionProjectCommand, InspectionProjectDto>
{
    private readonly IInspectionProjectService _service;
    public ActivateInspectionProjectCommandHandler(IInspectionProjectService service) => _service = service;

    public Task<InspectionProjectDto> Handle(ActivateInspectionProjectCommand request, CancellationToken ct) =>
        _service.ActivateAsync(request.Id, ct);
}

public sealed class CompleteInspectionProjectCommandHandler : IRequestHandler<CompleteInspectionProjectCommand, InspectionProjectDto>
{
    private readonly IInspectionProjectService _service;
    public CompleteInspectionProjectCommandHandler(IInspectionProjectService service) => _service = service;

    public Task<InspectionProjectDto> Handle(CompleteInspectionProjectCommand request, CancellationToken ct) =>
        _service.CompleteAsync(request.Id, request.EarlyCloseReason, ct);
}

public sealed class CancelInspectionProjectCommandHandler : IRequestHandler<CancelInspectionProjectCommand, InspectionProjectDto>
{
    private readonly IInspectionProjectService _service;
    public CancelInspectionProjectCommandHandler(IInspectionProjectService service) => _service = service;

    public Task<InspectionProjectDto> Handle(CancelInspectionProjectCommand request, CancellationToken ct) =>
        _service.CancelAsync(request.Id, request.Reason, ct);
}
