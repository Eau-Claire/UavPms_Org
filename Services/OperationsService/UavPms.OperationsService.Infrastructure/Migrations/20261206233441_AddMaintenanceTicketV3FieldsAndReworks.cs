using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UavPms.OperationsService.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddMaintenanceTicketV3FieldsAndReworks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ActualCompletedAt",
                table: "MaintenanceTickets",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CorrectiveAction",
                table: "MaintenanceTickets",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExecutionMethod",
                table: "MaintenanceTickets",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "MissionId",
                table: "MaintenanceTickets",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ProjectId",
                table: "MaintenanceTickets",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RootCause",
                table: "MaintenanceTickets",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VerificationNotes",
                table: "MaintenanceTickets",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "MaintenanceTicketReworks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TicketId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReworkNumber = table.Column<int>(type: "integer", nullable: false),
                    Reason = table.Column<string>(type: "text", nullable: false),
                    RequestedById = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ResubmittedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MaintenanceTicketReworks", x => x.Id);
                    table.CheckConstraint("CK_MaintenanceTicketReworks_ReworkNumber", "\"ReworkNumber\" >= 1");
                    table.ForeignKey(
                        name: "FK_MaintenanceTicketReworks_MaintenanceTickets_TicketId",
                        column: x => x.TicketId,
                        principalTable: "MaintenanceTickets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MaintenanceTicketReworks_Users_RequestedById",
                        column: x => x.RequestedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MaintenanceTickets_MissionId",
                table: "MaintenanceTickets",
                column: "MissionId");

            migrationBuilder.CreateIndex(
                name: "IX_MaintenanceTickets_ProjectId",
                table: "MaintenanceTickets",
                column: "ProjectId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MaintenanceTickets_ExecutionMethod",
                table: "MaintenanceTickets",
                sql: "\"ExecutionMethod\" IS NULL OR \"ExecutionMethod\" IN ('PowerCut', 'Hotline')");

            migrationBuilder.CreateIndex(
                name: "IX_MaintenanceTicketReworks_RequestedById",
                table: "MaintenanceTicketReworks",
                column: "RequestedById");

            migrationBuilder.CreateIndex(
                name: "UX_MaintenanceTicketReworks_TicketId_ReworkNumber",
                table: "MaintenanceTicketReworks",
                columns: new[] { "TicketId", "ReworkNumber" },
                unique: true,
                filter: "NOT \"IsDeleted\"");

            migrationBuilder.AddForeignKey(
                name: "FK_MaintenanceTickets_InspectionProjects_ProjectId",
                table: "MaintenanceTickets",
                column: "ProjectId",
                principalTable: "InspectionProjects",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_MaintenanceTickets_Missions_MissionId",
                table: "MaintenanceTickets",
                column: "MissionId",
                principalTable: "Missions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_MaintenanceTickets_InspectionProjects_ProjectId",
                table: "MaintenanceTickets");

            migrationBuilder.DropForeignKey(
                name: "FK_MaintenanceTickets_Missions_MissionId",
                table: "MaintenanceTickets");

            migrationBuilder.DropTable(
                name: "MaintenanceTicketReworks");

            migrationBuilder.DropIndex(
                name: "IX_MaintenanceTickets_MissionId",
                table: "MaintenanceTickets");

            migrationBuilder.DropIndex(
                name: "IX_MaintenanceTickets_ProjectId",
                table: "MaintenanceTickets");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MaintenanceTickets_ExecutionMethod",
                table: "MaintenanceTickets");

            migrationBuilder.DropColumn(
                name: "ActualCompletedAt",
                table: "MaintenanceTickets");

            migrationBuilder.DropColumn(
                name: "CorrectiveAction",
                table: "MaintenanceTickets");

            migrationBuilder.DropColumn(
                name: "ExecutionMethod",
                table: "MaintenanceTickets");

            migrationBuilder.DropColumn(
                name: "MissionId",
                table: "MaintenanceTickets");

            migrationBuilder.DropColumn(
                name: "ProjectId",
                table: "MaintenanceTickets");

            migrationBuilder.DropColumn(
                name: "RootCause",
                table: "MaintenanceTickets");

            migrationBuilder.DropColumn(
                name: "VerificationNotes",
                table: "MaintenanceTickets");
        }
    }
}
