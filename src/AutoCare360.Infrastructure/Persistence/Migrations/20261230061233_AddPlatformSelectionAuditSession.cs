using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutoCare360.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPlatformSelectionAuditSession : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "SessionId",
                table: "PlatformOperationAuditEvents",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PlatformOperationAuditEvents_SessionId",
                table: "PlatformOperationAuditEvents",
                column: "SessionId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PlatformOperationAudit_SelectionSession",
                table: "PlatformOperationAuditEvents",
                sql: "[Operation] <> 100 OR [SessionId] IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_PlatformOperationAuditEvents_PlatformSessions_SessionId",
                table: "PlatformOperationAuditEvents",
                column: "SessionId",
                principalTable: "PlatformSessions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Removing platform selection session attribution would erase audit history.");
        }
    }
}
