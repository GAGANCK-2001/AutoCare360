using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutoCare360.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGarageActorFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "GarageActors",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PlatformAssignmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GarageActors", x => new { x.TenantId, x.Id });
                    table.UniqueConstraint("AK_GarageActors_TenantId_Id_Kind", x => new { x.TenantId, x.Id, x.Kind });
                    table.CheckConstraint("CK_GarageActors_Kind", "[Id] <> '00000000-0000-0000-0000-000000000000' AND (([Kind] = 1 AND [EmployeeId] IS NOT NULL AND [EmployeeId] = [Id] AND [PlatformAssignmentId] IS NULL) OR ([Kind] = 2 AND [EmployeeId] IS NULL AND [PlatformAssignmentId] IS NOT NULL))");
                    table.ForeignKey(
                        name: "FK_GarageActors_EmployeeAccounts_TenantId_EmployeeId",
                        columns: x => new { x.TenantId, x.EmployeeId },
                        principalTable: "EmployeeAccounts",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_GarageActors_PlatformAccessAssignments_PlatformAssignmentId",
                        column: x => x.PlatformAssignmentId,
                        principalTable: "PlatformAccessAssignments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_GarageActors_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PlatformOperationAuditEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorKind = table.Column<int>(type: "int", nullable: false),
                    CorrelationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Operation = table.Column<int>(type: "int", nullable: false),
                    Outcome = table.Column<int>(type: "int", nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlatformOperationAuditEvents", x => x.Id);
                    table.CheckConstraint("CK_PlatformOperationAudit_Fields", "[ActorKind] = 2 AND [Operation] > 0 AND [Outcome] IN (1, 2) AND [CorrelationId] <> '00000000-0000-0000-0000-000000000000'");
                    table.ForeignKey(
                        name: "FK_PlatformOperationAuditEvents_GarageActors_TenantId_ActorId_ActorKind",
                        columns: x => new { x.TenantId, x.ActorId, x.ActorKind },
                        principalTable: "GarageActors",
                        principalColumns: new[] { "TenantId", "Id", "Kind" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GarageActors_PlatformAssignmentId",
                table: "GarageActors",
                column: "PlatformAssignmentId");

            migrationBuilder.CreateIndex(
                name: "IX_GarageActors_TenantId_EmployeeId",
                table: "GarageActors",
                columns: new[] { "TenantId", "EmployeeId" },
                unique: true,
                filter: "[EmployeeId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_GarageActors_TenantId_PlatformAssignmentId",
                table: "GarageActors",
                columns: new[] { "TenantId", "PlatformAssignmentId" },
                unique: true,
                filter: "[PlatformAssignmentId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PlatformOperationAuditEvents_CorrelationId",
                table: "PlatformOperationAuditEvents",
                column: "CorrelationId");

            migrationBuilder.CreateIndex(
                name: "IX_PlatformOperationAuditEvents_TenantId_ActorId_ActorKind",
                table: "PlatformOperationAuditEvents",
                columns: new[] { "TenantId", "ActorId", "ActorKind" });

            migrationBuilder.CreateIndex(
                name: "IX_PlatformOperationAuditEvents_TenantId_OccurredAt",
                table: "PlatformOperationAuditEvents",
                columns: new[] { "TenantId", "OccurredAt" });

            // Preserve existing employee actor IDs. Existing operational rows are
            // untouched; a later migration must reconcile newly created employees
            // before replacing any operational foreign keys.
            migrationBuilder.Sql("INSERT INTO [GarageActors] ([TenantId], [Id], [Kind], [EmployeeId], [PlatformAssignmentId]) SELECT [TenantId], [Id], 1, [Id], NULL FROM [EmployeeAccounts];");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Garage actor and audit history cannot be removed by an automatic rollback.");
        }
    }
}
