using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutoCare360.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class UseGarageActorsForStock : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_StockAdjustments_EmployeeAccounts_TenantId_ApprovedBy",
                table: "StockAdjustments");

            migrationBuilder.DropForeignKey(
                name: "FK_StockAdjustments_EmployeeAccounts_TenantId_RequestedBy",
                table: "StockAdjustments");

            migrationBuilder.DropForeignKey(
                name: "FK_StockMovements_EmployeeAccounts_TenantId_ActorId",
                table: "StockMovements");

            migrationBuilder.DropForeignKey(
                name: "FK_StockReplays_EmployeeAccounts_TenantId_ActorId",
                table: "StockReplays");

            migrationBuilder.DropIndex(
                name: "IX_StockAdjustments_TenantId_ApprovedBy",
                table: "StockAdjustments");

            migrationBuilder.DropIndex(
                name: "IX_StockAdjustments_TenantId_RequestedBy",
                table: "StockAdjustments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_StockAdjustments_Independent",
                table: "StockAdjustments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PlatformOperationAudit_ServiceRequest",
                table: "PlatformOperationAuditEvents");

            migrationBuilder.AddColumn<int>(
                name: "ApprovedActorKind",
                table: "StockAdjustments",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RequestedActorKind",
                table: "StockAdjustments",
                type: "int",
                nullable: false,
                defaultValue: 1);

            // Existing approved adjustments used employee-only foreign keys.
            // Dynamic SQL compiles after the new column is created in this batch.
            migrationBuilder.Sql("EXEC(N'UPDATE [StockAdjustments] SET [ApprovedActorKind] = 1 WHERE [ApprovedBy] IS NOT NULL')");

            migrationBuilder.CreateIndex(
                name: "IX_StockAdjustments_TenantId_ApprovedBy_ApprovedActorKind",
                table: "StockAdjustments",
                columns: new[] { "TenantId", "ApprovedBy", "ApprovedActorKind" });

            migrationBuilder.CreateIndex(
                name: "IX_StockAdjustments_TenantId_RequestedBy_RequestedActorKind",
                table: "StockAdjustments",
                columns: new[] { "TenantId", "RequestedBy", "RequestedActorKind" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_StockAdjustments_Independent",
                table: "StockAdjustments",
                sql: "[RequestedActorKind] IN (1, 2) AND (([ApprovedBy] IS NULL AND [ApprovedActorKind] IS NULL) OR ([ApprovedBy] IS NOT NULL AND [ApprovedActorKind] IS NOT NULL AND [ApprovedActorKind] IN (1, 2) AND ([ApprovedBy] <> [RequestedBy] OR ([RequestedActorKind] = 2 AND [ApprovedActorKind] = 2))))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PlatformOperationAudit_ServiceRequest",
                table: "PlatformOperationAuditEvents",
                sql: "([Operation] NOT IN (101, 102, 103, 104, 105, 110, 111, 112, 113, 114, 115, 116, 117, 118, 120, 121, 122, 123, 124, 125, 126, 127, 128, 129) AND [Operation] NOT BETWEEN 140 AND 178 AND [Operation] NOT BETWEEN 180 AND 196 AND [Operation] NOT BETWEEN 210 AND 212 AND [Operation] NOT BETWEEN 230 AND 232) OR ([SessionId] IS NOT NULL AND [TargetId] IS NOT NULL AND [TargetId] <> '00000000-0000-0000-0000-000000000000')");

            migrationBuilder.AddForeignKey(
                name: "FK_StockAdjustments_GarageActors_TenantId_ApprovedBy_ApprovedActorKind",
                table: "StockAdjustments",
                columns: new[] { "TenantId", "ApprovedBy", "ApprovedActorKind" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id", "Kind" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StockAdjustments_GarageActors_TenantId_RequestedBy_RequestedActorKind",
                table: "StockAdjustments",
                columns: new[] { "TenantId", "RequestedBy", "RequestedActorKind" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id", "Kind" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StockMovements_GarageActors_TenantId_ActorId",
                table: "StockMovements",
                columns: new[] { "TenantId", "ActorId" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StockReplays_GarageActors_TenantId_ActorId",
                table: "StockReplays",
                columns: new[] { "TenantId", "ActorId" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new System.NotSupportedException("Stock actor and audit history cannot be downgraded automatically.");
        }
    }
}
