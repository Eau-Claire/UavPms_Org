using NetTopologySuite;
using NetTopologySuite.Geometries;

namespace UavPms.OperationsService.Application.Features.Towers.Topology;

public sealed record TopologyTowerNode(
    Guid TowerId,
    string TowerCode,
    double Latitude,
    double Longitude,
    int SequenceOrder,
    bool IsActive);

public sealed record TopologySpanSnapshot(
    Guid SpanId,
    Guid FromTowerId,
    Guid ToTowerId,
    string SpanCode,
    int SequenceOrder,
    bool IsActive);

public sealed record PlannedSpan(
    Guid FromTowerId,
    Guid ToTowerId,
    string SpanCode,
    int SequenceOrder,
    double LengthMeters);

public sealed record TopologyDiffResult(
    IReadOnlyList<Guid> DeactivatedSpanIds,
    IReadOnlyList<Guid> UnchangedSpanIds,
    IReadOnlyList<PlannedSpan> CreatedSpans,
    IReadOnlyList<Guid> AffectedTowerIds);

/// <summary>
/// Logic thuần tính toán topology tuyến tính 1→N cho TransmissionLine → Tower &amp; Span (BE-REQ-201).
/// </summary>
public static class LinearSpanTopology
{
    private const double EarthRadiusMeters = 6371008.8;
    private static readonly GeometryFactory GeometryFactory = NtsGeometryServices.Instance.CreateGeometryFactory(srid: 4326);

    public static string BuildSpanCode(string lineCode, string fromTowerCode, string toTowerCode) =>
        $"{lineCode.Trim()}:{fromTowerCode.Trim()}-{toTowerCode.Trim()}";

    public static double CalculateGeodesicLengthMeters(double fromLat, double fromLng, double toLat, double toLng)
    {
        if (Math.Abs(fromLat - toLat) < 1e-12 && Math.Abs(fromLng - toLng) < 1e-12)
        {
            return 0.0;
        }

        var phi1 = DegreesToRadians(fromLat);
        var phi2 = DegreesToRadians(toLat);
        var deltaPhi = DegreesToRadians(toLat - fromLat);
        var deltaLambda = DegreesToRadians(toLng - fromLng);

        var a = Math.Sin(deltaPhi / 2) * Math.Sin(deltaPhi / 2)
            + Math.Cos(phi1) * Math.Cos(phi2) * Math.Sin(deltaLambda / 2) * Math.Sin(deltaLambda / 2);
        var c = 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        return Math.Round(EarthRadiusMeters * c, 2);
    }

    public static LineString CreateLineString(Point from, Point to) =>
        GeometryFactory.CreateLineString(
        [
            new Coordinate(from.Coordinate.X, from.Coordinate.Y),
            new Coordinate(to.Coordinate.X, to.Coordinate.Y)
        ]);

    public static TopologyDiffResult ComputeReorderDiff(
        string lineCode,
        IReadOnlyList<TopologyTowerNode> currentActiveTowers,
        IReadOnlyList<TopologySpanSnapshot> currentActiveSpans,
        IReadOnlyList<Guid> orderedTowerIds)
    {
        var nodesById = currentActiveTowers.ToDictionary(t => t.TowerId);
        var currentIndexById = currentActiveTowers
            .OrderBy(t => t.SequenceOrder)
            .ThenBy(t => t.TowerCode, StringComparer.OrdinalIgnoreCase)
            .Select((t, idx) => (t.TowerId, Position: idx + 1))
            .ToDictionary(x => x.TowerId, x => x.Position);

        var activeSpanByPair = new Dictionary<(Guid From, Guid To), TopologySpanSnapshot>();
        foreach (var span in currentActiveSpans.Where(s => s.IsActive))
        {
            activeSpanByPair[(span.FromTowerId, span.ToTowerId)] = span;
        }

        var desiredPairs = new HashSet<(Guid From, Guid To)>();
        var unchangedSpanIds = new List<Guid>();
        var createdSpans = new List<PlannedSpan>();
        var affectedTowerIds = new HashSet<Guid>();

        for (var i = 0; i < orderedTowerIds.Count; i++)
        {
            var towerId = orderedTowerIds[i];
            if (!currentIndexById.TryGetValue(towerId, out var oldPos) || oldPos != i + 1)
            {
                affectedTowerIds.Add(towerId);
            }
        }

        for (var i = 0; i < orderedTowerIds.Count - 1; i++)
        {
            var fromId = orderedTowerIds[i];
            var toId = orderedTowerIds[i + 1];
            var pair = (fromId, toId);
            desiredPairs.Add(pair);

            if (activeSpanByPair.TryGetValue(pair, out var existing))
            {
                unchangedSpanIds.Add(existing.SpanId);
                continue;
            }

            var fromNode = nodesById[fromId];
            var toNode = nodesById[toId];
            var spanCode = BuildSpanCode(lineCode, fromNode.TowerCode, toNode.TowerCode);
            var length = CalculateGeodesicLengthMeters(fromNode.Latitude, fromNode.Longitude, toNode.Latitude, toNode.Longitude);

            createdSpans.Add(new PlannedSpan(fromId, toId, spanCode, i + 1, length));
            affectedTowerIds.Add(fromId);
            affectedTowerIds.Add(toId);
        }

        var deactivatedSpanIds = new List<Guid>();
        foreach (var span in currentActiveSpans.Where(s => s.IsActive))
        {
            if (desiredPairs.Contains((span.FromTowerId, span.ToTowerId)))
            {
                continue;
            }

            deactivatedSpanIds.Add(span.SpanId);
            affectedTowerIds.Add(span.FromTowerId);
            affectedTowerIds.Add(span.ToTowerId);
        }

        return new TopologyDiffResult(
            deactivatedSpanIds,
            unchangedSpanIds,
            createdSpans,
            affectedTowerIds.ToList());
    }

    public static IReadOnlyList<Guid> ComputeDeactivateAffectedSpanIds(
        Guid towerId,
        IReadOnlyList<TopologySpanSnapshot> currentActiveSpans) =>
        currentActiveSpans
            .Where(s => s.IsActive && (s.FromTowerId == towerId || s.ToTowerId == towerId))
            .Select(s => s.SpanId)
            .ToList();

    private static double DegreesToRadians(double degrees) => degrees * (Math.PI / 180.0);
}
