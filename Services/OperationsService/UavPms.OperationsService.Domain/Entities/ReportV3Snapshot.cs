using System;
using System.Collections.Generic;

namespace UavPms.OperationsService.Domain.Entities;

public sealed record ReportV3Snapshot(
    string Title,
    string Code,
    int Version,
    DateTime SealedAt,
    int TotalAnomalies,
    Dictionary<string, string?[]> Sections, IReadOnlyList<ReportProofReference>? Proofs);

public sealed record ReportProofReference(Guid Id, string Type);
