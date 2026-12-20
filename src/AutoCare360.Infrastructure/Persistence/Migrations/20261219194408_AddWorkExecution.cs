using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutoCare360.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkExecution : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "WorkAssignments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExecutionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TechnicianId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkAssignments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WorkAssignments_EmployeeAccounts_TenantId_ActorId",
                        columns: x => new { x.TenantId, x.ActorId },
                        principalTable: "EmployeeAccounts",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkAssignments_EmployeeAccounts_TenantId_TechnicianId",
                        columns: x => new { x.TenantId, x.TechnicianId },
                        principalTable: "EmployeeAccounts",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WorkAuthorizations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExecutionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EstimateId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RevisionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Reference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Method = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    VerifiedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkAuthorizations", x => x.Id);
                    table.UniqueConstraint("AK_WorkAuthorizations_TenantId_ExecutionId_Id", x => new { x.TenantId, x.ExecutionId, x.Id });
                    table.UniqueConstraint("AK_WorkAuthorizations_TenantId_Id", x => new { x.TenantId, x.Id });
                    table.ForeignKey(
                        name: "FK_WorkAuthorizations_EmployeeAccounts_TenantId_ActorId",
                        columns: x => new { x.TenantId, x.ActorId },
                        principalTable: "EmployeeAccounts",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkAuthorizations_EstimateRevisions_TenantId_EstimateId_RevisionId",
                        columns: x => new { x.TenantId, x.EstimateId, x.RevisionId },
                        principalTable: "EstimateRevisions",
                        principalColumns: new[] { "TenantId", "EstimateId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WorkExecutions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkshopId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TechnicianId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AuthorizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    State = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    ChangeNumber = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkExecutions", x => x.Id);
                    table.UniqueConstraint("AK_WorkExecutions_TenantId_Id", x => new { x.TenantId, x.Id });
                    table.ForeignKey(
                        name: "FK_WorkExecutions_EmployeeAccounts_TenantId_TechnicianId",
                        columns: x => new { x.TenantId, x.TechnicianId },
                        principalTable: "EmployeeAccounts",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkExecutions_RepairOrders_TenantId_OrderId",
                        columns: x => new { x.TenantId, x.OrderId },
                        principalTable: "RepairOrders",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkExecutions_WorkAuthorizations_TenantId_Id_AuthorizationId",
                        columns: x => new { x.TenantId, x.Id, x.AuthorizationId },
                        principalTable: "WorkAuthorizations",
                        principalColumns: new[] { "TenantId", "ExecutionId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkExecutions_Workshops_TenantId_WorkshopId",
                        columns: x => new { x.TenantId, x.WorkshopId },
                        principalTable: "Workshops",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WorkEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExecutionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Sequence = table.Column<long>(type: "bigint", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Action = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    AtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WorkEvents_EmployeeAccounts_TenantId_ActorId",
                        columns: x => new { x.TenantId, x.ActorId },
                        principalTable: "EmployeeAccounts",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkEvents_WorkExecutions_TenantId_ExecutionId",
                        columns: x => new { x.TenantId, x.ExecutionId },
                        principalTable: "WorkExecutions",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WorkRecords",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExecutionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AuthorizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Text = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    AtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    OriginalId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Quantity = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkRecords", x => x.Id);
                    table.UniqueConstraint("AK_WorkRecords_TenantId_Id", x => new { x.TenantId, x.Id });
                    table.ForeignKey(
                        name: "FK_WorkRecords_EmployeeAccounts_TenantId_ActorId",
                        columns: x => new { x.TenantId, x.ActorId },
                        principalTable: "EmployeeAccounts",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkRecords_WorkAuthorizations_TenantId_ExecutionId_AuthorizationId",
                        columns: x => new { x.TenantId, x.ExecutionId, x.AuthorizationId },
                        principalTable: "WorkAuthorizations",
                        principalColumns: new[] { "TenantId", "ExecutionId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkRecords_WorkExecutions_TenantId_ExecutionId",
                        columns: x => new { x.TenantId, x.ExecutionId },
                        principalTable: "WorkExecutions",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkRecords_WorkRecords_TenantId_OriginalId",
                        columns: x => new { x.TenantId, x.OriginalId },
                        principalTable: "WorkRecords",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WorkReplays",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Key = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Fingerprint = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ExecutionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Response = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkReplays", x => new { x.TenantId, x.ActorId, x.Key });
                    table.ForeignKey(
                        name: "FK_WorkReplays_WorkExecutions_TenantId_ExecutionId",
                        columns: x => new { x.TenantId, x.ExecutionId },
                        principalTable: "WorkExecutions",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WorkTasks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExecutionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AuthorizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    EstimateLineIndex = table.Column<int>(type: "int", nullable: false),
                    PartId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Completed = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkTasks", x => x.Id);
                    table.UniqueConstraint("AK_WorkTasks_TenantId_Id", x => new { x.TenantId, x.Id });
                    table.ForeignKey(
                        name: "FK_WorkTasks_StockParts_TenantId_PartId",
                        columns: x => new { x.TenantId, x.PartId },
                        principalTable: "StockParts",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkTasks_WorkAuthorizations_TenantId_ExecutionId_AuthorizationId",
                        columns: x => new { x.TenantId, x.ExecutionId, x.AuthorizationId },
                        principalTable: "WorkAuthorizations",
                        principalColumns: new[] { "TenantId", "ExecutionId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkTasks_WorkExecutions_TenantId_ExecutionId",
                        columns: x => new { x.TenantId, x.ExecutionId },
                        principalTable: "WorkExecutions",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WorkStockEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExecutionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AuthorizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReservationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    AtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IssueId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    TaskId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkStockEntries", x => x.Id);
                    table.UniqueConstraint("AK_WorkStockEntries_TenantId_Id", x => new { x.TenantId, x.Id });
                    table.CheckConstraint("CK_WorkStock_Quantity", "[Quantity] > 0");
                    table.ForeignKey(
                        name: "FK_WorkStockEntries_StockMovements_MovementId",
                        column: x => x.MovementId,
                        principalTable: "StockMovements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkStockEntries_StockReservations_TenantId_ReservationId",
                        columns: x => new { x.TenantId, x.ReservationId },
                        principalTable: "StockReservations",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkStockEntries_WorkAuthorizations_TenantId_ExecutionId_AuthorizationId",
                        columns: x => new { x.TenantId, x.ExecutionId, x.AuthorizationId },
                        principalTable: "WorkAuthorizations",
                        principalColumns: new[] { "TenantId", "ExecutionId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkStockEntries_WorkExecutions_TenantId_ExecutionId",
                        columns: x => new { x.TenantId, x.ExecutionId },
                        principalTable: "WorkExecutions",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkStockEntries_WorkStockEntries_TenantId_IssueId",
                        columns: x => new { x.TenantId, x.IssueId },
                        principalTable: "WorkStockEntries",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkStockEntries_WorkTasks_TenantId_TaskId",
                        columns: x => new { x.TenantId, x.TaskId },
                        principalTable: "WorkTasks",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_TenantId_Id",
                table: "StockMovements",
                columns: new[] { "TenantId", "Id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WorkAssignments_TenantId_ActorId",
                table: "WorkAssignments",
                columns: new[] { "TenantId", "ActorId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkAssignments_TenantId_ExecutionId",
                table: "WorkAssignments",
                columns: new[] { "TenantId", "ExecutionId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkAssignments_TenantId_TechnicianId",
                table: "WorkAssignments",
                columns: new[] { "TenantId", "TechnicianId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkAuthorizations_TenantId_ActorId",
                table: "WorkAuthorizations",
                columns: new[] { "TenantId", "ActorId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkAuthorizations_TenantId_EstimateId_RevisionId",
                table: "WorkAuthorizations",
                columns: new[] { "TenantId", "EstimateId", "RevisionId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkEvents_TenantId_ActorId",
                table: "WorkEvents",
                columns: new[] { "TenantId", "ActorId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkEvents_TenantId_ExecutionId_Sequence",
                table: "WorkEvents",
                columns: new[] { "TenantId", "ExecutionId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WorkExecutions_TenantId_Id_AuthorizationId",
                table: "WorkExecutions",
                columns: new[] { "TenantId", "Id", "AuthorizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkExecutions_TenantId_OrderId",
                table: "WorkExecutions",
                columns: new[] { "TenantId", "OrderId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WorkExecutions_TenantId_TechnicianId",
                table: "WorkExecutions",
                columns: new[] { "TenantId", "TechnicianId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkExecutions_TenantId_WorkshopId",
                table: "WorkExecutions",
                columns: new[] { "TenantId", "WorkshopId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkRecords_TenantId_ActorId",
                table: "WorkRecords",
                columns: new[] { "TenantId", "ActorId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkRecords_TenantId_ExecutionId_AuthorizationId",
                table: "WorkRecords",
                columns: new[] { "TenantId", "ExecutionId", "AuthorizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkRecords_TenantId_OriginalId",
                table: "WorkRecords",
                columns: new[] { "TenantId", "OriginalId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkReplays_TenantId_ExecutionId",
                table: "WorkReplays",
                columns: new[] { "TenantId", "ExecutionId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkStockEntries_MovementId",
                table: "WorkStockEntries",
                column: "MovementId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkStockEntries_TenantId_ExecutionId_AuthorizationId",
                table: "WorkStockEntries",
                columns: new[] { "TenantId", "ExecutionId", "AuthorizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkStockEntries_TenantId_IssueId",
                table: "WorkStockEntries",
                columns: new[] { "TenantId", "IssueId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkStockEntries_TenantId_MovementId",
                table: "WorkStockEntries",
                columns: new[] { "TenantId", "MovementId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WorkStockEntries_TenantId_ReservationId",
                table: "WorkStockEntries",
                columns: new[] { "TenantId", "ReservationId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkStockEntries_TenantId_TaskId",
                table: "WorkStockEntries",
                columns: new[] { "TenantId", "TaskId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkTasks_TenantId_ExecutionId_AuthorizationId",
                table: "WorkTasks",
                columns: new[] { "TenantId", "ExecutionId", "AuthorizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkTasks_TenantId_PartId",
                table: "WorkTasks",
                columns: new[] { "TenantId", "PartId" });

            migrationBuilder.AddForeignKey(
                name: "FK_WorkAssignments_WorkExecutions_TenantId_ExecutionId",
                table: "WorkAssignments",
                columns: new[] { "TenantId", "ExecutionId" },
                principalTable: "WorkExecutions",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkAuthorizations_WorkExecutions_TenantId_ExecutionId",
                table: "WorkAuthorizations",
                columns: new[] { "TenantId", "ExecutionId" },
                principalTable: "WorkExecutions",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            // Legacy movement ownership is nullable; enforce the new tenant link without changing legacy rows.
            migrationBuilder.AddForeignKey(
                name: "FK_WorkStockEntries_StockMovements_TenantId_MovementId",
                table: "WorkStockEntries",
                columns: new[] { "TenantId", "MovementId" },
                principalTable: "StockMovements",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_WorkAuthorizations_WorkExecutions_TenantId_ExecutionId",
                table: "WorkAuthorizations");

            migrationBuilder.DropTable(
                name: "WorkAssignments");

            migrationBuilder.DropTable(
                name: "WorkEvents");

            migrationBuilder.DropTable(
                name: "WorkRecords");

            migrationBuilder.DropTable(
                name: "WorkReplays");

            migrationBuilder.DropTable(
                name: "WorkStockEntries");

            migrationBuilder.DropTable(
                name: "WorkTasks");

            migrationBuilder.DropTable(
                name: "WorkExecutions");

            migrationBuilder.DropTable(
                name: "WorkAuthorizations");

            migrationBuilder.DropIndex(
                name: "IX_StockMovements_TenantId_Id",
                table: "StockMovements");
        }
    }
}
