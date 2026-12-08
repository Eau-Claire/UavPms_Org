using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UavPms.OperationsService.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddFieldReportsAndAnomalyMedia : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_DetectedAnomalies_ConfirmedRequiresTower",
                table: "DetectedAnomalies");

            migrationBuilder.AlterColumn<Guid>(
                name: "MissionId",
                table: "InspectionMedia",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<string>(
                name: "Source",
                table: "InspectionMedia",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "UavFlight");

            migrationBuilder.AlterColumn<Guid>(
                name: "MediaId",
                table: "DetectedAnomalies",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<string>(
                name: "Description",
                table: "DetectedAnomalies",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReportedById",
                table: "DetectedAnomalies",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Severity",
                table: "DetectedAnomalies",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SourceTicketId",
                table: "DetectedAnomalies",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SpanId",
                table: "DetectedAnomalies",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TargetAssetType",
                table: "DetectedAnomalies",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AnomalyMedia",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AnomalyId = table.Column<Guid>(type: "uuid", nullable: false),
                    MediaId = table.Column<Guid>(type: "uuid", nullable: false),
                    DisplayOrder = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AnomalyMedia", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AnomalyMedia_DetectedAnomalies_AnomalyId",
                        column: x => x.AnomalyId,
                        principalTable: "DetectedAnomalies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AnomalyMedia_InspectionMedia_MediaId",
                        column: x => x.MediaId,
                        principalTable: "InspectionMedia",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_InspectionMedia_Source",
                table: "InspectionMedia",
                sql: "\"Source\" IN ('UavFlight', 'FieldReport', 'ManualFrame')");

            migrationBuilder.CreateIndex(
                name: "IX_DetectedAnomalies_ReportedById",
                table: "DetectedAnomalies",
                column: "ReportedById");

            migrationBuilder.CreateIndex(
                name: "IX_DetectedAnomalies_SourceTicketId",
                table: "DetectedAnomalies",
                column: "SourceTicketId");

            migrationBuilder.CreateIndex(
                name: "IX_DetectedAnomalies_SpanId",
                table: "DetectedAnomalies",
                column: "SpanId");

            migrationBuilder.Sql("""
                UPDATE "DetectedAnomalies"
                SET "TargetAssetType" = 'Tower'
                WHERE "TowerId" IS NOT NULL AND "SpanId" IS NULL AND "TargetAssetType" IS NULL;

                -- Chỉ 5 lớp AI thật (khớp DB production) + OTHER thủ công; DB đã có 5 lớp AI nên thực tế chỉ thêm OTHER.
                INSERT INTO "DefectCategories" ("CategoryCode", "CategoryName", "SeverityWeight", "IsEmergencyClass", "Description") VALUES
                ('BIRD_NEST', 'Tổ chim', 0.6, false, 'Tổ chim trên cột hoặc chuỗi cách điện'),
                ('BROKEN_INSULATOR', 'Bát cách điện vỡ', 0.9, true, 'Bát cách điện vỡ hoặc nứt do AI phát hiện (nhãn insulator_broken)'),
                ('BROKEN_STRAND', 'Đứt sợi dây dẫn', 0.9, true, 'Dây dẫn bị đứt hoặc bung sợi do AI phát hiện (nhãn broken_strand)'),
                ('FLASHOVER', 'Sứ phóng điện', 0.9, true, 'Vết phóng điện trên chuỗi cách điện do AI phát hiện (nhãn insulator_flashover)'),
                ('FOREIGN_OBJECT', 'Vật thể lạ', 0.9, true, 'Vật lạ vướng trên dây dẫn hoặc cột do AI phát hiện (nhãn foreign_object)'),
                ('OTHER', 'Khuyết tật khác', 0.6, false, 'Khuyết tật khác do hiện trường hoặc thủ công ghi nhận')
                ON CONFLICT ("CategoryCode") DO NOTHING;

                INSERT INTO "SystemSettings" ("Id", "Key", "Value", "Description", "Category", "DataType", "CreatedAt", "IsDeleted") VALUES
                ('20261207-0001-0000-0000-000000000001', 'Defect:OtherNormalRiskScore', '0.6', 'Mức rủi ro mặc định cho mã OTHER mức Normal (BE-REQ-203)', 'Defect', 'Double', NOW(), false),
                ('20261207-0001-0000-0000-000000000002', 'Defect:OtherEmergencyRiskScore', '1.0', 'Mức rủi ro mặc định cho mã OTHER mức Emergency (BE-REQ-203)', 'Defect', 'Double', NOW(), false),
                ('20261207-0001-0000-0000-000000000003', 'Maintenance:StandardSlaDays', '7', 'Số ngày SLA mặc định cho phiếu bảo trì thường (BE-REQ-203)', 'Maintenance', 'Int', NOW(), false),
                ('20261207-0001-0000-0000-000000000004', 'Maintenance:EmergencySlaDays', '1', 'Số ngày SLA mặc định cho phiếu bảo trì khẩn cấp (BE-REQ-203)', 'Maintenance', 'Int', NOW(), false)
                ON CONFLICT ("Key") DO NOTHING;
                """);

            migrationBuilder.AddCheckConstraint(
                name: "CK_DetectedAnomalies_AssetXor",
                table: "DetectedAnomalies",
                sql: "NOT (\"TowerId\" IS NOT NULL AND \"SpanId\" IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_DetectedAnomalies_ConfirmedRequiresAsset",
                table: "DetectedAnomalies",
                sql: "\"ValidationStatus\" <> 'Confirmed' OR ((\"TargetAssetType\" = 'Tower' AND \"TowerId\" IS NOT NULL AND \"SpanId\" IS NULL) OR (\"TargetAssetType\" = 'Span' AND \"SpanId\" IS NOT NULL AND \"TowerId\" IS NULL))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_DetectedAnomalies_Severity",
                table: "DetectedAnomalies",
                sql: "\"Severity\" IS NULL OR \"Severity\" IN ('Normal', 'Emergency')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_DetectedAnomalies_TargetAssetType",
                table: "DetectedAnomalies",
                sql: "\"TargetAssetType\" IS NULL OR \"TargetAssetType\" IN ('Tower', 'Span')");

            migrationBuilder.CreateIndex(
                name: "IX_AnomalyMedia_MediaId",
                table: "AnomalyMedia",
                column: "MediaId");

            migrationBuilder.CreateIndex(
                name: "UX_AnomalyMedia_AnomalyId_MediaId",
                table: "AnomalyMedia",
                columns: new[] { "AnomalyId", "MediaId" },
                unique: true,
                filter: "NOT \"IsDeleted\"");

            migrationBuilder.AddForeignKey(
                name: "FK_DetectedAnomalies_MaintenanceTickets_SourceTicketId",
                table: "DetectedAnomalies",
                column: "SourceTicketId",
                principalTable: "MaintenanceTickets",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_DetectedAnomalies_Spans_SpanId",
                table: "DetectedAnomalies",
                column: "SpanId",
                principalTable: "Spans",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_DetectedAnomalies_Users_ReportedById",
                table: "DetectedAnomalies",
                column: "ReportedById",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_DetectedAnomalies_MaintenanceTickets_SourceTicketId",
                table: "DetectedAnomalies");

            migrationBuilder.DropForeignKey(
                name: "FK_DetectedAnomalies_Spans_SpanId",
                table: "DetectedAnomalies");

            migrationBuilder.DropForeignKey(
                name: "FK_DetectedAnomalies_Users_ReportedById",
                table: "DetectedAnomalies");

            migrationBuilder.DropTable(
                name: "AnomalyMedia");

            migrationBuilder.DropCheckConstraint(
                name: "CK_InspectionMedia_Source",
                table: "InspectionMedia");

            migrationBuilder.DropIndex(
                name: "IX_DetectedAnomalies_ReportedById",
                table: "DetectedAnomalies");

            migrationBuilder.DropIndex(
                name: "IX_DetectedAnomalies_SourceTicketId",
                table: "DetectedAnomalies");

            migrationBuilder.DropIndex(
                name: "IX_DetectedAnomalies_SpanId",
                table: "DetectedAnomalies");

            migrationBuilder.DropCheckConstraint(
                name: "CK_DetectedAnomalies_AssetXor",
                table: "DetectedAnomalies");

            migrationBuilder.DropCheckConstraint(
                name: "CK_DetectedAnomalies_ConfirmedRequiresAsset",
                table: "DetectedAnomalies");

            migrationBuilder.DropCheckConstraint(
                name: "CK_DetectedAnomalies_Severity",
                table: "DetectedAnomalies");

            migrationBuilder.DropCheckConstraint(
                name: "CK_DetectedAnomalies_TargetAssetType",
                table: "DetectedAnomalies");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "InspectionMedia");

            migrationBuilder.DropColumn(
                name: "Description",
                table: "DetectedAnomalies");

            migrationBuilder.DropColumn(
                name: "ReportedById",
                table: "DetectedAnomalies");

            migrationBuilder.DropColumn(
                name: "Severity",
                table: "DetectedAnomalies");

            migrationBuilder.DropColumn(
                name: "SourceTicketId",
                table: "DetectedAnomalies");

            migrationBuilder.DropColumn(
                name: "SpanId",
                table: "DetectedAnomalies");

            migrationBuilder.DropColumn(
                name: "TargetAssetType",
                table: "DetectedAnomalies");

            migrationBuilder.AlterColumn<Guid>(
                name: "MissionId",
                table: "InspectionMedia",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "MediaId",
                table: "DetectedAnomalies",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_DetectedAnomalies_ConfirmedRequiresTower",
                table: "DetectedAnomalies",
                sql: "\"ValidationStatus\" <> 'Confirmed' OR \"TowerId\" IS NOT NULL");
        }
    }
}
