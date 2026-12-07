using System;
using UavPms.OperationsService.Domain.Entities;

namespace UavPms.OperationsService.Application.Features.Regions.DTOs;

public record RegionDto(
    Guid Id,
    string Code,
    string Name,
    string? Description,
    bool IsActive,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    string? GeomWkt,
    Guid? ParentId = null,
    string Type = ""
)
{
    // Giữ tên cũ vì các màn chọn khu vực ở FE vẫn đọc `regionName`.
    public string RegionName => Name;

    public static RegionDto From(Region region) => new(
        region.Id,
        region.Code,
        region.Name,
        // Chưa có cột Description: giữ null; IsActive phản ánh trạng thái hoạt động thật trong DB (BE-REQ-208).
        null,
        region.IsActive,
        region.CreatedAt,
        region.UpdatedAt,
        region.Geom?.AsText(),
        region.ParentId,
        region.Type);
}
