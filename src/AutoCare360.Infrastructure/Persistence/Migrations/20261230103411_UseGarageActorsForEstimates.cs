using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutoCare360.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class UseGarageActorsForEstimates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_EstimateEvents_EmployeeAccounts_TenantId_ActorId",
                table: "EstimateEvents");

            migrationBuilder.DropForeignKey(
                name: "FK_EstimateReplays_EmployeeAccounts_TenantId_ActorId",
                table: "EstimateReplays");

            migrationBuilder.DropForeignKey(
                name: "FK_EstimateRevisions_EmployeeAccounts_TenantId_CreatedById",
                table: "EstimateRevisions");

            migrationBuilder.DropForeignKey(
                name: "FK_Estimates_EmployeeAccounts_TenantId_CreatedById",
                table: "Estimates");

            migrationBuilder.AddForeignKey(
                name: "FK_EstimateEvents_GarageActors_TenantId_ActorId",
                table: "EstimateEvents",
                columns: new[] { "TenantId", "ActorId" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EstimateReplays_GarageActors_TenantId_ActorId",
                table: "EstimateReplays",
                columns: new[] { "TenantId", "ActorId" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EstimateRevisions_GarageActors_TenantId_CreatedById",
                table: "EstimateRevisions",
                columns: new[] { "TenantId", "CreatedById" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Estimates_GarageActors_TenantId_CreatedById",
                table: "Estimates",
                columns: new[] { "TenantId", "CreatedById" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new System.NotSupportedException("Estimate actor and replay history cannot be downgraded automatically.");
        }
    }
}
