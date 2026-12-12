using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UavPms.OperationsService.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LegacyCleanup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // BE-REQ-228 FR-010: MaterialLogs không còn API từ BE-REQ-204b (prod 0 dòng).
            migrationBuilder.DropTable(
                name: "MaterialLogs");

            // IF EXISTS: ràng buộc/index có thể đã khác trên prod; cột bị bỏ ngay sau đó.
            migrationBuilder.Sql("ALTER TABLE \"MissionTargets\" DROP CONSTRAINT IF EXISTS \"CK_MissionTargets_InspectionStatus\";");
            migrationBuilder.Sql("DROP INDEX IF EXISTS \"IX_Missions_ScheduleId\";");

            migrationBuilder.DropColumn(
                name: "InspectionStatus",
                table: "MissionTargets");

            migrationBuilder.DropColumn(
                name: "Notes",
                table: "MissionTargets");

            migrationBuilder.DropColumn(
                name: "ScheduleId",
                table: "Missions");

            // BE-REQ-228 FR-009: khoá chỉ phục vụ cảnh báo khẩn tức thì (đã gỡ). Khoá tính điểm/Severity/SLA giữ nguyên.
            migrationBuilder.Sql("DELETE FROM \"SystemSettings\" WHERE \"Key\" = 'Ai:EmergencyConfidenceThreshold';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                INSERT INTO "SystemSettings" ("Id", "Key", "Value", "Description", "Category", "DataType", "CreatedAt", "IsDeleted")
                VALUES (gen_random_uuid(), 'Ai:EmergencyConfidenceThreshold', '0.80', 'Ngưỡng độ tin cậy để kích hoạt cảnh báo khẩn cấp tức thời', 'AI', 'Double', now(), false)
                ON CONFLICT ("Key") DO NOTHING;
                """);

            migrationBuilder.AddColumn<string>(
                name: "InspectionStatus",
                table: "MissionTargets",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Pending");

            migrationBuilder.AddColumn<string>(
                name: "Notes",
                table: "MissionTargets",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ScheduleId",
                table: "Missions",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "MaterialLogs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    LoggedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    TicketId = table.Column<Guid>(type: "uuid", nullable: false),
                    ComponentCode = table.Column<string>(type: "text", nullable: false),
                    ComponentName = table.Column<string>(type: "text", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    FieldObservations = table.Column<string>(type: "text", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    LoggedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    QuantityUsed = table.Column<int>(type: "integer", nullable: false),
                    Unit = table.Column<string>(type: "text", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MaterialLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MaterialLogs_MaintenanceTickets_TicketId",
                        column: x => x.TicketId,
                        principalTable: "MaintenanceTickets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MaterialLogs_Users_LoggedBy",
                        column: x => x.LoggedBy,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_MissionTargets_InspectionStatus",
                table: "MissionTargets",
                sql: "\"InspectionStatus\" IN ('Pending', 'InProgress', 'Inspected', 'Skipped')");

            migrationBuilder.CreateIndex(
                name: "IX_Missions_ScheduleId",
                table: "Missions",
                column: "ScheduleId");

            migrationBuilder.CreateIndex(
                name: "IX_MaterialLogs_LoggedBy",
                table: "MaterialLogs",
                column: "LoggedBy");

            migrationBuilder.CreateIndex(
                name: "IX_MaterialLogs_TicketId",
                table: "MaterialLogs",
                column: "TicketId");
        }
    }
}
