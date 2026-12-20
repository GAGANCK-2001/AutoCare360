using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutoCare360.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddVehicleDeliveries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "VehicleDeliveries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExecutionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EstimateId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RevisionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AuthorizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InspectionSequence = table.Column<long>(type: "bigint", nullable: false),
                    SourceVersion = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    PlannedPickupUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    PreparedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PreparedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    State = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    HandoverJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CompletedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CompletedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VehicleDeliveries", x => x.Id);
                    table.UniqueConstraint("AK_VehicleDeliveries_TenantId_Id", x => new { x.TenantId, x.Id });
                    table.ForeignKey(
                        name: "FK_VehicleDeliveries_BillingInvoices_TenantId_InvoiceId",
                        columns: x => new { x.TenantId, x.InvoiceId },
                        principalTable: "BillingInvoices",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VehicleDeliveries_EmployeeAccounts_TenantId_CompletedBy",
                        columns: x => new { x.TenantId, x.CompletedBy },
                        principalTable: "EmployeeAccounts",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VehicleDeliveries_EmployeeAccounts_TenantId_PreparedBy",
                        columns: x => new { x.TenantId, x.PreparedBy },
                        principalTable: "EmployeeAccounts",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VehicleDeliveries_EstimateRevisions_TenantId_EstimateId_RevisionId",
                        columns: x => new { x.TenantId, x.EstimateId, x.RevisionId },
                        principalTable: "EstimateRevisions",
                        principalColumns: new[] { "TenantId", "EstimateId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VehicleDeliveries_RepairOrders_TenantId_OrderId",
                        columns: x => new { x.TenantId, x.OrderId },
                        principalTable: "RepairOrders",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VehicleDeliveries_WorkAuthorizations_TenantId_ExecutionId_AuthorizationId",
                        columns: x => new { x.TenantId, x.ExecutionId, x.AuthorizationId },
                        principalTable: "WorkAuthorizations",
                        principalColumns: new[] { "TenantId", "ExecutionId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VehicleDeliveries_WorkExecutions_TenantId_ExecutionId",
                        columns: x => new { x.TenantId, x.ExecutionId },
                        principalTable: "WorkExecutions",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "VehicleDeliveryReplays",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Key = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Fingerprint = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Response = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VehicleDeliveryReplays", x => new { x.TenantId, x.ActorId, x.Key });
                    table.ForeignKey(
                        name: "FK_VehicleDeliveryReplays_EmployeeAccounts_TenantId_ActorId",
                        columns: x => new { x.TenantId, x.ActorId },
                        principalTable: "EmployeeAccounts",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "VehicleDeliveryEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DeliveryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Action = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    AtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VehicleDeliveryEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VehicleDeliveryEvents_EmployeeAccounts_TenantId_ActorId",
                        columns: x => new { x.TenantId, x.ActorId },
                        principalTable: "EmployeeAccounts",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VehicleDeliveryEvents_VehicleDeliveries_TenantId_DeliveryId",
                        columns: x => new { x.TenantId, x.DeliveryId },
                        principalTable: "VehicleDeliveries",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_VehicleDeliveries_TenantId_CompletedBy",
                table: "VehicleDeliveries",
                columns: new[] { "TenantId", "CompletedBy" });

            migrationBuilder.CreateIndex(
                name: "IX_VehicleDeliveries_TenantId_EstimateId_RevisionId",
                table: "VehicleDeliveries",
                columns: new[] { "TenantId", "EstimateId", "RevisionId" });

            migrationBuilder.CreateIndex(
                name: "IX_VehicleDeliveries_TenantId_ExecutionId_AuthorizationId",
                table: "VehicleDeliveries",
                columns: new[] { "TenantId", "ExecutionId", "AuthorizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_VehicleDeliveries_TenantId_InvoiceId",
                table: "VehicleDeliveries",
                columns: new[] { "TenantId", "InvoiceId" });

            migrationBuilder.CreateIndex(
                name: "IX_VehicleDeliveries_TenantId_OrderId",
                table: "VehicleDeliveries",
                columns: new[] { "TenantId", "OrderId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VehicleDeliveries_TenantId_PreparedBy",
                table: "VehicleDeliveries",
                columns: new[] { "TenantId", "PreparedBy" });

            migrationBuilder.CreateIndex(
                name: "IX_VehicleDeliveryEvents_TenantId_ActorId",
                table: "VehicleDeliveryEvents",
                columns: new[] { "TenantId", "ActorId" });

            migrationBuilder.CreateIndex(
                name: "IX_VehicleDeliveryEvents_TenantId_DeliveryId",
                table: "VehicleDeliveryEvents",
                columns: new[] { "TenantId", "DeliveryId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "VehicleDeliveryEvents");

            migrationBuilder.DropTable(
                name: "VehicleDeliveryReplays");

            migrationBuilder.DropTable(
                name: "VehicleDeliveries");
        }
    }
}
