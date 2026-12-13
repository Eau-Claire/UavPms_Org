namespace UavPms.OperationsService.Domain.Entities;

/// <summary>Bảng nối dự án ↔ tuyến (BE-REQ-230): một dự án gồm 1..n tuyến cùng vùng với dự án.</summary>
public class InspectionProjectLine
{
    public Guid ProjectId { get; set; }
    public Guid TransmissionLineId { get; set; }

    public virtual InspectionProject? Project { get; set; }
    public virtual TransmissionLine? TransmissionLine { get; set; }
}
