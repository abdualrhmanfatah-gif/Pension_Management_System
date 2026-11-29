-- Pension files/entitlements batch 3 audit field alignment
-- Scope: FileNote and PensionSuspension only.
-- This script is NOT applied by the application. Run manually with explicit authorization.
-- EF Core Migrations are not used for this change.

SET NOCOUNT ON;

-- FileNotes: CreatedByUserID already exists as NOT NULL.
-- Add the missing UpdatedByUserID column.
IF OBJECT_ID('dbo.FileNotes', 'U') IS NOT NULL AND COL_LENGTH('dbo.FileNotes', 'UpdatedByUserID') IS NULL
BEGIN
    ALTER TABLE dbo.FileNotes ADD UpdatedByUserID INT NULL;
END
GO

IF OBJECT_ID('dbo.FileNotes', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_FileNotes_UpdatedByUser')
BEGIN
    ALTER TABLE dbo.FileNotes WITH CHECK
    ADD CONSTRAINT FK_FileNotes_UpdatedByUser
    FOREIGN KEY (UpdatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

-- PensionSuspensions: defensive checks only; columns are expected to exist.
IF OBJECT_ID('dbo.PensionSuspensions', 'U') IS NOT NULL AND COL_LENGTH('dbo.PensionSuspensions', 'CreatedByUserID') IS NULL
BEGIN
    ALTER TABLE dbo.PensionSuspensions ADD CreatedByUserID INT NULL;
END
GO

IF OBJECT_ID('dbo.PensionSuspensions', 'U') IS NOT NULL AND COL_LENGTH('dbo.PensionSuspensions', 'UpdatedByUserID') IS NULL
BEGIN
    ALTER TABLE dbo.PensionSuspensions ADD UpdatedByUserID INT NULL;
END
GO

IF OBJECT_ID('dbo.PensionSuspensions', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_PensionSuspensions_CreatedByUser')
BEGIN
    ALTER TABLE dbo.PensionSuspensions WITH CHECK
    ADD CONSTRAINT FK_PensionSuspensions_CreatedByUser
    FOREIGN KEY (CreatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

IF OBJECT_ID('dbo.PensionSuspensions', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_PensionSuspensions_UpdatedByUser')
BEGIN
    ALTER TABLE dbo.PensionSuspensions WITH CHECK
    ADD CONSTRAINT FK_PensionSuspensions_UpdatedByUser
    FOREIGN KEY (UpdatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

-- Notes:
-- 1. CreatedByUserID remains NOT NULL in the database for both tables.
-- 2. UpdatedByUserID remains NULL for existing rows.
-- 3. No default/System user is backfilled.
-- 4. ExpiredPledgeProcessor remains untouched and still has a pre-existing
--    identity-context issue for PensionSuspension creation.