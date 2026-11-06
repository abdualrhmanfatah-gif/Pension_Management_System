-- S1 additive schema. No historical repair, inferred ranks, links, or destructive changes.
-- Run only through an explicitly authorized rollout. Application deployment must follow this schema.
-- Static constraints enforce known-rank keys and same-retiree exclusive links. They cannot prove
-- historical provenance, immutable transitions, or that NULL belongs to a legacy operation.
-- Those guarantees belong to the authorized writer under the transaction-owned retiree lock.
SET XACT_ABORT ON;
BEGIN TRY
    BEGIN TRANSACTION;

    IF COL_LENGTH('dbo.FinancialEntitlements', 'RankID') IS NULL
        ALTER TABLE dbo.FinancialEntitlements ADD RankID int NULL;
    IF COL_LENGTH('dbo.SettlementItems', 'FinancialEntitlementID') IS NULL
        ALTER TABLE dbo.SettlementItems ADD FinancialEntitlementID int NULL;

    IF OBJECT_ID('dbo.AK_FinancialEntitlements_EntitlementID_RetireeID', 'UQ') IS NULL
        EXEC(N'ALTER TABLE dbo.FinancialEntitlements ADD CONSTRAINT AK_FinancialEntitlements_EntitlementID_RetireeID UNIQUE (EntitlementID, RetireeID)');
    IF OBJECT_ID('dbo.FK_FinancialEntitlements_Ranks_RankID', 'F') IS NULL
        EXEC(N'ALTER TABLE dbo.FinancialEntitlements WITH CHECK ADD CONSTRAINT FK_FinancialEntitlements_Ranks_RankID FOREIGN KEY (RankID) REFERENCES dbo.Ranks(RankID) ON DELETE NO ACTION');
    IF OBJECT_ID('dbo.FK_SettlementItems_FinancialEntitlements_FinancialEntitlementID_RetireeID', 'F') IS NULL
        EXEC(N'ALTER TABLE dbo.SettlementItems WITH CHECK ADD CONSTRAINT FK_SettlementItems_FinancialEntitlements_FinancialEntitlementID_RetireeID FOREIGN KEY (FinancialEntitlementID, RetireeID) REFERENCES dbo.FinancialEntitlements(EntitlementID, RetireeID) ON DELETE NO ACTION');
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.FinancialEntitlements') AND name = 'IX_FinancialEntitlements_RetireeID_EffectiveDate_RankID_Amount')
        EXEC(N'CREATE UNIQUE INDEX IX_FinancialEntitlements_RetireeID_EffectiveDate_RankID_Amount ON dbo.FinancialEntitlements(RetireeID, EffectiveDate, RankID, Amount) WHERE RankID IS NOT NULL');
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.SettlementItems') AND name = 'IX_SettlementItems_FinancialEntitlementID')
        EXEC(N'CREATE UNIQUE INDEX IX_SettlementItems_FinancialEntitlementID ON dbo.SettlementItems(FinancialEntitlementID) WHERE FinancialEntitlementID IS NOT NULL');
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.FinancialEntitlements') AND name = 'IX_FinancialEntitlements_RankID')
        EXEC(N'CREATE INDEX IX_FinancialEntitlements_RankID ON dbo.FinancialEntitlements(RankID)');
    IF OBJECT_ID('dbo.CK_FinancialEntitlements_KnownRank', 'C') IS NULL
        EXEC(N'ALTER TABLE dbo.FinancialEntitlements WITH CHECK ADD CONSTRAINT CK_FinancialEntitlements_KnownRank CHECK (RankID IS NULL OR (Amount > 0 AND EffectiveDate = CONVERT(date, EffectiveDate)))');
    IF OBJECT_ID('dbo.CK_SettlementItems_FinancialLink', 'C') IS NULL
        EXEC(N'ALTER TABLE dbo.SettlementItems WITH CHECK ADD CONSTRAINT CK_SettlementItems_FinancialLink CHECK (FinancialEntitlementID IS NULL OR (RetireeID IS NOT NULL AND ExecutedAt IS NOT NULL AND ExecutedByUserID IS NOT NULL))');

    COMMIT;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK;
    THROW;
END CATCH;
