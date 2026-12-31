using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutoCare360.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class UseGarageActorsForRepairOrders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_RepairOrderConversionReplays_EmployeeAccounts_TenantId_ActorId",
                table: "RepairOrderConversionReplays");

            migrationBuilder.DropForeignKey(
                name: "FK_RepairOrders_EmployeeAccounts_TenantId_CreatedById",
                table: "RepairOrders");

            migrationBuilder.AddForeignKey(
                name: "FK_RepairOrderConversionReplays_GarageActors_TenantId_ActorId",
                table: "RepairOrderConversionReplays",
                columns: new[] { "TenantId", "ActorId" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_RepairOrders_GarageActors_TenantId_CreatedById",
                table: "RepairOrders",
                columns: new[] { "TenantId", "CreatedById" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new System.NotSupportedException("Repair order actor and replay history cannot be downgraded automatically.");
        }
    }
}
