-- Payments domain audit field alignment
-- Scope: SalaryPaymentBatch and SalaryPaymentItem only.
-- SalaryRecipient and PaymentBook already contain the seven audit fields.
-- This script is NOT applied by the application. Run manually with explicit authorization.
-- EF Core Migrations are not used for this change.

SET NOCOUNT ON;

-- SalaryPaymentBatches
IF OBJECT_ID('dbo.SalaryPaymentBatches', 'U') IS NOT NULL AND COL_LENGTH('dbo.SalaryPaymentBatches', 'UpdatedAt') IS NULL
BEGIN
    ALTER TABLE dbo.SalaryPaymentBatches ADD UpdatedAt DATETIME2 NULL;
END
GO

IF OBJECT_ID('dbo.SalaryPaymentBatches', 'U') IS NOT NULL AND COL_LENGTH('dbo.SalaryPaymentBatches', 'CreatedByUserID') IS NULL
BEGIN
    ALTER TABLE dbo.SalaryPaymentBatches ADD CreatedByUserID INT NULL;
END
GO

IF OBJECT_ID('dbo.SalaryPaymentBatches', 'U') IS NOT NULL AND COL_LENGTH('dbo.SalaryPaymentBatches', 'UpdatedByUserID') IS NULL
BEGIN
    ALTER TABLE dbo.SalaryPaymentBatches ADD UpdatedByUserID INT NULL;
END
GO

IF OBJECT_ID('dbo.SalaryPaymentBatches', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_SalaryPaymentBatches_CreatedByUser')
BEGIN
    ALTER TABLE dbo.SalaryPaymentBatches WITH CHECK
    ADD CONSTRAINT FK_SalaryPaymentBatches_CreatedByUser
    FOREIGN KEY (CreatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

IF OBJECT_ID('dbo.SalaryPaymentBatches', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_SalaryPaymentBatches_UpdatedByUser')
BEGIN
    ALTER TABLE dbo.SalaryPaymentBatches WITH CHECK
    ADD CONSTRAINT FK_SalaryPaymentBatches_UpdatedByUser
    FOREIGN KEY (UpdatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

-- SalaryPaymentItems
IF OBJECT_ID('dbo.SalaryPaymentItems', 'U') IS NOT NULL AND COL_LENGTH('dbo.SalaryPaymentItems', 'UpdatedAt') IS NULL
BEGIN
    ALTER TABLE dbo.SalaryPaymentItems ADD UpdatedAt DATETIME2 NULL;
END
GO

IF OBJECT_ID('dbo.SalaryPaymentItems', 'U') IS NOT NULL AND COL_LENGTH('dbo.SalaryPaymentItems', 'UpdatedByUserID') IS NULL
BEGIN
    ALTER TABLE dbo.SalaryPaymentItems ADD UpdatedByUserID INT NULL;
END
GO

IF OBJECT_ID('dbo.SalaryPaymentItems', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_SalaryPaymentItems_UpdatedByUser')
BEGIN
    ALTER TABLE dbo.SalaryPaymentItems WITH CHECK
    ADD CONSTRAINT FK_SalaryPaymentItems_UpdatedByUser
    FOREIGN KEY (UpdatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

-- Notes:
-- 1. CreatedByUserID remains NOT NULL for SalaryPaymentItems.
-- 2. New audit columns remain NULL for existing rows.
-- 3. ImportedByUserID and ApprovedByUserID remain business identity fields.