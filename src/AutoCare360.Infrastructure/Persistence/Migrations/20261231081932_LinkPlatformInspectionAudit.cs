using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutoCare360.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LinkPlatformInspectionAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_WorkEvents_TenantId_ExecutionId_Sequence",
                table: "WorkEvents");

            migrationBuilder.AddColumn<long>(
                name: "RelatedWorkSequence",
                table: "PlatformOperationAuditEvents",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_WorkEvents_TenantId_ExecutionId_Sequence",
                table: "WorkEvents",
                columns: new[] { "TenantId", "ExecutionId", "Sequence" });

            migrationBuilder.CreateIndex(
                name: "IX_PlatformOperationAuditEvents_TenantId_TargetId_RelatedWorkSequence",
                table: "PlatformOperationAuditEvents",
                columns: new[] { "TenantId", "TargetId", "RelatedWorkSequence" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_PlatformOperationAudit_InspectionSequence",
                table: "PlatformOperationAuditEvents",
                sql: "[Operation] NOT IN (155, 156) OR [RelatedWorkSequence] IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_PlatformOperationAuditEvents_WorkEvents_TenantId_TargetId_RelatedWorkSequence",
                table: "PlatformOperationAuditEvents",
                columns: new[] { "TenantId", "TargetId", "RelatedWorkSequence" },
                principalTable: "WorkEvents",
                principalColumns: new[] { "TenantId", "ExecutionId", "Sequence" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new System.NotSupportedException("Automatic rollback would discard inspection audit links; restore from a verified backup instead.");
        }
    }
}
