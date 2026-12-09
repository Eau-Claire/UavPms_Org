using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UavPms.OperationsService.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Be206ReportsV3AndRetireLegacyTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Missions_InspectionSchedules_ScheduleId",
                table: "Missions");

            migrationBuilder.DropTable(
                name: "AlertEscalations");

            migrationBuilder.DropTable(
                name: "InspectionSchedules");

            migrationBuilder.DropTable(
                name: "EmergencyAlerts");

            migrationBuilder.AddColumn<byte[]>(
                name: "PdfBytes",
                table: "Reports",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SourceId",
                table: "Reports",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Version",
                table: "Reports",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Reports_Type_SourceId_Version",
                table: "Reports",
                columns: new[] { "Type", "SourceId", "Version" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Dữ liệu bảng cũ không thể tái dựng bằng một migration Down.
            throw new NotSupportedException("Restore the approved pre-migration PostgreSQL backup to roll back BE-REQ-206.");
        }
    }
}
