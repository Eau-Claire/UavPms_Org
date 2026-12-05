using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UavPms.OperationsService.Infrastructure.Migrations
{
    /// <summary>
    /// Nhiệm vụ nháp (MF02 Draft) ghi UAV đã chọn bằng booking trạng thái 'Draft'. Ràng buộc chống trùng lịch chỉ xét
    /// 'Active', nên nháp không khóa lịch của ai. CK_ResourceBookings_Status được tạo tay trên production (không có trong
    /// model EF) nên mỗi bước đều idempotent: bỏ ràng buộc nếu có rồi tạo lại với thêm giá trị 'Draft'.
    /// </summary>
    public partial class AllowDraftResourceBookingStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE "ResourceBookings" DROP CONSTRAINT IF EXISTS "CK_ResourceBookings_Status";
                ALTER TABLE "ResourceBookings" ADD CONSTRAINT "CK_ResourceBookings_Status"
                    CHECK ("Status" IN ('Active', 'Released', 'Cancelled', 'Draft'));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Lựa chọn nháp không còn chỗ lưu khi quay về 3 trạng thái: coi như đã hủy.
            migrationBuilder.Sql("""
                UPDATE "ResourceBookings" SET "Status" = 'Cancelled', "UpdatedAt" = now() WHERE "Status" = 'Draft';
                ALTER TABLE "ResourceBookings" DROP CONSTRAINT IF EXISTS "CK_ResourceBookings_Status";
                ALTER TABLE "ResourceBookings" ADD CONSTRAINT "CK_ResourceBookings_Status"
                    CHECK ("Status" IN ('Active', 'Released', 'Cancelled'));
                """);
        }
    }
}
