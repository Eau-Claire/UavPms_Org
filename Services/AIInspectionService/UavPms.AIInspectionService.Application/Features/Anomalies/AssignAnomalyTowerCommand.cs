using System;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using NetTopologySuite.Geometries;
using UavPms.AIInspectionService.Application.Common.Exceptions;
using UavPms.AIInspectionService.Application.Common.Security;
using UavPms.AIInspectionService.Application.Features.FieldReports;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Interfaces.Repositories;

namespace UavPms.AIInspectionService.Application.Features.Anomalies;

/// <summary>Gắn tài sản Tower XOR Span cho khuyết tật (bắt buộc trước khi Confirmed, BE-REQ-203).</summary>
public record AssignAnomalyTowerCommand(
    Guid AnomalyId,
    Guid? TowerId,
    string? TargetAssetType = null,
    Guid? SpanId = null) : IRequest<AnomalyTowerAssignmentDto>;

public class AssignAnomalyTowerCommandHandler : IRequestHandler<AssignAnomalyTowerCommand, AnomalyTowerAssignmentDto>
{
    private readonly IAnomalyRepository _anomalyRepository;
    private readonly IGenericRepository<Tower> _towerRepository;
    private readonly IGenericRepository<Span>? _spanRepository;
    private readonly IGenericRepository<TransmissionLine>? _lineRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IMissionAccessPolicy _accessPolicy;

    [ActivatorUtilitiesConstructor]
    public AssignAnomalyTowerCommandHandler(
        IAnomalyRepository anomalyRepository,
        IGenericRepository<Tower> towerRepository,
        IUnitOfWork unitOfWork,
        IMissionAccessPolicy accessPolicy,
        IGenericRepository<Span>? spanRepository = null,
        IGenericRepository<TransmissionLine>? lineRepository = null)
    {
        _anomalyRepository = anomalyRepository;
        _towerRepository = towerRepository;
        _unitOfWork = unitOfWork;
        _accessPolicy = accessPolicy;
        _spanRepository = spanRepository;
        _lineRepository = lineRepository;
    }

    public async Task<AnomalyTowerAssignmentDto> Handle(AssignAnomalyTowerCommand request, CancellationToken cancellationToken)
    {
        // Tương thích ngược: chỉ truyền TowerId (không truyền TargetAssetType/SpanId) mặc định là Tower.
        var (assetType, assetId) = ResolveRequestedAsset(request);

        var anomaly = await _anomalyRepository.GetByIdWithDetailAsync(request.AnomalyId)
            ?? throw new NotFoundException(nameof(DetectedAnomaly), request.AnomalyId);

        // Đổi tài sản thủ công đi cùng quyền duyệt defect (hỗ trợ cả Mission defect và FieldReport).
        if (!await _accessPolicy.CanAccessAnomalyAsync(anomaly, requireReviewPermission: true))
        {
            throw new ForbiddenException("DEFECT_REVIEW_DENIED");
        }
        if (anomaly.SupersededById.HasValue)
        {
            throw new BusinessRuleException("ANOMALY_SUPERSEDED",
                $"The anomaly was superseded by {anomaly.SupersededById}; assign the asset on that anomaly instead.");
        }
        if (!anomaly.IsAwaitingReview)
        {
            throw new BusinessRuleException("ANOMALY_REVIEW_FINALIZED", "The asset cannot be changed after the anomaly has been reviewed.");
        }

        if (assetType == FieldReportRules.AssetTypeTower)
        {
            var tower = await _towerRepository.GetByIdAsync(assetId, false, cancellationToken);
            if (tower == null || tower.IsDeleted)
                throw new NotFoundException(nameof(Tower), assetId);
            if (!tower.IsActive)
                throw new BusinessRuleException("ASSET_INACTIVE", "Target tower is inactive.");
            await EnsureTargetRegionAllowedAsync(anomaly, tower.RegionId);

            if (await LocationFollowsTowerAsync(anomaly, cancellationToken))
            {
                anomaly.Location = TowerPoint(tower);
            }

            anomaly.TargetAssetType = DetectedAnomaly.AssetTypeTower;
            anomaly.TowerId = tower.Id;
            anomaly.SpanId = null;
            anomaly.UpdatedAt = DateTime.UtcNow;
            await _anomalyRepository.UpdateAsync(anomaly);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            return new AnomalyTowerAssignmentDto(
                anomaly.Id, tower.Id, tower.TowerCode, anomaly.ValidationStatus, anomaly.Location?.Y, anomaly.Location?.X,
                DetectedAnomaly.AssetTypeTower, null, null);
        }

        if (_spanRepository == null)
            throw new NotFoundException(nameof(Span), assetId);

        var span = await _spanRepository.GetByIdAsync(assetId, false, cancellationToken);
        if (span == null || span.IsDeleted)
            throw new NotFoundException(nameof(Span), assetId);
        if (!span.IsActive)
            throw new BusinessRuleException("ASSET_INACTIVE", "Target span is inactive.");

        var spanRegionId = span.TransmissionLine?.RegionId;
        if (!spanRegionId.HasValue && _lineRepository != null)
        {
            var line = await _lineRepository.GetByIdAsync(span.TransmissionLineId, false, cancellationToken);
            if (line == null || line.IsDeleted)
                throw new NotFoundException(nameof(TransmissionLine), span.TransmissionLineId);
            spanRegionId = line.RegionId;
        }
        if (spanRegionId.HasValue)
            await EnsureTargetRegionAllowedAsync(anomaly, spanRegionId.Value);

        anomaly.TargetAssetType = DetectedAnomaly.AssetTypeSpan;
        anomaly.TowerId = null;
        anomaly.SpanId = span.Id;
        anomaly.UpdatedAt = DateTime.UtcNow;
        await _anomalyRepository.UpdateAsync(anomaly);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return new AnomalyTowerAssignmentDto(
            anomaly.Id, null, null, anomaly.ValidationStatus, anomaly.Location?.Y, anomaly.Location?.X,
            DetectedAnomaly.AssetTypeSpan, span.Id, span.SpanCode);
    }

    private async Task EnsureTargetRegionAllowedAsync(DetectedAnomaly anomaly, Guid targetRegionId)
    {
        // Chống gắn chéo tài sản ngoài vùng trực tiếp của Analyst hoặc khác vùng với nhiệm vụ gốc.
        if (!await _accessPolicy.IsInDirectRegionAsync(targetRegionId))
            throw new ForbiddenException("REGION_OUTSIDE_SCOPE");

        if (anomaly.Media?.Mission?.RegionId is Guid missionRegionId &&
            missionRegionId != Guid.Empty &&
            targetRegionId != missionRegionId)
        {
            throw new BusinessRuleException("ASSET_REGION_MISMATCH", "Target asset must belong to the mission's region.");
        }
    }

    private static (string AssetType, Guid AssetId) ResolveRequestedAsset(AssignAnomalyTowerCommand request)
    {
        if (string.IsNullOrWhiteSpace(request.TargetAssetType))
        {
            if (request.SpanId.HasValue && request.TowerId.HasValue)
                throw new BusinessRuleException("ASSET_XOR_REQUIRED", "Specify either towerId or spanId, not both.");
            if (request.SpanId.HasValue)
                return FieldReportRules.ValidateAssetXor(FieldReportRules.AssetTypeSpan, null, request.SpanId);
            if (!request.TowerId.HasValue || request.TowerId.Value == Guid.Empty)
                throw new BusinessRuleException("INVALID_TOWER", "Tower ID is invalid.");
            return (FieldReportRules.AssetTypeTower, request.TowerId.Value);
        }

        return FieldReportRules.ValidateAssetXor(request.TargetAssetType, request.TowerId, request.SpanId);
    }

    private async Task<bool> LocationFollowsTowerAsync(DetectedAnomaly anomaly, CancellationToken cancellationToken)
    {
        if (anomaly.Location is not { IsEmpty: false } current)
            return true;
        if (!anomaly.TowerId.HasValue)
            return false;

        var previousTower = await _towerRepository.GetByIdAsync(anomaly.TowerId.Value, false, cancellationToken);
        var previousPoint = previousTower == null ? null : TowerPoint(previousTower);
        return previousPoint != null && previousPoint.EqualsExact(current);
    }

    private static Point? TowerPoint(Tower tower)
    {
        if (tower.Geom is not { IsEmpty: false } geom)
            return null;

        var point = geom as Point ?? geom.Centroid;
        return new Point(point.X, point.Y) { SRID = 4326 };
    }
}
