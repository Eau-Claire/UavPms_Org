using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NetTopologySuite.Geometries;

#nullable disable

namespace UavPms.OperationsService.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddInspectionProjectsAndMissionSpans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ProjectId",
                table: "PreMissionAssessments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ProjectId",
                table: "Missions",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "InspectionProjects",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectCode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "text", nullable: true),
                    RegionId = table.Column<Guid>(type: "uuid", nullable: false),
                    ManagerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false, defaultValue: "Draft"),
                    StartDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    EndDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    EarlyCloseReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ClosedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ClosedById = table.Column<Guid>(type: "uuid", nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InspectionProjects", x => x.Id);
                    table.CheckConstraint("CK_InspectionProjects_DateRange", "\"EndDate\" > \"StartDate\"");
                    table.CheckConstraint("CK_InspectionProjects_Status", "\"Status\" IN ('Draft', 'Active', 'Completed', 'Cancelled')");
                    table.ForeignKey(
                        name: "FK_InspectionProjects_Regions_RegionId",
                        column: x => x.RegionId,
                        principalTable: "Regions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InspectionProjects_Users_ClosedById",
                        column: x => x.ClosedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InspectionProjects_Users_ManagerId",
                        column: x => x.ManagerId,
                        principalTable: "Users",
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
                    SnapshotGeom = table.Column<LineString>(type: "geometry(LineString,4326)", nullable: false),
                    SpanCodeSnapshot = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SequenceOrder = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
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

            migrationBuilder.CreateTable(
                name: "InspectionProjectTowers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    TowerId = table.Column<Guid>(type: "uuid", nullable: false),
                    IsInspected = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    LastConfirmedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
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

            migrationBuilder.CreateIndex(
                name: "IX_PreMissionAssessments_ProjectId",
                table: "PreMissionAssessments",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_Missions_ProjectId_Status",
                table: "Missions",
                columns: new[] { "ProjectId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_InspectionProjects_ClosedById",
                table: "InspectionProjects",
                column: "ClosedById");

            migrationBuilder.CreateIndex(
                name: "IX_InspectionProjects_ManagerId",
                table: "InspectionProjects",
                column: "ManagerId");

            migrationBuilder.CreateIndex(
                name: "IX_InspectionProjects_RegionId_Status",
                table: "InspectionProjects",
                columns: new[] { "RegionId", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_InspectionProjects_ProjectCode",
                table: "InspectionProjects",
                column: "ProjectCode",
                unique: true,
                filter: "NOT \"IsDeleted\"");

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

            migrationBuilder.AddForeignKey(
                name: "FK_Missions_InspectionProjects_ProjectId",
                table: "Missions",
                column: "ProjectId",
                principalTable: "InspectionProjects",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PreMissionAssessments_InspectionProjects_ProjectId",
                table: "PreMissionAssessments",
                column: "ProjectId",
                principalTable: "InspectionProjects",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Missions_InspectionProjects_ProjectId",
                table: "Missions");

            migrationBuilder.DropForeignKey(
                name: "FK_PreMissionAssessments_InspectionProjects_ProjectId",
                table: "PreMissionAssessments");

            migrationBuilder.DropTable(
                name: "InspectionProjectTowers");

            migrationBuilder.DropTable(
                name: "MissionSpans");

            migrationBuilder.DropTable(
                name: "InspectionProjects");

            migrationBuilder.DropIndex(
                name: "IX_PreMissionAssessments_ProjectId",
                table: "PreMissionAssessments");

            migrationBuilder.DropIndex(
                name: "IX_Missions_ProjectId_Status",
                table: "Missions");

            migrationBuilder.DropColumn(
                name: "ProjectId",
                table: "PreMissionAssessments");

            migrationBuilder.DropColumn(
                name: "ProjectId",
                table: "Missions");
        }
    }
}
