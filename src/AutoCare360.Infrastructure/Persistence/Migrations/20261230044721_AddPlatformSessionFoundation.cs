using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutoCare360.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPlatformSessionFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "SessionId",
                table: "PlatformAccessAuditEvents",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PlatformSessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Issuer = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SubjectId = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RevokedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlatformSessions", x => x.Id);
                    table.CheckConstraint("CK_PlatformSessions_Lifetime", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [ExpiresAt] > [CreatedAt] AND ([RevokedAt] IS NULL OR [RevokedAt] >= [CreatedAt])");
                });

            migrationBuilder.CreateIndex(
                name: "IX_PlatformAccessAuditEvents_SessionId",
                table: "PlatformAccessAuditEvents",
                column: "SessionId");

            migrationBuilder.CreateIndex(
                name: "IX_PlatformSessions_ExpiresAt",
                table: "PlatformSessions",
                column: "ExpiresAt");

            migrationBuilder.AddForeignKey(
                name: "FK_PlatformAccessAuditEvents_PlatformSessions_SessionId",
                table: "PlatformAccessAuditEvents",
                column: "SessionId",
                principalTable: "PlatformSessions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Platform session and audit history cannot be removed by an automatic rollback.");
        }
    }
}
