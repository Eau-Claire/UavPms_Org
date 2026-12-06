namespace UavPms.Shared.Contracts.Constants;

public static class UserRoles
{
    public const string SystemAdmin = "SystemAdmin";
    public const string Manager = "Manager";
    public const string Inspector = "Inspector";
    public const string Analyst = "Analyst";
    public const string Technician = "Technician";

    public const string AdminOnly = SystemAdmin;
    public const string AdminAndManager = "SystemAdmin,Manager";
    public const string AdminManagerAnalyst = "SystemAdmin,Manager,Analyst";
    public const string AdminManagerInspector = "SystemAdmin,Manager,Inspector";
    public const string AdminManagerTechnician = "SystemAdmin,Manager,Technician";
    // BE-REQ-101: chỉ Technician (và SystemAdmin) được ghi BIST/FC; Manager/Inspector chỉ đọc, Analyst bị loại.
    public const string AdminTechnician = "SystemAdmin,Technician";
    public const string AdminManagerInspectorTechnician = "SystemAdmin,Manager,Inspector,Technician";
    public const string AdminManagerInspectorAnalyst = "SystemAdmin,Manager,Inspector,Analyst";
    // Duyệt defect: Analyst của nhiệm vụ và SystemAdmin (spec §4).
    public const string AdminAnalyst = "SystemAdmin,Analyst";
    // Check-in hiện trường: chỉ Inspector được giao (spec §4).
    public const string AdminInspector = "SystemAdmin,Inspector";
    // Upload ảnh/video vào nhiệm vụ: Inspector, Analyst được giao và SystemAdmin; Manager không upload (spec §4).
    public const string AdminInspectorAnalyst = "SystemAdmin,Inspector,Analyst";
    /// <summary>Báo lỗi hiện trường (BE-REQ-203): Inspector, Technician theo vùng trực tiếp và SystemAdmin.</summary>
    public const string AdminInspectorTechnician = "SystemAdmin,Inspector,Technician";
    /// <summary>Thành viên được giao bay (Inspector / Analyst / Technician) và SystemAdmin; Manager không được giao.</summary>
    public const string AdminInspectorAnalystTechnician = "SystemAdmin,Inspector,Analyst,Technician";
    // Xem báo cáo: Technician chỉ xem danh sách, Inspector không có quyền (spec §4).
    public const string AdminManagerAnalystTechnician = "SystemAdmin,Manager,Analyst,Technician";
    public const string InspectorOnly = Inspector;
    public const string ManagerAndInspector = "Manager,Inspector";
    public const string AllAuthenticatedRoles = "SystemAdmin,Manager,Inspector,Analyst,Technician";
}