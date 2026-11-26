/*
  Return only the four reported executions to pending and soft-delete their linked
  entitlements. Set @ActorUserID before running against the intended database.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @ActorUserID int = NULL;
DECLARE @NowUtc datetime2(7) = SYSUTCDATETIME();
DECLARE @SettlementTableID int;
DECLARE @EntitlementTableID int;
DECLARE @ActorName nvarchar(256);
DECLARE @ActorBranchID int;
DECLARE @CorrelationId uniqueidentifier = NEWID();

SELECT @SettlementTableID = TableID FROM dbo.SystemTables WHERE TableNameEn = N'SettlementItems';
SELECT @EntitlementTableID = TableID FROM dbo.SystemTables WHERE TableNameEn = N'FinancialEntitlements';
IF @SettlementTableID IS NULL OR @EntitlementTableID IS NULL
    THROW 51100, N'تعذر تحديد جداول التدقيق.', 1;
IF @ActorUserID IS NULL
    THROW 51101, N'حدد ActorUserID لمستخدم نشط قبل التشغيل.', 1;

SELECT @ActorName = FullName, @ActorBranchID = BranchID
FROM dbo.Users WHERE UserID = @ActorUserID AND IsDeleted = 0 AND IsActive = 1;
IF @ActorName IS NULL
    THROW 51102, N'المستخدم غير موجود أو غير نشط.', 1;

CREATE TABLE #Targets
(
    SettlementItemID int NOT NULL PRIMARY KEY,
    RetireeID int NOT NULL,
    EntitlementID int NOT NULL
);
INSERT #Targets VALUES
    (4866, 6988, 13871),
    (4868, 6989, 13873),
    (5659, 6990, 13875),
    (5753, 6981, 13877);

CREATE TABLE #Rows
(
    SettlementItemID int NOT NULL PRIMARY KEY,
    RetireeID int NOT NULL,
    EntitlementID int NOT NULL,
    ExecutedAt datetime2(7) NOT NULL,
    ExecutedByUserID int NOT NULL,
    Amount decimal(18,2) NOT NULL,
    RankID int NULL
);

BEGIN TRY
    BEGIN TRANSACTION;

    INSERT #Rows (SettlementItemID, RetireeID, EntitlementID, ExecutedAt, ExecutedByUserID, Amount, RankID)
    SELECT s.SettlementItemID, s.RetireeID, s.FinancialEntitlementID,
           s.ExecutedAt, s.ExecutedByUserID, e.Amount, e.RankID
    FROM #Targets t
    JOIN dbo.SettlementItems s WITH (UPDLOCK, HOLDLOCK)
      ON s.SettlementItemID = t.SettlementItemID
     AND s.RetireeID = t.RetireeID
     AND s.FinancialEntitlementID = t.EntitlementID
    JOIN dbo.FinancialEntitlements e WITH (UPDLOCK, HOLDLOCK)
      ON e.EntitlementID = t.EntitlementID AND e.RetireeID = t.RetireeID
    WHERE s.IsDeleted = 0 AND s.ExecutedAt IS NOT NULL AND s.ExecutedByUserID IS NOT NULL
      AND e.IsDeleted = 0;

    IF (SELECT COUNT(*) FROM #Rows) <> 4
        THROW 51103, N'المعرفات أو حالة أحد السجلات تغيرت؛ لم يُنفذ أي تعديل.', 1;

    UPDATE e
    SET IsDeleted = 1, DeletedAt = @NowUtc, DeletedByUserID = @ActorUserID
    FROM dbo.FinancialEntitlements e
    JOIN #Rows r ON r.EntitlementID = e.EntitlementID
    WHERE e.IsDeleted = 0;
    IF @@ROWCOUNT <> 4 THROW 51104, N'تعذر تعطيل الاستحقاقات الأربعة؛ ألغيت المعاملة.', 1;

    UPDATE s
    SET FinancialEntitlementID = NULL, ExecutedAt = NULL, ExecutedByUserID = NULL,
        UpdatedAt = @NowUtc, UpdatedByUserID = @ActorUserID
    FROM dbo.SettlementItems s
    JOIN #Rows r ON r.SettlementItemID = s.SettlementItemID
    WHERE s.FinancialEntitlementID = r.EntitlementID
      AND s.ExecutedAt = r.ExecutedAt AND s.ExecutedByUserID = r.ExecutedByUserID
      AND s.IsDeleted = 0;
    IF @@ROWCOUNT <> 4 THROW 51105, N'تعذر إعادة التسويات الأربع إلى معلقة؛ ألغيت المعاملة.', 1;

    INSERT dbo.AuditLogs
        (UserID, TableID, Action, RecordID, EntityKey, EntityDisplayName, OldValues, NewValues, CorrelationId, CreatedAt)
    SELECT @ActorUserID, @EntitlementTableID, N'RollbackSettlementExecution', r.EntitlementID,
           r.EntitlementID, N'تعطيل استحقاق تنفيذ التسوية',
           N'{"IsDeleted":false}', N'{"IsDeleted":true}', @CorrelationId, @NowUtc
    FROM #Rows r;

    INSERT dbo.AuditLogs
        (UserID, TableID, Action, RecordID, EntityKey, EntityDisplayName, OldValues, NewValues, CorrelationId, CreatedAt)
    SELECT @ActorUserID, @SettlementTableID, N'ReturnSettlementToPending', r.SettlementItemID,
           r.SettlementItemID, N'إعادة التسوية إلى معلقة',
           N'{"FinancialEntitlementID":' + CONVERT(nvarchar(20),r.EntitlementID) +
           N',"ExecutedAt":"' + CONVERT(nvarchar(33),r.ExecutedAt,126) +
           N'Z","ExecutedByUserID":' + CONVERT(nvarchar(20),r.ExecutedByUserID) + N'}',
           N'{"FinancialEntitlementID":null,"ExecutedAt":null,"ExecutedByUserID":null}',
           @CorrelationId, @NowUtc
    FROM #Rows r;

    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock @Resource=N'PensionMS.ImmutableAudit.Append',
         @LockMode=N'Exclusive', @LockOwner=N'Transaction', @LockTimeout=15000;
    IF @LockResult < 0 THROW 51106, N'تعذر قفل سجل التدقيق؛ ألغيت المعاملة.', 1;

    DECLARE @PreviousHash varchar(128) =
        (SELECT TOP (1) Hash FROM dbo.ImmutableAuditLogs WITH (UPDLOCK,HOLDLOCK) ORDER BY Id DESC);
    SET @PreviousHash = COALESCE(@PreviousHash, 'GENESIS');

    DECLARE @OldValues varchar(max) =
        (SELECT SettlementItemID, RetireeID, EntitlementID AS FinancialEntitlementID,
                ExecutedAt, ExecutedByUserID FROM #Rows ORDER BY SettlementItemID FOR JSON PATH);
    DECLARE @NewValues varchar(max) =
        (SELECT SettlementItemID, RetireeID, EntitlementID AS FinancialEntitlementID,
                CAST(NULL AS datetime2(7)) AS ExecutedAt,
                CAST(NULL AS int) AS ExecutedByUserID, CAST(1 AS bit) AS EntitlementDeleted
         FROM #Rows ORDER BY SettlementItemID FOR JSON PATH, INCLUDE_NULL_VALUES);
    DECLARE @Timestamp varchar(40) = CONVERT(varchar(33), @NowUtc, 126) + 'Z';
    DECLARE @Payload varchar(max) = @PreviousHash + '|' + CONVERT(varchar(12),@ActorUserID) +
        '|RollbackSettlementExecutionBatch|SettlementItem|0|' + @Timestamp + '|' +
        @OldValues + '|' + @NewValues;
    DECLARE @Hash varchar(128) = LOWER(CONVERT(varchar(64),
        HASHBYTES('SHA2_256', CONVERT(varbinary(max),@Payload)), 2));

    INSERT dbo.ImmutableAuditLogs
        (ActorId, ActorName, Action, EntityType, EntityId, OldValues, NewValues,
         BranchId, IpAddress, Hash, PreviousHash, CorrelationId, CreatedAt)
    VALUES
        (@ActorUserID, @ActorName, N'RollbackSettlementExecutionBatch', N'SettlementItem', 0,
         @OldValues, @NewValues, @ActorBranchID, NULL, @Hash, @PreviousHash, @CorrelationId, @NowUtc);

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;

SELECT s.SettlementItemID, s.RetireeID, s.FinancialEntitlementID,
       s.ExecutedAt, s.ExecutedByUserID, e.IsDeleted AS EntitlementIsDeleted
FROM #Targets t
JOIN dbo.SettlementItems s ON s.SettlementItemID = t.SettlementItemID
JOIN dbo.FinancialEntitlements e ON e.EntitlementID = t.EntitlementID
ORDER BY s.SettlementItemID;
