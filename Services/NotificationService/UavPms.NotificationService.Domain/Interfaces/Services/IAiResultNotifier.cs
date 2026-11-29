using System;
using System.Threading;
using System.Threading.Tasks;
using UavPms.Shared.Contracts.Events;

namespace UavPms.NotificationService.Domain.Interfaces.Services;

/// <summary>
/// Thông báo kết quả AI theo ma trận spec Luồng 5 mục 3: chỉ Analyst được giao của nhiệm vụ và có vùng của nhiệm vụ.
/// </summary>
public interface IAiResultNotifier
{
    /// <summary>Defect khẩn vừa được AI phát hiện: một thông báo cho mỗi Analyst, không lặp lại cho cùng defect.</summary>
    Task<int> NotifyEmergencyDefectAsync(AiDetectionCompletedEvent detection, CancellationToken cancellationToken = default);

    /// <summary>Lượt AI xong có khuyết tật chờ duyệt: tối đa một thông báo chưa đọc cho mỗi Analyst mỗi nhiệm vụ.</summary>
    Task<int> NotifyResultReadyAsync(Guid missionId, int savedDetections, CancellationToken cancellationToken = default);
}
