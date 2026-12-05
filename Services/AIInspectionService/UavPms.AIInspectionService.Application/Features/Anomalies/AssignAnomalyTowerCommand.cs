using MediatR;
using NetTopologySuite.Geometries;
using UavPms.AIInspectionService.Application.Common.Exceptions;
using UavPms.AIInspectionService.Application.Common.Security;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Interfaces.Repositories;

namespace UavPms.AIInspectionService.Application.Features.Anomalies;

/// <summary>Links an anomaly to a tower (required before it can be Confirmed, ERD v2.2).</summary>
public record AssignAnomalyTowerCommand(Guid AnomalyId, Guid TowerId) : IRequest<AnomalyTowerAssignmentDto>;

public class AssignAnomalyTowerCommandHandler : IRequestHandler<AssignAnomalyTowerCommand, AnomalyTowerAssignmentDto>
{
    private readonly IAnomalyRepository _anomalyRepository;
    private readonly IGenericRepository<Tower> _towerRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IMissionAccessPolicy _accessPolicy;

    public AssignAnomalyTowerCommandHandler(
        IAnomalyRepository anomalyRepository,
        IGenericRepository<Tower> towerRepository,
        IUnitOfWork unitOfWork,
        IMissionAccessPolicy accessPolicy)
    {
        _anomalyRepository = anomalyRepository;
        _towerRepository = towerRepository;
        _unitOfWork = unitOfWork;
        _accessPolicy = accessPolicy;
    }

    public async Task<AnomalyTowerAssignmentDto> Handle(AssignAnomalyTowerCommand request, CancellationToken cancellationToken)
    {
        if (request.TowerId == Guid.Empty)
        {
            throw new BusinessRuleException("INVALID_TOWER", "Tower ID is invalid.");
        }

        var anomaly = await _anomalyRepository.GetByIdWithDetailAsync(request.AnomalyId)
            ?? throw new NotFoundException(nameof(DetectedAnomaly), request.AnomalyId);
        // Đổi cột thủ công đi cùng quyền duyệt defect (spec §4).
        if (!await _accessPolicy.CanReviewAsync(anomaly.Media?.Mission))
        {
            throw new ForbiddenException("DEFECT_REVIEW_DENIED");
        }
        if (anomaly.SupersededById.HasValue)
        {
            throw new BusinessRuleException("ANOMALY_SUPERSEDED",
                $"The anomaly was superseded by {anomaly.SupersededById}; assign the tower on that anomaly instead.");
        }
        // FR-011: TowerId chỉ đổi được khi defect còn chờ duyệt; sau Approve/Reject (và khi đã Resolved) cột bị khóa cùng kết quả duyệt.
        if (!anomaly.IsAwaitingReview)
        {
            throw new BusinessRuleException("ANOMALY_REVIEW_FINALIZED", "The tower cannot be changed after the anomaly has been reviewed.");
        }

        var tower = await _towerRepository.GetByIdAsync(request.TowerId, false, cancellationToken);
        if (tower == null || tower.IsDeleted)
        {
            throw new NotFoundException(nameof(Tower), request.TowerId);
        }

        // Lỗi không có GPS (ảnh thiếu EXIF, video thiếu track) lấy vị trí cột vừa gán; GPS thật của lỗi thì giữ nguyên.
        if (await LocationFollowsTowerAsync(anomaly, cancellationToken))
        {
            anomaly.Location = TowerPoint(tower);
        }

        anomaly.TowerId = tower.Id;
        anomaly.UpdatedAt = DateTime.UtcNow;
        await _anomalyRepository.UpdateAsync(anomaly);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return new AnomalyTowerAssignmentDto(
            anomaly.Id, tower.Id, tower.TowerCode, anomaly.ValidationStatus, anomaly.Location?.Y, anomaly.Location?.X);
    }

    /// <summary>
    /// Vị trí lỗi đi theo cột khi lỗi chưa có vị trí, hoặc vị trí hiện tại chính là vị trí của cột cũ
    /// (lần gán trước đã chép sang) — để đổi cột thì tọa độ cũng đổi theo.
    /// </summary>
    private async Task<bool> LocationFollowsTowerAsync(DetectedAnomaly anomaly, CancellationToken cancellationToken)
    {
        if (anomaly.Location is not { IsEmpty: false } current)
        {
            return true;
        }
        if (!anomaly.TowerId.HasValue)
        {
            return false;
        }

        var previousTower = await _towerRepository.GetByIdAsync(anomaly.TowerId.Value, false, cancellationToken);
        var previousPoint = previousTower == null ? null : TowerPoint(previousTower);
        return previousPoint != null && previousPoint.EqualsExact(current);
    }

    /// <summary>Tower.Geom là geometry SRID 4326 (thường là Point); vùng/đường thì lấy tâm.</summary>
    private static Point? TowerPoint(Tower tower)
    {
        if (tower.Geom is not { IsEmpty: false } geom)
        {
            return null;
        }

        var point = geom as Point ?? geom.Centroid;
        return new Point(point.X, point.Y) { SRID = 4326 };
    }
}
