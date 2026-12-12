using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UavPms.OperationsService.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class FixReportTypeCheckConstraint : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Prod có sẵn CK_Reports_Type thêm tay (thiếu MissionAudit/ClosedTicket) → bỏ nếu tồn tại rồi tạo lại theo enum.
            migrationBuilder.Sql("""ALTER TABLE "Reports" DROP CONSTRAINT IF EXISTS "CK_Reports_Type";""");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Reports_Type",
                table: "Reports",
                sql: "\"Type\" IN ('Defect', 'Periodic', 'Thermal', 'Corridor', 'MissionAudit', 'ClosedTicket')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Reports_Type",
                table: "Reports");
        }
    }
}
