-- Pension beneficiaries batch 2 audit field alignment
-- Scope: GuardianEntitledPerson and FinancialEntitlement only.
-- This script is NOT applied by the application. Run manually with explicit authorization.
-- EF Core Migrations are not used for this change.

SET NOCOUNT ON;

-- GuardianEntitledPersons
IF OBJECT_ID('dbo.GuardianEntitledPersons', 'U') IS NOT NULL AND COL_LENGTH('dbo.GuardianEntitledPersons', 'CreatedByUserID') IS NULL
BEGIN
    ALTER TABLE dbo.GuardianEntitledPersons ADD CreatedByUserID INT NULL;
END
GO

IF OBJECT_ID('dbo.GuardianEntitledPersons', 'U') IS NOT NULL AND COL_LENGTH('dbo.GuardianEntitledPersons', 'UpdatedByUserID') IS NULL
BEGIN
    ALTER TABLE dbo.GuardianEntitledPersons ADD UpdatedByUserID INT NULL;
END
GO

IF OBJECT_ID('dbo.GuardianEntitledPersons', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_GuardianEntitledPersons_CreatedByUser')
BEGIN
    ALTER TABLE dbo.GuardianEntitledPersons WITH CHECK
    ADD CONSTRAINT FK_GuardianEntitledPersons_CreatedByUser
    FOREIGN KEY (CreatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

IF OBJECT_ID('dbo.GuardianEntitledPersons', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_GuardianEntitledPersons_UpdatedByUser')
BEGIN
    ALTER TABLE dbo.GuardianEntitledPersons WITH CHECK
    ADD CONSTRAINT FK_GuardianEntitledPersons_UpdatedByUser
    FOREIGN KEY (UpdatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

-- FinancialEntitlements
IF OBJECT_ID('dbo.FinancialEntitlements', 'U') IS NOT NULL AND COL_LENGTH('dbo.FinancialEntitlements', 'CreatedByUserID') IS NULL
BEGIN
    ALTER TABLE dbo.FinancialEntitlements ADD CreatedByUserID INT NULL;
END
GO

IF OBJECT_ID('dbo.FinancialEntitlements', 'U') IS NOT NULL AND COL_LENGTH('dbo.FinancialEntitlements', 'UpdatedByUserID') IS NULL
BEGIN
    ALTER TABLE dbo.FinancialEntitlements ADD UpdatedByUserID INT NULL;
END
GO

IF OBJECT_ID('dbo.FinancialEntitlements', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_FinancialEntitlements_CreatedByUser')
BEGIN
    ALTER TABLE dbo.FinancialEntitlements WITH CHECK
    ADD CONSTRAINT FK_FinancialEntitlements_CreatedByUser
    FOREIGN KEY (CreatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

IF OBJECT_ID('dbo.FinancialEntitlements', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_FinancialEntitlements_UpdatedByUser')
BEGIN
    ALTER TABLE dbo.FinancialEntitlements WITH CHECK
    ADD CONSTRAINT FK_FinancialEntitlements_UpdatedByUser
    FOREIGN KEY (UpdatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

-- Notes:
-- 1. New audit columns remain NULL for existing rows.
-- 2. No default/System user is backfilled.
-- 3. The central AuditFieldPopulationInterceptor populates them on future create/update.