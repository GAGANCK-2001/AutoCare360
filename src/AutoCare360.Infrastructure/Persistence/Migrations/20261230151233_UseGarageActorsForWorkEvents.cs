using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutoCare360.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class UseGarageActorsForWorkEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_WorkEvents_EmployeeAccounts_TenantId_ActorId",
                table: "WorkEvents");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PlatformOperationAudit_ServiceRequest",
                table: "PlatformOperationAuditEvents");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PlatformOperationAudit_ServiceRequest",
                table: "PlatformOperationAuditEvents",
                sql: "[Operation] NOT IN (101, 102, 103, 104, 105, 110, 111, 112, 113, 114, 115, 116, 117, 118) OR ([SessionId] IS NOT NULL AND [TargetId] IS NOT NULL AND [TargetId] <> '00000000-0000-0000-0000-000000000000')");

            migrationBuilder.AddForeignKey(
                name: "FK_WorkEvents_GarageActors_TenantId_ActorId",
                table: "WorkEvents",
                columns: new[] { "TenantId", "ActorId" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new System.NotSupportedException("Work actor and audit history cannot be downgraded automatically.");
        }
    }
}
