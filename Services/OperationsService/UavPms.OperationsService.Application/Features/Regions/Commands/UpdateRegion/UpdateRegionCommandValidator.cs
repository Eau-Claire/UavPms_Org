using FluentValidation;

namespace UavPms.OperationsService.Application.Features.Regions.Commands.UpdateRegion;

public sealed class UpdateRegionCommandValidator : AbstractValidator<UpdateRegionCommand>
{
    public UpdateRegionCommandValidator() => RegionFieldRules.Apply(this, c => c.Code, c => c.Name, c => c.Description);
}
