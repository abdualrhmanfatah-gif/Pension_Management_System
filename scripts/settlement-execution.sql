/*
   Settlement execution evidence rollout.
   This script only adds nullable evidence columns and integrity constraints.
   It does not classify or backfill existing settlement rows as executed.
*/
SET XACT_ABORT ON;

BEGIN TRY
    BEGIN TRANSACTION;

    IF OBJECT_ID(N'dbo.SettlementItems', N'U') IS NULL
        THROW 51000, 'SettlementItems table is required.', 1;

    IF COL_LENGTH(N'dbo.SettlementItems', N'ExecutedAt') IS NULL
        ALTER TABLE dbo.SettlementItems ADD ExecutedAt datetime2 NULL;

    IF COL_LENGTH(N'dbo.SettlementItems', N'ExecutedByUserID') IS NULL
        ALTER TABLE dbo.SettlementItems ADD ExecutedByUserID int NULL;

    IF OBJECT_ID(N'dbo.FK_SettlementItems_Users_ExecutedByUserID', N'F') IS NULL
        EXEC(N'ALTER TABLE dbo.SettlementItems WITH CHECK ADD CONSTRAINT FK_SettlementItems_Users_ExecutedByUserID FOREIGN KEY (ExecutedByUserID) REFERENCES dbo.Users(UserID) ON DELETE NO ACTION;');

    IF OBJECT_ID(N'dbo.CK_SettlementItems_Execution', N'C') IS NULL
        EXEC(N'ALTER TABLE dbo.SettlementItems WITH CHECK ADD CONSTRAINT CK_SettlementItems_Execution CHECK ((ExecutedAt IS NULL AND ExecutedByUserID IS NULL) OR (ExecutedAt IS NOT NULL AND ExecutedByUserID IS NOT NULL AND RetireeID IS NOT NULL));');

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
