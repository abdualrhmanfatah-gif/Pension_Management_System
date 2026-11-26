export type SettlementExecutionState = "unmatched" | "pending" | "executed" | "incomplete";

export interface SettlementExecutionFacts {
    retireeID: number | null;
    executedAt: string | null;
    executedByUserID: number | null;
    financialEntitlementID: number | null;
}

export function getSettlementExecutionState({
    retireeID,
    executedAt,
    executedByUserID,
    financialEntitlementID,
}: SettlementExecutionFacts): SettlementExecutionState {
    const executionFieldCount = [executedAt, executedByUserID, financialEntitlementID]
        .filter(value => value !== null)
        .length;

    if (retireeID === null && executionFieldCount === 0) return "unmatched";
    if (retireeID !== null && executionFieldCount === 0) return "pending";
    if (retireeID !== null && executionFieldCount === 3) return "executed";

    return "incomplete";
}

export function getSettlementExecutionLabel(facts: SettlementExecutionFacts): string {
    switch (getSettlementExecutionState(facts)) {
        case "unmatched":
            return "غير مطابق";
        case "pending":
            return "مرتبط — بانتظار التنفيذ";
        case "executed":
            return "التسوية منفذة";
        case "incomplete":
            return "تنفيذ غير مكتمل — يحتاج مراجعة";
    }
}
