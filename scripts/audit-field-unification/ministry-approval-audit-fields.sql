-- MinistryApprovalBatch / MinistryApprovalItem audit field alignment
-- Scope: MinistryApprovalBatch and MinistryApprovalItem only.
-- This script is NOT applied by the application. Run manually with explicit authorization.
-- EF Core Migrations are not used for this change.

SET NOCOUNT ON;

-- MinistryApprovalBatches
IF OBJECT_ID('dbo.MinistryApprovalBatches', 'U') IS NOT NULL AND COL_LENGTH('dbo.MinistryApprovalBatches', 'CreatedByUserID') IS NULL
BEGIN
    ALTER TABLE dbo.MinistryApprovalBatches ADD CreatedByUserID INT NULL;
END
GO

IF OBJECT_ID('dbo.MinistryApprovalBatches', 'U') IS NOT NULL AND COL_LENGTH('dbo.MinistryApprovalBatches', 'UpdatedByUserID') IS NULL
BEGIN
    ALTER TABLE dbo.MinistryApprovalBatches ADD UpdatedByUserID INT NULL;
END
GO

IF OBJECT_ID('dbo.MinistryApprovalBatches', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_MinistryApprovalBatches_CreatedByUser')
BEGIN
    ALTER TABLE dbo.MinistryApprovalBatches WITH CHECK
    ADD CONSTRAINT FK_MinistryApprovalBatches_CreatedByUser
    FOREIGN KEY (CreatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

IF OBJECT_ID('dbo.MinistryApprovalBatches', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_MinistryApprovalBatches_UpdatedByUser')
BEGIN
    ALTER TABLE dbo.MinistryApprovalBatches WITH CHECK
    ADD CONSTRAINT FK_MinistryApprovalBatches_UpdatedByUser
    FOREIGN KEY (UpdatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

-- MinistryApprovalItems
IF OBJECT_ID('dbo.MinistryApprovalItems', 'U') IS NOT NULL AND COL_LENGTH('dbo.MinistryApprovalItems', 'UpdatedAt') IS NULL
BEGIN
    ALTER TABLE dbo.MinistryApprovalItems ADD UpdatedAt DATETIME2 NULL;
END
GO

IF OBJECT_ID('dbo.MinistryApprovalItems', 'U') IS NOT NULL AND COL_LENGTH('dbo.MinistryApprovalItems', 'CreatedByUserID') IS NULL
BEGIN
    ALTER TABLE dbo.MinistryApprovalItems ADD CreatedByUserID INT NULL;
END
GO

IF OBJECT_ID('dbo.MinistryApprovalItems', 'U') IS NOT NULL AND COL_LENGTH('dbo.MinistryApprovalItems', 'UpdatedByUserID') IS NULL
BEGIN
    ALTER TABLE dbo.MinistryApprovalItems ADD UpdatedByUserID INT NULL;
END
GO

IF OBJECT_ID('dbo.MinistryApprovalItems', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_MinistryApprovalItems_CreatedByUser')
BEGIN
    ALTER TABLE dbo.MinistryApprovalItems WITH CHECK
    ADD CONSTRAINT FK_MinistryApprovalItems_CreatedByUser
    FOREIGN KEY (CreatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

IF OBJECT_ID('dbo.MinistryApprovalItems', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_MinistryApprovalItems_UpdatedByUser')
BEGIN
    ALTER TABLE dbo.MinistryApprovalItems WITH CHECK
    ADD CONSTRAINT FK_MinistryApprovalItems_UpdatedByUser
    FOREIGN KEY (UpdatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

-- Notes:
-- 1. ImportedByUserID and ProcessedByUserID remain business identity fields.
-- 2. New audit columns remain NULL for existing rows.
-- 3. No default/System user is backfilled.
-- 4. The central AuditFieldPopulationInterceptor populates audit fields on future create/update.