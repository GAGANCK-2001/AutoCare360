BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261011160852_AddTblUser'
)
BEGIN
    CREATE TABLE [tblUser] (
        [Id] uniqueidentifier NOT NULL,
        [UserLogin] nvarchar(100) NOT NULL,
        [PasswordHash] nvarchar(512) NOT NULL,
        [TenantId] nvarchar(64) NOT NULL,
        [DisplayName] nvarchar(150) NOT NULL,
        [Role] nvarchar(50) NOT NULL,
        [IsActive] bit NOT NULL,
        [CreatedAtUtc] datetime2 NOT NULL,
        [UpdatedAtUtc] datetime2 NULL,
        CONSTRAINT [PK_tblUser] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261011160852_AddTblUser'
)
BEGIN
    CREATE UNIQUE INDEX [IX_tblUser_TenantId_UserLogin] ON [tblUser] ([TenantId], [UserLogin]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261011160852_AddTblUser'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261011160852_AddTblUser', N'8.0.11');
END;
GO

COMMIT;
GO

