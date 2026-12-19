using Microsoft.EntityFrameworkCore;

namespace CashierPos.Infrastructure.Persistence;

/// <summary>
/// EnsureCreated builds a new database but never changes an existing one. Until the project switches to EF migrations,
/// columns and tables added after the first release are created here with idempotent SQL (safe to run on every start).
/// </summary>
internal static class SchemaUpgrade
{
    public static Task ApplyAsync(PosDbContext db) => db.Database.ExecuteSqlRawAsync("""
        IF COL_LENGTH(N'StoreSettings', N'EInvoicing') IS NULL
            ALTER TABLE [StoreSettings] ADD [EInvoicing] nvarchar(max) NULL;

        IF OBJECT_ID(N'[EInvoiceDocuments]', N'U') IS NULL
        BEGIN
            CREATE TABLE [EInvoiceDocuments] (
                [InvoiceId] uniqueidentifier NOT NULL CONSTRAINT [PK_EInvoiceDocuments] PRIMARY KEY,
                [InvoiceNumber] nvarchar(64) NOT NULL,
                [TerminalCode] nvarchar(16) NOT NULL,
                [Uuid] uniqueidentifier NOT NULL,
                [Counter] bigint NOT NULL,
                [PreviousHash] nvarchar(128) NOT NULL,
                [Hash] nvarchar(128) NOT NULL,
                [Qr] nvarchar(max) NOT NULL,
                [Xml] nvarchar(max) NOT NULL,
                [Signed] bit NOT NULL,
                [Kind] int NOT NULL,
                [Status] int NOT NULL,
                [Messages] nvarchar(max) NULL,
                [CreatedAt] datetimeoffset NOT NULL,
                [SubmittedAt] datetimeoffset NULL);
            CREATE UNIQUE INDEX [IX_EInvoiceDocuments_TerminalCode_Counter] ON [EInvoiceDocuments] ([TerminalCode], [Counter]);
            CREATE INDEX [IX_EInvoiceDocuments_Status] ON [EInvoiceDocuments] ([Status]);
        END

        IF COL_LENGTH(N'AuditLogs', N'IpAddress') IS NULL
            ALTER TABLE [AuditLogs] ADD [IpAddress] nvarchar(64) NULL;
        IF COL_LENGTH(N'AuditLogs', N'UserAgent') IS NULL
            ALTER TABLE [AuditLogs] ADD [UserAgent] nvarchar(200) NULL;
        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AuditLogs_Action' AND object_id = OBJECT_ID(N'[AuditLogs]'))
            CREATE INDEX [IX_AuditLogs_Action] ON [AuditLogs] ([Action]);
        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AuditLogs_UserId' AND object_id = OBJECT_ID(N'[AuditLogs]'))
            CREATE INDEX [IX_AuditLogs_UserId] ON [AuditLogs] ([UserId]);

        IF COL_LENGTH(N'AuditLogs', N'PreviousHash') IS NULL
            ALTER TABLE [AuditLogs] ADD [PreviousHash] nvarchar(64) NOT NULL DEFAULT '';
        IF COL_LENGTH(N'AuditLogs', N'Hash') IS NULL
            ALTER TABLE [AuditLogs] ADD [Hash] nvarchar(64) NOT NULL DEFAULT '';

        -- Prevent UPDATE and DELETE on audit log rows (append-only).
        IF NOT EXISTS (SELECT 1 FROM sys.triggers WHERE name = N'TR_AuditLogs_NoModify')
        BEGIN
            EXEC(N'
                CREATE TRIGGER [TR_AuditLogs_NoModify] ON [AuditLogs]
                INSTEAD OF UPDATE, DELETE
                AS
                BEGIN
                    RAISERROR(''Audit log rows cannot be modified or deleted.'', 16, 1);
                    ROLLBACK TRANSACTION;
                END');
        END
        """);
}
