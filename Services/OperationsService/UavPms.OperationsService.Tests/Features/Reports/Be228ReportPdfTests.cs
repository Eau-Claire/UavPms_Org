using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Infrastructure.Services;
using Xunit;

namespace UavPms.OperationsService.Tests.Features.Reports;

/// <summary>
/// BE-REQ-228 FR-006: biên bản nhiệm vụ không còn "Kết quả" từng cột và ô "Đã kiểm tra".
/// Snapshot cũ (đã niêm phong, có kết quả từng cột) vẫn dựng PDF được, chỉ đổi cách trình bày (HC-02).
/// </summary>
[Trait("Spec", "BE-REQ-228")]
public sealed class Be228ReportPdfTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "uav_be228_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, true);
    }

    [Theory]
    [Trait("Req", "FR-006")]
    [InlineData("Cột điện và kết quả kiểm tra", true)]   // snapshot cũ trước BE-REQ-224
    [InlineData("Tuyến kiểm tra được giao", false)]      // snapshot mới
    public async Task FR006_MissionPdf_HasNoPerTowerResult_OldSnapshotStillRenders(string targetSection, bool legacyRows)
    {
        var snapshot = BuildMissionSnapshot(targetSection, legacyRows);
        var json = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        var (bytes, contentType, _) = await CreateService().GenerateReportFileFromSnapshotAsync(json, "pdf");

        contentType.Should().Be("application/pdf");
        using var doc = UglyToad.PdfPig.PdfDocument.Open(bytes);
        var text = string.Concat(doc.GetPages().Select(PageText));
        text.Should().Contain("COT-MAU-001").And.Contain("COT-MAU-006");
        text.Should().NotContain(Compact("Đã kiểm tra")).And.NotContain(Compact("Bỏ qua"))
            .And.NotContain(Compact("Chưa kiểm tra")).And.NotContain(Compact("Kết quả"));
    }

    private ReportExportService CreateService()
    {
        Directory.CreateDirectory(_dir);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["FileStorage:ReportsPath"] = _dir
        }).Build();
        return new ReportExportService(config, NullLogger<ReportExportService>.Instance);
    }

    private static ReportV3Snapshot BuildMissionSnapshot(string targetSection, bool legacyRows)
    {
        var towers = Enumerable.Range(1, 6).Select(i => legacyRows
            ? $"DZ-MAU-01 / COT-MAU-{i:D3}: {(i % 2 == 0 ? "Bỏ qua" : "Đã kiểm tra")}"
            : $"DZ-MAU-01 / COT-MAU-{i:D3}").ToArray();
        return new ReportV3Snapshot("BIÊN BẢN KIỂM TRA NHIỆM VỤ BAY", "BC-MAU-228", 1,
            new DateTime(2026, 12, 12, 3, 0, 0, DateTimeKind.Utc), 0,
            new Dictionary<string, string?[]>
            {
                ["Thông tin nhiệm vụ"] = ["MS-MAU-228", "Kiểm tra tuyến mẫu", "Khu vực mẫu", null, "Lê Văn Mẫu",
                    "Kế hoạch: 12/12/2026 08:00 – 12/12/2026 10:00", "Thực tế: 12/12/2026 08:10 – 12/12/2026 09:50"],
                ["Thành viên"] = ["Kiểm tra viên: Nguyễn Văn Mẫu"],
                [targetSection] = towers,
                ["Khoảng cột"] = [],
                ["Khuyết tật đã xác nhận"] = [],
                ["Minh chứng"] = []
            }, null);
    }

    private static string PageText(UglyToad.PdfPig.Content.Page page) =>
        Compact(UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor.ContentOrderTextExtractor.GetText(page));

    private static string Compact(string value) => string.Concat(value.Where(c => !char.IsWhiteSpace(c))).Normalize();
}
