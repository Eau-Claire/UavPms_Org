using FluentValidation;

namespace UavPms.OperationsService.Application.Features.Regions.Commands.CreateRegion;

public sealed class CreateRegionCommandValidator : AbstractValidator<CreateRegionCommand>
{
    public CreateRegionCommandValidator() => RegionFieldRules.Apply(this, c => c.Code, c => c.Name, c => c.Description);
}
