using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NetTopologySuite.Geometries;

#nullable disable

namespace UavPms.OperationsService.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ProjectLineScopeAndCleanup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // BE-REQ-226 FR-009 (1): dự án gắn đúng 1 tuyến; null chỉ còn cho dự án cũ nhiều tuyến.
            migrationBuilder.AddColumn<Guid>(
                name: "TransmissionLineId",
                table: "InspectionProjects",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_InspectionProjects_TransmissionLineId",
                table: "InspectionProjects",
                column: "TransmissionLineId");

            migrationBuilder.AddForeignKey(
                name: "FK_InspectionProjects_TransmissionLines_TransmissionLineId",
                table: "InspectionProjects",
                column: "TransmissionLineId",
                principalTable: "TransmissionLines",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // Backfill TRƯỚC khi drop InspectionProjectTowers: chỉ gán khi mọi cột phạm vi cũ cùng 1 tuyến
            // và tuyến cùng vùng với dự án; dự án nhiều tuyến để null (Manager gán lại qua PUT, FR-002).
            migrationBuilder.Sql("""
                UPDATE "InspectionProjects" p
                SET "TransmissionLineId" = s.line_id
                FROM (
                    SELECT ipt."ProjectId", MIN(t."TransmissionLineId"::text)::uuid AS line_id
                    FROM "InspectionProjectTowers" ipt
                    JOIN "Towers" t ON t."Id" = ipt."TowerId"
                    WHERE NOT ipt."IsDeleted"
                    GROUP BY ipt."ProjectId"
                    HAVING COUNT(DISTINCT t."TransmissionLineId") = 1
                       AND COUNT(*) = COUNT(t."TransmissionLineId")
                ) s
                JOIN "TransmissionLines" l ON l."Id" = s.line_id
                WHERE p."Id" = s."ProjectId"
                  AND l."RegionId" = p."RegionId"
                  AND p."TransmissionLineId" IS NULL;
                """);

            // FR-009 (2): FK tổ hợp (tuyến, vùng) để DB tự chặn dự án gắn tuyến khác vùng.
            // Dùng SQL thay vì alternate key EF vì alternate key làm TransmissionLine.RegionId bất biến.
            migrationBuilder.Sql("""
                ALTER TABLE "TransmissionLines"
                    ADD CONSTRAINT "UX_TransmissionLines_Id_RegionId" UNIQUE ("Id", "RegionId");
                ALTER TABLE "InspectionProjects"
                    ADD CONSTRAINT "FK_InspectionProjects_TransmissionLines_LineRegion"
                    FOREIGN KEY ("TransmissionLineId", "RegionId")
                    REFERENCES "TransmissionLines" ("Id", "RegionId") ON DELETE RESTRICT;
                """);

            // FR-009 (5): bỏ bảng không còn dùng (sau backfill).
            migrationBuilder.DropTable(
                name: "InspectionProjectTowers");

            migrationBuilder.DropTable(
                name: "MissionSpans");

            migrationBuilder.DropTable(
                name: "DroneTelemetry");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE "InspectionProjects" DROP CONSTRAINT IF EXISTS "FK_InspectionProjects_TransmissionLines_LineRegion";
                ALTER TABLE "TransmissionLines" DROP CONSTRAINT IF EXISTS "UX_TransmissionLines_Id_RegionId";
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_InspectionProjects_TransmissionLines_TransmissionLineId",
                table: "InspectionProjects");

            migrationBuilder.DropIndex(
                name: "IX_InspectionProjects_TransmissionLineId",
                table: "InspectionProjects");

            migrationBuilder.DropColumn(
                name: "TransmissionLineId",
                table: "InspectionProjects");

            migrationBuilder.CreateTable(
                name: "DroneTelemetry",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    MissionId = table.Column<Guid>(type: "uuid", nullable: true),
                    UavId = table.Column<Guid>(type: "uuid", nullable: false),
                    AirSpeedMs = table.Column<double>(type: "double precision", nullable: true),
                    AltMslM = table.Column<double>(type: "double precision", nullable: true),
                    AltRelativeM = table.Column<double>(type: "double precision", nullable: true),
                    Armed = table.Column<bool>(type: "boolean", nullable: true),
                    BatteryCurrentA = table.Column<double>(type: "double precision", nullable: true),
                    BatteryRemainingPct = table.Column<int>(type: "integer", nullable: true),
                    BatteryVoltageV = table.Column<double>(type: "double precision", nullable: true),
                    ClimbRateMs = table.Column<double>(type: "double precision", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    FlightMode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    GpsFixType = table.Column<int>(type: "integer", nullable: true),
                    GroundSpeedMs = table.Column<double>(type: "double precision", nullable: true),
                    Hdop = table.Column<double>(type: "double precision", nullable: true),
                    HeadingDeg = table.Column<double>(type: "double precision", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    Location = table.Column<Point>(type: "geometry(Point,4326)", nullable: true),
                    PitchDeg = table.Column<double>(type: "double precision", nullable: true),
                    ReceivedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RollDeg = table.Column<double>(type: "double precision", nullable: true),
                    Satellites = table.Column<int>(type: "integer", nullable: true),
                    SourceTimestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ThrottlePct = table.Column<double>(type: "double precision", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    YawDeg = table.Column<double>(type: "double precision", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DroneTelemetry", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DroneTelemetry_Missions_MissionId",
                        column: x => x.MissionId,
                        principalTable: "Missions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_DroneTelemetry_UAVs_UavId",
                        column: x => x.UavId,
                        principalTable: "UAVs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "InspectionProjectTowers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    TowerId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    IsInspected = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    LastConfirmedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InspectionProjectTowers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InspectionProjectTowers_InspectionProjects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "InspectionProjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_InspectionProjectTowers_Towers_TowerId",
                        column: x => x.TowerId,
                        principalTable: "Towers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MissionSpans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    MissionId = table.Column<Guid>(type: "uuid", nullable: false),
                    SpanId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    SequenceOrder = table.Column<int>(type: "integer", nullable: false),
                    SnapshotGeom = table.Column<LineString>(type: "geometry(LineString,4326)", nullable: false),
                    SpanCodeSnapshot = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MissionSpans", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MissionSpans_Missions_MissionId",
                        column: x => x.MissionId,
                        principalTable: "Missions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MissionSpans_Spans_SpanId",
                        column: x => x.SpanId,
                        principalTable: "Spans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DroneTelemetry_MissionId_SourceTimestamp",
                table: "DroneTelemetry",
                columns: new[] { "MissionId", "SourceTimestamp" });

            migrationBuilder.CreateIndex(
                name: "IX_DroneTelemetry_ReceivedAt",
                table: "DroneTelemetry",
                column: "ReceivedAt");

            migrationBuilder.CreateIndex(
                name: "UX_DroneTelemetry_UavId_SourceTimestamp",
                table: "DroneTelemetry",
                columns: new[] { "UavId", "SourceTimestamp" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InspectionProjectTowers_TowerId",
                table: "InspectionProjectTowers",
                column: "TowerId");

            migrationBuilder.CreateIndex(
                name: "UX_InspectionProjectTowers_ProjectId_TowerId",
                table: "InspectionProjectTowers",
                columns: new[] { "ProjectId", "TowerId" },
                unique: true,
                filter: "NOT \"IsDeleted\"");

            migrationBuilder.CreateIndex(
                name: "IX_MissionSpans_SnapshotGeom",
                table: "MissionSpans",
                column: "SnapshotGeom")
                .Annotation("Npgsql:IndexMethod", "gist");

            migrationBuilder.CreateIndex(
                name: "IX_MissionSpans_SpanId",
                table: "MissionSpans",
                column: "SpanId");

            migrationBuilder.CreateIndex(
                name: "UX_MissionSpans_MissionId_SpanId",
                table: "MissionSpans",
                columns: new[] { "MissionId", "SpanId" },
                unique: true,
                filter: "NOT \"IsDeleted\"");
        }
    }
}
