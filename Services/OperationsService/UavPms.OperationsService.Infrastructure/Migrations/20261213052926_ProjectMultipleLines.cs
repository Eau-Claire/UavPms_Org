using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UavPms.OperationsService.Infrastructure.Migrations
{
    /// <summary>
    /// BE-REQ-230 FR-008: dự án gồm 1..n tuyến qua bảng nối InspectionProjectLines.
    /// Thứ tự: tạo bảng → chép tuyến đang có của dự án → bỏ FK tổ hợp (BE-REQ-226) và cột InspectionProjects.TransmissionLineId.
    /// </summary>
    public partial class ProjectMultipleLines : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "InspectionProjectLines",
                columns: table => new
                {
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    TransmissionLineId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InspectionProjectLines", x => new { x.ProjectId, x.TransmissionLineId });
                    table.ForeignKey(
                        name: "FK_InspectionProjectLines_InspectionProjects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "InspectionProjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_InspectionProjectLines_TransmissionLines_TransmissionLineId",
                        column: x => x.TransmissionLineId,
                        principalTable: "TransmissionLines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_InspectionProjectLines_TransmissionLineId",
                table: "InspectionProjectLines",
                column: "TransmissionLineId");

            // Chỉ chép tuyến đang có; dự án chưa có tuyến giữ 0 tuyến (C-03 không bịa dữ liệu).
            migrationBuilder.Sql("""
                INSERT INTO "InspectionProjectLines" ("ProjectId", "TransmissionLineId")
                SELECT "Id", "TransmissionLineId" FROM "InspectionProjects"
                WHERE "TransmissionLineId" IS NOT NULL;
                """);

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
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "TransmissionLineId",
                table: "InspectionProjects",
                type: "uuid",
                nullable: true);

            // Mô hình cũ chỉ giữ 1 tuyến: lấy tuyến có Id nhỏ nhất của mỗi dự án.
            migrationBuilder.Sql("""
                UPDATE "InspectionProjects" p
                SET "TransmissionLineId" = s.line_id
                FROM (
                    SELECT "ProjectId", MIN("TransmissionLineId"::text)::uuid AS line_id
                    FROM "InspectionProjectLines"
                    GROUP BY "ProjectId"
                ) s
                WHERE s."ProjectId" = p."Id";
                """);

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

            migrationBuilder.Sql("""
                ALTER TABLE "TransmissionLines"
                    ADD CONSTRAINT "UX_TransmissionLines_Id_RegionId" UNIQUE ("Id", "RegionId");
                ALTER TABLE "InspectionProjects"
                    ADD CONSTRAINT "FK_InspectionProjects_TransmissionLines_LineRegion"
                    FOREIGN KEY ("TransmissionLineId", "RegionId")
                    REFERENCES "TransmissionLines" ("Id", "RegionId") ON DELETE RESTRICT;
                """);

            migrationBuilder.DropTable(
                name: "InspectionProjectLines");
        }
    }
}
