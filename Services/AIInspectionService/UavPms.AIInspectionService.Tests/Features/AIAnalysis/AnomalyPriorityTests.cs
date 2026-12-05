using System.Text.Json;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Moq;
using UavPms.AIInspectionService.API.Controllers;
using UavPms.AIInspectionService.Application.Common.Security;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Interfaces.Repositories;

namespace UavPms.AIInspectionService.Tests.Features.AIAnalysis;

/// <summary>Chi tiết sự cố trả mức ưu tiên (Emergency/High) cùng luật với phiếu bảo trì tự sinh để FE hiện "Khẩn cấp / Cao".</summary>
public class AnomalyPriorityTests
{
    [Theory]
    [InlineData(true, "Emergency")]
    [InlineData(false, "High")]
    public async Task Detail_returns_priority_from_defect_category(bool isEmergencyClass, string expected)
    {
        var anomaly = new DetectedAnomaly
        {
            Id = Guid.NewGuid(),
            BoundingBox = "{}",
            ValidationStatus = DetectedAnomaly.StatusInReview,
            Category = new DefectCategory { CategoryName = "Loại lỗi", SeverityWeight = 0.9, IsEmergencyClass = isEmergencyClass },
        };
        var repository = new Mock<IAnomalyRepository>();
        repository.Setup(r => r.GetByIdWithDetailAsync(anomaly.Id)).ReturnsAsync(anomaly);
        var access = new Mock<IMissionAccessPolicy>();
        access.Setup(p => p.CanViewAsync(It.IsAny<Mission?>())).ReturnsAsync(true);
        var controller = new AnomaliesController(repository.Object, Mock.Of<ISender>(), access.Object);

        var result = await controller.GetAnomalyById(anomaly.Id);

        var body = Assert.IsType<ApiResponse>(Assert.IsType<OkObjectResult>(result).Value);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(body.Data));
        Assert.Equal(expected, json.RootElement.GetProperty("priority").GetString());
        Assert.Equal(isEmergencyClass, json.RootElement.GetProperty("isEmergency").GetBoolean());
    }
}
