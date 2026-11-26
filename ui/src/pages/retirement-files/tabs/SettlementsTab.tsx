import { useQuery } from "@tanstack/react-query";
import { CheckCircle2, Gavel, Scale, XCircle } from "lucide-react";
import { useMemo } from "react";
import { useNavigate } from "react-router-dom";

import { retirementApi } from "@/api/retirement";
import type { SettlementItemDto } from "@/api/settlements";
import { Button, CrudPageLayout, type CustomColumnDef, TabHeader } from "@/components/ui";
import { getSettlementExecutionLabel, getSettlementExecutionState } from "@/lib/settlementExecutionState";
import { formatDate } from "@/lib/utils";

interface SettlementsTabProps {
    retireeId: number;
}

/**
 * تبويب سجل تسويات المعاش المعتمدة للمتقاعد
 */
export function SettlementsTab({ retireeId }: SettlementsTabProps) {
    const navigate = useNavigate();

    // جلب البيانات
    const { data: items = [], isLoading } = useQuery({
        queryKey: ["settlements", retireeId],
        queryFn: () => retirementApi.getSettlements(retireeId)
    });

    const columns = useMemo<CustomColumnDef<SettlementItemDto>[]>(() => [
        {
            key: "serial",
            header: "ت",
            render: (row) => <span className="font-mono text-muted-foreground text-xs">{row.serialNumber}</span>
        },
        {
            key: "militaryNumber",
            header: "الرقم العسكري",
            render: (row) => <span className="font-mono text-xs">{row.militaryNumber || "-"}</span>
        },
        {
            key: "name",
            header: "الاسم",
            render: (row) => {
                const executionState = getSettlementExecutionState(row);
                const executed = executionState === "executed";
                const statusClass = executed
                    ? "text-emerald-600"
                    : executionState === "pending"
                        ? "text-warning"
                        : "text-destructive";

                return (
                    <div className="text-start">
                        <div className="font-bold text-sm">{row.retireeFullName}</div>
                        <div className={`text-[10px] sm:text-xs ${statusClass} flex items-center gap-1 mt-0.5 font-medium`}>
                            {executed ? <CheckCircle2 className="w-3 h-3" /> : <XCircle className="w-3 h-3" />}
                            {getSettlementExecutionLabel(row)}
                        </div>
                    </div>
                );
            }
        },
        {
            key: "ranks",
            header: "المعالجة",
            render: (row) => (
                <div className="text-start text-xs">
                    <div className="text-muted-foreground line-through opacity-100">{row.currentRankName}</div>
                    <div className="font-bold text-primary">{row.processedRankName}</div>
                </div>
            )
        },
        {
            key: "salary",
            header: "المعاش المعتمد",
            render: (row) => <span className="font-mono font-bold">{row.processedRankSalary.toLocaleString("ar-YE")} ر.ي</span>
        },
        {
            key: "decision",
            header: "القرار",
            render: (row) => (
                row.decisionID ? (
                    <Button
                        variant="ghost"
                        size="sm"
                        className="gap-1.5 font-mono text-xs min-h-[44px]"
                        onClick={(e) => { e.stopPropagation(); navigate(`/settlements/${row.decisionID}`); }}
                    >
                        <Gavel className="w-3 h-3" /> {row.decisionNumber}
                    </Button>
                ) : (
                    <span className="text-muted-foreground text-xs">—</span>
                )
            )
        },
        {
            key: "createdAt",
            header: "تاريخ الإنشاء",
            render: (row) => <span className="text-xs text-muted-foreground font-mono">{formatDate(row.createdAt)}</span>
        }
    ], [navigate]);

    return (
        <div className="space-y-2 md:space-y-4 animate-in fade-in duration-500 text-start">
            <TabHeader
                title="تسويات المعاش التقاعدي"
                description="سجل القرارات والتسويات المالية التي خضع لها المتقاعد"
                icon={Scale}
            />

            <CrudPageLayout
                title="تسويات المعاش"
                hideHeader={true}
                columns={columns}
                data={items}
                loading={isLoading}
                emptyMessage="لا توجد تسويات مرتبطة بهذا المتقاعد."
            />
        </div>
    );
}
