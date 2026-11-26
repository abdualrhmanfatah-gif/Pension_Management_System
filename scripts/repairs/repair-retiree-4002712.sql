/*
  Target database: PensionManagementDB
  Scope: military number 4002712 only.

  Set @Apply = 1 only after review. @Apply = 0 validates all safeguards then rolls back.
  The script preserves the pending SettlementItem 5753. Execute it later through the system,
  so its entitlement effective date is the actual execution date.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Apply bit = 0;
DECLARE @ActorUserID int = NULL; -- Required: active user who authorizes/runs correction.

DECLARE @ApprovalItemID int = 9108;
DECLARE @RetireeID int = 6981;
DECLARE @SettlementItemID int = 5753;
DECLARE @InvalidEntitlementID int = 13862;
DECLARE @MilitaryNumber nvarchar(50) = N'4002712';
DECLARE @CorrelationId uniqueidentifier = NEWID();
DECLARE @NowUtc datetime2(7) = SYSUTCDATETIME();
DECLARE @ActorName nvarchar(256);
DECLARE @ActorBranchID int;
DECLARE @NewBaselineEntitlementID int;
DECLARE @PreviousHash varchar(128);
DECLARE @Hash varchar(128);
DECLARE @TimestampText varchar(40);
DECLARE @Payload varchar(max);

IF @ActorUserID IS NULL
    THROW 51000, N'حدد ActorUserID قبل التنفيذ.', 1;

BEGIN TRY
    BEGIN TRANSACTION;

    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock
        @Resource = N'PensionMS.Repair.4002712',
        @LockMode = N'Exclusive',
        @LockOwner = N'Transaction',
        @LockTimeout = 15000;
    IF @LockResult < 0
        THROW 51001, N'تعذر الحصول على قفل تصحيح المتقاعد 4002712.', 1;

    SELECT @ActorName = FullName, @ActorBranchID = BranchID
    FROM dbo.Users WITH (UPDLOCK, HOLDLOCK)
    WHERE UserID = @ActorUserID AND IsDeleted = 0 AND IsActive = 1;
    IF @ActorName IS NULL
        THROW 51002, N'المستخدم المنفذ غير موجود أو غير نشط.', 1;

    -- Safeguard: state must remain exactly as reviewed.
    IF NOT EXISTS
    (
        SELECT 1
        FROM dbo.MinistryApprovalItems AS ai WITH (UPDLOCK, HOLDLOCK)
        JOIN dbo.Retirees AS r WITH (UPDLOCK, HOLDLOCK)
          ON r.ApprovalItemID = ai.ApprovalItemID AND r.IsDeleted = 0
        JOIN dbo.SettlementItems AS si WITH (UPDLOCK, HOLDLOCK)
          ON si.SettlementItemID = @SettlementItemID
        WHERE ai.ApprovalItemID = @ApprovalItemID
          AND ai.MilitaryNumber = @MilitaryNumber
          AND ai.RankID = 1
          AND ai.Salary = 120000.00
          AND ai.IsProcessed = 1
          AND ai.IsDeleted = 0
          AND r.RetireeID = @RetireeID
          AND si.IsDeleted = 0
          AND si.ApprovalItemID = @ApprovalItemID
          AND si.RetireeID = @RetireeID
          AND si.CurrentRankID = 17
          AND si.ProcessedRankID = 1
          AND si.ExecutedAt IS NULL
          AND si.ExecutedByUserID IS NULL
          AND si.FinancialEntitlementID IS NULL
    )
        THROW 51003, N'الحالة الحالية لا تطابق الحالة المراجعة؛ لم ينفذ أي تعديل.', 1;

    -- Safeguard: the legacy entitlement must be the known invalid value.
    IF NOT EXISTS
    (
        SELECT 1
        FROM dbo.FinancialEntitlements WITH (UPDLOCK, HOLDLOCK)
        WHERE EntitlementID = @InvalidEntitlementID
          AND RetireeID = @RetireeID
          AND RankID IS NULL
          AND Amount = 120000.00
          AND EffectiveDate = CONVERT(date, '20260101')
          AND IsDeleted = 0
    )
        THROW 51004, N'الاستحقاق 13862 لا يطابق الحالة الخاطئة الموثقة أو سبق تصحيحه.', 1;

    IF EXISTS
    (
        SELECT 1
        FROM dbo.FinancialEntitlements WITH (UPDLOCK, HOLDLOCK)
        WHERE RetireeID = @RetireeID
          AND IsDeleted = 0
          AND EntitlementID <> @InvalidEntitlementID
    )
        THROW 51005, N'يوجد استحقاق مالي نشط آخر؛ أوقف التصحيح للمراجعة.', 1;

    IF EXISTS
    (
        SELECT 1 FROM dbo.RetirementFiles WITH (UPDLOCK, HOLDLOCK)
        WHERE RetireeID = @RetireeID AND IsDeleted = 0
    )
        THROW 51006, N'يوجد ملف تقاعد نشط؛ أوقف التصحيح لحماية بيانات الملف.', 1;

    IF EXISTS
    (
        SELECT 1 FROM dbo.SalaryPaymentItems WITH (UPDLOCK, HOLDLOCK)
        WHERE RetireeID = @RetireeID AND IsDeleted = 0
    )
        THROW 51007, N'يوجد صرف معاش؛ أوقف التصحيح للمراجعة المحاسبية.', 1;

    IF @Apply = 0
    BEGIN
        ROLLBACK TRANSACTION;
        SELECT N'نجح التحقق فقط. لم تعدل قاعدة البيانات.' AS Result,
               @ApprovalItemID AS ApprovalItemID,
               @RetireeID AS RetireeID,
               @SettlementItemID AS PendingSettlementItemID;
        RETURN;
    END;

    -- 1. Restore referral source. It must keep historical rank 17 and salary 38,088.
    UPDATE dbo.MinistryApprovalItems
    SET RankID = 17,
        Salary = 38088.00
    WHERE ApprovalItemID = @ApprovalItemID
      AND RankID = 1
      AND Salary = 120000.00
      AND IsDeleted = 0;
    IF @@ROWCOUNT <> 1
        THROW 51008, N'تعذر استعادة كشف الإحالة؛ ألغيت المعاملة.', 1;

    -- 2. Soft-delete only invalid entitlement. Never hard-delete audit evidence.
    UPDATE dbo.FinancialEntitlements
    SET IsDeleted = 1,
        DeletedAt = @NowUtc,
        DeletedByUserID = @ActorUserID
    WHERE EntitlementID = @InvalidEntitlementID
      AND IsDeleted = 0;
    IF @@ROWCOUNT <> 1
        THROW 51009, N'تعذر عزل الاستحقاق الخاطئ؛ ألغيت المعاملة.', 1;

    -- 3. Recreate financial baseline from original referral. No settlement link here.
    INSERT dbo.FinancialEntitlements
        (RetireeID, BatchID, RankID, Amount, EffectiveDate, EndDate, Notes, CreatedAt,
         UpdatedAt, IsDeleted, DeletedAt, DeletedByUserID)
    VALUES
        (@RetireeID, NULL, 17, 38088.00, CONVERT(date, '20030501'), NULL,
         N'استحقاق أساسي مستعاد من كشف الإحالة؛ تصحيح التسوية القديمة 5753.', @NowUtc,
         NULL, 0, NULL, NULL);
    SET @NewBaselineEntitlementID = CONVERT(int, SCOPE_IDENTITY());
    IF @NewBaselineEntitlementID IS NULL
        THROW 51010, N'تعذر إنشاء الاستحقاق الأساسي؛ ألغيت المعاملة.', 1;

    -- 4. Standard audit records. Table 17: MinistryApprovalItems; table 13: FinancialEntitlements.
    INSERT dbo.AuditLogs
        (UserID, TableID, Action, RecordID, EntityKey, EntityDisplayName,
         OldValues, NewValues, CorrelationId, CreatedAt)
    VALUES
        (@ActorUserID, 17, N'RepairRestoreApproval', @ApprovalItemID, @ApprovalItemID,
         N'تصحيح كشف إحالة 4002712',
         N'{"RankID":1,"Salary":120000.00}',
         N'{"RankID":17,"Salary":38088.00}', @CorrelationId, @NowUtc),
        (@ActorUserID, 13, N'RepairSoftDelete', @InvalidEntitlementID, @InvalidEntitlementID,
         N'عزل استحقاق تسوية خاطئ 4002712',
         N'{"EntitlementID":13862,"RetireeID":6981,"RankID":null,"Amount":120000.00,"EffectiveDate":"2026-01-01T00:00:00"}',
         N'{"IsDeleted":true}', @CorrelationId, @NowUtc),
        (@ActorUserID, 13, N'RepairCreateBaseline', @NewBaselineEntitlementID, @NewBaselineEntitlementID,
         N'إنشاء استحقاق أساسي 4002712',
         NULL,
         N'{"RetireeID":6981,"BatchID":null,"RankID":17,"Amount":38088.00,"EffectiveDate":"2003-05-01T00:00:00","EndDate":null}',
         @CorrelationId, @NowUtc);

    /*
      5. Immutable audit. Payload fields intentionally ASCII so SQL Server HASHBYTES
      equals ImmutableAuditService SHA-256 UTF-8 payload. Timestamp is DateTime "O" UTC.
    */
    SELECT TOP (1) @PreviousHash = Hash
    FROM dbo.ImmutableAuditLogs WITH (UPDLOCK, HOLDLOCK)
    ORDER BY Id DESC;
    SET @PreviousHash = COALESCE(@PreviousHash, 'GENESIS');
    SET @TimestampText = CONVERT(varchar(33), @NowUtc, 126) + 'Z';

    DECLARE @ImmutableOldValues varchar(max) =
        '{"ApprovalItem":{"RankID":1,"Salary":120000.00},"InvalidEntitlement":{"EntitlementID":13862,"RankID":null,"Amount":120000.00,"EffectiveDate":"2026-01-01T00:00:00"}}';
    DECLARE @ImmutableNewValues varchar(max) =
        '{"ApprovalItem":{"RankID":17,"Salary":38088.00},"InvalidEntitlement":{"EntitlementID":13862,"IsDeleted":true},"BaselineEntitlement":{"EntitlementID":' + CONVERT(varchar(12), @NewBaselineEntitlementID) +
        ',"RankID":17,"Amount":38088.00,"EffectiveDate":"2003-05-01T00:00:00"},"SettlementItem":{"SettlementItemID":5753,"ExecutedAt":null,"FinancialEntitlementID":null}}';

    SET @Payload = @PreviousHash + '|' + CONVERT(varchar(12), @ActorUserID) +
        '|RepairSettlementEntitlement|SettlementItem|' + CONVERT(varchar(12), @SettlementItemID) +
        '|' + @TimestampText + '|' + @ImmutableOldValues + '|' + @ImmutableNewValues;
    SET @Hash = LOWER(CONVERT(varchar(64), HASHBYTES('SHA2_256', CONVERT(varbinary(max), @Payload)), 2));

    INSERT dbo.ImmutableAuditLogs
        (ActorId, ActorName, Action, EntityType, EntityId, OldValues, NewValues,
         BranchId, IpAddress, Hash, PreviousHash, CorrelationId, CreatedAt)
    VALUES
        (@ActorUserID, @ActorName, N'RepairSettlementEntitlement', N'SettlementItem', @SettlementItemID,
         @ImmutableOldValues, @ImmutableNewValues, @ActorBranchID, NULL,
         @Hash, @PreviousHash, @CorrelationId, @NowUtc);

    COMMIT TRANSACTION;

    SELECT N'تم التصحيح.' AS Result,
           @NewBaselineEntitlementID AS NewBaselineEntitlementID,
           @CorrelationId AS CorrelationId;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
