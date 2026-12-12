"""Generate per-domain Mermaid ERDs from the OperationsService EF model snapshot.

One diagram with all tables is unreadable because Users/Regions/Towers connect to almost everything.
Each domain diagram draws only its own tables plus the few neighbours that explain the flow; links to
shared reference tables (Users, Regions, ...) are not drawn but written in the column comment ("-> Users").

Usage: python scripts/db/generate_domain_erd.py  (writes docs/database-design/domains/*.mmd + README.md)
"""
from __future__ import annotations

import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SNAPSHOT = ROOT / "Services/OperationsService/UavPms.OperationsService.Infrastructure/Migrations/ApplicationDbContextModelSnapshot.cs"
OUT = ROOT / "docs/database-design/domains"

# Tables referenced from everywhere: never drawn as edges outside their own domain.
SHARED = {"Users", "Regions"}
# Columns every table carries; hidden to keep boxes short.
HIDDEN = {"CreatedAt", "CreatedBy", "UpdatedAt", "UpdatedBy", "DeletedAt", "IsDeleted", "Version"}

DOMAINS = {
    "01_mission_planning": ("Mission planning (MF01 assessment -> mission)", [
        "PreMissionAssessments", "PreMissionAssessmentTowers", "PreMissionAssessmentDrones",
        "PreMissionAssessmentPersonnel", "Missions", "MissionTargets", "MissionAssignments",
        "MissionPriorityDefects", "InspectionProjects", "ResourceBookings"],
        ["Towers", "UAVs", "DroneTechnicalInspections", "DefectCategories"]),
    "02_mission_execution": ("Mission execution", [
        "MissionCheckIns", "MissionFlightLogs", "MissionCommunicationLogs",
        "IncidentReports"], ["Missions", "UAVs", "Towers"]),
    "03_ai_inspection": ("AI inspection and defects", [
        "InspectionMedia", "AIAnalysisRuns", "DetectedAnomalies", "DefectCategories",
        "AnomalyMedia"], ["Missions", "Towers", "UAVs"]),
    "04_maintenance": ("Maintenance", [
        "MaintenanceTickets", "MaintenanceProofs", "MaintenanceTicketReworks"], ["DetectedAnomalies"]),
    "05_drone_fleet": ("Drone fleet and technical readiness", [
        "UAVs", "DroneTechnicalInspections", "DroneTechnicalMetrics", "DroneFlightControllers"], []),
    "06_identity_geography": ("Identity, access and geography", [
        "Users", "Roles", "UserRoles", "RefreshTokens", "TrustedDevices", "UserGeographicScopes",
        "Regions", "TransmissionLines", "Towers", "Spans"], []),
    "07_reporting_system": ("Reporting, notifications and system", [
        "Reports", "ReportMissions", "Notifications", "AuditLogs", "SystemSettings", "OutboxMessages", "ProcessedInboxEvents"],
        ["Missions"]),
}


def parse_snapshot(text: str):
    blocks = re.split(r'\n            modelBuilder\.Entity\("', text)[1:]
    entity_table: dict[str, str] = {}
    columns: dict[str, list[tuple[str, str, bool]]] = {}
    keys: dict[str, list[str]] = {}
    fks: list[tuple[str, str, str, bool]] = []  # (table, column, principal entity, required)
    pending: list[tuple[str, str, str]] = []
    for block in blocks:
        entity = block.split('"', 1)[0]
        table = re.search(r'b\.ToTable\("(\w+)"', block)
        if table:
            name = table.group(1)
            entity_table[entity] = name
            columns[name] = [(ty.rstrip("?"), col, ty.endswith("?"))
                             for ty, col in re.findall(r'b\.Property<([\w?<>\[\]]+)>\("(\w+)"\)', block)]
            keys[name] = re.findall(r'b\.HasKey\(([^)]*)\)', block)
        for principal, args in re.findall(
                r'b\.HasOne\("([\w.]+)",[^)]*\)\s*\.With\w+\([^)]*\)\s*\.HasForeignKey\(([^)]*)\)', block):
            # One-to-one FKs name the dependent entity first; composite FKs list several columns.
            cols = [c for c in re.findall(r'"([\w.]+)"', args) if "." not in c]
            pending.append((entity, "+".join(cols), principal))
    for entity, col, principal in pending:
        table = entity_table.get(entity)
        if not table:
            continue
        nullable = any(n for _, c, n in columns[table] if c in col.split("+"))
        fks.append((table, col, entity_table.get(principal, principal.split(".")[-1]), not nullable))
    pk = {t: {c for k in ks for c in re.findall(r'"(\w+)"', k)} for t, ks in keys.items()}
    return columns, pk, fks


def mermaid_type(cs_type: str) -> str:
    return {"Guid": "uuid", "string": "text", "int": "int", "long": "bigint", "bool": "bool", "double": "float",
            "decimal": "decimal", "DateTime": "timestamptz", "DateTimeOffset": "timestamptz"}.get(cs_type, cs_type.split("<")[0].lower())


def render(title: str, tables: list[str], neighbours: list[str], columns, pk, fks) -> str:
    drawn = set(tables) | set(neighbours)
    fk_of = {(t, c): (p, r) for t, cols, p, r in fks for c in cols.split("+")}
    lines = ["---", f"title: {title}", "---", "erDiagram"]
    for table in tables + neighbours:
        if table not in columns:
            raise KeyError(f"{table} not in snapshot")
        lines.append(f"    {table} {{")
        for ty, col, nullable in columns[table]:
            is_pk, fk = col in pk.get(table, set()), fk_of.get((table, col))
            if table in neighbours and not is_pk:
                continue  # neighbours show only their key; full box lives in their own domain
            if col in HIDDEN and not fk:
                continue
            tags = ",".join(x for x in ("PK" if is_pk else "", "FK" if fk else "") if x)
            note = []
            if fk and fk[0] not in drawn:
                note.append(f"-> {fk[0]}")
            if nullable:
                note.append("nullable")
            lines.append(f"        {mermaid_type(ty)} {col}{' ' + tags if tags else ''}{' \"' + ', '.join(note) + '\"' if note else ''}")
        lines.append("    }")
    for table, col, principal, required in sorted(fks):
        covered_by_composite = any(t == table and p == principal and c != col and set(col.split("+")) < set(c.split("+"))
                                   for t, c, p, _ in fks)
        if covered_by_composite:
            continue
        if table in tables and principal in drawn and not (principal in SHARED and principal not in tables):
            left = "||" if required else "|o"
            lines.append(f'    {principal} {left}--o{{ {table} : "{col}"')
    return "\n".join(lines) + "\n"


def main() -> None:
    columns, pk, fks = parse_snapshot(SNAPSHOT.read_text(encoding="utf-8"))
    OUT.mkdir(parents=True, exist_ok=True)
    covered = set()
    index = ["# Domain ERDs (generated)", "",
             f"Generated from `{SNAPSHOT.relative_to(ROOT).as_posix()}` by `scripts/db/generate_domain_erd.py`. Do not edit by hand.", "",
             "Links to shared tables (Users, Regions) are written as `-> Users` in the column note instead of drawn.",
             "Neighbour tables from other domains show only their key.", "", "| Diagram | Tables |", "|---|---|"]
    for slug, (title, tables, neighbours) in DOMAINS.items():
        (OUT / f"{slug}.mmd").write_text(render(title, tables, neighbours, columns, pk, fks), encoding="utf-8")
        covered |= set(tables)
        index.append(f"| [{title}]({slug}.mmd) | {', '.join(tables)} |")
    missing = sorted(set(columns) - covered)
    if missing:
        raise SystemExit(f"Tables not assigned to any domain: {missing}")
    (OUT / "README.md").write_text("\n".join(index) + "\n", encoding="utf-8")
    print(f"{len(DOMAINS)} diagrams, {len(covered)} tables -> {OUT}")


if __name__ == "__main__":
    main()
