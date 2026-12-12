using MediatR;
using UavPms.Shared.Contracts.Settings;

namespace UavPms.OperationsService.Application.Features.Gis.Infrastructure;

/// <summary>Bản đồ hạ tầng: khu vực → tuyến dây → cột điện &amp; khoảng cột, kèm bất thường và cảnh báo đang mở.</summary>
public record GisInfrastructureQuery(Guid? AdministrativeAreaId) : IRequest<GisInfrastructureResponse>;

public record GisInfrastructureResponse(IReadOnlyList<GisTowerDto> Towers)
{
    public IReadOnlyList<GisLineDto> Lines { get; init; } = [];
    public IReadOnlyList<GisSpanDto> Spans { get; init; } = [];
    public IReadOnlyList<GisAnomalyDto> Anomalies { get; init; } = [];
    public IReadOnlyList<GisAlertDto> Alerts { get; init; } = [];
}

public record GisTowerDto(
    Guid Id,
    string Code,
    Guid RegionId,
    string? TowerType,
    string? Address,
    double Latitude,
    double Longitude,
    Guid? TransmissionLineId = null,
    int SequenceOrder = 1,
    bool IsActive = true);

public record GisLineDto(
    Guid Id,
    Guid RegionId,
    string LineCode,
    string Name,
    int VoltageKv,
    bool IsActive);

public record GisSpanDto(
    Guid Id,
    Guid TransmissionLineId,
    Guid FromTowerId,
    Guid ToTowerId,
    string SpanCode,
    int SequenceOrder,
    double[][] Coordinates,
    double LengthMeters,
    int OpenAnomalyCount = 0,
    double? MaxSeverity = null);

public record GisAnomalyDto(
    Guid Id,
    Guid AnomalyId,
    Guid? TowerId,
    string? TowerCode,
    string Category,
    double Severity,
    double Latitude,
    double Longitude,
    string Status,
    double ConfidenceScore,
    string? ImageUrl,
    DateTime DetectedAt,
    string TargetAssetType = "Tower",
    Guid? SpanId = null,
    string? SpanCode = null,
    Guid? TransmissionLineId = null,
    double AnchorLatitude = 0,
    double AnchorLongitude = 0,
    bool IsEmergency = false);

public record GisAlertDto(
    Guid Id,
    Guid AnomalyId,
    Guid? TowerId,
    string? TowerCode,
    double Latitude,
    double Longitude,
    string Status,
    string Priority,
    string Title,
    DateTime TriggeredAt,
    string TargetAssetType = "Tower",
    Guid? SpanId = null,
    string? SpanCode = null,
    Guid? TransmissionLineId = null,
    double AnchorLatitude = 0,
    double AnchorLongitude = 0,
    bool IsEmergency = false);

public interface IGisRepository
{
    Task<GisInfrastructureResponse> GetInfrastructureAsync(GisInfrastructureQuery query, CancellationToken cancellationToken);
}

public class GisInfrastructureQueryHandler : IRequestHandler<GisInfrastructureQuery, GisInfrastructureResponse>
{
    private readonly IGisRepository _repository;
    private readonly IMediaUrlSigner _urlSigner;

    public GisInfrastructureQueryHandler(IGisRepository repository, IMediaUrlSigner? urlSigner = null)
    {
        _repository = repository;
        _urlSigner = urlSigner ?? NoOpMediaUrlSigner.Instance;
    }

    public async Task<GisInfrastructureResponse> Handle(GisInfrastructureQuery request, CancellationToken cancellationToken)
    {
        var result = await _repository.GetInfrastructureAsync(request, cancellationToken);
        if (result.Anomalies.Count == 0)
            return result;

        return result with
        {
            Anomalies = result.Anomalies
                .Select(a => a with { ImageUrl = _urlSigner.Sign(a.ImageUrl) })
                .ToList()
        };
    }
}
