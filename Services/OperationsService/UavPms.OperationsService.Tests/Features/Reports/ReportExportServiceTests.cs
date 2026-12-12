using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Infrastructure.Services;
using Xunit;

namespace UavPms.OperationsService.Tests.Features.Reports;

public class ReportExportServiceTests : IDisposable
{
    private readonly string _testStorageDir;
    private readonly ReportExportService _service;

    public ReportExportServiceTests()
    {
        _testStorageDir = Path.Combine(Path.GetTempPath(), "uav_test_reports_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_testStorageDir);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["FileStorage:ReportsPath"] = _testStorageDir
            })
            .Build();

        _service = new ReportExportService(config, NullLogger<ReportExportService>.Instance);
    }

    public void Dispose()
    {
        if (Directory.Exists(_testStorageDir))
        {
            try
            {
                Directory.Delete(_testStorageDir, true);
            }
            catch
            {
                // Best effort cleanup in tests
            }
        }
    }

    [Fact]
    public async Task GenerateReportFileAsync_ShouldGenerateValidPdf_WhenFormatIsPdf()
    {
        // Arrange
        var report = new Report
        {
            Id = Guid.NewGuid(),
            Code = "BC-2026-0099",
            Title = "Báo cáo kiểm tra định kỳ ĐZ 500kV Thường Tín - Phố Nối",
            Type = ReportType.Periodic,
            Status = ReportStatus.Approved,
            Description = "Kiểm tra tình trạng cột và sứ cách điện",
            Region = new Region { Name = "Khu vực Thường Tín - Phố Nối", Code = "TT-PN" },
            CreatedByUser = new User { FullName = "Nguyễn Văn Kỹ Thuật" },
            ApprovedBy = new User { FullName = "Trần Văn Quản Lý" },
            ReportMissions = new List<ReportMission>
            {
                new ReportMission
                {
                    MissionId = Guid.NewGuid(),
                    Mission = new Mission
                    {
                        MissionCode = "MS-2026-01",
                        Title = "Bay quét đường dây đợt 1",
                        Status = MissionStatus.Completed,
                        PlannedStart = DateTime.UtcNow.AddDays(-2)
                    }
                }
            }
        };

        var anomalies = new List<DetectedAnomaly>
        {
            new DetectedAnomaly
            {
                Id = Guid.NewGuid(),
                Category = new DefectCategory { CategoryName = "Vỡ bát sứ cách điện", SeverityWeight = 3.5 },
                ConfidenceScore = 0.94,
                ValidationStatus = "Confirmed",
                CreatedAt = DateTime.UtcNow.AddDays(-1),
                Tower = new Tower { TowerCode = "T-571-01" },
                Media = new InspectionMedia
                {
                    Mission = new Mission { MissionCode = "MS-2026-01" }
                }
            }
        };

        // Act
        var (fileBytes, contentType, fileName) = await _service.GenerateReportFileAsync(report, anomalies, "pdf");

        // Assert
        fileBytes.Should().NotBeNullOrEmpty();
        contentType.Should().Be("application/pdf");
        fileName.Should().Be("BC-2026-0099.pdf");

        // PDF starts with %PDF
        var header = Encoding.ASCII.GetString(fileBytes, 0, 4);
        header.Should().Be("%PDF");
    }

    [Fact]
    public async Task GenerateReportFileAsync_ShouldGenerateValidExcel_WhenFormatIsExcel()
    {
        // Arrange
        var report = new Report
        {
            Id = Guid.NewGuid(),
            Code = "BC-2026-0098",
            Title = "Báo cáo khuyết tật nhiệt ảnh",
            Type = ReportType.Thermal,
            Status = ReportStatus.Pending,
            Region = new Region { Name = "Khu vực Hà Đông" }
        };

        var anomalies = new List<DetectedAnomaly>
        {
            new DetectedAnomaly
            {
                Id = Guid.NewGuid(),
                Category = new DefectCategory { CategoryName = "Phát nhiệt mối nối tiếp xúc" },
                ConfidenceScore = 0.88,
                CreatedAt = DateTime.UtcNow
            }
        };

        // Act
        var (fileBytes, contentType, fileName) = await _service.GenerateReportFileAsync(report, anomalies, "excel");

        // Assert
        fileBytes.Should().NotBeNullOrEmpty();
        contentType.Should().Be("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        fileName.Should().Be("BC-2026-0098.xlsx");

        // Excel file (ZIP archive) starts with PK (0x50, 0x4B)
        fileBytes[0].Should().Be(0x50);
        fileBytes[1].Should().Be(0x4B);
    }

    [Fact]
    public async Task GenerateReportFileFromSnapshotAsync_ShouldGenerateValidPdf_WhenSnapshotProvided()
    {
        // Arrange
        var snapshot = new ReportSnapshot
        {
            ReportId = Guid.NewGuid(),
            Code = "BC-2026-FROZEN",
            Title = "Báo cáo đóng băng định kỳ",
            Type = "Periodic",
            Status = "Approved",
            RegionName = "Khu vực Tây Bắc",
            ApprovedByName = "Trần Trưởng Phòng",
            TotalAnomalies = 1,
            Missions = new List<ReportSnapshotMission>
            {
                new() { MissionId = Guid.NewGuid(), MissionCode = "MS-FROZEN-01", Title = "Bay kiểm tra tuyến A", Status = "Completed" }
            },
            Anomalies = new List<ReportSnapshotAnomaly>
            {
                new()
                {
                    Id = Guid.NewGuid(),
                    CategoryName = "Ăn mòn ty néo",
                    TowerCode = "T-501",
                    ConfidenceScore = 0.91,
                    ValidationStatus = "Confirmed",
                    CreatedAt = DateTime.UtcNow
                }
            }
        };

        // Act
        var (fileBytes, contentType, fileName) = await _service.GenerateReportFileFromSnapshotAsync(snapshot, "pdf");

        // Assert
        fileBytes.Should().NotBeNullOrEmpty();
        contentType.Should().Be("application/pdf");
        fileName.Should().Be("BC-2026-FROZEN.pdf");
        var header = Encoding.ASCII.GetString(fileBytes, 0, 4);
        header.Should().Be("%PDF");
    }

    [Fact]
    public async Task GenerateReportFileFromSnapshotAsync_ShouldGenerateValidExcel_WhenSnapshotJsonProvided()
    {
        // Arrange
        var snapshot = new ReportSnapshot
        {
            ReportId = Guid.NewGuid(),
            Code = "BC-2026-EXCEL-FROZEN",
            Title = "Báo cáo Excel từ snapshot JSON",
            Type = "Specialized",
            Status = "Approved",
            RegionName = "Khu vực Đông Bắc",
            TotalAnomalies = 0
        };
        var snapshotJson = System.Text.Json.JsonSerializer.Serialize(snapshot, new System.Text.Json.JsonSerializerOptions
        {
            PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase
        });

        // Act
        var (fileBytes, contentType, fileName) = await _service.GenerateReportFileFromSnapshotAsync(snapshotJson, "excel");

        // Assert
        fileBytes.Should().NotBeNullOrEmpty();
        contentType.Should().Be("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        fileName.Should().Be("BC-2026-EXCEL-FROZEN.xlsx");
        fileBytes[0].Should().Be(0x50);
        fileBytes[1].Should().Be(0x4B);
    }

    [Theory]
    [InlineData(false, "BIÊN BẢN KIỂM TRA NHIỆM VỤ BAY", "NGƯỜI LẬP BIÊN BẢN", "QUẢN LÝ KHU VỰC", "Nguyễn Văn Mẫu")]
    [InlineData(true, "BIÊN BẢN NGHIỆM THU PHIẾU BẢO TRÌ", "KỸ THUẬT VIÊN THỰC HIỆN", "NGƯỜI NGHIỆM THU", "Trần Thị Mẫu")]
    public async Task V3Snapshot_RendersA4VietnameseSignaturesWithLiberationFallback(
        bool ticket, string title, string firstRole, string secondRole, string signer)
    {
        var fontDirectory = Directory.CreateDirectory(Path.Combine(_testStorageDir, "empty-font-dir"));
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["FileStorage:ReportsPath"] = _testStorageDir,
            ["Reports:FontDirectory"] = fontDirectory.FullName,
            ["Reports:IssuerName"] = "Không dùng tên cấu hình trong PDF V3"
        }).Build();
        var service = new ReportExportService(config, NullLogger<ReportExportService>.Instance);
        var snapshot = BuildV3Fixture(ticket, title);
        var json = System.Text.Json.JsonSerializer.Serialize(snapshot, new System.Text.Json.JsonSerializerOptions(
            System.Text.Json.JsonSerializerDefaults.Web));
        var (bytes, contentType, _) = await service.GenerateReportFileFromSnapshotAsync(json, "pdf");
        bytes.AsSpan().StartsWith("%PDF-"u8).Should().BeTrue();
        contentType.Should().Be("application/pdf");

        using var doc = UglyToad.PdfPig.PdfDocument.Open(bytes);
        var pages = doc.GetPages().ToArray();
        foreach (var page in pages)
        {
            ((double)page.Width).Should().BeApproximately(595.28, 1);
            ((double)page.Height).Should().BeApproximately(841.89, 1);
        }
        var firstPage = pages[0];
        var lastPage = pages[^1];
        var text = string.Concat(pages.Select(PageText));
        PageText(firstPage).Should().Contain(Compact(title)).And.Contain(Compact("TÓM TẮT"));
        // Đầu biên bản không còn tên hệ thống, quốc hiệu, tiêu ngữ, dòng ngày lập và ô "Khẩn cấp".
        text.Should().NotContain("UAV-PMS").And.NotContain(Compact("CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM"))
            .And.NotContain(Compact("Độc lập - Tự do - Hạnh phúc")).And.NotContain(Compact("ngày 12 tháng 12 năm 2026"))
            .And.NotContain(Compact("Khẩn cấp"));
        PageText(lastPage).Should().Contain(Compact(firstRole)).And.Contain(Compact(secondRole))
            .And.Contain(Compact("Ký, ghi rõ họ tên")).And.Contain(Compact(signer));
        text.Should().NotContain("N/A").And.NotContain(Compact("Không dùng tên cấu hình trong PDF V3"))
            .And.Contain("—");
        firstPage.Letters.Should().Contain(letter => letter.FontName != null &&
            letter.FontName.Contains("LiberationSerif", StringComparison.OrdinalIgnoreCase));
        SavePreviewIfRequested(ticket, bytes);
        AssertTechnicalTable(ticket, pages);
    }

    private static string PageText(UglyToad.PdfPig.Content.Page page) =>
        Compact(UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor.ContentOrderTextExtractor.GetText(page));

    private static string Compact(string value) => string.Concat(value.Where(c => !char.IsWhiteSpace(c))).Normalize();

    private static void AssertTechnicalTable(bool ticket, UglyToad.PdfPig.Content.Page[] pages)
    {
        var text = string.Concat(pages.Select(PageText));
        if (ticket)
        {
            pages.Length.Should().Be(1, "phiếu mẫu ngắn phải đủ cả bảng và chữ ký trên một trang");
            text.Should().Contain(Compact("Đã đóng")).And.Contain(Compact("Trước / Sau"))
                .And.Contain(Compact("Siết lại đầu nối")).And.Contain(Compact("Phạm Văn Mẫu"));
            return;
        }

        pages.Length.Should().BeGreaterThan(1);
        pages.Count(page => PageText(page).Contains(Compact("Tuyến / Vị trí cột"), StringComparison.Ordinal))
            .Should().BeGreaterThan(1);
        text.Should().Contain("COT-MAU-048");
    }

    private static ReportV3Snapshot BuildV3Fixture(bool ticket, string title)
    {
        var sealedAt = new DateTime(2026, 12, 11, 19, 30, 0, DateTimeKind.Utc);
        if (ticket)
            return new ReportV3Snapshot(title, "BC-MAU-PHIEU", 1, sealedAt, 1,
                new Dictionary<string, string?[]>
                {
                    ["Thông tin phiếu"] = ["TKT-MAU-001", "Khu vực mẫu", "COT-MAU-002", "Đứt sợi dây dẫn", "Mã khuyết tật: Mẫu"],
                    ["Người thực hiện và nghiệm thu"] = ["Kỹ thuật viên: Trần Thị Mẫu", "Người nghiệm thu: Phạm Văn Mẫu",
                        "Hoàn tất sửa chữa: 12/12/2026 01:00", "Nghiệm thu: 12/12/2026 02:30"],
                    ["Kết quả sửa chữa"] = ["Nguyên nhân: N/A", "Biện pháp: Siết lại đầu nối", "Cách thực hiện: N/A", "Ghi chú nghiệm thu: Đối chiếu minh chứng trước và sau."],
                    ["Minh chứng"] = ["Trước sửa chữa: 00000000-0000-0000-0000-000000000001", "Sau sửa chữa: 00000000-0000-0000-0000-000000000002"]
                },
                [new(Guid.Parse("00000000-0000-0000-0000-000000000001"), MaintenanceProof.ProofTypeBefore),
                 new(Guid.Parse("00000000-0000-0000-0000-000000000002"), MaintenanceProof.ProofTypeAfter)]);

        return new ReportV3Snapshot(title, "BC-MAU-BAY", 1, sealedAt, 1,
            new Dictionary<string, string?[]>
            {
                ["Thông tin nhiệm vụ"] = ["MS-MAU-001", "Kiểm tra hành lang tuyến mẫu", "Khu vực mẫu", null, "Lê Văn Mẫu",
                    "Kế hoạch: 12/12/2026 00:30 – 12/12/2026 02:30", "Thực tế: 12/12/2026 00:45 – 12/12/2026 02:30"],
                ["Thành viên"] = ["Kiểm tra viên: Nguyễn Văn Mẫu", "Chuyên viên phân tích: Trần Thị Mẫu"],
                ["Cột điện và kết quả kiểm tra"] = Enumerable.Range(1, 48)
                    .Select(i => $"DZ-MAU-01 / COT-MAU-{i:D3}: {(i % 4 == 0 ? "Bỏ qua" : "Đã kiểm tra")}").ToArray(),
                ["Khoảng cột"] = ["COT-MAU-001 – COT-MAU-002"],
                ["Khuyết tật đã xác nhận"] = ["Đứt sợi dây dẫn | COT-MAU-002 | Mã lỗi: 00000000-0000-0000-0000-000000000003"],
                ["Minh chứng"] = ["00000000-0000-0000-0000-000000000004 | AI: Đã phân tích | Thẩm định: Có phát hiện"]
            }, null);
    }

    private static void SavePreviewIfRequested(bool ticket, byte[] bytes)
    {
        var directory = Environment.GetEnvironmentVariable("UAV_PMS_PDF_PREVIEW_DIR");
        if (string.IsNullOrWhiteSpace(directory))
            return;
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(Path.Combine(directory, ticket ? "ClosedTicket.pdf" : "MissionAudit.pdf"), bytes);
    }

}
