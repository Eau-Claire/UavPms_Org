using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using UavPms.AIInspectionService.Application.Features.FieldReports;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Interfaces.Repositories;

namespace UavPms.AIInspectionService.Application.Features.DefectCategories;

public sealed record GetDefectCategoriesQuery : IRequest<IReadOnlyList<DefectCategoryDto>>;

public sealed class GetDefectCategoriesQueryHandler
    : IRequestHandler<GetDefectCategoriesQuery, IReadOnlyList<DefectCategoryDto>>
{
    private readonly IGenericRepository<DefectCategory> _categoryRepo;

    public GetDefectCategoriesQueryHandler(IGenericRepository<DefectCategory> categoryRepo)
    {
        _categoryRepo = categoryRepo;
    }

    public async Task<IReadOnlyList<DefectCategoryDto>> Handle(
        GetDefectCategoriesQuery request,
        CancellationToken cancellationToken)
    {
        var all = await _categoryRepo.GetAllAsync(false);
        return all
            .OrderBy(c => string.Equals(c.CategoryCode, FieldReportRules.OtherCategoryCode, StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .ThenBy(c => c.Id)
            .Select(c => new DefectCategoryDto(
                c.Id,
                c.CategoryCode,
                c.CategoryName,
                c.SeverityWeight,
                c.IsEmergencyClass,
                string.Equals(c.CategoryCode, FieldReportRules.OtherCategoryCode, StringComparison.OrdinalIgnoreCase),
                c.Description))
            .ToList();
    }
}
