using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UavPms.OperationsService.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SeedPlannedDurationSetting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // #200: thời lượng mặc định khi mission thiếu PlannedEnd lấy từ SystemSettings thay vì hardcode trong code.
            migrationBuilder.Sql("""
                INSERT INTO "SystemSettings" ("Id", "Key", "Value", "Description", "Category", "DataType", "CreatedAt", "IsDeleted")
                VALUES (gen_random_uuid(), 'Schedule:DefaultPlannedDurationHours', '4',
                    'Default mission duration in hours when a mission has a planned start but no planned end', 'Mission', 'Int', now(), false)
                ON CONFLICT ("Key") DO UPDATE SET "IsDeleted" = false;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DELETE FROM "SystemSettings" WHERE "Key" = 'Schedule:DefaultPlannedDurationHours';""");
        }
    }
}
