using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutoCare360.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPlatformAccessAssignments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PlatformAccessAssignments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Issuer = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SubjectId = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Permission = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlatformAccessAssignments", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PlatformAccessAuditEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Action = table.Column<int>(type: "int", nullable: false),
                    Outcome = table.Column<int>(type: "int", nullable: false),
                    CorrelationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AssignmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlatformAccessAuditEvents", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PlatformAccessAssignments_Issuer_SubjectId_Permission",
                table: "PlatformAccessAssignments",
                columns: new[] { "Issuer", "SubjectId", "Permission" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PlatformAccessAuditEvents_CorrelationId",
                table: "PlatformAccessAuditEvents",
                column: "CorrelationId");

            migrationBuilder.CreateIndex(
                name: "IX_PlatformAccessAuditEvents_OccurredAt",
                table: "PlatformAccessAuditEvents",
                column: "OccurredAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlatformAccessAssignments");

            migrationBuilder.DropTable(
                name: "PlatformAccessAuditEvents");
        }
    }
}
