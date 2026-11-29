-- Investment domain audit field alignment
-- Scope: 17 investment entities.
-- This script is NOT applied by the application. Run manually with explicit authorization.
-- EF Core Migrations are not used for this change.

SET NOCOUNT ON;

-- AssetValuations
IF OBJECT_ID('dbo.AssetValuations', 'U') IS NOT NULL AND COL_LENGTH('dbo.AssetValuations', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.AssetValuations ADD CreatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.AssetValuations', 'U') IS NOT NULL AND COL_LENGTH('dbo.AssetValuations', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.AssetValuations ADD UpdatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.AssetValuations', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_AssetValuations_CreatedByUser')
BEGIN
    ALTER TABLE dbo.AssetValuations WITH CHECK ADD CONSTRAINT FK_AssetValuations_CreatedByUser FOREIGN KEY (CreatedByUserID) REFERENCES dbo.Users(UserID);
END
GO
IF OBJECT_ID('dbo.AssetValuations', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_AssetValuations_UpdatedByUser')
BEGIN
    ALTER TABLE dbo.AssetValuations WITH CHECK ADD CONSTRAINT FK_AssetValuations_UpdatedByUser FOREIGN KEY (UpdatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

-- DepreciationRecords
IF OBJECT_ID('dbo.DepreciationRecords', 'U') IS NOT NULL AND COL_LENGTH('dbo.DepreciationRecords', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.DepreciationRecords ADD CreatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.DepreciationRecords', 'U') IS NOT NULL AND COL_LENGTH('dbo.DepreciationRecords', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.DepreciationRecords ADD UpdatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.DepreciationRecords', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_DepreciationRecords_CreatedByUser')
BEGIN
    ALTER TABLE dbo.DepreciationRecords WITH CHECK ADD CONSTRAINT FK_DepreciationRecords_CreatedByUser FOREIGN KEY (CreatedByUserID) REFERENCES dbo.Users(UserID);
END
GO
IF OBJECT_ID('dbo.DepreciationRecords', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_DepreciationRecords_UpdatedByUser')
BEGIN
    ALTER TABLE dbo.DepreciationRecords WITH CHECK ADD CONSTRAINT FK_DepreciationRecords_UpdatedByUser FOREIGN KEY (UpdatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

-- ApprovalRequests
IF OBJECT_ID('dbo.ApprovalRequests', 'U') IS NOT NULL AND COL_LENGTH('dbo.ApprovalRequests', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.ApprovalRequests ADD CreatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.ApprovalRequests', 'U') IS NOT NULL AND COL_LENGTH('dbo.ApprovalRequests', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.ApprovalRequests ADD UpdatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.ApprovalRequests', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_ApprovalRequests_CreatedByUser')
BEGIN
    ALTER TABLE dbo.ApprovalRequests WITH CHECK ADD CONSTRAINT FK_ApprovalRequests_CreatedByUser FOREIGN KEY (CreatedByUserID) REFERENCES dbo.Users(UserID);
END
GO
IF OBJECT_ID('dbo.ApprovalRequests', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_ApprovalRequests_UpdatedByUser')
BEGIN
    ALTER TABLE dbo.ApprovalRequests WITH CHECK ADD CONSTRAINT FK_ApprovalRequests_UpdatedByUser FOREIGN KEY (UpdatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

-- InvestmentPlans
IF OBJECT_ID('dbo.InvestmentPlans', 'U') IS NOT NULL AND COL_LENGTH('dbo.InvestmentPlans', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.InvestmentPlans ADD CreatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.InvestmentPlans', 'U') IS NOT NULL AND COL_LENGTH('dbo.InvestmentPlans', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.InvestmentPlans ADD UpdatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.InvestmentPlans', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_InvestmentPlans_CreatedByUser')
BEGIN
    ALTER TABLE dbo.InvestmentPlans WITH CHECK ADD CONSTRAINT FK_InvestmentPlans_CreatedByUser FOREIGN KEY (CreatedByUserID) REFERENCES dbo.Users(UserID);
END
GO
IF OBJECT_ID('dbo.InvestmentPlans', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_InvestmentPlans_UpdatedByUser')
BEGIN
    ALTER TABLE dbo.InvestmentPlans WITH CHECK ADD CONSTRAINT FK_InvestmentPlans_UpdatedByUser FOREIGN KEY (UpdatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

-- InvestmentPortfolios
IF OBJECT_ID('dbo.InvestmentPortfolios', 'U') IS NOT NULL AND COL_LENGTH('dbo.InvestmentPortfolios', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.InvestmentPortfolios ADD CreatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.InvestmentPortfolios', 'U') IS NOT NULL AND COL_LENGTH('dbo.InvestmentPortfolios', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.InvestmentPortfolios ADD UpdatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.InvestmentPortfolios', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_InvestmentPortfolios_CreatedByUser')
BEGIN
    ALTER TABLE dbo.InvestmentPortfolios WITH CHECK ADD CONSTRAINT FK_InvestmentPortfolios_CreatedByUser FOREIGN KEY (CreatedByUserID) REFERENCES dbo.Users(UserID);
END
GO
IF OBJECT_ID('dbo.InvestmentPortfolios', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_InvestmentPortfolios_UpdatedByUser')
BEGIN
    ALTER TABLE dbo.InvestmentPortfolios WITH CHECK ADD CONSTRAINT FK_InvestmentPortfolios_UpdatedByUser FOREIGN KEY (UpdatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

-- InvestmentProjects
IF OBJECT_ID('dbo.InvestmentProjects', 'U') IS NOT NULL AND COL_LENGTH('dbo.InvestmentProjects', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.InvestmentProjects ADD CreatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.InvestmentProjects', 'U') IS NOT NULL AND COL_LENGTH('dbo.InvestmentProjects', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.InvestmentProjects ADD UpdatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.InvestmentProjects', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_InvestmentProjects_CreatedByUser')
BEGIN
    ALTER TABLE dbo.InvestmentProjects WITH CHECK ADD CONSTRAINT FK_InvestmentProjects_CreatedByUser FOREIGN KEY (CreatedByUserID) REFERENCES dbo.Users(UserID);
END
GO
IF OBJECT_ID('dbo.InvestmentProjects', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_InvestmentProjects_UpdatedByUser')
BEGIN
    ALTER TABLE dbo.InvestmentProjects WITH CHECK ADD CONSTRAINT FK_InvestmentProjects_UpdatedByUser FOREIGN KEY (UpdatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

-- InvestmentProperties
IF OBJECT_ID('dbo.InvestmentProperties', 'U') IS NOT NULL AND COL_LENGTH('dbo.InvestmentProperties', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.InvestmentProperties ADD CreatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.InvestmentProperties', 'U') IS NOT NULL AND COL_LENGTH('dbo.InvestmentProperties', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.InvestmentProperties ADD UpdatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.InvestmentProperties', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_InvestmentProperties_CreatedByUser')
BEGIN
    ALTER TABLE dbo.InvestmentProperties WITH CHECK ADD CONSTRAINT FK_InvestmentProperties_CreatedByUser FOREIGN KEY (CreatedByUserID) REFERENCES dbo.Users(UserID);
END
GO
IF OBJECT_ID('dbo.InvestmentProperties', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_InvestmentProperties_UpdatedByUser')
BEGIN
    ALTER TABLE dbo.InvestmentProperties WITH CHECK ADD CONSTRAINT FK_InvestmentProperties_UpdatedByUser FOREIGN KEY (UpdatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

-- InvestmentTypes
IF OBJECT_ID('dbo.InvestmentTypes', 'U') IS NOT NULL AND COL_LENGTH('dbo.InvestmentTypes', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.InvestmentTypes ADD CreatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.InvestmentTypes', 'U') IS NOT NULL AND COL_LENGTH('dbo.InvestmentTypes', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.InvestmentTypes ADD UpdatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.InvestmentTypes', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_InvestmentTypes_CreatedByUser')
BEGIN
    ALTER TABLE dbo.InvestmentTypes WITH CHECK ADD CONSTRAINT FK_InvestmentTypes_CreatedByUser FOREIGN KEY (CreatedByUserID) REFERENCES dbo.Users(UserID);
END
GO
IF OBJECT_ID('dbo.InvestmentTypes', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_InvestmentTypes_UpdatedByUser')
BEGIN
    ALTER TABLE dbo.InvestmentTypes WITH CHECK ADD CONSTRAINT FK_InvestmentTypes_UpdatedByUser FOREIGN KEY (UpdatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

-- LeaseContracts
IF OBJECT_ID('dbo.LeaseContracts', 'U') IS NOT NULL AND COL_LENGTH('dbo.LeaseContracts', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.LeaseContracts ADD CreatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.LeaseContracts', 'U') IS NOT NULL AND COL_LENGTH('dbo.LeaseContracts', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.LeaseContracts ADD UpdatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.LeaseContracts', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_LeaseContracts_CreatedByUser')
BEGIN
    ALTER TABLE dbo.LeaseContracts WITH CHECK ADD CONSTRAINT FK_LeaseContracts_CreatedByUser FOREIGN KEY (CreatedByUserID) REFERENCES dbo.Users(UserID);
END
GO
IF OBJECT_ID('dbo.LeaseContracts', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_LeaseContracts_UpdatedByUser')
BEGIN
    ALTER TABLE dbo.LeaseContracts WITH CHECK ADD CONSTRAINT FK_LeaseContracts_UpdatedByUser FOREIGN KEY (UpdatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

-- MaintenanceRequests
IF OBJECT_ID('dbo.MaintenanceRequests', 'U') IS NOT NULL AND COL_LENGTH('dbo.MaintenanceRequests', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.MaintenanceRequests ADD CreatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.MaintenanceRequests', 'U') IS NOT NULL AND COL_LENGTH('dbo.MaintenanceRequests', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.MaintenanceRequests ADD UpdatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.MaintenanceRequests', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_MaintenanceRequests_CreatedByUser')
BEGIN
    ALTER TABLE dbo.MaintenanceRequests WITH CHECK ADD CONSTRAINT FK_MaintenanceRequests_CreatedByUser FOREIGN KEY (CreatedByUserID) REFERENCES dbo.Users(UserID);
END
GO
IF OBJECT_ID('dbo.MaintenanceRequests', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_MaintenanceRequests_UpdatedByUser')
BEGIN
    ALTER TABLE dbo.MaintenanceRequests WITH CHECK ADD CONSTRAINT FK_MaintenanceRequests_UpdatedByUser FOREIGN KEY (UpdatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

-- PaymentSchedules
IF OBJECT_ID('dbo.PaymentSchedules', 'U') IS NOT NULL AND COL_LENGTH('dbo.PaymentSchedules', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.PaymentSchedules ADD CreatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.PaymentSchedules', 'U') IS NOT NULL AND COL_LENGTH('dbo.PaymentSchedules', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.PaymentSchedules ADD UpdatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.PaymentSchedules', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_PaymentSchedules_CreatedByUser')
BEGIN
    ALTER TABLE dbo.PaymentSchedules WITH CHECK ADD CONSTRAINT FK_PaymentSchedules_CreatedByUser FOREIGN KEY (CreatedByUserID) REFERENCES dbo.Users(UserID);
END
GO
IF OBJECT_ID('dbo.PaymentSchedules', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_PaymentSchedules_UpdatedByUser')
BEGIN
    ALTER TABLE dbo.PaymentSchedules WITH CHECK ADD CONSTRAINT FK_PaymentSchedules_UpdatedByUser FOREIGN KEY (UpdatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

-- PropertyTypes
IF OBJECT_ID('dbo.PropertyTypes', 'U') IS NOT NULL AND COL_LENGTH('dbo.PropertyTypes', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.PropertyTypes ADD CreatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.PropertyTypes', 'U') IS NOT NULL AND COL_LENGTH('dbo.PropertyTypes', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.PropertyTypes ADD UpdatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.PropertyTypes', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_PropertyTypes_CreatedByUser')
BEGIN
    ALTER TABLE dbo.PropertyTypes WITH CHECK ADD CONSTRAINT FK_PropertyTypes_CreatedByUser FOREIGN KEY (CreatedByUserID) REFERENCES dbo.Users(UserID);
END
GO
IF OBJECT_ID('dbo.PropertyTypes', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_PropertyTypes_UpdatedByUser')
BEGIN
    ALTER TABLE dbo.PropertyTypes WITH CHECK ADD CONSTRAINT FK_PropertyTypes_UpdatedByUser FOREIGN KEY (UpdatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

-- PropertyUnits
IF OBJECT_ID('dbo.PropertyUnits', 'U') IS NOT NULL AND COL_LENGTH('dbo.PropertyUnits', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.PropertyUnits ADD CreatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.PropertyUnits', 'U') IS NOT NULL AND COL_LENGTH('dbo.PropertyUnits', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.PropertyUnits ADD UpdatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.PropertyUnits', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_PropertyUnits_CreatedByUser')
BEGIN
    ALTER TABLE dbo.PropertyUnits WITH CHECK ADD CONSTRAINT FK_PropertyUnits_CreatedByUser FOREIGN KEY (CreatedByUserID) REFERENCES dbo.Users(UserID);
END
GO
IF OBJECT_ID('dbo.PropertyUnits', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_PropertyUnits_UpdatedByUser')
BEGIN
    ALTER TABLE dbo.PropertyUnits WITH CHECK ADD CONSTRAINT FK_PropertyUnits_UpdatedByUser FOREIGN KEY (UpdatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

-- RiskAssessments
IF OBJECT_ID('dbo.RiskAssessments', 'U') IS NOT NULL AND COL_LENGTH('dbo.RiskAssessments', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.RiskAssessments ADD CreatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.RiskAssessments', 'U') IS NOT NULL AND COL_LENGTH('dbo.RiskAssessments', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.RiskAssessments ADD UpdatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.RiskAssessments', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_RiskAssessments_CreatedByUser')
BEGIN
    ALTER TABLE dbo.RiskAssessments WITH CHECK ADD CONSTRAINT FK_RiskAssessments_CreatedByUser FOREIGN KEY (CreatedByUserID) REFERENCES dbo.Users(UserID);
END
GO
IF OBJECT_ID('dbo.RiskAssessments', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_RiskAssessments_UpdatedByUser')
BEGIN
    ALTER TABLE dbo.RiskAssessments WITH CHECK ADD CONSTRAINT FK_RiskAssessments_UpdatedByUser FOREIGN KEY (UpdatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

-- Tenants
IF OBJECT_ID('dbo.Tenants', 'U') IS NOT NULL AND COL_LENGTH('dbo.Tenants', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.Tenants ADD CreatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.Tenants', 'U') IS NOT NULL AND COL_LENGTH('dbo.Tenants', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.Tenants ADD UpdatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.Tenants', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_Tenants_CreatedByUser')
BEGIN
    ALTER TABLE dbo.Tenants WITH CHECK ADD CONSTRAINT FK_Tenants_CreatedByUser FOREIGN KEY (CreatedByUserID) REFERENCES dbo.Users(UserID);
END
GO
IF OBJECT_ID('dbo.Tenants', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_Tenants_UpdatedByUser')
BEGIN
    ALTER TABLE dbo.Tenants WITH CHECK ADD CONSTRAINT FK_Tenants_UpdatedByUser FOREIGN KEY (UpdatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

-- UnitTypes
IF OBJECT_ID('dbo.UnitTypes', 'U') IS NOT NULL AND COL_LENGTH('dbo.UnitTypes', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.UnitTypes ADD CreatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.UnitTypes', 'U') IS NOT NULL AND COL_LENGTH('dbo.UnitTypes', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.UnitTypes ADD UpdatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.UnitTypes', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_UnitTypes_CreatedByUser')
BEGIN
    ALTER TABLE dbo.UnitTypes WITH CHECK ADD CONSTRAINT FK_UnitTypes_CreatedByUser FOREIGN KEY (CreatedByUserID) REFERENCES dbo.Users(UserID);
END
GO
IF OBJECT_ID('dbo.UnitTypes', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_UnitTypes_UpdatedByUser')
BEGIN
    ALTER TABLE dbo.UnitTypes WITH CHECK ADD CONSTRAINT FK_UnitTypes_UpdatedByUser FOREIGN KEY (UpdatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

-- WorkOrders
IF OBJECT_ID('dbo.WorkOrders', 'U') IS NOT NULL AND COL_LENGTH('dbo.WorkOrders', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.WorkOrders ADD CreatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.WorkOrders', 'U') IS NOT NULL AND COL_LENGTH('dbo.WorkOrders', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.WorkOrders ADD UpdatedByUserID INT NULL;
GO
IF OBJECT_ID('dbo.WorkOrders', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_WorkOrders_CreatedByUser')
BEGIN
    ALTER TABLE dbo.WorkOrders WITH CHECK ADD CONSTRAINT FK_WorkOrders_CreatedByUser FOREIGN KEY (CreatedByUserID) REFERENCES dbo.Users(UserID);
END
GO
IF OBJECT_ID('dbo.WorkOrders', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_WorkOrders_UpdatedByUser')
BEGIN
    ALTER TABLE dbo.WorkOrders WITH CHECK ADD CONSTRAINT FK_WorkOrders_UpdatedByUser FOREIGN KEY (UpdatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

-- Notes:
-- 1. New audit columns remain NULL for existing rows.
-- 2. No default/System user is backfilled.