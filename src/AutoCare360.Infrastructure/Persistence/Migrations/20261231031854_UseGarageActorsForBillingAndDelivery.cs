using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutoCare360.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class UseGarageActorsForBillingAndDelivery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_VehicleDeliveries_EmployeeAccounts_TenantId_CompletedBy",
                table: "VehicleDeliveries");

            migrationBuilder.DropForeignKey(
                name: "FK_VehicleDeliveries_EmployeeAccounts_TenantId_PreparedBy",
                table: "VehicleDeliveries");

            migrationBuilder.DropForeignKey(
                name: "FK_VehicleDeliveryEvents_EmployeeAccounts_TenantId_ActorId",
                table: "VehicleDeliveryEvents");

            migrationBuilder.DropForeignKey(
                name: "FK_VehicleDeliveryReplays_EmployeeAccounts_TenantId_ActorId",
                table: "VehicleDeliveryReplays");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PlatformOperationAudit_ServiceRequest",
                table: "PlatformOperationAuditEvents");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PlatformOperationAudit_ServiceRequest",
                table: "PlatformOperationAuditEvents",
                sql: "([Operation] NOT IN (101, 102, 103, 104, 105, 110, 111, 112, 113, 114, 115, 116, 117, 118, 120, 121, 122, 123, 124, 125, 126, 127, 128, 129) AND [Operation] NOT BETWEEN 140 AND 178 AND [Operation] NOT BETWEEN 180 AND 196 AND [Operation] NOT BETWEEN 210 AND 212 AND [Operation] NOT BETWEEN 230 AND 232 AND [Operation] NOT BETWEEN 250 AND 265 AND [Operation] NOT BETWEEN 280 AND 292) OR ([SessionId] IS NOT NULL AND [TargetId] IS NOT NULL AND [TargetId] <> '00000000-0000-0000-0000-000000000000')");

            migrationBuilder.CreateIndex(
                name: "IX_BillingPayments_TenantId_ActorId",
                table: "BillingPayments",
                columns: new[] { "TenantId", "ActorId" });

            migrationBuilder.CreateIndex(
                name: "IX_BillingPaymentReversals_TenantId_ActorId",
                table: "BillingPaymentReversals",
                columns: new[] { "TenantId", "ActorId" });

            migrationBuilder.CreateIndex(
                name: "IX_BillingInvoices_TenantId_CreatedBy",
                table: "BillingInvoices",
                columns: new[] { "TenantId", "CreatedBy" });

            migrationBuilder.CreateIndex(
                name: "IX_BillingEvents_TenantId_ActorId",
                table: "BillingEvents",
                columns: new[] { "TenantId", "ActorId" });

            migrationBuilder.AddForeignKey(
                name: "FK_BillingEvents_GarageActors_TenantId_ActorId",
                table: "BillingEvents",
                columns: new[] { "TenantId", "ActorId" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_BillingInvoices_GarageActors_TenantId_CreatedBy",
                table: "BillingInvoices",
                columns: new[] { "TenantId", "CreatedBy" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_BillingPaymentReversals_GarageActors_TenantId_ActorId",
                table: "BillingPaymentReversals",
                columns: new[] { "TenantId", "ActorId" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_BillingPayments_GarageActors_TenantId_ActorId",
                table: "BillingPayments",
                columns: new[] { "TenantId", "ActorId" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_BillingReplays_GarageActors_TenantId_ActorId",
                table: "BillingReplays",
                columns: new[] { "TenantId", "ActorId" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_VehicleDeliveries_GarageActors_TenantId_CompletedBy",
                table: "VehicleDeliveries",
                columns: new[] { "TenantId", "CompletedBy" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_VehicleDeliveries_GarageActors_TenantId_PreparedBy",
                table: "VehicleDeliveries",
                columns: new[] { "TenantId", "PreparedBy" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_VehicleDeliveryEvents_GarageActors_TenantId_ActorId",
                table: "VehicleDeliveryEvents",
                columns: new[] { "TenantId", "ActorId" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_VehicleDeliveryReplays_GarageActors_TenantId_ActorId",
                table: "VehicleDeliveryReplays",
                columns: new[] { "TenantId", "ActorId" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new System.NotSupportedException("Billing and delivery actor history cannot be downgraded automatically.");
        }
    }
}
