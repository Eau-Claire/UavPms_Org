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
    IReadOnlyList<Guid>? TransmissionLineIds) : IRequest<InspectionProjectDto>;

public record UpdateInspectionProjectCommand(
    Guid Id,
    string ProjectCode,
    string Name,
    string? Description,
    Guid RegionId,
    DateTime StartDate,
    DateTime EndDate,
    IReadOnlyList<Guid>? TransmissionLineIds) : IRequest<InspectionProjectDto>;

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
        // BE-REQ-230 FR-001: dự án mới gắn 1..n tuyến.
        RuleFor(x => x.TransmissionLineIds).NotEmpty();
        RuleForEach(x => x.TransmissionLineIds).NotEqual(Guid.Empty);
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
        // Null = giữ nguyên tập tuyến; gửi lên thì phải có ít nhất 1 tuyến.
        RuleFor(x => x.TransmissionLineIds).NotEmpty().When(x => x.TransmissionLineIds != null);
        RuleForEach(x => x.TransmissionLineIds).NotEqual(Guid.Empty);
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
            request.TransmissionLineIds), ct);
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
            request.EndDate,
            request.TransmissionLineIds), ct);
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
