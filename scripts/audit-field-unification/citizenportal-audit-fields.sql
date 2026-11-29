-- CitizenPortal domain audit field alignment
-- Scope: CitizenAccount, ServiceRequest, SupportTicket, TicketMessage.
-- This script is NOT applied by the application. Run manually with explicit authorization.
-- EF Core Migrations are not used for this change.

SET NOCOUNT ON;

-- CitizenAccounts
IF OBJECT_ID('dbo.CitizenAccounts', 'U') IS NOT NULL AND COL_LENGTH('dbo.CitizenAccounts', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.CitizenAccounts ADD CreatedByUserID INT NULL;
IF OBJECT_ID('dbo.CitizenAccounts', 'U') IS NOT NULL AND COL_LENGTH('dbo.CitizenAccounts', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.CitizenAccounts ADD UpdatedByUserID INT NULL;
GO

-- ServiceRequests
IF OBJECT_ID('dbo.ServiceRequests', 'U') IS NOT NULL AND COL_LENGTH('dbo.ServiceRequests', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.ServiceRequests ADD CreatedByUserID INT NULL;
IF OBJECT_ID('dbo.ServiceRequests', 'U') IS NOT NULL AND COL_LENGTH('dbo.ServiceRequests', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.ServiceRequests ADD UpdatedByUserID INT NULL;
GO

-- SupportTickets
IF OBJECT_ID('dbo.SupportTickets', 'U') IS NOT NULL AND COL_LENGTH('dbo.SupportTickets', 'UpdatedAt') IS NULL
    ALTER TABLE dbo.SupportTickets ADD UpdatedAt DATETIME2 NULL;
IF OBJECT_ID('dbo.SupportTickets', 'U') IS NOT NULL AND COL_LENGTH('dbo.SupportTickets', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.SupportTickets ADD CreatedByUserID INT NULL;
IF OBJECT_ID('dbo.SupportTickets', 'U') IS NOT NULL AND COL_LENGTH('dbo.SupportTickets', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.SupportTickets ADD UpdatedByUserID INT NULL;
GO

-- TicketMessages
IF OBJECT_ID('dbo.TicketMessages', 'U') IS NOT NULL AND COL_LENGTH('dbo.TicketMessages', 'UpdatedAt') IS NULL
    ALTER TABLE dbo.TicketMessages ADD UpdatedAt DATETIME2 NULL;
IF OBJECT_ID('dbo.TicketMessages', 'U') IS NOT NULL AND COL_LENGTH('dbo.TicketMessages', 'CreatedByUserID') IS NULL
    ALTER TABLE dbo.TicketMessages ADD CreatedByUserID INT NULL;
IF OBJECT_ID('dbo.TicketMessages', 'U') IS NOT NULL AND COL_LENGTH('dbo.TicketMessages', 'UpdatedByUserID') IS NULL
    ALTER TABLE dbo.TicketMessages ADD UpdatedByUserID INT NULL;
GO

-- Notes:
-- 1. New audit columns remain NULL for existing rows.
-- 2. No default/System user is backfilled.