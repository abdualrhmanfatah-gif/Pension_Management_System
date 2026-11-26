-- Read-only diagnostic report for possible legacy settlement changes to ministry approval salary.
-- Returns four result sets: candidate approval items, salary audit history, linked settlements,
-- and entitlement history. It does not infer or restore any value and contains no DML statements.
-- MinistryApprovalItems has SystemTable ID 17 in SystemTableConfiguration.cs.

SET NOCOUNT ON;
-- Keep NULL to report all candidates; set to N'4002712' to filter one military number.
DECLARE @MilitaryNumber nvarchar(50) = NULL;

;WITH CandidateApprovalItems AS
(
    SELECT DISTINCT mai.ApprovalItemID
    FROM dbo.MinistryApprovalItems AS mai
    WHERE (@MilitaryNumber IS NULL OR
           TRANSLATE(LTRIM(RTRIM(mai.MilitaryNumber)), N'٠١٢٣٤٥٦٧٨٩', N'0123456789') = @MilitaryNumber)
      AND (EXISTS
    (
        SELECT 1
        FROM dbo.AuditLogs AS al
        WHERE al.TableID = 17
          AND al.RecordID = mai.ApprovalItemID
          AND al.Action = N'Update'
          AND (JSON_VALUE(al.OldValues, '$.Salary') IS NOT NULL
               OR JSON_VALUE(al.NewValues, '$.Salary') IS NOT NULL)
    )
    OR EXISTS
    (
        SELECT 1
        FROM dbo.SettlementItems AS si
        WHERE si.ApprovalItemID = mai.ApprovalItemID
           OR si.MilitaryNumber = mai.MilitaryNumber
    ))
)
SELECT
    mai.ApprovalItemID,
    mai.BatchID AS ApprovalBatchID,
    mai.MilitaryNumber,
    mai.FullName,
    mai.RankID AS ApprovalRankID,
    mai.RetirementDate,
    mai.Salary AS CurrentApprovalSalary,
    mai.IsProcessed,
    mai.IsDeleted AS ApprovalItemIsDeleted,
    r.RetireeID,
    r.IsDeleted AS RetireeIsDeleted
FROM CandidateApprovalItems AS c
JOIN dbo.MinistryApprovalItems AS mai ON mai.ApprovalItemID = c.ApprovalItemID
LEFT JOIN dbo.Retirees AS r ON r.ApprovalItemID = mai.ApprovalItemID
ORDER BY mai.MilitaryNumber, mai.ApprovalItemID;

;WITH CandidateApprovalItems AS
(
    SELECT DISTINCT mai.ApprovalItemID
    FROM dbo.MinistryApprovalItems AS mai
    WHERE (@MilitaryNumber IS NULL OR
           TRANSLATE(LTRIM(RTRIM(mai.MilitaryNumber)), N'٠١٢٣٤٥٦٧٨٩', N'0123456789') = @MilitaryNumber)
      AND (EXISTS
    (
        SELECT 1 FROM dbo.AuditLogs AS al
        WHERE al.TableID = 17 AND al.RecordID = mai.ApprovalItemID
          AND al.Action = N'Update'
          AND (JSON_VALUE(al.OldValues, '$.Salary') IS NOT NULL
               OR JSON_VALUE(al.NewValues, '$.Salary') IS NOT NULL)
    )
    OR EXISTS
    (
        SELECT 1 FROM dbo.SettlementItems AS si
        WHERE si.ApprovalItemID = mai.ApprovalItemID
           OR si.MilitaryNumber = mai.MilitaryNumber
    ))
)
SELECT
    mai.ApprovalItemID,
    mai.MilitaryNumber,
    mai.FullName,
    mai.Salary AS CurrentApprovalSalary,
    al.LogID,
    al.CreatedAt AS AuditAtUtc,
    al.UserID AS ChangedByUserID,
    TRY_CONVERT(decimal(18, 2), JSON_VALUE(al.OldValues, '$.Salary')) AS PreviousSalary,
    TRY_CONVERT(decimal(18, 2), JSON_VALUE(al.NewValues, '$.Salary')) AS NewSalary
FROM CandidateApprovalItems AS c
JOIN dbo.MinistryApprovalItems AS mai ON mai.ApprovalItemID = c.ApprovalItemID
JOIN dbo.AuditLogs AS al
  ON al.TableID = 17
 AND al.RecordID = mai.ApprovalItemID
 AND al.Action = N'Update'
 AND (JSON_VALUE(al.OldValues, '$.Salary') IS NOT NULL
      OR JSON_VALUE(al.NewValues, '$.Salary') IS NOT NULL)
ORDER BY mai.MilitaryNumber, mai.ApprovalItemID, al.CreatedAt, al.LogID;

;WITH CandidateApprovalItems AS
(
    SELECT DISTINCT mai.ApprovalItemID
    FROM dbo.MinistryApprovalItems AS mai
    WHERE (@MilitaryNumber IS NULL OR
           TRANSLATE(LTRIM(RTRIM(mai.MilitaryNumber)), N'٠١٢٣٤٥٦٧٨٩', N'0123456789') = @MilitaryNumber)
      AND (EXISTS
    (
        SELECT 1 FROM dbo.AuditLogs AS al
        WHERE al.TableID = 17 AND al.RecordID = mai.ApprovalItemID
          AND al.Action = N'Update'
          AND (JSON_VALUE(al.OldValues, '$.Salary') IS NOT NULL
               OR JSON_VALUE(al.NewValues, '$.Salary') IS NOT NULL)
    )
    OR EXISTS
    (
        SELECT 1 FROM dbo.SettlementItems AS si
        WHERE si.ApprovalItemID = mai.ApprovalItemID
           OR si.MilitaryNumber = mai.MilitaryNumber
    ))
)
SELECT
    mai.ApprovalItemID,
    mai.MilitaryNumber AS ApprovalMilitaryNumber,
    mai.FullName AS ApprovalFullName,
    r.RetireeID,
    si.SettlementItemID,
    si.BatchID AS SettlementBatchID,
    si.DecisionID,
    si.MilitaryNumber AS SettlementMilitaryNumber,
    si.RetireeID AS SettlementRetireeID,
    si.CurrentRankID,
    si.ProcessedRankID,
    pr.RankName AS ProcessedRankName,
    pr.BaseSalary AS CurrentProcessedRankBaseSalary,
    si.Amount AS SettlementItemAmount,
    si.Deductions AS SettlementDeductions,
    si.ExecutedAt AS ExecutedAtUtc,
    si.ExecutedByUserID,
    si.FinancialEntitlementID,
    fe.Amount AS LinkedEntitlementAmount,
    fe.RankID AS LinkedEntitlementRankID,
    fe.EffectiveDate AS LinkedEntitlementEffectiveDate,
    fe.EndDate AS LinkedEntitlementEndDate,
    si.IsDeleted AS SettlementItemIsDeleted
FROM CandidateApprovalItems AS c
JOIN dbo.MinistryApprovalItems AS mai ON mai.ApprovalItemID = c.ApprovalItemID
LEFT JOIN dbo.Retirees AS r ON r.ApprovalItemID = mai.ApprovalItemID
JOIN dbo.SettlementItems AS si
  ON si.ApprovalItemID = mai.ApprovalItemID
  OR (r.RetireeID IS NOT NULL AND si.RetireeID = r.RetireeID)
  OR si.MilitaryNumber = mai.MilitaryNumber
LEFT JOIN dbo.Ranks AS pr ON pr.RankID = si.ProcessedRankID
LEFT JOIN dbo.FinancialEntitlements AS fe ON fe.EntitlementID = si.FinancialEntitlementID
ORDER BY mai.MilitaryNumber, mai.ApprovalItemID, si.ExecutedAt, si.SettlementItemID;

;WITH CandidateApprovalItems AS
(
    SELECT DISTINCT mai.ApprovalItemID
    FROM dbo.MinistryApprovalItems AS mai
    WHERE (@MilitaryNumber IS NULL OR
           TRANSLATE(LTRIM(RTRIM(mai.MilitaryNumber)), N'٠١٢٣٤٥٦٧٨٩', N'0123456789') = @MilitaryNumber)
      AND (EXISTS
    (
        SELECT 1 FROM dbo.AuditLogs AS al
        WHERE al.TableID = 17 AND al.RecordID = mai.ApprovalItemID
          AND al.Action = N'Update'
          AND (JSON_VALUE(al.OldValues, '$.Salary') IS NOT NULL
               OR JSON_VALUE(al.NewValues, '$.Salary') IS NOT NULL)
    )
    OR EXISTS
    (
        SELECT 1 FROM dbo.SettlementItems AS si
        WHERE si.ApprovalItemID = mai.ApprovalItemID
           OR si.MilitaryNumber = mai.MilitaryNumber
    ))
)
SELECT
    mai.ApprovalItemID,
    mai.MilitaryNumber,
    mai.FullName,
    r.RetireeID,
    fe.EntitlementID,
    fe.BatchID,
    fe.RankID,
    rank.RankName,
    fe.Amount,
    fe.EffectiveDate,
    fe.EndDate,
    fe.Notes,
    fe.IsDeleted AS EntitlementIsDeleted,
    si.SettlementItemID AS LinkedSettlementItemID,
    si.ExecutedAt AS SettlementExecutedAtUtc
FROM CandidateApprovalItems AS c
JOIN dbo.MinistryApprovalItems AS mai ON mai.ApprovalItemID = c.ApprovalItemID
LEFT JOIN dbo.Retirees AS r ON r.ApprovalItemID = mai.ApprovalItemID
JOIN dbo.FinancialEntitlements AS fe ON fe.RetireeID = r.RetireeID
LEFT JOIN dbo.Ranks AS rank ON rank.RankID = fe.RankID
LEFT JOIN dbo.SettlementItems AS si ON si.FinancialEntitlementID = fe.EntitlementID
ORDER BY mai.MilitaryNumber, mai.ApprovalItemID, fe.EffectiveDate, fe.EntitlementID;
