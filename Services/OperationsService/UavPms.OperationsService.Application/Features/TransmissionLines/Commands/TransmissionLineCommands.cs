using FluentValidation;
using MediatR;
using NetTopologySuite.Geometries;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Common.Interfaces;
using UavPms.OperationsService.Application.Features.Regions;
using UavPms.OperationsService.Application.Features.Spans.DTOs;
using UavPms.OperationsService.Application.Features.Towers.DTOs;
using UavPms.OperationsService.Application.Features.Towers.Topology;
using UavPms.OperationsService.Application.Features.TransmissionLines.DTOs;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Application.Features.TransmissionLines.Commands;

public record CreateTransmissionLineCommand(
    Guid RegionId,
    string LineCode,
    string Name,
    int VoltageKv = TransmissionLine.SupportedVoltageKv,
    string? Description = null) : IRequest<TransmissionLineDto>;

public record UpdateTransmissionLineCommand(
    Guid Id,
    Guid RegionId,
    string LineCode,
    string Name,
    int VoltageKv = TransmissionLine.SupportedVoltageKv,
    string? Description = null,
    bool IsActive = true) : IRequest<TransmissionLineDto>;

public record DeleteTransmissionLineCommand(Guid Id) : IRequest;

public record ReorderLineTowersCommand(
    Guid LineId,
    IReadOnlyList<Guid>? OrderedTowerIds) : IRequest<ReorderLineTowersResponse>;

public sealed class CreateTransmissionLineCommandValidator : AbstractValidator<CreateTransmissionLineCommand>
{
    public CreateTransmissionLineCommandValidator()
    {
        RuleFor(x => x.RegionId).NotEmpty();
        RuleFor(x => x.LineCode).NotEmpty().MaximumLength(TransmissionLine.LineCodeMaxLength);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(TransmissionLine.NameMaxLength);
        RuleFor(x => x.Description).MaximumLength(TransmissionLine.DescriptionMaxLength);
    }
}

public sealed class UpdateTransmissionLineCommandValidator : AbstractValidator<UpdateTransmissionLineCommand>
{
    public UpdateTransmissionLineCommandValidator()
    {
        RuleFor(x => x.RegionId).NotEmpty();
        RuleFor(x => x.LineCode).NotEmpty().MaximumLength(TransmissionLine.LineCodeMaxLength);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(TransmissionLine.NameMaxLength);
        RuleFor(x => x.Description).MaximumLength(TransmissionLine.DescriptionMaxLength);
    }
}

public sealed class CreateTransmissionLineCommandHandler : IRequestHandler<CreateTransmissionLineCommand, TransmissionLineDto>
{
    private readonly IRegionRepository _regionRepository;
    private readonly ITransmissionLineRepository _lineRepository;
    private readonly IRegionScopeAuthorizer _regionScope;
    private readonly IUnitOfWork _unitOfWork;

    public CreateTransmissionLineCommandHandler(
        IRegionRepository regionRepository,
        ITransmissionLineRepository lineRepository,
        IRegionScopeAuthorizer regionScope,
        IUnitOfWork unitOfWork)
    {
        _regionRepository = regionRepository;
        _lineRepository = lineRepository;
        _regionScope = regionScope;
        _unitOfWork = unitOfWork;
    }

    public async Task<TransmissionLineDto> Handle(CreateTransmissionLineCommand request, CancellationToken cancellationToken)
    {
        await _regionScope.EnsureRegionGrantedAsync(request.RegionId, cancellationToken);

        if (request.VoltageKv != TransmissionLine.SupportedVoltageKv)
        {
            throw new BusinessRuleException("INVALID_VOLTAGE_LEVEL", "Only 110kV transmission lines are supported.");
        }

        var region = await _regionRepository.GetByIdAsync(request.RegionId, track: false);
        RegionOperationalRules.EnsureOperational(region, request.RegionId);

        var code = request.LineCode.Trim();
        if (await _lineRepository.LineCodeExistsAsync(code, null, cancellationToken))
        {
            throw new BusinessRuleException(ConflictErrorCodes.DuplicateLineCode, $"LineCode '{code}' already exists.");
        }

        var line = new TransmissionLine
        {
            Id = Guid.NewGuid(),
            RegionId = request.RegionId,
            LineCode = code,
            Name = request.Name.Trim(),
            VoltageKv = request.VoltageKv,
            Description = request.Description,
            IsActive = true
        };

        await _lineRepository.AddAsync(line);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return TransmissionLineDto.From(line, region.Name);
    }
}

internal static class TransmissionLineLifecycleRules
{
    /// <summary>Đường xử lý ngừng hoạt động dùng chung cho PUT (isActive=false) và DELETE deprecated (Q1=A).</summary>
    public static async Task DeactivateAsync(
        TransmissionLine line,
        IMissionRepository missionRepository,
        CancellationToken cancellationToken,
        Func<Task>? extraGuardAsync = null)
    {
        if (await missionRepository.HasUnfinishedMissionForLineAsync(line.Id, cancellationToken))
            throw new BusinessRuleException(ConflictErrorCodes.ResourceInActiveMission, "The tower/line is targeted by an unfinished mission.");

        if (extraGuardAsync != null)
            await extraGuardAsync();

        line.IsActive = false;
    }
}

public sealed class UpdateTransmissionLineCommandHandler : IRequestHandler<UpdateTransmissionLineCommand, TransmissionLineDto>
{
    private readonly IRegionRepository _regionRepository;
    private readonly ITransmissionLineRepository _lineRepository;
    private readonly IMissionRepository _missionRepository;
    private readonly ISpanRepository _spanRepository;
    private readonly IRegionScopeAuthorizer _regionScope;
    private readonly IUnitOfWork _unitOfWork;

    public UpdateTransmissionLineCommandHandler(
        IRegionRepository regionRepository,
        ITransmissionLineRepository lineRepository,
        IMissionRepository missionRepository,
        ISpanRepository spanRepository,
        IRegionScopeAuthorizer regionScope,
        IUnitOfWork unitOfWork)
    {
        _regionRepository = regionRepository;
        _lineRepository = lineRepository;
        _missionRepository = missionRepository;
        _spanRepository = spanRepository;
        _regionScope = regionScope;
        _unitOfWork = unitOfWork;
    }

    public async Task<TransmissionLineDto> Handle(UpdateTransmissionLineCommand request, CancellationToken cancellationToken)
    {
        var line = await _lineRepository.GetByIdUnscopedAsync(request.Id, track: true, cancellationToken);
        if (line == null || line.IsDeleted)
        {
            throw new NotFoundException("TransmissionLine", request.Id);
        }

        await _regionScope.EnsureRegionGrantedAsync(line.RegionId, cancellationToken);
        if (request.RegionId != line.RegionId)
        {
            await _regionScope.EnsureRegionGrantedAsync(request.RegionId, cancellationToken);
        }

        if (request.VoltageKv != TransmissionLine.SupportedVoltageKv)
        {
            throw new BusinessRuleException("INVALID_VOLTAGE_LEVEL", "Only 110kV transmission lines are supported.");
        }

        var region = await _regionRepository.GetByIdAsync(request.RegionId, track: false);
        RegionOperationalRules.EnsureOperational(region, request.RegionId);

        if (request.RegionId != line.RegionId && await _lineRepository.HasNonDeletedTowersAsync(line.Id, cancellationToken))
        {
            throw new BusinessRuleException(ConflictErrorCodes.LineHasTowers, "Cannot change region or delete transmission line that still has towers.");
        }

        // BE-REQ-226: dự án gắn tuyến phải cùng vùng (FK tổ hợp) → báo 409 rõ ràng thay vì để DB ném lỗi 500.
        if (request.RegionId != line.RegionId && await _lineRepository.HasProjectsAsync(line.Id, cancellationToken))
        {
            throw new BusinessRuleException(ConflictErrorCodes.LineHasProjects, "Cannot change region of a transmission line used by inspection projects.");
        }

        var code = request.LineCode.Trim();
        if (await _lineRepository.LineCodeExistsAsync(code, line.Id, cancellationToken))
        {
            throw new BusinessRuleException(ConflictErrorCodes.DuplicateLineCode, $"LineCode '{code}' already exists.");
        }

        if (line.IsActive && !request.IsActive)
        {
            await TransmissionLineLifecycleRules.DeactivateAsync(line, _missionRepository, cancellationToken);
        }

        var lineCodeChanged = !string.Equals(line.LineCode, code, StringComparison.Ordinal);

        line.RegionId = request.RegionId;
        line.LineCode = code;
        line.Name = request.Name.Trim();
        line.VoltageKv = request.VoltageKv;
        line.Description = request.Description;
        line.IsActive = request.IsActive;

        if (lineCodeChanged)
        {
            var activeSpans = await _spanRepository.GetActiveByLineIdAsync(line.Id, track: true, cancellationToken);
            foreach (var span in activeSpans)
            {
                if (span.FromTower != null && span.ToTower != null)
                {
                    span.SpanCode = LinearSpanTopology.BuildSpanCode(code, span.FromTower.TowerCode, span.ToTower.TowerCode);
                }
            }
        }

        await _lineRepository.UpdateAsync(line);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var reloaded = await _lineRepository.GetByIdUnscopedAsync(line.Id, track: false, cancellationToken);
        return TransmissionLineDto.From(reloaded ?? line);
    }
}

public sealed class DeleteTransmissionLineCommandHandler : IRequestHandler<DeleteTransmissionLineCommand>
{
    private readonly ITransmissionLineRepository _lineRepository;
    private readonly IMissionRepository _missionRepository;
    private readonly IRegionScopeAuthorizer _regionScope;
    private readonly IUnitOfWork _unitOfWork;

    public DeleteTransmissionLineCommandHandler(
        ITransmissionLineRepository lineRepository,
        IMissionRepository missionRepository,
        IRegionScopeAuthorizer regionScope,
        IUnitOfWork unitOfWork)
    {
        _lineRepository = lineRepository;
        _missionRepository = missionRepository;
        _regionScope = regionScope;
        _unitOfWork = unitOfWork;
    }

    public async Task Handle(DeleteTransmissionLineCommand request, CancellationToken cancellationToken)
    {
        var line = await _lineRepository.GetByIdUnscopedAsync(request.Id, track: true, cancellationToken);
        if (line == null || line.IsDeleted)
        {
            throw new NotFoundException("TransmissionLine", request.Id);
        }

        await _regionScope.EnsureRegionGrantedAsync(line.RegionId, cancellationToken);

        await TransmissionLineLifecycleRules.DeactivateAsync(
            line,
            _missionRepository,
            cancellationToken,
            async () =>
            {
                if (await _lineRepository.HasNonDeletedTowersAsync(line.Id, cancellationToken))
                    throw new BusinessRuleException(ConflictErrorCodes.LineHasTowers, "Cannot change region or delete transmission line that still has towers.");
            });

        await _lineRepository.UpdateAsync(line);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

public sealed class ReorderLineTowersCommandHandler : IRequestHandler<ReorderLineTowersCommand, ReorderLineTowersResponse>
{
    private readonly ITransmissionLineRepository _lineRepository;
    private readonly ITowerRepository _towerRepository;
    private readonly ISpanRepository _spanRepository;
    private readonly IMissionRepository _missionRepository;
    private readonly IRegionScopeAuthorizer _regionScope;
    private readonly IUnitOfWork _unitOfWork;

    public ReorderLineTowersCommandHandler(
        ITransmissionLineRepository lineRepository,
        ITowerRepository towerRepository,
        ISpanRepository spanRepository,
        IMissionRepository missionRepository,
        IRegionScopeAuthorizer regionScope,
        IUnitOfWork unitOfWork)
    {
        _lineRepository = lineRepository;
        _towerRepository = towerRepository;
        _spanRepository = spanRepository;
        _missionRepository = missionRepository;
        _regionScope = regionScope;
        _unitOfWork = unitOfWork;
    }

    public async Task<ReorderLineTowersResponse> Handle(ReorderLineTowersCommand request, CancellationToken cancellationToken)
    {
        var line = await _lineRepository.GetByIdUnscopedAsync(request.LineId, track: false, cancellationToken);
        if (line == null || line.IsDeleted)
        {
            throw new NotFoundException("TransmissionLine", request.LineId);
        }

        await _regionScope.EnsureRegionGrantedAsync(line.RegionId, cancellationToken);

        var activeTowers = await _towerRepository.GetByLineIdUnscopedAsync(line.Id, activeOnly: true, track: true, cancellationToken);
        var orderedIds = ValidateReorderList(request.OrderedTowerIds, activeTowers);

        var activeSpans = await _spanRepository.GetActiveByLineIdAsync(line.Id, track: true, cancellationToken);
        var towerNodes = activeTowers
            .Select(t => new TopologyTowerNode(
                t.Id,
                t.TowerCode,
                t.Geom?.Coordinate.Y ?? 0.0,
                t.Geom?.Coordinate.X ?? 0.0,
                t.SequenceOrder,
                t.IsActive))
            .ToList();
        var spanSnapshots = activeSpans
            .Select(s => new TopologySpanSnapshot(s.Id, s.FromTowerId, s.ToTowerId, s.SpanCode, s.SequenceOrder, s.IsActive))
            .ToList();

        var diff = LinearSpanTopology.ComputeReorderDiff(line.LineCode, towerNodes, spanSnapshots, orderedIds);

        if (diff.AffectedTowerIds.Count > 0 && await _missionRepository.HasUnfinishedMissionForAnyTowerAsync(diff.AffectedTowerIds, cancellationToken))
        {
            throw new BusinessRuleException(ConflictErrorCodes.ResourceInActiveMission, "The tower/line is targeted by an unfinished mission.");
        }

        var towersById = activeTowers.ToDictionary(t => t.Id);
        var orderedTowers = new List<Tower>(orderedIds.Count);
        for (var i = 0; i < orderedIds.Count; i++)
        {
            var tower = towersById[orderedIds[i]];
            tower.SequenceOrder = i + 1;
            orderedTowers.Add(tower);
        }

        var spansById = activeSpans.ToDictionary(s => s.Id);
        foreach (var deactivatedId in diff.DeactivatedSpanIds)
        {
            // Q5b: ngắt kết nối luôn đặt IsActive = false, tuyệt đối không xóa vật lý.
            spansById[deactivatedId].IsActive = false;
        }

        var desiredSequenceByPair = new Dictionary<(Guid From, Guid To), int>();
        for (var i = 0; i < orderedIds.Count - 1; i++)
        {
            desiredSequenceByPair[(orderedIds[i], orderedIds[i + 1])] = i + 1;
        }

        var resultingSpans = new List<Span>();
        foreach (var unchangedId in diff.UnchangedSpanIds)
        {
            var span = spansById[unchangedId];
            span.SequenceOrder = desiredSequenceByPair[(span.FromTowerId, span.ToTowerId)];
            resultingSpans.Add(span);
        }

        var newSpans = new List<Span>(diff.CreatedSpans.Count);
        foreach (var planned in diff.CreatedSpans)
        {
            var fromTower = towersById[planned.FromTowerId];
            var toTower = towersById[planned.ToTowerId];
            var fromPoint = fromTower.Geom as Point ?? new Point(0, 0) { SRID = 4326 };
            var toPoint = toTower.Geom as Point ?? new Point(0, 0) { SRID = 4326 };

            var span = new Span
            {
                Id = Guid.NewGuid(),
                TransmissionLineId = line.Id,
                FromTowerId = fromTower.Id,
                ToTowerId = toTower.Id,
                SpanCode = planned.SpanCode,
                SequenceOrder = planned.SequenceOrder,
                Geom = LinearSpanTopology.CreateLineString(fromPoint, toPoint),
                LengthMeters = planned.LengthMeters,
                IsActive = true
            };
            newSpans.Add(span);
            resultingSpans.Add(span);
        }

        if (newSpans.Count > 0)
        {
            await _spanRepository.AddRangeAsync(newSpans, cancellationToken);
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return new ReorderLineTowersResponse(
            line.Id,
            orderedTowers.Count,
            diff.DeactivatedSpanIds.Count,
            newSpans.Count,
            diff.UnchangedSpanIds.Count,
            orderedTowers.Select(t => TowerDto.From(t, line.Region?.Name, line.LineCode)).ToList(),
            resultingSpans
                .OrderBy(s => s.SequenceOrder)
                .Select(s => SpanDto.From(
                    s,
                    line.LineCode,
                    line.RegionId,
                    towersById[s.FromTowerId].TowerCode,
                    towersById[s.ToTowerId].TowerCode))
                .ToList());
    }

    private static List<Guid> ValidateReorderList(IReadOnlyList<Guid>? requestedIds, IReadOnlyList<Tower> activeTowers)
    {
        if (requestedIds == null || requestedIds.Count == 0 || activeTowers.Count == 0)
        {
            throw new BusinessRuleException("INVALID_TOWER_REORDER_LIST", "orderedTowerIds must match all active towers of the line without duplicates.");
        }

        var distinct = new HashSet<Guid>();
        foreach (var id in requestedIds)
        {
            if (id == Guid.Empty || !distinct.Add(id))
            {
                throw new BusinessRuleException("INVALID_TOWER_REORDER_LIST", "orderedTowerIds must match all active towers of the line without duplicates.");
            }
        }

        var activeIds = activeTowers.Select(t => t.Id).ToHashSet();
        if (distinct.Count != activeIds.Count || !distinct.SetEquals(activeIds))
        {
            throw new BusinessRuleException("INVALID_TOWER_REORDER_LIST", "orderedTowerIds must match all active towers of the line without duplicates.");
        }

        return requestedIds.ToList();
    }
}
