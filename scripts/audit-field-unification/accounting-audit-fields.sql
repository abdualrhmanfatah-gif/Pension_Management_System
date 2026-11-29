-- Accounting domain audit field alignment
-- Scope: 10 accounting entities.
-- This script is NOT applied by the application. Run manually with explicit authorization.
-- EF Core Migrations are not used for this change.

SET NOCOUNT ON;

-- AccountBalances
IF OBJECT_ID('dbo.AccountBalances', 'U') IS NOT NULL
BEGIN
    IF OBJECT_ID('dbo.AccountBalances', 'U') IS NOT NULL AND COL_LENGTH('dbo.AccountBalances', 'CreatedAt') IS NULL
        ALTER TABLE dbo.AccountBalances ADD CreatedAt DATETIME2 NULL;
    IF OBJECT_ID('dbo.AccountBalances', 'U') IS NOT NULL AND COL_LENGTH('dbo.AccountBalances', 'UpdatedAt') IS NULL
        ALTER TABLE dbo.AccountBalances ADD UpdatedAt DATETIME2 NULL;
    IF OBJECT_ID('dbo.AccountBalances', 'U') IS NOT NULL AND COL_LENGTH('dbo.AccountBalances', 'CreatedByUserID') IS NULL
        ALTER TABLE dbo.AccountBalances ADD CreatedByUserID INT NULL;
    IF OBJECT_ID('dbo.AccountBalances', 'U') IS NOT NULL AND COL_LENGTH('dbo.AccountBalances', 'UpdatedByUserID') IS NULL
        ALTER TABLE dbo.AccountBalances ADD UpdatedByUserID INT NULL;
END
GO

-- BankTransactions
IF OBJECT_ID('dbo.BankTransactions', 'U') IS NOT NULL
BEGIN
    IF OBJECT_ID('dbo.BankTransactions', 'U') IS NOT NULL AND COL_LENGTH('dbo.BankTransactions', 'UpdatedAt') IS NULL
        ALTER TABLE dbo.BankTransactions ADD UpdatedAt DATETIME2 NULL;
    IF OBJECT_ID('dbo.BankTransactions', 'U') IS NOT NULL AND COL_LENGTH('dbo.BankTransactions', 'CreatedByUserID') IS NULL
        ALTER TABLE dbo.BankTransactions ADD CreatedByUserID INT NULL;
    IF OBJECT_ID('dbo.BankTransactions', 'U') IS NOT NULL AND COL_LENGTH('dbo.BankTransactions', 'UpdatedByUserID') IS NULL
        ALTER TABLE dbo.BankTransactions ADD UpdatedByUserID INT NULL;
END
GO

-- BudgetItems
IF OBJECT_ID('dbo.BudgetItems', 'U') IS NOT NULL
BEGIN
    IF OBJECT_ID('dbo.BudgetItems', 'U') IS NOT NULL AND COL_LENGTH('dbo.BudgetItems', 'CreatedByUserID') IS NULL
        ALTER TABLE dbo.BudgetItems ADD CreatedByUserID INT NULL;
    IF OBJECT_ID('dbo.BudgetItems', 'U') IS NOT NULL AND COL_LENGTH('dbo.BudgetItems', 'UpdatedByUserID') IS NULL
        ALTER TABLE dbo.BudgetItems ADD UpdatedByUserID INT NULL;
END
GO

-- ChartOfAccounts
IF OBJECT_ID('dbo.ChartOfAccounts', 'U') IS NOT NULL
BEGIN
    IF OBJECT_ID('dbo.ChartOfAccounts', 'U') IS NOT NULL AND COL_LENGTH('dbo.ChartOfAccounts', 'CreatedByUserID') IS NULL
        ALTER TABLE dbo.ChartOfAccounts ADD CreatedByUserID INT NULL;
    IF OBJECT_ID('dbo.ChartOfAccounts', 'U') IS NOT NULL AND COL_LENGTH('dbo.ChartOfAccounts', 'UpdatedByUserID') IS NULL
        ALTER TABLE dbo.ChartOfAccounts ADD UpdatedByUserID INT NULL;
END
GO

-- CostCenters
IF OBJECT_ID('dbo.CostCenters', 'U') IS NOT NULL
BEGIN
    IF OBJECT_ID('dbo.CostCenters', 'U') IS NOT NULL AND COL_LENGTH('dbo.CostCenters', 'CreatedByUserID') IS NULL
        ALTER TABLE dbo.CostCenters ADD CreatedByUserID INT NULL;
    IF OBJECT_ID('dbo.CostCenters', 'U') IS NOT NULL AND COL_LENGTH('dbo.CostCenters', 'UpdatedByUserID') IS NULL
        ALTER TABLE dbo.CostCenters ADD UpdatedByUserID INT NULL;
END
GO

-- FiscalPeriods
IF OBJECT_ID('dbo.FiscalPeriods', 'U') IS NOT NULL
BEGIN
    IF OBJECT_ID('dbo.FiscalPeriods', 'U') IS NOT NULL AND COL_LENGTH('dbo.FiscalPeriods', 'CreatedByUserID') IS NULL
        ALTER TABLE dbo.FiscalPeriods ADD CreatedByUserID INT NULL;
    IF OBJECT_ID('dbo.FiscalPeriods', 'U') IS NOT NULL AND COL_LENGTH('dbo.FiscalPeriods', 'UpdatedByUserID') IS NULL
        ALTER TABLE dbo.FiscalPeriods ADD UpdatedByUserID INT NULL;
END
GO

-- JournalEntries
IF OBJECT_ID('dbo.JournalEntries', 'U') IS NOT NULL
BEGIN
    IF OBJECT_ID('dbo.JournalEntries', 'U') IS NOT NULL AND COL_LENGTH('dbo.JournalEntries', 'UpdatedByUserID') IS NULL
        ALTER TABLE dbo.JournalEntries ADD UpdatedByUserID INT NULL;
END
GO

-- JournalEntryLines
IF OBJECT_ID('dbo.JournalEntryLines', 'U') IS NOT NULL
BEGIN
    IF OBJECT_ID('dbo.JournalEntryLines', 'U') IS NOT NULL AND COL_LENGTH('dbo.JournalEntryLines', 'CreatedAt') IS NULL
        ALTER TABLE dbo.JournalEntryLines ADD CreatedAt DATETIME2 NULL;
    IF OBJECT_ID('dbo.JournalEntryLines', 'U') IS NOT NULL AND COL_LENGTH('dbo.JournalEntryLines', 'UpdatedAt') IS NULL
        ALTER TABLE dbo.JournalEntryLines ADD UpdatedAt DATETIME2 NULL;
    IF OBJECT_ID('dbo.JournalEntryLines', 'U') IS NOT NULL AND COL_LENGTH('dbo.JournalEntryLines', 'CreatedByUserID') IS NULL
        ALTER TABLE dbo.JournalEntryLines ADD CreatedByUserID INT NULL;
    IF OBJECT_ID('dbo.JournalEntryLines', 'U') IS NOT NULL AND COL_LENGTH('dbo.JournalEntryLines', 'UpdatedByUserID') IS NULL
        ALTER TABLE dbo.JournalEntryLines ADD UpdatedByUserID INT NULL;
END
GO

-- JournalEntryTypes
IF OBJECT_ID('dbo.JournalEntryTypes', 'U') IS NOT NULL
BEGIN
    IF OBJECT_ID('dbo.JournalEntryTypes', 'U') IS NOT NULL AND COL_LENGTH('dbo.JournalEntryTypes', 'CreatedByUserID') IS NULL
        ALTER TABLE dbo.JournalEntryTypes ADD CreatedByUserID INT NULL;
    IF OBJECT_ID('dbo.JournalEntryTypes', 'U') IS NOT NULL AND COL_LENGTH('dbo.JournalEntryTypes', 'UpdatedByUserID') IS NULL
        ALTER TABLE dbo.JournalEntryTypes ADD UpdatedByUserID INT NULL;
END
GO

-- Vouchers
IF OBJECT_ID('dbo.Vouchers', 'U') IS NOT NULL
BEGIN
    IF OBJECT_ID('dbo.Vouchers', 'U') IS NOT NULL AND COL_LENGTH('dbo.Vouchers', 'UpdatedByUserID') IS NULL
        ALTER TABLE dbo.Vouchers ADD UpdatedByUserID INT NULL;
END
GO

-- Notes:
-- 1. New audit columns remain NULL for existing rows.
-- 2. No default/System user is backfilled.
-- 3. If a table is missing, it is skipped. The application still requires that table to exist.