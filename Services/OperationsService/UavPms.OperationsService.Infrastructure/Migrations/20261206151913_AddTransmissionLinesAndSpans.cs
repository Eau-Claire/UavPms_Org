using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NetTopologySuite.Geometries;

#nullable disable

namespace UavPms.OperationsService.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddTransmissionLinesAndSpans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Towers_TowerCode",
                table: "Towers");

            migrationBuilder.RenameColumn(
                name: "PoleType",
                table: "Towers",
                newName: "TowerType");

            migrationBuilder.AddColumn<bool>(
                name: "IsActive",
                table: "Towers",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<int>(
                name: "SequenceOrder",
                table: "Towers",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<Guid>(
                name: "TransmissionLineId",
                table: "Towers",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "TransmissionLines",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RegionId = table.Column<Guid>(type: "uuid", nullable: false),
                    LineCode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    VoltageKv = table.Column<int>(type: "integer", nullable: false, defaultValue: 110),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TransmissionLines", x => x.Id);
                    table.CheckConstraint("CK_TransmissionLines_VoltageKv", "\"VoltageKv\" = 110");
                    table.ForeignKey(
                        name: "FK_TransmissionLines_Regions_RegionId",
                        column: x => x.RegionId,
                        principalTable: "Regions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Spans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TransmissionLineId = table.Column<Guid>(type: "uuid", nullable: false),
                    FromTowerId = table.Column<Guid>(type: "uuid", nullable: false),
                    ToTowerId = table.Column<Guid>(type: "uuid", nullable: false),
                    SpanCode = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SequenceOrder = table.Column<int>(type: "integer", nullable: false),
                    Geom = table.Column<LineString>(type: "geometry(LineString,4326)", nullable: false),
                    LengthMeters = table.Column<double>(type: "double precision", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Spans", x => x.Id);
                    table.CheckConstraint("CK_Spans_DistinctTowers", "\"FromTowerId\" <> \"ToTowerId\"");
                    table.CheckConstraint("CK_Spans_LengthMeters", "\"LengthMeters\" >= 0");
                    table.ForeignKey(
                        name: "FK_Spans_Towers_FromTowerId",
                        column: x => x.FromTowerId,
                        principalTable: "Towers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Spans_Towers_ToTowerId",
                        column: x => x.ToTowerId,
                        principalTable: "Towers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Spans_TransmissionLines_TransmissionLineId",
                        column: x => x.TransmissionLineId,
                        principalTable: "TransmissionLines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Towers_TransmissionLineId_SequenceOrder",
                table: "Towers",
                columns: new[] { "TransmissionLineId", "SequenceOrder" });

            migrationBuilder.CreateIndex(
                name: "UX_Towers_TransmissionLineId_TowerCode",
                table: "Towers",
                columns: new[] { "TransmissionLineId", "TowerCode" },
                unique: true,
                filter: "\"TransmissionLineId\" IS NOT NULL AND NOT \"IsDeleted\"");

            migrationBuilder.CreateIndex(
                name: "IX_Spans_FromTowerId",
                table: "Spans",
                column: "FromTowerId");

            migrationBuilder.CreateIndex(
                name: "IX_Spans_Geom",
                table: "Spans",
                column: "Geom")
                .Annotation("Npgsql:IndexMethod", "gist");

            migrationBuilder.CreateIndex(
                name: "IX_Spans_ToTowerId",
                table: "Spans",
                column: "ToTowerId");

            migrationBuilder.CreateIndex(
                name: "IX_Spans_TransmissionLineId_SequenceOrder",
                table: "Spans",
                columns: new[] { "TransmissionLineId", "SequenceOrder" });

            migrationBuilder.CreateIndex(
                name: "UX_Spans_ActivePair",
                table: "Spans",
                columns: new[] { "TransmissionLineId", "FromTowerId", "ToTowerId" },
                unique: true,
                filter: "\"IsActive\" = true AND NOT \"IsDeleted\"");

            migrationBuilder.CreateIndex(
                name: "IX_TransmissionLines_RegionId",
                table: "TransmissionLines",
                column: "RegionId");

            migrationBuilder.CreateIndex(
                name: "UX_TransmissionLines_LineCode",
                table: "TransmissionLines",
                column: "LineCode",
                unique: true,
                filter: "NOT \"IsDeleted\"");

            migrationBuilder.AddForeignKey(
                name: "FK_Towers_TransmissionLines_TransmissionLineId",
                table: "Towers",
                column: "TransmissionLineId",
                principalTable: "TransmissionLines",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Towers_TransmissionLines_TransmissionLineId",
                table: "Towers");

            migrationBuilder.DropTable(
                name: "Spans");

            migrationBuilder.DropTable(
                name: "TransmissionLines");

            migrationBuilder.DropIndex(
                name: "IX_Towers_TransmissionLineId_SequenceOrder",
                table: "Towers");

            migrationBuilder.DropIndex(
                name: "UX_Towers_TransmissionLineId_TowerCode",
                table: "Towers");

            migrationBuilder.DropColumn(
                name: "IsActive",
                table: "Towers");

            migrationBuilder.DropColumn(
                name: "SequenceOrder",
                table: "Towers");

            migrationBuilder.DropColumn(
                name: "TransmissionLineId",
                table: "Towers");

            migrationBuilder.RenameColumn(
                name: "TowerType",
                table: "Towers",
                newName: "PoleType");

            migrationBuilder.CreateIndex(
                name: "IX_Towers_TowerCode",
                table: "Towers",
                column: "TowerCode",
                unique: true);
        }
    }
}
