using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutoCare360.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MaintainEmployeeGarageActors : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Keep the employee table exclusively locked until the trigger is
            // installed and this migration commits: no employee can be inserted
            // between reconciliation and protection of future inserts.
            migrationBuilder.Sql(@"
DECLARE @employeeCount bigint;
SELECT @employeeCount = COUNT_BIG(*) FROM [dbo].[EmployeeAccounts] WITH (TABLOCKX, HOLDLOCK);
IF EXISTS (
    SELECT 1 FROM [dbo].[EmployeeAccounts] AS e
    JOIN [dbo].[GarageActors] AS a ON a.[TenantId] = e.[TenantId] AND a.[Id] = e.[Id]
    WHERE a.[Kind] <> 1 OR a.[EmployeeId] IS NULL OR a.[EmployeeId] <> e.[Id] OR a.[PlatformAssignmentId] IS NOT NULL
)
    THROW 51022, 'Employee actor reconciliation conflict.', 1;
INSERT INTO [dbo].[GarageActors] ([TenantId], [Id], [Kind], [EmployeeId], [PlatformAssignmentId])
SELECT e.[TenantId], e.[Id], 1, e.[Id], NULL
FROM [dbo].[EmployeeAccounts] AS e
WHERE NOT EXISTS (SELECT 1 FROM [dbo].[GarageActors] AS a WHERE a.[TenantId] = e.[TenantId] AND a.[Id] = e.[Id]);
EXEC(N'CREATE TRIGGER [dbo].[TR_EmployeeAccounts_CreateGarageActor] ON [dbo].[EmployeeAccounts]
AFTER INSERT AS
BEGIN
    SET NOCOUNT ON;
    INSERT INTO [dbo].[GarageActors] ([TenantId], [Id], [Kind], [EmployeeId], [PlatformAssignmentId])
    SELECT [TenantId], [Id], 1, [Id], NULL FROM inserted;
END');");
        }
        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new System.NotSupportedException("Employee actor attribution and history cannot be removed automatically.");
        }
    }
}
