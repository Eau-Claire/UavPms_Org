#!/usr/bin/env python3
"""Generate docs/database-design/README.md from live PostgreSQL metadata.

Usage:
  psql "<connection>" -At -f scripts/db/schema_metadata.sql > /tmp/schema.json
  python3 scripts/db/generate_db_design_doc.py /tmp/schema.json

The metadata query is read-only. Run it against any database migrated to the latest OperationsService migration
(production matches the migrations exactly). Tables owned by other systems are skipped (see EXTERNAL).
"""
import json
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "docs/database-design/README.md"

# Tables in the same database that do not belong to the backend schema.
EXTERNAL = {"__EFMigrationsHistory", "__EFMigrationsHistory_ActiveLearning", "ImageLabelSets", "TrainingBatches",
            "session", "spatial_ref_sys"}

DESCRIPTIONS = {
    "AIAnalysisRuns": "AI analysis jobs per media item (queued, processing, completed, failed), model and timing.",
    "AnomalyMedia": "Links a defect to the images or captured video frames that show it, with display order.",
    "AuditLogs": "Records changes to application data and the acting user.",
    "DefectCategories": "Defect classes, severity weight and whether the class is an emergency class.",
    "DetectedAnomalies": "Defects found by AI or reported manually: category, confidence, location, tower/span anchor and review status.",
    "DroneFlightControllers": "Flight controller identities and pairing history for drones.",
    "DroneTechnicalInspections": "Technical inspections (BIST, health) used to decide drone readiness.",
    "DroneTechnicalMetrics": "Individual measurements captured during a drone technical inspection.",
    "IncidentReports": "Incidents reported during mission execution.",
    "InspectionMedia": "Images and videos uploaded for a mission: storage key, capture time, GPS and AI processing status.",
    "InspectionProjects": "Inspection projects: one region and one transmission line, period, manager and status.",
    "MaintenanceProofs": "After-repair photos submitted by the technician for a maintenance ticket.",
    "MaintenanceTicketReworks": "Rework requests on a maintenance ticket, with reason and resubmission time.",
    "MaintenanceTickets": "Maintenance work created from confirmed defects: assignment, priority, repair details and verification.",
    "MissionAssignments": "Named Inspector / Analyst / Technician assigned to a mission and their responses.",
    "MissionCheckIns": "GPS check-ins at the mission site.",
    "MissionCommunicationLogs": "Mission-related communication entries.",
    "MissionFlightLogs": "Flight summaries submitted for a mission.",
    "MissionPriorityDefects": "Defect categories marked as priorities for a mission.",
    "MissionTargets": "Ordered towers assigned to a mission (a contiguous range on the project line).",
    "Missions": "Inspection missions: project, assessment, region, drone, schedule, priority and status.",
    "Notifications": "In-app notifications delivered to users and their read status.",
    "OutboxMessages": "Outgoing integration events persisted for reliable dispatch to RabbitMQ.",
    "PreMissionAssessmentDrones": "Drone candidates in an MF01 assessment and their eligibility.",
    "PreMissionAssessmentPersonnel": "Personnel candidates in an MF01 assessment and their availability.",
    "PreMissionAssessmentTowers": "Towers selected in an MF01 assessment.",
    "PreMissionAssessments": "MF01 readiness assessments (weather, drones, headcount per role) performed before mission creation.",
    "ProcessedInboxEvents": "Consumed integration events, used to process each event only once.",
    "RefreshTokens": "Refresh tokens and their validity and revocation information.",
    "Regions": "Geographic regions (city and wards) with geometry and hierarchy.",
    "ReportMissions": "Associates reports with the missions they cover.",
    "Reports": "Issued reports: sealed snapshot, version, approval and source mission or ticket.",
    "ResourceBookings": "Time-window reservations of drones and personnel for missions (no overlaps).",
    "Roles": "Roles available for authorization.",
    "Spans": "Line segments between two consecutive towers of a transmission line.",
    "SystemSettings": "Centrally managed configuration values (SystemAdmin only).",
    "Towers": "Towers ordered along a transmission line, with location and region.",
    "TransmissionLines": "Power transmission lines within a region.",
    "TrustedDevices": "Recognized user devices that may skip the OTP step.",
    "UAVs": "Drone inventory, operating status, technical health and capabilities.",
    "UserGeographicScopes": "Regions each user may access.",
    "UserRoles": "Associates users with roles.",
    "Users": "User accounts, profile, authentication data and account status.",
}

DELETE_RULE = {"a": "No action", "r": "Restrict", "c": "Cascade", "n": "Set null", "d": "Set default"}


def main(path: str) -> None:
    meta = json.loads(Path(path).read_text(encoding="utf-8"))
    columns = [c for c in meta["columns"] if c["t"] not in EXTERNAL]
    tables = sorted({c["t"] for c in columns}, key=str.lower)
    pks = {(p["t"], p["c"]) for p in meta["pks"]}
    fks = sorted((f for f in meta["fks"] if f["t"] not in EXTERNAL), key=lambda f: (f["t"].lower(), f["c"]))
    fk_by_col = {(f["t"], f["c"]): f["p"] for f in fks}
    missing = [t for t in tables if t not in DESCRIPTIONS]
    if missing:
        sys.exit(f"Add a description for: {', '.join(missing)}")

    out = [
        "# 2. Database Design",
        "",
        "This section describes the PostgreSQL + PostGIS schema of UAV-PMS. It is generated from the live database",
        "metadata by `scripts/db/generate_db_design_doc.py`; the production schema matches the OperationsService EF Core",
        "migrations exactly. Regenerate it after every migration.",
        "",
        "## 2.1. Files Description",
        "",
        "| No | File / Directory | Description |",
        "| --- | --- | --- |",
        "| 01 | [domains/](domains/) | Per-domain Mermaid ER diagrams (`scripts/db/generate_domain_erd.py`). |",
        "| 02 | [ApplicationDbContext.cs](../../Services/OperationsService/UavPms.OperationsService.Infrastructure/Persistence/ApplicationDbContext.cs) | EF Core data context: entity sets, soft delete and audit handling. |",
        "| 03 | [UavPmsConfigurations.cs](../../Services/OperationsService/UavPms.OperationsService.Infrastructure/Persistence/Configurations/UavPmsConfigurations.cs) | Table, key, index, relationship and check-constraint mappings. |",
        "| 04 | [Migrations/](../../Services/OperationsService/UavPms.OperationsService.Infrastructure/Migrations/) | Versioned schema changes; the only way the schema changes. |",
        "| 05 | [Domain/Entities/](../../Services/OperationsService/UavPms.OperationsService.Domain/Entities/) | Entity classes mapped to the tables. |",
        "| 06 | [seed_local_dev.sql](../../scripts/seed_local_dev.sql) | Minimal local seed (region + your admin account). |",
        "",
        "## 2.2. Database Table Relationships",
        "",
        f"The schema contains **{len(tables)} application tables** and **{len(fks)} foreign-key relationships**. "
        "Framework tables (EF migration history, Hangfire) and tables of other systems sharing the database "
        "(Active Learning, session store) are not listed.",
        "",
        "| No | Child table | Foreign key | Parent table | Delete behavior |",
        "| --- | --- | --- | --- | --- |",
    ]
    for i, f in enumerate(fks, 1):
        out.append(f"| {i:02d} | {f['t']} | {f['c']} | {f['p']} | {DELETE_RULE.get(f['del'], f['del'])} |")

    out += ["", "## 2.3. Table Descriptions", "", "| No | Table | Description |", "| --- | --- | --- |"]
    for i, t in enumerate(tables, 1):
        out.append(f"| {i:02d} | {t} | {DESCRIPTIONS[t]} |")

    out += ["", "## 2.4. Column Dictionary", "",
            "`NULL` marks an optional column. Composite primary keys are marked on each participating column.", ""]
    for t in tables:
        out += [f"### {t}", "", DESCRIPTIONS[t], "", "| Column | PostgreSQL type | Nullable | Key / Reference |",
                "| --- | --- | --- | --- |"]
        for c in sorted((c for c in columns if c["t"] == t), key=lambda c: c["n"]):
            keys = []
            if (t, c["c"]) in pks:
                keys.append("PK")
            if (t, c["c"]) in fk_by_col:
                keys.append(f"FK → {fk_by_col[(t, c['c'])]}")
            nullable = "NOT NULL" if c["nn"] else "NULL"
            out.append(f"| {c['c']} | {c['type']} | {nullable} | {', '.join(keys) or '—'} |")
        out.append("")

    exclusions = ", ".join(f"`{x}`" for x in meta.get("excl") or [])
    out += [
        "## 2.5. Additional Constraints and Scope",
        "",
        "- PostGIS stores tower points, span lines and region polygons in SRID 4326.",
        f"- {meta['checks']} check constraints restrict enum-like text columns to their allowed values.",
        f"- Exclusion constraints ({exclusions}) prevent overlapping bookings of the same drone or user.",
        "- Soft delete (`IsDeleted`, `DeletedAt`) and audit columns are handled by `ApplicationDbContext`.",
        "- Live drone telemetry is not stored: it goes from the UAV over MQTT to the frontend.",
        "- All services share one PostgreSQL database; only OperationsService owns migrations.",
        "",
    ]
    OUT.write_text("\n".join(out), encoding="utf-8")
    print(f"{len(tables)} tables, {len(fks)} foreign keys -> {OUT}")


if __name__ == "__main__":
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    main(sys.argv[1])
