-- SettlementDecision / SettlementsBatch audit field alignment
-- Scope: SettlementDecision and SettlementsBatch only.
-- This script is NOT applied by the application. Run manually with explicit authorization.
-- EF Core Migrations are not used for this change.

-- Pre-check: existing rows must already have a real CreatedByUserID.
-- If either query returns rows, resolve the data issue before running this script.
/*
SELECT COUNT(*) AS SettlementDecisionsMissingCreator
FROM SettlementDecisions
WHERE CreatedByUserID IS NULL;

SELECT COUNT(*) AS SettlementsBatchesMissingCreator
FROM SettlementsBatches
WHERE CreatedByUserID IS NULL;
*/

SET NOCOUNT ON;

-- SettlementDecisions
IF OBJECT_ID('dbo.SettlementDecisions', 'U') IS NOT NULL AND COL_LENGTH('dbo.SettlementDecisions', 'UpdatedByUserID') IS NULL
BEGIN
    ALTER TABLE dbo.SettlementDecisions ADD UpdatedByUserID INT NULL;
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.foreign_keys
    WHERE name = 'FK_SettlementDecisions_UpdatedByUser'
)
BEGIN
    ALTER TABLE dbo.SettlementDecisions WITH CHECK
    ADD CONSTRAINT FK_SettlementDecisions_UpdatedByUser
    FOREIGN KEY (UpdatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

-- SettlementsBatches
IF OBJECT_ID('dbo.SettlementsBatches', 'U') IS NOT NULL AND COL_LENGTH('dbo.SettlementsBatches', 'UpdatedByUserID') IS NULL
BEGIN
    ALTER TABLE dbo.SettlementsBatches ADD UpdatedByUserID INT NULL;
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.foreign_keys
    WHERE name = 'FK_SettlementsBatches_UpdatedByUser'
)
BEGIN
    ALTER TABLE dbo.SettlementsBatches WITH CHECK
    ADD CONSTRAINT FK_SettlementsBatches_UpdatedByUser
    FOREIGN KEY (UpdatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

-- Notes:
-- 1. CreatedByUserID remains NOT NULL in the database.
-- 2. UpdatedByUserID remains NULL for existing rows.
-- 3. No default/System user is backfilled.
-- 4. The central AuditFieldPopulationInterceptor populates UpdatedByUserID on the next modification.