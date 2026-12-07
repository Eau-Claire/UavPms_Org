using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UavPms.OperationsService.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddAnalystIndependentAiMediaStates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AiProcessingStatus",
                table: "InspectionMedia",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Queued");

            migrationBuilder.AddColumn<Guid>(
                name: "ParentMediaId",
                table: "InspectionMedia",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReviewStatus",
                table: "InspectionMedia",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Pending");

            migrationBuilder.AddColumn<DateTime>(
                name: "ReviewedAt",
                table: "InspectionMedia",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReviewedById",
                table: "InspectionMedia",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "TimestampSeconds",
                table: "InspectionMedia",
                type: "double precision",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_InspectionMedia_MissionId_AiProcessingStatus_ReviewStatus",
                table: "InspectionMedia",
                columns: new[] { "MissionId", "AiProcessingStatus", "ReviewStatus" });

            migrationBuilder.CreateIndex(
                name: "IX_InspectionMedia_ParentMediaId",
                table: "InspectionMedia",
                column: "ParentMediaId");

            migrationBuilder.CreateIndex(
                name: "IX_InspectionMedia_ReviewedById",
                table: "InspectionMedia",
                column: "ReviewedById");

            migrationBuilder.AddCheckConstraint(
                name: "CK_InspectionMedia_AiProcessingStatus",
                table: "InspectionMedia",
                sql: "\"AiProcessingStatus\" IN ('Queued', 'Processing', 'Completed', 'Failed', 'Skipped')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_InspectionMedia_ReviewStatus",
                table: "InspectionMedia",
                sql: "\"ReviewStatus\" IN ('Pending', 'Clean', 'HasAnomalies')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_InspectionMedia_TimestampSeconds",
                table: "InspectionMedia",
                sql: "\"TimestampSeconds\" IS NULL OR \"TimestampSeconds\" >= 0");

            migrationBuilder.AddForeignKey(
                name: "FK_InspectionMedia_InspectionMedia_ParentMediaId",
                table: "InspectionMedia",
                column: "ParentMediaId",
                principalTable: "InspectionMedia",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_InspectionMedia_Users_ReviewedById",
                table: "InspectionMedia",
                column: "ReviewedById",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // Backfill dữ liệu InspectionMedia sẵn có (idempotent, không sửa/xóa ValidationStatus legacy)
            migrationBuilder.Sql("""
                UPDATE "InspectionMedia" im
                SET
                    "AiProcessingStatus" = CASE
                        WHEN EXISTS (
                            SELECT 1 FROM "AIAnalysisRuns" r
                            WHERE r."MediaId" = im."Id" AND NOT r."IsDeleted" AND r."Status" = 'Completed'
                        ) THEN 'Completed'
                        WHEN im."Source" IN ('FieldReport', 'ManualFrame') THEN 'Skipped'
                        WHEN EXISTS (
                            SELECT 1 FROM "AIAnalysisRuns" r
                            WHERE r."MediaId" = im."Id" AND NOT r."IsDeleted" AND r."Status" = 'Failed'
                        ) THEN 'Failed'
                        WHEN EXISTS (
                            SELECT 1 FROM "AIAnalysisRuns" r
                            WHERE r."MediaId" = im."Id" AND NOT r."IsDeleted" AND r."Status" = 'Processing'
                        ) THEN 'Processing'
                        ELSE 'Queued'
                    END,
                    "ReviewStatus" = CASE
                        WHEN EXISTS (
                            SELECT 1 FROM "DetectedAnomalies" a
                            WHERE a."MediaId" = im."Id" AND NOT a."IsDeleted" AND a."ValidationStatus" <> 'Rejected'
                        ) THEN 'HasAnomalies'
                        ELSE 'Pending'
                    END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_InspectionMedia_InspectionMedia_ParentMediaId",
                table: "InspectionMedia");

            migrationBuilder.DropForeignKey(
                name: "FK_InspectionMedia_Users_ReviewedById",
                table: "InspectionMedia");

            migrationBuilder.DropIndex(
                name: "IX_InspectionMedia_MissionId_AiProcessingStatus_ReviewStatus",
                table: "InspectionMedia");

            migrationBuilder.DropIndex(
                name: "IX_InspectionMedia_ParentMediaId",
                table: "InspectionMedia");

            migrationBuilder.DropIndex(
                name: "IX_InspectionMedia_ReviewedById",
                table: "InspectionMedia");

            migrationBuilder.DropCheckConstraint(
                name: "CK_InspectionMedia_AiProcessingStatus",
                table: "InspectionMedia");

            migrationBuilder.DropCheckConstraint(
                name: "CK_InspectionMedia_ReviewStatus",
                table: "InspectionMedia");

            migrationBuilder.DropCheckConstraint(
                name: "CK_InspectionMedia_TimestampSeconds",
                table: "InspectionMedia");

            migrationBuilder.DropColumn(
                name: "AiProcessingStatus",
                table: "InspectionMedia");

            migrationBuilder.DropColumn(
                name: "ParentMediaId",
                table: "InspectionMedia");

            migrationBuilder.DropColumn(
                name: "ReviewStatus",
                table: "InspectionMedia");

            migrationBuilder.DropColumn(
                name: "ReviewedAt",
                table: "InspectionMedia");

            migrationBuilder.DropColumn(
                name: "ReviewedById",
                table: "InspectionMedia");

            migrationBuilder.DropColumn(
                name: "TimestampSeconds",
                table: "InspectionMedia");
        }
    }
}
