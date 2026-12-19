using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutoCare360.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddClaimsManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_Estimates_TenantId_RepairOrderId_Id",
                table: "Estimates",
                columns: new[] { "TenantId", "RepairOrderId", "Id" });

            migrationBuilder.CreateTable(
                name: "ClaimCounters",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    NextNumber = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClaimCounters", x => x.TenantId);
                    table.ForeignKey(
                        name: "FK_ClaimCounters_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ClaimReplays",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Key = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Fingerprint = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Response = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClaimReplays", x => new { x.TenantId, x.ActorId, x.Key });
                    table.ForeignKey(
                        name: "FK_ClaimReplays_EmployeeAccounts_TenantId_ActorId",
                        columns: x => new { x.TenantId, x.ActorId },
                        principalTable: "EmployeeAccounts",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "InsuranceClaims",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RepairOrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Number = table.Column<long>(type: "bigint", nullable: false),
                    Summary = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    IncidentDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Insurer = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    CurrentSequence = table.Column<int>(type: "int", nullable: false),
                    EstimateId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RevisionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubmittedById = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReviewedById = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InsuranceClaims", x => x.Id);
                    table.UniqueConstraint("AK_InsuranceClaims_TenantId_Id", x => new { x.TenantId, x.Id });
                    table.UniqueConstraint("AK_InsuranceClaims_TenantId_Id_RepairOrderId", x => new { x.TenantId, x.Id, x.RepairOrderId });
                    table.ForeignKey(
                        name: "FK_InsuranceClaims_EmployeeAccounts_TenantId_ReviewedById",
                        columns: x => new { x.TenantId, x.ReviewedById },
                        principalTable: "EmployeeAccounts",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InsuranceClaims_EmployeeAccounts_TenantId_SubmittedById",
                        columns: x => new { x.TenantId, x.SubmittedById },
                        principalTable: "EmployeeAccounts",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InsuranceClaims_EstimateRevisions_TenantId_EstimateId_RevisionId",
                        columns: x => new { x.TenantId, x.EstimateId, x.RevisionId },
                        principalTable: "EstimateRevisions",
                        principalColumns: new[] { "TenantId", "EstimateId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InsuranceClaims_Estimates_TenantId_RepairOrderId_EstimateId",
                        columns: x => new { x.TenantId, x.RepairOrderId, x.EstimateId },
                        principalTable: "Estimates",
                        principalColumns: new[] { "TenantId", "RepairOrderId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InsuranceClaims_RepairOrders_TenantId_RepairOrderId",
                        columns: x => new { x.TenantId, x.RepairOrderId },
                        principalTable: "RepairOrders",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ClaimEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClaimId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Sequence = table.Column<int>(type: "int", nullable: false),
                    Action = table.Column<string>(type: "nvarchar(24)", maxLength: 24, nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClaimEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClaimEvents_EmployeeAccounts_TenantId_ActorId",
                        columns: x => new { x.TenantId, x.ActorId },
                        principalTable: "EmployeeAccounts",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClaimEvents_InsuranceClaims_TenantId_ClaimId",
                        columns: x => new { x.TenantId, x.ClaimId },
                        principalTable: "InsuranceClaims",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ClaimSubmissions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClaimId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RepairOrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EstimateId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RevisionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Sequence = table.Column<int>(type: "int", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    Recipient = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Scope = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    Method = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    VerifiedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    EvidenceReference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    SubmittedById = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubmittedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClaimSubmissions", x => x.Id);
                    table.UniqueConstraint("AK_ClaimSubmissions_TenantId_Id", x => new { x.TenantId, x.Id });
                    table.ForeignKey(
                        name: "FK_ClaimSubmissions_EmployeeAccounts_TenantId_SubmittedById",
                        columns: x => new { x.TenantId, x.SubmittedById },
                        principalTable: "EmployeeAccounts",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClaimSubmissions_EstimateRevisions_TenantId_EstimateId_RevisionId",
                        columns: x => new { x.TenantId, x.EstimateId, x.RevisionId },
                        principalTable: "EstimateRevisions",
                        principalColumns: new[] { "TenantId", "EstimateId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClaimSubmissions_Estimates_TenantId_RepairOrderId_EstimateId",
                        columns: x => new { x.TenantId, x.RepairOrderId, x.EstimateId },
                        principalTable: "Estimates",
                        principalColumns: new[] { "TenantId", "RepairOrderId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClaimSubmissions_InsuranceClaims_TenantId_ClaimId_RepairOrderId",
                        columns: x => new { x.TenantId, x.ClaimId, x.RepairOrderId },
                        principalTable: "InsuranceClaims",
                        principalColumns: new[] { "TenantId", "Id", "RepairOrderId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ClaimDecisions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubmissionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Outcome = table.Column<int>(type: "int", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    EvidenceReference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DecidedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClaimDecisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClaimDecisions_ClaimSubmissions_TenantId_SubmissionId",
                        columns: x => new { x.TenantId, x.SubmissionId },
                        principalTable: "ClaimSubmissions",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClaimDecisions_EmployeeAccounts_TenantId_ActorId",
                        columns: x => new { x.TenantId, x.ActorId },
                        principalTable: "EmployeeAccounts",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ClaimDecisions_TenantId_ActorId",
                table: "ClaimDecisions",
                columns: new[] { "TenantId", "ActorId" });

            migrationBuilder.CreateIndex(
                name: "IX_ClaimDecisions_TenantId_SubmissionId",
                table: "ClaimDecisions",
                columns: new[] { "TenantId", "SubmissionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClaimEvents_TenantId_ActorId",
                table: "ClaimEvents",
                columns: new[] { "TenantId", "ActorId" });

            migrationBuilder.CreateIndex(
                name: "IX_ClaimEvents_TenantId_ClaimId_Sequence",
                table: "ClaimEvents",
                columns: new[] { "TenantId", "ClaimId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClaimReplays_ExpiresAtUtc",
                table: "ClaimReplays",
                column: "ExpiresAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_ClaimSubmissions_TenantId_ClaimId_RepairOrderId",
                table: "ClaimSubmissions",
                columns: new[] { "TenantId", "ClaimId", "RepairOrderId" });

            migrationBuilder.CreateIndex(
                name: "IX_ClaimSubmissions_TenantId_ClaimId_Sequence",
                table: "ClaimSubmissions",
                columns: new[] { "TenantId", "ClaimId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClaimSubmissions_TenantId_EstimateId_RevisionId",
                table: "ClaimSubmissions",
                columns: new[] { "TenantId", "EstimateId", "RevisionId" });

            migrationBuilder.CreateIndex(
                name: "IX_ClaimSubmissions_TenantId_RepairOrderId_EstimateId",
                table: "ClaimSubmissions",
                columns: new[] { "TenantId", "RepairOrderId", "EstimateId" });

            migrationBuilder.CreateIndex(
                name: "IX_ClaimSubmissions_TenantId_SubmittedById",
                table: "ClaimSubmissions",
                columns: new[] { "TenantId", "SubmittedById" });

            migrationBuilder.CreateIndex(
                name: "IX_InsuranceClaims_TenantId_EstimateId_RevisionId",
                table: "InsuranceClaims",
                columns: new[] { "TenantId", "EstimateId", "RevisionId" });

            migrationBuilder.CreateIndex(
                name: "IX_InsuranceClaims_TenantId_Number",
                table: "InsuranceClaims",
                columns: new[] { "TenantId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InsuranceClaims_TenantId_RepairOrderId",
                table: "InsuranceClaims",
                columns: new[] { "TenantId", "RepairOrderId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InsuranceClaims_TenantId_RepairOrderId_EstimateId",
                table: "InsuranceClaims",
                columns: new[] { "TenantId", "RepairOrderId", "EstimateId" });

            migrationBuilder.CreateIndex(
                name: "IX_InsuranceClaims_TenantId_ReviewedById",
                table: "InsuranceClaims",
                columns: new[] { "TenantId", "ReviewedById" });

            migrationBuilder.CreateIndex(
                name: "IX_InsuranceClaims_TenantId_SubmittedById",
                table: "InsuranceClaims",
                columns: new[] { "TenantId", "SubmittedById" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ClaimCounters");

            migrationBuilder.DropTable(
                name: "ClaimDecisions");

            migrationBuilder.DropTable(
                name: "ClaimEvents");

            migrationBuilder.DropTable(
                name: "ClaimReplays");

            migrationBuilder.DropTable(
                name: "ClaimSubmissions");

            migrationBuilder.DropTable(
                name: "InsuranceClaims");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Estimates_TenantId_RepairOrderId_Id",
                table: "Estimates");
        }
    }
}
