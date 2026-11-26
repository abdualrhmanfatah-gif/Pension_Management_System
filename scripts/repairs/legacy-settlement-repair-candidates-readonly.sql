/*
  Read-only discovery for the legacy settlement corruption pattern.
  It reports every active SettlementItem, including non-candidates and the exact
  exclusion reason. It does not mark a row eligible automatically; it supplies
  evidence for the approval table in repair-legacy-settlements-batch.sql.

  Pattern sought:
    SettlementItem is linked but has no execution facts;
    its Create audit and an ApprovalItem Update audit share CorrelationId;
    OldValues contains the original referral rank/salary.
*/
SET NOCOUNT ON;

DECLARE @MinistryApprovalItemsTableID int =
    (SELECT TOP (1) TableID FROM dbo.SystemTables WHERE TableNameEn = N'MinistryApprovalItems');
IF @MinistryApprovalItemsTableID IS NULL
    THROW 51000, N'لم يعثر على MinistryApprovalItems في SystemTables؛ لم ينفذ التقرير.', 1;

WITH SettlementPopulation AS
(
    SELECT si.SettlementItemID, si.ApprovalItemID, si.RetireeID, si.MilitaryNumber,
           si.CurrentRankID, si.ProcessedRankID, si.BatchID, si.DecisionID,
           si.ExecutedAt, si.ExecutedByUserID, si.FinancialEntitlementID,
           ai.RankID AS CurrentApprovalRankID, ai.Salary AS CurrentApprovalSalary,
           ai.RetirementDate, ai.IsProcessed AS ApprovalIsProcessed,
           r.RetireeID AS ExistingRetireeID, r.FullName AS RetireeFullName
    FROM dbo.SettlementItems si
    LEFT JOIN dbo.Retirees r ON r.RetireeID = si.RetireeID AND r.IsDeleted = 0
    LEFT JOIN dbo.MinistryApprovalItems ai ON ai.ApprovalItemID = si.ApprovalItemID AND ai.IsDeleted = 0
    WHERE si.IsDeleted = 0
)
SELECT p.SettlementItemID, p.ApprovalItemID, p.RetireeID, p.MilitaryNumber, p.RetireeFullName,
       p.CurrentRankID, p.ProcessedRankID, p.BatchID, p.DecisionID,
       p.CurrentApprovalRankID, p.CurrentApprovalSalary, p.RetirementDate,
       execution.State AS ExecutionState,
       created.LogID AS SettlementCreateLogID, created.CorrelationId,
       approvalUpdate.LogID AS ApprovalUpdateLogID, approvalUpdate.CreatedAt AS ApprovalUpdatedAtUtc,
       CASE WHEN ISJSON(approvalUpdate.OldValues) = 1 THEN TRY_CONVERT(int, JSON_VALUE(approvalUpdate.OldValues, '$.RankID')) END AS AuditedOriginalRankID,
       CASE WHEN ISJSON(approvalUpdate.OldValues) = 1 THEN TRY_CONVERT(decimal(18, 2), JSON_VALUE(approvalUpdate.OldValues, '$.Salary')) END AS AuditedOriginalSalary,
       CASE WHEN ISJSON(approvalUpdate.NewValues) = 1 THEN TRY_CONVERT(int, JSON_VALUE(approvalUpdate.NewValues, '$.RankID')) END AS AuditedNewRankID,
       CASE WHEN ISJSON(approvalUpdate.NewValues) = 1 THEN TRY_CONVERT(decimal(18, 2), JSON_VALUE(approvalUpdate.NewValues, '$.Salary')) END AS AuditedNewSalary,
       entitlement.EntitlementID AS ActiveEntitlementID, entitlement.RankID AS ActiveEntitlementRankID,
       entitlement.Amount AS ActiveEntitlementAmount, entitlement.EffectiveDate AS ActiveEntitlementEffectiveDate,
       checks.ActiveEntitlementCount, checks.HasRetirementFile, checks.HasPayment, checks.HasOtherExecution,
       CASE
           WHEN execution.State = N'غير مطابق' THEN N'غير مرشح: بند التسوية غير مرتبط بمتقاعد.'
           WHEN execution.State = N'تنفيذ غير مكتمل' THEN N'غير مرشح: توجد بعض حقول التنفيذ فقط.'
           WHEN execution.State = N'التسوية منفذة' THEN N'غير مرشح: للتسوية أثر تنفيذ مسجل بالفعل.'
           WHEN p.ExistingRetireeID IS NULL THEN N'غير مرشح: المتقاعد المرتبط غير موجود أو محذوف.'
           WHEN p.ApprovalItemID IS NULL OR p.CurrentApprovalRankID IS NULL OR p.ApprovalIsProcessed = 0 THEN N'غير مرشح: كشف الإحالة الأصلي غير متاح أو غير معالج.'
           WHEN created.LogID IS NULL THEN N'غير مرشح: لا يوجد سجل إنشاء لبند التسوية.'
           WHEN created.CorrelationId IS NULL THEN N'غير مرشح: سجل إنشاء البند بلا CorrelationId.'
           WHEN approvalUpdate.LogID IS NULL THEN N'غير مرشح: لا يوجد تعديل إحالة في نفس CorrelationId.'
           WHEN ISJSON(approvalUpdate.OldValues) <> 1 THEN N'غير مرشح: القيم السابقة في التدقيق غير صالحة.'
           WHEN checks.ActiveEntitlementCount <> 1 THEN N'غير مرشح: عدد الاستحقاقات النشطة ليس واحدًا.'
           WHEN checks.HasRetirementFile = 1 THEN N'غير مرشح: يوجد ملف تقاعد.'
           WHEN checks.HasPayment = 1 THEN N'غير مرشح: يوجد صرف معاش.'
           WHEN checks.HasOtherExecution = 1 THEN N'غير مرشح: يوجد تنفيذ أو رابط مالي لتسوية أخرى.'
           ELSE N'مرشح للمراجعة وتثبيت القيم الأصلية'
       END AS ReviewState
FROM SettlementPopulation p
OUTER APPLY
(
    SELECT CASE
        WHEN p.RetireeID IS NULL AND p.ExecutedAt IS NULL AND p.ExecutedByUserID IS NULL AND p.FinancialEntitlementID IS NULL THEN N'غير مطابق'
        WHEN p.RetireeID IS NOT NULL AND p.ExecutedAt IS NULL AND p.ExecutedByUserID IS NULL AND p.FinancialEntitlementID IS NULL THEN N'مرتبط ومعلق'
        WHEN p.RetireeID IS NOT NULL AND p.ExecutedAt IS NOT NULL AND p.ExecutedByUserID IS NOT NULL AND p.FinancialEntitlementID IS NOT NULL THEN N'التسوية منفذة'
        ELSE N'تنفيذ غير مكتمل'
    END AS State
) execution
OUTER APPLY
(
    SELECT TOP (1) a.LogID, a.CorrelationId, a.CreatedAt
    FROM dbo.AuditLogs a
    WHERE a.RecordID = p.SettlementItemID
      AND a.Action = N'Create'
      AND ISJSON(a.NewValues) = 1
      AND TRY_CONVERT(int, JSON_VALUE(a.NewValues, '$.ApprovalItemID')) = p.ApprovalItemID
    ORDER BY a.CreatedAt DESC, a.LogID DESC
) created
OUTER APPLY
(
    SELECT TOP (1) a.LogID, a.OldValues, a.NewValues, a.CreatedAt
    FROM dbo.AuditLogs a
    WHERE a.TableID = @MinistryApprovalItemsTableID
      AND a.RecordID = p.ApprovalItemID
      AND a.Action = N'Update'
      AND a.CorrelationId = created.CorrelationId
    ORDER BY a.CreatedAt DESC, a.LogID DESC
) approvalUpdate
OUTER APPLY
(
    SELECT TOP (1) e.EntitlementID, e.RankID, e.Amount, e.EffectiveDate
    FROM dbo.FinancialEntitlements e
    WHERE e.RetireeID = p.RetireeID AND e.IsDeleted = 0
    ORDER BY e.CreatedAt DESC, e.EntitlementID DESC
) entitlement
OUTER APPLY
(
    SELECT
        (SELECT COUNT(*) FROM dbo.FinancialEntitlements e WHERE e.RetireeID = p.RetireeID AND e.IsDeleted = 0) AS ActiveEntitlementCount,
        CONVERT(bit, CASE WHEN EXISTS (SELECT 1 FROM dbo.RetirementFiles f WHERE f.RetireeID = p.RetireeID AND f.IsDeleted = 0) THEN 1 ELSE 0 END) AS HasRetirementFile,
        CONVERT(bit, CASE WHEN EXISTS (SELECT 1 FROM dbo.SalaryPaymentItems pay WHERE pay.RetireeID = p.RetireeID AND pay.IsDeleted = 0) THEN 1 ELSE 0 END) AS HasPayment,
        CONVERT(bit, CASE WHEN EXISTS
        (
            SELECT 1 FROM dbo.SettlementItems other
            WHERE other.RetireeID = p.RetireeID AND other.SettlementItemID <> p.SettlementItemID
              AND other.IsDeleted = 0
              AND (other.ExecutedAt IS NOT NULL OR other.ExecutedByUserID IS NOT NULL OR other.FinancialEntitlementID IS NOT NULL)
        ) THEN 1 ELSE 0 END) AS HasOtherExecution
) checks
ORDER BY p.SettlementItemID;

