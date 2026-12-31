using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutoCare360.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class UseGarageActorsForServiceRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ServiceRequestHistory_EmployeeAccounts_TenantId_ActorId",
                table: "ServiceRequestHistory");

            migrationBuilder.DropForeignKey(
                name: "FK_ServiceRequestReplays_EmployeeAccounts_TenantId_ActorId",
                table: "ServiceRequestReplays");

            migrationBuilder.DropForeignKey(
                name: "FK_ServiceRequests_EmployeeAccounts_TenantId_CreatedById",
                table: "ServiceRequests");

            migrationBuilder.DropForeignKey(
                name: "FK_ServiceRequests_EmployeeAccounts_TenantId_UpdatedById",
                table: "ServiceRequests");

            migrationBuilder.AddForeignKey(
                name: "FK_ServiceRequestHistory_GarageActors_TenantId_ActorId",
                table: "ServiceRequestHistory",
                columns: new[] { "TenantId", "ActorId" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ServiceRequestReplays_GarageActors_TenantId_ActorId",
                table: "ServiceRequestReplays",
                columns: new[] { "TenantId", "ActorId" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ServiceRequests_GarageActors_TenantId_CreatedById",
                table: "ServiceRequests",
                columns: new[] { "TenantId", "CreatedById" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ServiceRequests_GarageActors_TenantId_UpdatedById",
                table: "ServiceRequests",
                columns: new[] { "TenantId", "UpdatedById" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new System.NotSupportedException("Service request actor and replay history cannot be downgraded automatically.");
        }
    }
}
