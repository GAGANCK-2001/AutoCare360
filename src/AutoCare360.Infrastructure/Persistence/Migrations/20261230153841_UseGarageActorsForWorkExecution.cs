using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutoCare360.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class UseGarageActorsForWorkExecution : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_WorkAssignments_EmployeeAccounts_TenantId_ActorId",
                table: "WorkAssignments");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkAuthorizations_EmployeeAccounts_TenantId_ActorId",
                table: "WorkAuthorizations");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkRecords_EmployeeAccounts_TenantId_ActorId",
                table: "WorkRecords");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PlatformOperationAudit_ServiceRequest",
                table: "PlatformOperationAuditEvents");

            migrationBuilder.CreateIndex(
                name: "IX_WorkTasks_TenantId_CreatedBy",
                table: "WorkTasks",
                columns: new[] { "TenantId", "CreatedBy" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkStockEntries_TenantId_ActorId",
                table: "WorkStockEntries",
                columns: new[] { "TenantId", "ActorId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_PlatformOperationAudit_ServiceRequest",
                table: "PlatformOperationAuditEvents",
                sql: "([Operation] NOT IN (101, 102, 103, 104, 105, 110, 111, 112, 113, 114, 115, 116, 117, 118, 120, 121, 122, 123, 124, 125, 126, 127, 128, 129) AND [Operation] NOT BETWEEN 140 AND 178) OR ([SessionId] IS NOT NULL AND [TargetId] IS NOT NULL AND [TargetId] <> '00000000-0000-0000-0000-000000000000')");

            migrationBuilder.AddForeignKey(
                name: "FK_WorkAssignments_GarageActors_TenantId_ActorId",
                table: "WorkAssignments",
                columns: new[] { "TenantId", "ActorId" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkAuthorizations_GarageActors_TenantId_ActorId",
                table: "WorkAuthorizations",
                columns: new[] { "TenantId", "ActorId" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkRecords_GarageActors_TenantId_ActorId",
                table: "WorkRecords",
                columns: new[] { "TenantId", "ActorId" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkReplays_GarageActors_TenantId_ActorId",
                table: "WorkReplays",
                columns: new[] { "TenantId", "ActorId" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkStockEntries_GarageActors_TenantId_ActorId",
                table: "WorkStockEntries",
                columns: new[] { "TenantId", "ActorId" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkTasks_GarageActors_TenantId_CreatedBy",
                table: "WorkTasks",
                columns: new[] { "TenantId", "CreatedBy" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new System.NotSupportedException("Work actor and replay history cannot be downgraded automatically.");
        }
    }
}
