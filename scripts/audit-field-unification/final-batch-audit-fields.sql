-- Final batch audit field alignment
-- Scope: AssetStocktake, FixedAsset, FiscalYear, Quarter, SimpleStocktake,
--        NotificationAttachment, OperationalExpense, User, AchievementObstacle,
--        TrackingComment, PendingTask.
-- This script is NOT applied by the application. Run manually with explicit authorization.
-- EF Core Migrations are not used for this change.

SET NOCOUNT ON;

-- AssetStocktakes
IF OBJECT_ID('dbo.AssetStocktakes', 'U') IS NOT NULL AND COL_LENGTH('dbo.AssetStocktakes', 'CreatedAt') IS NULL
    ALTER TABLE dbo.AssetStocktakes ADD CreatedAt DATETIME2 NULL;
IF OBJECT_ID('dbo.AssetStocktakes', 'U') IS NOT NULL AND COL_LENGTH('dbo.AssetStocktakes', 'UpdatedAt') IS NULL
    ALTER TABLE dbo.AssetStocktakes ADD UpdatedAt DATETIME2 NULL;
IF OBJECT_ID('dbo.AssetStocktakes', 'U') IS NOT NULL AND COL_LENGTH('dbo.AssetStocktakes', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.AssetStocktakes ADD CreatedByUserID INT NULL;
IF OBJECT_ID('dbo.AssetStocktakes', 'U') IS NOT NULL AND COL_LENGTH('dbo.AssetStocktakes', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.AssetStocktakes ADD UpdatedByUserID INT NULL;
GO

-- FixedAssets (already contains all seven; checks are defensive)
IF OBJECT_ID('dbo.FixedAssets', 'U') IS NOT NULL AND COL_LENGTH('dbo.FixedAssets', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.FixedAssets ADD CreatedByUserID INT NULL;
IF OBJECT_ID('dbo.FixedAssets', 'U') IS NOT NULL AND COL_LENGTH('dbo.FixedAssets', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.FixedAssets ADD UpdatedByUserID INT NULL;
GO

-- FiscalYears
IF OBJECT_ID('dbo.FiscalYears', 'U') IS NOT NULL AND COL_LENGTH('dbo.FiscalYears', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.FiscalYears ADD CreatedByUserID INT NULL;
IF OBJECT_ID('dbo.FiscalYears', 'U') IS NOT NULL AND COL_LENGTH('dbo.FiscalYears', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.FiscalYears ADD UpdatedByUserID INT NULL;
GO

-- Quarters
IF OBJECT_ID('dbo.Quarters', 'U') IS NOT NULL AND COL_LENGTH('dbo.Quarters', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.Quarters ADD CreatedByUserID INT NULL;
IF OBJECT_ID('dbo.Quarters', 'U') IS NOT NULL AND COL_LENGTH('dbo.Quarters', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.Quarters ADD UpdatedByUserID INT NULL;
GO

-- SimpleStocktakes
IF OBJECT_ID('dbo.SimpleStocktakes', 'U') IS NOT NULL AND COL_LENGTH('dbo.SimpleStocktakes', 'CreatedAt') IS NULL
    ALTER TABLE dbo.SimpleStocktakes ADD CreatedAt DATETIME2 NULL;
IF OBJECT_ID('dbo.SimpleStocktakes', 'U') IS NOT NULL AND COL_LENGTH('dbo.SimpleStocktakes', 'UpdatedAt') IS NULL
    ALTER TABLE dbo.SimpleStocktakes ADD UpdatedAt DATETIME2 NULL;
IF OBJECT_ID('dbo.SimpleStocktakes', 'U') IS NOT NULL AND COL_LENGTH('dbo.SimpleStocktakes', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.SimpleStocktakes ADD UpdatedByUserID INT NULL;
GO

-- NotificationAttachments
IF OBJECT_ID('dbo.NotificationAttachments', 'U') IS NOT NULL AND COL_LENGTH('dbo.NotificationAttachments', 'CreatedAt') IS NULL
    ALTER TABLE dbo.NotificationAttachments ADD CreatedAt DATETIME2 NULL;
IF OBJECT_ID('dbo.NotificationAttachments', 'U') IS NOT NULL AND COL_LENGTH('dbo.NotificationAttachments', 'UpdatedAt') IS NULL
    ALTER TABLE dbo.NotificationAttachments ADD UpdatedAt DATETIME2 NULL;
IF OBJECT_ID('dbo.NotificationAttachments', 'U') IS NOT NULL AND COL_LENGTH('dbo.NotificationAttachments', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.NotificationAttachments ADD CreatedByUserID INT NULL;
IF OBJECT_ID('dbo.NotificationAttachments', 'U') IS NOT NULL AND COL_LENGTH('dbo.NotificationAttachments', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.NotificationAttachments ADD UpdatedByUserID INT NULL;
GO

-- OperationalExpenses
IF OBJECT_ID('dbo.OperationalExpenses', 'U') IS NOT NULL AND COL_LENGTH('dbo.OperationalExpenses', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.OperationalExpenses ADD UpdatedByUserID INT NULL;
GO

-- Users
IF OBJECT_ID('dbo.Users', 'U') IS NOT NULL AND COL_LENGTH('dbo.Users', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.Users ADD UpdatedByUserID INT NULL;
GO

-- AchievementObstacles (already contains all seven; checks are defensive)
IF OBJECT_ID('dbo.AchievementObstacles', 'U') IS NOT NULL AND COL_LENGTH('dbo.AchievementObstacles', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.AchievementObstacles ADD CreatedByUserID INT NULL;
IF OBJECT_ID('dbo.AchievementObstacles', 'U') IS NOT NULL AND COL_LENGTH('dbo.AchievementObstacles', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.AchievementObstacles ADD UpdatedByUserID INT NULL;
GO

-- TrackingComments
IF OBJECT_ID('dbo.TrackingComments', 'U') IS NOT NULL AND COL_LENGTH('dbo.TrackingComments', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.TrackingComments ADD UpdatedByUserID INT NULL;
GO

-- PendingTasks
IF OBJECT_ID('dbo.PendingTasks', 'U') IS NOT NULL AND COL_LENGTH('dbo.PendingTasks', 'UpdatedAt') IS NULL
    ALTER TABLE dbo.PendingTasks ADD UpdatedAt DATETIME2 NULL;
IF OBJECT_ID('dbo.PendingTasks', 'U') IS NOT NULL AND COL_LENGTH('dbo.PendingTasks', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.PendingTasks ADD CreatedByUserID INT NULL;
IF OBJECT_ID('dbo.PendingTasks', 'U') IS NOT NULL AND COL_LENGTH('dbo.PendingTasks', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.PendingTasks ADD UpdatedByUserID INT NULL;
GO

-- Notes:
-- 1. New audit columns remain NULL for existing rows.
-- 2. No default/System user is backfilled.
-- 3. User.UpdatedByUserID is self-referential and remains NULL until a later modification.