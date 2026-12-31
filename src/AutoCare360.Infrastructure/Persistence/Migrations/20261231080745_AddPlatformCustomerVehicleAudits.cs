using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutoCare360.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPlatformCustomerVehicleAudits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_PlatformOperationAudit_ServiceRequest",
                table: "PlatformOperationAuditEvents");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PlatformOperationAudit_ServiceRequest",
                table: "PlatformOperationAuditEvents",
                sql: "([Operation] NOT IN (101, 102, 103, 104, 105, 110, 111, 112, 113, 114, 115, 116, 117, 118, 120, 121, 122, 123, 124, 125, 126, 127, 128, 129) AND [Operation] NOT BETWEEN 140 AND 178 AND [Operation] NOT BETWEEN 180 AND 196 AND [Operation] NOT BETWEEN 210 AND 212 AND [Operation] NOT BETWEEN 230 AND 232 AND [Operation] NOT BETWEEN 250 AND 265 AND [Operation] NOT BETWEEN 280 AND 292 AND [Operation] NOT BETWEEN 300 AND 302 AND [Operation] NOT BETWEEN 310 AND 315 AND [Operation] NOT BETWEEN 400 AND 499) OR ([SessionId] IS NOT NULL AND [TargetId] IS NOT NULL AND [TargetId] <> '00000000-0000-0000-0000-000000000000')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new System.NotSupportedException("Customer and vehicle audit protections cannot be downgraded automatically.");
        }
    }
}
