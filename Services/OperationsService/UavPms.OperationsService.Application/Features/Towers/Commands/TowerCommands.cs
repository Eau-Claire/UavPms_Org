using System.Globalization;
using System.Text;
using FluentValidation;
using MediatR;
using NetTopologySuite;
using NetTopologySuite.Geometries;
using OfficeOpenXml;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Common.Interfaces;
using UavPms.OperationsService.Application.Features.Regions;
using UavPms.OperationsService.Application.Features.Towers.DTOs;
using UavPms.OperationsService.Application.Features.Towers.Topology;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Application.Features.Towers.Commands;

public record CreateTowerCommand(
    Guid RegionId,
    Guid TransmissionLineId,
    string TowerCode,
    string? TowerType,
    string? Address,
    double Latitude,
    double Longitude,
    int SequenceOrder = 1,
    bool IsActive = true) : IRequest<TowerDto>;

public record UpdateTowerCommand(
    Guid Id,
    Guid RegionId,
    Guid TransmissionLineId,
    string TowerCode,
    string? TowerType,
    string? Address,
    double Latitude,
    double Longitude,
    int SequenceOrder = 1,
    bool IsActive = true) : IRequest<TowerDto>;

public record DeleteTowerCommand(Guid Id) : IRequest;

/// <summary>
/// Excel/CSV V3: 7 cột TransmissionLineCode, TowerCode, Latitude, Longitude, TowerType, Address, SequenceOrder (tùy chọn).
/// Vẫn hỗ trợ header legacy RegionCode cho bộ test tương thích ngược.
/// </summary>
public record ImportTowersCommand(Stream FileStream, string? FileName = null) : IRequest<ImportTowersResponse>;

public record ImportTowersResponse(bool Success, int ImportedCount, int SkippedCount);

public sealed class CreateTowerCommandValidator : AbstractValidator<CreateTowerCommand>
{
    public CreateTowerCommandValidator()
    {
        RuleFor(x => x.RegionId).NotEmpty();
        RuleFor(x => x.TransmissionLineId).NotEmpty();
        RuleFor(x => x.TowerCode).NotEmpty().MaximumLength(50);
        RuleFor(x => x.TowerType).MaximumLength(100);
        RuleFor(x => x.Address).MaximumLength(500);
        RuleFor(x => x.Latitude).InclusiveBetween(-90, 90);
        RuleFor(x => x.Longitude).InclusiveBetween(-180, 180);
        RuleFor(x => x.SequenceOrder).GreaterThanOrEqualTo(1);
    }
}

public sealed class UpdateTowerCommandValidator : AbstractValidator<UpdateTowerCommand>
{
    public UpdateTowerCommandValidator()
    {
        RuleFor(x => x.RegionId).NotEmpty();
        RuleFor(x => x.TransmissionLineId).NotEmpty();
        RuleFor(x => x.TowerCode).NotEmpty().MaximumLength(50);
        RuleFor(x => x.TowerType).MaximumLength(100);
        RuleFor(x => x.Address).MaximumLength(500);
        RuleFor(x => x.Latitude).InclusiveBetween(-90, 90);
        RuleFor(x => x.Longitude).InclusiveBetween(-180, 180);
        RuleFor(x => x.SequenceOrder).GreaterThanOrEqualTo(1);
    }
}

internal static class TowerGeometry
{
    private static readonly GeometryFactory Factory = NtsGeometryServices.Instance.CreateGeometryFactory(srid: 4326);

    public static Point Point(double latitude, double longitude) => Factory.CreatePoint(new Coordinate(longitude, latitude));
}

internal static class LineSpanBuilder
{
    public static Span BuildActiveSpan(TransmissionLine line, Tower fromTower, Tower toTower, int sequenceOrder)
    {
        var fromPoint = fromTower.Geom as Point ?? new Point(0, 0) { SRID = 4326 };
        var toPoint = toTower.Geom as Point ?? new Point(0, 0) { SRID = 4326 };
        var length = LinearSpanTopology.CalculateGeodesicLengthMeters(
            fromPoint.Coordinate.Y, fromPoint.Coordinate.X,
            toPoint.Coordinate.Y, toPoint.Coordinate.X);

        return new Span
        {
            Id = Guid.NewGuid(),
            TransmissionLineId = line.Id,
            FromTowerId = fromTower.Id,
            ToTowerId = toTower.Id,
            SpanCode = LinearSpanTopology.BuildSpanCode(line.LineCode, fromTower.TowerCode, toTower.TowerCode),
            SequenceOrder = sequenceOrder,
            Geom = LinearSpanTopology.CreateLineString(fromPoint, toPoint),
            LengthMeters = length,
            IsActive = true
        };
    }

    public static void RefreshActiveSpanGeometry(Span span, TransmissionLine line, Tower fromTower, Tower toTower)
    {
        var fromPoint = fromTower.Geom as Point ?? new Point(0, 0) { SRID = 4326 };
        var toPoint = toTower.Geom as Point ?? new Point(0, 0) { SRID = 4326 };
        span.Geom = LinearSpanTopology.CreateLineString(fromPoint, toPoint);
        span.LengthMeters = LinearSpanTopology.CalculateGeodesicLengthMeters(
            fromPoint.Coordinate.Y, fromPoint.Coordinate.X,
            toPoint.Coordinate.Y, toPoint.Coordinate.X);
        span.SpanCode = LinearSpanTopology.BuildSpanCode(line.LineCode, fromTower.TowerCode, toTower.TowerCode);
    }
}

public class CreateTowerCommandHandler : IRequestHandler<CreateTowerCommand, TowerDto>
{
    private readonly IRegionRepository _regionRepository;
    private readonly ITransmissionLineRepository _lineRepository;
    private readonly ITowerRepository _towerRepository;
    private readonly ISpanRepository _spanRepository;
    private readonly IMissionRepository _missionRepository;
    private readonly IRegionScopeAuthorizer _regionScope;
    private readonly IUnitOfWork _unitOfWork;

    public CreateTowerCommandHandler(
        IRegionRepository regionRepository,
        ITransmissionLineRepository lineRepository,
        ITowerRepository towerRepository,
        ISpanRepository spanRepository,
        IMissionRepository missionRepository,
        IRegionScopeAuthorizer regionScope,
        IUnitOfWork unitOfWork)
    {
        _regionRepository = regionRepository;
        _lineRepository = lineRepository;
        _towerRepository = towerRepository;
        _spanRepository = spanRepository;
        _missionRepository = missionRepository;
        _regionScope = regionScope;
        _unitOfWork = unitOfWork;
    }

    public async Task<TowerDto> Handle(CreateTowerCommand request, CancellationToken cancellationToken)
    {
        await _regionScope.EnsureRegionGrantedAsync(request.RegionId, cancellationToken);

        var region = await _regionRepository.GetByIdAsync(request.RegionId, track: false);
        RegionOperationalRules.EnsureOperational(region, request.RegionId);

        var line = await _lineRepository.GetByIdUnscopedAsync(request.TransmissionLineId, track: false, cancellationToken);
        if (line == null || line.IsDeleted)
            throw new NotFoundException("TransmissionLine", request.TransmissionLineId);

        if (line.RegionId != request.RegionId)
            throw new BusinessRuleException("TOWER_LINE_REGION_MISMATCH", "Tower region must match transmission line region.");

        var code = request.TowerCode.Trim();
        if (await _towerRepository.ExistsInLineAsync(line.Id, code, null, cancellationToken))
            throw new BusinessRuleException(ConflictErrorCodes.DuplicateTowerCode, $"TowerCode '{code}' already exists in this transmission line.");

        var tower = new Tower
        {
            Id = Guid.NewGuid(),
            RegionId = request.RegionId,
            TransmissionLineId = line.Id,
            TowerCode = code,
            TowerType = request.TowerType,
            Address = request.Address,
            Geom = TowerGeometry.Point(request.Latitude, request.Longitude),
            SequenceOrder = request.SequenceOrder,
            IsActive = request.IsActive
        };

        await _towerRepository.AddAsync(tower);

        if (tower.IsActive)
        {
            await SynchronizeSpansOnCreateAsync(line, tower, cancellationToken);
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return TowerDto.From(tower, region.Name, line.LineCode);
    }

    private async Task SynchronizeSpansOnCreateAsync(TransmissionLine line, Tower newTower, CancellationToken cancellationToken)
    {
        var existingActive = (await _towerRepository.GetByLineIdUnscopedAsync(line.Id, activeOnly: true, track: true, cancellationToken)).ToList();
        if (existingActive.Count == 0)
        {
            return;
        }

        var lastExisting = existingActive[^1];
        if (newTower.SequenceOrder > lastExisting.SequenceOrder)
        {
            var activeSpans = await _spanRepository.GetActiveByLineIdAsync(line.Id, track: false, cancellationToken);
            var nextSpanSeq = activeSpans.Count == 0 ? 1 : activeSpans.Max(s => s.SequenceOrder) + 1;
            var span = LineSpanBuilder.BuildActiveSpan(line, lastExisting, newTower, nextSpanSeq);
            await _spanRepository.AddAsync(span);
            return;
        }

        // Chèn vào giữa hoặc đầu chuỗi: kiểm guard mission nếu cắt cặp Span kề đang active.
        var existingSpans = await _spanRepository.GetActiveByLineIdAsync(line.Id, track: true, cancellationToken);
        var insertIndex = existingActive.FindIndex(t => t.SequenceOrder >= newTower.SequenceOrder);
        if (insertIndex < 0) insertIndex = existingActive.Count;

        var reordered = new List<Tower>(existingActive);
        reordered.Insert(insertIndex, newTower);

        // Đặt SequenceOrder tạm là int.MaxValue để các cột đứng trước vị trí chèn giữ nguyên vị trí cũ,
        // tránh ComputeReorderDiff coi nhầm cột đầu tuyến là bị dịch vị trí và kích hoạt 409 giả.
        var currentNodes = existingActive
            .Select(t => new TopologyTowerNode(t.Id, t.TowerCode, t.Geom?.Coordinate.Y ?? 0, t.Geom?.Coordinate.X ?? 0, t.SequenceOrder, t.IsActive))
            .Concat([new TopologyTowerNode(newTower.Id, newTower.TowerCode, newTower.Geom?.Coordinate.Y ?? 0, newTower.Geom?.Coordinate.X ?? 0, int.MaxValue, true)])
            .ToList();
        var spanSnapshots = existingSpans
            .Select(s => new TopologySpanSnapshot(s.Id, s.FromTowerId, s.ToTowerId, s.SpanCode, s.SequenceOrder, s.IsActive))
            .ToList();

        var diff = LinearSpanTopology.ComputeReorderDiff(line.LineCode, currentNodes, spanSnapshots, reordered.Select(t => t.Id).ToList());
        var existingAffectedIds = diff.AffectedTowerIds.Where(id => id != newTower.Id).ToList();
        if (existingAffectedIds.Count > 0 && await _missionRepository.HasUnfinishedMissionForAnyTowerAsync(existingAffectedIds, cancellationToken))
        {
            throw new BusinessRuleException(ConflictErrorCodes.ResourceInActiveMission, "The tower is targeted by an unfinished mission.");
        }

        for (var i = 0; i < reordered.Count; i++)
        {
            reordered[i].SequenceOrder = i + 1;
        }

        var spansById = existingSpans.ToDictionary(s => s.Id);
        foreach (var deactivatedId in diff.DeactivatedSpanIds)
        {
            spansById[deactivatedId].IsActive = false;
        }

        var pairSeq = reordered
            .Zip(reordered.Skip(1), (from, to) => (from.Id, to.Id))
            .Select((pair, idx) => (pair, Sequence: idx + 1))
            .ToDictionary(x => x.pair, x => x.Sequence);

        foreach (var unchangedId in diff.UnchangedSpanIds)
        {
            var span = spansById[unchangedId];
            span.SequenceOrder = pairSeq[(span.FromTowerId, span.ToTowerId)];
        }

        var towersById = reordered.ToDictionary(t => t.Id);
        var createdSpans = diff.CreatedSpans
            .Select(p => LineSpanBuilder.BuildActiveSpan(line, towersById[p.FromTowerId], towersById[p.ToTowerId], p.SequenceOrder))
            .ToList();
        await _spanRepository.AddRangeAsync(createdSpans, cancellationToken);
    }
}

internal static class TowerLifecycleRules
{
    /// <summary>Đường xử lý ngừng hoạt động dùng chung cho PUT (isActive=false) và DELETE deprecated (Q1=A).</summary>
    public static async Task DeactivateAsync(
        Tower tower,
        IMissionRepository missionRepository,
        ISpanRepository? spanRepository,
        CancellationToken cancellationToken)
    {
        if (await missionRepository.HasUnfinishedMissionForTowerAsync(tower.Id, cancellationToken))
            throw new BusinessRuleException(ConflictErrorCodes.ResourceInActiveMission, "The tower is targeted by an unfinished mission.");

        tower.IsActive = false;
        if (spanRepository == null)
            return;

        // Ngắt toàn bộ Span active kề (IsActive = false), không xóa vật lý và không tự nối hai bên.
        var activeAdjacentSpans = await spanRepository.GetActiveAdjacentToTowerAsync(tower.Id, track: true, cancellationToken);
        foreach (var span in activeAdjacentSpans)
        {
            span.IsActive = false;
        }
    }
}

public class UpdateTowerCommandHandler : IRequestHandler<UpdateTowerCommand, TowerDto>
{
    private readonly IRegionRepository _regionRepository;
    private readonly ITransmissionLineRepository _lineRepository;
    private readonly ITowerRepository _towerRepository;
    private readonly ISpanRepository _spanRepository;
    private readonly IMissionRepository _missionRepository;
    private readonly IRegionScopeAuthorizer _regionScope;
    private readonly IUnitOfWork _unitOfWork;

    public UpdateTowerCommandHandler(
        IRegionRepository regionRepository,
        ITransmissionLineRepository lineRepository,
        ITowerRepository towerRepository,
        ISpanRepository spanRepository,
        IMissionRepository missionRepository,
        IRegionScopeAuthorizer regionScope,
        IUnitOfWork unitOfWork)
    {
        _regionRepository = regionRepository;
        _lineRepository = lineRepository;
        _towerRepository = towerRepository;
        _spanRepository = spanRepository;
        _missionRepository = missionRepository;
        _regionScope = regionScope;
        _unitOfWork = unitOfWork;
    }

    public async Task<TowerDto> Handle(UpdateTowerCommand request, CancellationToken cancellationToken)
    {
        var tower = await _towerRepository.GetByIdUnscopedAsync(request.Id, track: true, cancellationToken);
        if (tower == null || tower.IsDeleted)
            throw new NotFoundException("Tower", request.Id);

        await _regionScope.EnsureRegionGrantedAsync(tower.RegionId, cancellationToken);
        if (request.RegionId != tower.RegionId)
        {
            await _regionScope.EnsureRegionGrantedAsync(request.RegionId, cancellationToken);
        }

        var region = await _regionRepository.GetByIdAsync(request.RegionId, track: false);
        RegionOperationalRules.EnsureOperational(region, request.RegionId);

        var line = await _lineRepository.GetByIdUnscopedAsync(request.TransmissionLineId, track: false, cancellationToken);
        if (line == null || line.IsDeleted)
            throw new NotFoundException("TransmissionLine", request.TransmissionLineId);

        if (line.RegionId != request.RegionId)
            throw new BusinessRuleException("TOWER_LINE_REGION_MISMATCH", "Tower region must match transmission line region.");

        var code = request.TowerCode.Trim();
        if (await _towerRepository.ExistsInLineAsync(line.Id, code, tower.Id, cancellationToken))
            throw new BusinessRuleException(ConflictErrorCodes.DuplicateTowerCode, $"TowerCode '{code}' already exists in this transmission line.");

        var wasActive = tower.IsActive;
        var isDeactivating = wasActive && !request.IsActive;
        var isReactivating = !wasActive && request.IsActive;
        var lineChanged = tower.TransmissionLineId != line.Id;
        var codeChanged = !string.Equals(tower.TowerCode, code, StringComparison.Ordinal);
        var oldLat = tower.Geom?.Coordinate.Y;
        var oldLng = tower.Geom?.Coordinate.X;
        var coordsChanged = !oldLat.HasValue || !oldLng.HasValue
            || Math.Abs(oldLat.Value - request.Latitude) > 1e-9
            || Math.Abs(oldLng.Value - request.Longitude) > 1e-9;

        if (isDeactivating)
        {
            await TowerLifecycleRules.DeactivateAsync(tower, _missionRepository, _spanRepository, cancellationToken);
        }
        else if (lineChanged)
        {
            if (await _missionRepository.HasUnfinishedMissionForTowerAsync(tower.Id, cancellationToken))
                throw new BusinessRuleException(ConflictErrorCodes.ResourceInActiveMission, "The tower is targeted by an unfinished mission.");

            var oldAdjacentSpans = await _spanRepository.GetActiveAdjacentToTowerAsync(tower.Id, track: true, cancellationToken);
            foreach (var span in oldAdjacentSpans)
            {
                span.IsActive = false;
            }
        }

        tower.RegionId = request.RegionId;
        tower.TransmissionLineId = line.Id;
        tower.TowerCode = code;
        tower.TowerType = request.TowerType;
        tower.Address = request.Address;
        tower.SequenceOrder = request.SequenceOrder;
        tower.IsActive = request.IsActive;
        tower.Geom = TowerGeometry.Point(request.Latitude, request.Longitude);

        if (isReactivating)
        {
            // B2: bật lại cột -> khôi phục Span với cột liền kề đang hoạt động (ưu tiên bật lại Span cũ giữ nguyên Id).
            await RestoreAdjacentSpansOnReactivateAsync(line, tower, cancellationToken);
        }
        else if (!isDeactivating && !lineChanged && (coordsChanged || codeChanged))
        {
            var activeAdjacentSpans = await _spanRepository.GetActiveAdjacentToTowerAsync(tower.Id, track: true, cancellationToken);
            foreach (var span in activeAdjacentSpans)
            {
                var fromTower = span.FromTowerId == tower.Id ? tower : span.FromTower;
                var toTower = span.ToTowerId == tower.Id ? tower : span.ToTower;
                if (fromTower != null && toTower != null)
                {
                    LineSpanBuilder.RefreshActiveSpanGeometry(span, line, fromTower, toTower);
                }
            }
        }

        await _towerRepository.UpdateAsync(tower);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return TowerDto.From(tower, region.Name, line.LineCode);
    }

    private async Task RestoreAdjacentSpansOnReactivateAsync(TransmissionLine line, Tower reactivatedTower, CancellationToken cancellationToken)
    {
        var rawTowers = await _towerRepository.GetByLineIdUnscopedAsync(line.Id, activeOnly: false, track: false, cancellationToken);
        var orderedAll = rawTowers
            .Where(t => t.Id != reactivatedTower.Id)
            .Append(reactivatedTower)
            .OrderBy(t => t.SequenceOrder)
            .ThenBy(t => t.CreatedAt)
            .ThenBy(t => t.Id)
            .ToList();

        var idx = orderedAll.FindIndex(t => t.Id == reactivatedTower.Id);
        var prev = idx > 0 ? orderedAll[idx - 1] : null;
        var next = idx >= 0 && idx < orderedAll.Count - 1 ? orderedAll[idx + 1] : null;
        var allLineSpans = (await _spanRepository.GetAllByLineIdAsync(line.Id, track: true, cancellationToken)).ToList();

        if (prev != null && next != null)
        {
            var bridge = allLineSpans.FirstOrDefault(s => s.IsActive && s.FromTowerId == prev.Id && s.ToTowerId == next.Id);
            if (bridge != null)
            {
                if (await _missionRepository.HasUnfinishedMissionForAnyTowerAsync([prev.Id, next.Id], cancellationToken))
                    throw new BusinessRuleException(ConflictErrorCodes.ResourceInActiveMission, "The tower is targeted by an unfinished mission.");
                bridge.IsActive = false;
            }
        }

        // Chỉ nối với cột kề ngay sát theo sequence đang hoạt động; không bao giờ nối vượt qua cột đang ngừng.
        if (prev is { IsActive: true })
            await ActivateOrCreateSpanAsync(line, allLineSpans, prev, reactivatedTower, cancellationToken);
        if (next is { IsActive: true })
            await ActivateOrCreateSpanAsync(line, allLineSpans, reactivatedTower, next, cancellationToken);

        var orderByTowerId = orderedAll.Select((t, i) => (t.Id, Order: i)).ToDictionary(x => x.Id, x => x.Order);
        var activeOrdered = allLineSpans
            .Where(s => s.IsActive)
            .OrderBy(s => orderByTowerId.GetValueOrDefault(s.FromTowerId, int.MaxValue))
            .ThenBy(s => orderByTowerId.GetValueOrDefault(s.ToTowerId, int.MaxValue))
            .ThenBy(s => s.Id)
            .ToList();
        for (var i = 0; i < activeOrdered.Count; i++)
            activeOrdered[i].SequenceOrder = i + 1;
    }

    private async Task ActivateOrCreateSpanAsync(
        TransmissionLine line,
        List<Span> allLineSpans,
        Tower fromTower,
        Tower toTower,
        CancellationToken cancellationToken)
    {
        var activeExisting = allLineSpans.FirstOrDefault(s => s.IsActive && s.FromTowerId == fromTower.Id && s.ToTowerId == toTower.Id);
        if (activeExisting != null)
        {
            LineSpanBuilder.RefreshActiveSpanGeometry(activeExisting, line, fromTower, toTower);
            return;
        }

        var historical = allLineSpans
            .Where(s => !s.IsActive && s.FromTowerId == fromTower.Id && s.ToTowerId == toTower.Id)
            .OrderByDescending(s => s.UpdatedAt ?? s.CreatedAt)
            .ThenByDescending(s => s.Id)
            .FirstOrDefault();
        if (historical != null)
        {
            historical.IsActive = true;
            LineSpanBuilder.RefreshActiveSpanGeometry(historical, line, fromTower, toTower);
            return;
        }

        var created = LineSpanBuilder.BuildActiveSpan(line, fromTower, toTower, 1);
        allLineSpans.Add(created);
        await _spanRepository.AddAsync(created);
    }
}

public class DeleteTowerCommandHandler : IRequestHandler<DeleteTowerCommand>
{
    private readonly ITowerRepository _towerRepository;
    private readonly IMissionRepository _missionRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ISpanRepository? _spanRepository;
    private readonly IRegionScopeAuthorizer? _regionScope;

    public DeleteTowerCommandHandler(
        ITowerRepository towerRepository,
        IMissionRepository missionRepository,
        IUnitOfWork unitOfWork,
        ISpanRepository? spanRepository = null,
        IRegionScopeAuthorizer? regionScope = null)
    {
        _towerRepository = towerRepository;
        _missionRepository = missionRepository;
        _unitOfWork = unitOfWork;
        _spanRepository = spanRepository;
        _regionScope = regionScope;
    }

    public async Task Handle(DeleteTowerCommand request, CancellationToken cancellationToken)
    {
        var tower = await _towerRepository.GetByIdUnscopedAsync(request.Id, track: true, cancellationToken);
        if (tower == null || tower.IsDeleted)
            throw new NotFoundException("Tower", request.Id);

        if (_regionScope != null)
            await _regionScope.EnsureRegionGrantedAsync(tower.RegionId, cancellationToken);

        // Q1=A: dùng chung đường xử lý ngừng hoạt động với PUT (isActive=false), không đặt IsDeleted.
        await TowerLifecycleRules.DeactivateAsync(tower, _missionRepository, _spanRepository, cancellationToken);

        await _towerRepository.UpdateAsync(tower);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

public class ImportTowersCommandHandler : IRequestHandler<ImportTowersCommand, ImportTowersResponse>
{
    private readonly IRegionRepository _regionRepository;
    private readonly ITowerRepository _towerRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITransmissionLineRepository? _lineRepository;
    private readonly ISpanRepository? _spanRepository;
    private readonly IRegionScopeAuthorizer? _regionScope;

    public ImportTowersCommandHandler(
        IRegionRepository regionRepository,
        ITowerRepository towerRepository,
        IUnitOfWork unitOfWork,
        ITransmissionLineRepository? lineRepository = null,
        ISpanRepository? spanRepository = null,
        IRegionScopeAuthorizer? regionScope = null)
    {
        _regionRepository = regionRepository;
        _towerRepository = towerRepository;
        _unitOfWork = unitOfWork;
        _lineRepository = lineRepository;
        _spanRepository = spanRepository;
        _regionScope = regionScope;
    }

    private sealed record ImportRow(
        string? ScopeKey,
        string? TowerCode,
        double? Lat,
        double? Lng,
        string? TowerType,
        string? Address,
        int? SequenceOrder,
        bool HasInvalidSequenceOrder);

    public async Task<ImportTowersResponse> Handle(ImportTowersCommand request, CancellationToken cancellationToken)
    {
        var (_, rawRows) = await ReadRowsAsync(request, cancellationToken);

        // Runtime luôn đi nhánh V3 để gắn TransmissionLineId và kiểm tra scope vùng Manager,
        // không cho rẽ nhánh legacy qua header "RegionCode".
        if (_lineRepository != null && _spanRepository != null)
        {
            return await ImportV3LinesAsync(rawRows, cancellationToken);
        }

        return await ImportLegacyByRegionAsync(rawRows, cancellationToken);
    }

    private async Task<ImportTowersResponse> ImportV3LinesAsync(List<ImportRow> rawRows, CancellationToken cancellationToken)
    {
        var lineCodes = rawRows
            .Select(r => r.ScopeKey)
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var lines = await _lineRepository!.GetByCodesUnscopedAsync(lineCodes, cancellationToken);
        var linesByCode = lines.ToDictionary(l => l.LineCode, StringComparer.OrdinalIgnoreCase);

        // Kiểm quyền vùng của Manager đối với mọi tuyến hợp lệ trong tệp trước khi ghi bất kỳ cột nào.
        var distinctRegionIds = lines.Select(l => l.RegionId).Distinct().ToList();
        if (_regionScope != null)
        {
            foreach (var regionId in distinctRegionIds)
            {
                await _regionScope.EnsureRegionGrantedAsync(regionId, cancellationToken);
            }
        }

        foreach (var regionId in distinctRegionIds)
        {
            var region = await _regionRepository.GetByIdAsync(regionId, track: false);
            RegionOperationalRules.EnsureOperational(region, regionId);
        }

        var existingCodesByLine = new Dictionary<Guid, HashSet<string>>();
        var nextSeqByLine = new Dictionary<Guid, int>();
        var activeTowersByLine = new Dictionary<Guid, List<Tower>>();
        var existingSpansByLine = new Dictionary<Guid, IReadOnlyList<Span>>();

        foreach (var line in lines)
        {
            var existingTowers = await _towerRepository.GetByLineIdUnscopedAsync(line.Id, activeOnly: false, track: false, cancellationToken);
            existingCodesByLine[line.Id] = existingTowers.Select(t => t.TowerCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
            nextSeqByLine[line.Id] = (existingTowers.Count == 0 ? 0 : existingTowers.Max(t => t.SequenceOrder)) + 1;
            activeTowersByLine[line.Id] = existingTowers.Where(t => t.IsActive).ToList();
            existingSpansByLine[line.Id] = await _spanRepository!.GetActiveByLineIdAsync(line.Id, track: true, cancellationToken);
        }

        int imported = 0, skipped = 0;
        var touchedLines = new HashSet<Guid>();

        foreach (var r in rawRows)
        {
            if (string.IsNullOrWhiteSpace(r.ScopeKey)
                || !linesByCode.TryGetValue(r.ScopeKey.Trim(), out var line)
                || string.IsNullOrWhiteSpace(r.TowerCode)
                || r.HasInvalidSequenceOrder
                || !IsValidCoordinate(r.Lat, r.Lng))
            {
                skipped++;
                continue;
            }

            var towerCode = r.TowerCode.Trim();
            if (!existingCodesByLine[line.Id].Add(towerCode))
            {
                skipped++;
                continue;
            }

            int seq;
            if (r.SequenceOrder.HasValue)
            {
                seq = r.SequenceOrder.Value;
                nextSeqByLine[line.Id] = Math.Max(nextSeqByLine[line.Id], seq + 1);
            }
            else
            {
                seq = nextSeqByLine[line.Id]++;
            }

            var tower = new Tower
            {
                Id = Guid.NewGuid(),
                RegionId = line.RegionId,
                TransmissionLineId = line.Id,
                TowerCode = towerCode,
                TowerType = r.TowerType,
                Address = r.Address,
                Geom = TowerGeometry.Point(r.Lat!.Value, r.Lng!.Value),
                SequenceOrder = seq,
                IsActive = true
            };

            await _towerRepository.AddAsync(tower);
            activeTowersByLine[line.Id].Add(tower);
            touchedLines.Add(line.Id);
            imported++;
        }

        var linesById = lines.ToDictionary(l => l.Id);
        foreach (var lineId in touchedLines)
        {
            var line = linesById[lineId];
            var orderedTowers = activeTowersByLine[lineId]
                .OrderBy(t => t.SequenceOrder)
                .ThenBy(t => t.CreatedAt)
                .ThenBy(t => t.Id)
                .ToList();

            var nodes = orderedTowers
                .Select(t => new TopologyTowerNode(t.Id, t.TowerCode, t.Geom?.Coordinate.Y ?? 0, t.Geom?.Coordinate.X ?? 0, t.SequenceOrder, t.IsActive))
                .ToList();
            var existingSpans = existingSpansByLine[lineId];
            var spanSnapshots = existingSpans
                .Select(s => new TopologySpanSnapshot(s.Id, s.FromTowerId, s.ToTowerId, s.SpanCode, s.SequenceOrder, s.IsActive))
                .ToList();

            var diff = LinearSpanTopology.ComputeReorderDiff(line.LineCode, nodes, spanSnapshots, orderedTowers.Select(t => t.Id).ToList());
            var spansById = existingSpans.ToDictionary(s => s.Id);

            foreach (var deactivatedId in diff.DeactivatedSpanIds)
            {
                spansById[deactivatedId].IsActive = false;
            }

            var pairSeq = orderedTowers
                .Zip(orderedTowers.Skip(1), (from, to) => (from.Id, to.Id))
                .Select((pair, idx) => (pair, Sequence: idx + 1))
                .ToDictionary(x => x.pair, x => x.Sequence);

            foreach (var unchangedId in diff.UnchangedSpanIds)
            {
                var span = spansById[unchangedId];
                span.SequenceOrder = pairSeq[(span.FromTowerId, span.ToTowerId)];
            }

            var towersById = orderedTowers.ToDictionary(t => t.Id);
            var createdSpans = diff.CreatedSpans
                .Select(p => LineSpanBuilder.BuildActiveSpan(line, towersById[p.FromTowerId], towersById[p.ToTowerId], p.SequenceOrder))
                .ToList();
            if (createdSpans.Count > 0)
            {
                await _spanRepository!.AddRangeAsync(createdSpans, cancellationToken);
            }
        }

        // Không mở transaction thủ công để tương thích EnableRetryOnFailure.
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return new ImportTowersResponse(true, imported, skipped);
    }

    private async Task<ImportTowersResponse> ImportLegacyByRegionAsync(List<ImportRow> rawRows, CancellationToken cancellationToken)
    {
        var regions = await _regionRepository.GetAllAsync();

        // Phòng thủ: kiểm tra quyền vùng của toàn bộ dòng khớp trước khi ghi DB.
        if (_regionScope != null)
        {
            var targetRegionIds = rawRows
                .Select(r => FindRegionByKey(regions, r.ScopeKey)?.Id)
                .Where(id => id.HasValue)
                .Select(id => id!.Value)
                .Distinct();

            foreach (var regionId in targetRegionIds)
            {
                await _regionScope.EnsureRegionGrantedAsync(regionId, cancellationToken);
            }
        }

        foreach (var targetRegion in rawRows
            .Select(r => FindRegionByKey(regions, r.ScopeKey))
            .Where(r => r != null)
            .DistinctBy(r => r!.Id))
        {
            RegionOperationalRules.EnsureOperational(targetRegion!);
        }

        var codesByRegion = new Dictionary<Guid, HashSet<string>>();

        int imported = 0, skipped = 0;
        foreach (var r in rawRows)
        {
            var towerCode = r.TowerCode;
            var region = FindRegionByKey(regions, r.ScopeKey);

            if (region == null || string.IsNullOrEmpty(towerCode) || !IsValidCoordinate(r.Lat, r.Lng))
            {
                skipped++;
                continue;
            }

            if (!codesByRegion.TryGetValue(region.Id, out var existingInRegion))
            {
                existingInRegion = (await _towerRepository.GetCodesByRegionAsync(region.Id, cancellationToken))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                codesByRegion[region.Id] = existingInRegion;
            }

            if (!existingInRegion.Add(towerCode))
            {
                skipped++;
                continue;
            }

            await _towerRepository.AddAsync(new Tower
            {
                Id = Guid.NewGuid(),
                RegionId = region.Id,
                TowerCode = towerCode,
                TowerType = r.TowerType,
                Address = r.Address,
                Geom = TowerGeometry.Point(r.Lat!.Value, r.Lng!.Value)
            });
            imported++;
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return new ImportTowersResponse(true, imported, skipped);
    }

    private static Region? FindRegionByKey(IReadOnlyList<Region> regions, string? regionKey) =>
        regions.FirstOrDefault(reg => !reg.IsDeleted
            && (string.Equals(reg.Code, regionKey, StringComparison.OrdinalIgnoreCase)
                || (Guid.TryParse(regionKey, out var regionId) && reg.Id == regionId)));

    private static async Task<(List<string> Headers, List<ImportRow> Rows)> ReadRowsAsync(
        ImportTowersCommand request,
        CancellationToken cancellationToken)
    {
        var headers = new List<string>();
        var rawRows = new List<ImportRow>();
        var isCsv = !string.IsNullOrEmpty(request.FileName) && request.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase);

        if (isCsv)
        {
            using var reader = new StreamReader(request.FileStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
            string? line;
            bool isHeader = true;
            while ((line = await reader.ReadLineAsync(cancellationToken)) != null)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var cols = ParseCsvLine(line);
                if (isHeader)
                {
                    headers = cols;
                    isHeader = false;
                    continue;
                }

                if (cols.Count < MinimumCsvColumns)
                {
                    // Dòng thiếu cột vẫn là dòng dữ liệu: đưa vào để bị đếm là bỏ qua, số nhập + bỏ qua khớp tổng dòng.
                    rawRows.Add(new ImportRow(null, null, null, null, null, null, null, false));
                    continue;
                }

                var (seq, invalidSeq) = TryParseSequenceOrder(cols.ElementAtOrDefault(6));
                rawRows.Add(new ImportRow(
                    cols[0].Trim(),
                    cols[1].Trim(),
                    TryParseDouble(cols[2]),
                    TryParseDouble(cols[3]),
                    cols.ElementAtOrDefault(4)?.Trim(),
                    cols.ElementAtOrDefault(5)?.Trim(),
                    seq,
                    invalidSeq));
            }
        }
        else
        {
            ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
            using var package = new ExcelPackage(request.FileStream);
            var worksheet = package.Workbook.Worksheets.FirstOrDefault()
                ?? throw new ArgumentException("Tệp Excel trống hoặc không hợp lệ");
            var rowCount = worksheet.Dimension?.Rows ?? 0;

            if (rowCount >= 1)
            {
                var colCount = worksheet.Dimension?.Columns ?? 0;
                for (var col = 1; col <= colCount; col++)
                {
                    headers.Add(worksheet.Cells[1, col].Value?.ToString()?.Trim() ?? string.Empty);
                }
            }

            for (var row = 2; row <= rowCount; row++)
            {
                var (seq, invalidSeq) = TryParseSequenceOrder(worksheet.Cells[row, 7].Value?.ToString());
                rawRows.Add(new ImportRow(
                    worksheet.Cells[row, 1].Value?.ToString()?.Trim(),
                    worksheet.Cells[row, 2].Value?.ToString()?.Trim(),
                    TryParseDouble(worksheet.Cells[row, 3].Value?.ToString()),
                    TryParseDouble(worksheet.Cells[row, 4].Value?.ToString()),
                    worksheet.Cells[row, 5].Value?.ToString()?.Trim(),
                    worksheet.Cells[row, 6].Value?.ToString()?.Trim(),
                    seq,
                    invalidSeq));
            }
        }

        return (headers, rawRows);
    }

    private const int MinimumCsvColumns = 4;

    private static (int? SequenceOrder, bool IsInvalid) TryParseSequenceOrder(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return (null, false);
        if (int.TryParse(input.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var val) && val >= 1)
            return (val, false);
        return (null, true);
    }

    // Tọa độ ngoài biên WGS84 làm hỏng truy vấn PostGIS (khoảng cách, bản đồ) nên bị bỏ qua thay vì ghi vào DB.
    private static bool IsValidCoordinate(double? lat, double? lng) =>
        lat is >= -90 and <= 90 && lng is >= -180 and <= 180;

    private static double? TryParseDouble(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var clean = input.Trim().Replace(',', '.');
        if (double.TryParse(clean, NumberStyles.Any, CultureInfo.InvariantCulture, out var val))
            return val;
        if (double.TryParse(input.Trim(), out var valLocal))
            return valLocal;
        return null;
    }

    private static List<string> ParseCsvLine(string line)
    {
        var result = new List<string>();
        if (string.IsNullOrEmpty(line)) return result;

        char delimiter = line.Contains(';') && !line.Contains(',') ? ';' : ',';
        var inQuotes = false;
        var token = new StringBuilder();

        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    token.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (c == delimiter && !inQuotes)
            {
                result.Add(token.ToString().Trim());
                token.Clear();
            }
            else
            {
                token.Append(c);
            }
        }
        result.Add(token.ToString().Trim());
        return result;
    }
}
