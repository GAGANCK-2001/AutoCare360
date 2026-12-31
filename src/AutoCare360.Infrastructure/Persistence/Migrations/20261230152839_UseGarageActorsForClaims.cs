using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutoCare360.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class UseGarageActorsForClaims : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ClaimDecisions_EmployeeAccounts_TenantId_ActorId",
                table: "ClaimDecisions");

            migrationBuilder.DropForeignKey(
                name: "FK_ClaimEvents_EmployeeAccounts_TenantId_ActorId",
                table: "ClaimEvents");

            migrationBuilder.DropForeignKey(
                name: "FK_ClaimReplays_EmployeeAccounts_TenantId_ActorId",
                table: "ClaimReplays");

            migrationBuilder.DropForeignKey(
                name: "FK_ClaimSubmissions_EmployeeAccounts_TenantId_SubmittedById",
                table: "ClaimSubmissions");

            migrationBuilder.DropForeignKey(
                name: "FK_InsuranceClaims_EmployeeAccounts_TenantId_ReviewedById",
                table: "InsuranceClaims");

            migrationBuilder.DropForeignKey(
                name: "FK_InsuranceClaims_EmployeeAccounts_TenantId_SubmittedById",
                table: "InsuranceClaims");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PlatformOperationAudit_ServiceRequest",
                table: "PlatformOperationAuditEvents");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PlatformOperationAudit_ServiceRequest",
                table: "PlatformOperationAuditEvents",
                sql: "[Operation] NOT IN (101, 102, 103, 104, 105, 110, 111, 112, 113, 114, 115, 116, 117, 118, 120, 121, 122, 123, 124, 125, 126, 127, 128, 129) OR ([SessionId] IS NOT NULL AND [TargetId] IS NOT NULL AND [TargetId] <> '00000000-0000-0000-0000-000000000000')");

            migrationBuilder.AddForeignKey(
                name: "FK_ClaimDecisions_GarageActors_TenantId_ActorId",
                table: "ClaimDecisions",
                columns: new[] { "TenantId", "ActorId" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ClaimEvents_GarageActors_TenantId_ActorId",
                table: "ClaimEvents",
                columns: new[] { "TenantId", "ActorId" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ClaimReplays_GarageActors_TenantId_ActorId",
                table: "ClaimReplays",
                columns: new[] { "TenantId", "ActorId" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ClaimSubmissions_GarageActors_TenantId_SubmittedById",
                table: "ClaimSubmissions",
                columns: new[] { "TenantId", "SubmittedById" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_InsuranceClaims_GarageActors_TenantId_ReviewedById",
                table: "InsuranceClaims",
                columns: new[] { "TenantId", "ReviewedById" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_InsuranceClaims_GarageActors_TenantId_SubmittedById",
                table: "InsuranceClaims",
                columns: new[] { "TenantId", "SubmittedById" },
                principalTable: "GarageActors",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new System.NotSupportedException("Claim actor and replay history cannot be downgraded automatically.");
        }
    }
}
