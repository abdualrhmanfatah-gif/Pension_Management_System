/*
  Create missing baseline entitlements for retirees whose referral values have no
  correlated evidence of being changed by the legacy settlement import.
  Uses the current MinistryApprovalItems values. Does not reset or delete rows.
  Set @ActorUserID to an active operator before execution.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @ActorUserID int = NULL;
DECLARE @NowUtc datetime2(7) = SYSUTCDATETIME();
DECLARE @SettlementTableID int;
DECLARE @ApprovalTableID int;
DECLARE @EntitlementTableID int;
DECLARE @ActorName nvarchar(256);
DECLARE @ActorBranchID int;
DECLARE @CorrelationId uniqueidentifier = NEWID();

SELECT @SettlementTableID = TableID FROM dbo.SystemTables WHERE TableNameEn = N'SettlementItems';
SELECT @ApprovalTableID = TableID FROM dbo.SystemTables WHERE TableNameEn = N'MinistryApprovalItems';
SELECT @EntitlementTableID = TableID FROM dbo.SystemTables WHERE TableNameEn = N'FinancialEntitlements';
IF @SettlementTableID IS NULL OR @ApprovalTableID IS NULL OR @EntitlementTableID IS NULL
    THROW 51200, N'تعذر تحديد جداول التدقيق المطلوبة.', 1;
IF @ActorUserID IS NULL
    THROW 51201, N'حدد ActorUserID لمستخدم نشط قبل التشغيل.', 1;

SELECT @ActorName = FullName, @ActorBranchID = BranchID
FROM dbo.Users WHERE UserID = @ActorUserID AND IsDeleted = 0 AND IsActive = 1;
IF @ActorName IS NULL
    THROW 51202, N'المستخدم غير موجود أو غير نشط.', 1;

IF OBJECT_ID(N'tempdb..#UnaffectedBaselineTargets') IS NOT NULL DROP TABLE #UnaffectedBaselineTargets;
IF OBJECT_ID(N'tempdb..#UnaffectedBaselineCreated') IS NOT NULL DROP TABLE #UnaffectedBaselineCreated;
CREATE TABLE #UnaffectedBaselineTargets
(
    RetireeID int NOT NULL PRIMARY KEY,
    ApprovalItemID int NOT NULL,
    MilitaryNumber nvarchar(50) NULL,
    RankID int NOT NULL,
    Amount decimal(18,2) NOT NULL,
    RetirementDate date NOT NULL
);
CREATE TABLE #UnaffectedBaselineCreated
(
    RetireeID int NOT NULL PRIMARY KEY,
    EntitlementID int NOT NULL
);

BEGIN TRY
    BEGIN TRANSACTION;

    /* Serialize this one-time rebuild and prevent duplicate baseline inserts. */
    DECLARE @LockedEntitlementCount bigint;
    SELECT @LockedEntitlementCount = COUNT_BIG(*)
    FROM dbo.FinancialEntitlements WITH (TABLOCKX, HOLDLOCK);

    ;WITH PotentialLegacyChanges AS
    (
        SELECT DISTINCT si.RetireeID
        FROM dbo.AuditLogs sc
        JOIN dbo.SettlementItems si ON si.SettlementItemID = sc.RecordID
        JOIN dbo.AuditLogs aa ON aa.TableID = @ApprovalTableID
          AND aa.RecordID = si.ApprovalItemID
          AND aa.Action = N'Update'
          AND aa.CorrelationId = sc.CorrelationId
        WHERE sc.TableID = @SettlementTableID
          AND sc.Action = N'Create'
          AND ISJSON(sc.NewValues) = 1
          AND TRY_CONVERT(int, JSON_VALUE(sc.NewValues, '$.ApprovalItemID')) = si.ApprovalItemID
          AND si.RetireeID IS NOT NULL
          AND (ISJSON(aa.OldValues) <> 1 OR ISJSON(aa.NewValues) <> 1
               OR TRY_CONVERT(int, JSON_VALUE(aa.OldValues, '$.RankID')) IS NULL
               OR TRY_CONVERT(decimal(18,2), JSON_VALUE(aa.OldValues, '$.Salary')) IS NULL
               OR TRY_CONVERT(int, JSON_VALUE(aa.NewValues, '$.RankID')) IS NULL
               OR TRY_CONVERT(decimal(18,2), JSON_VALUE(aa.NewValues, '$.Salary')) IS NULL
               OR TRY_CONVERT(int, JSON_VALUE(aa.OldValues, '$.RankID')) <>
                  TRY_CONVERT(int, JSON_VALUE(aa.NewValues, '$.RankID'))
               OR TRY_CONVERT(decimal(18,2), JSON_VALUE(aa.OldValues, '$.Salary')) <>
                  TRY_CONVERT(decimal(18,2), JSON_VALUE(aa.NewValues, '$.Salary')))
    )
    INSERT #UnaffectedBaselineTargets (RetireeID, ApprovalItemID, MilitaryNumber, RankID, Amount, RetirementDate)
    SELECT r.RetireeID, ai.ApprovalItemID, r.MilitaryNumber, ai.RankID,
           ai.Salary, ai.RetirementDate
    FROM dbo.Retirees r WITH (UPDLOCK, HOLDLOCK)
    JOIN dbo.MinistryApprovalItems ai WITH (UPDLOCK, HOLDLOCK)
      ON ai.ApprovalItemID = r.ApprovalItemID AND ai.IsDeleted = 0 AND ai.IsProcessed = 1
    WHERE r.IsDeleted = 0
      AND r.ApprovalItemID IS NOT NULL
      AND ai.RankID IS NOT NULL
      AND ai.Salary > 0
      AND ai.RetirementDate IS NOT NULL
      AND NOT EXISTS (SELECT 1 FROM PotentialLegacyChanges p WHERE p.RetireeID = r.RetireeID)
      AND NOT EXISTS
          (SELECT 1 FROM dbo.FinancialEntitlements e
           WHERE e.RetireeID = r.RetireeID
             AND e.RankID = ai.RankID
             AND e.Amount = ai.Salary
             AND e.EffectiveDate = ai.RetirementDate);

    INSERT dbo.FinancialEntitlements
        (RetireeID, BatchID, RankID, Amount, EffectiveDate, EndDate, Notes, CreatedAt,
         UpdatedAt, IsDeleted, DeletedAt, DeletedByUserID)
    OUTPUT inserted.RetireeID, inserted.EntitlementID
      INTO #UnaffectedBaselineCreated (RetireeID, EntitlementID)
    SELECT t.RetireeID, NULL, t.RankID, t.Amount, t.RetirementDate, NULL,
           N'استحقاق أساسي من كشف الإحالة؛ معاش غير متأثر بالتسوية القديمة',
           @NowUtc, NULL, 0, NULL, NULL
    FROM #UnaffectedBaselineTargets t;

    INSERT dbo.AuditLogs
        (UserID, TableID, Action, RecordID, EntityKey, EntityDisplayName,
         OldValues, NewValues, CorrelationId, CreatedAt)
    SELECT @ActorUserID, @EntitlementTableID, N'CreateBaselineUnaffected',
           c.EntitlementID, c.EntitlementID,
           N'استحقاق أساسي ' + COALESCE(t.MilitaryNumber, N'غير متاح'), NULL,
           N'{"RetireeID":' + CONVERT(nvarchar(20),t.RetireeID) +
           N',"ApprovalItemID":' + CONVERT(nvarchar(20),t.ApprovalItemID) +
           N',"RankID":' + CONVERT(nvarchar(20),t.RankID) +
           N',"Amount":' + CONVERT(nvarchar(40),t.Amount) + N'}',
           @CorrelationId, @NowUtc
    FROM #UnaffectedBaselineCreated c
    JOIN #UnaffectedBaselineTargets t ON t.RetireeID = c.RetireeID;

    IF EXISTS (SELECT 1 FROM #UnaffectedBaselineCreated)
    BEGIN
        DECLARE @LockResult int;
        EXEC @LockResult = sys.sp_getapplock @Resource=N'PensionMS.ImmutableAudit.Append',
             @LockMode=N'Exclusive', @LockOwner=N'Transaction', @LockTimeout=15000;
        IF @LockResult < 0 THROW 51203, N'تعذر قفل سجل التدقيق؛ ألغيت المعاملة.', 1;

        DECLARE @PreviousHash varchar(128) =
            (SELECT TOP (1) Hash FROM dbo.ImmutableAuditLogs WITH (UPDLOCK,HOLDLOCK) ORDER BY Id DESC);
        SET @PreviousHash = COALESCE(@PreviousHash, 'GENESIS');

        DECLARE @NewValues varchar(max) =
            (SELECT c.EntitlementID, t.RetireeID, t.ApprovalItemID, t.RankID,
                    t.Amount, t.RetirementDate AS EffectiveDate
             FROM #UnaffectedBaselineCreated c
             JOIN #UnaffectedBaselineTargets t ON t.RetireeID = c.RetireeID
             ORDER BY t.RetireeID FOR JSON PATH);
        DECLARE @Timestamp varchar(40) = CONVERT(varchar(33), @NowUtc, 126) + 'Z';
        DECLARE @Payload varchar(max) = @PreviousHash + '|' + CONVERT(varchar(12),@ActorUserID) +
            '|CreateBaselineUnaffected|FinancialEntitlements|0|' + @Timestamp + '||' + @NewValues;
        DECLARE @Hash varchar(128) = LOWER(CONVERT(varchar(64),
            HASHBYTES('SHA2_256', CONVERT(varbinary(max),@Payload)), 2));

        INSERT dbo.ImmutableAuditLogs
            (ActorId, ActorName, Action, EntityType, EntityId, OldValues, NewValues,
             BranchId, IpAddress, Hash, PreviousHash, CorrelationId, CreatedAt)
        VALUES
            (@ActorUserID, @ActorName, N'CreateBaselineUnaffected', N'FinancialEntitlements', 0,
             NULL, @NewValues, @ActorBranchID, NULL, @Hash, @PreviousHash, @CorrelationId, @NowUtc);
    END;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;

SELECT
    (SELECT COUNT_BIG(*) FROM #UnaffectedBaselineTargets) AS TargetCount,
    (SELECT COUNT_BIG(*) FROM #UnaffectedBaselineCreated) AS CreatedCount,
    @LockedEntitlementCount AS EntitlementsBeforeInsert;

SELECT t.RetireeID, t.ApprovalItemID, t.MilitaryNumber, t.RankID, t.Amount,
       t.RetirementDate, c.EntitlementID
FROM #UnaffectedBaselineTargets t
JOIN #UnaffectedBaselineCreated c ON c.RetireeID = t.RetireeID
ORDER BY t.RetireeID;
