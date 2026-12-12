using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using UavPms.OperationsService.Domain.Entities;

namespace UavPms.OperationsService.Infrastructure.Services;

internal static class ReportV3Pdf
{
    private const string Missing = "—";
    private const string HeaderGray = "#F1F5F9";
    private const string GridGray = "#A9B2BD";
    private const string MissionTitle = "BIÊN BẢN KIỂM TRA NHIỆM VỤ BAY";
    private const string TicketTitle = "BIÊN BẢN NGHIỆM THU PHIẾU BẢO TRÌ";
    private const string MissionInfo = "Thông tin nhiệm vụ";
    private const string TicketInfo = "Thông tin phiếu";
    private const string Participants = "Thành viên";
    private const string TicketPeople = "Người thực hiện và nghiệm thu";
    private const string Targets = "Cột điện và kết quả kiểm tra";
    private const string AssignedRoute = ProjectMissionProgressCutover.AssignedRouteSection;
    private const string Spans = "Khoảng cột";
    private const string Defects = "Khuyết tật đã xác nhận";
    private const string Evidence = "Minh chứng";
    private const string Repair = "Kết quả sửa chữa";

    internal static byte[] Render(ReportV3Snapshot snapshot, string fontFamily)
    {
        // Snapshot cũ không có discriminator. Dùng mục có sẵn hoặc tiêu đề đã chốt; không đọc dữ liệu live.
        var ticket = snapshot.Sections.ContainsKey(TicketInfo) || snapshot.Title == TicketTitle;
        return Document.Create(root => root.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.MarginLeft(3, Unit.Centimetre);
            page.MarginRight(2, Unit.Centimetre);
            page.MarginTop(2, Unit.Centimetre);
            page.MarginBottom(2, Unit.Centimetre);
            page.DefaultTextStyle(s => s.FontFamily(fontFamily).FontSize(13).FontColor(Colors.Black));
            page.Header().SkipOnce().PaddingRight(1, Unit.Centimetre).AlignCenter()
                .Text(text => text.CurrentPageNumber());
            page.Content().Column(body => ComposeBody(body, snapshot, ticket));
        })).GeneratePdf();
    }

    private static void ComposeBody(ColumnDescriptor body, ReportV3Snapshot snapshot, bool ticket)
    {
        body.Spacing(6);
        body.Item().Element(container => Letterhead(container, snapshot, ticket));
        body.Item().Element(container => Summary(container, snapshot, ticket));
        var rendered = ticket ? TicketBody(body, snapshot) : MissionBody(body, snapshot);
        foreach (var (heading, rows) in snapshot.Sections)
        {
            if (!rendered.Contains(heading))
                AddTable(body, heading, "Nội dung", "Chi tiết", (rows ?? []).Select(row => Split(row, ": ")));
        }

        var people = Rows(snapshot, ticket ? TicketPeople : Participants);
        var first = Named(people, ticket ? "Kỹ thuật viên" : "Kiểm tra viên");
        var second = ticket ? Named(people, "Người nghiệm thu") : null;
        body.Item().PaddingTop(6).ShowEntire().Element(container => Signatures(container, ticket, first, second));
    }

    private static void Letterhead(IContainer container, ReportV3Snapshot snapshot, bool ticket)
    {
        container.Column(column =>
        {
            column.Spacing(6);
            column.Item().Row(row =>
            {
                row.RelativeItem(1).AlignCenter().Text("UAV-PMS").Bold();
                row.RelativeItem(3).AlignRight().Column(motto =>
                {
                    motto.Item().AlignCenter().Text("CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM").Bold();
                    motto.Item().AlignCenter().Text("Độc lập - Tự do - Hạnh phúc").Bold();
                    motto.Item().PaddingTop(3).AlignCenter().Width(112).LineHorizontal(0.6f);
                });
            });
            var date = snapshot.SealedAt.AddHours(7)
                .ToString("'ngày' dd 'tháng' MM 'năm' yyyy", CultureInfo.InvariantCulture);
            column.Item().AlignRight().Text(date).Italic();
            column.Item().PaddingTop(4).AlignCenter().Text(ticket ? TicketTitle : MissionTitle).FontSize(14).Bold();
            column.Item().AlignCenter().Text($"Số: {Value(snapshot.Code)} · Bản {snapshot.Version}");
        });
    }

    private static void Summary(IContainer container, ReportV3Snapshot snapshot, bool ticket)
    {
        var fields = ticket ? TicketSummary(snapshot) : MissionSummary(snapshot);
        container.ShowEntire().Column(column =>
        {
            column.Spacing(4);
            column.Item().Text("TÓM TẮT").Bold();
            column.Item().Row(row =>
            {
                foreach (var (label, value) in fields)
                    Cell(row.RelativeItem(), header: true).Column(item =>
                    {
                        item.Item().AlignCenter().Text(label).Bold();
                        item.Item().PaddingTop(3).AlignCenter().Text(value);
                    });
            });
        });
    }

    private static (string, string)[] MissionSummary(ReportV3Snapshot snapshot)
    {
        if (snapshot.Sections.ContainsKey(AssignedRoute))
            return [("Khiếm khuyết", Number(snapshot.TotalAnomalies)), ("Khẩn cấp", Missing)];

        var targets = Rows(snapshot, Targets);
        var checkedCount = targets.Count(row => Split(row, ": ").Detail == "Đã kiểm tra");
        return [
            ("Tổng cột kiểm tra", CountText(snapshot, Targets, targets.Length)),
            ("Đã kiểm tra", CountText(snapshot, Targets, checkedCount)),
            ("Khiếm khuyết", Number(snapshot.TotalAnomalies)),
            // Snapshot cũ không lưu priority từng lỗi; không được suy luận là 0.
            ("Khẩn cấp", Missing)
        ];
    }

    private static (string, string)[] TicketSummary(ReportV3Snapshot snapshot)
    {
        var proofs = snapshot.Proofs;
        var rows = Rows(snapshot, Evidence);
        var before = proofs?.Count(p => p.Type == MaintenanceProof.ProofTypeBefore)
            ?? rows.Count(row => row?.StartsWith("Trước sửa chữa:", StringComparison.Ordinal) == true);
        var after = proofs?.Count(p => p.Type == MaintenanceProof.ProofTypeAfter)
            ?? rows.Count(row => row?.StartsWith("Sau sửa chữa:", StringComparison.Ordinal) == true);
        var proofCount = proofs is null && !snapshot.Sections.ContainsKey(Evidence) ? Missing : $"{before} / {after}";
        return [("Mã phiếu", Value(Rows(snapshot, TicketInfo).FirstOrDefault())), ("Mức độ", Missing),
            ("Trạng thái", "Đã đóng"), ("Trước / Sau", proofCount)];
    }

    private static string[] MissionBody(ColumnDescriptor body, ReportV3Snapshot snapshot)
    {
        AddInformation(body, "Thông tin chung", Rows(snapshot, MissionInfo),
            ["Mã nhiệm vụ", "Tên nhiệm vụ", "Khu vực", "Đợt kiểm tra", "Quản lý phụ trách", "Kế hoạch", "Thực tế"]);
        AddTable(body, "Thành viên đội bay", "Vai trò", "Họ và tên", Rows(snapshot, Participants).Select(row => Split(row, ": ")));
        var hasAssignedRoute = snapshot.Sections.ContainsKey(AssignedRoute);
        if (hasAssignedRoute)
            AddTable(body, AssignedRoute, "Tuyến / Vị trí cột", null, Rows(snapshot, AssignedRoute).Select(row => (Value(row), Missing)));
        else
            AddTable(body, Targets, "Tuyến / Vị trí cột", "Kết quả", Rows(snapshot, Targets).Select(row => Split(row, ": ", fromEnd: true)), centerDetail: true, detailShare: 0.34f);
        AddTable(body, Spans, "Mã khoảng cột", null, Rows(snapshot, Spans).Select(row => (Value(row), Missing)));
        AddTable(body, Defects, "Loại khiếm khuyết", "Tài sản / Mã khiếm khuyết", Rows(snapshot, Defects).Select(row => Split(row, " | ")), detailShare: 0.6f);
        AddTable(body, Evidence, "Mã tư liệu", "Phân tích / Thẩm định", Rows(snapshot, Evidence).Select(row => Split(row, " | ")), detailShare: 0.4f);
        return [MissionInfo, Participants, hasAssignedRoute ? AssignedRoute : Targets, Spans, Defects, Evidence];
    }

    private static string[] TicketBody(ColumnDescriptor body, ReportV3Snapshot snapshot)
    {
        AddInformation(body, "Thông tin chung", Rows(snapshot, TicketInfo),
            ["Mã phiếu", "Khu vực", "Vị trí cột / Khoảng cột", "Loại khiếm khuyết", "Mã khiếm khuyết"]);
        AddTable(body, TicketPeople, "Thông tin", "Chi tiết", Rows(snapshot, TicketPeople).Select(row => Split(row, ": ")),
            numbered: false, detailShare: 0.6f, showHeader: false);
        AddTable(body, Repair, "Nội dung kỹ thuật", "Chi tiết", Rows(snapshot, Repair).Select(row => Split(row, ": ")), allowLongText: true);
        AddTable(body, "Minh chứng trước và sau sửa chữa", "Giai đoạn", "Mã minh chứng",
            Rows(snapshot, Evidence).Select(row => Split(row, ": ")), detailShare: 0.6f);
        return [TicketInfo, TicketPeople, Repair, Evidence];
    }

    private static void AddInformation(ColumnDescriptor body, string heading, string?[] values, string[] labels)
    {
        var fields = labels.Select((label, index) => (label, Field(values.ElementAtOrDefault(index), label)))
            .Concat(values.Skip(labels.Length).Select(row => Split(row, ": ")));
        AddTable(body, heading, "Thông tin", "Chi tiết", fields, numbered: false, allowLongText: true, detailShare: 0.66f, showHeader: false);
    }

    private static void AddTable(ColumnDescriptor body, string heading, string labelHeader, string? detailHeader,
        IEnumerable<(string Label, string Detail)> rows, bool numbered = true, bool centerDetail = false, bool allowLongText = false,
        float detailShare = 0.5f, bool showHeader = true)
    {
        var entries = rows.ToArray();
        body.Item().EnsureSpace(60).Column(section =>
        {
            section.Spacing(4);
            section.Item().Text(Value(heading)).Bold();
            section.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    if (numbered)
                        columns.ConstantColumn(40);
                    columns.RelativeColumn(1 - detailShare);
                    if (detailHeader != null)
                        columns.RelativeColumn(detailShare);
                });
                if (showHeader)
                    WriteHeader(table, labelHeader, detailHeader, numbered, centerDetail);
                WriteRows(table, entries, numbered, detailHeader != null, centerDetail, allowLongText);
            });
        });
    }

    private static void WriteHeader(TableDescriptor table, string label, string? detail, bool numbered, bool centerDetail)
    {
        table.Header(header =>
        {
            if (numbered)
                Cell(header.Cell(), true).AlignCenter().Text("STT").Bold();
            Cell(header.Cell(), true).Text(label).Bold();
            if (detail == null)
                return;
            var cell = Cell(header.Cell(), true);
            if (centerDetail)
                cell = cell.AlignCenter();
            cell.Text(detail).Bold();
        });
    }

    private static void WriteRows(TableDescriptor table, (string Label, string Detail)[] entries,
        bool numbered, bool hasDetail, bool centerDetail, bool allowLongText)
    {
        if (entries.Length == 0)
        {
            var columnCount = 1 + (numbered ? 1 : 0) + (hasDetail ? 1 : 0);
            Cell(table.Cell().ColumnSpan((uint)columnCount)).Text(Missing);
            return;
        }

        for (var index = 0; index < entries.Length; index++)
        {
            var (label, detail) = entries[index];
            if (numbered)
                Cell(table.Cell()).ShowEntire().AlignCenter().Text(Number(index + 1));
            var labelCell = Cell(table.Cell()).ShowEntire().Text(label);
            if (!numbered)
                labelCell.Bold();
            if (!hasDetail)
                continue;
            // Ghi chú tự do có thể dài hơn một trang; không khóa cả đoạn và làm phát hành PDF lỗi.
            var detailCell = Cell(table.Cell());
            if (!allowLongText)
                detailCell = detailCell.ShowEntire();
            if (centerDetail)
                detailCell = detailCell.AlignCenter();
            detailCell.Text(detail);
        }
    }

    private static void Signatures(IContainer container, bool ticket, string? first, string? second)
    {
        container.Row(row =>
        {
            row.Spacing(18);
            Signature(row.RelativeItem(), ticket ? "KỸ THUẬT VIÊN THỰC HIỆN" : "NGƯỜI LẬP BIÊN BẢN / ĐỘI BAY", first);
            Signature(row.RelativeItem(), ticket ? "NGƯỜI NGHIỆM THU / QUẢN LÝ KHU VỰC" : "PHỤ TRÁCH KỸ THUẬT / QUẢN LÝ KHU VỰC", second);
        });
    }

    private static void Signature(IContainer container, string role, string? name)
    {
        container.AlignCenter().Column(column =>
        {
            column.Item().MinHeight(31).AlignCenter().Text(role).Bold();
            column.Item().AlignCenter().Text("(Ký, ghi rõ họ tên)").Italic();
            column.Item().Height(35);
            if (!string.IsNullOrWhiteSpace(name))
                column.Item().AlignCenter().Text(name).Bold();
        });
    }

    private static IContainer Cell(IContainer container, bool header = false)
    {
        var cell = container.Border(0.5f).BorderColor(GridGray);
        if (header)
            cell = cell.Background(HeaderGray);
        return cell.PaddingVertical(2.5f).PaddingHorizontal(7);
    }

    private static string? Named(IEnumerable<string?> rows, string role)
    {
        var names = rows.Select(row => Split(row, ": "))
            .Where(row => row.Label == role && row.Detail != Missing)
            .Select(row => row.Detail).Distinct().ToArray();
        return names.Length == 0 ? null : string.Join(", ", names);
    }

    private static (string Label, string Detail) Split(string? row, string separator, bool fromEnd = false)
    {
        if (string.IsNullOrWhiteSpace(row))
            return (Missing, Missing);
        var index = fromEnd ? row.LastIndexOf(separator, StringComparison.Ordinal) : row.IndexOf(separator, StringComparison.Ordinal);
        return index < 0 ? (Value(row), Missing) : (Value(row[..index]), Value(row[(index + separator.Length)..]));
    }

    private static string Field(string? value, string label)
    {
        var prefix = label + ": ";
        if (value?.StartsWith(prefix, StringComparison.Ordinal) == true)
            value = value[prefix.Length..];
        if (label is "Kế hoạch" or "Thực tế")
            value = value?.Replace("Chưa ghi nhận", Missing, StringComparison.OrdinalIgnoreCase);
        if (label == "Mã khiếm khuyết" && value?.StartsWith("Mã khuyết tật: ", StringComparison.Ordinal) == true)
            value = value["Mã khuyết tật: ".Length..];
        return Value(value);
    }

    private static string CountText(ReportV3Snapshot snapshot, string section, int count) =>
        snapshot.Sections.ContainsKey(section) ? Number(count) : Missing;

    private static string Number(int count) => count.ToString(CultureInfo.InvariantCulture);

    private static string?[] Rows(ReportV3Snapshot snapshot, string section) =>
        snapshot.Sections.GetValueOrDefault(section) ?? [];

    private static string Value(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim().Equals("Chưa ghi nhận", StringComparison.OrdinalIgnoreCase))
            return Missing;
        return value.Trim().Replace("N/A", Missing, StringComparison.OrdinalIgnoreCase);
    }
}

