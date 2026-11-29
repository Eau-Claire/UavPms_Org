namespace UavPms.Shared.Contracts.Constants;

/// <summary>Mô tả phiếu bảo trì tự sinh khi duyệt defect, dùng chung cho OperationsService và AIInspectionService.</summary>
public static class MaintenanceTicketDescription
{
    public const string DefaultDefectName = "Khuyết tật đường dây";

    /// <summary>
    /// Chỉ tên lỗi (vd. "Tổ chim"). Không thêm tiền tố, chuỗi đánh giá tự động của AI hay ghi chú duyệt: Technician đọc phiếu
    /// cần nội dung ngắn; ghi chú duyệt vẫn lưu ở defect mà phiếu liên kết tới.
    /// </summary>
    public static string FromDefectName(string? defectName) =>
        string.IsNullOrWhiteSpace(defectName) ? DefaultDefectName : defectName.Trim();
}
