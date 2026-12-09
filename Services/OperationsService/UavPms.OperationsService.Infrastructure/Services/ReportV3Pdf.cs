using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using UavPms.OperationsService.Domain.Entities;

namespace UavPms.OperationsService.Infrastructure.Services;

internal static class ReportV3Pdf
{
    internal static byte[] Render(ReportV3Snapshot snapshot, string? issuer, string fontFamily)
    {
        var document = Document.Create(root =>
        {
            root.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.MarginLeft(3, Unit.Centimetre);
                page.MarginRight(2, Unit.Centimetre);
                page.MarginTop(2, Unit.Centimetre);
                page.MarginBottom(2, Unit.Centimetre);
                page.DefaultTextStyle(s => s.FontFamily(fontFamily).FontSize(13).FontColor(Colors.Black));
                page.Header().AlignCenter().Text(t => t.CurrentPageNumber().Format(n => n == 1 ? "" : n?.ToString(CultureInfo.InvariantCulture) ?? ""));
                page.Content().Column(column =>
                {
                    column.Spacing(10);
                    column.Item().Row(row =>
                    {
                        row.RelativeItem(2).AlignCenter().Text(issuer ?? "UAV-PMS").Bold();
                        row.RelativeItem(3).Column(header =>
                        {
                            header.Item().AlignCenter().Text("CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM").FontSize(12).Bold();
                            header.Item().AlignCenter().Text("Độc lập - Tự do - Hạnh phúc").Bold();
                            header.Item().PaddingTop(3).AlignCenter().Width(112).LineHorizontal(0.5f);
                        });
                    });
                    var localDate = snapshot.SealedAt.AddHours(7).ToString("'ngày' dd 'tháng' MM 'năm' yyyy", CultureInfo.InvariantCulture);
                    column.Item().AlignRight().Text(localDate).Italic();
                    column.Item().AlignCenter().Text(snapshot.Title).FontSize(14).Bold();
                    column.Item().AlignCenter().Text($"Số: {snapshot.Code} · Bản {snapshot.Version}");
                    foreach (var (heading, rows) in snapshot.Sections)
                    {
                        column.Item().EnsureSpace(34).Column(section =>
                        {
                            section.Spacing(4);
                            section.Item().Text(heading).Bold();
                            var values = rows.Where(value => !string.IsNullOrWhiteSpace(value)).ToArray();
                            if (values.Length == 0)
                            {
                                section.Item().Text("Không ghi nhận.");
                                return;
                            }
                            foreach (var row in values)
                                section.Item().Text(row!.Replace("N/A", "Chưa ghi nhận", StringComparison.Ordinal));
                        });
                    }
                });
            });
        });
        return document.GeneratePdf();
    }
}

