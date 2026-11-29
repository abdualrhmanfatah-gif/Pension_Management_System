-- Documents domain audit field alignment
-- Scope: Document, DocumentExemption, DocumentPledge, MissingDocument only.
-- This script is NOT applied by the application. Run manually with explicit authorization.
-- EF Core Migrations are not used for this change.

SET NOCOUNT ON;

-- Documents
IF OBJECT_ID('dbo.Documents', 'U') IS NOT NULL AND COL_LENGTH('dbo.Documents', 'CreatedByUserID') IS NULL
BEGIN
    ALTER TABLE dbo.Documents ADD CreatedByUserID INT NULL;
END
GO

IF OBJECT_ID('dbo.Documents', 'U') IS NOT NULL AND COL_LENGTH('dbo.Documents', 'UpdatedByUserID') IS NULL
BEGIN
    ALTER TABLE dbo.Documents ADD UpdatedByUserID INT NULL;
END
GO

IF OBJECT_ID('dbo.Documents', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_Documents_CreatedByUser')
BEGIN
    ALTER TABLE dbo.Documents WITH CHECK
    ADD CONSTRAINT FK_Documents_CreatedByUser
    FOREIGN KEY (CreatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

IF OBJECT_ID('dbo.Documents', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_Documents_UpdatedByUser')
BEGIN
    ALTER TABLE dbo.Documents WITH CHECK
    ADD CONSTRAINT FK_Documents_UpdatedByUser
    FOREIGN KEY (UpdatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

-- DocumentExemptions
IF OBJECT_ID('dbo.DocumentExemptions', 'U') IS NOT NULL AND COL_LENGTH('dbo.DocumentExemptions', 'UpdatedAt') IS NULL
BEGIN
    ALTER TABLE dbo.DocumentExemptions ADD UpdatedAt DATETIME2 NULL;
END
GO

IF OBJECT_ID('dbo.DocumentExemptions', 'U') IS NOT NULL AND COL_LENGTH('dbo.DocumentExemptions', 'UpdatedByUserID') IS NULL
BEGIN
    ALTER TABLE dbo.DocumentExemptions ADD UpdatedByUserID INT NULL;
END
GO

IF OBJECT_ID('dbo.DocumentExemptions', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_DocumentExemptions_UpdatedByUser')
BEGIN
    ALTER TABLE dbo.DocumentExemptions WITH CHECK
    ADD CONSTRAINT FK_DocumentExemptions_UpdatedByUser
    FOREIGN KEY (UpdatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

-- DocumentPledges
IF OBJECT_ID('dbo.DocumentPledges', 'U') IS NOT NULL AND COL_LENGTH('dbo.DocumentPledges', 'UpdatedByUserID') IS NULL
BEGIN
    ALTER TABLE dbo.DocumentPledges ADD UpdatedByUserID INT NULL;
END
GO

IF OBJECT_ID('dbo.DocumentPledges', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_DocumentPledges_UpdatedByUser')
BEGIN
    ALTER TABLE dbo.DocumentPledges WITH CHECK
    ADD CONSTRAINT FK_DocumentPledges_UpdatedByUser
    FOREIGN KEY (UpdatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

-- MissingDocuments
IF OBJECT_ID('dbo.MissingDocuments', 'U') IS NOT NULL AND COL_LENGTH('dbo.MissingDocuments', 'UpdatedAt') IS NULL
BEGIN
    ALTER TABLE dbo.MissingDocuments ADD UpdatedAt DATETIME2 NULL;
END
GO

IF OBJECT_ID('dbo.MissingDocuments', 'U') IS NOT NULL AND COL_LENGTH('dbo.MissingDocuments', 'CreatedByUserID') IS NULL
BEGIN
    ALTER TABLE dbo.MissingDocuments ADD CreatedByUserID INT NULL;
END
GO

IF OBJECT_ID('dbo.MissingDocuments', 'U') IS NOT NULL AND COL_LENGTH('dbo.MissingDocuments', 'UpdatedByUserID') IS NULL
BEGIN
    ALTER TABLE dbo.MissingDocuments ADD UpdatedByUserID INT NULL;
END
GO

IF OBJECT_ID('dbo.MissingDocuments', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_MissingDocuments_CreatedByUser')
BEGIN
    ALTER TABLE dbo.MissingDocuments WITH CHECK
    ADD CONSTRAINT FK_MissingDocuments_CreatedByUser
    FOREIGN KEY (CreatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

IF OBJECT_ID('dbo.MissingDocuments', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_MissingDocuments_UpdatedByUser')
BEGIN
    ALTER TABLE dbo.MissingDocuments WITH CHECK
    ADD CONSTRAINT FK_MissingDocuments_UpdatedByUser
    FOREIGN KEY (UpdatedByUserID) REFERENCES dbo.Users(UserID);
END
GO

-- Notes:
-- 1. UploadedByUserID, VerifiedByUserID, ReviewedByUserID remain business identity fields.
-- 2. New audit columns remain NULL for existing rows.
-- 3. No default/System user is backfilled.