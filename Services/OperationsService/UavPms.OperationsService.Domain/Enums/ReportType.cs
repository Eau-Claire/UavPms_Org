namespace UavPms.OperationsService.Domain.Enums;

public enum ReportType
{
    Defect = 0,    // Báo cáo khuyết tật AI
    Periodic = 1,  // Báo cáo kiểm tra định kỳ
    Thermal = 2,   // Báo cáo nhiệt ảnh
    Corridor = 3, // Lịch sử báo cáo hành lang tuyến
    MissionAudit = 4,
    ClosedTicket = 5
}
