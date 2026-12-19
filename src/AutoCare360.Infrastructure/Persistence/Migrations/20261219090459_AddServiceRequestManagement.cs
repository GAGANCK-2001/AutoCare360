using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutoCare360.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddServiceRequestManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "TimeZoneId",
                table: "Workshops",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            // Legacy ownership remains nullable. Use SQL unique indexes and restricted
            // composite FKs without making legacy TenantId an EF alternate key.
            migrationBuilder.CreateIndex(
                name: "UX_Vehicles_Tenant_Customer_Id",
                table: "Vehicles",
                columns: new[] { "TenantId", "CustomerId", "Id" },
                unique: true);
            migrationBuilder.CreateTable(
                name: "ServiceRequestCounters",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    NextNumber = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ServiceRequestCounters", x => x.TenantId);
                    table.ForeignKey(
                        name: "FK_ServiceRequestCounters_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ServiceRequests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VehicleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedById = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedById = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Number = table.Column<long>(type: "bigint", nullable: false),
                    Type = table.Column<int>(type: "int", nullable: false),
                    Source = table.Column<int>(type: "int", nullable: false),
                    Priority = table.Column<int>(type: "int", nullable: false),
                    ReportedConcerns = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Odometer = table.Column<int>(type: "int", nullable: true),
                    OdometerUnit = table.Column<int>(type: "int", nullable: true),
                    AppointmentUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    AppointmentTimeZone = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    CheckedInAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CancellationReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ServiceRequests", x => x.Id);
                    table.UniqueConstraint("AK_ServiceRequests_TenantId_Id", x => new { x.TenantId, x.Id });
                    table.ForeignKey(
                        name: "FK_ServiceRequests_EmployeeAccounts_TenantId_CreatedById",
                        columns: x => new { x.TenantId, x.CreatedById },
                        principalTable: "EmployeeAccounts",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ServiceRequests_EmployeeAccounts_TenantId_UpdatedById",
                        columns: x => new { x.TenantId, x.UpdatedById },
                        principalTable: "EmployeeAccounts",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ServiceRequests_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ServiceRequestHistory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Previous = table.Column<int>(type: "int", nullable: true),
                    Current = table.Column<int>(type: "int", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Action = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ServiceRequestHistory", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ServiceRequestHistory_EmployeeAccounts_TenantId_ActorId",
                        columns: x => new { x.TenantId, x.ActorId },
                        principalTable: "EmployeeAccounts",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ServiceRequestHistory_ServiceRequests_TenantId_RequestId",
                        columns: x => new { x.TenantId, x.RequestId },
                        principalTable: "ServiceRequests",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ServiceRequestItems",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Position = table.Column<int>(type: "int", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ServiceRequestItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ServiceRequestItems_ServiceRequests_TenantId_RequestId",
                        columns: x => new { x.TenantId, x.RequestId },
                        principalTable: "ServiceRequests",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ServiceRequestReplays",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Key = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Fingerprint = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    RequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Response = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ServiceRequestReplays", x => new { x.TenantId, x.ActorId, x.Key });
                    table.ForeignKey(
                        name: "FK_ServiceRequestReplays_EmployeeAccounts_TenantId_ActorId",
                        columns: x => new { x.TenantId, x.ActorId },
                        principalTable: "EmployeeAccounts",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ServiceRequestReplays_ServiceRequests_TenantId_RequestId",
                        columns: x => new { x.TenantId, x.RequestId },
                        principalTable: "ServiceRequests",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ServiceRequestHistory_TenantId_ActorId",
                table: "ServiceRequestHistory",
                columns: new[] { "TenantId", "ActorId" });

            migrationBuilder.CreateIndex(
                name: "IX_ServiceRequestHistory_TenantId_RequestId",
                table: "ServiceRequestHistory",
                columns: new[] { "TenantId", "RequestId" });

            migrationBuilder.CreateIndex(
                name: "IX_ServiceRequestItems_TenantId_RequestId_Position",
                table: "ServiceRequestItems",
                columns: new[] { "TenantId", "RequestId", "Position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ServiceRequestReplays_ExpiresAtUtc",
                table: "ServiceRequestReplays",
                column: "ExpiresAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_ServiceRequestReplays_TenantId_RequestId",
                table: "ServiceRequestReplays",
                columns: new[] { "TenantId", "RequestId" });

            migrationBuilder.CreateIndex(
                name: "IX_ServiceRequests_TenantId_AppointmentUtc",
                table: "ServiceRequests",
                columns: new[] { "TenantId", "AppointmentUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ServiceRequests_TenantId_CreatedById",
                table: "ServiceRequests",
                columns: new[] { "TenantId", "CreatedById" });

            migrationBuilder.CreateIndex(
                name: "IX_ServiceRequests_TenantId_CustomerId",
                table: "ServiceRequests",
                columns: new[] { "TenantId", "CustomerId" });

            migrationBuilder.CreateIndex(
                name: "IX_ServiceRequests_TenantId_Status_CreatedAtUtc_Id",
                table: "ServiceRequests",
                columns: new[] { "TenantId", "Status", "CreatedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_ServiceRequests_TenantId_UpdatedById",
                table: "ServiceRequests",
                columns: new[] { "TenantId", "UpdatedById" });

            migrationBuilder.CreateIndex(
                name: "IX_ServiceRequests_TenantId_VehicleId",
                table: "ServiceRequests",
                columns: new[] { "TenantId", "VehicleId" });

            migrationBuilder.CreateIndex(
                name: "UX_ServiceRequests_Tenant_Number",
                table: "ServiceRequests",
                columns: new[] { "TenantId", "Number" },
                unique: true);
            migrationBuilder.AddForeignKey(
                name: "FK_ServiceRequests_Customers_TenantId_CustomerId",
                table: "ServiceRequests", columns: new[] { "TenantId", "CustomerId" },
                principalTable: "Customers", principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);
            migrationBuilder.AddForeignKey(
                name: "FK_ServiceRequests_Vehicles_TenantId_CustomerId_VehicleId",
                table: "ServiceRequests", columns: new[] { "TenantId", "CustomerId", "VehicleId" },
                principalTable: "Vehicles", principalColumns: new[] { "TenantId", "CustomerId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ServiceRequestCounters");

            migrationBuilder.DropTable(
                name: "ServiceRequestHistory");

            migrationBuilder.DropTable(
                name: "ServiceRequestItems");

            migrationBuilder.DropTable(
                name: "ServiceRequestReplays");

            migrationBuilder.DropTable(
                name: "ServiceRequests");

            migrationBuilder.DropIndex(name: "UX_Vehicles_Tenant_Customer_Id", table: "Vehicles");
            migrationBuilder.DropColumn(
                name: "TimeZoneId",
                table: "Workshops");
        }
    }
}
