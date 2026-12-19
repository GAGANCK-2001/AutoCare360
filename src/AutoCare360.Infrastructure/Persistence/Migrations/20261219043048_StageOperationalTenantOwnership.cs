using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutoCare360.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StageOperationalTenantOwnership : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {


            migrationBuilder.AddColumn<Guid>(
                name: "TenantId",
                table: "Vehicles",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "TenantId",
                table: "Customers",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NormalizedRegistration",
                table: "Vehicles",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true,
                computedColumnSql: "LTRIM(RTRIM([RegistrationNumber])) COLLATE Latin1_General_100_CI_AS",
                stored: true);

            migrationBuilder.AddColumn<string>(
                name: "NormalizedEmail",
                table: "Customers",
                type: "nvarchar(320)",
                maxLength: 320,
                nullable: true,
                computedColumnSql: "LTRIM(RTRIM([Email])) COLLATE Latin1_General_100_CI_AS",
                stored: true);

            migrationBuilder.CreateIndex(
                name: "IX_Vehicles_LegacyRegistration",
                table: "Vehicles",
                column: "RegistrationNumber",
                unique: true,
                filter: "[TenantId] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Vehicles_Tenant_NormalizedRegistration",
                table: "Vehicles",
                columns: new[] { "TenantId", "NormalizedRegistration" },
                unique: true,
                filter: "[TenantId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Vehicles_TenantId_CustomerId",
                table: "Vehicles",
                columns: new[] { "TenantId", "CustomerId" });

            migrationBuilder.CreateIndex(
                name: "IX_Customers_LegacyEmail",
                table: "Customers",
                column: "Email",
                unique: true,
                filter: "[TenantId] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Customers_Tenant_NormalizedEmail",
                table: "Customers",
                columns: new[] { "TenantId", "NormalizedEmail" },
                unique: true,
                filter: "[TenantId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Customers_TenantId_Id",
                table: "Customers",
                columns: new[] { "TenantId", "Id" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Customers_Tenants_TenantId",
                table: "Customers",
                column: "TenantId",
                principalTable: "Tenants",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Vehicles_Tenants_TenantId",
                table: "Vehicles",
                column: "TenantId",
                principalTable: "Tenants",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql("""
                ALTER TABLE [Vehicles] WITH CHECK ADD CONSTRAINT [FK_Vehicles_Customers_TenantId_CustomerId]
                    FOREIGN KEY ([TenantId], [CustomerId]) REFERENCES [Customers] ([TenantId], [Id]);
                """);

            migrationBuilder.DropIndex(
                name: "IX_Vehicles_RegistrationNumber",
                table: "Vehicles");

            migrationBuilder.DropIndex(
                name: "IX_Customers_Email",
                table: "Customers");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT [Email] FROM [Customers] GROUP BY [Email] HAVING COUNT(*) > 1)
                    OR EXISTS (SELECT [RegistrationNumber] FROM [Vehicles] GROUP BY [RegistrationNumber] HAVING COUNT(*) > 1)
                    THROW 51000, 'Global uniqueness cannot be restored. Use an approved forward repair.', 1;

                CREATE UNIQUE INDEX [IX_Customers_Email] ON [Customers] ([Email]);
                CREATE UNIQUE INDEX [IX_Vehicles_RegistrationNumber] ON [Vehicles] ([RegistrationNumber]);
                ALTER TABLE [Vehicles] DROP CONSTRAINT [FK_Vehicles_Customers_TenantId_CustomerId];
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_Customers_Tenants_TenantId",
                table: "Customers");

            migrationBuilder.DropForeignKey(
                name: "FK_Vehicles_Tenants_TenantId",
                table: "Vehicles");

            migrationBuilder.DropIndex(
                name: "IX_Vehicles_LegacyRegistration",
                table: "Vehicles");

            migrationBuilder.DropIndex(
                name: "IX_Vehicles_Tenant_NormalizedRegistration",
                table: "Vehicles");

            migrationBuilder.DropIndex(
                name: "IX_Vehicles_TenantId_CustomerId",
                table: "Vehicles");

            migrationBuilder.DropIndex(
                name: "IX_Customers_LegacyEmail",
                table: "Customers");

            migrationBuilder.DropIndex(
                name: "IX_Customers_Tenant_NormalizedEmail",
                table: "Customers");

            migrationBuilder.DropIndex(
                name: "IX_Customers_TenantId_Id",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "NormalizedRegistration",
                table: "Vehicles");

            migrationBuilder.DropColumn(
                name: "NormalizedEmail",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "TenantId",
                table: "Vehicles");

            migrationBuilder.DropColumn(
                name: "TenantId",
                table: "Customers");

        }
    }
}
