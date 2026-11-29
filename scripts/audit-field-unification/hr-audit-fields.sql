-- HR domain audit field alignment
-- Scope: all 12 HR entities.
-- This script is NOT applied by the application. Run manually with explicit authorization.
-- EF Core Migrations are not used for this change.

SET NOCOUNT ON;

-- AdministrativeOrders
IF OBJECT_ID('dbo.AdministrativeOrders', 'U') IS NOT NULL AND COL_LENGTH('dbo.AdministrativeOrders', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.AdministrativeOrders ADD CreatedByUserID INT NULL;
IF OBJECT_ID('dbo.AdministrativeOrders', 'U') IS NOT NULL AND COL_LENGTH('dbo.AdministrativeOrders', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.AdministrativeOrders ADD UpdatedByUserID INT NULL;
GO

-- AdministrativeOrderTypes
IF OBJECT_ID('dbo.AdministrativeOrderTypes', 'U') IS NOT NULL AND COL_LENGTH('dbo.AdministrativeOrderTypes', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.AdministrativeOrderTypes ADD CreatedByUserID INT NULL;
IF OBJECT_ID('dbo.AdministrativeOrderTypes', 'U') IS NOT NULL AND COL_LENGTH('dbo.AdministrativeOrderTypes', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.AdministrativeOrderTypes ADD UpdatedByUserID INT NULL;
GO

-- Correspondences: CreatedByUserID already exists as NOT NULL.
IF OBJECT_ID('dbo.Correspondences', 'U') IS NOT NULL AND COL_LENGTH('dbo.Correspondences', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.Correspondences ADD UpdatedByUserID INT NULL;
GO

-- CorrespondenceTypes
IF OBJECT_ID('dbo.CorrespondenceTypes', 'U') IS NOT NULL AND COL_LENGTH('dbo.CorrespondenceTypes', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.CorrespondenceTypes ADD CreatedByUserID INT NULL;
IF OBJECT_ID('dbo.CorrespondenceTypes', 'U') IS NOT NULL AND COL_LENGTH('dbo.CorrespondenceTypes', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.CorrespondenceTypes ADD UpdatedByUserID INT NULL;
GO

-- Departments
IF OBJECT_ID('dbo.Departments', 'U') IS NOT NULL AND COL_LENGTH('dbo.Departments', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.Departments ADD CreatedByUserID INT NULL;
IF OBJECT_ID('dbo.Departments', 'U') IS NOT NULL AND COL_LENGTH('dbo.Departments', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.Departments ADD UpdatedByUserID INT NULL;
GO

-- Employees
IF OBJECT_ID('dbo.Employees', 'U') IS NOT NULL AND COL_LENGTH('dbo.Employees', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.Employees ADD CreatedByUserID INT NULL;
IF OBJECT_ID('dbo.Employees', 'U') IS NOT NULL AND COL_LENGTH('dbo.Employees', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.Employees ADD UpdatedByUserID INT NULL;
GO

-- EmploymentStatuses
IF OBJECT_ID('dbo.EmploymentStatuses', 'U') IS NOT NULL AND COL_LENGTH('dbo.EmploymentStatuses', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.EmploymentStatuses ADD CreatedByUserID INT NULL;
IF OBJECT_ID('dbo.EmploymentStatuses', 'U') IS NOT NULL AND COL_LENGTH('dbo.EmploymentStatuses', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.EmploymentStatuses ADD UpdatedByUserID INT NULL;
GO

-- ExternalParties
IF OBJECT_ID('dbo.ExternalParties', 'U') IS NOT NULL AND COL_LENGTH('dbo.ExternalParties', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.ExternalParties ADD CreatedByUserID INT NULL;
IF OBJECT_ID('dbo.ExternalParties', 'U') IS NOT NULL AND COL_LENGTH('dbo.ExternalParties', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.ExternalParties ADD UpdatedByUserID INT NULL;
GO

-- JobTitles
IF OBJECT_ID('dbo.JobTitles', 'U') IS NOT NULL AND COL_LENGTH('dbo.JobTitles', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.JobTitles ADD CreatedByUserID INT NULL;
IF OBJECT_ID('dbo.JobTitles', 'U') IS NOT NULL AND COL_LENGTH('dbo.JobTitles', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.JobTitles ADD UpdatedByUserID INT NULL;
GO

-- LeaveRequests
IF OBJECT_ID('dbo.LeaveRequests', 'U') IS NOT NULL AND COL_LENGTH('dbo.LeaveRequests', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.LeaveRequests ADD CreatedByUserID INT NULL;
IF OBJECT_ID('dbo.LeaveRequests', 'U') IS NOT NULL AND COL_LENGTH('dbo.LeaveRequests', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.LeaveRequests ADD UpdatedByUserID INT NULL;
GO

-- LeaveTypes
IF OBJECT_ID('dbo.LeaveTypes', 'U') IS NOT NULL AND COL_LENGTH('dbo.LeaveTypes', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.LeaveTypes ADD CreatedByUserID INT NULL;
IF OBJECT_ID('dbo.LeaveTypes', 'U') IS NOT NULL AND COL_LENGTH('dbo.LeaveTypes', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.LeaveTypes ADD UpdatedByUserID INT NULL;
GO

-- Sections
IF OBJECT_ID('dbo.Sections', 'U') IS NOT NULL AND COL_LENGTH('dbo.Sections', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.Sections ADD CreatedByUserID INT NULL;
IF OBJECT_ID('dbo.Sections', 'U') IS NOT NULL AND COL_LENGTH('dbo.Sections', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.Sections ADD UpdatedByUserID INT NULL;
GO

-- Notes:
-- 1. Correspondence.CreatedByUserID remains NOT NULL.
-- 2. New audit columns remain NULL for existing rows.
-- 3. No default/System user is backfilled.