/*
  Reset FinancialEntitlements, then repair legacy-corrupted settlement items proved
  by correlated AuditLogs. Run against the intended database with an active operator's UserID.
  Default run repairs eligible rows. Set @Apply = 0 for validation only.

  The settlement execution columns are deliberately never updated here. Execute
  repaired items later through SettlementService.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Apply bit = 1;
DECLARE @ActorUserID int = NULL;
DECLARE @NowUtc datetime2(7) = SYSUTCDATETIME();
DECLARE @ApprovalTableID int;
DECLARE @EntitlementTableID int;
DECLARE @ActorName nvarchar(256);
DECLARE @ActorBranchID int;
DECLARE @ResetCorrelationId uniqueidentifier = NEWID();

SELECT @ApprovalTableID = TableID FROM dbo.SystemTables WHERE TableNameEn = N'MinistryApprovalItems';
SELECT @EntitlementTableID = TableID FROM dbo.SystemTables WHERE TableNameEn = N'FinancialEntitlements';
IF @ApprovalTableID IS NULL OR @EntitlementTableID IS NULL
    THROW 51000, N'تعذر تحديد جداول التدقيق المطلوبة؛ لم ينفذ التصحيح.', 1;
IF @ActorUserID IS NULL
    THROW 51001, N'حدد ActorUserID لمستخدم نشط قبل التشغيل.', 1;
SELECT @ActorName = FullName, @ActorBranchID = BranchID
FROM dbo.Users WHERE UserID = @ActorUserID AND IsDeleted = 0 AND IsActive = 1;
IF @ActorName IS NULL
    THROW 51002, N'المستخدم المنفذ غير موجود أو غير نشط؛ لم ينفذ التصحيح.', 1;

IF OBJECT_ID(N'tempdb..#Repair') IS NOT NULL DROP TABLE #Repair;
IF OBJECT_ID(N'tempdb..#Baseline') IS NOT NULL DROP TABLE #Baseline;
IF OBJECT_ID(N'tempdb..#DeletedEntitlements') IS NOT NULL DROP TABLE #DeletedEntitlements;

CREATE TABLE #Repair
(
    SettlementItemID int NOT NULL PRIMARY KEY,
    ApprovalItemID int NOT NULL,
    RetireeID int NOT NULL,
    MilitaryNumber nvarchar(50) NULL,
    InvalidEntitlementID int NULL,
    OriginalRankID int NULL,
    OriginalSalary decimal(18,2) NULL,
    RetirementDate date NULL,
    CorruptedRankID int NULL,
    CorruptedSalary decimal(18,2) NULL,
    CorrelationId uniqueidentifier NULL,
    Reason nvarchar(500) NULL
);
CREATE TABLE #Baseline
(
    RetireeID int NOT NULL PRIMARY KEY,
    EntitlementID int NOT NULL
);
CREATE TABLE #DeletedEntitlements
(
    EntitlementID int NOT NULL PRIMARY KEY,
    RetireeID int NOT NULL,
    BatchID int NULL,
    RankID int NULL,
    Amount decimal(18,2) NOT NULL,
    EffectiveDate datetime2(7) NOT NULL,
    EndDate datetime2(7) NULL,
    Notes nvarchar(max) NULL,
    CreatedAt datetime2(7) NOT NULL,
    UpdatedAt datetime2(7) NULL,
    IsDeleted bit NOT NULL,
    DeletedAt datetime2(7) NULL,
    DeletedByUserID int NULL
);

/* A specific settlement Create and approval Update must share one correlation ID.
   The bad entitlement must also have a Create audit in that operation, identifying
   the same retiree and matching its current active row. */
;WITH SettlementCreates AS
(
    SELECT si.SettlementItemID, si.ApprovalItemID, si.RetireeID,
           COALESCE(si.MilitaryNumber, r.MilitaryNumber) AS MilitaryNumber,
           a.CorrelationId, a.LogID,
           ROW_NUMBER() OVER (PARTITION BY si.SettlementItemID ORDER BY a.LogID DESC) AS CreateRow,
           COUNT(a.LogID) OVER (PARTITION BY si.SettlementItemID) AS CreateCount
    FROM dbo.SettlementItems si
    LEFT JOIN dbo.Retirees r ON r.RetireeID = si.RetireeID AND r.IsDeleted = 0
    LEFT JOIN dbo.AuditLogs a ON a.RecordID = si.SettlementItemID AND a.Action = N'Create'
      AND ISJSON(a.NewValues) = 1
      AND TRY_CONVERT(int, JSON_VALUE(a.NewValues, '$.ApprovalItemID')) = si.ApprovalItemID
    WHERE si.IsDeleted = 0 AND si.ApprovalItemID IS NOT NULL
      AND si.RetireeID IS NOT NULL AND si.ExecutedAt IS NULL
      AND si.ExecutedByUserID IS NULL AND si.FinancialEntitlementID IS NULL
), ApprovalChanges AS
(
    SELECT sc.SettlementItemID, sc.ApprovalItemID, sc.RetireeID, sc.MilitaryNumber,
           sc.CorrelationId, sc.CreateRow, sc.CreateCount,
           a.LogID AS ApprovalLogID, a.OldValues, a.NewValues,
           TRY_CONVERT(int, JSON_VALUE(a.OldValues, '$.RankID')) AS OriginalRankID,
           TRY_CONVERT(decimal(18,2), JSON_VALUE(a.OldValues, '$.Salary')) AS OriginalSalary,
           TRY_CONVERT(int, JSON_VALUE(a.NewValues, '$.RankID')) AS CorruptedRankID,
           TRY_CONVERT(decimal(18,2), JSON_VALUE(a.NewValues, '$.Salary')) AS CorruptedSalary,
           ROW_NUMBER() OVER (PARTITION BY sc.SettlementItemID, sc.CorrelationId ORDER BY a.LogID DESC) AS ApprovalRow,
           COUNT(a.LogID) OVER (PARTITION BY sc.SettlementItemID, sc.CorrelationId) AS ApprovalChangeCount
    FROM SettlementCreates sc
    LEFT JOIN dbo.AuditLogs a ON a.TableID = @ApprovalTableID
      AND a.RecordID = sc.ApprovalItemID AND a.Action = N'Update'
      AND a.CorrelationId = sc.CorrelationId
), Evidence AS
(
    SELECT ac.*,
           ai.RetirementDate, ai.RankID AS CurrentRankID, ai.Salary AS CurrentSalary,
           ai.IsProcessed, r.ApprovalItemID AS RetireeApprovalItemID,
           entitlement.EntitlementID, entitlement.Amount AS InvalidAmount,
           entitlement.MatchingCount AS EntitlementCreateCount,
           r.RetireeID AS ExistingRetireeID
    FROM ApprovalChanges ac
    LEFT JOIN dbo.MinistryApprovalItems ai ON ai.ApprovalItemID = ac.ApprovalItemID AND ai.IsDeleted = 0
    LEFT JOIN dbo.Retirees r ON r.RetireeID = ac.RetireeID AND r.IsDeleted = 0
    OUTER APPLY
    (
        SELECT TOP (1) fe.EntitlementID, fe.Amount, COUNT(*) OVER() AS MatchingCount
        FROM dbo.AuditLogs ea
        JOIN dbo.FinancialEntitlements fe ON fe.EntitlementID = ea.RecordID
        WHERE ea.TableID = @EntitlementTableID AND ea.Action = N'Create'
          AND ea.CorrelationId = ac.CorrelationId AND ISJSON(ea.NewValues) = 1
          AND TRY_CONVERT(int, JSON_VALUE(ea.NewValues, '$.RetireeID')) = ac.RetireeID
          AND TRY_CONVERT(decimal(18,2), JSON_VALUE(ea.NewValues, '$.Amount')) = ac.CorruptedSalary
          AND fe.RetireeID = ac.RetireeID AND fe.Amount = ac.CorruptedSalary AND fe.IsDeleted = 0
          AND (TRY_CONVERT(int, JSON_VALUE(ea.NewValues, '$.RankID')) = fe.RankID
               OR (JSON_VALUE(ea.NewValues, '$.RankID') IS NULL AND fe.RankID IS NULL))
        ORDER BY fe.EntitlementID DESC
    ) entitlement
)
INSERT #Repair
    (SettlementItemID, ApprovalItemID, RetireeID, MilitaryNumber, InvalidEntitlementID,
     OriginalRankID, OriginalSalary, RetirementDate, CorruptedRankID, CorruptedSalary,
     CorrelationId, Reason)
    SELECT ev.SettlementItemID, ev.ApprovalItemID, ev.RetireeID, ev.MilitaryNumber, ev.EntitlementID,
       ev.OriginalRankID, ev.OriginalSalary, ev.RetirementDate, ev.CorruptedRankID, ev.CorruptedSalary,
       ev.CorrelationId,
       CASE
         WHEN ev.CreateCount <> 1 THEN N'دليل إنشاء بند التسوية مكرر أو ملتبس.'
         WHEN ev.ApprovalChangeCount <> 1 THEN N'لا يوجد تعديل إحالة وحيد في CorrelationId نفسه.'
         WHEN ISJSON(ev.OldValues) <> 1 OR ISJSON(ev.NewValues) <> 1
              OR ev.OriginalRankID IS NULL OR ev.OriginalSalary IS NULL
              OR ev.CorruptedRankID IS NULL OR ev.CorruptedSalary IS NULL
           THEN N'قيم التدقيق السابقة أو الجديدة ناقصة أو غير صالحة.'
         WHEN ev.ExistingRetireeID IS NULL OR ev.RetirementDate IS NULL
           THEN N'المتقاعد أو تاريخ التقاعد غير متاح.'
         WHEN ev.RetireeApprovalItemID IS NULL OR ev.RetireeApprovalItemID <> ev.ApprovalItemID OR ev.IsProcessed <> 1
           THEN N'ارتباط المتقاعد بكشف الإحالة أو حالة معالجة الكشف لا تطابق.'
         WHEN ev.CurrentRankID IS NULL OR ev.CurrentRankID <> ev.CorruptedRankID
              OR ev.CurrentSalary IS NULL OR ev.CurrentSalary <> ev.CorruptedSalary
           THEN N'القيم الحالية لكشف الإحالة لا تطابق أثر التدقيق.'
         WHEN ev.EntitlementCreateCount IS NULL OR ev.EntitlementCreateCount <> 1
           THEN N'لا يوجد استحقاق خاطئ وحيد مطابق لسجل الإنشاء المرتبط.'
         ELSE NULL
       END
FROM Evidence ev
WHERE ev.CreateRow = 1 AND (ev.ApprovalRow = 1 OR ev.ApprovalLogID IS NULL);

/* Duplicate evidence rows are ambiguous; never choose one arbitrarily. */
UPDATE x SET Reason = COALESCE(x.Reason, N'تكررت أدلة التدقيق للبند؛ يلزم فحص يدوي.')
FROM #Repair x
WHERE EXISTS (SELECT 1 FROM #Repair y WHERE y.SettlementItemID = x.SettlementItemID
              AND y.CorrelationId <> x.CorrelationId);
UPDATE x SET Reason = COALESCE(x.Reason, N'للمتقاعد أكثر من بند مرشح؛ يلزم فحص يدوي.')
FROM #Repair x
WHERE EXISTS (SELECT 1 FROM #Repair y WHERE y.RetireeID = x.RetireeID
              AND y.SettlementItemID <> x.SettlementItemID);

IF @Apply = 0
BEGIN
    SELECT SettlementItemID, ApprovalItemID, RetireeID, MilitaryNumber,
           OriginalRankID, OriginalSalary, RetirementDate, InvalidEntitlementID,
           CorrelationId, CASE WHEN Reason IS NULL THEN N'مؤكد وجاهز للتصحيح' ELSE Reason END AS Result
    FROM #Repair ORDER BY SettlementItemID;
    RETURN;
END;

IF NOT EXISTS (SELECT 1 FROM #Repair WHERE Reason IS NULL)
BEGIN
    SELECT SettlementItemID, ApprovalItemID, RetireeID, MilitaryNumber,
           CorrelationId, Reason AS Result
    FROM #Repair ORDER BY SettlementItemID;
    RETURN;
END;

BEGIN TRY
    BEGIN TRANSACTION;

    DECLARE @LockResult int, @RetireeID int, @Resource nvarchar(255);
    DECLARE locks CURSOR LOCAL FAST_FORWARD FOR
        SELECT DISTINCT RetireeID FROM #Repair WHERE Reason IS NULL ORDER BY RetireeID;
    OPEN locks;
    FETCH NEXT FROM locks INTO @RetireeID;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        SET @Resource = N'PensionMS:Entitlements:' + CONVERT(nvarchar(20), @RetireeID);
        EXEC @LockResult = sys.sp_getapplock @Resource=@Resource, @LockMode=N'Exclusive',
             @LockOwner=N'Transaction', @LockTimeout=30000;
        IF @LockResult < 0 THROW 51004, N'تعذر قفل استحقاقات متقاعد؛ ألغيت المعاملة.', 1;
        FETCH NEXT FROM locks INTO @RetireeID;
    END;
    CLOSE locks; DEALLOCATE locks;

    /* Full reset requested. Preserve executed settlement links: FK restricts deletion. */
    DECLARE @LockedEntitlementCount bigint;
    SELECT @LockedEntitlementCount = COUNT_BIG(*)
    FROM dbo.FinancialEntitlements WITH (TABLOCKX, HOLDLOCK);
    IF EXISTS
    (
        SELECT 1 FROM dbo.SettlementItems WITH (UPDLOCK, HOLDLOCK)
        WHERE FinancialEntitlementID IS NOT NULL
    )
        THROW 51006, N'تعذر تصفير الاستحقاقات: توجد تسويات مرتبطة بها. لم ينفذ أي حذف.', 1;

    /* Recheck pending state and evidence under locks before writing. */
    IF EXISTS
    (
        SELECT 1 FROM #Repair x
        JOIN dbo.SettlementItems si WITH (UPDLOCK, HOLDLOCK) ON si.SettlementItemID = x.SettlementItemID
        JOIN dbo.MinistryApprovalItems ai WITH (UPDLOCK, HOLDLOCK) ON ai.ApprovalItemID = x.ApprovalItemID
        JOIN dbo.FinancialEntitlements e WITH (UPDLOCK, HOLDLOCK) ON e.EntitlementID = x.InvalidEntitlementID
        WHERE x.Reason IS NULL AND
          (si.IsDeleted = 1 OR si.ExecutedAt IS NOT NULL OR si.ExecutedByUserID IS NOT NULL
           OR si.FinancialEntitlementID IS NOT NULL OR si.RetireeID <> x.RetireeID
           OR ai.IsDeleted = 1 OR ai.IsProcessed <> 1 OR ai.RankID IS NULL OR ai.RankID <> x.CorruptedRankID
           OR ai.Salary IS NULL OR ai.Salary <> x.CorruptedSalary
           OR e.IsDeleted = 1 OR e.RetireeID <> x.RetireeID OR e.Amount <> x.CorruptedSalary
           OR NOT EXISTS (SELECT 1 FROM dbo.Retirees r WITH (UPDLOCK,HOLDLOCK)
                          WHERE r.RetireeID=x.RetireeID AND r.ApprovalItemID=x.ApprovalItemID AND r.IsDeleted=0))
    )
        THROW 51003, N'تغيرت حالة سجل بعد اكتشافه؛ ألغيت المعاملة كاملة.', 1;

    DELETE FROM dbo.FinancialEntitlements
    OUTPUT deleted.EntitlementID, deleted.RetireeID, deleted.BatchID, deleted.RankID,
           deleted.Amount, deleted.EffectiveDate, deleted.EndDate, deleted.Notes,
           deleted.CreatedAt, deleted.UpdatedAt, deleted.IsDeleted, deleted.DeletedAt,
           deleted.DeletedByUserID
    INTO #DeletedEntitlements
        (EntitlementID, RetireeID, BatchID, RankID, Amount, EffectiveDate, EndDate,
         Notes, CreatedAt, UpdatedAt, IsDeleted, DeletedAt, DeletedByUserID);
    IF @LockedEntitlementCount <> (SELECT COUNT_BIG(*) FROM #DeletedEntitlements)
        THROW 51008, N'عدد الاستحقاقات المحذوفة لا يطابق العدد المقفول؛ ألغيت المعاملة.', 1;

    UPDATE ai SET RankID=x.OriginalRankID, Salary=x.OriginalSalary
    FROM dbo.MinistryApprovalItems ai JOIN #Repair x ON x.ApprovalItemID=ai.ApprovalItemID
    WHERE x.Reason IS NULL;

    INSERT dbo.FinancialEntitlements
        (RetireeID, BatchID, RankID, Amount, EffectiveDate, EndDate, Notes, CreatedAt,
         UpdatedAt, IsDeleted, DeletedAt, DeletedByUserID)
    OUTPUT inserted.RetireeID, inserted.EntitlementID INTO #Baseline(RetireeID, EntitlementID)
    SELECT x.RetireeID, NULL, x.OriginalRankID, x.OriginalSalary, x.RetirementDate, NULL,
           N'استحقاق أساسي مستعاد من تدقيق كشف الإحالة؛ تصحيح تسوية قديمة ' + CONVERT(nvarchar(20), x.SettlementItemID),
           @NowUtc, NULL, 0, NULL, NULL
    FROM #Repair x WHERE x.Reason IS NULL;

    /* Record each removed entitlement and each source repair. */
    INSERT dbo.AuditLogs
        (UserID, TableID, Action, RecordID, EntityKey, EntityDisplayName, OldValues, NewValues, CorrelationId, CreatedAt)
    SELECT @ActorUserID, @EntitlementTableID, N'ResetDelete', d.EntitlementID, d.EntitlementID,
           N'تصفير الاستحقاقات المالية',
           (SELECT d.EntitlementID, d.RetireeID, d.BatchID, d.RankID, d.Amount, d.EffectiveDate,
                   d.EndDate, d.Notes, d.CreatedAt, d.UpdatedAt, d.IsDeleted, d.DeletedAt, d.DeletedByUserID
            FOR JSON PATH, WITHOUT_ARRAY_WRAPPER, INCLUDE_NULL_VALUES),
           N'{"Deleted":true}', @ResetCorrelationId, @NowUtc
    FROM #DeletedEntitlements d;

    INSERT dbo.AuditLogs
        (UserID, TableID, Action, RecordID, EntityKey, EntityDisplayName, OldValues, NewValues, CorrelationId, CreatedAt)
    SELECT @ActorUserID, @ApprovalTableID, N'RepairRestoreApproval', x.ApprovalItemID, x.ApprovalItemID,
           N'تصحيح كشف إحالة ' + COALESCE(x.MilitaryNumber,N'غير متاح'),
           N'{"RankID":' + CONVERT(nvarchar(20),x.CorruptedRankID) + N',"Salary":' + CONVERT(nvarchar(40),x.CorruptedSalary) + N'}',
           N'{"RankID":' + CONVERT(nvarchar(20),x.OriginalRankID) + N',"Salary":' + CONVERT(nvarchar(40),x.OriginalSalary) + N'}',
           x.CorrelationId, @NowUtc
    FROM #Repair x WHERE x.Reason IS NULL;

    INSERT dbo.AuditLogs
        (UserID, TableID, Action, RecordID, EntityKey, EntityDisplayName, OldValues, NewValues, CorrelationId, CreatedAt)
    SELECT @ActorUserID, @EntitlementTableID, N'RepairCreateBaseline', b.EntitlementID, b.EntitlementID,
           N'إنشاء استحقاق أساسي ' + COALESCE(x.MilitaryNumber,N'غير متاح'), NULL,
           N'{"RetireeID":' + CONVERT(nvarchar(20),x.RetireeID) + N',"RankID":' + CONVERT(nvarchar(20),x.OriginalRankID) +
           N',"Amount":' + CONVERT(nvarchar(40),x.OriginalSalary) + N'}', x.CorrelationId, @NowUtc
    FROM #Repair x JOIN #Baseline b ON b.RetireeID=x.RetireeID
    WHERE x.Reason IS NULL;

    EXEC @LockResult = sys.sp_getapplock @Resource=N'PensionMS.ImmutableAudit.Append',
         @LockMode=N'Exclusive', @LockOwner=N'Transaction', @LockTimeout=15000;
    IF @LockResult < 0 THROW 51005, N'تعذر قفل سجل التدقيق المقاوم للتعديل؛ ألغيت المعاملة.', 1;

    DECLARE @PreviousHash varchar(128) = (SELECT TOP(1) Hash FROM dbo.ImmutableAuditLogs WITH (UPDLOCK,HOLDLOCK) ORDER BY Id DESC);
    SET @PreviousHash=COALESCE(@PreviousHash,'GENESIS');
    DECLARE @sid int, @bad int, @new int, @oldRank int, @newRank int,
            @oldSalary decimal(18,2), @newSalary decimal(18,2), @corr uniqueidentifier,
            @timestamp varchar(40), @old varchar(max), @newValues varchar(max), @payload varchar(max), @hash varchar(128);
    DECLARE auditRows CURSOR LOCAL FAST_FORWARD FOR
        SELECT x.SettlementItemID,x.InvalidEntitlementID,
               b.EntitlementID,x.CorruptedRankID,x.OriginalRankID,x.CorruptedSalary,x.OriginalSalary,x.CorrelationId
        FROM #Repair x JOIN #Baseline b ON b.RetireeID=x.RetireeID
        WHERE x.Reason IS NULL ORDER BY x.SettlementItemID;
    OPEN auditRows;
    FETCH NEXT FROM auditRows INTO @sid,@bad,@new,@oldRank,@newRank,@oldSalary,@newSalary,@corr;
    WHILE @@FETCH_STATUS=0
    BEGIN
        SET @timestamp=CONVERT(varchar(33),@NowUtc,126)+'Z';
        SET @old='{"ApprovalItem":{"RankID":'+CONVERT(varchar(20),@oldRank)+',"Salary":'+CONVERT(varchar(40),@oldSalary)+
                 '},"InvalidEntitlement":{"EntitlementID":'+CONVERT(varchar(20),@bad)+'}}';
        SET @newValues='{"ApprovalItem":{"RankID":'+CONVERT(varchar(20),@newRank)+',"Salary":'+CONVERT(varchar(40),@newSalary)+
                 '},"InvalidEntitlement":{"EntitlementID":'+CONVERT(varchar(20),@bad)+',"Deleted":true},"BaselineEntitlement":{"EntitlementID":'+
                 CONVERT(varchar(20),@new)+'},"SettlementItem":{"SettlementItemID":'+CONVERT(varchar(20),@sid)+
                 ',"ExecutedAt":null,"ExecutedByUserID":null,"FinancialEntitlementID":null}}';
        SET @payload=@PreviousHash+'|'+CONVERT(varchar(12),@ActorUserID)+'|RepairLegacySettlement|SettlementItem|'+
                 CONVERT(varchar(12),@sid)+'|'+@timestamp+'|'+@old+'|'+@newValues;
        SET @hash=LOWER(CONVERT(varchar(64),HASHBYTES('SHA2_256',CONVERT(varbinary(max),@payload)),2));
        INSERT dbo.ImmutableAuditLogs
          (ActorId,ActorName,Action,EntityType,EntityId,OldValues,NewValues,BranchId,IpAddress,Hash,PreviousHash,CorrelationId,CreatedAt)
        VALUES (@ActorUserID,@ActorName,N'RepairLegacySettlement',N'SettlementItem',@sid,@old,@newValues,
                @ActorBranchID,NULL,@hash,@PreviousHash,@corr,@NowUtc);
        SET @PreviousHash=@hash;
        FETCH NEXT FROM auditRows INTO @sid,@bad,@new,@oldRank,@newRank,@oldSalary,@newSalary,@corr;
    END;
    CLOSE auditRows; DEALLOCATE auditRows;

    /* Immutable summary for the table reset; row-level before-values are in AuditLogs. */
    DECLARE @ResetOldValues varchar(max) = '{"DeletedEntitlementCount":' +
        CONVERT(varchar(20),(SELECT COUNT(*) FROM #DeletedEntitlements)) + '}';
    DECLARE @ResetNewValues varchar(max) = '{"ClearedBeforeRebuild":true,"RebuiltAffectedBaselines":' +
        CONVERT(varchar(20),(SELECT COUNT(*) FROM #Baseline)) + '}';
    SET @timestamp=CONVERT(varchar(33),@NowUtc,126)+'Z';
    SET @payload=@PreviousHash+'|'+CONVERT(varchar(12),@ActorUserID)+'|ResetFinancialEntitlements|FinancialEntitlements|0|'+
        @timestamp+'|'+@ResetOldValues+'|'+@ResetNewValues;
    SET @hash=LOWER(CONVERT(varchar(64),HASHBYTES('SHA2_256',CONVERT(varbinary(max),@payload)),2));
    INSERT dbo.ImmutableAuditLogs
      (ActorId,ActorName,Action,EntityType,EntityId,OldValues,NewValues,BranchId,IpAddress,Hash,PreviousHash,CorrelationId,CreatedAt)
    VALUES (@ActorUserID,@ActorName,N'ResetFinancialEntitlements',N'FinancialEntitlements',0,
            @ResetOldValues,@ResetNewValues,@ActorBranchID,NULL,@hash,@PreviousHash,@ResetCorrelationId,@NowUtc);

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF CURSOR_STATUS('local','locks') >= 0 BEGIN CLOSE locks; DEALLOCATE locks; END;
    IF CURSOR_STATUS('local','auditRows') >= 0 BEGIN CLOSE auditRows; DEALLOCATE auditRows; END;
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;

SELECT SettlementItemID, ApprovalItemID, RetireeID, MilitaryNumber,
       OriginalRankID, OriginalSalary, RetirementDate, InvalidEntitlementID,
       CorrelationId, CASE WHEN Reason IS NULL THEN N'تم التصحيح؛ بند التسوية ما زال معلقًا' ELSE Reason END AS Result
FROM #Repair ORDER BY SettlementItemID;
