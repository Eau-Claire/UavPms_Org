using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UavPms.OperationsService.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddDeadlineReminderFlags : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "CheckInOverdueNotifiedAt",
                table: "Missions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DueReminderNotifiedAt",
                table: "MaintenanceTickets",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "OverdueNotifiedAt",
                table: "MaintenanceTickets",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "EmergencyReviewNotifiedAt",
                table: "DetectedAnomalies",
                type: "timestamp with time zone",
                nullable: true);

            // Job chỉ nhắc các mốc phát sinh sau khi triển khai: đánh dấu sẵn mốc đã qua (theo ngưỡng mặc định)
            // để lần quét đầu không gửi hàng loạt thông báo / email cho dữ liệu lịch sử.
            migrationBuilder.Sql("""
                UPDATE "Missions" SET "CheckInOverdueNotifiedAt" = now()
                WHERE "PlannedStart" IS NOT NULL AND "PlannedStart" <= now() - interval '15 minutes';

                UPDATE "DetectedAnomalies" SET "EmergencyReviewNotifiedAt" = now()
                WHERE "CreatedAt" <= now() - interval '30 minutes';

                UPDATE "MaintenanceTickets" SET "OverdueNotifiedAt" = now(), "DueReminderNotifiedAt" = now()
                WHERE "DueDate" IS NOT NULL AND "DueDate" <= now();

                INSERT INTO "SystemSettings" ("Id", "Key", "Value", "Description", "Category", "DataType", "CreatedAt", "IsDeleted")
                VALUES
                    (gen_random_uuid(), 'Reminder:CheckInOverdueMinutes', '15', 'Minutes after the planned start before missing inspector check-ins are reported overdue', 'Reminder', 'Int', now(), false),
                    (gen_random_uuid(), 'Reminder:EmergencyReviewMinutes', '30', 'Minutes an emergency defect may wait for review before the mission analyst is reminded', 'Reminder', 'Int', now(), false),
                    (gen_random_uuid(), 'Reminder:MaintenanceDueHours', '24', 'Hours before the due date to remind about a normal maintenance ticket', 'Reminder', 'Int', now(), false),
                    (gen_random_uuid(), 'Reminder:MaintenanceEmergencyDueHours', '2', 'Hours before the due date to remind about an emergency maintenance ticket', 'Reminder', 'Int', now(), false)
                ON CONFLICT ("Key") DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM "SystemSettings" WHERE "Key" IN ('Reminder:CheckInOverdueMinutes', 'Reminder:EmergencyReviewMinutes',
                    'Reminder:MaintenanceDueHours', 'Reminder:MaintenanceEmergencyDueHours');
                """);

            migrationBuilder.DropColumn(
                name: "CheckInOverdueNotifiedAt",
                table: "Missions");

            migrationBuilder.DropColumn(
                name: "DueReminderNotifiedAt",
                table: "MaintenanceTickets");

            migrationBuilder.DropColumn(
                name: "OverdueNotifiedAt",
                table: "MaintenanceTickets");

            migrationBuilder.DropColumn(
                name: "EmergencyReviewNotifiedAt",
                table: "DetectedAnomalies");
        }
    }
}
