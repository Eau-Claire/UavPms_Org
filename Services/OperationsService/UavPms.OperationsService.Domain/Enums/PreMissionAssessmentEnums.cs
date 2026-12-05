namespace UavPms.OperationsService.Domain.Enums;

public enum PreMissionAssessmentStatus
{
    Evaluating,
    Ready,
    NotReady,
    Expired,
    Completed,
    Cancelled
}
public enum DroneOperationalStatus { Available, Reserved, InUse, Maintenance, Unavailable, Lost }
public enum TechnicalHealth { Unknown, Healthy, Warning, Critical }
public enum DroneTechnicalInspectionStatus { Pending, InProgress, Passed, Failed, Incomplete }
public enum MissionAssignmentResponse { Pending, Accepted, Postponed, Replaced, Cancelled }
public enum ReadinessCheckStatus { Pending, Passed, Failed, Incomplete, Warning }
public enum ResourceAvailabilityStatus { Unknown, Available, Conflict, Unavailable }
public enum ResourceEligibilityStatus { Unknown, Eligible, Ineligible, RequiresInspection }
/// <summary>Draft: UAV đã chọn của nhiệm vụ nháp, chỉ ghi lựa chọn, không khóa lịch (ràng buộc chống trùng chỉ xét Active).</summary>
public enum ResourceBookingStatus { Active, Released, Cancelled, Draft }
public enum UavScopeSuitability { Suitable, SuitableWithSplit, Unsuitable }
